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
    internal enum IndirectLayout
    {
        /// <summary>Works on the tables of the scene: culling, commands and shadows.</summary>
        Scene,
        /// <summary>Draws with the shaders of the world view: GpuDraw.hlsli.</summary>
        Material,
    }

    /// <summary>
    /// A shader for one of the binding layouts of <see cref="IndirectCommands"/>. Everything it declares is compared with that
    /// layout here, register space and array size included, because a mismatch would only show as wrong data later.
    /// </summary>
    internal sealed class IndirectShader
    {
        public readonly byte[] Bytecode;
        public readonly string Key;

        /// <summary>Colour targets a pixel shader writes.</summary>
        public readonly uint Outputs;

        public IndirectShader(ShaderKind kind, byte[] bytecode, IndirectLayout layout = IndirectLayout.Scene)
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
                if (!(layout == IndirectLayout.Scene ? IsInLayout(kind, binding) : IsInMaterialLayout(kind, binding)))
                {
                    throw new NotSupportedException($"A {kind} shader declares {binding.Name}, a {binding.Type} of {binding.BindCount} at register {binding.BindPoint} "
                        + $"in space {binding.Space}, which the {layout} layout in IndirectCommands does not have.");
                }
            }
            if (kind == ShaderKind.Pixel)
            {
                for (uint i = 0; i < description.OutputParameters; i++)
                {
                    var output = reflection.GetOutputParameterDescription(i);
                    if (string.Equals(output.SemanticName, "SV_Target", StringComparison.OrdinalIgnoreCase))
                    {
                        Outputs |= 1u << (int)output.SemanticIndex;
                    }
                }
            }
        }

        private static bool IsInMaterialLayout(ShaderKind kind, in InputBindingDescription binding)
        {
            var vertex = kind == ShaderKind.Vertex;
            if (kind == ShaderKind.Compute || (binding.BindCount != 1 && binding.Type != ShaderInputType.Texture))
            {
                return false;
            }
            return binding.Type switch
            {
                ShaderInputType.Texture => binding.Space == IndirectCommands.TextureSpace && binding.BindPoint == 0 && binding.BindCount == 0
                    && binding.Dimension == Vortice.Direct3D.ShaderResourceViewDimension.Texture2D,
                ShaderInputType.ConstantBuffer => binding.Space == 0 && binding.BindPoint <= 4,
                ShaderInputType.Structured => vertex && binding.Space == IndirectCommands.EntitySpace && binding.BindPoint == 0,
                ShaderInputType.Sampler => vertex ? binding.Space == 1 && binding.BindPoint < 2 : binding.Space == 0 && binding.BindPoint < RootLayout.Samplers,
                _ => false,
            };
        }

        private static bool IsInLayout(ShaderKind kind, in InputBindingDescription binding)
        {
            if (binding.Type == ShaderInputType.Texture)
            {
                return binding.Space == IndirectCommands.TextureSpace && binding.BindPoint == 0 && binding.BindCount == 0
                    && (binding.Dimension == Vortice.Direct3D.ShaderResourceViewDimension.Texture2D
                        || (kind == ShaderKind.Compute && binding.Dimension == Vortice.Direct3D.ShaderResourceViewDimension.Texture2DMultisampled));
            }
            if (binding.Space != 0 || binding.BindCount != 1)
            {
                return false;
            }
            return binding.Type switch
            {
                ShaderInputType.ConstantBuffer => binding.BindPoint < IndirectCommands.Constants,
                ShaderInputType.Structured => binding.BindPoint < (kind == ShaderKind.Compute ? IndirectCommands.Resources : IndirectCommands.DrawResources),
                ShaderInputType.UnorderedAccessViewRWStructured => kind == ShaderKind.Compute && binding.BindPoint < IndirectCommands.Unordered,
                ShaderInputType.Sampler => binding.BindPoint == 0,
                _ => false,
            };
        }
    }

    /// <summary>
    /// What draws need whose commands are written by the GPU: binding layouts for compute and for draws that work on the
    /// tables of the scene, another for the materials of the world view, and the shapes of the commands. Buffers are bound
    /// by address and textures picked by number.
    /// </summary>
    internal sealed class IndirectCommands : IDisposable
    {
        // registers
        public const uint Constants = 3;
        /// <summary>Tables that compute shaders can read.</summary>
        public const uint Resources = 10;
        /// <summary>Tables that draws can read. As few as they need, see <see cref="CreateDrawRoot"/>.</summary>
        public const uint DrawResources = 6;
        public const uint Unordered = 8;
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
        /// <summary>For compute shaders.</summary>
        public const uint ComputeTextures = FirstUnordered + Unordered;
        /// <summary>For draws.</summary>
        public const uint TextureTable = FirstResource + DrawResources + DrawUnordered;
        private const uint DrawUnordered = 4;

        /// <summary>Vertex buffer, index buffer, two numbers, and the arguments of an indexed draw.</summary>
        public const int DrawStride = 60;
        public const int DispatchStride = 12;
        /// <summary>The arguments of an indexed draw and nothing else.</summary>
        public const int PlainDrawStride = 20;

        /// <summary>Parts of the pipeline names on disk. Raise them when the root signature changes.</summary>
        private const string ComputeLayout = "Compute 2";
        private const string DrawLayout = "Indirect 1";

        // root parameters of the material layout, first those that commands change
        public const uint EntitySpace = 2;
        /// <summary>b2, set by each command.</summary>
        public const uint MaterialConstants = 0;
        /// <summary>b3, four numbers that each command brings along.</summary>
        public const uint EntityConstants = 1;
        /// <summary>b0 of the vertex shader.</summary>
        public const uint VertexScene = 2;
        /// <summary>b0 of the pixel shader.</summary>
        public const uint PixelScene = 3;
        /// <summary>b1.</summary>
        public const uint ShadowConstants = 4;
        /// <summary>b4.</summary>
        public const uint PassConstants = 5;
        public const uint EntityTable = 6;
        public const uint MaterialTextures = 7;
        public const uint MaterialSamplers = 8;

        /// <summary>Vertex buffers of a draw: a place for each attribute, see GpuVertex.hlsli.</summary>
        public const int VertexSlots = 7;

        /// <summary>Vertex buffers, index buffer, address of the material, four numbers, and the arguments of an indexed draw.</summary>
        public const int MaterialDrawStride = VertexSlots * 16 + 60;

        /// <summary>As above, for the material layout.</summary>
        internal const string MaterialLayout = "Material 2";

        private readonly Device device;
        private readonly D12.ID3D12Device native;

        public readonly D12.ID3D12RootSignature ComputeRoot;
        public readonly D12.ID3D12RootSignature DrawRoot;
        public readonly D12.ID3D12CommandSignature Draws;
        /// <summary>One command per call: a current AMD driver runs only the first of several.</summary>
        public readonly D12.ID3D12CommandSignature Dispatches;
        /// <summary>For draws with whatever is bound, see <see cref="DeviceContext.DrawIndexedIndirect"/>.</summary>
        public readonly D12.ID3D12CommandSignature PlainDraws;

        public readonly D12.ID3D12RootSignature MaterialRoot;
        public readonly D12.ID3D12CommandSignature MaterialDraws;

        /// <summary>32 bit numbers that the root arguments of draws take, see <see cref="CreateDrawRoot"/>.</summary>
        internal readonly List<uint> DrawRootSizes = [];

        public IndirectCommands(Device device)
        {
            this.device = device;
            native = device.Native;
            ComputeRoot = CreateComputeRoot();
            DrawRoot = CreateDrawRoot();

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
            }, DrawRoot);
            Dispatches = native.CreateCommandSignature<D12.ID3D12CommandSignature>(new D12.CommandSignatureDescription
            {
                ByteStride = DispatchStride,
                IndirectArguments = [new D12.IndirectArgumentDescription { Type = D12.IndirectArgumentType.Dispatch }],
            }, null);
            PlainDraws = native.CreateCommandSignature<D12.ID3D12CommandSignature>(new D12.CommandSignatureDescription
            {
                ByteStride = PlainDrawStride,
                IndirectArguments = [new D12.IndirectArgumentDescription { Type = D12.IndirectArgumentType.DrawIndexed }],
            }, null);

            MaterialRoot = CreateMaterialRoot();
            var material = new List<D12.IndirectArgumentDescription>();
            for (uint i = 0; i < VertexSlots; i++)
            {
                material.Add(new D12.IndirectArgumentDescription { Type = D12.IndirectArgumentType.VertexBufferView, VertexBuffer = new() { Slot = i } });
            }
            material.AddRange(
            [
                new D12.IndirectArgumentDescription { Type = D12.IndirectArgumentType.IndexBufferView },
                new D12.IndirectArgumentDescription { Type = D12.IndirectArgumentType.ConstantBufferView, ConstantBufferView = new() { RootParameterIndex = MaterialConstants } },
                new D12.IndirectArgumentDescription { Type = D12.IndirectArgumentType.Constant, Constant = new() { RootParameterIndex = EntityConstants, DestOffsetIn32BitValues = 0, Num32BitValuesToSet = 4 } },
                new D12.IndirectArgumentDescription { Type = D12.IndirectArgumentType.DrawIndexed },
            ]);
            MaterialDraws = native.CreateCommandSignature<D12.ID3D12CommandSignature>(new D12.CommandSignatureDescription
            {
                ByteStride = MaterialDrawStride,
                IndirectArguments = [.. material],
            }, MaterialRoot);
        }

        /// <summary>
        /// The four UAVs belong to the layout that is known to work. Commands that change root arguments want a small one:
        /// what the graphics card has no registers for lies in memory, which its driver has to write again for each command.
        /// With 42 numbers instead of 26, shadows with textures hung the integrated GPU of AMD (driver of December 2026).
        /// </summary>
        private D12.ID3D12RootSignature CreateDrawRoot()
        {
            var parameters = new D12.RootParameter1[TextureTable + 1];
            FillTables(parameters, DrawResources, DrawUnordered);
            parameters[TextureTable] = new D12.RootParameter1(new D12.RootDescriptorTable1(new D12.DescriptorRange1(D12.DescriptorRangeType.ShaderResourceView, uint.MaxValue, 0, TextureSpace, 0,
                D12.DescriptorRangeFlags.DescriptorsVolatile | D12.DescriptorRangeFlags.DataVolatile)), D12.ShaderVisibility.Pixel);
            var sampler = new D12.StaticSamplerDescription(0, D12.Filter.MinMagMipLinear, D12.TextureAddressMode.Wrap, D12.TextureAddressMode.Wrap, D12.TextureAddressMode.Wrap,
                0, 1, D12.ComparisonFunction.Never, D12.StaticBorderColor.OpaqueBlack, 0, float.MaxValue, D12.ShaderVisibility.Pixel, 0);
            DrawRootSizes.Add(GetSize(parameters));
            return native.CreateRootSignature(new D12.RootSignatureDescription1(D12.RootSignatureFlags.AllowInputAssemblerInputLayout, parameters, [sampler]));
        }

        private D12.ID3D12RootSignature CreateComputeRoot()
        {
            var parameters = new D12.RootParameter1[ComputeTextures + 1];
            FillTables(parameters, Resources, Unordered);
            parameters[ComputeTextures] = new D12.RootParameter1(new D12.RootDescriptorTable1(new D12.DescriptorRange1(D12.DescriptorRangeType.ShaderResourceView, uint.MaxValue, 0, TextureSpace, 0,
                D12.DescriptorRangeFlags.DescriptorsVolatile | D12.DescriptorRangeFlags.DataVolatile)), D12.ShaderVisibility.All);
            return native.CreateRootSignature(new D12.RootSignatureDescription1(D12.RootSignatureFlags.None, parameters, []));
        }

        private static uint GetSize(D12.RootParameter1[] parameters)
        {
            uint size = 0;
            foreach (var parameter in parameters)
            {
                size += parameter.ParameterType switch { D12.RootParameterType.DescriptorTable => 1u, D12.RootParameterType.Constant32Bits => parameter.Constants.Num32BitValues, _ => 2u };
            }
            return size;
        }

        private static void FillTables(D12.RootParameter1[] parameters, uint resources, uint unordered)
        {
            parameters[DrawConstants] = new D12.RootParameter1(new D12.RootConstants(0, 0, 2), D12.ShaderVisibility.All);
            // Volatile: the tables are written in the command list that reads them.
            parameters[FrameConstants] = new D12.RootParameter1(D12.RootParameterType.ConstantBufferView, new D12.RootDescriptor1(1, 0, D12.RootDescriptorFlags.DataVolatile), D12.ShaderVisibility.All);
            parameters[PassConstant] = new D12.RootParameter1(new D12.RootConstants(2, 0, 1), D12.ShaderVisibility.All);
            for (uint i = 0; i < resources; i++)
            {
                parameters[FirstResource + i] = new D12.RootParameter1(D12.RootParameterType.ShaderResourceView, new D12.RootDescriptor1(i, 0, D12.RootDescriptorFlags.DataVolatile), D12.ShaderVisibility.All);
            }
            for (uint i = 0; i < unordered; i++)
            {
                parameters[FirstResource + resources + i] = new D12.RootParameter1(D12.RootParameterType.UnorderedAccessView, new D12.RootDescriptor1(i, 0, D12.RootDescriptorFlags.DataVolatile), D12.ShaderVisibility.All);
            }
        }

        private D12.ID3D12RootSignature CreateMaterialRoot()
        {
            var parameters = new D12.RootParameter1[MaterialSamplers + 1];
            parameters[VertexScene] = Constant(0, D12.ShaderVisibility.Vertex);
            parameters[PixelScene] = Constant(0, D12.ShaderVisibility.Pixel);
            parameters[ShadowConstants] = Constant(1, D12.ShaderVisibility.All);
            parameters[MaterialConstants] = Constant(2, D12.ShaderVisibility.All);
            parameters[EntityConstants] = new D12.RootParameter1(new D12.RootConstants(3, 0, 4), D12.ShaderVisibility.All);
            parameters[PassConstants] = Constant(4, D12.ShaderVisibility.All);
            parameters[EntityTable] = new D12.RootParameter1(D12.RootParameterType.ShaderResourceView, new D12.RootDescriptor1(0, EntitySpace, D12.RootDescriptorFlags.DataVolatile), D12.ShaderVisibility.Vertex);
            parameters[MaterialTextures] = new D12.RootParameter1(new D12.RootDescriptorTable1(new D12.DescriptorRange1(D12.DescriptorRangeType.ShaderResourceView, uint.MaxValue, 0, TextureSpace, 0,
                D12.DescriptorRangeFlags.DescriptorsVolatile | D12.DescriptorRangeFlags.DataVolatile)), D12.ShaderVisibility.All);
            parameters[MaterialSamplers] = new D12.RootParameter1(new D12.RootDescriptorTable1(new D12.DescriptorRange1(D12.DescriptorRangeType.Sampler, RootLayout.Samplers, 0, 0, 0,
                D12.DescriptorRangeFlags.None)), D12.ShaderVisibility.Pixel);
            DrawRootSizes.Add(GetSize(parameters));
            return native.CreateRootSignature(new D12.RootSignatureDescription1(D12.RootSignatureFlags.AllowInputAssemblerInputLayout, parameters,
                [Tint(0, D12.TextureAddressMode.Clamp), Tint(1, D12.TextureAddressMode.Wrap)]));

            static D12.RootParameter1 Constant(uint register, D12.ShaderVisibility visibility)
            {
                return new D12.RootParameter1(D12.RootParameterType.ConstantBufferView, new D12.RootDescriptor1(register, 0, D12.RootDescriptorFlags.DataVolatile), visibility);
            }

            // for palettes, as in BasicShader and TerrainShader
            static D12.StaticSamplerDescription Tint(uint register, D12.TextureAddressMode u)
            {
                return new D12.StaticSamplerDescription(register, D12.Filter.MinMagMipPoint, u, D12.TextureAddressMode.Wrap, D12.TextureAddressMode.Wrap,
                    0, 1, D12.ComparisonFunction.Always, D12.StaticBorderColor.OpaqueWhite, 0, float.MaxValue, D12.ShaderVisibility.Vertex, 1);
            }
        }

        /// <summary>Why the GPU cannot pick textures by number, or null if it can.</summary>
        public static string? GetProblem(Device device)
        {
            return device.BindingTier >= D12.ResourceBindingTier.Tier2 ? null : "the graphics card supports only resource binding tier 1";
        }

        public D12.ID3D12PipelineState GetCompute(IndirectShader shader)
        {
            var description = new D12.ComputePipelineStateDescription { RootSignature = ComputeRoot, ComputeShader = shader.Bytecode };
            var name = PipelineCache.GetName(ComputeLayout, shader.Key);
            return Get(name, library => library.LoadComputePipeline(name, description), () => native.CreateComputePipelineState(description));
        }

        /// <summary>For triangles that write nothing but depth.</summary>
        public D12.ID3D12PipelineState GetDepthOnly(IndirectShader vertexShader, IndirectShader pixelShader, InputLayoutCore layout,
            RasterizerCore rasterizer, DepthStencilCore depthStencil, DepthStencilViewCore depth)
        {
            var blend = BlendCore.Get(device, BlendStateDescription.Default());
            var description = new D12.GraphicsPipelineStateDescription
            {
                RootSignature = DrawRoot,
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
            var name = PipelineCache.GetName(DrawLayout, vertexShader.Key, pixelShader.Key, layout.Key, rasterizer.Key, depthStencil.Key, target);
            return Get(name, library => library.LoadGraphicsPipeline(name, description), () => native.CreateGraphicsPipelineState(description));
        }

        /// <exception cref="SharpGenException">The driver refused the pipeline.</exception>
        internal D12.ID3D12PipelineState Get(string name, Func<D12.ID3D12PipelineLibrary, D12.ID3D12PipelineState> load, Func<D12.ID3D12PipelineState> compile)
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
            MaterialDraws.Dispose();
            MaterialRoot.Dispose();
            Draws.Dispose();
            Dispatches.Dispose();
            PlainDraws.Dispose();
            DrawRoot.Dispose();
            ComputeRoot.Dispose();
        }
    }
}
