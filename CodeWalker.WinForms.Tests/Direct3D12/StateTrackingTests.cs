using System.Numerics;
using System.Runtime.InteropServices;
using CodeWalker.Rendering.Direct3D12;
using SharpDX.Mathematics.Interop;
using Xunit;
using ResourceStates = Vortice.Direct3D12.ResourceStates;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using Vector4 = System.Numerics.Vector4;

namespace CodeWalker.WinForms.Tests.Direct3D12;

public sealed class StateTrackingTests : LayerTest
{
    private const ResourceStates ShaderRead = ResourceStates.PixelShaderResource | ResourceStates.NonPixelShaderResource;

    [Fact]
    public void DrawsThatChangeNothingRecordNoBarriersAndNoTables()
    {
        using var scene = new TestScene(Device, TestScene.Sampled);
        using var picture = TestScene.Pixel(Device, new Vector4(1, 2, 3, 4));
        Context.PixelShader.SetShaderResource(0, picture);
        scene.DrawPixel(0);
        var batches = Context.States.Batches;
        var tables = Context.DescriptorTablesWritten;

        for (var i = 1; i < 100; i++)
        {
            // what the renderer does between two models: everything set again, or set to null and back
            Context.PixelShader.SetShaderResource(0, null);
            Context.PixelShader.SetShaderResource(0, picture);
            Context.OutputMerger.SetRenderTargets(scene.View);
            TestScene.Write(Context, scene.Constants, new Vector4(i));
            scene.DrawPixel(i);
        }

        Assert.Equal(batches, Context.States.Batches);
        Assert.Equal(tables, Context.DescriptorTablesWritten);
        Assert.Equal(new Vector4(1, 2, 3, 4), scene.Read()[99]);
    }

    [Fact]
    public void BarriersOfOneDrawAreRecordedTogether()
    {
        using var scene = new TestScene(Device, """
            Texture2D t[8] : register(t0);
            float4 main() : SV_Target
            {
                float4 sum = 0;
                [unroll] for (int i = 0; i < 8; i++) { sum += t[i].Load(int3(0, 0, 0)); }
                return sum;
            }
            """);
        for (var i = 0; i < 8; i++)
        {
            var texture = scene.Texture(Format.R32G32B32A32_Float, BindFlags.RenderTarget | BindFlags.ShaderResource);
            Context.ClearRenderTargetView(scene.Own(new RenderTargetView(Device, texture)), new RawColor4(1 << i, 0, 0, 0));
            Context.PixelShader.SetShaderResource(i, scene.Own(new ShaderResourceView(Device, texture)));
        }
        var batches = Context.States.Batches;

        scene.DrawPixel(0);

        Assert.Equal(batches + 1, Context.States.Batches);
        Assert.Equal(255, scene.Read()[0].X);
    }

    [Fact]
    public void MipsAreTrackedSeparatelyUntilTheyAgreeAgain()
    {
        using var scene = new TestScene(Device, TestScene.Sampled);
        var texture = scene.Texture(Format.R32G32B32A32_Float, BindFlags.RenderTarget | BindFlags.ShaderResource, 4, 4, 3);
        RenderTargetView Mip(int mip)
        {
            return scene.Own(new RenderTargetView(Device, texture, new RenderTargetViewDescription
            {
                Format = Format.R32G32B32A32_Float,
                Dimension = RenderTargetViewDimension.Texture2D,
                Texture2D = new RenderTargetViewDescription.Texture2DResource { MipSlice = mip },
            }));
        }
        var first = scene.Own(new ShaderResourceView(Device, texture, new ShaderResourceViewDescription
        {
            Format = Format.R32G32B32A32_Float,
            Dimension = SharpDX.Direct3D.ShaderResourceViewDimension.Texture2D,
            Texture2D = new ShaderResourceViewDescription.Texture2DResource { MipLevels = 1 },
        }));
        Context.ClearRenderTargetView(Mip(0), new RawColor4(5, 6, 7, 8));
        Context.PixelShader.SetShaderResource(0, first);
        Context.OutputMerger.SetRenderTargets(Mip(1));

        scene.DrawPixel(0);

        var core = texture.TextureCore;
        Assert.Equal([ShaderRead, ResourceStates.RenderTarget, ResourceStates.Common], core.SubresourceStates!);

        Context.OutputMerger.SetRenderTargets(scene.View);
        Context.PixelShader.SetShaderResource(0, scene.Own(new ShaderResourceView(Device, texture)));
        scene.DrawPixel(0);

        Assert.Null(core.SubresourceStates);
        Assert.Equal(ShaderRead, core.State);
        Assert.Equal(new Vector4(5, 6, 7, 8), scene.Read()[0]);
    }

