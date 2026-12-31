using System.Reflection;
using System.Runtime.InteropServices;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using CodeWalker.World;
using SharpDX;
using SharpDX.Direct3D;
using Xunit;
using Xunit.Sdk;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using Device = CodeWalker.Rendering.Direct3D12.Device;
using Half = SharpDX.Half;
using MapFlags = CodeWalker.Rendering.Direct3D12.MapFlags;

namespace CodeWalker.WinForms.Tests.Direct3D12;

public enum TestAdapter
{
    Warp,
    Nvidia = 0x10DE,
    Amd = 0x1002,
}

/// <summary>Runs a test on one adapter, or says that this machine has none of the kind.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class AdapterDataAttribute : DataAttribute
{
    private readonly TestAdapter adapter;
    private readonly object[] more;

    /// <param name="more">Further arguments of the test.</param>
    public AdapterDataAttribute(TestAdapter adapter, params object[] more)
    {
        this.adapter = adapter;
        this.more = more;
        if (adapter != TestAdapter.Warp && UpscalerDataAttribute.adapters.Value.All(found => found.Vendor != (int)adapter))
        {
            Skip = $"There is no GPU of this kind: {adapter}.";
        }
        else if (!HardwareGuard.IsWanted((int)adapter))
        {
            Skip = $"This run leaves out {adapter}.";
        }
    }

    public override IEnumerable<object[]> GetData(MethodInfo testMethod)
    {
        yield return [adapter, .. more];
    }
}

/// <summary>A device with the debug layer. Complains when it goes if the layer had anything to say.</summary>
internal sealed class TestDevice : IDisposable
{
    private static readonly HashSet<TestAdapter> loaded = [];
    private readonly List<string> diagnostics = [];

    public readonly TestAdapter Adapter;
    public readonly Device Device;
    public DeviceContext Context => Device.ImmediateContext;
    public bool ExpectMessages { get; set; }

    public TestDevice(TestAdapter adapter, int descriptors = 65536)
    {
        if (adapter != TestAdapter.Warp)
        {
            HardwareGuard.Check((int)adapter);
        }
        Adapter = adapter;
        Device.Diagnostic += Diagnose;
        Device = new Device(adapter == TestAdapter.Warp ? DriverType.Warp : DriverType.Hardware, DeviceCreationFlags.Debug, descriptors, DescriptorRing.MaximumSize,
            found => adapter == TestAdapter.Warp || found.VendorId == (uint)adapter);
        Device.TakeDebugMessages();
        KeepDriver(adapter);
    }

