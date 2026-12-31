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

    /// <summary>Draws that have the same shaders and vertices, and so the same pipeline within a pass.</summary>
    internal sealed class GpuShape
    {
        private static readonly IndirectShader basicPixels = Load(ShaderKind.Pixel, "GpuBasicPS");
        private static readonly IndirectShader basicPixelsDeferred = Load(ShaderKind.Pixel, "GpuBasicPS_Deferred");
        private static readonly IndirectShader terrainPixels = Load(ShaderKind.Pixel, "GpuTerrainPS");
        private static readonly IndirectShader terrainPixelsDeferred = Load(ShaderKind.Pixel, "GpuTerrainPS_Deferred");
        private static readonly IndirectShader treesLodPixels = Load(ShaderKind.Pixel, "GpuTreesLodPS");
        private static readonly IndirectShader treesLodPixelsDeferred = Load(ShaderKind.Pixel, "GpuTreesLodPS_Deferred");

        /// <summary>Everything that the shader classes accept without bones, with the vertex shader they pick for it.</summary>
        internal static readonly IReadOnlyDictionary<(GpuMaterial Material, VertexType Type), GpuShape> All = Create();

        public readonly int Index;
        public readonly GpuMaterial Material;
        public readonly VertexType Type;
        public readonly VertexDeclarationTypes Fields;
        public readonly IndirectShader VertexShader;

        private GpuShape(int index, GpuMaterial material, VertexType type, VertexDeclarationTypes fields, IndirectShader vertexShader)
        {
            Index = index;
            Material = material;
            Type = type;
            Fields = fields;
            VertexShader = vertexShader;
        }

        public IndirectShader GetPixelShader(bool deferred) => Material switch
        {
            GpuMaterial.Terrain => deferred ? terrainPixelsDeferred : terrainPixels,
            GpuMaterial.TreesLod => deferred ? treesLodPixelsDeferred : treesLodPixels,
            _ => deferred ? basicPixelsDeferred : basicPixels,
        };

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
            void Add(GpuMaterial material, string shader, params ReadOnlySpan<VertexType> types)
            {
                var vertexShader = Load(ShaderKind.Vertex, shader);
                foreach (var type in types)
                {
                    var fields = type switch
                    {
                        VertexType.PNCH2 => VertexDeclarationTypes.GTAV3,
                        VertexType.PCCH2H4 => VertexDeclarationTypes.GTAV2,
                        _ => VertexDeclarationTypes.GTAV1,
                    };
                    result.Add((material, type), new GpuShape(result.Count, material, type, fields, vertexShader));
                }
            }

            Add(GpuMaterial.Basic, "GpuBasicVS_PNCT", VertexType.Default, VertexType.PNCH2);
            Add(GpuMaterial.Basic, "GpuBasicVS_PNCTT", VertexType.PNCTT);
            Add(GpuMaterial.Basic, "GpuBasicVS_PNCTTT", VertexType.PNCTTT);
            Add(GpuMaterial.Basic, "GpuBasicVS_PNCCT", VertexType.PNCCT);
            Add(GpuMaterial.Basic, "GpuBasicVS_PNCCTT", VertexType.PNCCTT);
            Add(GpuMaterial.Basic, "GpuBasicVS_PNCCTTT", VertexType.PNCCTTTT);
            Add(GpuMaterial.Basic, "GpuBasicVS_PNCTX", VertexType.DefaultEx, VertexType.PCCH2H4);
            Add(GpuMaterial.Basic, "GpuBasicVS_PNCCTX", VertexType.PNCCTX);
            Add(GpuMaterial.Basic, "GpuBasicVS_PNCTTX", VertexType.PNCTTX);
            Add(GpuMaterial.Basic, "GpuBasicVS_PNCCTTX", VertexType.PNCCTTX, VertexType.PNCCTTX_2);
            Add(GpuMaterial.Basic, "GpuBasicVS_PNCTTTX", VertexType.PNCTTTX, VertexType.PNCTTTX_2, VertexType.PNCTTTX_3, VertexType.PNCTTTTX);
            Add(GpuMaterial.Basic, "GpuBasicVS_PNCCTTTX", VertexType.PNCCTTTX);

            Add(GpuMaterial.Terrain, "GpuTerrainVS_PNCCT", VertexType.PNCCT);
            Add(GpuMaterial.Terrain, "GpuTerrainVS_PNCCTT", VertexType.PNCCTT);
            Add(GpuMaterial.Terrain, "GpuTerrainVS_PNCTTX", VertexType.PNCTTX);
            Add(GpuMaterial.Terrain, "GpuTerrainVS_PNCTTTX", VertexType.PNCTTTX_3);
            Add(GpuMaterial.Terrain, "GpuTerrainVS_PNCCTX", VertexType.PNCCTX);
            Add(GpuMaterial.Terrain, "GpuTerrainVS_PNCCTTX", VertexType.PNCCTTX, VertexType.PNCCTTX_2);
            Add(GpuMaterial.Terrain, "GpuTerrainVS_PNCCTTTX", VertexType.PNCCTTTX);

            Add(GpuMaterial.Trees, "GpuTreeVS_PNCT", VertexType.Default, VertexType.PNCTT, VertexType.PNCTTT, VertexType.DefaultEx, VertexType.PNCTTX, VertexType.PNCTTTX);
            Add(GpuMaterial.Trees, "GpuTreeVS_PNCCT", VertexType.PNCCT, VertexType.PNCCTT, VertexType.PNCCTX, VertexType.PNCCTTX, VertexType.PNCCTTX_2, VertexType.PNCCTTTX);

            Add(GpuMaterial.TreesLod, "GpuTreesLodVS", VertexType.PNCCTTTT);
            return result;
        }
    }
}
