using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace CodeWalker.WinForms.Tests.Direct3D12;

internal enum PartKind : byte
{
    /// <summary>Bytes that no rounding goes into.</summary>
    Exact,
    /// <summary>Eight bits per channel.</summary>
    Colour,
    Half,
    Float,
}

/// <summary>A target or buffer that a scene wrote.</summary>
internal sealed record Part(PartKind Kind, byte[] Data);

/// <summary>
/// What the parity scenes have to draw, in ParityScenes.expected. Direct3D 11 drew the same pictures before the
/// renderer moved away from it. To write the file again after changing a scene, run ParityTests with
/// CODEWALKER_WRITE_EXPECTED set to 1, and look at which scenes the change to the file is about.
/// </summary>
internal static class ExpectedPictures
{
    // Another version of the software adapter may round differently where filters, blends and interpolation leave it
    // free to. This is what an NVIDIA GPU was seen to differ by because of that: 2 of 255, and 0.6 percent of a float.
    private const int ColourTolerance = 2;
    private const float FloatTolerance = 0.01f;

    private static readonly Lazy<Dictionary<string, Part[]>> all = new(Load);

    public static IEnumerable<string> Names => all.Value.Keys;

    public static Part[] Get(string name)
    {
        return all.Value.TryGetValue(name, out var parts) ? parts : throw new InvalidOperationException($"There is no expected picture for {name}.");
    }

    public static string GetPath([CallerFilePath] string source = "")
    {
        return Path.Combine(Path.GetDirectoryName(source)!, "ParityScenes.expected");
    }

    private static Dictionary<string, Part[]> Load()
    {
        using var file = typeof(ExpectedPictures).Assembly.GetManifestResourceStream("ParityScenes.expected")!;
        using var reader = new BinaryReader(new BrotliStream(file, CompressionMode.Decompress), Encoding.UTF8);
        var pictures = new Dictionary<string, Part[]>();
        for (var i = reader.ReadInt32(); i > 0; i--)
        {
            var name = reader.ReadString();
            var parts = new Part[reader.ReadInt32()];
            for (var j = 0; j < parts.Length; j++)
            {
                parts[j] = new Part((PartKind)reader.ReadByte(), reader.ReadBytes(reader.ReadInt32()));
            }
            pictures.Add(name, parts);
        }
        return pictures;
    }

    public static void Save(string path, IReadOnlyDictionary<string, Part[]> pictures)
    {
        using var writer = new BinaryWriter(new BrotliStream(File.Create(path), CompressionLevel.SmallestSize), Encoding.UTF8);
        writer.Write(pictures.Count);
        foreach (var (name, parts) in pictures)
        {
            writer.Write(name);
            writer.Write(parts.Length);
            foreach (var part in parts)
            {
                writer.Write((byte)part.Kind);
                writer.Write(part.Data.Length);
                writer.Write(part.Data);
            }
        }
    }

    /// <summary>What is wrong with a picture, or null.</summary>
    public static string? Compare(string name, Part[] expected, Part[] actual)
    {
        if (!expected.Select(part => (part.Kind, part.Data.Length)).SequenceEqual(actual.Select(part => (part.Kind, part.Data.Length))))
        {
            return $"{name}: it has other parts than expected.";
        }
        for (var i = 0; i < expected.Length; i++)
        {
            var wanted = GetValues(expected[i]);
            var drawn = GetValues(actual[i]);
            var different = Enumerable.Range(0, wanted.Length).Where(j => !IsClose(expected[i].Kind, wanted[j], drawn[j])).ToArray();
            if (different.Length > 0)
            {
                return $"{name}, part {i}: {different.Length} of {wanted.Length} values differ, the first at {different[0]}: "
                    + string.Join(", ", different.Take(8).Select(j => $"{wanted[j]}/{drawn[j]}"));
            }
        }
        return null;
    }

    private static float[] GetValues(Part part)
    {
        return part.Kind switch
        {
            PartKind.Float => MemoryMarshal.Cast<byte, float>(part.Data).ToArray(),
            PartKind.Half => Array.ConvertAll(MemoryMarshal.Cast<byte, Half>(part.Data).ToArray(), value => (float)value),
            _ => Array.ConvertAll(part.Data, value => (float)value),
        };
    }

    private static bool IsClose(PartKind kind, float expected, float actual)
    {
        if (expected.Equals(actual))
        {
            return true; // also the ones that are not a number
        }
        return kind switch
        {
            PartKind.Exact => false,
            PartKind.Colour => Math.Abs(expected - actual) <= ColourTolerance,
            _ => Math.Abs(expected - actual) <= FloatTolerance * Math.Max(1, Math.Abs(expected)),
        };
    }
}
