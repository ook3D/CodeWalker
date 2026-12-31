using System.Numerics;
using CodeWalker.Rendering.Direct3D12;
using SharpDX.Mathematics.Interop;
using Xunit;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using Vector4 = System.Numerics.Vector4;

namespace CodeWalker.WinForms.Tests.Direct3D12;

public sealed class MemoryTests : LayerTest
{
    [Theory]
    [InlineData(1_000_000, true)]
    [InlineData(64, false)]
    public void DescriptorsRunningOutInsideAFrameLoseNothing(int maximum, bool grows)
    {
        using var device = CreateDevice(64, maximum);
        using var scene = new TestScene(device, TestScene.Sampled);
        var first = device.LastSubmission;
        for (var i = 0; i < 1000; i++)
        {
            using var view = TestScene.Pixel(device, new Vector4(i, 1, 2, 3));
            scene.Context.PixelShader.SetShaderResource(0, view);
            scene.DrawPixel(i);
            // nothing changed for this one, but the heap may be another by now
            scene.DrawPixel(1023 - i % 24);
        }
        Assert.Equal(grows, scene.Context.DescriptorRingSize > 64);
        Assert.Equal(grows, device.LastSubmission == first); // otherwise the frame went out in parts
        var pixels = scene.Read();
        for (var i = 0; i < 1000; i++)
        {
            Assert.Equal(new Vector4(i, 1, 2, 3), pixels[i]);
        }
        for (var i = 976; i < 1000; i++)
        {
            Assert.Equal(new Vector4(i, 1, 2, 3), pixels[1023 - i % 24]);
        }
    }

    [Theory]
    [InlineData(65536, 65536)]
    [InlineData(64, 64)]
    [InlineData(128, 4096)]
    public void TablesAreFoundAgainOnlyWhileTheyHoldTheSame(int size, int maximum)
    {
        const int pictures = 40;
        const string shader = """
            Texture2D a : register(t0); Texture2D b : register(t3);
            float4 main() : SV_Target { return float4(a.Load(int3(0, 0, 0)).x, b.Load(int3(0, 0, 0)).x, 0, 0); }
            """;
        using var device = CreateDevice(size, maximum);
        using var scene = new TestScene(device, shader);
        var values = Enumerable.Range(0, pictures).ToArray();
        var views = values.Select(i => TestScene.Pixel(device, new Vector4(i))).ToArray();
        var random = new Random(2);
        for (var frame = 0; frame < 30; frame++)
        {
            // some of the pictures are unloaded and others take their place, under the same descriptors
            for (var i = 0; i < 5; i++)
            {
                var index = random.Next(pictures);
                views[index].Dispose();
                values[index] = frame * 100 + index;
                views[index] = TestScene.Pixel(device, new Vector4(values[index]));
            }
            var expected = new Vector4[1024];
            for (var i = 0; i < 1024; i++)
            {
                var a = random.Next(pictures);
                var b = a * 7 % pictures;
                scene.Context.PixelShader.SetShaderResource(0, views[a]);
                scene.Context.PixelShader.SetShaderResource(3, views[b]);
                scene.DrawPixel(i);
                expected[i] = new Vector4(values[a], values[b], 0, 0);
            }
            Assert.Equal(expected, scene.Read());
        }
        if (size == 65536)
        {
            // 40 at first, then two for each picture that was replaced, and a few whose places in the index collide
            Assert.InRange(scene.Context.DescriptorTablesWritten, 40, 500);
        }
        Array.ForEach(views, view => view.Dispose());
    }

    [Fact]
    public void ATableThatIsUsedAgainKeepsItsPlace()
    {
        using var ring = new DescriptorRing(Device, 64, 64);
        ulong[] first = [1, 2, 3, 4, 5, 6, 7, 8];
        ring.Allocate(8, first, out _, out var written);
        ring.Submitted(Context.Submit());
        Device.WaitFor(Device.LastSubmission);

        using var gate = Device.Native.CreateFence(0);
        Device.Queue.Wait(gate, 1);
        Assert.True(ring.TryFind(first, out var found));
        Assert.Equal(written.Ptr, found.Ptr);
        Assert.False(ring.TryFind([1, 2, 3, 4, 5, 6, 7, 9], out _));
        ring.Submitted(Context.Submit());
        for (var i = 0; i < 6; i++)
        {
            Assert.True(ring.HasRoom(8));
            ring.Allocate(8, default, out _, out _);
        }
        Assert.False(ring.HasRoom(8)); // the next one could go around to the table that the GPU has yet to read
        Assert.False(ring.TryFind(first, out _)); // too old to hold on to

        gate.Signal(1);
        Device.WaitFor(Device.LastSubmission);
        Assert.True(ring.HasRoom(8));
    }

