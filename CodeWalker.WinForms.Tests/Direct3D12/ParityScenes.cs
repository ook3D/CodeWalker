// This file is compiled twice: as it is, against SharpDX and Direct3D 11, and once more with DIRECT3D12 defined,
// against the Direct3D 12 layer. Only the lines up to the namespace differ, so equal pictures show that the layer
// means the same by the same calls. See the target in the project file.
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Mathematics.Interop;
using Vector2 = System.Numerics.Vector2;
using Vector4 = System.Numerics.Vector4;
#if DIRECT3D12
using CodeWalker.Rendering.Direct3D12;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
#else
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using Buffer = SharpDX.Direct3D11.Buffer;
using Device = SharpDX.Direct3D11.Device;
using MapFlags = SharpDX.Direct3D11.MapFlags;
using Resource = SharpDX.Direct3D11.Resource;
#endif

#if DIRECT3D12
namespace CodeWalker.WinForms.Tests.Direct3D12.Layer;
#else
namespace CodeWalker.WinForms.Tests.Direct3D12.Reference;
#endif

internal sealed class ParityScenes(Device device) : IDisposable
{
    private const int Size = 64;

    private readonly DeviceContext context = device.ImmediateContext;
    private readonly List<IDisposable> owned = [];

    public static readonly Dictionary<string, Func<ParityScenes, byte[]>> All = new()
    {
        ["constants discarded for every draw"] = scene => scene.ConstantsPerDraw(),
        ["constants updated between draws"] = scene => scene.UpdatedConstants(),
        ["constants shorter than declared"] = scene => scene.ShortConstants(),
        ["nothing bound"] = scene => scene.NothingBound(),
        ["structured buffer discarded for every draw"] = scene => scene.DynamicStructured(),
        ["structured buffer with an odd stride"] = scene => scene.StructuredStride(),
        ["block compressed mips"] = scene => scene.CompressedMips(),
        ["odd row pitch"] = scene => scene.OddPitch(),
        ["texture formats"] = scene => scene.TextureFormats(),
        ["array and cube"] = scene => scene.ArrayAndCube(),
        ["mip views"] = scene => scene.MipViews(),
        ["samplers"] = scene => scene.Samplers(),
        ["updated texture"] = scene => scene.UpdatedTexture(),
        ["reversed depth, read back in a shader"] = scene => scene.DepthRead(),
        ["read-only depth while sampled"] = scene => scene.ReadOnlyDepth(),
        ["shadow map comparison"] = scene => scene.ShadowMap(),
        ["stencil"] = scene => scene.Stencil(),
        ["blending"] = scene => scene.Blending(),
        ["independent targets"] = scene => scene.IndependentTargets(),
        ["target without output"] = scene => scene.TargetWithoutOutput(),
        ["empty target slot"] = scene => scene.EmptyTargetSlot(),
        ["multisample resolve"] = scene => scene.MultisampleResolve(Format.R8G8B8A8_UNorm),
        ["multisample float resolve"] = scene => scene.MultisampleResolve(Format.R32G32B32A32_Float),
        ["multisample read in a shader"] = scene => scene.MultisampleRead(),
        ["alpha to coverage"] = scene => scene.AlphaToCoverage(),
        ["typeless target with srgb view"] = scene => scene.TypelessSrgb(),
        ["lines"] = scene => scene.Lines(1),
        ["multisampled lines"] = scene => scene.Lines(4),
        ["indices and base vertices"] = scene => scene.Indexed(),
        ["instances"] = scene => scene.Instanced(),
        ["culling and depth bias"] = scene => scene.Rasterizer(),
        ["target bound while still read"] = scene => scene.TargetStillRead(),
        ["targets and viewports put back"] = scene => scene.StatePutBack(),
        ["states disposed while bound"] = scene => scene.DisposedWhileBound(),
        ["compute chain"] = scene => scene.ComputeChain(),
        ["compute with dynamic buffer"] = scene => scene.ComputeCopies(),
        ["many draws with many textures"] = scene => scene.ManyDraws(),
        ["PPReduceTo1DCS"] = scene => scene.ReduceTo1D(),
        ["PPReduceTo0DCS"] = scene => scene.ReduceTo0D(),
        ["PPLumBlendCS"] = scene => scene.LumBlend(),
        ["PPBloomFilterBPHCS"] = scene => scene.BloomHorizontal(),
        ["PPBloomFilterVCS"] = scene => scene.BloomVertical(),
        ["CablePS"] = scene => scene.Cable("CablePS", 1),
        ["CablePS_Deferred"] = scene => scene.Cable("CablePS_Deferred", 4),
    };

    // One triangle that covers the viewport. Colour comes from a constant buffer.
    private const string FullScreen = """
        struct Output { float4 position : SV_Position; float2 uv : TEXCOORD0; };
        cbuffer Place : register(b3) { float4 place; float depth; float3 unused; };
        Output main(uint id : SV_VertexID)
        {
            Output o;
            o.uv = float2((id << 1) & 2, id & 2);
            o.position = float4(o.uv * float2(2, -2) + float2(-1, 1), depth, 1);
            return o;
        }
        """;

    private const string FlatColour = """
        cbuffer Colour : register(b2) { float4 colour; };
        float4 main() : SV_Target { return colour; }
        """;

    private const string Textured = """
        Texture2D picture : register(t5);
        SamplerState filter : register(s1);
        cbuffer Colour : register(b2) { float4 scale; };
        float4 main(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
        {
            return picture.SampleLevel(filter, uv * scale.xy, scale.z);
        }
        """;

    public void Dispose()
    {
        context.ClearState();
        for (var i = owned.Count - 1; i >= 0; i--)
        {
            owned[i].Dispose();
        }
        owned.Clear();
    }

    private T Own<T>(T item) where T : IDisposable
    {
        owned.Add(item);
        return item;
    }

    private VertexShader Vertex(string source)
    {
        return Own(new VertexShader(device, SceneShaders.Compile(source, "vs_5_0")));
    }

    private PixelShader Pixel(string source)
    {
        return Own(new PixelShader(device, SceneShaders.Compile(source, "ps_5_0")));
    }

    private ComputeShader Compute(string source)
    {
        return Own(new ComputeShader(device, SceneShaders.Compile(source, "cs_5_0")));
    }

    private Buffer Constants<T>(T value) where T : unmanaged
    {
        var buffer = Own(new Buffer(device, Unsafe.SizeOf<T>(), ResourceUsage.Dynamic, BindFlags.ConstantBuffer, CpuAccessFlags.Write, ResourceOptionFlags.None, 0));
        Write(buffer, value);
        return buffer;
    }

    private void Write<T>(Buffer buffer, params T[] values) where T : unmanaged
    {
        var box = context.MapSubresource(buffer, 0, MapMode.WriteDiscard, MapFlags.None);
        Utilities.Write(box.DataPointer, values, 0, values.Length);
        context.UnmapSubresource(buffer, 0);
    }

    private Texture2D Texture(Format format, BindFlags bind, int samples = 1, int mips = 1, int slices = 1, int width = Size, int height = Size, ResourceOptionFlags options = ResourceOptionFlags.None)
    {
        return Own(new Texture2D(device, new Texture2DDescription
        {
            Width = width,
            Height = height,
            MipLevels = mips,
            ArraySize = slices,
            Format = format,
            SampleDescription = new SampleDescription(samples, 0),
            Usage = ResourceUsage.Default,
            BindFlags = bind,
            OptionFlags = options,
        }));
    }

    private (Texture2D Texture, RenderTargetView View) Target(Format format = Format.R8G8B8A8_UNorm, int samples = 1, BindFlags more = BindFlags.None)
    {
        var texture = Texture(format, BindFlags.RenderTarget | more, samples);
        var view = Own(new RenderTargetView(device, texture));
        // On a real GPU, Direct3D 11 leaves whatever was in the memory before.
        context.ClearRenderTargetView(view, new RawColor4(0, 0, 0, 0));
        return (texture, view);
    }

    private SamplerState Sampler(Filter filter, TextureAddressMode address = TextureAddressMode.Wrap, Comparison comparison = Comparison.Always, float maximum = float.MaxValue)
    {
        return Own(new SamplerState(device, new SamplerStateDescription
        {
            Filter = filter,
            AddressU = address,
            AddressV = address,
            AddressW = address,
            ComparisonFunction = comparison,
            MaximumAnisotropy = 8,
            BorderColor = new RawColor4(0.25f, 0.5f, 0.75f, 1),
            MinimumLod = 0,
            MaximumLod = maximum,
        }));
    }

    private void Begin(DepthStencilView? depth, params RenderTargetView[] targets)
    {
        context.OutputMerger.SetRenderTargets(depth, targets);
        context.Rasterizer.SetViewport(0, 0, Size, Size);
        context.InputAssembler.InputLayout = null;
        context.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
        context.VertexShader.Set(Vertex(FullScreen));
    }

    private void Cell(int index, int columns = 4)
    {
        var size = Size / columns;
        context.Rasterizer.SetViewport(index % columns * size, index / columns * size, size, size);
    }

