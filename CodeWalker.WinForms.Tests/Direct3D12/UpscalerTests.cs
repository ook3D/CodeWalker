using System.Reflection;
using System.Runtime.InteropServices;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using CodeWalker.World;
using SharpDX;
using SharpDX.Direct3D;
using Vortice.DXGI;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;
using Device = CodeWalker.Rendering.Direct3D12.Device;
using Format = CodeWalker.Rendering.Direct3D12.Format;
using MapFlags = CodeWalker.Rendering.Direct3D12.MapFlags;
using Matrix = SharpDX.Matrix;
using Quaternion = SharpDX.Quaternion;
using Vector3 = SharpDX.Vector3;
using Vector4 = SharpDX.Vector4;

namespace CodeWalker.WinForms.Tests.Direct3D12;

public enum Gpu
{
    First,
    Nvidia = 0x10DE,
    Amd = 0x1002,
}

/// <summary>Runs a test with an upscaler on a GPU, or says why this machine cannot. Loads nothing but DXGI to find out.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class UpscalerDataAttribute : DataAttribute
{
    internal static readonly Lazy<(int Vendor, string Name)[]> adapters = new(GetAdapters);

    private readonly UpscalerType type;
    private readonly Gpu gpu;

    public UpscalerDataAttribute(UpscalerType type, Gpu gpu)
    {
        this.type = type;
        this.gpu = gpu;
        Skip = GetProblem();
    }

    public override IEnumerable<object[]> GetData(MethodInfo testMethod)
    {
        yield return [type, gpu];
    }

    private string? GetProblem()
    {
        string[] libraries = type == UpscalerType.Dlss
            ? ["CodeWalker.DLSS.dll", "nvngx_dlss.dll"]
            : ["CodeWalker.FSR.dll", "amd_fidelityfx_loader_dx12.dll", "amd_fidelityfx_upscaler_dx12.dll"];
        if (libraries.FirstOrDefault(name => !File.Exists(Path.Combine(AppContext.BaseDirectory, name))) is { } missing)
        {
            return $"{missing} is missing. Build CodeWalker.{type.ToString().ToUpperInvariant()} as Release x64 before the tests.";
        }
        if (type == UpscalerType.Dlss && !adapters.Value.Any(adapter => adapter.Vendor == (int)gpu && adapter.Name.Contains("RTX")))
        {
            return "There is no NVIDIA RTX GPU.";
        }
        var vendor = adapters.Value.Select(adapter => adapter.Vendor).FirstOrDefault(vendor => gpu == Gpu.First || vendor == (int)gpu);
        return vendor == 0 ? $"There is no GPU of this kind: {gpu}." : HardwareGuard.IsWanted(vendor) ? null : $"This run leaves out {gpu}.";
    }

    private static (int, string)[] GetAdapters()
    {
        var found = new List<(int, string)>();
        using var factory = DXGI.CreateDXGIFactory2<IDXGIFactory4>(false);
        for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++)
        {
            using (adapter)
            {
                var description = adapter!.Description1;
                if ((description.Flags & AdapterFlags.Software) == 0)
                {
                    found.Add(((int)description.VendorId, description.Description));
                }
            }
        }
        return [.. found];
    }
}

/// <summary>
/// The real DLSS and FSR on the GPUs of this machine, off screen. A wall with a fine pattern is drawn at the render
/// resolution as the renderer would do it, and the result compared with the same wall drawn at the output resolution.
/// </summary>
[Collection(Direct3D12Collection.Name)]
public sealed class UpscalerTests(ITestOutputHelper output)
{
    private static readonly Size2 usual = new(1280, 720);

    private static UpscaleMode GetMode(UpscalerType type, UpscaleQuality quality)
    {
        return Enum.GetValues<UpscaleMode>().Single(mode => mode != UpscaleMode.Off && mode.GetUpscaler() == type && mode.GetQuality() == quality);
    }

    /// <summary>A window's worth of device, upscaler and scene.</summary>
    private sealed class View : IDisposable
    {
        private const string Vertices = """
            float4 main(uint id : SV_VertexID) : SV_Position
            {
                return float4(float2((id << 1) & 2, id & 2) * float2(2, -2) + float2(-1, 1), 0.5, 1);
            }
            """;

