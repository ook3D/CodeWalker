#ifndef CODEWALKER_GPU_SCENE_ROWS
#define CODEWALKER_GPU_SCENE_ROWS

// Rows of the tables of the GPU scene, as laid out in SceneRows.cs.

// one model at one place in the world
struct Entity
{
    float3 Position;
    float Radius;
    float4 Orientation;
    float3 Scale;
    uint Pad0;
    float3 SphereCentre; // relative to the position
    uint Pad1;
};

// one mesh of one entity
struct Item
{
    uint Entity;
    uint Mesh;
};

// a geometry of a loaded model; its material has the same row number
struct Mesh
{
    uint2 VertexAddress;
    uint VertexSize;
    uint VertexStride;
    uint2 IndexAddress;
    uint IndexSize;
    uint IndexCount;
    uint Group;         // draws with the same pipeline
    uint FirstInstance; // place in the list of visible instances
    uint Capacity;      // instances there is room for
    uint HasTransform;
    float4 Transform[3]; // columns
};

struct Material
{
    uint Texture;
    uint EnableTexture;
    uint EnableTint;
    uint EnableWind;
    float4 WindOverrideParams;
    float4 AlphaParams;
};

struct Cascade
{
    float4x4 ViewProj;
    float MinRadius;
    float WorldToCascade;
    float2 Pad;
};

#endif
