using System;
using System.Collections.Generic;
using CodeWalker.GameFiles;
using CodeWalker.Rendering.Direct3D12;

namespace CodeWalker.Rendering
{
    /// <summary>The shader classes whose geometries the GPU path can draw.</summary>
    internal enum GpuMaterial
    {
        Basic,
        Terrain,
        Trees,
        TreesLod,
    }

    /// <summary>What a vertex has, as declared in GpuVertex.hlsli.</summary>
    [Flags]
    internal enum VertexFlags : uint
    {
        /// <summary>The model has a transform. The others are about the type of the vertices.</summary>
        Transform = 1,
        PackedNormal = 2,
        HalfTexcoord = 4,
        HalfTangent = 8,
        Colour1 = 16,
        Texcoord1 = 32,
        Texcoord2 = 64,
        Tangent = 128,
    }

    /// <summary>
    /// Where the attributes of a vertex are. All types share one input layout, with a buffer slot for each attribute, and the
    /// commands point the slots at the attributes.
    /// </summary>
    internal readonly record struct VertexSlots(ulong Offsets, VertexFlags Flags)
    {
        /// <summary>Position and normal come first in every type, so that they can share a slot.</summary>
        private const int NormalOffset = 12;

        private static readonly (string Semantic, int Index, VertexFlags Flag)[] attributes =
        [
            ("COLOR", 0, 0),
            ("COLOR", 1, VertexFlags.Colour1),
            ("TEXCOORD", 0, 0),
            ("TEXCOORD", 1, VertexFlags.Texcoord1),
            ("TEXCOORD", 2, VertexFlags.Texcoord2),
            ("TANGENT", 0, VertexFlags.Tangent),
        ];

        public static readonly InputElement[] Layout =
        [
            new("POSITION", 0, Format.R32G32B32_Float, 0, 0),
            new("NORMAL", 0, Format.R32G32B32_Float, NormalOffset, 0),
            new("NORMAL", 1, Format.R8G8B8A8_SNorm, NormalOffset, 0),
            new("COLOR", 0, Format.R8G8B8A8_UNorm, 0, 1),
            new("COLOR", 1, Format.R8G8B8A8_UNorm, 0, 2),
            new("TEXCOORD", 0, Format.R32G32_Float, 0, 3),
            new("TEXCOORD", 8, Format.R16G16_Float, 0, 3),
            new("TEXCOORD", 1, Format.R32G32_Float, 0, 4),
            new("TEXCOORD", 2, Format.R32G32_Float, 0, 5),
            new("TANGENT", 0, Format.R32G32B32A32_Float, 0, 6),
            new("TANGENT", 1, Format.R16G16B16A16_Float, 0, 6),
        ];

        /// <exception cref="NotSupportedException">The layout has no place for the way an attribute is stored.</exception>
        public static VertexSlots Get(VertexType type)
        {
            var fields = type switch
            {
                VertexType.PNCH2 => VertexDeclarationTypes.GTAV3,
                VertexType.PCCH2H4 => VertexDeclarationTypes.GTAV2,
                _ => VertexDeclarationTypes.GTAV1,
            };
            ulong offsets = 0;
            VertexFlags flags = 0;
            foreach (var element in VertexTypeGTAV.GetLayout(type, fields))
            {
                var slot = Array.FindIndex(attributes, attribute => attribute.Semantic == element.SemanticName && attribute.Index == element.SemanticIndex);
                if (slot >= 0)
                {
                    offsets |= (ulong)element.AlignedByteOffset << (slot * 8);
                    flags |= attributes[slot].Flag;
                }
                flags |= (element.SemanticName, element.Format) switch
                {
                    ("POSITION", Format.R32G32B32_Float) when element.AlignedByteOffset == 0 => 0,
                    ("NORMAL", Format.R32G32B32_Float) when element.AlignedByteOffset == NormalOffset => 0,
                    ("NORMAL", Format.R8G8B8A8_SNorm) when element.AlignedByteOffset == NormalOffset => VertexFlags.PackedNormal,
                    ("COLOR", Format.R8G8B8A8_UNorm) => 0,
                    ("TEXCOORD", Format.R32G32_Float) => 0,
                    ("TEXCOORD", Format.R16G16_Float) when element.SemanticIndex == 0 => VertexFlags.HalfTexcoord,
                    ("TANGENT", Format.R32G32B32A32_Float) => 0,
                    ("TANGENT", Format.R16G16B16A16_Float) => VertexFlags.HalfTangent,
                    _ => throw new NotSupportedException($"There is no place for {element.SemanticName}{element.SemanticIndex} of {type}."),
                };
            }
            return new VertexSlots(offsets, flags);
        }
    }