    [Fact]
    public void WaysOfReadingAddUpInsteadOfAlternating()
    {
        using var scene = new TestScene(Device, TestScene.Sampled);
        var texture = scene.Texture(Format.R32G32B32A32_Float, BindFlags.RenderTarget | BindFlags.ShaderResource);
        var copy = scene.Texture(Format.R32G32B32A32_Float, BindFlags.ShaderResource);
        Context.ClearRenderTargetView(scene.Own(new RenderTargetView(Device, texture)), new RawColor4(1, 0, 0, 0));
        Context.PixelShader.SetShaderResource(0, scene.Own(new ShaderResourceView(Device, texture)));
        scene.DrawPixel(0);
        Context.CopyResource(texture, copy);
        Assert.Equal(ShaderRead | ResourceStates.CopySource, texture.TextureCore.State);
        var batches = Context.States.Batches;

        for (var i = 1; i < 10; i++)
        {
            scene.DrawPixel(i);
            Context.CopyResource(texture, copy);
        }

        Assert.Equal(batches, Context.States.Batches);
        Assert.All(scene.Read().Take(10), value => Assert.Equal(1, value.X));
    }

    [Fact]
    public void DispatchesThatWriteTheSameBufferWaitForEachOther()
    {
        using var shader = new ComputeShader(Device, SceneShaders.Compile("RWStructuredBuffer<uint> b : register(u0); [numthreads(1,1,1)] void main() { b[0]++; }", "cs_5_0"));
        using var buffer = new Buffer(Device, 4, ResourceUsage.Default, BindFlags.UnorderedAccess, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 4);
        using var view = new UnorderedAccessView(Device, buffer);
        Context.ComputeShader.Set(shader);
        Context.ComputeShader.SetUnorderedAccessView(0, view);
        Context.Dispatch(1, 1, 1);
        for (var i = 0; i < 5; i++)
        {
            var version = Context.States.Version;
            Context.Dispatch(1, 1, 1);
            Assert.Equal(version + 1, Context.States.Version);
        }
    }

    [Fact]
    public void UpdatesOfABufferThatShadersWriteKeepTheirPlaceBetweenDispatches()
    {
        using var shader = new ComputeShader(Device, SceneShaders.Compile("RWStructuredBuffer<uint> b : register(u0); [numthreads(1,1,1)] void main() { b[0]++; }", "cs_5_0"));
        using var buffer = new Buffer(Device, 4, ResourceUsage.Default, BindFlags.UnorderedAccess, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 4);
        using var view = new UnorderedAccessView(Device, buffer);
        var copies = new Buffer[2];
        Context.ComputeShader.Set(shader);
        Context.ComputeShader.SetUnorderedAccessView(0, view);
        for (var i = 0; i < 2; i++)
        {
            Context.UpdateSubresource(new uint[] { (uint)(10 * (i + 1)) }, buffer);
            Context.Dispatch(1, 1, 1);
            Context.Dispatch(1, 1, 1);
            copies[i] = new Buffer(Device, new BufferDescription(4, ResourceUsage.Staging, BindFlags.None, CpuAccessFlags.Read, ResourceOptionFlags.None, 0));
            Context.CopyResource(buffer, copies[i]);
        }
        for (var i = 0; i < 2; i++)
        {
            using var copy = copies[i];
            Assert.Equal(10 * (i + 1) + 2, Marshal.ReadInt32(Context.MapSubresource(copy, 0, MapMode.Read, MapFlags.None).DataPointer));
            Context.UnmapSubresource(copy, 0);
        }
    }

    [Fact]
    public void StatesSurviveASubmission()
    {
        using var scene = new TestScene(Device, TestScene.Sampled);
        var texture = scene.Texture(Format.R32G32B32A32_Float, BindFlags.RenderTarget | BindFlags.ShaderResource);
        Context.ClearRenderTargetView(scene.Own(new RenderTargetView(Device, texture)), new RawColor4(3, 0, 0, 0));
        Context.PixelShader.SetShaderResource(0, scene.Own(new ShaderResourceView(Device, texture)));
        for (var i = 0; i < 4; i++)
        {
            scene.DrawPixel(i);
            Context.Flush();
        }
        Assert.All(scene.Read().Take(4), value => Assert.Equal(3, value.X));
    }
}
