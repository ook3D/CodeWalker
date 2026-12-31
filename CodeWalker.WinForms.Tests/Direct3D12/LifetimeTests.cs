using System.Numerics;
using CodeWalker.Rendering.Direct3D12;
using SharpDX.Direct3D;
using Vortice.Direct3D12.Debug;
using Xunit;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using Vector4 = System.Numerics.Vector4;

namespace CodeWalker.WinForms.Tests.Direct3D12;

public sealed class LifetimeTests : LayerTest
{
    private static Buffer Structured(Device device, params Vector4[] values)
    {
        return Buffer.Create(device, BindFlags.ShaderResource, values, 0, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 16);
    }

    // A view goes first, and only then lets go of what it shows.
    private void Drain()
    {
        for (var i = 0; i < 4; i++)
        {
            Finish(Device);
        }
    }

    [Fact]
    public void ObjectsDisposedRightAfterTheirDrawAreStillReadByIt()
    {
        using var scene = new TestScene(Device, TestScene.Structured);
        Finish(Device);
        var live = Device.LiveObjects;
        for (var i = 0; i < 1000; i++)
        {
            using (var buffer = Structured(Device, new Vector4(i)))
            using (var view = new ShaderResourceView(Device, buffer))
            {
                Context.PixelShader.SetShaderResource(0, view);
                scene.DrawPixel(i);
                Context.PixelShader.SetShaderResource(0, null);
            }
            if (i % 300 == 299)
            {
                Context.Flush();
            }
        }
        var pixels = scene.Read();
        for (var i = 0; i < 1000; i++)
        {
            Assert.Equal(i, pixels[i].X);
        }

        Drain();
        Assert.Equal(live, Device.LiveObjects);
    }

    [Fact]
    public void MemoryIsNotReusedBeforeTheGpuHasReadIt()
    {
        using var scene = new TestScene(Device, TestScene.Structured);
        Finish(Device);
        using var gate = Device.Native.CreateFence(0);
        Device.Queue.Wait(gate, 1); // holds the GPU back until it is told to go on
        for (var i = 0; i < 2; i++)
        {
            using (var buffer = new Buffer(Device, 16, ResourceUsage.Dynamic, BindFlags.ShaderResource, CpuAccessFlags.Write, ResourceOptionFlags.BufferStructured, 16))
            using (var view = new ShaderResourceView(Device, buffer))
            {
                TestScene.Write(Context, buffer, new Vector4(5));
                Context.PixelShader.SetShaderResource(0, view);
                scene.DrawPixel(i * 2);
                TestScene.Write(Context, buffer, new Vector4(6));
                scene.DrawPixel(i * 2 + 1);
                Context.PixelShader.SetShaderResource(0, null);
            }
            Context.Flush();
        }
        var live = Device.LiveObjects;
        for (var i = 0; i < 5; i++)
        {
            using var other = new Buffer(Device, 4096, ResourceUsage.Dynamic, BindFlags.VertexBuffer, CpuAccessFlags.Write, ResourceOptionFlags.None, 0);
            Context.Flush();
        }
        Assert.Equal(live + 5, Device.LiveObjects);

        gate.Signal(1);
        Assert.Equal([new Vector4(5), new Vector4(6), new Vector4(5), new Vector4(6)], scene.Read().Take(4));
    }

    [Fact]
    public void ObjectsStayAliveWhileBoundAndGoWhenUnbound()
    {
        using var scene = new TestScene(Device, TestScene.Sampled);
        Finish(Device);
        var live = Device.LiveObjects;
        TestScene.Pixel(Device, new Vector4(9)).Also(view =>
        {
            Context.PixelShader.SetShaderResource(0, view);
            view.Dispose();
        });
        for (var i = 0; i < 3; i++)
        {
            scene.DrawPixel(i);
            Finish(Device);
        }
        Assert.Equal(live + 2, Device.LiveObjects); // the view and the texture it holds
        Assert.All(scene.Read().Take(3), value => Assert.Equal(9, value.X));

        Context.PixelShader.SetShaderResource(0, null);
        Drain();
        Assert.Equal(live, Device.LiveObjects);
    }

