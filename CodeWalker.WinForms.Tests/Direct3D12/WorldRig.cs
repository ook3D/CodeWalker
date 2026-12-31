using System.Runtime.InteropServices;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using CodeWalker.World;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Mathematics.Interop;
using Xunit;
using Device = CodeWalker.Rendering.Direct3D12.Device;
using MapFlags = CodeWalker.Rendering.Direct3D12.MapFlags;
using Vector4 = SharpDX.Vector4;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>All samples of everything that was drawn to, one target below the other and depth last.</summary>
internal sealed record Picture(int Width, int Height, int Targets, Vector4[] Pixels)
{
    /// <summary>Pixels that something was drawn to.</summary>
    public int Covered => Pixels.AsSpan(Width * Height * Targets).ToArray().Count(depth => depth.X != 0);

    public void AssertSame(Picture other, string what = "")
    {
        if (MemoryMarshal.AsBytes(Pixels.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(other.Pixels.AsSpan())))
        {
            return;
        }
        Assert.Equal(Pixels.Length, other.Pixels.Length);
        var different = Enumerable.Range(0, Pixels.Length).Where(i => !Same(Pixels[i], other.Pixels[i])).ToArray();
        var first = different[0];
        Assert.Fail($"{what} {different.Length} samples are different, the first in target {first / Width / Height} at {first % Width}, {first / Width % Height}: {Pixels[first]} and {other.Pixels[first]}. "
            + "By target: " + string.Join(", ", different.GroupBy(i => i / Width / Height).Select(group => $"{group.Key}: {group.Count()}")));
    }

    /// <summary>Allows the last digit of a few samples to be different, but nothing that was drawn or not, or in another place.</summary>
    /// <returns>How many are.</returns>
    /// <param name="step">The most by which a colour may be off.</param>
    /// <param name="share">The most samples of a target that may be off.</param>
    public int AssertClose(Picture other, string what, float step, float share)
    {
        Assert.Equal(Pixels.Length, other.Pixels.Length);
        var pixels = Width * Height;
        var different = Enumerable.Range(0, Pixels.Length).Where(i => !Same(Pixels[i], other.Pixels[i])).ToArray();
        float Distance(int i)
        {
            var (a, b) = (Pixels[i], other.Pixels[i]);
            return new[] { a.X - b.X, a.Y - b.Y, a.Z - b.Z, a.W - b.W }.Max(MathF.Abs);
        }
        var wrong = different.Where(i => (Targets > 0 && i >= pixels * Targets) || Distance(i) > step).ToArray();
        if (wrong.Length > 0 || different.Length > pixels * share)
        {
            Assert.Fail($"{what} {different.Length} samples are different and {wrong.Length} by more than a step, the most by {different.Max(Distance)}. "
                + "By target: " + string.Join(", ", different.GroupBy(i => i / pixels).Select(group => $"{group.Key}: {group.Count()}")));
        }
        return different.Length;
    }

    public bool SameAs(Picture other)
    {
        return MemoryMarshal.AsBytes(Pixels.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(other.Pixels.AsSpan()));
    }

    private static bool Same(Vector4 a, Vector4 b)
    {
        return MemoryMarshal.AsBytes(new ReadOnlySpan<Vector4>(in a)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<Vector4>(in b)));
    }
}

/// <summary>Draws whole frames of the world view off screen, without the renderer that picks what is in them.</summary>
internal sealed class WorldRig : IDisposable
{
    private const string Vertices = """
        float4 main(uint id : SV_VertexID) : SV_Position
        {
            return float4(float2((id << 1) & 2, id & 2) * float2(2, -2) + float2(-1, 1), 0.5, 1);
        }
        """;

    private readonly TestDevice test;
    private readonly DXManager manager = new();
    private readonly List<IDisposable> owned = [];
    private readonly int samples;
    private uint instances;
    private Texture2D depth = null!;
    private VertexShader? vertices;
    private PixelShader? plainPixels;
    private PixelShader? samplePixels;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public readonly ShaderManager Shaders;
    public readonly Camera Camera = new(10, 0.005f, 1.0f);
    public readonly List<string> Failures = [];
    public Vector4 Wind = new(0.3f, 0.2f, 0.7f, 1.9f);
    public double Time = 12.25;
    /// <summary>Of the day.</summary>
    public float Hour = 12;
    /// <summary>Called when all is enqueued and nothing drawn yet.</summary>
    public Action? Enqueued;

