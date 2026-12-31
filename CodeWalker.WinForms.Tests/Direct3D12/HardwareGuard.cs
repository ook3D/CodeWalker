using System.Runtime.CompilerServices;
using CodeWalker.Rendering.Direct3D12;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>
/// Keeps the tests off a real GPU that stopped working: it may drive the user's screen. The first loss that no test caused
/// on purpose fails all further tests of that GPU before they reach it.
/// </summary>
internal static class HardwareGuard
{
    /// <summary>warp, nvidia, amd: the adapters of a run, all if it is not set. For new shaders, which go to one after the other.</summary>
    private static readonly string[]? wanted = Environment.GetEnvironmentVariable("CODEWALKER_TEST_ADAPTERS")?.ToLowerInvariant().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The debug layer checks what shaders do on the GPU. This has hung AMD's integrated GPU, so it is not used there.</summary>
    internal static readonly bool ValidatesOnGpu = Environment.GetEnvironmentVariable("CODEWALKER_TEST_GPU_VALIDATION") == "1";

    private static readonly Dictionary<int, string> lost = [];
    private static int expected;

    [ModuleInitializer]
    internal static void Watch()
    {
        Device.Diagnostic += Report; // whichever test or window the device belongs to
    }

    internal static void Report(string message)
    {
        if (Volatile.Read(ref expected) > 0 || !message.Contains("0x887A", StringComparison.Ordinal))
        {
            return;
        }
        foreach (var (vendor, name) in UpscalerDataAttribute.adapters.Value)
        {
            if (message.EndsWith(" on " + name, StringComparison.Ordinal))
            {
                lock (lost)
                {
                    lost.TryAdd(vendor, message);
                }
            }
        }
    }

    internal static bool IsWanted(int vendor)
    {
        var name = vendor == (int)TestAdapter.Nvidia ? "nvidia" : vendor == (int)TestAdapter.Amd ? "amd" : "warp";
        return (wanted == null || wanted.Contains(name)) && !(ValidatesOnGpu && vendor == (int)TestAdapter.Amd);
    }

    /// <summary>Before anything is made on a real GPU.</summary>
    /// <param name="vendor">0 for the first one, which windows use.</param>
    internal static void Check(int vendor)
    {
        if (vendor == 0)
        {
            vendor = UpscalerDataAttribute.adapters.Value.Select(adapter => adapter.Vendor).FirstOrDefault();
            if (vendor == 0)
            {
                return; // windows then use the software adapter
            }
        }
        if (!IsWanted(vendor))
        {
            throw new InvalidOperationException($"This run must not use the GPU of vendor 0x{vendor:X4}.");
        }
        lock (lost)
        {
            if (lost.TryGetValue(vendor, out var message))
            {
                throw new InvalidOperationException($"Not run, because this GPU failed in an earlier test of this run: {message}");
            }
        }
    }

    /// <summary>For tests that remove a device on purpose.</summary>
    internal static IDisposable ExpectLoss() => new Expectation();

    /// <summary>Forgets what a test of the guard itself has reported.</summary>
    internal static void Forget(int vendor)
    {
        lock (lost)
        {
            lost.Remove(vendor);
        }
    }

    private sealed class Expectation : IDisposable
    {
        public Expectation() => Interlocked.Increment(ref expected);

        public void Dispose() => Interlocked.Decrement(ref expected);
    }
}
