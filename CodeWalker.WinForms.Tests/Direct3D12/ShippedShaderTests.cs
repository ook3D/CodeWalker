using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using SharpDX.Direct3D;
using Xunit;
using Xunit.Abstractions;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>Every shader the application ships, with the vertices, partner and targets it is drawn with.</summary>
public sealed class ShippedShaderTests(ITestOutputHelper output) : LayerTest
{
    private enum Targets
    {
        /// <summary>PostProcessor.Primary with 4 samples.</summary>
        Scene,
        /// <summary>The scene before upscaling, and the half precision setting.</summary>
        Half,
        GBuffer,
        Window,
        Shadow,
        Motion,
        DepthOnly,
        Mask,
    }

    private static readonly InputElement[] none = [];
    private static readonly InputElement[] position = [new("POSITION", 0, Format.R32G32B32A32_Float, 0, 0)];
    private static readonly InputElement[] position3 = [new("POSITION", 0, Format.R32G32B32_Float, 0, 0)];
    private static readonly InputElement[] positionNormal = [new("POSITION", 0, Format.R32G32B32A32_Float, 0, 0), new("NORMAL", 0, Format.R32G32B32A32_Float, 16, 0)];
    private static readonly InputElement[] quad = [new("POSITION", 0, Format.R32G32B32A32_Float, 0, 0), new("TEXCOORD", 0, Format.R32G32_Float, 16, 0)];

    private readonly List<(string Vertex, InputElement[] Layout, string Name, string? Pixel, Targets Targets)> draws = [];

    private static InputElement[] Layout(VertexType type)
    {
        var types = type switch
        {
            VertexType.PNCH2 => VertexDeclarationTypes.GTAV3,
            VertexType.PCCH2H4 => VertexDeclarationTypes.GTAV2,
            _ => VertexDeclarationTypes.GTAV1,
        };
        return [.. VertexTypeGTAV.GetLayout(type, types).Select(e => new InputElement(e.SemanticName, e.SemanticIndex, (Format)(int)e.Format, e.AlignedByteOffset, e.Slot))];
    }

    private void Add(string vertex, string pixel, Targets[] targets, params VertexType[] types)
    {
        foreach (var type in types)
        {
            Add(vertex, Layout(type), type.ToString(), pixel, targets);
        }
    }

    private void Add(string vertex, InputElement[] layout, string name, string? pixel, params Targets[] targets)
    {
        foreach (var target in targets)
        {
            draws.Add((vertex, layout, name, pixel, target));
        }
    }

