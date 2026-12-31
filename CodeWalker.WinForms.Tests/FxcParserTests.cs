using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using Xunit;

namespace CodeWalker.WinForms.Tests;

public class FxcParserTests
{
    private static FxcShader Parse(byte[] bytecode, bool works = true)
    {
        var shader = new FxcShader { ByteCode = bytecode, VersionMajor = 99, VersionMinor = 98 };
        Assert.Equal(works, FxcParser.ParseShader(shader));
        return shader;
    }

    [Fact]
    public void EveryShippedShaderIsDisassembled()
    {
        var names = typeof(PathUtil).Assembly.GetManifestResourceNames().Where(name => name.StartsWith("CodeWalker.Shaders.", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(names);
        foreach (var name in names)
        {
            var shader = Parse(PathUtil.ReadAllBytes("Shaders\\" + name["CodeWalker.Shaders.".Length..]));
            Assert.Matches(@"(?m)^(vs|ps|cs)_[45]_[01]\s*$", shader.Disassembly);
            Assert.Contains("ret", shader.Disassembly);
            Assert.Equal('\n', shader.Disassembly[^1]);
            Assert.Empty(shader.LastError);
        }
    }

    // the file has the version of the first three, and this one is for the others
    [Theory]
    [InlineData("vs_4_0", "float4 main(uint id : SV_VertexID) : SV_Position { return id; }", 99, 98)]
    [InlineData("ps_5_0", "float4 main() : SV_Target { return 1; }", 99, 98)]
    [InlineData("cs_4_1", "RWStructuredBuffer<float> b : register(u0); [numthreads(1,1,1)] void main() { b[0] = 1; }", 4, 1)]
    [InlineData("cs_5_0", "RWStructuredBuffer<float> b : register(u0); [numthreads(1,1,1)] void main() { b[0] = 1; }", 5, 0)]
    public void VersionIsReadWhereTheFileHasNone(string profile, string source, int major, int minor)
    {
        var shader = Parse(Direct3D12.SceneShaders.Compile(source, profile));
        Assert.Equal((major, minor), (shader.VersionMajor, shader.VersionMinor));
        Assert.Contains(profile, shader.Disassembly);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(64)]
    public void SomethingElseThanAShaderIsAnError(int size)
    {
        Assert.NotEmpty(Parse(new byte[size], works: false).LastError);
    }
}
