using SharpDX.Direct3D;
using Xunit;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>Draws every scene, and compares it with what Direct3D 11 drew. See ExpectedPictures.</summary>
public sealed class ParityTests : LayerTest
{
    // On a busy machine the software adapter now and then loses part of a picture, which it also did with Direct3D 11.
    // Everything is made anew for another attempt, so what the layer gets wrong stays wrong.
    private static readonly int attempts = Driver == DriverType.Warp ? 3 : 1;

    // How precisely it filters, where lines run and which samples alpha covers is up to the GPU.
    private static readonly string[] dependOnGpu =
    [
        "samplers", "block compressed mips", "odd row pitch", "many draws with many textures", "alpha to coverage", "lines",
        "multisampled lines", "culling and depth bias",
    ];

    public static TheoryData<string> Scenes => new(ParityScenes.All.Keys.Where(CanCompare));

    private static bool CanCompare(string name)
    {
        return Driver == DriverType.Warp || !dependOnGpu.Contains(name);
    }

    private static Part[] Draw(string name)
    {
        using var device = CreateDevice();
        using var scene = new ParityScenes(device);
        return ParityScenes.All[name](scene);
    }

    /// <summary>What stayed wrong in every attempt, or null.</summary>
    private static string? FindDifference(string name)
    {
        string? difference = null;
        for (var i = 0; i < attempts; i++)
        {
            difference = ExpectedPictures.Compare(name, ExpectedPictures.Get(name), Draw(name));
            if (difference == null)
            {
                break;
            }
        }
        return difference;
    }

    [Theory]
    [MemberData(nameof(Scenes))]
    public void SceneIsDrawnAsExpected(string name)
    {
        Assert.True(ExpectedPictures.Get(name).SelectMany(part => part.Data).Distinct().Count() > 1, "The picture is empty, so it proves nothing.");
        var difference = FindDifference(name);
        Assert.True(difference == null, difference);
    }

    /// <summary>As with several windows open, each with a render thread and a device that shares the native one.</summary>
    [Fact]
    public void DevicesOnSeveralThreadsDrawTheSame()
    {
        var names = ParityScenes.All.Keys.Where(CanCompare).ToArray();
        var threads = Enumerable.Range(0, 4).Select(thread => Task.Factory.StartNew(
            () => Enumerable.Range(thread * 7, names.Length).Select(i => FindDifference(names[i % names.Length])).OfType<string>().ToArray(),
            TaskCreationOptions.LongRunning)).ToArray();

        Assert.Empty(Task.WhenAll(threads).GetAwaiter().GetResult().SelectMany(differences => differences));
    }

    [Theory]
    [InlineData("blending", 3, false)]
    [InlineData("blending", 2, true)]
    [InlineData("nothing bound", 0.02f, false)]
    [InlineData("nothing bound", 0.005f, true)]
    [InlineData("many draws with many textures", 0.02f, false)]
    public void ComparisonFindsASmallError(string name, float error, bool accepted)
    {
        var expected = ExpectedPictures.Get(name);
        var part = expected[0] with { Data = (byte[])expected[0].Data.Clone() };
        const int offset = 64 * 8; // one channel of one pixel
        switch (part.Kind)
        {
            case PartKind.Colour:
                part.Data[offset] = (byte)(part.Data[offset] + (part.Data[offset] < 128 ? error : -error));
                break;
            case PartKind.Half:
                BitConverter.TryWriteBytes(part.Data.AsSpan(offset), (Half)Change((float)BitConverter.ToHalf(part.Data, offset), error));
                break;
            default:
                BitConverter.TryWriteBytes(part.Data.AsSpan(offset), Change(BitConverter.ToSingle(part.Data, offset), error));
                break;
        }
        Assert.Equal(accepted, ExpectedPictures.Compare(name, expected, [part, .. expected[1..]]) == null);
    }

    private static float Change(float value, float error) => value + error * Math.Max(1, Math.Abs(value));

    /// <summary>Also writes the file when asked to, see ExpectedPictures.</summary>
    [Fact]
    public void ExpectedPicturesAreCompleteOrWritten()
    {
        if (Environment.GetEnvironmentVariable("CODEWALKER_WRITE_EXPECTED") == "1")
        {
            Assert.Equal(DriverType.Warp, Driver);
            var pictures = ParityScenes.All.Keys.ToDictionary(name => name, Draw);
            Assert.All(pictures, picture => Assert.Null(ExpectedPictures.Compare(picture.Key, picture.Value, Draw(picture.Key))));
            ExpectedPictures.Save(ExpectedPictures.GetPath(), pictures);
            return;
        }
        Assert.Equal(ParityScenes.All.Keys, ExpectedPictures.Names);
    }
}
