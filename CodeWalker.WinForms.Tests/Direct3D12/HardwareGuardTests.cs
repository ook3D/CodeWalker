using CodeWalker.Rendering.Direct3D12;
using Xunit;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>With made up reports: nothing here runs on a GPU.</summary>
[Collection(Direct3D12Collection.Name)]
public sealed class HardwareGuardTests
{
    [Fact]
    public void AfterALossNothingMoreRunsOnThatGpu()
    {
        if (UpscalerDataAttribute.adapters.Value.FirstOrDefault(found => HardwareGuard.IsWanted(found.Vendor)) is not { Vendor: not 0 } adapter)
        {
            return;
        }
        var kind = (TestAdapter)adapter.Vendor;
        var message = new DeviceLostException(unchecked((int)0x887A0006), $"hung, 0x887A0006 on {adapter.Name}").Message;
        using (HardwareGuard.ExpectLoss())
        {
            HardwareGuard.Report(message);
        }
        HardwareGuard.Check(adapter.Vendor); // that was on purpose
        HardwareGuard.Report("Something else, on " + adapter.Name);
        HardwareGuard.Check(adapter.Vendor);
        try
        {
            HardwareGuard.Report(message);
            Assert.Contains("0x887A0006", Assert.Throws<InvalidOperationException>(() => new TestDevice(kind)).Message);
            Assert.Throws<InvalidOperationException>(() => HardwareGuard.Check(adapter.Vendor));
            if (UpscalerDataAttribute.adapters.Value[0].Vendor == adapter.Vendor)
            {
                Assert.Throws<InvalidOperationException>(() => StaThread.Run(() => { }));
            }
            foreach (var other in UpscalerDataAttribute.adapters.Value.Where(found => found.Vendor != adapter.Vendor && HardwareGuard.IsWanted(found.Vendor)))
            {
                HardwareGuard.Check(other.Vendor);
            }
        }
        finally
        {
            HardwareGuard.Forget(adapter.Vendor);
        }
        HardwareGuard.Check(adapter.Vendor);
    }
}
