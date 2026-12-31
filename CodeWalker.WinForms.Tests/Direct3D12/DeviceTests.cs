using System.Numerics;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using CodeWalker.Rendering.Direct3D12;
using SharpDX.Direct3D;
using SharpDX.Mathematics.Interop;
using Xunit;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using Device = CodeWalker.Rendering.Direct3D12.Device;
using Vector4 = System.Numerics.Vector4;

namespace CodeWalker.WinForms.Tests.Direct3D12;

public sealed class DeviceTests : LayerTest
{
    [Fact]
    public void AdapterAndMemoryAreReported()
    {
        Assert.Equal(Driver == DriverType.Warp, Device.Adapter.IsSoftware);
        Assert.NotEmpty(Device.Adapter.Description);
        Assert.NotEqual(0, Device.Adapter.DriverVersion);
        Assert.True(Device.IsDebug);
        var before = Device.GetVideoMemory();
        Assert.True(before.Budget > 0);
        using var texture = new Texture2D(Device, new Texture2DDescription
        {
            Width = 4096, Height = 4096, MipLevels = 1, ArraySize = 1, Format = Format.R32G32B32A32_Float, SampleDescription = new SampleDescription(1, 0), BindFlags = BindFlags.RenderTarget,
        });
        Assert.True(Device.GetVideoMemory().Usage >= before.Usage);
    }

    [Fact]
    public void TimestampsMeasureTheWorkBetweenThem()
    {
        using var scene = new TestScene(Device);
        using var disjoint = new Query(Device, new QueryDescription { Type = QueryType.TimestampDisjoint });
        var queries = Enumerable.Range(0, 3).Select(_ => scene.Own(new Query(Device, new QueryDescription { Type = QueryType.Timestamp }))).ToArray();
        Assert.False(Context.GetData<long>(queries[0], AsynchronousFlags.None, out _));

        for (var frame = 0; frame < 3; frame++)
        {
            Context.Begin(disjoint);
            Context.End(queries[0]);
            Context.End(queries[1]);
            Context.Rasterizer.SetViewport(0, 0, TestScene.Width, TestScene.Width);
            for (var i = 0; i < 2000; i++)
            {
                Context.Draw(3, 0);
            }
            Context.End(queries[2]);
            Context.End(disjoint);
            Assert.False(Context.GetData<long>(queries[2], AsynchronousFlags.DoNotFlush, out _));

            long first, second, third;
            QueryDataTimestampDisjoint frequency;
            while (!Context.GetData(queries[2], AsynchronousFlags.None, out third))
            {
                Thread.Sleep(0);
            }
            Assert.True(Context.GetData(queries[0], AsynchronousFlags.DoNotFlush, out first));
            Assert.True(Context.GetData(queries[1], AsynchronousFlags.DoNotFlush, out second));
            Assert.True(Context.GetData(disjoint, AsynchronousFlags.DoNotFlush, out frequency));
            Assert.True(frequency.Frequency > 0 && !(bool)frequency.Disjoint);
            Assert.True(first > 0 && first <= second && second < third);
            Assert.InRange((third - second) / (double)frequency.Frequency, 0, 10);
        }
        Assert.Throws<ArgumentException>(() => Context.GetData<int>(queries[0], AsynchronousFlags.None, out _));
    }

    [Fact]
    public void ADrawWithARefusedPipelineIsLeftOutAndReported()
    {
        ExpectMessages = true;
        const string Refused = "float4 main(float4 position : SV_Position, float4 missing : TANGENT) : SV_Target { return missing; }";
        using var scene = new TestScene(Device, Refused);
        scene.DrawPixel(0);
        scene.DrawPixel(1);
        Assert.Equal(2, Context.SkippedDraws);
        Assert.Contains("refused", Assert.Single(Diagnostics)); // once, not for every draw
        Assert.Contains(TakeMessages(), message => message.Contains("TANGENT"));

        scene.Bind(TestScene.Flat);
        TestScene.Write(Context, scene.Constants, new Vector4(1));
        scene.DrawPixel(2);
        Assert.Equal([Vector4.Zero, Vector4.Zero, Vector4.One], scene.Read().Take(3));

        scene.Bind(Refused);
        scene.DrawPixel(3);
        Assert.Equal(3, Context.SkippedDraws);
        Assert.Single(Diagnostics); // known by now, so not compiled again either
    }

