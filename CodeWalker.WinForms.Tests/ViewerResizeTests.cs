using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;
using CodeWalker.Forms;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using Xunit;
using Size = System.Drawing.Size;

namespace CodeWalker.WinForms.Tests;

public class ViewerResizeTests
{
    private static readonly Dictionary<string, Func<Form>> Viewers = new()
    {
        ["World"] = () => new WorldForm(),
        ["Model"] = () => new ModelForm(),
        ["Peds"] = () => new PedsForm(),
        ["Vehicles"] = () => new VehicleForm(),
        ["Particles"] = () => new ParticleViewportHost(),
    };

    public static TheoryData<string> Names() => new(Viewers.Keys);

    // the same calls as every viewer, without the game files they need to start
    private sealed class View : Form, DXForm
    {
        public readonly Renderer Renderer;
        public volatile int Frames;

        public View()
        {
            Renderer = new Renderer(this, GameFileCacheFactory.Create());
        }

        public Form Form => this;
        public void InitScene(Device device) => Renderer.DeviceCreated(device, ClientSize.Width, ClientSize.Height);
        public void CleanupScene() => Renderer.DeviceDestroyed();
        public void BuffersResized(int w, int h) => Renderer.BuffersResized(w, h);
        public bool ConfirmQuit() => true;

        public void RenderScene(DeviceContext context)
        {
            Renderer.BeginRender(context);
            Renderer.RenderQueued();
            Renderer.RenderFinalPass();
            Renderer.EndRender();
            Frames++;
        }
    }

    // Windows sizes a viewer between its constructor, which creates the device, and its Load event, which creates the
    // shaders: for example when it is placed on a screen with another scale.
    [Theory]
    [MemberData(nameof(Names))]
    public void AViewerCanBeResizedBeforeItIsShown(string name) => StaThread.Run(() =>
    {
        using var form = Viewers[name]();
        using var graphics = new ViewerGraphics(form);
        var renderer = (Renderer)Field(form, "Renderer")!;
        foreach (var size in new[] { new Size(901, 503), new Size(640, 377) })
        {
            form.ClientSize = size;
            AssertBuffers(renderer.DXMan, form.ClientSize);
        }
        Assert.False(renderer.DXMan.HasFailed);
    });

    [Fact]
    public void AViewResizedBeforeItStartsUsesTheNewSize() => StaThread.Run(() =>
    {
        using var view = new View();
        Assert.True(view.Renderer.Init());
        view.ClientSize = new Size(901, 503);
        Assert.False(view.Renderer.DXMan.HasFailed);

        view.Renderer.Start();
        PumpUntil(() => view.Frames > 2 || view.Renderer.DXMan.HasFailed);
        AssertSizes(view, new Size(901, 503));

        view.ClientSize = new Size(640, 377);
        var frames = view.Frames;
        PumpUntil(() => view.Frames > frames + 2 || view.Renderer.DXMan.HasFailed);
        AssertSizes(view, new Size(640, 377));
        Assert.Null(view.Renderer.shaders.GpuScene);
        view.Close();
    });

    [Theory]
    [MemberData(nameof(Names))]
    public void OnlyTheWorldLetsTheGpuFindShadowCasters(string name) => StaThread.Run(() =>
    {
        using var form = Viewers[name]();
        using var graphics = new ViewerGraphics(form);
        Assert.Equal(name == "World", Field(Field(form, "Renderer")!, "gpuDriven"));
    });

    private static void AssertSizes(View view, Size size)
    {
        var renderer = view.Renderer;
        Assert.False(renderer.DXMan.HasFailed, view.Controls.Count > 0 ? view.Controls[0].Text : null);
        Assert.Equal(size, view.ClientSize);
        AssertBuffers(renderer.DXMan, size);
        Assert.Equal(size.Width, renderer.camera.Width);
        Assert.Equal(size.Height, renderer.camera.Height);
        Assert.Equal((float)size.Width / size.Height, renderer.camera.AspectRatio);
        Assert.Equal(size.Width, Field(renderer.shaders, "Width"));
        Assert.Equal(size.Height, Field(renderer.shaders, "Height"));
        var scene = Assert.IsType<PostProcessor>(renderer.shaders.HDR);
        Assert.Equal(size.Width, Field(scene, "Width"));
        Assert.Equal(size.Height, Field(scene, "Height"));
    }

    private static void AssertBuffers(DXManager manager, Size size)
    {
        Assert.Equal(size.Width, manager.backbuffer!.Description.Width);
        Assert.Equal(size.Height, manager.backbuffer.Description.Height);
    }

    private static object? Field(object target, string name)
    {
        return target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(target);
    }

    private static void PumpUntil(Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (!done() && clock.Elapsed.TotalSeconds < 30)
        {
            Application.DoEvents();
            Thread.Sleep(1);
        }
        Assert.True(done());
    }
}