        // Vectors go on the left, as in the shaders of the renderer. Positions are relative to the camera.
        private const string Wall = """
            cbuffer Scene : register(b0) { float4x4 viewProj; float4x4 viewProjInv; float3 camera; float samples; float2 size; };
            float3 Pattern(float2 p)
            {
                float rings = 0.5 + 0.5 * sin(length(p) * 36);
                float bars = 0.5 + 0.5 * sin((p.x * 2 + p.y) * 18);
                float3 colour = float3(0.1 + 0.6 * rings, 0.1 + 0.6 * bars, 0.3 + 0.2 * sin(p.x) * sin(p.y));
                return any(abs(p - float2(4, 3)) > float2(2, 1)) ? colour : float3(3, 2, 1);
            }
            float4 main(float4 position : SV_Position, out float depth : SV_Depth) : SV_Target
            {
                float3 sum = 0;
                float3 hit;
                for (int i = 0; i < samples * samples; i++)
                {
                    float2 pixel = position.xy + (float2(i % (int)samples, i / (int)samples) + 0.5) / samples - 0.5;
                    float4 ray = mul(float4(pixel / size * float2(2, -2) + float2(-1, 1), 1, 1), viewProjInv);
                    hit = ray.xyz / ray.w;
                    hit *= (20 - camera.z) / hit.z;
                    sum += Pattern(hit.xy + camera.xy);
                }
                float4 clip = mul(float4(hit, 1), viewProj);
                depth = clip.z / clip.w;
                return float4(sum / (samples * samples), 1);
            }
            """;

        [StructLayout(LayoutKind.Sequential)]
        private struct SceneVars
        {
            public Matrix ViewProj;
            public Matrix ViewProjInv;
            public Vector3 Camera;
            public float Samples;
            public Vector4 Size;
        }

        public readonly Device Device;
        public readonly SceneUpscaler Upscaler;
        public readonly DeviceContext Context;
        private readonly VertexShader vertices;
        private readonly PixelShader wall;
        private readonly GpuVarsBuffer<SceneVars> vars;
        private readonly RasterizerState solid;
        private readonly DepthStencilState always;
        private readonly Camera camera = new(10, 0.005f, 1.0f);
        private GpuTexture? scene;

        public View(Gpu gpu, UpscaleMode mode)
        {
            Device = CreateDevice(gpu);
            Context = Device.ImmediateContext;
            Assert.True(SceneUpscaler.IsSupported(mode.GetUpscaler(), Device));
            Upscaler = SceneUpscaler.Create(Device, mode) ?? throw new InvalidOperationException($"{mode.GetName()} does not start on {Device.Adapter.Description}.");
            vertices = new VertexShader(Device, SceneShaders.Compile(Vertices, "vs_5_0"));
            wall = new PixelShader(Device, SceneShaders.Compile(Wall, "ps_5_0"));
            vars = new GpuVarsBuffer<SceneVars>(Device);
            solid = new RasterizerState(Device, new RasterizerStateDescription { FillMode = FillMode.Solid, CullMode = CullMode.None });
            var description = DepthStencilStateDescription.Default();
            description.DepthComparison = Comparison.Always;
            always = new DepthStencilState(Device, description);
        }

        private Camera MoveCamera(Size2 size, float x)
        {
            camera.OnWindowResize(size.Width, size.Height);
            camera.SetAuthoredPose(new Vector3(x, 0, 0), Quaternion.Identity);
            camera.Update(1 / 60f);
            return camera;
        }

        private void DrawWall(GpuTexture target, Camera from, Size2 size, int samples)
        {
            vars.Vars.ViewProj = Matrix.Transpose(from.ViewProjMatrix);
            vars.Vars.ViewProjInv = Matrix.Transpose(from.ViewProjInvMatrix);
            vars.Vars.Camera = from.Position;
            vars.Vars.Samples = samples;
            vars.Vars.Size = new Vector4(size.Width, size.Height, 0, 0);
            vars.Update(Context);
            target.SetRenderTarget(Context);
            Context.Rasterizer.State = solid;
            Context.Rasterizer.SetViewport(0, 0, size.Width, size.Height);
            Context.OutputMerger.BlendState = null;
            Context.OutputMerger.DepthStencilState = always;
            Context.InputAssembler.InputLayout = null;
            Context.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
            Context.VertexShader.Set(vertices);
            Context.PixelShader.Set(wall);
            vars.SetPSCBuffer(Context, 0);
            Context.Draw(3, 0);
        }