    [Fact]
    public void WhatTheLayerCannotDoIsAnError()
    {
        var rasterizer = RasterizerStateDescription.Default();
        rasterizer.IsScissorEnabled = true;
        Assert.Throws<NotSupportedException>(() => new RasterizerState(Device, rasterizer));
        Assert.Throws<ArgumentException>(() => new Buffer(Device, 0, ResourceUsage.Default, BindFlags.VertexBuffer, CpuAccessFlags.None, ResourceOptionFlags.None, 0));
        Assert.Throws<ArgumentException>(() => new Buffer(Device, 70000, ResourceUsage.Dynamic, BindFlags.ConstantBuffer, CpuAccessFlags.Write, ResourceOptionFlags.None, 0));
        Assert.Throws<ArgumentException>(() => new PixelShader(Device, SceneShaders.Compile("float4 main() : SV_Position { return 0; }", "vs_5_0")));
        Assert.Throws<NotSupportedException>(() => new PixelShader(Device, SceneShaders.Compile("Texture2D t : register(t16); float4 main() : SV_Target { return t.Load(0); }", "ps_5_0")));
        using var fixedBuffer = new Buffer(Device, 16, ResourceUsage.Default, BindFlags.VertexBuffer, CpuAccessFlags.None, ResourceOptionFlags.None, 0);
        Assert.Throws<ArgumentException>(() => Context.MapSubresource(fixedBuffer, 0, MapMode.WriteDiscard, MapFlags.None));
        fixedBuffer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => Context.MapSubresource(fixedBuffer, 0, MapMode.WriteDiscard, MapFlags.None));
        using var device = CreateDevice();
        device.Dispose();
        Assert.Throws<ObjectDisposedException>(() => new Buffer(device, 16, ResourceUsage.Default, BindFlags.UnorderedAccess, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 16));
    }

    [Fact]
    public void ALostDeviceSaysWhyAndANewOneWorks()
    {
        ExpectMessages = true;
        using var expected = HardwareGuard.ExpectLoss();
        var scene = new TestScene(Device);
        scene.DrawPixel(0);
        using (var native = Device.Native.QueryInterface<Vortice.Direct3D12.ID3D12Device5>())
        {
            native.RemoveDevice();
        }
        var error = Assert.Throws<DeviceLostException>(() => Finish(Device));
        Assert.NotEqual(0, error.ReasonCode);
        Assert.Contains(Device.Adapter.Description, error.Message);
        Assert.Same(error, Device.Lost);
        Assert.Contains(Diagnostics, message => message == error.Message);
        Assert.Throws<DeviceLostException>(() => Finish(Device));
        Assert.Throws<DeviceLostException>(() => scene.Read());
        scene.Dispose();
        Device.Dispose(); // the native device goes with its last user, and only then can there be a new one

        using var next = CreateDevice();
        using var again = new TestScene(next);
        TestScene.Write(next.ImmediateContext, again.Constants, new Vector4(3));
        again.DrawPixel(0);
        Assert.Equal(new Vector4(3), again.Read()[0]);
    }

    private static byte[] ReadBytes(IntPtr data, int count)
    {
        var bytes = new byte[count];
        System.Runtime.InteropServices.Marshal.Copy(data, bytes, 0, count);
        return bytes;
    }

    // ---- swap chain ----

    // Never shown, so it cannot take the focus. A hidden window presents like any other.
    private static Form Window(int width = 200, int height = 100)
    {
        var form = new Form { ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, ClientSize = new System.Drawing.Size(width, height) };
        _ = form.Handle;
        return form;
    }

    [Fact]
    public void FormatSizesAreTheSumOfTheirChannels()
    {
        var formats = Enum.GetValues<Format>().Where(format => !format.ToString().StartsWith("BC") && format != Format.Unknown).ToArray();
        var different = formats.Where(format => FormatHelper.SizeOfInBytes(format)
            != Regex.Matches(format.ToString(), "[RGBADSXE]([0-9]+)").Sum(channel => int.Parse(channel.Groups[1].Value)) / 8);

        Assert.Empty(different);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void WindowsArePresentedToAndResized(int samples) => StaThread.Run(() =>
    {
        using var form = Window();
        using var chain = new SwapChain(Device, form.Handle, 200, 100, Format.R8G8B8A8_UNorm, new SampleDescription(samples, 0));
        foreach (var (width, height) in new[] { (200, 100), (333, 77), (333, 77), (0, 0), (1000, 700) })
        {
            chain.ResizeBuffers(width, height);
            Assert.Equal((Math.Max(1, width), Math.Max(1, height)), (chain.Width, chain.Height));
            chain.GetBackBuffer().Dispose(); // only a reference: the chain keeps its texture
            using var backBuffer = chain.GetBackBuffer();
            Assert.Equal((chain.Width, chain.Height, samples), (backBuffer.Description.Width, backBuffer.Description.Height, backBuffer.Description.SampleDescription.Count));
            using var linear = new RenderTargetView(Device, backBuffer, new RenderTargetViewDescription
            {
                Format = Format.R8G8B8A8_UNorm_SRgb,
                Dimension = samples > 1 ? RenderTargetViewDimension.Texture2DMultisampled : RenderTargetViewDimension.Texture2D,
            });
            for (var frame = 0; frame < 5; frame++)
            {
                Context.ClearRenderTargetView(linear, new RawColor4(frame / 5f, 0, 0, 1));
                Context.OutputMerger.SetRenderTargets(linear);
                chain.Present(0);
                Assert.True(Device.LastSubmission < 2 || Device.IsComplete(Device.LastSubmission - 2), "More than two frames are in flight.");
            }
            // still bound and already recorded for the next frame when the window changes
            Context.ClearRenderTargetView(linear, new RawColor4(1, 1, 1, 1));
        }
        Context.ClearState();
    });

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void ThePresentedBufferHoldsTheFinishedPicture(int samples)
    {
        using var scene = new TestScene(Device);
        Texture2D Texture(Format format, int count)
        {
            return scene.Own(new Texture2D(Device, new Texture2DDescription
            {
                Width = 8, Height = 8, MipLevels = 1, ArraySize = 1, Format = format, SampleDescription = new SampleDescription(count, 0), BindFlags = BindFlags.RenderTarget,
            }));
        }
        var picture = Texture(Format.R8G8B8A8_Typeless, samples);
        var shown = Texture(Format.R8G8B8A8_UNorm, 1); // in place of a buffer of the swap chain, which cannot be read once it was shown
        var view = scene.Own(new RenderTargetView(Device, picture, new RenderTargetViewDescription
        {
            Format = Format.R8G8B8A8_UNorm_SRgb,
            Dimension = samples > 1 ? RenderTargetViewDimension.Texture2DMultisampled : RenderTargetViewDimension.Texture2D,
        }));
        Context.ClearRenderTargetView(view, new RawColor4(0.5f, 0, 1, 1));

        Context.CopyToBackBuffer(picture.TextureCore, shown.TextureCore.Native!, Format.R8G8B8A8_UNorm);

        var description = shown.Description;
        description.Usage = ResourceUsage.Staging;
        description.BindFlags = BindFlags.None;
        description.CpuAccessFlags = CpuAccessFlags.Read;
        using var staging = new Texture2D(Device, description);
        Context.CopyResource(shown, staging);
        var box = Context.MapSubresource(staging, 0, MapMode.Read, MapFlags.None);
        // half brightness as sRGB: the view encodes, and presenting must not do it a second time
        Assert.Equal(new byte[] { 188, 0, 255, 255 }, ReadBytes(box.DataPointer, 4));
    }

    [Fact]
    public void WindowsHaveSwapChainsOfTheirOwn() => StaThread.Run(() =>
    {
        using var first = Window();
        using var second = Window();
        using var other = CreateDevice();
        var here = new SwapChain(Device, first.Handle, 200, 100, Format.R8G8B8A8_UNorm, new SampleDescription(4, 0));
        using var there = new SwapChain(other, second.Handle, 200, 100, Format.R8G8B8A8_UNorm, new SampleDescription(4, 0));
        for (var i = 0; i < 3; i++)
        {
            here.Present(0);
            there.Present(0);
        }
        here.Dispose();
        here.Dispose();
        there.Present(0);
        there.ResizeBuffers(50, 50);
        there.Present(1);
        // the window can be drawn to again, for example after the device was lost
        using var again = new SwapChain(Device, first.Handle, 200, 100, Format.R8G8B8A8_UNorm, new SampleDescription(1, 0));
        again.Present(0);
    });
}
