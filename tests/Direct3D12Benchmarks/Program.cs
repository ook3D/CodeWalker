using System.Diagnostics;
using System.Windows.Forms;
using SharpDX.Direct3D;

namespace Direct3D12Benchmarks;

/// <summary>CPU time per draw of the Direct3D 12 layer against Direct3D 11, in turns so that both see the same machine.</summary>
internal static class Program
{
    private const int Frames = 60;

    [STAThread]
    private static void Main(string[] args)
    {
        var rounds = args.Length > 0 ? int.Parse(args[0]) : 6;
        using var firstWindow = CreateWindow();
        using var secondWindow = CreateWindow();
        using var reference = new SharpDX.Direct3D11.Device(DriverType.Hardware);
        using var layer = new CodeWalker.Rendering.Direct3D12.Device(DriverType.Hardware);
        Console.WriteLine($"{layer.Adapter.Description}, {Reference.Draws.Count} draws a frame");
        var referenceDraws = new Reference.Draws(reference);
        var layerDraws = new Layer.Draws(layer);
        using var chain = new CodeWalker.Rendering.Direct3D12.SwapChain(layer, firstWindow.Handle, 256, 256, CodeWalker.Rendering.Direct3D12.Format.R8G8B8A8_UNorm,
            new CodeWalker.Rendering.Direct3D12.SampleDescription(4, 0));
        using var factory = new SharpDX.DXGI.Factory1();
        using var referenceChain = new SharpDX.DXGI.SwapChain(factory, reference, new SharpDX.DXGI.SwapChainDescription
        {
            BufferCount = 1,
            Flags = SharpDX.DXGI.SwapChainFlags.None,
            IsWindowed = true,
            ModeDescription = new SharpDX.DXGI.ModeDescription(256, 256, new SharpDX.DXGI.Rational(0, 0), SharpDX.DXGI.Format.R8G8B8A8_UNorm),
            OutputHandle = secondWindow.Handle,
            SampleDescription = new SharpDX.DXGI.SampleDescription(4, 0),
            SwapEffect = SharpDX.DXGI.SwapEffect.Discard,
            Usage = SharpDX.DXGI.Usage.RenderTargetOutput,
        });

        Measure("", referenceDraws.Record, () => referenceChain.Present(0, SharpDX.DXGI.PresentFlags.None), 60);
        Measure("", layerDraws.Record, () => chain.Present(0), 60);
        for (var round = 0; round < rounds; round++)
        {
            Measure("Direct3D 11", referenceDraws.Record, () => referenceChain.Present(0, SharpDX.DXGI.PresentFlags.None), Frames);
            Measure("Direct3D 12", layerDraws.Record, () => chain.Present(0), Frames);
        }
        if (layer.ImmediateContext.SkippedDraws > 0)
        {
            Console.WriteLine($"{layer.ImmediateContext.SkippedDraws} draws were left out, so the figures mean nothing.");
        }
    }

    private static Form CreateWindow()
    {
        var form = new Form { ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, ClientSize = new System.Drawing.Size(256, 256) };
        _ = form.Handle;
        return form;
    }

    private static void Measure(string name, Func<int, (long Ticks, long Allocated)> record, Action present, int frames)
    {
        var recording = new double[frames];
        var whole = new double[frames];
        long allocated = 0;
        for (var i = 0; i < frames; i++)
        {
            var start = Stopwatch.GetTimestamp();
            var (ticks, bytes) = record(i);
            present();
            recording[i] = ticks * 1e9 / Stopwatch.Frequency / Reference.Draws.Count;
            whole[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            allocated += bytes;
        }
        if (name.Length > 0)
        {
            Array.Sort(recording);
            Array.Sort(whole);
            Console.WriteLine($"{name}: {recording[frames / 2],6:F0} ns per draw recorded, {whole[frames / 2],6:F2} ms per frame with present, {allocated / (double)frames / Reference.Draws.Count:F2} bytes allocated per draw");
        }
    }
}