        /// <summary>One frame as the renderer draws it, up to the overlays. It is only recorded.</summary>
        public void Draw(Size2 size, float x = 0)
        {
            Assert.True(Upscaler.BeginFrame(Context, size.Width, size.Height));
            var render = Upscaler.RenderSize;
            if (scene?.Texture!.Description.Width != render.Width || scene.Texture.Description.Height != render.Height)
            {
                scene?.Dispose();
                scene = new GpuTexture(Device, render.Width, render.Height, Format.R16G16B16A16_Float, 1, 0, true, Format.D32_Float);
            }
            DrawWall(scene, Upscaler.GetSceneCamera(MoveCamera(size, x)), render, 1);
            Assert.True(Upscaler.Upscale(Context, scene, 1 / 60f));
        }

        /// <summary>Hands the frame to the GPU, and waits as the window does: for the frame before.</summary>
        public void Present()
        {
            Context.Submit();
            Device.EndFrame();
        }

        public void DrawFrames(int count, Size2 size, float x = 0, float step = 0)
        {
            for (var i = 0; i < count; i++)
            {
                Draw(size, x + i * step);
                Present();
            }
        }

        public Vector4[] ReadOutput() => Read(Upscaler.Output!.Texture!);

        /// <summary>What there is to see from the last position, without upscaling or aliasing.</summary>
        public Vector4[] DrawExpected(Size2 size)
        {
            using var target = new Owned(new GpuTexture(Device, size.Width, size.Height, Format.R16G16B16A16_Float, 1, 0, true, Format.D32_Float));
            DrawWall(target.Texture, camera, size, 8);
            return Read(target.Texture.Texture!);
        }

        /// <summary>The same with nothing better than a bilinear filter.</summary>
        public Vector4[] DrawStretched(Size2 size)
        {
            var render = Upscaler.RenderSize;
            using var target = new Owned(new GpuTexture(Device, render.Width, render.Height, Format.R16G16B16A16_Float, 1, 0, true, Format.D32_Float));
            DrawWall(target.Texture, camera, render, 1);
            var pixels = Read(target.Texture.Texture!);
            Vector4 At(int x, int y) => pixels[Math.Clamp(y, 0, render.Height - 1) * render.Width + Math.Clamp(x, 0, render.Width - 1)];
            return Enumerable.Range(0, size.Width * size.Height).Select(i =>
            {
                var x = (i % size.Width + 0.5f) * render.Width / size.Width - 0.5f;
                var y = (i / size.Width + 0.5f) * render.Height / size.Height - 0.5f;
                var (left, top) = ((int)MathF.Floor(x), (int)MathF.Floor(y));
                return Vector4.Lerp(Vector4.Lerp(At(left, top), At(left + 1, top), x - left), Vector4.Lerp(At(left, top + 1), At(left + 1, top + 1), x - left), y - top);
            }).ToArray();
        }

        private Vector4[] Read(Texture2D texture)
        {
            var description = texture.Description;
            description.Usage = ResourceUsage.Staging;
            description.BindFlags = BindFlags.None;
            description.CpuAccessFlags = CpuAccessFlags.Read;
            using var staging = new Texture2D(Device, description);
            Context.CopyResource(texture, staging);
            var box = Context.MapSubresource(staging, 0, MapMode.Read, MapFlags.None);
            var pixels = new Vector4[description.Width * description.Height];
            var row = new short[description.Width * 4];
            for (var y = 0; y < description.Height; y++)
            {
                Marshal.Copy(box.DataPointer + y * box.RowPitch, row, 0, row.Length);
                for (var x = 0; x < description.Width; x++)
                {
                    pixels[y * description.Width + x] = new Vector4(ToFloat(row[x * 4]), ToFloat(row[x * 4 + 1]), ToFloat(row[x * 4 + 2]), 1);
                }
            }
            Context.UnmapSubresource(staging, 0);
            return pixels;
        }

        private static float ToFloat(short half) => (float)BitConverter.Int16BitsToHalf(half);

        public void Dispose()
        {
            Dispose(null);
        }

        public void Dispose(Action? beforeDevice)
        {
            Upscaler.Dispose();
            scene?.Dispose();
            always.Dispose();
            solid.Dispose();
            vars.Dispose();
            wall.Dispose();
            vertices.Dispose();
            beforeDevice?.Invoke();
            Device.Dispose();
        }
    }

    private sealed class Owned(GpuTexture texture) : IDisposable
    {
        public readonly GpuTexture Texture = texture;

        public void Dispose() => Texture.Dispose();
    }

    private static Device CreateDevice(Gpu gpu)
    {
        HardwareGuard.Check((int)gpu);
        return new Device(DriverType.Hardware, DeviceCreationFlags.Debug, 65536, DescriptorRing.MaximumSize, adapter => gpu == Gpu.First || adapter.VendorId == (uint)gpu);
    }

