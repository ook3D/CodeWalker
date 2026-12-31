using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CodeWalker.Rendering.Direct3D12;
using SharpDX.Direct3D;
using SharpDX.Mathematics.Interop;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using Vector4 = System.Numerics.Vector4;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>
/// One draw per pixel into a small float target, so that a single read back shows what each of up to 1024 draws saw.
/// </summary>
internal sealed class TestScene : IDisposable
{
    public const int Width = 32;

    private const string Vertices = """
        float4 main(uint id : SV_VertexID) : SV_Position
        {
            return float4(float2((id << 1) & 2, id & 2) * float2(2, -2) + float2(-1, 1), 0.5, 1);
        }
        """;

    public const string Flat = "cbuffer C : register(b0) { float4 colour; }; float4 main() : SV_Target { return colour; }";
    public const string Sampled = "Texture2D t : register(t0); float4 main() : SV_Target { return t.Load(int3(0, 0, 0)); }";
    public const string Structured = "StructuredBuffer<float4> b : register(t0); float4 main() : SV_Target { return b[0]; }";

    private readonly List<IDisposable> owned = [];

    public readonly Device Device;
    public readonly DeviceContext Context;
    public readonly Texture2D Target;
    public readonly RenderTargetView View;
    public readonly Buffer Constants;

    public TestScene(Device device, string pixelShader = Flat)
    {
        Device = device;
        Context = device.ImmediateContext;
        Target = Texture(Format.R32G32B32A32_Float, BindFlags.RenderTarget | BindFlags.ShaderResource, Width, Width);
        View = Own(new RenderTargetView(device, Target));
        Constants = Own(new Buffer(device, 16, ResourceUsage.Dynamic, BindFlags.ConstantBuffer, CpuAccessFlags.Write, ResourceOptionFlags.None, 0));
        Context.ClearRenderTargetView(View, new RawColor4(0, 0, 0, 0));
        Bind(pixelShader);
    }

    public void Bind(string pixelShader)
    {
        Context.OutputMerger.SetRenderTargets(View);
        Context.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
        Context.VertexShader.Set(Own(new VertexShader(Device, SceneShaders.Compile(Vertices, "vs_5_0"))));
        Context.PixelShader.Set(Own(new PixelShader(Device, SceneShaders.Compile(pixelShader, "ps_5_0"))));
        Context.PixelShader.SetConstantBuffer(0, Constants);
    }

    public T Own<T>(T item) where T : IDisposable
    {
        owned.Add(item);
        return item;
    }

    public Texture2D Texture(Format format, BindFlags bind, int width = 1, int height = 1, int mips = 1)
    {
        return Own(new Texture2D(Device, new Texture2DDescription
        {
            Width = width,
            Height = height,
            MipLevels = mips,
            ArraySize = 1,
            Format = format,
            SampleDescription = new SampleDescription(1, 0),
            BindFlags = bind,
        }));
    }

    /// <summary>A texture of one pixel.</summary>
    public static unsafe ShaderResourceView Pixel(Device device, Vector4 colour)
    {
        using var texture = new Texture2D(device, new Texture2DDescription
        {
            Width = 1,
            Height = 1,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.R32G32B32A32_Float,
            SampleDescription = new SampleDescription(1, 0),
            BindFlags = BindFlags.ShaderResource,
        }, new SharpDX.DataBox((IntPtr)(&colour), 16, 16));
        return new ShaderResourceView(device, texture);
    }

    public static unsafe void Write<T>(DeviceContext context, Buffer buffer, T value) where T : unmanaged
    {
        var box = context.MapSubresource(buffer, 0, MapMode.WriteDiscard, MapFlags.None);
        *(T*)box.DataPointer = value;
        context.UnmapSubresource(buffer, 0);
    }

    public void DrawPixel(int index)
    {
        Context.Rasterizer.SetViewport(index % Width, index / Width, 1, 1);
        Context.Draw(3, 0);
    }

    public Vector4[] Read()
    {
        return Read(Context, Target);
    }

    public static Vector4[] Read(DeviceContext context, Texture2D texture)
    {
        var description = texture.Description;
        description.Usage = ResourceUsage.Staging;
        description.BindFlags = BindFlags.None;
        description.CpuAccessFlags = CpuAccessFlags.Read;
        using var staging = new Texture2D(context.Device, description);
        context.CopyResource(texture, staging);
        var box = context.MapSubresource(staging, 0, MapMode.Read, MapFlags.None);
        var result = new Vector4[description.Width * description.Height];
        for (var y = 0; y < description.Height; y++)
        {
            MemoryMarshal.CreateSpan(ref Unsafe.AddByteOffset(ref Unsafe.NullRef<Vector4>(), box.DataPointer + y * box.RowPitch), description.Width)
                .CopyTo(result.AsSpan(y * description.Width));
        }
        context.UnmapSubresource(staging, 0);
        return result;
    }

    public void Dispose()
    {
        Context.ClearState();
        for (var i = owned.Count - 1; i >= 0; i--)
        {
            owned[i].Dispose();
        }
        owned.Clear();
    }
}
