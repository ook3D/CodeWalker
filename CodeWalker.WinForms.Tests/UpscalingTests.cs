using System.Reflection;
using System.Xml.Linq;
using CodeWalker.Properties;
using CodeWalker.Rendering;
using CodeWalker.World;
using SharpDX;
using SharpDX.Direct3D;
using CodeWalker.Rendering.Direct3D12;
using Xunit;
using Device = CodeWalker.Rendering.Direct3D12.Device;
using Point = SharpDX.Point;

namespace CodeWalker.WinForms.Tests;

public class UpscalingTests
{
    [Fact]
    public void ModeNamesRoundTrip()
    {
        Assert.Equal(["Off", "DLSS Quality", "DLSS Balanced", "DLSS Performance", "FSR Quality", "FSR Balanced", "FSR Performance"],
            Enum.GetValues<UpscaleMode>().Select(mode => mode.GetName()));
        foreach (var mode in Enum.GetValues<UpscaleMode>())
        {
            Assert.Equal(mode, UpscaleModes.Parse(mode.GetName()));
        }
        Assert.Equal(UpscaleMode.Off, UpscaleModes.Parse("something from a newer version"));
        Assert.Equal(UpscaleMode.Off, UpscaleModes.Parse(""));
    }

    [Theory]
    [InlineData(UpscaleMode.DlssQuality, UpscalerType.Dlss, UpscaleQuality.Quality)]
    [InlineData(UpscaleMode.DlssPerformance, UpscalerType.Dlss, UpscaleQuality.Performance)]
    [InlineData(UpscaleMode.FsrQuality, UpscalerType.Fsr, UpscaleQuality.Quality)]
    [InlineData(UpscaleMode.FsrBalanced, UpscalerType.Fsr, UpscaleQuality.Balanced)]
    public void ModeIsAnUpscalerAndAQuality(UpscaleMode mode, UpscalerType upscaler, UpscaleQuality quality)
    {
        Assert.Equal(upscaler, mode.GetUpscaler());
        Assert.Equal(quality, mode.GetQuality());
    }

    [Fact]
    public void OnlySupportedUpscalersAreOffered()
    {
        Assert.Equal([UpscaleMode.Off], UpscaleModes.GetAvailable(_ => false));
        Assert.Equal([UpscaleMode.Off, UpscaleMode.FsrQuality, UpscaleMode.FsrBalanced, UpscaleMode.FsrPerformance],
            UpscaleModes.GetAvailable(type => type == UpscalerType.Fsr));
        Assert.Equal(7, UpscaleModes.GetAvailable(_ => true).Length);
    }

    [Theory]
    [InlineData(UpscaleMode.Off, UpscaleMode.DlssQuality, UpscaleMode.DlssQuality)] //DLSS can't run here, so keep it for where it can
    [InlineData(UpscaleMode.FsrBalanced, UpscaleMode.DlssQuality, UpscaleMode.FsrBalanced)]
    [InlineData(UpscaleMode.Off, UpscaleMode.FsrQuality, UpscaleMode.Off)] //turned off by the user
    [InlineData(UpscaleMode.Off, UpscaleMode.Off, UpscaleMode.Off)]
    public void SavingKeepsAModeThisSystemCannotRun(UpscaleMode selected, UpscaleMode saved, UpscaleMode expected)
    {
        Assert.Equal(expected, UpscaleModes.GetModeToSave(selected, saved, UpscaleModes.GetAvailable(type => type == UpscalerType.Fsr)));
    }

    [Theory]
    [InlineData(null, "Off")]
    [InlineData("Off", "Off")]
    [InlineData("Quality", "DLSS Quality")]
    [InlineData("Performance", "DLSS Performance")]
    public void OldDlssSettingCarriesOver(string? dlss, string expected)
    {
        var settings = new XElement("Settings");
        if (dlss != null)
        {
            settings.Add(new XElement("DLSS", dlss));
        }
        WithSettings(settings, () =>
        {
            Assert.Equal(expected, Settings.Default.Upscaling);
            Settings.Default.Upscaling = "FSR Quality";
            Assert.Equal("FSR Quality", Settings.Default.Upscaling); //wins from the old one, also when that is still there
            Settings.Default.Upscaling = "Off";
            Assert.Equal("Off", Settings.Default.Upscaling);
        });
    }

