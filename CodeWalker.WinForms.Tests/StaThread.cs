using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows.Forms;
using CodeWalker.Rendering;

namespace CodeWalker.WinForms.Tests;

internal static class StaThread
{
    public static void Run(Action action)
    {
        Direct3D12.HardwareGuard.Check(0); // a window may draw
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}

/// <summary>
/// Frees the graphics device, and everything made on it, of a viewer that a test makes but never closes, which is when
/// the viewer would do it. DLSS does not start for as long as the process still has a lost device on the same GPU.
/// </summary>
internal sealed class ViewerGraphics(Form viewer) : IDisposable
{
    public void Dispose()
    {
        var renderer = viewer.GetType().GetField("Renderer", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(viewer);
        var graphics = ((Renderer)renderer!).DXMan;
        typeof(DXManager).GetMethod("Cleanup", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(graphics, null);
    }
}
