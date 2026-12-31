using System;
using System.Security.Cryptography;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D12.Shader;

namespace CodeWalker.Rendering.Direct3D12
{
    internal enum ShaderKind
    {
        Vertex,
        Pixel,
        Compute,
    }

    /// <summary>A compiled shader and the slots it reads. Loading the same one twice gives the same core.</summary>
    internal sealed class ShaderCore
    {
        public readonly int Id;
        public readonly string Key;
        public readonly ShaderKind Kind;
        public readonly byte[] Bytecode;

        public readonly uint ConstantSlots;
        public readonly uint ResourceSlots;
        public readonly uint SamplerSlots;
        public readonly uint UnorderedSlots;

        /// <summary>Bytes the shader may read from each constant buffer.</summary>
        public readonly int[] ConstantSizes = new int[RootLayout.MaxConstants];

        /// <summary>What each resource slot is declared as, for the empty descriptor and to catch a mismatch.</summary>
        public readonly int[] ResourceDimensions = new int[RootLayout.PixelResources];
        public readonly bool[] StructuredResources = new bool[RootLayout.PixelResources];

        /// <summary>Stands for an empty slot among the ids of real descriptors, which count up from one.</summary>
        public readonly ulong[] EmptyIds = new ulong[RootLayout.PixelResources];

        /// <summary>Entries a table for this shader has: up to its last resource, or all slots on the oldest hardware.</summary>
        public readonly int TableSize;

        /// <summary>Colour targets a pixel shader writes.</summary>
        public readonly uint Outputs;

        private ShaderCore(int id, string key, ShaderKind kind, byte[] bytecode, bool fillsWholeTables)
        {
            Id = id;
            Key = key;
            Kind = kind;
            Bytecode = bytecode;
            using var reflection = Compiler.Reflect<ID3D12ShaderReflection>(bytecode);
            var description = reflection.Description;
            var actual = (description.Version >> 16) & 0xFFFF;
            if (actual != kind switch { ShaderKind.Pixel => 0u, ShaderKind.Vertex => 1u, _ => 5u })
            {
                throw new ArgumentException($"The bytecode is not a {kind} shader.");
            }
            for (uint i = 0; i < description.BoundResources; i++)
            {
                var binding = reflection.GetResourceBindingDescription(i);
                for (var slot = (int)binding.BindPoint; slot < binding.BindPoint + binding.BindCount; slot++)
                {
                    switch (binding.Type)
                    {
                        case ShaderInputType.ConstantBuffer:
                            Check(slot, RootLayout.Constants(kind), kind, "constant buffer");
                            ConstantSlots |= 1u << slot;
                            ConstantSizes[slot] = (int)((reflection.GetConstantBufferByName(binding.Name).Description.Size + 255) & ~255u);
                            break;
                        case ShaderInputType.Texture:
                        case ShaderInputType.Structured:
                            Check(slot, RootLayout.Resources(kind), kind, "shader resource");
                            ResourceSlots |= 1u << slot;
                            ResourceDimensions[slot] = (int)binding.Dimension;
                            StructuredResources[slot] = binding.Type == ShaderInputType.Structured;
                            break;
                        case ShaderInputType.Sampler:
                            Check(slot, RootLayout.Samplers, kind, "sampler");
                            SamplerSlots |= 1u << slot;
                            break;
                        case ShaderInputType.UnorderedAccessViewRWStructured:
                        case ShaderInputType.UnorderedAccessViewRWTyped:
                            Check(slot, kind == ShaderKind.Compute ? RootLayout.ComputeUnordered : 0, kind, "unordered access view");
                            UnorderedSlots |= 1u << slot;
                            break;
                        default:
                            throw new NotSupportedException($"A {kind} shader uses a {binding.Type}, which the Direct3D 12 layer has no place for.");
                    }
                }
            }
            for (var slot = 0; slot < EmptyIds.Length; slot++)
            {
                EmptyIds[slot] = ulong.MaxValue;
                if ((ResourceSlots & (1u << slot)) != 0)
                {
                    EmptyIds[slot] -= 1 + (ulong)(ResourceDimensions[slot] * 2 + (StructuredResources[slot] ? 1 : 0));
                    TableSize = slot + 1;
                }
            }
            if (TableSize > 0 && fillsWholeTables)
            {
                TableSize = RootLayout.Resources(kind);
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

        private static void Check(int slot, int limit, ShaderKind kind, string what)
        {
            if (slot >= limit)
            {
                throw new NotSupportedException($"A {kind} shader uses {what} slot {slot}. The root signature in RootLayout has room for {limit}.");
            }
        }

        public static ShaderCore Get(Device device, ShaderKind kind, byte[] bytecode)
        {
            ArgumentNullException.ThrowIfNull(bytecode);
            var key = Convert.ToHexString(SHA256.HashData(bytecode));
            return device.Shaders.Get(key, id => new ShaderCore(id, key, kind, bytecode, device.FillsWholeTables));
        }
    }

    public abstract class Shader : DeviceChild
    {
        internal ShaderCore Core { get; }

        private protected Shader(Device device, ShaderKind kind, byte[] bytecode) : base(device)
        {
            Core = ShaderCore.Get(device, kind, bytecode);
            if (Core.Kind != kind)
            {
                throw new ArgumentException($"The bytecode is not a {kind} shader.");
            }
        }
    }

    public sealed class VertexShader(Device device, byte[] shaderBytecode) : Shader(device, ShaderKind.Vertex, shaderBytecode)
    {
    }

    public sealed class PixelShader(Device device, byte[] shaderBytecode) : Shader(device, ShaderKind.Pixel, shaderBytecode)
    {
    }

    public sealed class ComputeShader(Device device, byte[] shaderBytecode) : Shader(device, ShaderKind.Compute, shaderBytecode)
    {
    }
}
