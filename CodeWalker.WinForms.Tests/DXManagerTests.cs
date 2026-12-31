using System.Diagnostics;
using System.Windows.Forms;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using Xunit;

namespace CodeWalker.WinForms.Tests;

public class DXManagerTests
{
    private sealed class View : Form, DXForm
    {
        public Action<int> Draw = _ => { };
        public int Frames;
        public int Cleanups;
        public Thread? Thread;

        public Form Form => this;
        public void InitScene(Device device) { }
        public void CleanupScene() => Cleanups++;
        public void BuffersResized(int w, int h) { }
        public bool ConfirmQuit() => true;

        public void RenderScene(DeviceContext context)
        {
            Thread = Thread.CurrentThread;
            Draw(++Frames);
        }
    }

    private static void PumpUntil(Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (!done() && clock.Elapsed.TotalSeconds < 20)
        {
            Application.DoEvents();
            Thread.Sleep(1);
        }
        Assert.True(done());
    }

    private static Label? Message(Form form) => form.Controls.OfType<Label>().SingleOrDefault();

    [Fact]
    public void AStoppedViewSaysSoOnceAndCloses() => StaThread.Run(() =>
    {
        using var view = new View { Draw = _ => throw new InvalidOperationException("no such thing") };
        var manager = new DXManager();
        Assert.True(manager.Init(view, false));
        manager.Start();
        PumpUntil(() => Message(view) != null);

        Assert.True(manager.HasFailed);
        Assert.Contains("no such thing", Message(view)!.Text);
        Assert.True(view.Thread!.Join(1000));
        var frames = view.Frames;
        view.ClientSize = new System.Drawing.Size(500, 400); // a resize must not bring it back, or fail a second time
        Application.DoEvents();
        Assert.NotNull(Message(view));
        Assert.Equal(frames, view.Frames);

        view.Close();
        Assert.Equal(1, view.Cleanups);
    });

    [Fact]
    public void AFrameThatFailsNowAndThenDoesNotStopTheView() => StaThread.Run(() =>
    {
        using var view = new View
        {
            Draw = frame =>
            {
                if (frame % 4 != 0)
                {
                    throw new InvalidOperationException("only sometimes");
                }
            },
        };
        var manager = new DXManager();
        Assert.True(manager.Init(view, false));
        manager.Start();
        PumpUntil(() => view.Frames > 24);

        Assert.False(manager.HasFailed);
        Assert.Null(Message(view));
        view.Close();
        Assert.True(view.Thread!.Join(1000));
    });

    [Fact]
    public void FailuresAreExplained()
    {
        var start = DXManager.GetStartFailureText(new NotSupportedException("No graphics adapter supports Direct3D 12."));
        Assert.Contains("Windows 10", start);
        Assert.Contains("feature level 11_0", start);
        Assert.Contains("driver", start);
        Assert.Contains("No graphics adapter supports Direct3D 12.", start);

        var lost = DXManager.GetFailureText(new DeviceLostException(1, "the GPU stopped responding"));
        Assert.Contains("the GPU stopped responding", lost);
        Assert.Contains("restart CodeWalker", lost);
    }
}