    private void DrawAt(float depth)
    {
        context.VertexShader.SetConstantBuffer(3, Constants(new PlaceData { Depth = depth }));
        context.Draw(3, 0);
    }

    private byte[] Read(Texture2D texture)
    {
        var description = texture.Description;
        description.Usage = ResourceUsage.Staging;
        description.BindFlags = BindFlags.None;
        description.CpuAccessFlags = CpuAccessFlags.Read;
        description.OptionFlags = ResourceOptionFlags.None;
        using var staging = new Texture2D(device, description);
        context.CopyResource(texture, staging);
        var pixel = description.Format switch
        {
            Format.R32G32B32A32_Float => 16,
            Format.R16G16B16A16_Float => 8,
            Format.R8_UNorm => 1,
            _ => 4,
        };
        var result = new MemoryStream();
        for (var slice = 0; slice < description.ArraySize; slice++)
        {
            for (var mip = 0; mip < description.MipLevels; mip++)
            {
                var subresource = mip + slice * description.MipLevels;
                var box = context.MapSubresource(staging, subresource, MapMode.Read, MapFlags.None);
                var row = new byte[Math.Max(1, description.Width >> mip) * pixel];
                for (var y = 0; y < Math.Max(1, description.Height >> mip); y++)
                {
                    Marshal.Copy(box.DataPointer + y * box.RowPitch, row, 0, row.Length);
                    result.Write(row);
                }
                context.UnmapSubresource(staging, subresource);
            }
        }
        return result.ToArray();
    }

    private byte[] Read(Buffer buffer)
    {
        var size = buffer.Description.SizeInBytes;
        using var staging = new Buffer(device, new BufferDescription(size, ResourceUsage.Staging, BindFlags.None, CpuAccessFlags.Read, ResourceOptionFlags.None, 0));
        context.CopyResource(buffer, staging);
        var box = context.MapSubresource(staging, 0, MapMode.Read, MapFlags.None);
        var result = new byte[size];
        Marshal.Copy(box.DataPointer, result, 0, size);
        context.UnmapSubresource(staging, 0);
        return result;
    }

    private static byte[] Join(params byte[][] parts)
    {
        return parts.SelectMany(part => part).ToArray();
    }