    /// <summary>Windows drops the files of a driver with its last device, and reading them again took up to half of the time that a new one needs.</summary>
    private static void KeepDriver(TestAdapter adapter)
    {
        lock (loaded)
        {
            if (adapter == TestAdapter.Warp || !loaded.Add(adapter))
            {
                return;
            }
        }
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        foreach (System.Diagnostics.ProcessModule module in process.Modules)
        {
            if (module.FileName.Contains(@"\DriverStore\", StringComparison.OrdinalIgnoreCase))
            {
                NativeLibrary.TryLoad(module.FileName, out _);
            }
        }
    }

    private void Diagnose(string message)
    {
        lock (diagnostics)
        {
            diagnostics.Add(message);
        }
    }

    public void Finish() => LayerTest.Finish(Device);

    public void Dispose()
    {
        if (Device.Lost == null)
        {
            try
            {
                Finish();
            }
            catch (DeviceLostException)
            {
                // reported below, with what the debug layer said before
            }
        }
        var messages = LayerTest.TakeMessages(Device);
        Device.Dispose();
        Device.Diagnostic -= Diagnose;
        if (!ExpectMessages)
        {
            Assert.True(messages.Count + diagnostics.Count == 0, string.Join(Environment.NewLine, messages.Concat(diagnostics).Take(5)));
        }
    }

    public unsafe byte[] Read(Buffer buffer, int size)
    {
        using var staging = new Buffer(Device, size, ResourceUsage.Staging, BindFlags.None, CpuAccessFlags.Read, ResourceOptionFlags.None, 0);
        if (buffer.BufferCore.Kind == BufferKind.Static)
        {
            Context.CopyResource(buffer, staging); // only all of it
        }
        else
        {
            Context.CopyRange(buffer, 0, staging, size);
        }
        var box = Context.MapSubresource(staging, 0, MapMode.Read, MapFlags.None);
        var result = new ReadOnlySpan<byte>((void*)box.DataPointer, size).ToArray();
        Context.UnmapSubresource(staging, 0);
        return result;
    }

    public T[] Read<T>(Buffer buffer, int count) where T : unmanaged
    {
        return count == 0 ? [] : MemoryMarshal.Cast<byte, T>(Read(buffer, count * Marshal.SizeOf<T>())).ToArray();
    }
}

/// <summary>Something in the world, as Renderer.RenderRenderable hands it on.</summary>
internal sealed class Placed(Renderable renderable, Vector3 position)
{
    public Renderable Renderable = renderable;
    public YmapEntityDef? Entity = new();
    public Vector3 Position = position;
    public Quaternion Orientation = Quaternion.Identity;
    public Vector3 Scale = Vector3.One;
    public Vector3 Centre;
    public float Radius = 2;
    public bool Interior;
    public uint Tint;
    public Vector2? Ambient;
    /// <summary>The CPU has tested the box of the entity against the view.</summary>
    public bool InView;

    public RenderableInst GetInst(Vector3 camera) => new()
    {
        Renderable = Renderable,
        Position = Position,
        CamRel = Position - camera,
        Orientation = Orientation,
        Scale = Scale,
        BSCenter = Centre,
        Radius = Radius,
        BBMin = Position + Centre - Radius,
        BBMax = Position + Centre + Radius,
        Distance = (Position - camera).Length(),
        CastShadow = true,
        IsInterior = Interior,
        TintPaletteIndex = Tint,
        AmbientScale = Ambient,
    };
}

/// <summary>Draws shadow maps with the shader manager of a view, off screen and with nothing else around it.</summary>
internal sealed class ShadowRig : IDisposable
{
    private readonly TestDevice test;
    private uint instances;

    public readonly ShaderManager Shaders;
    public readonly Camera Camera = new(10, 0.005f, 1.0f);
    public readonly List<string> Failures = [];

    public GpuScene? Scene => Shaders.GpuScene;
    public Shadowmap Shadowmap => Shaders.Shadowmap!;
    public int CpuCasters => (int)typeof(ShaderManager).GetField("shadowcastercount", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Shaders)!;

    /// <param name="capacity">Rows that the tables start with, if not as many as usual.</param>
    public ShadowRig(TestDevice test, bool gpuDriven, int capacity = 0)
    {
        this.test = test;
        Shaders = new ShaderManager(test.Device, new DXManager()) { shadows = true, GpuDriven = gpuDriven, Shadowmap = new Shadowmap(test.Device) };
        Shaders.GpuDrivenFailed += Failures.Add;
        Shaders.GlobalLights.Params.LightDir = Vector3.Normalize(new Vector3(0.4f, 0.3f, 0.85f));
        if (capacity > 0)
        {
            Shaders.GpuScene = new GpuScene(test.Device, Shaders, capacity);
        }
        Camera.OnWindowResize(1280, 720);
        Look(Vector3.Zero);
    }

    public void Look(Vector3 from)
    {
        Camera.SetAuthoredPose(from, Quaternion.Identity);
        Camera.Update(1 / 60f);
    }

    public void Draw(IEnumerable<Placed> world, Vector4 wind = default)
    {
        Begin(world);
        Shaders.Shadow.WindVector = wind;
        Shaders.PrepareGpuScene();
        Shaders.RenderShadowmap(test.Context, Camera);
    }

    /// <summary>Everything up to the drawing.</summary>
    public void Begin(IEnumerable<Placed> world)
    {
        Shaders.BeginGpuScene();
        foreach (var bucket in Shaders.RenderBuckets)
        {
            bucket.Clear();
        }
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
        Shaders.GroupBatches();
    }

    public void Present()
    {
        test.Context.Submit();
        test.Device.EndFrame();
    }

    public float[] ReadDepth() => ReadDepth(test, Shadowmap);

    /// <summary>All cascades next to each other.</summary>
    public static unsafe float[] ReadDepth(TestDevice test, Shadowmap shadowmap)
    {
        var texture = (Texture2D)typeof(Shadowmap).GetField("DepthTexture", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(shadowmap)!;
        var description = texture.Description;
        description.Usage = ResourceUsage.Staging;
        description.BindFlags = BindFlags.None;
        description.CpuAccessFlags = CpuAccessFlags.Read;
        using var staging = new Texture2D(test.Device, description);
        test.Context.CopyResource(texture, staging);
        var box = test.Context.MapSubresource(staging, 0, MapMode.Read, MapFlags.None);
        var result = new float[description.Width * description.Height];
        for (var y = 0; y < description.Height; y++)
        {
            new ReadOnlySpan<float>((void*)(box.DataPointer + y * box.RowPitch), description.Width).CopyTo(result.AsSpan(y * description.Width));
        }
        test.Context.UnmapSubresource(staging, 0);
        return result;
    }

    /// <summary>What the commands on the GPU draw, by cascade: the row of the mesh, and that of the entity.</summary>
    public List<(uint Mesh, uint Entity)>[] ReadDraws()
    {
        var scene = Scene!;
        var cascades = Shadowmap.CascadeCount;
        var groups = test.Read<uint>(scene.GroupCounts!, GpuScene.MaximumCascades * GpuScene.MaximumGroups + 2);
        var commands = test.Read<uint>(scene.Commands!, scene.Commands!.Description.SizeInBytes / 4);
        var visible = test.Read<uint>(scene.VisibleInstances!, scene.VisibleInstances!.Description.SizeInBytes / 4);
        var meshes = scene.Meshes.Rows.ToArray();
        var result = new List<(uint, uint)>[cascades];
        for (var cascade = 0; cascade < cascades; cascade++)
        {
            result[cascade] = [];
            var first = cascade * scene.Meshes.Capacity;
            for (var group = 0; group < GpuScene.MaximumGroups; group++)
            {
                var count = groups[cascade * GpuScene.MaximumGroups + group];
                var limit = meshes.Count(mesh => mesh.IndexCount > 0 && mesh.Group == group);
                Assert.True(count <= limit, $"{count} commands for {limit} meshes in group {group}.");
                for (var i = 0; i < count; i++)
                {
                    var command = commands.AsSpan((first + i) * IndirectCommands.DrawStride / 4, IndirectCommands.DrawStride / 4);
                    var mesh = meshes[command[9]];
                    Assert.Equal((uint)group, mesh.Group);
                    Assert.Equal(mesh.IndexCount, command[10]);
                    Assert.Equal(mesh.VertexAddress, command[0] | (ulong)command[1] << 32);
                    Assert.InRange(command[11], 1u, mesh.Capacity);
                    foreach (var entity in visible.AsSpan((int)command[8], (int)command[11]))
                    {
                        result[cascade].Add((command[9], entity));
                    }
                }
                first += limit;
            }
        }
        Assert.Equal((uint)result.Sum(list => list.Count), groups[^2]);
        Assert.Equal(0u, groups[^1]);
        return result;
    }

    /// <summary>
    /// Compares every cascade with the test on the CPU. Each caster has to be there once: in the commands of the GPU,
    /// or among those that the old path draws.
    /// </summary>
    public int CheckDraws(IReadOnlyCollection<Placed> world)
    {
        var draws = ReadDraws();
        var total = 0;
        for (var i = 0; i < draws.Length; i++)
        {
            var expected = new List<(uint, uint)>();
            var seen = new HashSet<(YmapEntityDef, Renderable)>(); // the scene takes an entity once per frame
            foreach (var placed in world)
            {
                var inst = placed.GetInst(Camera.Position);
                if (placed.Entity != null && !seen.Add((placed.Entity, placed.Renderable)))
                {
                    continue;
                }
                if (placed.Renderable.GpuModel is not { } model || !placed.Renderable.GpuEligible || placed.Entity == null || !model.Instances.TryGetValue(placed.Entity, out var instance)
                    || inst.Distance - inst.Radius > Shadowmap.maxShadowDistance || !ShaderManager.IsInCascade(inst, Shadowmap.Cascades[i], Shadowmap.SceneOrigin))
                {
                    continue;
                }
                foreach (var mesh in model.Meshes)
                {
                    if (mesh is { CastsShadow: true })
                    {
                        expected.Add(((uint)mesh.Slot, (uint)instance.Slot));
                    }
                }
            }
            Assert.Equal(expected.Order(), draws[i].Order());
            total += expected.Count;
        }
        return total;
    }

    /// <summary>The tables on the GPU have to be the same as the copies on the CPU.</summary>
    public void CheckTables()
    {
        Check(Scene!.Entities);
        Check(Scene.Items);
        Check(Scene.Meshes);
        Check(Scene.Materials);
        if (Scene.DrawCommands != null) // or they are not needed yet
        {
            Check(Scene.EntityDraws);
            Check(Scene.MaterialConstants);
        }

        void Check<T>(SceneTable<T> table) where T : unmanaged
        {
            var expected = MemoryMarshal.AsBytes(table.Rows);
            if (expected.Length > 0)
            {
                Assert.True(expected.SequenceEqual(test.Read(table.Buffer, expected.Length)), $"The {typeof(T).Name} table is different on the GPU.");
            }
        }
    }

    public void Dispose()
    {
        Shaders.Dispose();
    }
}

/// <summary>Small models with the vertices of the game.</summary>
internal static class TestModels
{
    public const uint Trees = 2322653400;
    public const uint Cutout = 3190732435; // cutout_um
    public const uint Palette = 731050667; // weapon_normal_spec_palette
    public const uint Decal = 3880384844; // decal_spec_only
    public const uint Hair = 100720695;
    public const uint Cable = 3854885487;

    /// <summary>One model with a geometry for each material.</summary>
    public static Renderable Create(Device device, params RenderableGeometry[] geometries)
    {
        var renderable = new Renderable { Key = new gtaDrawable(), AllTexturesLoaded = true };
        var model = new RenderableModel { Owner = renderable, Geometries = geometries, Mask = 0xFF };
        foreach (var geometry in geometries)
        {
            geometry.Owner = model;
        }
        renderable.HDModels = renderable.AllModels = [model];
        renderable.IsLoaded = true;
        return renderable;
    }

    /// <summary>An uneven box, one unit in each direction, whose sides show the whole texture.</summary>
    /// <param name="solid">Seen from the outside, or else only its inner sides are visible.</param>
    /// <param name="offset">From the origin of the mesh to the middle of the box.</param>
    public static RenderableGeometry Box(Device device, VertexType type = VertexType.Default, VertexDeclarationTypes fields = VertexDeclarationTypes.GTAV1, uint shader = 0, byte bucket = 0,
        RenderableTexture? texture = null, float size = 1, uint bones = 0, bool solid = false, Vector3 offset = default)
    {
        var layout = VertexTypeGTAV.GetLayout(type, fields);
        var stride = layout.Max(element => element.AlignedByteOffset + element.Format switch
        {
            Format.R32G32B32A32_Float => 16,
            Format.R32G32B32_Float => 12,
            Format.R32G32_Float or Format.R16G16B16A16_Float => 8,
            _ => 4,
        });
        Vector3[] corners = [new(-1, -1, -1), new(1, -1, -1), new(1, 1, -1), new(-1, 1, -1), new(-1, -1, 1), new(1, -1, 1), new(0.5f, 0.7f, 1), new(-1, 1, 1)];
        int[][] sides = [[0, 1, 2, 3], [7, 6, 5, 4], [0, 4, 5, 1], [1, 5, 6, 2], [2, 6, 7, 3], [3, 7, 4, 0]];
        var bytes = new byte[24 * stride];
        var indices = new List<ushort>();
        for (var side = 0; side < 6; side++)
        {
            var tangent = Vector3.Normalize(corners[sides[side][1]] - corners[sides[side][0]]);
            var normal = Vector3.Normalize(Vector3.Cross(tangent, corners[sides[side][3]] - corners[sides[side][0]]));
            for (var i = 0; i < 4; i++)
            {
                var vertex = side * 4 + i;
                foreach (var element in layout)
                {
                    var at = bytes.AsSpan(vertex * stride + element.AlignedByteOffset);
                    var coordinate = new Vector2(i is 1 or 2 ? 1 : 0, i >= 2 ? 1 : 0);
                    switch (element.SemanticName)
                    {
                        case "POSITION":
                            MemoryMarshal.Write(at, corners[sides[side][i]] * size + offset);
                            break;
                        case "NORMAL":
                        case "TANGENT":
                            var direction = new Vector4(element.SemanticName == "NORMAL" ? normal : tangent, side % 2 == 0 ? 1 : -1);
                            if (element.Format == Format.R16G16B16A16_Float)
                            {
                                MemoryMarshal.Write(at, new Half4(new Half(direction.X), new Half(direction.Y), new Half(direction.Z), new Half(direction.W)));
                            }
                            else if (element.Format is Format.R8G8B8A8_SNorm or Format.R8G8B8A8_UNorm)
                            {
                                MemoryMarshal.Write(at, (uint)(byte)(sbyte)(direction.X * 127) | (uint)(byte)(sbyte)(direction.Y * 127) << 8 | (uint)(byte)(sbyte)(direction.Z * 127) << 16);
                            }
                            else if (element.Format == Format.R32G32B32_Float)
                            {
                                MemoryMarshal.Write(at, new Vector3(direction.X, direction.Y, direction.Z));
                            }
                            else
                            {
                                MemoryMarshal.Write(at, direction);
                            }
                            break;
                        case "COLOR":
                            MemoryMarshal.Write(at, 0xFF406080u + (uint)vertex * 0x040302);
                            break;
                        case "BLENDWEIGHTS":
                            MemoryMarshal.Write(at, 0x000000FFu);
                            break;
                        case "BLENDINDICES":
                            MemoryMarshal.Write(at, bones == 0 ? 0 : bones + ((uint)vertex << 8));
                            break;
                        case "TEXCOORD" when element.Format == Format.R16G16_Float:
                            MemoryMarshal.Write(at, new Half2(new Half(coordinate.X), new Half(coordinate.Y)));
                            break;
                        case "TEXCOORD":
                            MemoryMarshal.Write(at, coordinate);
                            break;
                    }
                }
            }
            foreach (var i in solid ? new[] { 0, 2, 1, 0, 3, 2 } : [0, 1, 2, 0, 2, 3])
            {
                indices.Add((ushort)(side * 4 + i));
            }
        }
        var geometry = new RenderableGeometry
        {
            DrawableGeom = new grmGeometryQB { Shader = new grcInstanceData { FileName = shader, DrawBucket = bucket } },
            VertexType = type,
            VertexStride = stride,
            VertexCount = 24,
            IndexCount = indices.Count,
            Topology = shader == Cable ? PrimitiveTopology.LineList : PrimitiveTopology.TriangleList,
            isHair = shader == Hair,
            HardAlphaBlend = 0.1f,
            TreeAlphaTest = 0.4f,
            WindOverrideParams = new Vector4(1.0f, 0.8f, 0.6f, 0.4f),
        };
        Load(device, geometry, bytes, [.. indices]);
        SetTexture(geometry, texture);
        return geometry;
    }

    private static void Load(Device device, RenderableGeometry geometry, byte[] vertices, ushort[] indices)
    {
        geometry.VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, vertices);
        geometry.IndexBuffer = Buffer.Create(device, BindFlags.IndexBuffer, indices);
        geometry.VBBinding = new VertexBufferBinding(geometry.VertexBuffer, geometry.VertexStride, 0);
        geometry.Bounds = VertexBounds.Get(vertices, geometry.VertexStride, indices, geometry.VertexType is VertexType.PNCH2 or VertexType.PCCH2H4);
    }

    public static void SetTexture(RenderableGeometry geometry, RenderableTexture? texture)
    {
        geometry.RenderableTextures = texture == null ? [] : [texture];
        geometry.RenderableTexturesHD = new RenderableTexture?[geometry.RenderableTextures.Length];
        geometry.TextureParamHashes = texture == null ? [] : [ShaderParamNames.DiffuseSampler];
        geometry.Changed();
    }

    public static void SetTextures(RenderableGeometry geometry, params (ShaderParamNames Name, RenderableTexture? Texture)[] textures)
    {
        geometry.RenderableTextures = [.. textures.Select(texture => texture.Texture)];
        geometry.RenderableTexturesHD = new RenderableTexture?[textures.Length];
        geometry.TextureParamHashes = [.. textures.Select(texture => texture.Name)];
        geometry.Changed();
    }

    /// <summary>Sixteen boxes around a place.</summary>
    public static RenderableInstanceBatchInst Grass(Device device, Vector3 centre, float size = 0.4f)
    {
        const uint grassBatch = 916743331;
        var batch = new YmapGrassInstanceBatch
        {
            Batch = new rage__fwGrassInstanceListDef { ScaleRange = Vector3.One, lodDist = 200, LodFadeStartDist = 100, LodInstFadeRange = 1 },
            Position = centre,
            AABBMin = centre - 1,
            AABBMax = centre + 1,
            Instances = [.. Enumerable.Range(0, 16).Select(i => new rage__fwGrassInstanceListDef__InstanceData
            {
                Position = new ArrayOfUshorts3 { u0 = (ushort)(i % 4 * 20000), u1 = 30000, u2 = (ushort)(i / 4 * 20000) },
                NormalX = 128,
                NormalY = 128,
                Scale = 255,
                Ao = 200,
            })],
        };
        var renderable = new RenderableInstanceBatch();
        renderable.Init(batch);
        renderable.Load(device);
        return new RenderableInstanceBatchInst { Batch = renderable, Renderable = Create(device, Box(device, VertexType.PNCCT, shader: grassBatch, size: size)) };
    }

    /// <summary>A texture that has not been loaded yet.</summary>
    public static RenderableTexture Loading()
    {
        var result = new RenderableTexture();
        result.Init(new Texture { Width = 16, Height = 16, Levels = 1 });
        return result;
    }

    /// <summary>A texture with holes in it, which are elsewhere for each seed.</summary>
    /// <param name="grey">False for noise in all four channels.</param>
    /// <param name="levels">Each has noise of its own, so that a wrong one shows.</param>
    /// <param name="solid">Without the holes, and known for that.</param>
    public static unsafe RenderableTexture Texture(Device device, int seed, bool grey = true, int size = 16, int levels = 1, bool solid = false)
    {
        var random = new Random(seed);
        var pixels = new uint[size * size * 2];
        for (var i = 0; i < pixels.Length; i++)
        {
            pixels[i] = (grey ? (uint)random.Next(256) << 24 | 0x808080 : (uint)random.NextInt64(1L << 32)) | (solid ? 0xFF000000 : 0);
        }
        fixed (uint* data = pixels)
        {
            var first = (IntPtr)data;
            var texture = new Texture2D(device, new Texture2DDescription
            {
                Width = size,
                Height = size,
                MipLevels = levels,
                ArraySize = 1,
                Format = Format.R8G8B8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                BindFlags = BindFlags.ShaderResource,
            }, [.. Enumerable.Range(0, levels).Select(level => new DataBox(first + (level == 0 ? 0 : size * size * 4 + level * 64), (size >> level) * 4, (size >> level) * (size >> level) * 4))]);
            var result = new RenderableTexture { Texture2D = texture, IsSolid = solid, ShaderResourceView = new ShaderResourceView(device, texture), IsLoaded = true };
            result.Init(new Texture { Width = (ushort)size, Height = (ushort)size, Levels = 1 });
            return result;
        }
    }
}
