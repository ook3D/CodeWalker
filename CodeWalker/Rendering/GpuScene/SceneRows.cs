using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SharpDX;

namespace CodeWalker.Rendering
{
    // Rows of the scene tables, as declared in GpuSceneRows.hlsli.

    /// <summary>One model at one place in the world.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct EntityRow
    {
        public Vector3 Position;
        public float Radius;
        public Quaternion Orientation;
        public Vector3 Scale;
        public uint Pad0;
        /// <summary>Relative to the position, and turned with the entity already.</summary>
        public Vector3 SphereCentre;
        public uint Pad1;
    }

    /// <summary>One mesh of one entity.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ItemRow
    {
        /// <summary>In a row that stands for nothing.</summary>
        public const uint None = uint.MaxValue;

        public uint Entity;
        public uint Mesh;
    }

    /// <summary>A geometry of a loaded model.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MeshRow
    {
        public ulong VertexAddress;
        public uint VertexSize;
        public uint VertexStride;
        public ulong IndexAddress;
        public uint IndexSize;
        public uint IndexCount;
        public uint Group;
        public uint FirstInstance;
        public uint Capacity;
        public uint HasTransform;
        public Vector4 Column1;
        public Vector4 Column2;
        public Vector4 Column3;
        /// <summary>See <see cref="VertexSlots"/>.</summary>
        public ulong Attributes;
    }

    /// <summary>What the commands of the world view need to know about an entity. Has the same row number as it.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct EntityDrawRow
    {
        /// <summary>Added to the row of the palette if the entity is inside an interior.</summary>
        public const uint Interior = 0x80000000;

        public uint Tint;
        /// <summary>How many of the two boxes count. With none the entity is always drawn.</summary>
        public uint Boxes;
        public Vector2 Ambient;
        public Vector3 BoxCentre;
        public uint Pad0;
        public Vector3 BoxExtent;
        public uint Pad1;
        public Vector3 LightsCentre;
        public uint Pad2;
        public Vector3 LightsExtent;
        public uint Pad3;
    }

    /// <summary>How a geometry casts a shadow. Has the same row number as its mesh.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MaterialRow
    {
        public uint Texture;
        public uint EnableTexture;
        public uint EnableTint;
        public uint EnableWind;
        public Vector4 WindOverrideParams;
        public Vector4 AlphaParams;
    }

    [InlineArray(GeometryTextures.PixelSlots)]
    internal struct TextureNumbers
    {
        private uint first;
    }

    /// <summary>
    /// The constants a geometry is drawn with in the world view, as declared in GpuDraw.hlsli. Has the same row number as
    /// its mesh. What the pixel shader reads comes first and what the vertex shader reads last, and which of the fields
    /// there count depends on the shader.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 512)]
    internal struct MaterialConstants
    {
        [FieldOffset(0)] public BasicShaderPSGeomVars Basic;
        [FieldOffset(0)] public TerrainShaderPSGeomVars Terrain;
        [FieldOffset(0)] public TreesLodShaderPSEntityVars TreesLod;

        /// <summary>By the register that the texture has on the old path.</summary>
        [FieldOffset(240)] public TextureNumbers PixelTextures;
        [FieldOffset(304)] public VertexFlags Vertex;
        [FieldOffset(308)] public uint TintTexture;
        [FieldOffset(312)] public float TintHeight;
        [FieldOffset(316)] public uint TintWraps;
        [FieldOffset(320)] public Matrix Transform;

        [FieldOffset(384)] public BasicShaderVSGeomVars BasicVertex;
        [FieldOffset(384)] public TerrainShaderVSGeomVars TerrainVertex;
        [FieldOffset(384)] public TreeShaderVSGeomVars TreeVertex;
        [FieldOffset(448)] public Vector4 TreeGlobalParams;
        [FieldOffset(464)] public Vector4 TreeWindParams;
        [FieldOffset(384)] public TreesLodShaderVSGeometryVars TreesLodVertex;
        [FieldOffset(464)] public Vector4 TreesLodGlobalParams;
        [FieldOffset(480)] public Vector4 TreesLodWindParams;
    }

    /// <summary>Constants of GpuDrawCommandsCS.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct DrawFrameRow
    {
        public Vector4 Plane0;
        public Vector4 Plane1;
        public Vector4 Plane2;
        public Vector4 Plane3;
        public Vector4 Plane4;
        public Vector3 FrustumPosition;
        public int DrawCount;
        public ulong Materials;
        public int MaterialSize;
        public int EntityCount;
        public int MeshCount;
        public Int3 Pad;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PassRow
    {
        public Vector3 CameraPosition;
        public float Timer;
        public uint ShadowTexture;
        public Int3 Pad;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CascadeRow
    {
        public Matrix ViewProj;
        public float MinRadius;
        public float WorldToCascade;
        public Vector2 Pad;
    }

    [InlineArray(GpuScene.MaximumCascades)]
    internal struct CascadeRows
    {
        private CascadeRow first;
    }

    [InlineArray(GpuScene.MaximumGroups)]
    internal struct GroupRows
    {
        private Int4 first;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct FrameRow
    {
        public Vector3 SceneOrigin;
        public int EntityCount;
        public int ItemCount;
        public int MeshCount;
        public int CascadeCount;
        public int MeshStride;
        public int VisibleStride;
        public Int3 Pad;
        public Vector4 WindVector;
        public CascadeRows Cascades;
        public GroupRows Groups;
    }
}
