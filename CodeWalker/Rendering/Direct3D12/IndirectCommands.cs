using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using SharpGen.Runtime;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D12.Shader;
using D12 = Vortice.Direct3D12;

namespace CodeWalker.Rendering.Direct3D12
{
    /// <summary>
    /// A shader for the binding layout of <see cref="IndirectCommands"/>. Everything it declares is compared with that
    /// layout here, register space and array size included, because a mismatch would only show as wrong data later.
    /// </summary>
    internal sealed class IndirectShader
    {
        public readonly byte[] Bytecode;
        public readonly string Key;

        public IndirectShader(ShaderKind kind, byte[] bytecode)
        {
            Bytecode = bytecode;
            Key = Convert.ToHexString(SHA256.HashData(bytecode));
            using var reflection = Compiler.Reflect<ID3D12ShaderReflection>(bytecode);
            var description = reflection.Description;
            var version = description.Version;
            if (((version >> 16) & 0xFFFF) != kind switch { ShaderKind.Pixel => 0u, ShaderKind.Vertex => 1u, _ => 5u })
            {
                throw new ArgumentException($"The bytecode is not a {kind} shader.");
            }
            if ((version & 0xFF) < 0x51)
            {
                throw new ArgumentException("Shaders for indirect commands need shader model 5.1, for register spaces.");
            }
            for (uint i = 0; i < description.BoundResources; i++)
            {
                var binding = reflection.GetResourceBindingDescription(i);
                if (!IsInLayout(kind, binding))
                {
                    throw new NotSupportedException($"A {kind} shader declares {binding.Name}, a {binding.Type} of {binding.BindCount} at register {binding.BindPoint} "
                        + $"in space {binding.Space}, which the layout in IndirectCommands does not have.");
                }
            }
        }

        private static bool IsInLayout(ShaderKind kind, in InputBindingDescription binding)
        {
            if (binding.Type == ShaderInputType.Texture)
            {
                return binding.Space == IndirectCommands.TextureSpace && binding.BindPoint == 0 && binding.BindCount == 0
                    && binding.Dimension == Vortice.Direct3D.ShaderResourceViewDimension.Texture2D;
            }
            if (binding.Space != 0 || binding.BindCount != 1)
            {
                return false;
            }
            return binding.Type switch
            {
                ShaderInputType.ConstantBuffer => binding.BindPoint < IndirectCommands.Constants,
                ShaderInputType.Structured => binding.BindPoint < IndirectCommands.Resources,
                ShaderInputType.UnorderedAccessViewRWStructured => kind == ShaderKind.Compute && binding.BindPoint < IndirectCommands.Unordered,
                ShaderInputType.Sampler => binding.BindPoint == 0,
                _ => false,
            };
        }
    }

    /// <summary>
    /// What draws need whose commands are written by the GPU: one binding layout for graphics and compute, in which
    /// buffers are bound by address and textures picked by number, and the shapes of the commands.
    /// </summary>
    internal sealed class IndirectCommands : IDisposable
    {
        // registers
        public const uint Constants = 3;
        public const uint Resources = 6;
        public const uint Unordered = 4;
        public const uint TextureSpace = 1;

        // root parameters
        /// <summary>b0: two numbers that each command brings along.</summary>
        public const uint DrawConstants = 0;
        /// <summary>b1: address of the constants of the frame.</summary>
        public const uint FrameConstants = 1;
        /// <summary>b2: one number, the same for all draws of a call.</summary>
        public const uint PassConstant = 2;
        public const uint FirstResource = 3;
        public const uint FirstUnordered = FirstResource + Resources;
        public const uint TextureTable = FirstUnordered + Unordered;

        /// <summary>Vertex buffer, index buffer, two numbers, and the arguments of an indexed draw.</summary>
        public const int DrawStride = 60;
        public const int DispatchStride = 12;

        /// <summary>Part of the pipeline names on disk. Raise it when the root signature changes.</summary>
        private const string Layout = "Indirect 1";

        private readonly Device device;
        private readonly D12.ID3D12Device native;

        public readonly D12.ID3D12RootSignature Root;
        public readonly D12.ID3D12CommandSignature Draws;
        /// <summary>One command per call: a current AMD driver runs only the first of several.</summary>
        public readonly D12.ID3D12CommandSignature Dispatches;

