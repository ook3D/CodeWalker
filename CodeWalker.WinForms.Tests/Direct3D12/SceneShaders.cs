using System.Collections.Concurrent;
using Vortice.D3DCompiler;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>Compiles test shaders once, to the same kind of bytecode as the shaders the application ships.</summary>
internal static class SceneShaders
{
    private static readonly ConcurrentDictionary<(string, string), byte[]> compiled = [];

    public static byte[] Compile(string source, string profile)
    {
        return compiled.GetOrAdd((source, profile), key => Compiler.Compile(key.Item1, "main", "test.hlsl", key.Item2).ToArray());
    }
}