    public WorldRig(TestDevice test, bool gpuDriven, bool deferred = true, bool hdr = true, bool shadows = true, int samples = 1, int width = 160, int height = 96)
    {
        this.test = test;
        this.samples = samples;
        Width = width;
        Height = height;
        typeof(DXManager).GetProperty(nameof(DXManager.device))!.SetValue(manager, test.Device);
        if (samples == 1)
        {
            typeof(DXManager).GetProperty(nameof(DXManager.multisamplecount))!.SetValue(manager, 1);
        }
        CreateTargets();

        Shaders = new ShaderManager(test.Device, manager)
        {
            shadows = shadows,
            deferred = deferred,
            hdr = hdr,
            wireframe = false,
            renderfog = false,
            GpuDriven = gpuDriven,
        };
        if (deferred)
        {
            Shaders.DefScene = new DeferredScene(manager) { MSAASampleCount = samples };
            Shaders.DefScene.OnWindowResize(manager);
        }
        Shaders.GpuDrivenFailed += Failures.Add;
        Shaders.GlobalLights = new ShaderGlobalLights
        {
            InteriorAmbientUp = new Color4(0.3f, 0.2f, 0.1f, 0.9f),
            InteriorAmbientDown = new Color4(0.1f, 0.25f, 0.2f, 0.8f),
            HdrEnabled = hdr,
            HdrIntensity = 1.5f,
            SpecularEnabled = true,
            Params = new ShaderGlobalLightParams
            {
                LightDir = Vector3.Normalize(new Vector3(0.4f, 0.3f, 0.85f)),
                LightHdr = 1.5f,
                LightDirColour = new Color4(1.4f, 1.3f, 1.1f, 1),
                LightDirAmbColour = new Color4(0.2f, 0.25f, 0.3f, 0.5f),
                LightNaturalAmbUp = new Color4(0.3f, 0.35f, 0.4f, 1),
                LightNaturalAmbDown = new Color4(0.2f, 0.15f, 0.1f, 1),
                LightArtificialAmbUp = new Color4(0.15f, 0.1f, 0.05f, 1),
                LightArtificialAmbDown = new Color4(0.05f, 0.1f, 0.15f, 1),
            },
        };
        Camera.OnWindowResize(width, height);
        Look(Vector3.Zero);
    }

    private void CreateTargets()
    {
        var dimension = samples > 1 ? RenderTargetViewDimension.Texture2DMultisampled : RenderTargetViewDimension.Texture2D;
        var picture = Own(new Texture2D(test.Device, Describe(Format.R8G8B8A8_Typeless, BindFlags.RenderTarget | BindFlags.ShaderResource)));
        depth = Own(new Texture2D(test.Device, Describe(Format.R32G8X24_Typeless, BindFlags.DepthStencil | BindFlags.ShaderResource)));
        manager.PushExportTargets(picture, Own(new RenderTargetView(test.Device, picture, new RenderTargetViewDescription { Format = Format.R8G8B8A8_UNorm, Dimension = dimension })), depth,
            Own(new DepthStencilView(test.Device, depth, new DepthStencilViewDescription { Format = Format.D32_Float_S8X24_UInt, Dimension = samples > 1 ? DepthStencilViewDimension.Texture2DMultisampled : DepthStencilViewDimension.Texture2D })), Width, Height);
    }

    /// <summary>As if somebody had dragged the edge of the window.</summary>
    public void Resize(int width, int height)
    {
        manager.PopExportTargets();
        FreeTargets();
        (Width, Height) = (width, height);
        CreateTargets();
        Shaders.OnWindowResize(width, height);
        Camera.OnWindowResize(width, height);
    }

    private void FreeTargets()
    {
        foreach (var item in owned)
        {
            item.Dispose();
        }
        owned.Clear();
    }

    private Texture2DDescription Describe(Format format, BindFlags bind) => new()
    {
        Width = Width,
        Height = Height,
        MipLevels = 1,
        ArraySize = 1,
        Format = format,
        SampleDescription = new SampleDescription(samples, 0),
        BindFlags = bind,
    };

