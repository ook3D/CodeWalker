using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using SharpGen.Runtime;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Xunit;

namespace CodeWalker.WinForms.Tests;

/// <summary>The compiled shaders in Shaders are those of the sources next to them, which nothing else makes sure of.</summary>
public class ShaderSourceTests
{
    private sealed class SourceFolder(string folder) : CallbackBase, Include
    {
        public Stream Open(IncludeType type, string fileName, Stream? parentStream) => File.OpenRead(Path.Combine(folder, fileName));

        public void Close(Stream stream) => stream.Dispose();
    }

    private static string GetFolder([CallerFilePath] string testFile = "") => Path.Combine(Path.GetDirectoryName(testFile)!, "..");

    /// <summary>For the shader model that the shader has now, and otherwise as the project does it.</summary>
    private static byte[] Compile(string folder, string name, byte[] shipped)
    {
        // a container starts with 28 bytes and the places of its parts, and the code with its version
        var parts = Enumerable.Range(0, BitConverter.ToInt32(shipped, 28)).Select(i => BitConverter.ToInt32(shipped, 32 + i * 4));
        var code = parts.First(place => shipped.AsSpan(place, 4).SequenceEqual("SHDR"u8) || shipped.AsSpan(place, 4).SequenceEqual("SHEX"u8));
        var version = BitConverter.ToInt32(shipped, code + 8);
        var kind = (version >> 16) switch { 0 => "ps", 1 => "vs", 2 => "gs", 3 => "hs", 4 => "ds", _ => "cs" };
        var (major, minor) = (version >> 4 & 15, version & 15);
        var flags = (major, minor) == (5, 1) ? (ShaderFlags)(1 << 20) : ShaderFlags.None; // descriptor tables without bounds, which has no name here
        using var sources = new SourceFolder(folder);
        var result = Compiler.Compile(File.ReadAllText(Path.Combine(folder, name + ".hlsl")), null!, sources, "main", name + ".hlsl", $"{kind}_{major}_{minor}", flags, out var blob, out var errors);
        using (blob)
        using (errors)
        {
            Assert.True(result.Success, $"{name}: {errors?.AsString()}");
            return blob.AsBytes();
        }
    }

    [Fact]
    public void TheShippedShadersAreThoseOfTheSources()
    {
        var sources = Path.Combine(GetFolder(), "CodeWalker.Shaders");
        var shipped = Directory.GetFiles(Path.Combine(GetFolder(), "Shaders"), "*.cso").ToDictionary(file => Path.GetFileNameWithoutExtension(file)!, File.ReadAllBytes);
        Assert.Equal(Directory.GetFiles(sources, "*.hlsl").Select(Path.GetFileNameWithoutExtension).Order(), shipped.Keys.Order());
        var old = new ConcurrentBag<string>();
        Parallel.ForEach(shipped, shader =>
        {
            if (!Compile(sources, shader.Key, shader.Value).AsSpan().SequenceEqual(shader.Value))
            {
                old.Add(shader.Key);
            }
        });
        Assert.True(old.IsEmpty, "Compile these again, they are not those of their sources: " + string.Join(", ", old.Order()));
    }
}
