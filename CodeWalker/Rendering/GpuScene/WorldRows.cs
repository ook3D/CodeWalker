using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SharpDX;

namespace CodeWalker.Rendering
{
    // Rows of the tables that the GPU picks from, as declared in GpuWorld.hlsli.

    /// <summary>An entity in the LOD hierarchy or inside of an interior. Has the same row number as its <see cref="EntityRow"/>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct NodeRow
    {
        public const uint None = uint.MaxValue;

        public const uint Used = 1;
        public const uint Complete = 2;
        public const uint Interior = 4;
        public const uint Mlo = 8;
        public const uint Proxy = 16;
        public const uint Hidden = 32;
        public const uint Old = 64;
        public const int LevelShift = 8;

        public float LodDist;
        public float ChildLodDist;
        public uint Parent;
        public uint Archetype;
        public Vector3 BoxMin;
        public uint Flags;
        public Vector3 BoxMax;
        public uint Pad;
    }

    /// <summary>The nodes of an <see cref="OrderPage"/>.</summary>
    [InlineArray(OrderPage.Size)]
    internal struct PageRow
    {
        private uint first;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ArchetypeRow
    {
        public const uint Ready = 1;
        public const uint Timed = 2;

        public uint FirstPart;
        public uint PartCount;
        public uint Flags;
        /// <summary>A bit for each hour in which it is shown.</summary>
        public uint Hours;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PartRow
    {
        /// <summary>Added to the row of the mesh.</summary>
        public const uint CastsShadow = 0x80000000;

        public uint Mesh;
        public uint Batch;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BatchRow
    {
        public int FirstList;
        public int FirstSplit;
        public int Splits;
        public int Pad;
    }

    /// <summary>Where the commands of a list are.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ListRow
    {
        public int First;
        public int Capacity;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WorldFrameRow
    {
        public const uint Map = 1;
        public const uint CullInside = 2;
        public const uint Proxies = 4;
        public const uint Timed = 8;
        public const uint TimedAlways = 16;
        public const uint Wait = 32;

        public Vector4 Plane0;
        public Vector4 Plane1;
        public Vector4 Plane2;
        public Vector4 Plane3;
        public Vector4 Plane4;
        public Vector3 FrustumPosition;
        public uint Flags;
        public Vector3 CameraPosition;
        public float LodDistMult;
        public float MapViewDist;
        public uint HourBit;
        public uint RootLevels;
        public uint ChildLevels;
        public int PageCount;
        public int NodeCount;
        public int ItemCapacity;
        public int ListCount;
        public ulong Materials;
        public int MaterialSize;
        public int MeshCount;
    }

    [Flags]
    internal enum BoundsFlags : uint
    {
        /// <summary>Always drawn.</summary>
        Unknown = 1,
        /// <summary>Fills all that it covers with a colour of its own, so that what is behind it cannot be seen.</summary>
        Occluder = 2,
        Terrain = 4,
        /// <summary>Terrain that something may shine through. Of no interest to the GPU.</summary>
        Translucent = 8,
    }

    /// <summary>Where the vertices of a mesh are, as declared in GpuOcclusion.hlsli. Has the same row number as the mesh.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct BoundsRow
    {
        public Vector3 Centre;
        public BoundsFlags Flags;
        public Vector3 Extent;
        /// <summary>How far the leaves of a tree move at most.</summary>
        public float Flutter;
        /// <summary>For the wind: two factors for each vertex, and for trees how much they bend with it and how far at most.</summary>
        public Vector4 Wind;
    }

    /// <summary>Constants of the occlusion shaders.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct OcclusionRow
    {
        public Matrix ViewProj;
        public Vector3 CameraPosition;
        public float DepthMargin;
        public Vector4 WindVector;
        public Vector2 ViewSize;
        public int LevelCount;
        public uint KeepsTerrain;
        public ulong Materials;
        public int MaterialSize;
        public int MeshCount;
        public int TotalPlace;
        public int ListCount;
        public int NodeCount;
        public int OccluderCapacity;
        public float MinimumArea;
        public Int3 Pad;
    }

    /// <summary>A level of the depth pyramid.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct DepthLevelRow
    {
        public int First;
        public int Width;
        public int Height;
        public int Pad;
    }

    /// <summary>What GpuWorldShadowCullCS needs to know of what was picked.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ChoiceRow
    {
        public Vector3 CameraPosition;
        public float MaximumDistance;
        public float MapViewDist;
        public int ItemCapacity;
        public int TotalPlace;
        public int Pad;
    }

    [InlineArray(GpuScene.MaximumCascades)]
    internal struct EdgeRows
    {
        private Vector4 first;
    }

    [InlineArray(GpuScene.MaximumCascades)]
    internal struct PlaceRows
    {
        private Int4 first;
    }

    /// <summary>Of GpuWorldShadowRangeCS.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct RangeRow
    {
        public Matrix LightView;
        public Vector3 SceneOrigin;
        public int CascadeCount;
        public EdgeRows Edges;
        public PlaceRows Places;
    }
}
