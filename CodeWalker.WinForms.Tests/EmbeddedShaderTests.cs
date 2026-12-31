using SharpDX.Direct3D;
using CodeWalker.Rendering.Direct3D12;
using Vortice.D3DCompiler;
using Vortice.Direct3D12.Shader;
using Xunit;

namespace CodeWalker.WinForms.Tests;

public class EmbeddedShaderTests
{
    [Fact]
    public async Task EveryEmbeddedShaderLoadsThroughBothPathsAndCreatesOnDevice()
    {
        var names = typeof(PathUtil).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith("CodeWalker.Shaders.", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(names);
        using var device = new Device(DriverType.Warp, DeviceCreationFlags.None);
        foreach (var name in names)
        {
            var filename = name["CodeWalker.Shaders.".Length..];
            var bytes = PathUtil.ReadAllBytes("Shaders\\" + filename);
            Assert.Equal(bytes, await PathUtil.ReadAllBytesAsync("Shaders/" + filename));
            using var reflection = Compiler.Reflect<ID3D12ShaderReflection>(bytes);
            if ((reflection.Description.Version & 0xFF) > 0x50) // for commands that the GPU writes
            {
                Assert.StartsWith("Gpu", filename);
                var kind = (reflection.Description.Version >> 16) switch { 0 => ShaderKind.Pixel, 1 => ShaderKind.Vertex, _ => ShaderKind.Compute };
                var scene = kind == ShaderKind.Compute || filename.StartsWith("GpuShadow", StringComparison.Ordinal);
                _ = new IndirectShader(kind, bytes, scene ? IndirectLayout.Scene : IndirectLayout.Material);
                continue;
            }
            using DeviceChild shader = (reflection.Description.Version >> 16) switch
            {
                0 => new PixelShader(device, bytes),
                1 => new VertexShader(device, bytes),
                5 => new ComputeShader(device, bytes),
                _ => throw new InvalidOperationException("Unknown shader type: " + filename)
            };
        }
    }
}