    private T Own<T>(T item) where T : IDisposable
    {
        owned.Add(item);
        return item;
    }

    /// <summary>From a place along +Y, with Z up.</summary>
    /// <param name="jitter">In pixels, as for the upscalers.</param>
    public void Look(Vector3 from, float yaw = 0, float pitch = 0, Vector2 jitter = default)
    {
        Camera.SetAuthoredPose(from, Quaternion.RotationAxis(Vector3.UnitX, -MathUtil.PiOverTwo + pitch) * Quaternion.RotationAxis(Vector3.UnitZ, yaw));
        Camera.Update(1 / 60f);
        if (jitter != Vector2.Zero)
        {
            var offset = Matrix.Identity; // as in SceneUpscaler.GetSceneCamera
            offset.M41 = 2 * jitter.X / Width;
            offset.M42 = -2 * jitter.Y / Height;
            Camera.ProjMatrix *= offset;
            Camera.ViewProjMatrix *= offset;
            Camera.UpdateProj = true; // so that the next one starts without it
        }
    }

    public void Draw(params Placed[] world) => Draw((IEnumerable<Placed>)world);

    public void Draw(IEnumerable<Placed> world) => Draw(() => Enqueue(world));

    /// <param name="enqueue">Hands on what is in the frame.</param>
    public void Draw(Action enqueue)
    {
        manager.ClearRenderTarget(test.Context);
        Shaders.BeginFrame(test.Context, Time, 1 / 60f);
        enqueue();
        foreach (var batch in Grass)
        {
            var inst = batch;
            inst.Batch.CamRel = inst.Batch.Position - Camera.Position;
            Shaders.Enqueue(ref inst);
        }
        foreach (var lights in LodLights)
        {
            Shaders.Enqueue(lights);
        }
        foreach (var light in Lights)
        {
            var inst = light;
            Shaders.Enqueue(ref inst);
        }
        Enqueued?.Invoke();
        Shaders.RenderQueued(test.Context, Camera, Wind, Hour);
    }

    /// <summary>As Renderer.RenderRenderable does.</summary>
    public void Enqueue(IEnumerable<Placed> world)
    {
        foreach (var placed in world)
        {
            var inst = new RenderableGeometryInst { Inst = placed.GetInst(Camera.Position) };
            inst.Inst.InstanceId = ++instances;
            inst.Inst.GpuInstance = placed.Entity == null ? null : Shaders.Submit(placed.Entity, inst.Inst, placed.InView);
            foreach (var model in placed.Renderable.HDModels)
            {
                foreach (var geometry in model.Geometries.Where(geometry => !geometry.disableRendering))
                {
                    inst.Geom = geometry;
                    Shaders.Enqueue(ref inst);
                }
            }
        }
    }

    public IEnumerable<ShaderBatch> Batches => Shaders.RenderBuckets.SelectMany(bucket => bucket.Batches.Values);

    /// <summary>Grass, which is drawn between the solid objects and the glass.</summary>
    public readonly List<RenderableInstanceBatchInst> Grass = [];
    public readonly List<RenderableLODLights> LodLights = [];
    /// <summary>Of models.</summary>
    public readonly List<RenderableLightInst> Lights = [];

    public Picture DrawAndRead(params Placed[] world)
    {
        Draw(world);
        var result = Read();
        Present();
        return result;
    }

    public float[] ReadShadows() => ShadowRig.ReadDepth(test, Shaders.Shadowmap!);

    public void Present()
    {
        test.Context.Submit();
        test.Device.EndFrame();
    }

    public Picture Read()
    {
        List<ShaderResourceView> sources = [];
        List<IDisposable> views = [];
        if (Shaders.DefScene?.GBuffers is { } buffers)
        {
            sources.AddRange(buffers.SRVs!);
            sources.Add(buffers.DepthSRV!);
        }
        else
        {
            var colour = Shaders.HDR != null
                ? Primary!.SRV!
                : new ShaderResourceView(test.Device, manager.backbuffer!, new ShaderResourceViewDescription
                {
                    Format = Format.R8G8B8A8_UNorm,
                    Dimension = samples > 1 ? ShaderResourceViewDimension.Texture2DMultisampled : ShaderResourceViewDimension.Texture2D,
                    Texture2D = { MipLevels = 1 },
                });
            if (Shaders.HDR == null)
            {
                views.Add(colour);
            }
            sources.Add(colour);
        }
        var result = Read(sources);
        foreach (var item in views)
        {
            item.Dispose();
        }
        return result;
    }