    // As in the constructors and SetShader methods under Rendering/Shaders.
    private void AddMeshes()
    {
        Targets[] forward = [Targets.Scene, Targets.Half, Targets.Window];
        Targets[] deferred = [Targets.GBuffer];
        foreach (var (pixel, targets) in new[] { ("BasicPS", forward), ("BasicPS_Deferred", deferred) })
        {
            Add("BasicVS_PNCT", pixel, targets, VertexType.Default, VertexType.PNCH2);
            Add("GrassVS_PNCT", pixel, targets, VertexType.Default, VertexType.PNCH2);
            Add("GrassVS_PNCCT", pixel, targets, VertexType.PNCCT);
            Add("GrassVS_PNCTX", pixel, targets, VertexType.DefaultEx, VertexType.PCCH2H4);
            Add("GrassVS_PNCCTX", pixel, targets, VertexType.PNCCTX);
            Add("BasicVS_PNCTT", pixel, targets, VertexType.PNCTT);
            Add("BasicVS_PNCTTT", pixel, targets, VertexType.PNCTTT);
            Add("BasicVS_PNCCT", pixel, targets, VertexType.PNCCT);
            Add("BasicVS_PNCCTT", pixel, targets, VertexType.PNCCTT);
            Add("BasicVS_PNCCTTT", pixel, targets, VertexType.PNCCTTTT);
            Add("BasicVS_PNCTX", pixel, targets, VertexType.DefaultEx, VertexType.PCCH2H4);
            Add("BasicVS_PNCCTX", pixel, targets, VertexType.PNCCTX);
            Add("BasicVS_PNCTTX", pixel, targets, VertexType.PNCTTX);
            Add("BasicVS_PNCCTTX", pixel, targets, VertexType.PNCCTTX, VertexType.PNCCTTX_2);
            Add("BasicVS_PNCTTTX", pixel, targets, VertexType.PNCTTTX, VertexType.PNCTTTX_2, VertexType.PNCTTTX_3, VertexType.PNCTTTTX);
            Add("BasicVS_PNCCTTTX", pixel, targets, VertexType.PNCCTTTX);
            Add("BasicVS_PBBNCT", pixel, targets, VertexType.PBBNCT);
            Add("BasicVS_PBBNCTX", pixel, targets, VertexType.PBBNCTX);
            Add("BasicVS_PBBNCTT", pixel, targets, VertexType.PBBNCTT);
            Add("BasicVS_PBBNCTTT", pixel, targets, VertexType.PBBNCTTT);
            Add("BasicVS_PBBNCCT", pixel, targets, VertexType.PBBNCCT, VertexType.PBBNCCTT);
            Add("BasicVS_PBBNCCTX", pixel, targets, VertexType.PBBNCCTX);
            Add("BasicVS_PBBNCTTX", pixel, targets, VertexType.PBBNCTTX, VertexType.PBBNCTTTX);
            Add("BasicVS_PBBNCCTTX", pixel, targets, VertexType.PBBNCCTTX);
            Add("BasicVS_Box", positionNormal, "cube", pixel, targets);
            Add("BasicVS_Sphere", position, "sphere", pixel, targets);
            Add("BasicVS_Capsule", position, "capsule", pixel, targets);
            Add("BasicVS_Cylinder", positionNormal, "cylinder", pixel, targets);
        }
        foreach (var (suffix, targets) in new[] { ("", forward), ("_Deferred", deferred) })
        {
            Add("CableVS", "CablePS" + suffix, targets, VertexType.Default);
            Add("GrassFurVS", "GrassFurPS" + suffix, targets, VertexType.PNCTTTX, VertexType.PNCTTTX_2, VertexType.PNCTTTX_3);
            Add("TreesLodVS", "TreesLodPS" + suffix, targets, VertexType.PNCCTTTT);
            Add("TerrainVS_PNCCT", "TerrainPS" + suffix, targets, VertexType.PNCCT);
            Add("TerrainVS_PNCCTT", "TerrainPS" + suffix, targets, VertexType.PNCCTT);
            Add("TerrainVS_PNCTTX", "TerrainPS" + suffix, targets, VertexType.PNCTTX);
            Add("TerrainVS_PNCTTTX", "TerrainPS" + suffix, targets, VertexType.PNCTTTX_3);
            Add("TerrainVS_PNCCTX", "TerrainPS" + suffix, targets, VertexType.PNCCTX);
            Add("TerrainVS_PNCCTTX", "TerrainPS" + suffix, targets, VertexType.PNCCTTX, VertexType.PNCCTTX_2);
            Add("TerrainVS_PNCCTTTX", "TerrainPS" + suffix, targets, VertexType.PNCCTTTX);
            Add("TreeVS_PNCT", "BasicPS" + suffix, targets, VertexType.Default, VertexType.PNCTT, VertexType.PNCTTT, VertexType.DefaultEx, VertexType.PNCTTX, VertexType.PNCTTTX);
            Add("TreeVS_PNCCT", "BasicPS" + suffix, targets, VertexType.PNCCT, VertexType.PNCCTT, VertexType.PNCCTX, VertexType.PNCCTTX, VertexType.PNCCTTX_2, VertexType.PNCCTTTX);
            Add("WaterVS_PT", "WaterPS" + suffix, targets, VertexType.PT);
            Add("WaterVS_PCT", "WaterPS" + suffix, targets, VertexType.PCT);
            Add("WaterVS_PNCT", "WaterPS" + suffix, targets, VertexType.Default);
            Add("WaterVS_PNCTX", "WaterPS" + suffix, targets, VertexType.DefaultEx);
        }
        Targets[] shadow = [Targets.Shadow];
        Add("ShadowVS", "ShadowPS", shadow, VertexType.Default, VertexType.DefaultEx, VertexType.PNCCT, VertexType.PNCCTTTT, VertexType.PNCTTTX, VertexType.PNCTTTX_2,
            VertexType.PNCTTTX_3, VertexType.PNCTTTTX, VertexType.PNCTTX, VertexType.PNCCTTX, VertexType.PNCCTTX_2, VertexType.PNCCTTTX, VertexType.PNCCTT, VertexType.PNCCTX,
            VertexType.PNCH2, VertexType.PCCH2H4, VertexType.PNCTT, VertexType.PNCTTT);
        Add("ShadowVS_Skin", "ShadowPS", shadow, VertexType.PBBNCT, VertexType.PBBNCTX, VertexType.PBBNCTT, VertexType.PBBNCTTT, VertexType.PBBNCCT, VertexType.PBBNCCTT,
            VertexType.PBBNCCTX, VertexType.PBBNCTTX, VertexType.PBBNCTTTX, VertexType.PBBNCCTTX);
        Add("SkydomeVS", "SkydomePS", forward, VertexType.PTT);
        Add("CloudsVS", "CloudsPS", forward, VertexType.DefaultEx);
        Add("PathVS", "PathPS", forward, VertexType.PC);
    }