    [Fact]
    public void ReturnedTargetsHaveReferencesOfTheirOwn()
    {
        using var scene = new TestScene(Device);
        var returned = Context.OutputMerger.GetRenderTargets(1)[0];
        returned.Dispose();
        returned.Dispose();
        Assert.False(scene.View.IsDisposed);

        returned = Context.OutputMerger.GetRenderTargets(1)[0];
        scene.View.Dispose();
        Context.OutputMerger.SetRenderTargets((RenderTargetView?)null);
        Drain();
        using var other = scene.Texture(Format.R32G32B32A32_Float, BindFlags.RenderTarget);
        using var taker = new RenderTargetView(Device, other); // would take the place of a view that was freed
        Context.OutputMerger.SetRenderTargets(returned);
        TestScene.Write(Context, scene.Constants, new Vector4(4));
        scene.DrawPixel(0);
        Assert.Equal(4, scene.Read()[0].X);
        returned.Dispose();
    }

    [Fact]
    public void ContentThreadsCreateAndDisposeWhileFramesAreDrawn()
    {
        using var scene = new TestScene(Device, TestScene.Sampled);
        var ready = new System.Collections.Concurrent.BlockingCollection<(int Index, ShaderResourceView View)>(16);
        var threads = Enumerable.Range(0, 3).Select(thread => Task.Run(() =>
        {
            for (var i = thread; i < 900; i += 3)
            {
                // as RenderableCache does: made here, some of it thrown away again before anything uses it
                using var unused = Structured(Device, new Vector4(-1));
                using var dynamic = new Buffer(Device, 4096, ResourceUsage.Dynamic, BindFlags.VertexBuffer, CpuAccessFlags.Write, ResourceOptionFlags.None, 0);
                ready.Add((i, TestScene.Pixel(Device, new Vector4(i, thread, 0, 1))));
            }
        })).ToArray();
        for (var i = 0; i < 900; i++)
        {
            var (index, view) = ready.Take();
            Context.PixelShader.SetShaderResource(0, view);
            scene.DrawPixel(index);
            view.Dispose();
            if (i % 50 == 0)
            {
                Context.Flush();
            }
        }
        Task.WaitAll(threads);
        var pixels = scene.Read();
        for (var i = 0; i < 900; i++)
        {
            Assert.Equal(new Vector4(i, i % 3, 0, 1), pixels[i]);
        }
    }

    [Fact]
    public void DevicesOfSeveralWindowsDoNotDisturbEachOther()
    {
        using var second = CreateDevice();
        var third = CreateDevice();
        Assert.Equal(Device.NativePointer, second.NativePointer);
        using var here = new TestScene(Device);
        using var there = new TestScene(second);
        using (var gone = new TestScene(third))
        {
            gone.DrawPixel(0);
        }
        TestScene.Write(Context, here.Constants, new Vector4(1));
        TestScene.Write(second.ImmediateContext, there.Constants, new Vector4(2));
        here.DrawPixel(0);
        there.DrawPixel(0);
        third.Dispose();
        here.DrawPixel(1);
        there.DrawPixel(1);

        Assert.Equal([new Vector4(1), new Vector4(1)], here.Read().Take(2));
        Assert.Equal([new Vector4(2), new Vector4(2)], there.Read().Take(2));
        Assert.Same(Device.Pipelines, second.Pipelines);
        Assert.Equal(1, Device.Pipelines.CompiledCount); // once for all of them
    }

    [Fact]
    public void DisposingTheDeviceFreesEverything()
    {
        var device = CreateDevice();
        using var debug = Device.Native.QueryInterface<ID3D12DebugDevice>();
        List<string> Live()
        {
            debug.ReportLiveDeviceObjects(ReportLiveDeviceObjectFlags.Detail | ReportLiveDeviceObjectFlags.IgnoreInternal);
            return Device.TakeDebugMessages();
        }
        var before = Live().Count;

        var scene = new TestScene(device, TestScene.Sampled);
        var view = TestScene.Pixel(device, new Vector4(1));
        scene.Context.PixelShader.SetShaderResource(0, view);
        scene.DrawPixel(0);
        scene.Read();
        scene.DrawPixel(1);
        using var query = new Query(device, new QueryDescription { Type = QueryType.Timestamp });
        scene.Context.End(query);
        Assert.True(Live().Count > before);
        device.Dispose(); // nothing above was disposed, and a draw is not even submitted
        device.Dispose();

        Assert.True(device.IsDisposed);
        Assert.True(device.ImmediateContext.IsDisposed);
        // The pipeline stays: this device shares it.
        var after = Live();
        Assert.True(after.Count < before, "Left behind: " + string.Join(Environment.NewLine, after));
        view.Dispose();
        scene.Dispose();
    }
}

internal static class Extensions
{
    public static void Also<T>(this T value, Action<T> action)
    {
        action(value);
    }
}