    /// <summary>What deferred lights shine on.</summary>
    public Picture ReadLit() => Read([Shaders.DefScene!.SceneColour!.SRV!]);

    /// <summary>All samples of the depth buffer that the world was drawn to.</summary>
    public Picture ReadDepth()
    {
        if ((Shaders.DefScene?.GBuffers?.DepthSRV ?? Primary?.DepthSRV) is { } known)
        {
            return Read([known]);
        }
        using var view = new ShaderResourceView(test.Device, depth, new ShaderResourceViewDescription
        {
            Format = Format.R32_Float_X8X24_Typeless,
            Dimension = samples > 1 ? ShaderResourceViewDimension.Texture2DMultisampled : ShaderResourceViewDimension.Texture2D,
            Texture2D = { MipLevels = 1 },
        });
        return Read([view]);
    }

    /// <summary>The same for the depth of what others were hidden behind.</summary>
    public Picture ReadOcclusionDepth()
    {
        using var view = new ShaderResourceView(test.Device, Shaders.GpuScene!.World!.OcclusionDepth!, new ShaderResourceViewDescription
        {
            Format = Format.R32_Float,
            Dimension = samples > 1 ? ShaderResourceViewDimension.Texture2DMultisampled : ShaderResourceViewDimension.Texture2D,
            Texture2D = { MipLevels = 1 },
        });
        return Read([view]);
    }

    private GpuTexture? Primary => Shaders.HDR == null ? null
        : (GpuTexture?)typeof(PostProcessor).GetField("Primary", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(Shaders.HDR);

    private const string Pixels = """
        Texture2D<float4> t : register(t0);
        float4 main(float4 position : SV_Position) : SV_Target
        {
            uint2 size;
            t.GetDimensions(size.x, size.y);
            uint2 p = position.xy;
            return t.Load(int3(p.x % size.x, p.y % size.y, 0));
        }
        """;
    private const string Samples = """
        Texture2DMS<float4> t : register(t0);
        float4 main(float4 position : SV_Position) : SV_Target
        {
            uint2 size;
            uint samples;
            t.GetDimensions(size.x, size.y, samples);
            uint2 p = position.xy;
            return t.Load(int2(p.x % size.x, p.y % size.y), p.x / size.x);
        }
        """;

    private Picture Read(IReadOnlyList<ShaderResourceView> sources)
    {
        var context = test.Context;
        context.ClearState();
        var description = Describe(Format.R32G32B32A32_Float, BindFlags.RenderTarget);
        description.Width *= samples;
        description.Height *= sources.Count;
        description.SampleDescription = new SampleDescription(1, 0);
        using var target = new Texture2D(test.Device, description);
        using var view = new RenderTargetView(test.Device, target);
        // kept, as each new shader needs a new pipeline
        vertices ??= new VertexShader(test.Device, SceneShaders.Compile(Vertices, "vs_5_0"));
        var hasSamples = sources[0].Description.Dimension == ShaderResourceViewDimension.Texture2DMultisampled;
        ref var pixels = ref hasSamples ? ref samplePixels : ref plainPixels;
        pixels ??= new PixelShader(test.Device, SceneShaders.Compile(hasSamples ? Samples : Pixels, "ps_5_0"));
        context.OutputMerger.SetRenderTargets(view);
        context.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
        context.VertexShader.Set(vertices);
        context.PixelShader.Set(pixels);
        for (var i = 0; i < sources.Count; i++)
        {
            context.PixelShader.SetShaderResource(0, sources[i]);
            context.Rasterizer.SetViewport(0, i * Height, description.Width, Height);
            context.Draw(3, 0);
        }
        var result = MemoryMarshal.Cast<System.Numerics.Vector4, Vector4>(TestScene.Read(context, target)).ToArray();
        context.ClearState();
        return new Picture(description.Width, Height, sources.Count - 1, result);
    }

    public void Dispose()
    {
        Shaders.Dispose();
        vertices?.Dispose();
        plainPixels?.Dispose();
        samplePixels?.Dispose();
        manager.PopExportTargets();
        FreeTargets();
    }
}