    private void AddOthers()
    {
        Targets[] forward = [Targets.Scene, Targets.Half, Targets.Window];
        Add("SkySunVS", position3, "disc", "SkySunPS", forward);
        Add("SkyMoonVS", quad, "quad", "SkyMoonPS", forward);
        Add("PathBoxVS", positionNormal, "cube", "PathBoxPS", forward);
        Add("PathDynVS", none, "none", "PathPS", forward);
        Add("WidgetVS", none, "none", "WidgetPS", forward);
        Add("BoundingBoxVS", position, "cube", "BoundsPS", forward);
        Add("BoundingSphereVS", position, "sphere", "BoundsPS", forward);
        Add("DistantLightsVS", quad, "quad", "DistantLightsPS", forward);
        Add("MarkerVS", quad, "quad", "MarkerPS", forward);
        Add("ParticleVS", quad, "quad", "ParticlePS", forward);
        Add("OutlineMaskVS", position3, "position", "OutlineMaskPS", Targets.Mask);
        Add("OutlineBlurVS", position, "position", "OutlineBlurPS", [Targets.Mask, .. forward]);
        foreach (var suffix in new[] { "", "_MS" })
        {
            Add("DirLightVS", quad, "quad", "DirLightPS" + suffix, forward);
            Add("LightVS", position, "volumes", "LightPS" + suffix, forward);
            Add("LodLightsVS", position, "volumes", "LodLightsPS" + suffix, forward);
        }
        Add("PPFinalPassVS", quad, "quad", "PPFinalPassPS", Targets.Window);
        Add("PPFinalPassVS", quad, "quad", "PPCopyPixelsPS", Targets.Window);
        Add("PPFinalPassVS", quad, "quad", "PPSSAAPS", forward);
        Add("PPFinalPassVS", quad, "quad", "WorldAtmospherePS", forward);
        Add("PPFinalPassVS", quad, "quad", "UpscaleMotionPS", Targets.Motion);
        Add("PPFinalPassVS", quad, "quad", "UpscaleDepthPS", Targets.DepthOnly);
    }

    private static byte[] Load(string name)
    {
        return PathUtil.ReadAllBytes("Shaders\\" + name + ".cso");
    }