    [Fact]
    public unsafe void ConstantsRunningOutInsideAFrameLoseNothing()
    {
        using var scene = new TestScene(Device, "cbuffer C : register(b1) { float4 values[4096]; }; float4 main() : SV_Target { return float4(values[0].x, values[4095].x, 0, 0); }");
        using var large = new Buffer(Device, 65536, ResourceUsage.Dynamic, BindFlags.ConstantBuffer, CpuAccessFlags.Write, ResourceOptionFlags.None, 0);
        Context.PixelShader.SetConstantBuffer(1, large);
        for (var i = 0; i < 200; i++)
        {
            var box = Context.MapSubresource(large, 0, MapMode.WriteDiscard, MapFlags.None);
            var values = new Span<Vector4>((void*)box.DataPointer, 4096);
            values[0] = new Vector4(i);
            values[4095] = new Vector4(-i);
            Context.UnmapSubresource(large, 0);
            scene.DrawPixel(i);
        }
        Assert.True(Context.ConstantPages >= 6, $"{Context.ConstantPages} pages"); // 12.5 MB in pages of 2
        var pixels = scene.Read();
        for (var i = 0; i < 200; i++)
        {
            Assert.Equal(new Vector4(i, -i, 0, 0), pixels[i]);
        }

        for (var i = 0; i < 20; i++)
        {
            Finish(Device);
        }
        Assert.True(Context.ConstantPages <= 6, $"{Context.ConstantPages} pages are kept");
    }

    [Fact]
    public unsafe void DiscardingAPartTakesMemoryForThatPartOnly()
    {
        const int Count = 200000; // 3.2 MB, more than half a block: a full discard gets a resource of its own
        using var scene = new TestScene(Device, "StructuredBuffer<float4> items : register(t0); float4 main() : SV_Target { return float4(items[0].x, items[1].x, items[2].x, items[100000].x); }");
        using var large = new Buffer(Device, Count * 16, ResourceUsage.Dynamic, BindFlags.ShaderResource, CpuAccessFlags.Write, ResourceOptionFlags.BufferStructured, 16);
        var description = new ShaderResourceViewDescription { Format = Format.Unknown, Dimension = SharpDX.Direct3D.ShaderResourceViewDimension.Buffer };
        description.Buffer.ElementCount = Count;
        using var view = new ShaderResourceView(Device, large, description);
        Context.PixelShader.SetShaderResource(0, view);
        void Fill(SharpDX.DataBox box, int count, float value)
        {
            Assert.Equal(count * 16, box.SlicePitch);
            new Span<Vector4>((void*)box.DataPointer, count).Fill(new Vector4(value));
            Context.UnmapSubresource(large, 0);
        }
        Fill(Context.MapSubresource(large, 0, MapMode.WriteDiscard, MapFlags.None), Count, 5);
        scene.DrawPixel(0);
        var blocks = Device.DynamicBuffers.BlockCount;
        for (var i = 1; i <= 100; i++)
        {
            Fill(Context.MapDiscard(large, 32), 2, i);
            scene.DrawPixel(i);
        }
        Assert.InRange(Device.DynamicBuffers.BlockCount, 1, blocks + 1);
        Fill(Context.MapSubresource(large, 0, MapMode.WriteDiscard, MapFlags.None), Count, 6);
        scene.DrawPixel(101);

        var pixels = scene.Read();
        Assert.Equal(new Vector4(5), pixels[0]);
        for (var i = 1; i <= 100; i++)
        {
            Assert.Equal(new Vector4(i, i, 0, 0), pixels[i]);
        }
        Assert.Equal(new Vector4(6), pixels[101]);
        Assert.Throws<ArgumentOutOfRangeException>(() => Context.MapDiscard(large, Count * 16 + 16));
        using var vertices = new Buffer(Device, 64, ResourceUsage.Dynamic, BindFlags.VertexBuffer, CpuAccessFlags.Write, ResourceOptionFlags.None, 0);
        Assert.Throws<ArgumentException>(() => Context.MapDiscard(vertices, 16));
    }

