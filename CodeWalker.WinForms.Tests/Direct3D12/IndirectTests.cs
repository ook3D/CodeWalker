using System.Runtime.InteropServices;
using CodeWalker.Rendering.Direct3D12;
using Xunit;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using D12 = Vortice.Direct3D12;
using Vector4 = System.Numerics.Vector4;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>What the layer offers to code that lets the GPU write its commands.</summary>
[Collection(Direct3D12Collection.Name)]
public sealed class IndirectTests
{
    private static Buffer CreateTable(Device device, int count, int stride = 4)
    {
        return new Buffer(device, count * stride, ResourceUsage.Default, BindFlags.UnorderedAccess | BindFlags.ShaderResource, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, stride);
    }

    private static IndirectShader Compute(string source)
    {
        return new IndirectShader(ShaderKind.Compute, SceneShaders.Compile(source, "cs_5_1"));
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void ASlotIsTakenAgainOnlyWhenTheGpuIsDoneWithIt(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var slots = new SlotAllocator(test.Device, 5);
        Assert.Equal([0, 1, 2], new[] { slots.Allocate(), slots.Allocate(), slots.Allocate() });
        slots.Free(1);
        Assert.Equal(2, slots.Used);
        Assert.Equal(3, slots.Allocate());
        test.Finish();
        Assert.Equal(1, slots.Allocate());
        slots.Free(0);
        slots.Free(2);
        Assert.Equal(4, slots.Allocate());
        Assert.Equal(-1, slots.Allocate()); // all the others may still be read
        test.Finish();
        Assert.Equal([0, 2, -1], new[] { slots.Allocate(), slots.Allocate(), slots.Allocate() });
        Assert.Equal(5, slots.Used);
        Assert.Equal(5, slots.HighWater);
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void PartsOfATableAreReplacedBetweenTheCommandsThatReadIt(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var table = CreateTable(test.Device, 1000);
        using var copy = CreateTable(test.Device, 1000);
        var random = new Random(3);
        var expected = new uint[1000];
        for (var round = 0; round < 20; round++)
        {
            var before = expected.ToArray();
            test.Context.CopyResource(table, copy);
            var ranges = new List<(int, int)>();
            for (var at = random.Next(50); at < 950; at += random.Next(1, 200))
            {
                var count = random.Next(1, 40);
                for (var i = at; i < at + count; i++)
                {
                    expected[i] = (uint)random.Next();
                }
                ranges.Add((at * 4, count * 4));
                at += count;
            }
            test.Context.UpdateRanges(table, MemoryMarshal.AsBytes(expected.AsSpan()), CollectionsMarshal.AsSpan(ranges));
            if (round % 5 == 0)
            {
                Assert.Equal(before, test.Read<uint>(copy, 1000));
                Assert.Equal(expected, test.Read<uint>(table, 1000));
            }
        }
        Assert.Equal(expected, test.Read<uint>(table, 1000));
        Assert.Throws<ArgumentOutOfRangeException>(() => test.Context.UpdateRanges(table, new byte[4004], [(3996, 8)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => test.Context.UpdateRanges(table, new byte[8], [(4, 8)]));
        using var vertices = new Buffer(test.Device, 16, ResourceUsage.Default, BindFlags.VertexBuffer, CpuAccessFlags.None, ResourceOptionFlags.None, 0);
        Assert.Throws<NotSupportedException>(() => test.Context.UpdateRanges(vertices, new byte[16], [(0, 16)]));
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void WhatTheGpuCountedComesBackWithoutWaiting(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var table = CreateTable(test.Device, 4);
        using var ring = new ReadbackRing(test.Device, 4);
        Span<uint> result = [99];
        var bytes = MemoryMarshal.AsBytes(result);
        Assert.False(ring.TryRead(bytes));
        for (uint i = 1; i <= 5; i++)
        {
            test.Context.UpdateRanges(table, MemoryMarshal.AsBytes(new uint[] { 0, 0, i, 0 }.AsSpan()), [(8, 4)]);
            Assert.Equal(i <= 4, ring.Copy(table, 8)); // the fifth is left out instead of waited for
        }
        Assert.False(ring.TryRead(bytes)); // nothing was submitted
        Assert.Equal(99u, result[0]);
        test.Finish();
        Assert.True(ring.TryRead(bytes));
        Assert.Equal(4u, result[0]);
        Assert.False(ring.TryRead(bytes));
        Assert.True(ring.Copy(table, 8));
        test.Finish();
        Assert.True(ring.TryRead(bytes));
        Assert.Equal(5u, result[0]);
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void TheGpuDecidesHowMuchIsDispatched_AndOrdinaryDrawsGoOnAfterwards(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var scene = new TestScene(test.Device);
        using var commands = CreateTable(test.Device, 6);
        using var values = CreateTable(test.Device, 64);
        var write = Compute("""
            RWStructuredBuffer<uint> commands : register(u0);
            [numthreads(1, 1, 1)] void main() { commands[0] = 0; commands[1] = 1; commands[2] = 1; commands[3] = 7; commands[4] = 2; commands[5] = 1; }
            """);
        var count = Compute("""
            cbuffer DrawPass : register(b2) { uint add; };
            RWStructuredBuffer<uint> values : register(u1);
            [numthreads(1, 1, 1)] void main(uint3 id : SV_DispatchThreadID) { values[id.y * 7 + id.x] += add; }
            """);
        TestScene.Write(test.Context, scene.Constants, new Vector4(1));
        scene.DrawPixel(0);
        var indirect = test.Device.Indirect;
        for (var round = 0; round < 2; round++)
        {
            var list = test.Context.BeginExplicit();
            list.SetComputeRootSignature(indirect.ComputeRoot);
            list.SetComputeRootUnorderedAccessView(IndirectCommands.FirstUnordered, commands.BufferCore.Address);
            list.SetComputeRootUnorderedAccessView(IndirectCommands.FirstUnordered + 1, values.BufferCore.Address);
            test.Context.RequireState(commands, D12.ResourceStates.UnorderedAccess);
            test.Context.States.Flush();
            list.SetPipelineState(indirect.GetCompute(write));
            list.Dispatch(1, 1, 1);
            test.Context.RequireState(commands, D12.ResourceStates.IndirectArgument);
            test.Context.RequireState(values, D12.ResourceStates.UnorderedAccess);
            test.Context.States.Flush();
            list.SetPipelineState(indirect.GetCompute(count));
            list.SetComputeRoot32BitConstant(IndirectCommands.PassConstant, 5, 0);
            list.ExecuteIndirect(indirect.Dispatches, 1, commands.BufferCore.Native!, 0, null, 0); // nothing
            list.ExecuteIndirect(indirect.Dispatches, 1, commands.BufferCore.Native!, IndirectCommands.DispatchStride, null, 0);
            test.Context.EndExplicit();
            scene.DrawPixel(1 + round); // with everything that was bound before
        }
        var expected = new uint[64];
        expected.AsSpan(0, 14).Fill(10);
        Assert.Equal(expected, test.Read<uint>(values, 64));
        Assert.Equal([new Vector4(1), new Vector4(1), new Vector4(1), default], scene.Read()[..4]);
    }

    /// <summary>More root arguments than these hung a GPU: see IndirectCommands.CreateDrawRoot. Compute shaders may have more.</summary>
    [Fact]
    public void TheLayoutsOfDrawsStaySmall()
    {
        using var test = new TestDevice(TestAdapter.Warp);
        Assert.Equal([26u, 18u], test.Device.Indirect.DrawRootSizes);
    }

    [Theory]
    [InlineData("cs_5_0", "RWStructuredBuffer<uint> b : register(u0); [numthreads(1, 1, 1)] void main() { b[0] = 1; }", nameof(ShaderKind.Compute))] // no register spaces
    [InlineData("cs_5_1", "RWStructuredBuffer<uint> b : register(u0); [numthreads(1, 1, 1)] void main() { b[0] = 1; }", nameof(ShaderKind.Vertex))]
    [InlineData("cs_5_1", "RWStructuredBuffer<uint> b : register(u8); [numthreads(1, 1, 1)] void main() { b[0] = 1; }", nameof(ShaderKind.Compute))]
    [InlineData("cs_5_1", "RWStructuredBuffer<uint> b : register(u0, space1); [numthreads(1, 1, 1)] void main() { b[0] = 1; }", nameof(ShaderKind.Compute))]
    [InlineData("cs_5_1", "RWBuffer<uint> b : register(u0); [numthreads(1, 1, 1)] void main() { b[0] = 1; }", nameof(ShaderKind.Compute))]
    [InlineData("ps_5_1", "cbuffer C : register(b3) { float4 c; }; float4 main() : SV_Target { return c; }", nameof(ShaderKind.Pixel))]
    [InlineData("cs_5_1", "StructuredBuffer<uint> a : register(t10); RWStructuredBuffer<uint> b : register(u0); [numthreads(1, 1, 1)] void main() { b[0] = a[0]; }", nameof(ShaderKind.Compute))]
    [InlineData("ps_5_1", "StructuredBuffer<float4> b : register(t6); float4 main() : SV_Target { return b[0]; }", nameof(ShaderKind.Pixel))]
    [InlineData("ps_5_1", "Texture2D t : register(t0); float4 main() : SV_Target { return t.Load(0); }", nameof(ShaderKind.Pixel))]
    [InlineData("ps_5_1", "Texture2D t[4] : register(t0, space1); float4 main(nointerpolation uint i : I) : SV_Target { return t[i].Load(0); }", nameof(ShaderKind.Pixel))]
    [InlineData("ps_5_1", "RWStructuredBuffer<uint> b : register(u0); float4 main() : SV_Target { b[0] = 1; return 0; }", nameof(ShaderKind.Pixel))]
    public void AShaderThatDoesNotFitTheLayoutIsRefused(string profile, string source, string kind)
    {
        // /enable_unbounded_descriptor_tables is not needed for any of these
        Assert.ThrowsAny<Exception>(() => new IndirectShader(Enum.Parse<ShaderKind>(kind), SceneShaders.Compile(source, profile)));
    }
}
