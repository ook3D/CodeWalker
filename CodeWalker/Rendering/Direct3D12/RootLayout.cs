using D12 = Vortice.Direct3D12;

namespace CodeWalker.Rendering.Direct3D12
{
    /// <summary>
    /// The one binding layout all draws share, and the one for compute. Constant buffers are addresses in the root
    /// signature, because they change with every draw and an address is cheaper than a descriptor.
    /// </summary>
    internal static class RootLayout
    {
        public const int MaxConstants = 11;
        public const int VertexResources = 8;
        public const int PixelResources = 16;
        public const int Samplers = 4;
        public const int ComputeConstants = 4;
        public const int ComputeResources = 8;
        public const int ComputeUnordered = 4;

        public const uint VertexConstants = 0;
        public const uint PixelConstants = VertexConstants + MaxConstants;
        public const uint VertexResourceTable = PixelConstants + MaxConstants;
        public const uint PixelResourceTable = VertexResourceTable + 1;
        public const uint VertexSamplerTable = PixelResourceTable + 1;
        public const uint PixelSamplerTable = VertexSamplerTable + 1;

        public const uint ComputeResourceTable = ComputeConstants;
        public const uint ComputeUnorderedTable = ComputeResourceTable + 1;
        public const uint ComputeSamplerTable = ComputeUnorderedTable + 1;

        /// <summary>Part of the pipeline names on disk. Raise it when the signatures change.</summary>
        public const int Version = 1;

        public static int Constants(ShaderKind kind)
        {
            return kind == ShaderKind.Compute ? ComputeConstants : MaxConstants;
        }

        public static int Resources(ShaderKind kind)
        {
            return kind switch { ShaderKind.Vertex => VertexResources, ShaderKind.Pixel => PixelResources, _ => ComputeResources };
        }

        public static D12.ID3D12RootSignature CreateGraphics(D12.ID3D12Device device)
        {
            var parameters = new D12.RootParameter1[PixelSamplerTable + 1];
            for (uint slot = 0; slot < MaxConstants; slot++)
            {
                parameters[VertexConstants + slot] = Constant(slot, D12.ShaderVisibility.Vertex);
                parameters[PixelConstants + slot] = Constant(slot, D12.ShaderVisibility.Pixel);
            }
            parameters[VertexResourceTable] = Table(D12.DescriptorRangeType.ShaderResourceView, VertexResources, D12.ShaderVisibility.Vertex);
            parameters[PixelResourceTable] = Table(D12.DescriptorRangeType.ShaderResourceView, PixelResources, D12.ShaderVisibility.Pixel);
            parameters[VertexSamplerTable] = Table(D12.DescriptorRangeType.Sampler, Samplers, D12.ShaderVisibility.Vertex);
            parameters[PixelSamplerTable] = Table(D12.DescriptorRangeType.Sampler, Samplers, D12.ShaderVisibility.Pixel);
            return device.CreateRootSignature(new D12.RootSignatureDescription1(D12.RootSignatureFlags.AllowInputAssemblerInputLayout, parameters));
        }

        public static D12.ID3D12RootSignature CreateCompute(D12.ID3D12Device device)
        {
            var parameters = new D12.RootParameter1[ComputeSamplerTable + 1];
            for (uint slot = 0; slot < ComputeConstants; slot++)
            {
                parameters[slot] = Constant(slot, D12.ShaderVisibility.All);
            }
            parameters[ComputeResourceTable] = Table(D12.DescriptorRangeType.ShaderResourceView, ComputeResources, D12.ShaderVisibility.All);
            parameters[ComputeUnorderedTable] = Table(D12.DescriptorRangeType.UnorderedAccessView, ComputeUnordered, D12.ShaderVisibility.All);
            parameters[ComputeSamplerTable] = Table(D12.DescriptorRangeType.Sampler, Samplers, D12.ShaderVisibility.All);
            return device.CreateRootSignature(new D12.RootSignatureDescription1(D12.RootSignatureFlags.None, parameters));
        }

        private static D12.RootParameter1 Constant(uint slot, D12.ShaderVisibility visibility)
        {
            return new D12.RootParameter1(D12.RootParameterType.ConstantBufferView, new D12.RootDescriptor1(slot, 0, D12.RootDescriptorFlags.DataVolatile), visibility);
        }

        private static D12.RootParameter1 Table(D12.DescriptorRangeType type, uint count, D12.ShaderVisibility visibility)
        {
            // Volatile: only the slots a shader reads are written, and buffers may be filled by compute after binding.
            var flags = type == D12.DescriptorRangeType.Sampler ? D12.DescriptorRangeFlags.DescriptorsVolatile
                : D12.DescriptorRangeFlags.DescriptorsVolatile | D12.DescriptorRangeFlags.DataVolatile;
            return new D12.RootParameter1(new D12.RootDescriptorTable1(new D12.DescriptorRange1(type, count, 0, 0, 0, flags)), visibility);
        }
    }
}