    /// <summary>The mean error of a channel. Fails for a picture with holes in it.</summary>
    private static float GetError(Vector4[] expected, Vector4[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        Assert.All(actual, pixel => Assert.True(float.IsFinite(pixel.X + pixel.Y + pixel.Z)));
        return expected.Zip(actual, (a, b) => (Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Z - b.Z)) / 3).Average();
    }

    private void CheckOutput(View view, Size2 size, string what, bool moving = false)
    {
        var expected = view.DrawExpected(size);
        var error = GetError(expected, view.ReadOutput());
        var stretched = GetError(expected, view.DrawStretched(size));
        output.WriteLine($"{view.Device.Adapter.Description}, {view.Upscaler.Description}, {view.Upscaler.RenderSize.Width}x{view.Upscaler.RenderSize.Height} to {size.Width}x{size.Height}, {what}: error {error:0.0000}, stretched {stretched:0.0000}");
        // With the jitter turned around on either axis, or left out, a still picture gets worse than a stretched one. A
        // moving one is always softer, at up to 0.07, and gets above 0.12 with the motion turned around or left out.
        var limit = moving ? 0.09f : stretched;
        Assert.True(error < limit, $"{what}: the error is {error} instead of less than {limit}.");
    }

    private static void CheckMessages(View view)
    {
        var messages = LayerTest.TakeMessages(view.Device);
        Assert.True(messages.Count == 0, string.Join(Environment.NewLine, messages.Distinct().Take(5)));
    }

    [Theory]
    [UpscalerData(UpscalerType.Dlss, Gpu.Nvidia)]
    [UpscalerData(UpscalerType.Fsr, Gpu.First)]
    [UpscalerData(UpscalerType.Fsr, Gpu.Amd)]
    public void SceneIsSharperThroughEveryChange(UpscalerType type, Gpu gpu)
    {
        using var view = new View(gpu, GetMode(type, UpscaleQuality.Quality));
        view.DrawFrames(40, usual);
        CheckOutput(view, usual, "still");
        view.DrawFrames(30, usual, 0, 0.05f);
        CheckOutput(view, usual, "moving", true);
        view.Upscaler.Reset();
        view.DrawFrames(40, usual, 50); // somewhere else
        CheckOutput(view, usual, "after a cut");
        foreach (var size in new[] { new Size2(1000, 601), new Size2(1920, 1080) })
        {
            view.DrawFrames(40, size);
            CheckOutput(view, size, "resized");
        }
        foreach (var quality in new[] { UpscaleQuality.Balanced, UpscaleQuality.Performance })
        {
            view.Upscaler.SetMode(GetMode(type, quality));
            view.DrawFrames(40, usual);
            CheckOutput(view, usual, quality.ToString());
        }
        CheckMessages(view);
    }

    [Theory]
    [UpscalerData(UpscalerType.Dlss, Gpu.Nvidia)]
    [UpscalerData(UpscalerType.Fsr, Gpu.First)]
    [UpscalerData(UpscalerType.Fsr, Gpu.Amd)]
    public void DrawingAfterwardsIsNotAffected(UpscalerType type, Gpu gpu)
    {
        using var view = new View(gpu, GetMode(type, UpscaleQuality.Quality));
        Part[] DrawScene(string name)
        {
            using var scene = new ParityScenes(view.Device);
            return ParityScenes.All[name](scene);
        }
        foreach (var name in ParityScenes.All.Keys)
        {
            var before = DrawScene(name);
            view.Draw(usual); // and nothing submitted, so the scene goes into the same command list
            var after = DrawScene(name);
            Assert.Equal(before.Select(part => part.Data), after.Select(part => part.Data));
        }
        CheckMessages(view);
    }

    [Theory]
    [UpscalerData(UpscalerType.Dlss, Gpu.Nvidia)]
    [UpscalerData(UpscalerType.Fsr, Gpu.First)]
    [UpscalerData(UpscalerType.Fsr, Gpu.Amd)]
    public void EverythingCanGoWhileTheGpuIsBusy(UpscalerType type, Gpu gpu)
    {
        var view = new View(gpu, GetMode(type, UpscaleQuality.Quality));
        var modes = Enum.GetValues<UpscaleQuality>().Select(quality => GetMode(type, quality)).ToArray();
        for (var i = 0; i < 6; i++)
        {
            view.Draw(usual);
            view.Context.Submit();
            view.Upscaler.SetMode(modes[i % modes.Length]); // lets go of what that frame uses
        }
        view.Draw(new Size2(1920, 1080));
        view.Context.Submit();
        view.Dispose(() => CheckMessages(view));
    }