        public IndirectCommands(Device device)
        {
            this.device = device;
            native = device.Native;
            var parameters = new D12.RootParameter1[TextureTable + 1];
            parameters[DrawConstants] = new D12.RootParameter1(new D12.RootConstants(0, 0, 2), D12.ShaderVisibility.All);
            // Volatile: the tables are written in the command list that reads them.
            parameters[FrameConstants] = new D12.RootParameter1(D12.RootParameterType.ConstantBufferView, new D12.RootDescriptor1(1, 0, D12.RootDescriptorFlags.DataVolatile), D12.ShaderVisibility.All);
            parameters[PassConstant] = new D12.RootParameter1(new D12.RootConstants(2, 0, 1), D12.ShaderVisibility.All);
            for (uint i = 0; i < Resources; i++)
            {
                parameters[FirstResource + i] = new D12.RootParameter1(D12.RootParameterType.ShaderResourceView, new D12.RootDescriptor1(i, 0, D12.RootDescriptorFlags.DataVolatile), D12.ShaderVisibility.All);
            }
            for (uint i = 0; i < Unordered; i++)
            {
                parameters[FirstUnordered + i] = new D12.RootParameter1(D12.RootParameterType.UnorderedAccessView, new D12.RootDescriptor1(i, 0, D12.RootDescriptorFlags.DataVolatile), D12.ShaderVisibility.All);
            }
            parameters[TextureTable] = new D12.RootParameter1(new D12.RootDescriptorTable1(new D12.DescriptorRange1(D12.DescriptorRangeType.ShaderResourceView, uint.MaxValue, 0, TextureSpace, 0,
                D12.DescriptorRangeFlags.DescriptorsVolatile | D12.DescriptorRangeFlags.DataVolatile)), D12.ShaderVisibility.Pixel);
            var sampler = new D12.StaticSamplerDescription(0, D12.Filter.MinMagMipLinear, D12.TextureAddressMode.Wrap, D12.TextureAddressMode.Wrap, D12.TextureAddressMode.Wrap,
                0, 1, D12.ComparisonFunction.Never, D12.StaticBorderColor.OpaqueBlack, 0, float.MaxValue, D12.ShaderVisibility.Pixel, 0);
            Root = native.CreateRootSignature(new D12.RootSignatureDescription1(D12.RootSignatureFlags.AllowInputAssemblerInputLayout, parameters, [sampler]));

            Draws = native.CreateCommandSignature<D12.ID3D12CommandSignature>(new D12.CommandSignatureDescription
            {
                ByteStride = DrawStride,
                IndirectArguments =
                [
                    new D12.IndirectArgumentDescription { Type = D12.IndirectArgumentType.VertexBufferView, VertexBuffer = new() { Slot = 0 } },
                    new D12.IndirectArgumentDescription { Type = D12.IndirectArgumentType.IndexBufferView },
                    new D12.IndirectArgumentDescription { Type = D12.IndirectArgumentType.Constant, Constant = new() { RootParameterIndex = DrawConstants, DestOffsetIn32BitValues = 0, Num32BitValuesToSet = 2 } },
                    new D12.IndirectArgumentDescription { Type = D12.IndirectArgumentType.DrawIndexed },
                ],
            }, Root);
            Dispatches = native.CreateCommandSignature<D12.ID3D12CommandSignature>(new D12.CommandSignatureDescription
            {
                ByteStride = DispatchStride,
                IndirectArguments = [new D12.IndirectArgumentDescription { Type = D12.IndirectArgumentType.Dispatch }],
            }, null);
        }

        /// <summary>Why the GPU cannot pick textures by number, or null if it can.</summary>
        public static string? GetProblem(Device device)
        {
            return device.BindingTier >= D12.ResourceBindingTier.Tier2 ? null : "the graphics card supports only resource binding tier 1";
        }

        public D12.ID3D12PipelineState GetCompute(IndirectShader shader)
        {
            var description = new D12.ComputePipelineStateDescription { RootSignature = Root, ComputeShader = shader.Bytecode };
            var name = PipelineCache.GetName(Layout, shader.Key);
            return Get(name, library => library.LoadComputePipeline(name, description), () => native.CreateComputePipelineState(description));
        }

        /// <summary>For triangles that write nothing but depth.</summary>
        public D12.ID3D12PipelineState GetDepthOnly(IndirectShader vertexShader, IndirectShader pixelShader, InputLayoutCore layout,
            RasterizerCore rasterizer, DepthStencilCore depthStencil, DepthStencilViewCore depth)
        {
            var blend = BlendCore.Get(device, BlendStateDescription.Default());
            var description = new D12.GraphicsPipelineStateDescription
            {
                RootSignature = Root,
                VertexShader = vertexShader.Bytecode,
                PixelShader = pixelShader.Bytecode,
                BlendState = blend.ToNative(0),
                SampleMask = uint.MaxValue,
                RasterizerState = rasterizer.ToNative(),
                DepthStencilState = depthStencil.ToNative(depth),
                InputLayout = new D12.InputLayoutDescription(layout.Elements),
                PrimitiveTopologyType = D12.PrimitiveTopologyType.Triangle,
                RenderTargetFormats = [],
                DepthStencilFormat = Formats.Native(depth.Description.Format),
                SampleDescription = new Vortice.DXGI.SampleDescription((uint)depth.Samples.Count, (uint)depth.Samples.Quality),
            };
            var target = new KeyWriter().Add((int)description.DepthStencilFormat).Add((int)depth.Description.Flags).Add(depth.Samples.Count).Add(depth.Samples.Quality).ToString();
            var name = PipelineCache.GetName(Layout, vertexShader.Key, pixelShader.Key, layout.Key, rasterizer.Key, depthStencil.Key, target);
            return Get(name, library => library.LoadGraphicsPipeline(name, description), () => native.CreateGraphicsPipelineState(description));
        }

        private D12.ID3D12PipelineState Get(string name, Func<D12.ID3D12PipelineLibrary, D12.ID3D12PipelineState> load, Func<D12.ID3D12PipelineState> compile)
        {
            try
            {
                return device.Pipelines.Get(name, load, compile);
            }
            catch (SharpGenException ex)
            {
                device.ThrowIfRemoved(ex.ResultCode);
                throw;
            }
        }

        public void Dispose()
        {
            Draws.Dispose();
            Dispatches.Dispose();
            Root.Dispose();
        }
    }
}