    [Fact]
    public void AFrameWithHugeUpdatesIsSubmittedInParts()
    {
        using var scene = new TestScene(Device);
        using var large = new Buffer(Device, 65536, ResourceUsage.Dynamic, BindFlags.ConstantBuffer, CpuAccessFlags.Write, ResourceOptionFlags.None, 0);
        Context.PixelShader.SetConstantBuffer(0, large);
        var first = Device.LastSubmission;
        for (var i = 0; i < 4300; i++)
        {
            TestScene.Write(Context, large, new Vector4(i));
            scene.DrawPixel(i % 1024);
        }
        Assert.True(Device.LastSubmission > first);
        Assert.Equal(4299, scene.Read()[4299 % 1024].X);
        Assert.Equal(3500, scene.Read()[3500 % 1024].X);
    }

    [Fact]
    public void MoreSamplerCombinationsThanAHeapHolds()
    {
        using var scene = new TestScene(Device, """
            Texture2D t : register(t0); SamplerState a : register(s0); SamplerState b : register(s1);
            float4 main() : SV_Target { return float4(t.SampleLevel(a, 2, 0).x, t.SampleLevel(b, 2, 0).x, 0, 0); }
            """);
        using var picture = TestScene.Pixel(Device, new Vector4(-1));
        Context.PixelShader.SetShaderResource(0, picture);
        var samplers = Enumerable.Range(0, 32).Select(i => scene.Own(new SamplerState(Device, new SamplerStateDescription
        {
            Filter = Filter.MinMagMipPoint,
            AddressU = TextureAddressMode.Border,
            AddressV = TextureAddressMode.Border,
            AddressW = TextureAddressMode.Border,
            ComparisonFunction = Comparison.Never,
            BorderColor = new RawColor4(i, i, i, i),
            MaximumLod = float.MaxValue,
        }))).ToArray();
        for (var i = 0; i < 1024; i++)
        {
            Context.PixelShader.SetSampler(0, samplers[i % 32]);
            Context.PixelShader.SetSampler(1, samplers[i / 32]);
            scene.DrawPixel(i);
        }
        var pixels = scene.Read();
        for (var i = 0; i < 1024; i++)
        {
            Assert.Equal(new Vector4(i % 32, i / 32, 0, 0), pixels[i]);
        }
    }

    [Fact]
    public void BufferRangesNeverOverlapAndGrowBackTogether()
    {
        using var heap = new BufferHeap(Device, Vortice.Direct3D12.HeapType.Upload, 1 << 20);
        var random = new Random(1);
        var used = new List<BufferRange>();
        for (var i = 0; i < 20000; i++)
        {
            if (used.Count < 300 && random.Next(5) < 3)
            {
                var size = random.Next(100) == 0 ? random.Next(1, 2_000_000) : random.Next(1, 9000);
                var alignment = random.Next(3) switch { 0 => 16L, 1 => 48L, _ => 336L };
                var range = heap.Allocate(size, alignment);
                Assert.Equal(0, range.Offset % alignment);
                Assert.True(range.Size >= size && range.Offset + range.Size <= range.Block.Size);
                Assert.DoesNotContain(used, other => other.Block == range.Block && other.Offset < range.Offset + range.Size && range.Offset < other.Offset + other.Size);
                used.Add(range);
            }
            else if (used.Count > 0)
            {
                var index = random.Next(used.Count);
                heap.Free(used[index]);
                used.RemoveAt(index);
            }
        }
        used.ForEach(range => heap.Free(range));
        Assert.Equal(1, heap.BlockCount);
        var next = heap.Allocate(16, 16);
        Assert.Equal(0, next.Offset);
        Assert.Equal((16, (1 << 20) - 16), Assert.Single(next.Block.Free));
    }

    [Fact]
    public void MemoryForInitialDataIsReusedAndGivenBack()
    {
        for (var frame = 0; frame < 20; frame++)
        {
            for (var i = 0; i < 8; i++)
            {
                using var small = Buffer.Create(Device, BindFlags.VertexBuffer, new byte[1 << 20]);
                using var large = Buffer.Create(Device, BindFlags.VertexBuffer, new byte[3 << 20]);
            }
            Finish(Device);
        }
        Finish(Device);
        Assert.True(Device.Staging.PageCount <= 5, $"{Device.Staging.PageCount} pages");
        Assert.True(Device.StaticBuffers.BlockCount <= 4, $"{Device.StaticBuffers.BlockCount} blocks");
    }
}