    /// <summary>Draws that have the same shaders, and so the same pipeline within a pass.</summary>
    internal sealed class GpuShape
    {
        /// <summary>Everything that the shader classes accept without bones.</summary>
        internal static readonly IReadOnlyDictionary<(GpuMaterial Material, VertexType Type), GpuShape> All = Create();

        private readonly IndirectShader pixels;
        private readonly IndirectShader pixelsDeferred;

        public readonly GpuMaterial Material;
        public readonly IndirectShader VertexShader;

        private GpuShape(GpuMaterial material, string vertexShader, IndirectShader pixels, IndirectShader pixelsDeferred)
        {
            Material = material;
            VertexShader = Load(ShaderKind.Vertex, vertexShader);
            this.pixels = pixels;
            this.pixelsDeferred = pixelsDeferred;
        }

        public IndirectShader GetPixelShader(bool deferred) => deferred ? pixelsDeferred : pixels;

        /// <summary>Null if only the old path draws such a geometry.</summary>
        public static GpuShape? Get(ShaderFamily family, VertexType type)
        {
            GpuMaterial material;
            switch (family)
            {
                case ShaderFamily.Basic:
                case ShaderFamily.Cutout:
                case ShaderFamily.Decal:
                case ShaderFamily.Alpha:
                case ShaderFamily.Glass:
                    material = GpuMaterial.Basic;
                    break;
                case ShaderFamily.Terrain:
                    material = GpuMaterial.Terrain;
                    break;
                case ShaderFamily.Trees:
                    material = GpuMaterial.Trees;
                    break;
                case ShaderFamily.TreesLod:
                    material = GpuMaterial.TreesLod;
                    break;
                default:
                    return null;
            }
            return All.GetValueOrDefault((material, type));
        }

        private static IndirectShader Load(ShaderKind kind, string name)
        {
            return new IndirectShader(kind, PathUtil.ReadAllBytes("Shaders\\" + name + ".cso"), IndirectLayout.Material);
        }

        private static Dictionary<(GpuMaterial, VertexType), GpuShape> Create()
        {
            var result = new Dictionary<(GpuMaterial, VertexType), GpuShape>();
            void Add(GpuShape shape, params ReadOnlySpan<VertexType> types)
            {
                foreach (var type in types)
                {
                    result.Add((shape.Material, type), shape);
                }
            }

            var basicPixels = Load(ShaderKind.Pixel, "GpuBasicPS"); // for trees as well
            var basicPixelsDeferred = Load(ShaderKind.Pixel, "GpuBasicPS_Deferred");
            Add(new GpuShape(GpuMaterial.Basic, "GpuBasicVS", basicPixels, basicPixelsDeferred),
                VertexType.Default, VertexType.PNCH2, VertexType.PNCTT, VertexType.PNCTTT, VertexType.PNCCT, VertexType.PNCCTT, VertexType.PNCCTTTT,
                VertexType.DefaultEx, VertexType.PCCH2H4, VertexType.PNCCTX, VertexType.PNCTTX, VertexType.PNCCTTX, VertexType.PNCCTTX_2,
                VertexType.PNCTTTX, VertexType.PNCTTTX_2, VertexType.PNCTTTX_3, VertexType.PNCTTTTX, VertexType.PNCCTTTX);
            Add(new GpuShape(GpuMaterial.Terrain, "GpuTerrainVS", Load(ShaderKind.Pixel, "GpuTerrainPS"), Load(ShaderKind.Pixel, "GpuTerrainPS_Deferred")),
                VertexType.PNCCT, VertexType.PNCCTT, VertexType.PNCTTX, VertexType.PNCTTTX_3, VertexType.PNCCTX, VertexType.PNCCTTX, VertexType.PNCCTTX_2, VertexType.PNCCTTTX);
            Add(new GpuShape(GpuMaterial.Trees, "GpuTreeVS", basicPixels, basicPixelsDeferred),
                VertexType.Default, VertexType.PNCTT, VertexType.PNCTTT, VertexType.DefaultEx, VertexType.PNCTTX, VertexType.PNCTTTX,
                VertexType.PNCCT, VertexType.PNCCTT, VertexType.PNCCTX, VertexType.PNCCTTX, VertexType.PNCCTTX_2, VertexType.PNCCTTTX);
            Add(new GpuShape(GpuMaterial.TreesLod, "GpuTreesLodVS", Load(ShaderKind.Pixel, "GpuTreesLodPS"), Load(ShaderKind.Pixel, "GpuTreesLodPS_Deferred")),
                VertexType.PNCCTTTT);
            return result;
        }
    }
}
