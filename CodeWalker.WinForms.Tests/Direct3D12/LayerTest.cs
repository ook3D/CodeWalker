using System.Runtime.CompilerServices;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using SharpDX.Direct3D;
using Xunit;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>
/// The native Direct3D 12 device exists once per adapter and process, and so do its debug layer and message queue.
/// One test at a time keeps every message with the test that caused it.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Direct3D12Collection
{
    public const string Name = "Direct3D 12";

    /// <summary>Before any test, because the first device of the process decides about the debug layer.</summary>
    [ModuleInitializer]
    internal static void EnableDebugLayer()
    {
        if (HardwareGuard.ValidatesOnGpu && Vortice.Direct3D12.D3D12.D3D12GetDebugInterface(out Vortice.Direct3D12.Debug.ID3D12Debug1? debug).Success)
        {
            using (debug)
            {
                debug!.SetEnableGPUBasedValidation(true);
            }
        }
        Device.PrepareDebugLayer(true);
        DXManager.PipelineCacheFolder = null; // the forms that tests open must not write to the user's
    }
}

[Collection(Direct3D12Collection.Name)]
public abstract class LayerTest : IDisposable
{
    /// <summary>The software adapter, or the first real one when CODEWALKER_TEST_HARDWARE is set to 1.</summary>
    internal static readonly DriverType Driver = Environment.GetEnvironmentVariable("CODEWALKER_TEST_HARDWARE") == "1" ? DriverType.Hardware : DriverType.Warp;

    private readonly List<string> diagnostics = [];
    private readonly Device device;

    /// <summary>Set by tests that cause messages on purpose.</summary>
    protected bool ExpectMessages { get; set; }

    internal Device Device => device;
    internal DeviceContext Context => device.ImmediateContext;

    protected LayerTest()
    {
        Device.Diagnostic += Diagnose;
        device = CreateDevice();
        device.TakeDebugMessages();
    }

    private void Diagnose(string message)
    {
        lock (diagnostics)
        {
            diagnostics.Add(message);
        }
    }

    internal static Device CreateDevice(int descriptors = 65536, int maximumDescriptors = DescriptorRing.MaximumSize)
    {
        if (Driver == DriverType.Hardware)
        {
            HardwareGuard.Check(0);
        }
        return new Device(Driver, DeviceCreationFlags.Debug, descriptors, maximumDescriptors);
    }

    internal static void Finish(Device device)
    {
        device.WaitFor(device.ImmediateContext.Submit());
    }

    protected IReadOnlyList<string> Diagnostics => diagnostics;

    /// <summary>
    /// Everything the debug layer has to say, except that a clear could have been faster, and that a shader has an
    /// output nothing is bound for: Direct3D 11 allows that without a word, and the renderer does it.
    /// </summary>
    internal List<string> TakeMessages() => TakeMessages(device);

    internal static List<string> TakeMessages(Device device)
    {
        var messages = device.IsDisposed ? [] : device.TakeDebugMessages();
        messages.RemoveAll(message => (HardwareGuard.ValidatesOnGpu && message.Contains("GpuBasedValidationResourceStateImprecise")) || message.Contains("MismatchingClearValue", StringComparison.OrdinalIgnoreCase)
            || message.Contains("RenderTargetViewNotSet", StringComparison.OrdinalIgnoreCase));
        return messages;
    }

    public virtual void Dispose()
    {
        if (!device.IsDisposed)
        {
            if (device.Lost == null)
            {
                Finish(device);
            }
            var messages = TakeMessages();
            device.Dispose();
            Device.Diagnostic -= Diagnose;
            if (!ExpectMessages)
            {
                Assert.True(messages.Count + diagnostics.Count == 0, string.Join(Environment.NewLine, messages.Concat(diagnostics).Take(5)));
            }
        }
        Device.Diagnostic -= Diagnose;
        GC.SuppressFinalize(this);
    }
}
