using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SharpDX;

namespace CodeWalker.Rendering
{
    // Rows of the scene tables, as declared in GpuScene.hlsli.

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
    }

    /// <summary>How a geometry is drawn. Has the same row number as its mesh.</summary>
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
