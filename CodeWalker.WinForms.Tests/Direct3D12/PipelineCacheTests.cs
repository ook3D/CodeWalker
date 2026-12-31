using System.Numerics;
using CodeWalker.Rendering.Direct3D12;
using Xunit;
using Vector4 = System.Numerics.Vector4;

namespace CodeWalker.WinForms.Tests.Direct3D12;

public sealed class PipelineCacheTests : LayerTest
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "codewalker-pipelines-" + Guid.NewGuid().ToString("N"));

    private string File => PipelineLibraryFile.GetPath(folder, Device.Adapter);

    public override void Dispose()
    {
        Device.PipelineCacheFolder = null;
        base.Dispose();
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Draws with two pipelines on a device of its own, as a new start of the application would.</summary>
    private (int Compiled, int Loaded) Run()
    {
        Device.PipelineCacheFolder = folder;
        using var device = CreateDevice();
        using var scene = new TestScene(device);
        TestScene.Write(device.ImmediateContext, scene.Constants, new Vector4(7));
        scene.DrawPixel(0);
        scene.Bind(TestScene.Sampled);
        scene.DrawPixel(1);
        var pixels = scene.Read();
        Assert.Equal(new Vector4(7), pixels[0]);
        Assert.Equal(new Vector4(0), pixels[1]);
        return (device.Pipelines.CompiledCount, device.Pipelines.LoadedCount);
    }

    [Fact]
    public void ASecondStartCompilesNothing()
    {
        Assert.Equal((2, 0), Run());
        Assert.True(System.IO.File.Exists(File));
        var written = System.IO.File.GetLastWriteTimeUtc(File);
        Assert.Equal((0, 2), Run());
        Assert.Equal(written, System.IO.File.GetLastWriteTimeUtc(File));
        Assert.Single(Directory.GetFiles(folder));
    }

    [Theory]
    [InlineData("flipped byte")]
    [InlineData("cut short")]
    [InlineData("empty")]
    [InlineData("other content")]
    [InlineData("library the driver refuses")]
    public void ADamagedFileIsIgnoredAndReplaced(string damage)
    {
        Assert.Equal((2, 0), Run());
        var bytes = System.IO.File.ReadAllBytes(File);
        var names = new HashSet<string>();
        Assert.NotNull(PipelineLibraryFile.Read(File, Device.Adapter, names));
        var intact = false;
        switch (damage)
        {
            case "flipped byte":
                bytes[bytes.Length / 2] ^= 1;
                break;
            case "cut short":
                bytes = bytes[..(bytes.Length / 2)];
                break;
            case "empty":
                bytes = [];
                break;
            case "other content":
                bytes = [.. Enumerable.Range(0, 5000).Select(i => (byte)i)];
                break;
            default:
                intact = true; // as far as the application can tell
                PipelineLibraryFile.Write(File, Device.Adapter, names, new byte[1000]);
                bytes = System.IO.File.ReadAllBytes(File);
                break;
        }
        System.IO.File.WriteAllBytes(File, bytes);
        Assert.Equal(intact, PipelineLibraryFile.Read(File, Device.Adapter, []) != null);

        Assert.Equal((2, 0), Run());
        Assert.Equal((0, 2), Run());
        TakeMessages(); // the debug layer mentions the library it refused
    }

    [Fact]
    public void AFileOfAnotherDriverOrAdapterIsIgnored()
    {
        Assert.Equal((2, 0), Run());
        var names = new HashSet<string>();
        Assert.NotNull(PipelineLibraryFile.Read(File, Device.Adapter, names));
        Assert.Equal(2, names.Count);
        Assert.Null(PipelineLibraryFile.Read(File, Device.Adapter with { DriverVersion = Device.Adapter.DriverVersion + 1 }, names));
        Assert.Null(PipelineLibraryFile.Read(File, Device.Adapter with { DeviceId = 1 }, names));
        Assert.Empty(names);
    }

    [Fact]
    public void AFolderThatCannotBeWrittenOnlyCostsTheCache()
    {
        System.IO.File.WriteAllText(folder, "a file where the folder should be");
        try
        {
            Assert.Equal((2, 0), Run());
        }
        finally
        {
            System.IO.File.Delete(folder);
        }
    }
}
