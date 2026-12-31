// Compiled twice, against Direct3D 11 and against the Direct3D 12 layer. See the project file.
using System.Diagnostics;
using System.Runtime.CompilerServices;
using CodeWalker;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Mathematics.Interop;
#if DIRECT3D12
using CodeWalker.Rendering.Direct3D12;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
#else
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using Buffer = SharpDX.Direct3D11.Buffer;
using Device = SharpDX.Direct3D11.Device;
using MapFlags = SharpDX.Direct3D11.MapFlags;
#endif

#if DIRECT3D12
namespace Direct3D12Benchmarks.Layer;
#else
namespace Direct3D12Benchmarks.Reference;
#endif

/// <summary>
/// A frame of draws like those of the solid pass of the world view: the mesh shaders into the G-buffer, with what
/// ShaderBatch sets for each geometry. The triangles are tiny, so the GPU keeps up and the CPU cost shows.
/// </summary>
internal sealed class Draws
{
    public const int Count = 5000;

    private readonly Device device;
    private readonly DeviceContext context;
    private readonly RenderTargetView[] targets = new RenderTargetView[4];
    private readonly DepthStencilView depth;
    private readonly (VertexShader Shader, InputLayout Layout)[] vertexShaders;
    private readonly PixelShader pixelShader;
    private readonly Buffer[] vertices = new Buffer[300];
    private readonly Buffer[] indices = new Buffer[300];
    private readonly ShaderResourceView[] textures = new ShaderResourceView[400];
    private readonly Buffer[] vertexConstants;
    private readonly Buffer[] pixelConstants;
    private readonly SamplerState sampler;
    private readonly BlendState blend;
    private readonly DepthStencilState depthState;
    private readonly RasterizerState rasterizer;

    public Draws(Device device)
    {
        this.device = device;
        context = device.ImmediateContext;
        for (var i = 0; i < targets.Length; i++)
        {
            targets[i] = new RenderTargetView(device, Texture(Format.R8G8B8A8_UNorm, BindFlags.RenderTarget, 256));
        }
        depth = new DepthStencilView(device, Texture(Format.D32_Float_S8X24_UInt, BindFlags.DepthStencil, 256));
        InputElement[] plain = [new("POSITION", 0, Format.R32G32B32_Float, 0, 0), new("NORMAL", 0, Format.R32G32B32_Float, 12, 0), new("COLOR", 0, Format.R8G8B8A8_UNorm, 24, 0), new("TEXCOORD", 0, Format.R32G32_Float, 28, 0)];
        InputElement[] tangents = [.. plain, new("TANGENT", 0, Format.R32G32B32A32_Float, 36, 0)];
        vertexShaders = [Vertex("BasicVS_PNCT", plain), Vertex("BasicVS_PNCTX", tangents)];
        pixelShader = new PixelShader(device, Load("BasicPS_Deferred"));
        var data = new float[13 * 64];
        for (var i = 0; i < vertices.Length; i++)
        {
            vertices[i] = Buffer.Create(device, BindFlags.VertexBuffer, data);
            indices[i] = Buffer.Create(device, BindFlags.IndexBuffer, new ushort[12]);
        }
        for (var i = 0; i < textures.Length; i++)
        {
            textures[i] = new ShaderResourceView(device, Texture(Format.R8G8B8A8_UNorm, BindFlags.ShaderResource, 4));
        }
        vertexConstants = [.. Enumerable.Range(0, 7).Select(i => Constants(i == 0 ? 1024 : 128))];
        pixelConstants = [.. Enumerable.Range(0, 3).Select(i => Constants(i == 2 ? 256 : 1024))];
        var description = SamplerStateDescription.Default();
        description.Filter = Filter.Anisotropic;
        sampler = new SamplerState(device, description);
        blend = new BlendState(device, BlendStateDescription.Default());
        depthState = new DepthStencilState(device, DepthStencilStateDescription.Default());
        rasterizer = new RasterizerState(device, RasterizerStateDescription.Default());
    }

    private static byte[] Load(string name)
    {
        return PathUtil.ReadAllBytes("Shaders\\" + name + ".cso");
    }

    private (VertexShader, InputLayout) Vertex(string name, InputElement[] layout)
    {
        var bytes = Load(name);
        return (new VertexShader(device, bytes), new InputLayout(device, bytes, layout));
    }

    private Texture2D Texture(Format format, BindFlags bind, int size)
    {
        return new Texture2D(device, new Texture2DDescription { Width = size, Height = size, MipLevels = 1, ArraySize = 1, Format = format, SampleDescription = new SampleDescription(1, 0), BindFlags = bind });
    }

    private Buffer Constants(int size)
    {
        return new Buffer(device, size, ResourceUsage.Dynamic, BindFlags.ConstantBuffer, CpuAccessFlags.Write, ResourceOptionFlags.None, 0);
    }

    private unsafe void Update(Buffer buffer, int size, int value)
    {
        var box = context.MapSubresource(buffer, 0, MapMode.WriteDiscard, MapFlags.None);
        new Span<int>((void*)box.DataPointer, size / 4).Fill(value);
        context.UnmapSubresource(buffer, 0);
    }

    public (long Ticks, long Allocated) Record(int frame)
    {
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        context.OutputMerger.SetRenderTargets(depth, targets);
        context.Rasterizer.SetViewport(0, 0, 256, 256);
        context.OutputMerger.SetBlendState(blend);
        context.OutputMerger.SetDepthStencilState(depthState);
        context.Rasterizer.State = rasterizer;
        context.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
        for (var i = 0; i < vertexConstants.Length; i++)
        {
            Update(vertexConstants[i], i == 0 ? 1024 : 128, 0);
            context.VertexShader.SetConstantBuffer(i, vertexConstants[i]);
        }
        for (var i = 0; i < pixelConstants.Length; i++)
        {
            Update(pixelConstants[i], i == 2 ? 256 : 1024, 0);
            context.PixelShader.SetConstantBuffer(i, pixelConstants[i]);
        }
        context.PixelShader.SetSampler(0, sampler);
        context.PixelShader.Set(pixelShader);
        for (var i = 0; i < Count; i++)
        {
            if (i % 25 == 0)
            {
                // the next batch: another vertex type
                var (shader, layout) = vertexShaders[i / 25 % 2];
                context.VertexShader.Set(shader);
                context.InputAssembler.InputLayout = layout;
            }
            if (i % 3 == 0)
            {
                Update(vertexConstants[2], 128, i); // the next entity
            }
            var geometry = (i * 7 + frame) % vertices.Length;
            Update(vertexConstants[4], 128, i);
            Update(pixelConstants[2], 256, i);
            context.PixelShader.SetShaderResource(0, textures[geometry]);
            context.PixelShader.SetShaderResource(2, textures[geometry + 40]);
            context.PixelShader.SetShaderResource(3, textures[geometry + 80]);
            context.InputAssembler.SetVertexBuffers(0, new VertexBufferBinding(vertices[geometry], 52, 0));
            context.InputAssembler.SetIndexBuffer(indices[geometry], Format.R16_UInt, 0);
            context.DrawIndexed(12, 0, 0);
        }
        return (Stopwatch.GetTimestamp() - start, GC.GetAllocatedBytesForCurrentThread() - allocated);
    }
}
