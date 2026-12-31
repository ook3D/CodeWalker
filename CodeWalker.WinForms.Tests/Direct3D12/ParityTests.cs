using SharpDX.Direct3D;
using Xunit;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>Draws every scene through Direct3D 11 and through the layer, both on the same adapter.</summary>
public sealed class ParityTests : LayerTest
{
    // On a busy machine the software adapter now and then loses part of a picture, also with nothing but Direct3D 11 in
    // the process. Everything is made anew for another attempt, so what the layer gets wrong stays wrong.
    private static readonly int attempts = Driver == DriverType.Warp ? 3 : 1;

    // The two software rasterisers round a filtered texel to 8 bits differently by one. The scenes that filter into
    // float targets agree to the last bit, and on a real GPU all of them do.
    private static readonly HashSet<string> rounded = Driver == DriverType.Warp ? ["samplers", "states disposed while bound"] : [];

    public static TheoryData<string> Scenes => new(Reference.ParityScenes.All.Keys);

    private static byte[] DrawReference(string name)
    {
        using var device = new SharpDX.Direct3D11.Device(Driver);
        using var scene = new Reference.ParityScenes(device);
        return Reference.ParityScenes.All[name](scene);
    }

    private static byte[] DrawLayer(string name)
    {
        using var device = CreateDevice();
        using var scene = new Layer.ParityScenes(device);
        return Layer.ParityScenes.All[name](scene);
    }

    private static string? Compare(string name, byte[] expected, byte[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        var tolerance = rounded.Contains(name) ? 1 : 0;
        var different = Enumerable.Range(0, expected.Length).Where(i => Math.Abs(expected[i] - actual[i]) > tolerance).ToArray();
        return different.Length == 0 ? null : $"{name}: {different.Length} of {expected.Length} bytes differ, the first at {different[0]}: "
            + string.Join(", ", different.Take(8).Select(i => $"{expected[i]:X2}/{actual[i]:X2}"));
    }

    /// <summary>The picture both agree on.</summary>
    private static byte[] DrawBoth(string name)
    {
        string? difference = null;
        for (var i = 0; i < attempts; i++)
        {
            var expected = DrawReference(name);
            difference = Compare(name, expected, DrawLayer(name));
            if (difference == null)
            {
                return expected;
            }
        }
        Assert.Fail(difference);
        return [];
    }

    [Theory]
    [MemberData(nameof(Scenes))]
    public void LayerDrawsWhatDirect3D11Draws(string name)
    {
        Assert.True(DrawBoth(name).Distinct().Count() > 1, "The scene is empty, so it proves nothing.");
    }

    /// <summary>As with several windows open, each with a render thread and a device that shares the native one.</summary>
    [Fact]
    public void DevicesOnSeveralThreadsDrawTheSame()
    {
        var pictures = Reference.ParityScenes.All.Keys.Select(name => (Name: name, Expected: DrawBoth(name))).ToArray();
        List<string> DrawAll(int first)
        {
            var differences = new List<string>();
            for (var i = 0; i < pictures.Length; i++)
            {
                var (name, expected) = pictures[(first + i) % pictures.Length];
                string? difference = "";
                for (var attempt = 0; attempt < attempts && difference != null; attempt++)
                {
                    difference = Compare(name, expected, DrawLayer(name));
                }
                if (difference != null)
                {
                    differences.Add(difference);
                }
            }
            return differences;
        }
        var threads = Enumerable.Range(0, 4).Select(i => Task.Factory.StartNew(() => DrawAll(i * 7), TaskCreationOptions.LongRunning)).ToArray();

        Assert.Empty(Task.WhenAll(threads).GetAwaiter().GetResult().SelectMany(differences => differences));
    }
}