    private static void WithSettings(XElement settings, Action test)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var document = typeof(SettingsManager).GetField("_doc", flags)!;
        var loaded = typeof(SettingsManager).GetField("_loaded", flags)!;
        var before = (document.GetValue(null), loaded.GetValue(null));
        try
        {
            document.SetValue(null, new XDocument(settings));
            loaded.SetValue(null, true);
            test();
        }
        finally
        {
            document.SetValue(null, before.Item1);
            loaded.SetValue(null, before.Item2);
        }
    }

    [Theory]
    [InlineData(1280, 1920, 18, -1.585f)]
    [InlineData(960, 1920, 32, -2.0f)]
    [InlineData(1920, 1920, 8, -1.0f)]
    public void JitterCountAndMipBiasFollowTheScale(int renderWidth, int width, int jitterCount, float mipBias)
    {
        Assert.Equal(jitterCount, SceneUpscaler.GetJitterCount(renderWidth, width));
        Assert.Equal(mipBias, SceneUpscaler.GetMipBias(renderWidth, width), 0.001f);
    }

    [Fact]
    public void JitterCoversThePixelEvenly()
    {
        var offsets = Enumerable.Range(0, 32).Select(SceneUpscaler.GetJitter).ToArray();
        Assert.Equal(32, offsets.Distinct().Count());
        Assert.All(offsets, offset => Assert.True((Math.Abs(offset.X) <= 0.5f) && (Math.Abs(offset.Y) <= 0.5f) && (offset != Vector2.Zero)));
        Assert.Equal(0.0f, offsets.Average(offset => offset.X), 0.03f);
        Assert.Equal(0.0f, offsets.Average(offset => offset.Y), 0.03f);
    }

    [Fact]
    public void UpscalerThatCannotStartTurnsOffAndSaysWhich()
    {
        using var device = new Device(DriverType.Warp, DeviceCreationFlags.None); //neither runs on the software renderer
        var shaders = new ShaderManager(device, new DXManager());
        try
        {
            var failed = new List<UpscalerType>();
            shaders.UpscalerFailed += (type, started) =>
            {
                Assert.False(started);
                failed.Add(type);
            };
            var apply = typeof(ShaderManager).GetMethod("ApplyUpscaleMode", BindingFlags.Instance | BindingFlags.NonPublic)!;
            foreach (var mode in new[] { UpscaleMode.FsrQuality, UpscaleMode.DlssBalanced })
            {
                Assert.Null(SceneUpscaler.Create(device, mode));
                shaders.UpscaleMode = mode;
                apply.Invoke(shaders, null);
                Assert.Equal(UpscaleMode.Off, shaders.UpscaleMode);
            }
            apply.Invoke(shaders, null);
            Assert.Equal([UpscalerType.Fsr, UpscalerType.Dlss], failed);
        }
        finally
        {
            shaders.Dispose();
        }
    }

    [Fact]
    public void HistoryIsDroppedOnlyWhenTheViewJumps()
    {
        using var device = new Device(DriverType.Warp, DeviceCreationFlags.None);
        using var upscaler = new FakeUpscaler(device);
        upscaler.Render(1280, 720, Vector3.Zero);
        upscaler.Render(1280, 720, new Vector3(5, 0, 0));
        upscaler.Render(1280, 720, new Vector3(500, 0, 0)); //teleport
        upscaler.Render(1280, 720, new Vector3(501, 0, 0));
        upscaler.Reset();
        upscaler.Render(1280, 720, new Vector3(501, 0, 0));
        upscaler.Render(1920, 1080, new Vector3(501, 0, 0)); //resized
        upscaler.Render(1920, 1080, new Vector3(501, 0, 0));
        upscaler.SetMode(UpscaleMode.FsrPerformance);
        upscaler.Render(1920, 1080, new Vector3(501, 0, 0));
        Assert.Equal([true, false, true, false, true, true, false, true], upscaler.Resets);
        Assert.Equal([new Size2(640, 360), new Size2(960, 540), new Size2(480, 270)], upscaler.Features);
        Assert.Equal(new Size2(1920, 1080), new Size2(upscaler.Output!.Texture!.Description.Width, upscaler.Output.Texture.Description.Height));
    }

    [Fact]
    public void FailureStopsUpscalingUntilTheSizeChanges()
    {
        using var device = new Device(DriverType.Warp, DeviceCreationFlags.None);
        using var upscaler = new FakeUpscaler(device);
        Assert.True(upscaler.Render(1280, 720, Vector3.Zero));
        upscaler.Works = false;
        Assert.True(upscaler.Render(1280, 720, Vector3.Zero));
        Assert.False(upscaler.Render(1280, 720, Vector3.Zero));
        upscaler.Works = true;
        Assert.True(upscaler.Render(1920, 1080, Vector3.Zero));
        Assert.False(upscaler.Render(1, 1, Vector3.Zero)); //no size to render at
        Assert.True(upscaler.Render(1280, 720, Vector3.Zero));
    }

    [Fact]
    public void FailedFrameShowsTheSceneInsteadOfNothing()
    {
        using var device = new Device(DriverType.Warp, DeviceCreationFlags.None);
        using var upscaler = new FakeUpscaler(device) { Works = false };
        Assert.True(upscaler.Render(1280, 720, Vector3.Zero));
        foreach (var point in new[] { new Point(0, 0), new Point(640, 360), new Point(1279, 719) })
        {
            var pixel = ReadPixel(device, upscaler.Output!.Texture!, point);
            Assert.Equal(FakeUpscaler.SceneColour.Red, (float)pixel[0], 0.01f);
            Assert.Equal(FakeUpscaler.SceneColour.Green, (float)pixel[1], 0.01f);
            Assert.Equal(FakeUpscaler.SceneColour.Blue, (float)pixel[2], 0.01f);
        }
    }

    private static System.Half[] ReadPixel(Device device, Texture2D texture, Point point)
    {
        var description = texture.Description;
        description.Usage = ResourceUsage.Staging;
        description.BindFlags = BindFlags.None;
        description.OptionFlags = ResourceOptionFlags.None;
        description.CpuAccessFlags = CpuAccessFlags.Read;
        using var staging = new Texture2D(device, description);
        device.ImmediateContext.CopyResource(texture, staging);
        var box = device.ImmediateContext.MapSubresource(staging, 0, MapMode.Read, CodeWalker.Rendering.Direct3D12.MapFlags.None);
        var bytes = new byte[8];
        System.Runtime.InteropServices.Marshal.Copy(box.DataPointer + (point.Y * box.RowPitch) + (point.X * 8), bytes, 0, 8);
        device.ImmediateContext.UnmapSubresource(staging, 0);
        return Enumerable.Range(0, 4).Select(i => BitConverter.ToHalf(bytes, i * 2)).ToArray();
    }

    [Fact]
    public void EveryFeatureIsReleased()
    {
        using var device = new Device(DriverType.Warp, DeviceCreationFlags.None);
        var upscaler = new FakeUpscaler(device);
        upscaler.Render(1280, 720, Vector3.Zero);
        upscaler.Render(1920, 1080, Vector3.Zero);
        upscaler.SetMode(UpscaleMode.FsrPerformance);
        upscaler.Render(1920, 1080, Vector3.Zero);
        upscaler.Dispose();
        Assert.Equal(upscaler.Features.Count, upscaler.Released);
        Assert.True(upscaler.HasShutDown);
    }

    private sealed class FakeUpscaler(Device device) : SceneUpscaler(device, UpscaleMode.FsrQuality)
    {
        public readonly List<bool> Resets = [];
        public readonly List<Size2> Features = [];
        public int Released;
        public bool HasShutDown;
        public bool Works = true;
        public static readonly Color4 SceneColour = new(0.25f, 0.5f, 0.75f, 1.0f);

        public bool Render(int width, int height, Vector3 position)
        {
            var context = device.ImmediateContext;
            if (!BeginFrame(context, width, height))
            {
                return false;
            }
            var camera = new Camera(10, 0.005f, 1.0f) { Position = position };
            GetSceneCamera(camera);
            var scene = new GpuTexture(device, RenderSize.Width, RenderSize.Height, Format.R16G16B16A16_Float, 1, 0, true, Format.D32_Float);
            scene.Clear(context, SceneColour);
            using var solid = new RasterizerState(device, new RasterizerStateDescription { FillMode = FillMode.Solid, CullMode = CullMode.Back, IsFrontCounterClockwise = true });
            context.Rasterizer.State = solid; //as ShaderManager does
            Assert.Equal(Works, Upscale(context, scene, 0.016f));
            scene.Dispose();
            return true;
        }

        protected override bool GetRenderSize(UpscaleQuality quality, Size2 output, out Size2 render)
        {
            int divisor = (quality == UpscaleQuality.Performance) ? 4 : 2;
            render = new Size2(output.Width / divisor, output.Height / divisor);
            return true;
        }

        protected override bool CreateFeature(DeviceContext context, UpscaleQuality quality, Size2 render, Size2 output)
        {
            Features.Add(render);
            return true;
        }

        protected override void ReleaseFeature() => Released++;

        protected override bool Evaluate(DeviceContext context, GpuTexture scene, Camera camera, Vector2 jitter, bool reset, float milliseconds)
        {
            Resets.Add(reset);
            return Works;
        }

        protected override void Shutdown() => HasShutDown = true;
    }
}