    [Theory]
    [UpscalerData(UpscalerType.Dlss, Gpu.Nvidia)]
    [UpscalerData(UpscalerType.Fsr, Gpu.First)]
    [UpscalerData(UpscalerType.Fsr, Gpu.Amd)]
    public void WindowsDoNotDisturbEachOther(UpscalerType type, Gpu gpu)
    {
        using var stays = new View(gpu, GetMode(type, UpscaleQuality.Quality));
        var closes = new View(gpu, GetMode(type, UpscaleQuality.Performance));
        var other = Task.Factory.StartNew(() =>
        {
            closes.DrawFrames(30, new Size2(1000, 600));
            closes.Dispose();
            for (var i = 0; i < 3; i++) // opened and closed while the first one draws
            {
                using var next = new View(gpu, GetMode(type, UpscaleQuality.Balanced));
                next.DrawFrames(3, new Size2(800, 600));
            }
        }, TaskCreationOptions.LongRunning);
        while (!other.IsCompleted)
        {
            stays.DrawFrames(5, usual);
        }
        other.GetAwaiter().GetResult();
        stays.DrawFrames(40, usual);
        CheckOutput(stays, usual, "after others closed");
        CheckMessages(stays);
    }

    [Theory]
    [UpscalerData(UpscalerType.Dlss, Gpu.Nvidia)]
    [UpscalerData(UpscalerType.Fsr, Gpu.First)]
    [UpscalerData(UpscalerType.Fsr, Gpu.Amd)]
    public void TooSmallWindowsAreLeftAlone(UpscalerType type, Gpu gpu)
    {
        using var view = new View(gpu, GetMode(type, UpscaleQuality.Performance));
        foreach (var size in new[] { new Size2(1, 1), new Size2(50, 200), new Size2(200, 40) })
        {
            Assert.False(view.Upscaler.BeginFrame(view.Context, size.Width, size.Height));
        }
        view.DrawFrames(3, usual);
        CheckMessages(view);
    }

    /// <summary>The view then reports the device, and not that the upscaler failed.</summary>
    [Theory]
    [UpscalerData(UpscalerType.Dlss, Gpu.Nvidia)]
    [UpscalerData(UpscalerType.Fsr, Gpu.First)]
    [UpscalerData(UpscalerType.Fsr, Gpu.Amd)]
    public void ALostDeviceIsReportedAndANewOneWorks(UpscalerType type, Gpu gpu)
    {
        using (var view = new View(gpu, GetMode(type, UpscaleQuality.Quality)))
        {
            view.DrawFrames(3, usual);
            using var expected = HardwareGuard.ExpectLoss();
            using (var native = view.Device.Native.QueryInterface<Vortice.Direct3D12.ID3D12Device5>())
            {
                native.RemoveDevice();
            }
            Assert.Throws<DeviceLostException>(() => view.DrawFrames(3, usual));
            Assert.Throws<DeviceLostException>(() => view.DrawFrames(1, new Size2(1000, 600)));
            Assert.Throws<DeviceLostException>(() => SceneUpscaler.Create(view.Device, view.Upscaler.Mode));
        }
        using var next = new View(gpu, GetMode(type, UpscaleQuality.Quality));
        next.DrawFrames(40, usual);
        CheckOutput(next, usual, "on a new device");
    }

    [Theory]
    [UpscalerData(UpscalerType.Fsr, Gpu.Amd)]
    public void DlssIsNotOfferedOnOtherGpus(UpscalerType type, Gpu gpu)
    {
        using var device = CreateDevice(gpu);
        Assert.False(SceneUpscaler.IsSupported(UpscalerType.Dlss, device));
        Assert.Null(SceneUpscaler.Create(device, UpscaleMode.DlssQuality));
        Assert.True(SceneUpscaler.IsSupported(type, device));
    }

    [Fact]
    public void TheSoftwareAdapterHasNoUpscalers()
    {
        using var device = new Device(DriverType.Warp, DeviceCreationFlags.Debug);
        Assert.Equal([UpscaleMode.Off], UpscaleModes.GetAvailable(type => SceneUpscaler.IsSupported(type, device)));
        Assert.Equal([UpscaleMode.Off], UpscaleModes.GetAvailable(type => SceneUpscaler.IsSupported(type, null)));
    }
}
