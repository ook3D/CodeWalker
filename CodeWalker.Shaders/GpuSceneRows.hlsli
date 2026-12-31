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
    uint2 Attributes;   // where they are in a vertex, a byte for each slot from 1 on. 0 if there is none
};

// what the commands need to know about an entity; has the same row number
struct EntityDraw
{
    uint Tint; // row of the palette; the highest bit is set inside an interior
    uint Boxes; // how many of the boxes count. With none it is always drawn
    float2 Ambient;
    float3 BoxCentre;
    uint Pad0;
    float3 BoxExtent;
    uint Pad1;
    float3 LightsCentre;
    uint Pad2;
    float3 LightsExtent;
    uint Pad3;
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