    private Texture2D Picture(Format format, int width, int height, int pitchPadding, int blockSize, params int[] mipSizes)
    {
        // noise that compresses to something in every block format
        var random = new Random(width * 31 + height + (int)format);
        var boxes = new DataBox[Math.Max(1, mipSizes.Length)];
        var handles = new List<GCHandle>();
        for (var mip = 0; mip < boxes.Length; mip++)
        {
            var w = Math.Max(1, width >> mip);
            var h = Math.Max(1, height >> mip);
            var rows = blockSize > 0 ? (h + 3) / 4 : h;
            var pitch = (blockSize > 0 ? (w + 3) / 4 * blockSize : w * mipSizes[mip]) + pitchPadding;
            var data = new byte[pitch * rows];
            random.NextBytes(data);
            if (format == Format.R16G16B16A16_Float || format == Format.R32G32B32A32_Float)
            {
                for (var i = 0; i < data.Length; i++)
                {
                    data[i] = (byte)(i % 4 == 3 ? 0x3E : data[i] & 0x3F);
                }
            }
            var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            handles.Add(handle);
            boxes[mip] = new DataBox(handle.AddrOfPinnedObject(), pitch, data.Length);
        }
        var texture = Own(new Texture2D(device, new Texture2DDescription
        {
            Width = width,
            Height = height,
            MipLevels = boxes.Length,
            ArraySize = 1,
            Format = format,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource,
        }, boxes));
        foreach (var handle in handles)
        {
            // the caller of a real load reuses the memory straight away
            var data = (byte[])handle.Target!;
            Array.Fill(data, (byte)0xCD);
            handle.Free();
        }
        return texture;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PlaceData
    {
        public Vector4 Place;
        public float Depth;
        public System.Numerics.Vector3 Unused;
    }

    // ---- constants and structured buffers ----

    private byte[] ConstantsPerDraw()
    {
        var (texture, view) = Target();
        Begin(null, view);
        context.PixelShader.Set(Pixel(FlatColour));
        var colour = Constants(new Vector4(1, 1, 1, 1));
        var place = Constants(default(PlaceData));
        context.VertexShader.SetConstantBuffer(3, place);
        context.PixelShader.SetConstantBuffer(2, colour);
        for (var i = 0; i < 16; i++)
        {
            Cell(i);
            if (i % 5 != 4) // some draws keep the previous contents
            {
                Write(colour, new Vector4(i / 16f, 1 - i / 16f, i % 2, 1));
                Write(colour, new Vector4(i / 16f, i % 3 / 3f, i % 2, 1));
            }
            context.Draw(3, 0);
        }
        return Read(texture);
    }

    private byte[] UpdatedConstants()
    {
        var (texture, view) = Target();
        Begin(null, view);
        context.PixelShader.Set(Pixel(FlatColour));
        var data = new[] { new Vector4(0.2f, 0.4f, 0.6f, 1) };
        var colour = Own(Buffer.Create(device, BindFlags.ConstantBuffer, data));
        context.PixelShader.SetConstantBuffer(2, colour);
        for (var i = 0; i < 16; i++)
        {
            Cell(i);
            context.Draw(3, 0);
            data[0] = new Vector4(i / 16f, i % 4 / 4f, 0.5f, 1);
            if (i % 2 == 0)
            {
                context.UpdateSubresource(data, colour);
            }
            else
            {
                context.UpdateSubresource(ref data[0], colour);
            }
        }
        return Read(texture);
    }

    private byte[] ShortConstants()
    {
        var (texture, view) = Target(Format.R32G32B32A32_Float);
        Begin(null, view);
        var filler = Constants(new Matrix4x4(9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9));
        var small = Constants(new Vector4(1, 2, 3, 4));
        const string shader = "cbuffer Data : register(b2) { float4 values[COUNT]; }; float4 main() : SV_Target { return values[0] + values[LAST] * 100 + 1; }";
        context.PixelShader.SetConstantBuffer(2, filler);
        context.PixelShader.Set(Pixel(shader.Replace("COUNT", "4").Replace("LAST", "3")));
        Cell(0, 2);
        context.Draw(3, 0);
        context.PixelShader.SetConstantBuffer(2, small);
        context.PixelShader.Set(Pixel(shader.Replace("COUNT", "1").Replace("LAST", "0")));
        Cell(1, 2);
        context.Draw(3, 0);
        // the same buffer again, under a shader that looks past its end
        context.PixelShader.Set(Pixel(shader.Replace("COUNT", "64").Replace("LAST", "63")));
        Cell(2, 2);
        context.Draw(3, 0);
        return Read(texture);
    }

    private byte[] NothingBound()
    {
        var (texture, view) = Target(Format.R32G32B32A32_Float);
        Begin(null, view);
        context.PixelShader.Set(Pixel("""
            cbuffer Data : register(b7) { float4 value; };
            Texture2D a : register(t3); Texture2DArray b : register(t4); StructuredBuffer<float4> c : register(t6); Texture2DMS<float4> d : register(t9);
            TextureCube e : register(t11);
            SamplerState filter : register(s0);
            float4 main(float2 uv : TEXCOORD0) : SV_Target
            {
                return value + a.Sample(filter, uv) + b.Sample(filter, float3(uv, 0)) + c[0] + d.Load(int2(0, 0), 0) + e.Sample(filter, float3(uv, 1)) + 0.5;
            }
            """.Replace("float2 uv : TEXCOORD0", "float4 position : SV_Position, float2 uv : TEXCOORD0")));
        context.Draw(3, 0);
        return Read(texture);
    }

    private byte[] DynamicStructured()
    {
        var (texture, view) = Target();
        Begin(null, view);
        var buffer = Own(new Buffer(device, 64, ResourceUsage.Dynamic, BindFlags.ShaderResource, CpuAccessFlags.Write, ResourceOptionFlags.BufferStructured, 16));
        var resource = Own(new ShaderResourceView(device, buffer));
        context.PixelShader.Set(Pixel("StructuredBuffer<float4> data : register(t0); float4 main() : SV_Target { return data[1] * data[3]; }"));
        context.PixelShader.SetShaderResource(0, resource);
        for (var i = 0; i < 16; i++)
        {
            Cell(i);
            if (i % 3 != 2)
            {
                Write(buffer, default, new Vector4(i / 16f, 1, 0.5f, 1), default, new Vector4(1, i % 4 / 4f, 1, 1));
            }
            context.Draw(3, 0);
        }
        return Join(Read(texture), Read(buffer));
    }

    private byte[] StructuredStride()
    {
        var (texture, view) = Target(Format.R32G32B32A32_Float);
        Begin(null, view);
        // several buffers whose strides do not divide each other, so that their places in memory matter
        context.PixelShader.Set(Pixel("""
            struct Item { float a; float3 b; float4 c; float d; float e; float f; };
            StructuredBuffer<Item> data : register(t2);
            cbuffer Colour : register(b2) { uint index; };
            float4 main() : SV_Target { Item item = data[index]; return float4(item.a, item.b.z, item.c.w, item.f); }
            """));
        var padding = Own(Buffer.Create(device, BindFlags.ShaderResource, new float[5], 20, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 20));
        for (var i = 0; i < 4; i++)
        {
            var values = Enumerable.Range(i * 100, 44).Select(value => (float)value).ToArray();
            var buffer = Own(Buffer.Create(device, BindFlags.ShaderResource, values, 176, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 44));
            var description = new ShaderResourceViewDescription { Format = Format.Unknown, Dimension = ShaderResourceViewDimension.Buffer };
            description.Buffer.FirstElement = i % 2;
            description.Buffer.ElementCount = 4 - i % 2;
            context.PixelShader.SetShaderResource(2, Own(new ShaderResourceView(device, buffer, description)));
            context.PixelShader.SetConstantBuffer(2, Constants(new Vector4(BitConverter.Int32BitsToSingle(i), 0, 0, 0)));
            Cell(i, 2);
            context.Draw(3, 0);
        }
        GC.KeepAlive(padding);
        return Read(texture);
    }

    // ---- textures ----

    private void ShowTexture(ShaderResourceView? view, SamplerState? sampler, Vector4 scale)
    {
        context.PixelShader.SetShaderResource(5, view);
        context.PixelShader.SetSampler(1, sampler);
        context.PixelShader.SetConstantBuffer(2, Constants(scale));
        context.Draw(3, 0);
    }

    private byte[] CompressedMips()
    {
        var (texture, view) = Target();
        Begin(null, view);
        context.PixelShader.Set(Pixel(Textured));
        var sampler = Sampler(Filter.MinMagMipPoint);
        var index = 0;
        foreach (var (format, block) in new[] { (Format.BC1_UNorm, 8), (Format.BC2_UNorm, 16), (Format.BC3_UNorm_SRgb, 16), (Format.BC4_UNorm, 8), (Format.BC5_UNorm, 16), (Format.BC7_UNorm, 16) })
        {
            var picture = Own(new ShaderResourceView(device, Picture(format, 36, 20, 0, block, 0, 0, 0, 0, 0, 0)));
            foreach (var mip in new[] { 0, 1, 5 })
            {
                Cell(index++, 5);
                ShowTexture(picture, sampler, new Vector4(1, 1, mip, 0));
            }
        }
        return Read(texture);
    }

    private byte[] OddPitch()
    {
        var (texture, view) = Target();
        Begin(null, view);
        context.PixelShader.Set(Pixel(Textured));
        var sampler = Sampler(Filter.MinMagMipPoint);
        Cell(0, 2);
        ShowTexture(Own(new ShaderResourceView(device, Picture(Format.R8G8B8A8_UNorm, 37, 23, 12, 0, 4))), sampler, new Vector4(1, 1, 0, 0));
        Cell(1, 2);
        ShowTexture(Own(new ShaderResourceView(device, Picture(Format.BC1_UNorm, 40, 24, 40, 8, 0))), sampler, new Vector4(1, 1, 0, 0));
        Cell(2, 2);
        // exactly the pitch Direct3D 12 uses itself
        ShowTexture(Own(new ShaderResourceView(device, Picture(Format.R8G8B8A8_UNorm, 64, 23, 0, 0, 4))), sampler, new Vector4(1, 1, 0, 0));
        return Read(texture);
    }

    private byte[] TextureFormats()
    {
        var (texture, view) = Target(Format.R32G32B32A32_Float);
        Begin(null, view);
        context.PixelShader.Set(Pixel(Textured));
        var sampler = Sampler(Filter.MinMagMipLinear);
        var index = 0;
        foreach (var (format, size) in new[]
        {
            (Format.R8_UNorm, 1), (Format.A8_UNorm, 1), (Format.R8G8_UNorm, 2), (Format.R8G8B8A8_UNorm_SRgb, 4), (Format.B8G8R8A8_UNorm, 4),
            (Format.B8G8R8X8_UNorm, 4), (Format.B5G5R5A1_UNorm, 2), (Format.B5G6R5_UNorm, 2), (Format.R16_UNorm, 2), (Format.R16G16_UNorm, 4),
            (Format.R16G16B16A16_Float, 8), (Format.R32G32B32A32_Float, 16),
        })
        {
            Cell(index++);
            ShowTexture(Own(new ShaderResourceView(device, Picture(format, 16, 16, 0, 0, size))), sampler, new Vector4(1.5f, 1.5f, 0, 0));
        }
        return Read(texture);
    }

    private byte[] ArrayAndCube()
    {
        var picture = Texture(Format.R8G8B8A8_UNorm, BindFlags.RenderTarget | BindFlags.ShaderResource, mips: 3, slices: 6, options: ResourceOptionFlags.TextureCube);
        for (var i = 0; i < 18; i++)
        {
            var (slice, mip) = (i / 3, i % 3);
            var description = new RenderTargetViewDescription { Format = Format.R8G8B8A8_UNorm, Dimension = RenderTargetViewDimension.Texture2DArray };
            description.Texture2DArray.ArraySize = 1;
            description.Texture2DArray.FirstArraySlice = slice;
            description.Texture2DArray.MipSlice = mip;
            context.ClearRenderTargetView(Own(new RenderTargetView(device, picture, description)), new RawColor4(slice / 6f, 1 - slice / 6f, slice % 2, 1 - mip * 0.25f));
        }
        var array = new ShaderResourceViewDescription { Format = Format.R8G8B8A8_UNorm, Dimension = ShaderResourceViewDimension.Texture2DArray };
        array.Texture2DArray.ArraySize = 3;
        array.Texture2DArray.FirstArraySlice = 2;
        array.Texture2DArray.MipLevels = 1;
        var cube = new ShaderResourceViewDescription { Format = Format.R8G8B8A8_UNorm, Dimension = ShaderResourceViewDimension.TextureCube };
        cube.TextureCube.MostDetailedMip = 1;
        cube.TextureCube.MipLevels = -1;
        var (texture, view) = Target();
        Begin(null, view);
        context.PixelShader.SetSampler(0, Sampler(Filter.MinMagMipLinear));
        context.PixelShader.SetShaderResources(0, Own(new ShaderResourceView(device, picture, array)), Own(new ShaderResourceView(device, picture, cube)));
        context.PixelShader.Set(Pixel("""
            Texture2DArray slices : register(t0); TextureCube cube : register(t1); SamplerState filter : register(s0);
            float4 main(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
            {
                if (uv.y < 0.5) { return slices.Sample(filter, float3(uv, floor(uv.x * 3))); }
                float angle = uv.x * 6.2831853;
                return cube.SampleLevel(filter, float3(cos(angle), sin(angle), uv.y * 4 - 3), 0);
            }
            """));
        context.Draw(3, 0);
        return Join(Read(texture), Read(picture));
    }

    private byte[] MipViews()
    {
        // each level is drawn from the one above it, so one texture is read and written at the same time
        var picture = Texture(Format.R32G32B32A32_Float, BindFlags.RenderTarget | BindFlags.ShaderResource, mips: 0);
        var levels = picture.Description.MipLevels;
        Begin(null);
        context.PixelShader.Set(Pixel(Textured));
        var sampler = Sampler(Filter.MinMagMipLinear, TextureAddressMode.Clamp);
        ShaderResourceView? source = Own(new ShaderResourceView(device, Picture(Format.R8G8B8A8_UNorm, 16, 16, 0, 0, 4)));
        for (var mip = 0; mip < levels; mip++)
        {
            var target = new RenderTargetViewDescription { Format = Format.R32G32B32A32_Float, Dimension = RenderTargetViewDimension.Texture2D };
            target.Texture2D.MipSlice = mip;
            context.PixelShader.SetShaderResource(5, null);
            context.OutputMerger.SetRenderTargets(null, Own(new RenderTargetView(device, picture, target)));
            context.Rasterizer.SetViewport(0, 0, Math.Max(1, Size >> mip), Math.Max(1, Size >> mip));
            ShowTexture(source, sampler, new Vector4(1, 1, 0, 0));
            var level = new ShaderResourceViewDescription { Format = Format.R32G32B32A32_Float, Dimension = ShaderResourceViewDimension.Texture2D };
            level.Texture2D.MostDetailedMip = mip;
            level.Texture2D.MipLevels = 1;
            source = Own(new ShaderResourceView(device, picture, level));
        }
        return Read(picture);
    }

    private byte[] Samplers()
    {
        var (texture, view) = Target();
        Begin(null, view);
        context.PixelShader.Set(Pixel(Textured));
        var picture = Own(new ShaderResourceView(device, Picture(Format.R8G8B8A8_UNorm, 8, 8, 0, 0, 4, 4, 4, 4)));
        var index = 0;
        foreach (var address in new[] { TextureAddressMode.Wrap, TextureAddressMode.Mirror, TextureAddressMode.Clamp, TextureAddressMode.Border })
        {
            foreach (var filter in new[] { Filter.MinMagMipPoint, Filter.MinMagMipLinear, Filter.Anisotropic })
            {
                Cell(index++);
                ShowTexture(picture, Sampler(filter, address), new Vector4(2.3f, 1.7f, 0.6f, 0));
            }
        }
        Cell(index++);
        ShowTexture(picture, Sampler(Filter.MinMagMipLinear, maximum: 1), new Vector4(1, 1, 3, 0));
        Cell(index++);
        ShowTexture(picture, null, new Vector4(1.5f, 1.5f, 0.5f, 0));
        return Read(texture);
    }

    private byte[] UpdatedTexture()
    {
        var (texture, view) = Target();
        Begin(null, view);
        context.PixelShader.Set(Pixel(Textured));
        var picture = Texture(Format.R8G8B8A8_UNorm, BindFlags.ShaderResource, mips: 2, width: 8, height: 8);
        var resource = Own(new ShaderResourceView(device, picture));
        var sampler = Sampler(Filter.MinMagMipPoint);
        context.UpdateSubresource(new uint[64], picture, 0, 32);
        context.UpdateSubresource(new uint[16], picture, 1, 16);
        for (var i = 0; i < 4; i++)
        {
            Cell(i, 2);
            ShowTexture(resource, sampler, new Vector4(1, 1, i % 2, 0)); // the contents before the update below
            var data = Enumerable.Range(0, 64).Select(value => (uint)(value * 0x030507 * (i + 1)) | 0xFF000000).ToArray();
            context.UpdateSubresource(data, picture, i % 2, 32);
        }
        return Read(texture);
    }

    // ---- depth and stencil ----

    private DepthStencilState Depth(Comparison comparison, bool write = true)
    {
        var description = DepthStencilStateDescription.Default();
        description.DepthComparison = comparison;
        description.DepthWriteMask = write ? DepthWriteMask.All : DepthWriteMask.Zero;
        return Own(new DepthStencilState(device, description));
    }

    private (Texture2D Texture, DepthStencilView View, ShaderResourceView Resource) DepthTarget()
    {
        var texture = Texture(Format.R32G8X24_Typeless, BindFlags.DepthStencil | BindFlags.ShaderResource);
        var view = Own(new DepthStencilView(device, texture, new DepthStencilViewDescription
        {
            Format = Format.D32_Float_S8X24_UInt,
            Dimension = DepthStencilViewDimension.Texture2D,
        }));
        context.ClearDepthStencilView(view, DepthStencilClearFlags.Depth | DepthStencilClearFlags.Stencil, 1, 0);
        var description = new ShaderResourceViewDescription { Format = Format.R32_Float_X8X24_Typeless, Dimension = ShaderResourceViewDimension.Texture2D };
        description.Texture2D.MipLevels = 1;
        return (texture, view, Own(new ShaderResourceView(device, texture, description)));
    }

    private void Colour(float r, float g, float b, float a = 1)
    {
        context.PixelShader.SetConstantBuffer(2, Constants(new Vector4(r, g, b, a)));
    }

    private byte[] DepthRead()
    {
        var (texture, view) = Target(Format.R32G32B32A32_Float);
        var (_, depth, resource) = DepthTarget();
        Begin(depth, view);
        context.ClearDepthStencilView(depth, DepthStencilClearFlags.Depth | DepthStencilClearFlags.Stencil, 0, 0);
        context.OutputMerger.SetDepthStencilState(Depth(Comparison.GreaterEqual));
        context.PixelShader.Set(Pixel(FlatColour));
        for (var i = 0; i < 12; i++)
        {
            Cell(i % 8, 3);
            Colour(i / 12f, 0.5f, 0, 0.25f);
            DrawAt(i % 5 * 0.2f);
        }
        var first = Read(texture);
        context.OutputMerger.SetRenderTargets(null, view);
        context.Rasterizer.SetViewport(0, 0, Size, Size);
        context.PixelShader.Set(Pixel(Textured));
        ShowTexture(resource, Sampler(Filter.MinMagMipPoint), new Vector4(1, 1, 0, 0));
        return Join(first, Read(texture));
    }

    private byte[] ReadOnlyDepth()
    {
        var (texture, view) = Target(Format.R32G32B32A32_Float);
        var (depthTexture, depth, resource) = DepthTarget();
        Begin(depth, view);
        context.ClearDepthStencilView(depth, DepthStencilClearFlags.Depth | DepthStencilClearFlags.Stencil, 0.5f, 0);
        context.PixelShader.Set(Pixel(FlatColour));
        Colour(1, 0, 0);
        Cell(0, 2);
        context.OutputMerger.SetDepthStencilState(Depth(Comparison.Always));
        DrawAt(0.75f);
        var readOnly = Own(new DepthStencilView(device, depthTexture, new DepthStencilViewDescription
        {
            Format = Format.D32_Float_S8X24_UInt,
            Dimension = DepthStencilViewDimension.Texture2D,
            Flags = DepthStencilViewFlags.ReadOnlyDepth | DepthStencilViewFlags.ReadOnlyStencil,
        }));
        context.Rasterizer.SetViewport(0, 0, Size, Size);
        context.OutputMerger.SetRenderTargets(readOnly, view);
        context.OutputMerger.SetDepthStencilState(Depth(Comparison.Less, false));
        context.PixelShader.Set(Pixel(Textured));
        context.VertexShader.SetConstantBuffer(3, Constants(new PlaceData { Depth = 0.6f }));
        ShowTexture(resource, Sampler(Filter.MinMagMipPoint), new Vector4(1, 1, 0, 0));
        // writable again: the shader view goes away
        context.OutputMerger.SetRenderTargets(depth, view);
        Cell(3, 2);
        context.OutputMerger.SetDepthStencilState(Depth(Comparison.Always));
        context.Draw(3, 0);
        return Read(texture);
    }

    private byte[] ShadowMap()
    {
        // two cascades side by side in one map, drawn without a pixel shader and compared while sampling
        var map = Texture(Format.R32_Typeless, BindFlags.DepthStencil | BindFlags.ShaderResource, width: Size * 2);
        var depth = Own(new DepthStencilView(device, map, new DepthStencilViewDescription { Format = Format.D32_Float, Dimension = DepthStencilViewDimension.Texture2D }));
        var description = new ShaderResourceViewDescription { Format = Format.R32_Float, Dimension = ShaderResourceViewDimension.Texture2D };
        description.Texture2D.MipLevels = 1;
        var resource = Own(new ShaderResourceView(device, map, description));
        Begin(null);
        context.ClearDepthStencilView(depth, DepthStencilClearFlags.Depth, 1, 0);
        context.OutputMerger.SetRenderTargets(depth, (RenderTargetView?)null);
        context.OutputMerger.SetDepthStencilState(Depth(Comparison.Less));
        context.PixelShader.Set(null);
        context.Rasterizer.SetViewport(4, 4, 40, 40);
        DrawAt(0.3f);
        context.Rasterizer.SetViewport(Size + 10, 10, 30, 50);
        DrawAt(0.7f);
        var (texture, view) = Target();
        context.OutputMerger.SetRenderTargets(null, view);
        context.Rasterizer.SetViewport(0, 0, Size, Size);
        context.PixelShader.SetShaderResource(0, resource);
        context.PixelShader.SetSampler(0, Sampler(Filter.ComparisonMinMagLinearMipPoint, TextureAddressMode.Border, Comparison.Less));
        context.PixelShader.Set(Pixel("""
            Texture2D map : register(t0); SamplerComparisonState compare : register(s0);
            float4 main(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
            {
                return float4(map.SampleCmpLevelZero(compare, uv, 0.5), map.SampleCmpLevelZero(compare, uv, 0.2), map.Load(int3(position.xy * float2(2, 1), 0)).r, 1);
            }
            """));
        context.Draw(3, 0);
        return Read(texture);
    }

    private byte[] Stencil()
    {
        var (texture, view) = Target();
        var (depthTexture, depth, _) = DepthTarget();
        Begin(depth, view);
        context.ClearDepthStencilView(depth, DepthStencilClearFlags.Depth | DepthStencilClearFlags.Stencil, 1, 2);
        var face = new DepthStencilOperationDescription
        {
            FailOperation = StencilOperation.Keep,
            DepthFailOperation = StencilOperation.IncrementAndClamp,
            PassOperation = StencilOperation.Replace,
            Comparison = Comparison.NotEqual,
        };
        var description = DepthStencilStateDescription.Default();
        description.IsStencilEnabled = true;
        description.FrontFace = face;
        description.BackFace = face;
        var state = Own(new DepthStencilState(device, description));
        context.PixelShader.Set(Pixel(FlatColour));
        for (var i = 0; i < 8; i++)
        {
            Cell(i % 5, 3);
            Colour(i / 8f, 1, 0.5f);
            context.OutputMerger.SetDepthStencilState(state, i % 4);
            DrawAt(1 - i * 0.12f);
        }
        // stencil itself, through its own view
        var resource = new ShaderResourceViewDescription { Format = Format.X32_Typeless_G8X24_UInt, Dimension = ShaderResourceViewDimension.Texture2D };
        resource.Texture2D.MipLevels = 1;
        var (values, target) = Target();
        context.OutputMerger.SetRenderTargets(null, target);
        context.Rasterizer.SetViewport(0, 0, Size, Size);
        context.OutputMerger.SetDepthStencilState(null);
        context.PixelShader.SetShaderResource(0, Own(new ShaderResourceView(device, depthTexture, resource)));
        context.PixelShader.Set(Pixel("Texture2D<uint2> stencil : register(t0); float4 main(float4 position : SV_Position) : SV_Target { return stencil.Load(int3(position.xy, 0)).g / 16.0; }"));
        context.Draw(3, 0);
        return Join(Read(texture), Read(values));
    }

    // ---- blending and targets ----

    private BlendState Blend(BlendOption source, BlendOption destination, BlendOperation operation = BlendOperation.Add, ColorWriteMaskFlags mask = ColorWriteMaskFlags.All)
    {
        var description = BlendStateDescription.Default();
        description.RenderTarget[0].IsBlendEnabled = true;
        description.RenderTarget[0].SourceBlend = source;
        description.RenderTarget[0].DestinationBlend = destination;
        description.RenderTarget[0].BlendOperation = operation;
        description.RenderTarget[0].SourceAlphaBlend = BlendOption.One;
        description.RenderTarget[0].DestinationAlphaBlend = BlendOption.InverseSourceAlpha;
        description.RenderTarget[0].AlphaBlendOperation = BlendOperation.Add;
        description.RenderTarget[0].RenderTargetWriteMask = mask;
        return Own(new BlendState(device, description));
    }

    private byte[] Blending()
    {
        var (texture, view) = Target();
        context.ClearRenderTargetView(view, new RawColor4(0.3f, 0.6f, 0.9f, 0.5f));
        Begin(null, view);
        context.PixelShader.Set(Pixel(FlatColour));
        var states = new BlendState?[]
        {
            Blend(BlendOption.SourceAlpha, BlendOption.InverseSourceAlpha), Blend(BlendOption.One, BlendOption.One), Blend(BlendOption.DestinationColor, BlendOption.Zero),
            Blend(BlendOption.One, BlendOption.One, BlendOperation.ReverseSubtract), Blend(BlendOption.One, BlendOption.One, BlendOperation.Maximum),
            Blend(BlendOption.One, BlendOption.Zero, BlendOperation.Add, ColorWriteMaskFlags.Green | ColorWriteMaskFlags.Alpha), null,
        };
        for (var i = 0; i < states.Length; i++)
        {
            Cell(i, 3);
            Colour(0.5f, 0.25f, 0.125f, 0.4f);
            context.OutputMerger.SetBlendState(states[i]);
            context.Draw(3, 0);
            context.Draw(3, 0);
        }
        Cell(7, 3);
        context.OutputMerger.SetBlendState(Blend(BlendOption.BlendFactor, BlendOption.InverseBlendFactor), new RawColor4(0.1f, 0.5f, 0.9f, 1), 0xFFFFFFFF);
        context.Draw(3, 0);
        return Read(texture);
    }

    private const string FourOutputs = """
        struct Output { float4 a : SV_Target0; float4 b : SV_Target1; float4 c : SV_Target2; float4 d : SV_Target3; };
        Output main(float4 position : SV_Position, float2 uv : TEXCOORD0)
        {
            Output o;
            o.a = float4(uv, 0, 0.5); o.b = float4(0, uv, 0.5); o.c = float4(uv.yx, 1, 0.5); o.d = float4(1 - uv, 0.5, 0.5);
            return o;
        }
        """;

    private byte[] IndependentTargets()
    {
        var targets = Enumerable.Range(0, 4).Select(_ => Target()).ToArray();
        foreach (var (_, view) in targets)
        {
            context.ClearRenderTargetView(view, new RawColor4(0.5f, 0.5f, 0.5f, 0.5f));
        }
        Begin(null, targets.Select(target => target.View).ToArray());
        // described the way the hair pass does it: everything that is not used stays zero
        var description = new BlendStateDescription { IndependentBlendEnable = true };
        description.RenderTarget[1].RenderTargetWriteMask = ColorWriteMaskFlags.Red | ColorWriteMaskFlags.Green | ColorWriteMaskFlags.Blue;
        description.RenderTarget[3].RenderTargetWriteMask = ColorWriteMaskFlags.Red | ColorWriteMaskFlags.Green;
        context.OutputMerger.SetBlendState(Own(new BlendState(device, description)));
        context.PixelShader.Set(Pixel(FourOutputs));
        context.Draw(3, 0);
        return Join(targets.Select(target => Read(target.Texture)).ToArray());
    }

    private byte[] TargetWithoutOutput()
    {
        // The second target has no output in the shader, and has to keep what it holds.
        var (first, a) = Target();
        var (second, b) = Target();
        context.ClearRenderTargetView(b, new RawColor4(0.2f, 0.4f, 0.6f, 0.8f));
        Begin(null, a, b);
        context.PixelShader.Set(Pixel(FlatColour));
        Colour(1, 0.5f, 0);
        context.Draw(3, 0);
        return Join(Read(first), Read(second));
    }

    private byte[] EmptyTargetSlot()
    {
        var (first, a) = Target(samples: 4);
        var (last, d) = Target(samples: 4);
        Begin(null, a, null!, null!, d);
        context.PixelShader.Set(Pixel(FourOutputs));
        context.OutputMerger.SetBlendState(null, null, 0x7u); // and one of the samples left out
        context.Draw(3, 0);
        var (resolved, _) = Target();
        context.ResolveSubresource(first, 0, resolved, 0, Format.R8G8B8A8_UNorm);
        var one = Read(resolved);
        context.ResolveSubresource(last, 0, resolved, 0, Format.R8G8B8A8_UNorm);
        return Join(one, Read(resolved));
    }

    // ---- multisampling ----

    private RasterizerState Raster(CullMode cull = CullMode.None, bool lines = false, FillMode fill = FillMode.Solid, int bias = 0, float slope = 0, bool clip = true, bool counterClockwise = false)
    {
        return Own(new RasterizerState(device, new RasterizerStateDescription
        {
            CullMode = cull,
            FillMode = fill,
            IsDepthClipEnabled = clip,
            IsMultisampleEnabled = true,
            IsAntialiasedLineEnabled = lines,
            DepthBias = bias,
            SlopeScaledDepthBias = slope,
            IsFrontCounterClockwise = counterClockwise,
        }));
    }

    private const string Triangle = """
        float4 main(uint id : SV_VertexID, uint instance : SV_InstanceID) : SV_Position
        {
            float2 corners[3] = { float2(-0.9, -0.7), float2(0.1, 0.95), float2(0.8, -0.85) };
            return float4(corners[id % 3] * (1 - instance * 0.3), 0.2 + 0.3 * (id % 3), 1);
        }
        """;

    private byte[] MultisampleResolve(Format format)
    {
        var (texture, view) = Target(format, 4);
        var depthTexture = Texture(Format.R32G8X24_Typeless, BindFlags.DepthStencil, 4);
        var depth = Own(new DepthStencilView(device, depthTexture, new DepthStencilViewDescription { Format = Format.D32_Float_S8X24_UInt, Dimension = DepthStencilViewDimension.Texture2DMultisampled }));
        context.ClearRenderTargetView(view, new RawColor4(0, 0, 0.5f, 1));
        context.ClearDepthStencilView(depth, DepthStencilClearFlags.Depth | DepthStencilClearFlags.Stencil, 0, 0);
        Begin(depth, view);
        context.OutputMerger.SetDepthStencilState(Depth(Comparison.GreaterEqual));
        context.Rasterizer.State = Raster();
        context.VertexShader.Set(Vertex(Triangle));
        context.PixelShader.Set(Pixel(FlatColour));
        Colour(1, 0.5f, 0.25f);
        context.DrawInstanced(3, 1, 0, 0);
        Colour(0, 1, 0);
        context.DrawInstanced(3, 1, 1, 1);
        var (resolved, _) = Target(format);
        context.ResolveSubresource(texture, 0, resolved, 0, format);
        return Read(resolved);
    }

    private byte[] MultisampleRead()
    {
        var picture = Texture(Format.R8G8B8A8_UNorm, BindFlags.RenderTarget | BindFlags.ShaderResource, 4);
        var target = Own(new RenderTargetView(device, picture));
        context.ClearRenderTargetView(target, new RawColor4(0, 0, 0.25f, 0));
        var depthTexture = Texture(Format.R32G8X24_Typeless, BindFlags.DepthStencil | BindFlags.ShaderResource, 4);
        var depth = Own(new DepthStencilView(device, depthTexture, new DepthStencilViewDescription { Format = Format.D32_Float_S8X24_UInt, Dimension = DepthStencilViewDimension.Texture2DMultisampled }));
        context.ClearDepthStencilView(depth, DepthStencilClearFlags.Depth, 1, 0);
        Begin(depth, target);
        context.Rasterizer.State = Raster();
        context.VertexShader.Set(Vertex(Triangle));
        context.PixelShader.Set(Pixel(FlatColour));
        Colour(1, 0.5f, 0.25f);
        context.Draw(3, 0);
        var (texture, view) = Target(Format.R32G32B32A32_Float);
        Begin(null, view);
        var description = new ShaderResourceViewDescription { Format = Format.R32_Float_X8X24_Typeless, Dimension = ShaderResourceViewDimension.Texture2DMultisampled };
        context.PixelShader.SetShaderResources(0, Own(new ShaderResourceView(device, picture)), Own(new ShaderResourceView(device, depthTexture, description)));
        context.PixelShader.Set(Pixel("""
            Texture2DMS<float4> picture : register(t0); Texture2DMS<float> depth : register(t1);
            float4 main(float4 position : SV_Position, uint index : SV_SampleIndex) : SV_Target
            {
                int2 pixel = position.xy;
                return float4(picture.Load(pixel, 0).r, picture.Load(pixel, 3).g, depth.Load(pixel, 1), depth.Load(pixel, 2));
            }
            """));
        context.Draw(3, 0);
        return Read(texture);
    }

    private byte[] AlphaToCoverage()
    {
        var (texture, view) = Target(samples: 4);
        Begin(null, view);
        var description = BlendStateDescription.Default();
        description.AlphaToCoverageEnable = true;
        context.OutputMerger.BlendState = Own(new BlendState(device, description));
        context.PixelShader.Set(Pixel(FlatColour));
        for (var i = 0; i < 16; i++)
        {
            Cell(i);
            Colour(1, 1, 1, i / 15f);
            context.Draw(3, 0);
        }
        var (resolved, _) = Target();
        context.ResolveSubresource(texture, 0, resolved, 0, Format.R8G8B8A8_UNorm);
        return Read(resolved);
    }

    private byte[] TypelessSrgb()
    {
        var texture = Texture(Format.R8G8B8A8_Typeless, BindFlags.RenderTarget | BindFlags.ShaderResource);
        var plain = Own(new RenderTargetView(device, texture, new RenderTargetViewDescription { Format = Format.R8G8B8A8_UNorm, Dimension = RenderTargetViewDimension.Texture2D }));
        var srgb = Own(new RenderTargetView(device, texture, new RenderTargetViewDescription { Format = Format.R8G8B8A8_UNorm_SRgb, Dimension = RenderTargetViewDimension.Texture2D }));
        context.ClearRenderTargetView(plain, new RawColor4(0.5f, 0.5f, 0.5f, 1));
        Begin(null, plain);
        context.PixelShader.Set(Pixel(FlatColour));
        Colour(0.1f, 0.4f, 0.7f);
        Cell(0, 2);
        context.Draw(3, 0);
        context.OutputMerger.SetRenderTargets(null, srgb);
        Cell(1, 2);
        context.Draw(3, 0);
        return Read(texture);
    }

    // ---- geometry ----

    private byte[] Lines(int samples)
    {
        var (texture, view) = Target(samples: samples);
        Begin(null, view);
        context.VertexShader.Set(Vertex("""
            float4 main(uint id : SV_VertexID) : SV_Position
            {
                float angle = id * 0.7;
                return float4(cos(angle) * (0.3 + id * 0.05), sin(angle) * (0.3 + id * 0.05), 0.5, 1);
            }
            """));
        context.PixelShader.Set(Pixel(FlatColour));
        var alpha = Blend(BlendOption.SourceAlpha, BlendOption.InverseSourceAlpha);
        context.OutputMerger.SetBlendState(alpha);
        Colour(1, 1, 0);
        context.Rasterizer.State = Raster(lines: samples > 1);
        context.InputAssembler.PrimitiveTopology = PrimitiveTopology.LineList;
        context.Draw(12, 0);
        Colour(0, 1, 1);
        context.Rasterizer.State = Raster(lines: false);
        context.InputAssembler.PrimitiveTopology = PrimitiveTopology.LineStrip;
        context.Draw(6, 3);
        if (samples == 1)
        {
            return Read(texture);
        }
        var (resolved, _) = Target();
        context.ResolveSubresource(texture, 0, resolved, 0, Format.R8G8B8A8_UNorm);
        return Read(resolved);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SceneVertex(float x, float y, uint colour, float u, float v)
    {
        public Vector4 Position = new(x, y, 0.5f, 1);
        public uint Colour = colour;
        public Vector2 Coordinate = new(u, v);
    }

    private const string VertexColour = """
        struct Input { float4 position : POSITION; float4 colour : COLOR0; float2 uv : TEXCOORD0; };
        struct Output { float4 position : SV_Position; float4 colour : COLOR0; };
        Output main(Input input) { Output o; o.position = input.position; o.colour = input.colour * float4(input.uv, 1, 1); return o; }
        """;

    private void SetVertexColourInput()
    {
        var bytes = SceneShaders.Compile(VertexColour, "vs_5_0");
        context.VertexShader.Set(Own(new VertexShader(device, bytes)));
        context.PixelShader.Set(Pixel("float4 main(float4 position : SV_Position, float4 colour : COLOR0) : SV_Target { return colour; }"));
        context.InputAssembler.InputLayout = Own(new InputLayout(device, bytes,
        [
            new InputElement("POSITION", 0, Format.R32G32B32A32_Float, 0, 0),
            new InputElement("COLOR", 0, Format.R8G8B8A8_UNorm, 16, 0),
            new InputElement("TEXCOORD", 0, Format.R32G32_Float, 20, 0),
        ]));
    }

    private byte[] Indexed()
    {
        var (texture, view) = Target();
        Begin(null, view);
        SetVertexColourInput();
        context.Rasterizer.State = Raster();
        var vertices = new List<SceneVertex>();
        for (var i = 0; i < 4; i++)
        {
            float x = i % 2 - 1, y = i / 2 - 1;
            vertices.AddRange([new(x, y, 0xFF0000FF, 1, 1), new(x + 0.9f, y, 0xFF00FF00, 1, 0.5f), new(x, y + 0.9f, 0xFFFF0000, 1, 1), new(x + 0.9f, y + 0.9f, 0xFFFFFFFF, 0.5f, 1)]);
        }
        var buffer = Own(Buffer.Create(device, BindFlags.VertexBuffer, vertices.ToArray()));
        var narrow = Own(Buffer.Create(device, BindFlags.IndexBuffer, new ushort[] { 9, 9, 9, 0, 1, 2, 2, 1, 3 }));
        var wide = Own(Buffer.Create(device, BindFlags.IndexBuffer, new uint[] { 0, 1, 2, 2, 1, 3 }));
        var stride = Unsafe.SizeOf<SceneVertex>();
        context.InputAssembler.SetVertexBuffers(0, new VertexBufferBinding(buffer, stride, 0));
        context.InputAssembler.SetIndexBuffer(narrow, Format.R16_UInt, 0);
        context.DrawIndexed(6, 3, 0);
        context.DrawIndexed(3, 3, 4);
        context.InputAssembler.SetIndexBuffer(wide, Format.R32_UInt, 0);
        context.DrawIndexed(6, 0, 8);
        context.InputAssembler.SetVertexBuffers(0, new VertexBufferBinding(buffer, stride, stride * 12));
        context.InputAssembler.SetIndexBuffer(wide, Format.R32_UInt, 12);
        context.DrawIndexed(3, 0, 0);
        context.InputAssembler.SetIndexBuffer(null, Format.Unknown, 0);
        return Read(texture);
    }

    private byte[] Instanced()
    {
        var (texture, view) = Target();
        Begin(null, view);
        var offsets = Enumerable.Range(0, 9).Select(i => new Vector4(i % 3 * 0.6f - 0.8f, i / 3 * 0.6f - 0.8f, i / 9f, 1)).ToArray();
        var buffer = Own(Buffer.Create(device, BindFlags.ShaderResource, offsets, 144, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 16));
        context.VertexShader.SetShaderResource(0, Own(new ShaderResourceView(device, buffer)));
        context.VertexShader.Set(Vertex("""
            StructuredBuffer<float4> offsets : register(t0);
            struct Output { float4 position : SV_Position; float4 colour : COLOR0; };
            Output main(uint id : SV_VertexID, uint instance : SV_InstanceID)
            {
                Output o;
                o.position = float4(offsets[instance].xy + float2(id & 1, id >> 1) * 0.5, 0.5, 1);
                o.colour = float4(offsets[instance].z, 1 - offsets[instance].z, 0.5, 1);
                return o;
            }
            """));
        context.PixelShader.Set(Pixel("float4 main(float4 position : SV_Position, float4 colour : COLOR0) : SV_Target { return colour; }"));
        context.Rasterizer.State = Raster();
        context.InputAssembler.SetIndexBuffer(Own(Buffer.Create(device, BindFlags.IndexBuffer, new ushort[] { 0, 1, 2, 2, 1, 3 })), Format.R16_UInt, 0);
        context.DrawIndexedInstanced(6, 9, 0, 0, 0);
        Cell(3, 2);
        context.DrawInstanced(3, 5, 0, 0);
        return Read(texture);
    }

    private byte[] Rasterizer()
    {
        var (texture, view) = Target();
        var (depthTexture, depth, resource) = DepthTarget();
        context.ClearDepthStencilView(depth, DepthStencilClearFlags.Depth, 1, 0);
        Begin(depth, view);
        context.VertexShader.Set(Vertex(Triangle));
        context.PixelShader.Set(Pixel(FlatColour));
        context.OutputMerger.SetDepthStencilState(Depth(Comparison.LessEqual));
        var states = new RasterizerState?[]
        {
            Raster(CullMode.Back), Raster(CullMode.Front), Raster(CullMode.Back, counterClockwise: true), Raster(fill: FillMode.Wireframe),
            Raster(bias: 100000, slope: 1.5f), Raster(bias: -100000, clip: false), null,
        };
        for (var i = 0; i < states.Length; i++)
        {
            Cell(i, 3);
            context.Rasterizer.State = states[i];
            Colour(i / 7f, 1, 0.5f);
            context.Draw(3, 0);
        }
        var colours = Read(texture);
        context.Rasterizer.State = null;
        Begin(null, view);
        context.PixelShader.Set(Pixel(Textured));
        ShowTexture(resource, Sampler(Filter.MinMagMipPoint), new Vector4(1, 1, 0, 0));
        GC.KeepAlive(depthTexture);
        return Join(colours, Read(texture));
    }

    // ---- state ----

    private byte[] TargetStillRead()
    {
        var (first, a) = Target(more: BindFlags.ShaderResource);
        var (second, b) = Target();
        var resource = Own(new ShaderResourceView(device, first));
        var sampler = Sampler(Filter.MinMagMipPoint);
        context.ClearRenderTargetView(a, new RawColor4(0.2f, 0.9f, 0.4f, 1));
        Begin(null, b);
        context.PixelShader.Set(Pixel(Textured));
        ShowTexture(resource, sampler, new Vector4(1, 1, 0, 0));
        // still bound for reading: becomes empty, and stays empty after the target is gone
        context.OutputMerger.SetRenderTargets(null, a);
        Cell(0, 2);
        context.Draw(3, 0);
        context.OutputMerger.SetRenderTargets(null, b);
        Cell(1, 2);
        context.Draw(3, 0);
        // bound for reading while it is a target: also empty
        context.OutputMerger.SetRenderTargets(null, a);
        context.PixelShader.SetShaderResource(5, resource);
        Cell(3, 2);
        context.Draw(3, 0);
        return Join(Read(first), Read(second));
    }

    private byte[] StatePutBack()
    {
        // what RenderTargetSwitch does around a pass
        var (first, a) = Target();
        var (second, b) = Target();
        var (_, depth, _) = DepthTarget();
        Begin(depth, a);
        var state = Raster();
        context.Rasterizer.State = state;
        Cell(1, 2);
        var targets = context.OutputMerger.GetRenderTargets(4, out var oldDepth);
        var viewports = context.Rasterizer.GetViewports<RawViewportF>();
        var all = new RawViewportF[15];
        context.Rasterizer.GetViewports(all);
        var oldState = context.Rasterizer.State;

        context.OutputMerger.SetRenderTargets(null, b);
        context.Rasterizer.State = null;
        context.Rasterizer.SetViewports([new RawViewportF { X = 5, Y = 6, Width = 7, Height = 8, MaxDepth = 1 }]);
        context.PixelShader.Set(Pixel(FlatColour));
        Colour(1, 1, 1);
        context.Draw(3, 0);

        context.OutputMerger.SetRenderTargets(oldDepth, targets);
        context.Rasterizer.State = oldState;
        context.Rasterizer.SetViewports(viewports);
        oldDepth?.Dispose();
        oldState?.Dispose();
        foreach (var target in targets)
        {
            target?.Dispose();
        }
        Colour(0, 0.5f, 1);
        context.Draw(3, 0);
        context.Rasterizer.SetViewports(all);
        context.Draw(3, 0);
        var counts = new[] { (byte)viewports.Length, (byte)targets.Count(target => target != null), (byte)(all[0].X / 8), (byte)all[1].Width };
        return Join(Read(first), Read(second), counts);
    }

    private byte[] DisposedWhileBound()
    {
        var (texture, view) = Target();
        Begin(null, view);
        context.PixelShader.Set(Pixel(Textured));
        for (var i = 0; i < 4; i++)
        {
            var picture = Picture(Format.R8G8B8A8_UNorm, 16, 16, 0, 0, 4);
            var resource = new ShaderResourceView(device, picture);
            var constants = Buffer.Create(device, BindFlags.ConstantBuffer, new[] { new Vector4(1 + i, 1, 0, 0) });
            context.PixelShader.SetShaderResource(5, resource);
            context.PixelShader.SetConstantBuffer(2, constants);
            picture.Dispose();
            resource.Dispose();
            resource.Dispose();
            constants.Dispose();
            context.Flush();
            Cell(i, 2);
            context.Draw(3, 0);
        }
        return Read(texture);
    }

    // ---- compute ----

    private (Buffer Buffer, ShaderResourceView Resource, UnorderedAccessView Unordered) Unordered(int count, int stride, float[]? data = null)
    {
        var buffer = Own(new Buffer(device, count * stride, ResourceUsage.Default, BindFlags.ShaderResource | BindFlags.UnorderedAccess, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, stride));
        var source = Own(new Buffer(device, count * stride, ResourceUsage.Dynamic, BindFlags.ShaderResource, CpuAccessFlags.Write, ResourceOptionFlags.BufferStructured, stride));
        Write(source, data ?? new float[count * stride / 4]);
        context.CopyResource(source, buffer);
        return (buffer, Own(new ShaderResourceView(device, buffer)), Own(new UnorderedAccessView(device, buffer)));
    }

    private byte[] ComputeChain()
    {
        var a = Unordered(64, 16);
        var b = Unordered(64, 16);
        var add = Compute("""
            RWStructuredBuffer<float4> data : register(u0); cbuffer Colour : register(b1) { float4 value; };
            [numthreads(8, 1, 1)] void main(uint3 id : SV_DispatchThreadID) { data[id.x] = data[id.x] * 2 + value * (id.x + 1); }
            """);
        var copy = Compute("""
            StructuredBuffer<float4> source : register(t2); RWStructuredBuffer<float4> target : register(u0);
            [numthreads(8, 1, 1)] void main(uint3 id : SV_DispatchThreadID) { target[id.x] = source[63 - id.x] + target[id.x]; }
            """);
        var constants = Constants(new Vector4(1, 2, 3, 4) / 1024);
        context.ComputeShader.SetConstantBuffer(1, constants);
        for (var round = 0; round < 3; round++)
        {
            context.ComputeShader.Set(add);
            context.ComputeShader.SetShaderResource(2, null);
            context.ComputeShader.SetUnorderedAccessView(0, a.Unordered);
            for (var i = 0; i < 3; i++) // each one reads what the one before wrote
            {
                context.Dispatch(8, 1, 1);
                Write(constants, new Vector4(i, round, 1, 2) / 1024);
            }
            context.ComputeShader.Set(copy);
            context.ComputeShader.SetUnorderedAccessView(0, b.Unordered);
            context.ComputeShader.SetShaderResource(2, a.Resource);
            context.Dispatch(8, 1, 1);
        }
        context.ComputeShader.SetUnorderedAccessView(0, null);
        var (texture, view) = Target(Format.R32G32B32A32_Float);
        Begin(null, view);
        context.PixelShader.SetShaderResource(0, b.Resource);
        context.PixelShader.Set(Pixel("StructuredBuffer<float4> data : register(t0); float4 main(float4 position : SV_Position) : SV_Target { return data[(uint)position.x]; }"));
        context.Draw(3, 0);
        return Join(Read(texture), Read(a.Buffer), Read(b.Buffer));
    }

    private byte[] ComputeCopies()
    {
        var target = Unordered(16, 16);
        var source = Own(new Buffer(device, 256, ResourceUsage.Dynamic, BindFlags.ShaderResource, CpuAccessFlags.Write, ResourceOptionFlags.BufferStructured, 16));
        var resource = Own(new ShaderResourceView(device, source));
        context.ComputeShader.Set(Compute("""
            StructuredBuffer<float4> source : register(t0); RWStructuredBuffer<float4> target : register(u0);
            Texture2D picture : register(t1); SamplerState filter : register(s0);
            [numthreads(4, 4, 1)] void main(uint3 id : SV_DispatchThreadID, uint index : SV_GroupIndex)
            {
                target[index] = target[index] * 0.5 + source[index] + picture.SampleLevel(filter, id.xy / 4.0, 0);
            }
            """));
        context.ComputeShader.SetSampler(0, Sampler(Filter.MinMagMipLinear));
        context.ComputeShader.SetShaderResources(0, resource, Own(new ShaderResourceView(device, Picture(Format.R8G8B8A8_UNorm, 8, 8, 0, 0, 4))));
        context.ComputeShader.SetUnorderedAccessView(0, target.Unordered);
        for (var i = 0; i < 4; i++)
        {
            Write(source, Enumerable.Range(0, 16).Select(index => new Vector4(index, i, index * i, 1)).ToArray());
            context.Dispatch(1, 1, 1);
        }
        context.ComputeShader.SetUnorderedAccessView(0, null);
        return Read(target.Buffer);
    }

    private byte[] ManyDraws()
    {
        var (texture, view) = Target(Format.R16G16B16A16_Float);
        Begin(null, view);
        context.PixelShader.Set(Pixel(Textured));
        context.OutputMerger.SetBlendState(Blend(BlendOption.One, BlendOption.One));
        var pictures = Enumerable.Range(0, 7).Select(i => Own(new ShaderResourceView(device, Picture(Format.R8G8B8A8_UNorm, 8 + i, 8, 0, 0, 4)))).ToArray();
        var samplers = new[] { Sampler(Filter.MinMagMipPoint), Sampler(Filter.MinMagMipLinear, TextureAddressMode.Mirror) };
        var constants = Constants(Vector4.Zero);
        context.PixelShader.SetConstantBuffer(2, constants);
        for (var i = 0; i < 3000; i++)
        {
            context.Rasterizer.SetViewport(i * 7 % 48, i * 11 % 48, 16, 16);
            Write(constants, new Vector4(1 + i % 13 * 0.1f, 1 + i % 5 * 0.3f, 0, 0));
            context.PixelShader.SetShaderResource(5, pictures[i % pictures.Length]);
            context.PixelShader.SetSampler(1, samplers[i / 10 % 2]);
            context.Draw(3, 0);
        }
        return Read(texture);
    }

    // ---- the compute shaders of the application ----

    private ComputeShader Shipped(string name)
    {
        return Own(new ComputeShader(device, PathUtil.ReadAllBytes("Shaders\\" + name + ".cso")));
    }

    private (Buffer Buffer, ShaderResourceView Resource, UnorderedAccessView Unordered) Values(int count, int stride)
    {
        var data = new float[count * stride / 4];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = 0.25f + i * 37 % 101 / 25f;
        }
        return Unordered(count, stride, data);
    }

    private void RunCompute(string name, Buffer constants, UnorderedAccessView target, int x, int y, params ShaderResourceView?[] resources)
    {
        // as PostProcessor does it
        context.ComputeShader.Set(Shipped(name));
        context.ComputeShader.SetShaderResources(0, resources.Length, resources);
        context.ComputeShader.SetUnorderedAccessView(0, target);
        context.ComputeShader.SetConstantBuffer(0, constants);
        context.Dispatch(x, y, 1);
        context.ComputeShader.SetUnorderedAccessView(0, null);
        context.ComputeShader.SetShaderResources(0, 3, new ShaderResourceView?[] { null, null, null });
    }

    private byte[] ReduceTo1D()
    {
        var picture = Own(new ShaderResourceView(device, Picture(Format.R32G32B32A32_Float, 100, 60, 0, 0, 16)));
        var target = Unordered(121, 4);
        RunCompute("PPReduceTo1DCS", Constants(new RawInt4(11, 11, 100, 60)), target.Unordered, 11, 11, picture);
        return Read(target.Buffer);
    }

    private byte[] ReduceTo0D()
    {
        var source = Values(121, 4);
        var target = Unordered(121, 4);
        RunCompute("PPReduceTo0DCS", Constants(new RawInt4(121, 1, 0, 0)), target.Unordered, 1, 1, source.Resource);
        return Read(target.Buffer);
    }

    private byte[] LumBlend()
    {
        var source = Values(1, 4);
        var target = Values(1, 4);
        var constants = Constants(new Vector4(0.3f, 0, 0, 0));
        for (var i = 0; i < 4; i++)
        {
            RunCompute("PPLumBlendCS", constants, target.Unordered, 1, 1, i == 0 ? source.Resource : null);
        }
        return Read(target.Buffer);
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct FilterData
    {
        public fixed float Weights[60];
        public int A, B, C, D;
    }

    private static unsafe FilterData Filtering(int a, float b, int c, int d)
    {
        var data = new FilterData { A = a, B = BitConverter.SingleToInt32Bits(b), C = c, D = d };
        for (var i = 0; i < 60; i++)
        {
            data.Weights[i] = 1f / (4 + Math.Abs(i / 4 - 7));
        }
        return data;
    }

    private byte[] BloomHorizontal()
    {
        // bright enough to pass the threshold of 50
        var bright = Texture(Format.R32G32B32A32_Float, BindFlags.RenderTarget | BindFlags.ShaderResource, width: 320, height: 64);
        var view = Own(new RenderTargetView(device, bright));
        context.OutputMerger.SetRenderTargets(null, view);
        context.Rasterizer.SetViewport(0, 0, 320, 64);
        context.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
        context.VertexShader.Set(Vertex(FullScreen));
        context.PixelShader.Set(Pixel("float4 main(float4 position : SV_Position) : SV_Target { return float4(position.x, position.y * 4, (uint)position.x % 100, 1); }"));
        context.Draw(3, 0);
        context.OutputMerger.SetRenderTargets((RenderTargetView?)null);
        var luminance = Values(1, 4);
        var target = Unordered(40 * 8, 16);
        RunCompute("PPBloomFilterBPHCS", Constants(Filtering(40, 1f, 320, 64)), target.Unordered, 1, 8, Own(new ShaderResourceView(device, bright)), luminance.Resource);
        return Join(Read(bright), Read(target.Buffer));
    }

    private byte[] BloomVertical()
    {
        var source = Values(40 * 120, 16);
        var target = Unordered(40 * 120, 16);
        RunCompute("PPBloomFilterVCS", Constants(Filtering(40, BitConverter.Int32BitsToSingle(120), 40, 120)), target.Unordered, 40, 2, source.Resource, null);
        return Read(target.Buffer);
    }

    // What CableVS passes on, with values that differ in every channel and pixel.
    private const string CableVertices = """
        struct Output
        {
            float4 position : SV_Position; float3 normal : NORMAL;
            float2 uv0 : TEXCOORD0; float2 uv1 : TEXCOORD1; float2 uv2 : TEXCOORD2; float4 shadows : TEXCOORD3; float4 light : TEXCOORD4;
            float4 colour0 : COLOR0; float4 colour1 : COLOR1; float4 tint : COLOR2;
            float4 tangent : TEXCOORD5; float4 bitangent : TEXCOORD6; float3 relative : TEXCOORD7;
        };
        Output main(uint id : SV_VertexID)
        {
            float2 uv = float2((id << 1) & 2, id & 2);
            Output o;
            o.position = float4(uv * float2(2, -2) + float2(-1, 1), 0.5, 1);
            o.normal = float3(uv - 0.5, 0.4); o.uv0 = uv; o.uv1 = uv * 0.7 + 0.1; o.uv2 = 1 - uv * 0.4;
            o.shadows = 1; o.light = float4(uv, 0.5, 1);
            o.colour0 = float4(uv * 0.5, 0.3, 1); o.colour1 = float4(0.2, uv * 0.5, 1); o.tint = float4(0.9, 0.5, uv.x * 0.5, 1);
            o.tangent = float4(0.3, uv.y - 0.2, uv.x + 0.1, 1); o.bitangent = float4(uv, 9, 9); o.relative = 7;
            return o;
        }
        """;

    private byte[] Cable(string shader, int count)
    {
        var targets = Enumerable.Range(0, count).Select(_ => Target(count == 1 ? Format.R32G32B32A32_Float : Format.R8G8B8A8_UNorm)).ToArray();
        Begin(null, targets.Select(target => target.View).ToArray());
        context.VertexShader.Set(Vertex(CableVertices));
        context.PixelShader.Set(Own(new PixelShader(device, PathUtil.ReadAllBytes("Shaders\\" + shader + ".cso"))));
        context.PixelShader.SetShaderResource(0, Own(new ShaderResourceView(device, Picture(Format.R8G8B8A8_UNorm, 16, 16, 0, 0, 4))));
        context.PixelShader.SetSampler(0, Sampler(Filter.MinMagMipPoint));
        context.PixelShader.SetSampler(1, Sampler(Filter.ComparisonMinMagMipPoint, TextureAddressMode.Clamp, Comparison.Less));
        context.PixelShader.SetConstantBuffer(10, Constants(new Vector4(0.8f, 0.6f, 0, 0)));
        context.PixelShader.SetConstantBuffer(2, Constants(new RawInt4(1, 1, 0, 0)));
        for (var mode = 0; mode < 6; mode++)
        {
            Cell(mode);
            // PSSceneVars: seven vectors for the light, then no shadows, the mode, and which of the colours or coordinates
            var light = Enumerable.Range(0, 28).Select(i => BitConverter.SingleToInt32Bits(i < 3 ? 0.577f : i == 3 ? 1 : 0.1f + i % 5 * 0.15f));
            var scene = Own(new Buffer(device, 128, ResourceUsage.Dynamic, BindFlags.ConstantBuffer, CpuAccessFlags.Write, ResourceOptionFlags.None, 0));
            Write(scene, light.Concat([0, mode, 2, 1]).ToArray());
            context.PixelShader.SetConstantBuffer(0, scene);
            context.Draw(3, 0);
        }
        return Join(targets.Select(target => Read(target.Texture)).ToArray());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInt4(int x, int y, int z, int w)
    {
        public int X = x, Y = y, Z = z, W = w;
    }
}