    private (DepthStencilView? Depth, RenderTargetView[] Views) Create(Targets targets, List<IDisposable> owned)
    {
        Texture2D Texture(Format format, BindFlags bind, int samples)
        {
            var texture = new Texture2D(Device, new Texture2DDescription
            {
                Width = 16,
                Height = 16,
                ArraySize = 1,
                MipLevels = 1,
                Format = format,
                BindFlags = bind,
                SampleDescription = new SampleDescription(samples, 0),
            });
            owned.Add(texture);
            return texture;
        }
        (Format[] colours, Format depth, int samples) = targets switch
        {
            Targets.Scene => ([Format.R32G32B32A32_Float], Format.D32_Float_S8X24_UInt, 4),
            Targets.Half => ([Format.R16G16B16A16_Float], Format.D32_Float, 1),
            Targets.GBuffer => (Enumerable.Repeat(Format.R8G8B8A8_UNorm, 4).ToArray(), Format.D32_Float_S8X24_UInt, 1),
            Targets.Window => ([Format.R8G8B8A8_UNorm_SRgb], Format.D32_Float, 4),
            Targets.Shadow or Targets.DepthOnly => (Array.Empty<Format>(), Format.D32_Float, 1),
            Targets.Motion => ([Format.R16G16_Float], Format.Unknown, 1),
            _ => (new[] { Format.R32_Float }, Format.Unknown, 1),
        };
        var views = colours.Select(format => new RenderTargetView(Device, Texture(format, BindFlags.RenderTarget, samples))).ToArray();
        var view = depth == Format.Unknown ? null : new DepthStencilView(Device, Texture(depth, BindFlags.DepthStencil, samples));
        owned.AddRange(views);
        if (view != null)
        {
            owned.Add(view);
        }
        return (view, views);
    }

    [Fact]
    public void EveryShaderDrawsWithTheVerticesAndTargetsItIsUsedWith()
    {
        AddMeshes();
        AddOthers();
        var owned = new List<IDisposable>();
        var targets = Enum.GetValues<Targets>().ToDictionary(t => t, t => Create(t, owned));
        var vertices = new Buffer(Device, 4096, ResourceUsage.Default, BindFlags.VertexBuffer, CpuAccessFlags.None, ResourceOptionFlags.None, 0);
        owned.Add(vertices);

        var refused = new List<string>();
        var checkedShaders = new HashSet<string>();
        foreach (var (vertex, elements, name, pixel, target) in draws)
        {
            var bytes = Load(vertex);
            using var vertexShader = new VertexShader(Device, bytes);
            using var pixelShader = pixel == null ? null : new PixelShader(Device, Load(pixel));
            using var layout = elements.Length == 0 ? null : new InputLayout(Device, bytes, elements);
            Context.OutputMerger.SetRenderTargets(targets[target].Depth, targets[target].Views);
            Context.Rasterizer.SetViewport(0, 0, 16, 16);
            Context.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
            Context.InputAssembler.InputLayout = layout;
            Context.InputAssembler.SetVertexBuffers(0, new VertexBufferBinding(vertices, 128, 0));
            Context.VertexShader.Set(vertexShader);
            Context.PixelShader.Set(pixelShader);
            var skipped = Context.SkippedDraws;
            Context.Draw(3, 0);
            if (Context.SkippedDraws != skipped)
            {
                refused.Add($"{vertex} ({name}) + {pixel} on {target}");
            }
            checkedShaders.Add(vertex);
            checkedShaders.Add(pixel!);
        }

        const string folder = "CodeWalker.Shaders.";
        var shipped = typeof(PathUtil).Assembly.GetManifestResourceNames().Where(name => name.StartsWith(folder, StringComparison.Ordinal))
            .Select(name => name[folder.Length..^".cso".Length]).Where(name => !name.StartsWith("Gpu", StringComparison.Ordinal)).ToArray(); // those are for GpuSceneTests
        var compute = shipped.Where(name => name.EndsWith("CS", StringComparison.Ordinal)).ToArray();
        foreach (var name in compute)
        {
            using var shader = new ComputeShader(Device, Load(name));
            Context.ComputeShader.Set(shader);
            var skipped = Context.SkippedDraws;
            Context.Dispatch(1, 1, 1);
            if (Context.SkippedDraws != skipped)
            {
                refused.Add(name);
            }
            checkedShaders.Add(name);
        }
        Context.ClearState();
        owned.ForEach(item => item.Dispose());

        output.WriteLine($"{draws.Count} draws, {Device.Pipelines.CompiledCount} pipelines, {checkedShaders.Count} shaders");
        Assert.Equal(5, compute.Length);
        Assert.Empty(shipped.Except(checkedShaders));
        Assert.True(refused.Count == 0, string.Join(Environment.NewLine, refused.Concat(Diagnostics.Take(2)).Concat(TakeMessages().Take(5))));
    }
}
