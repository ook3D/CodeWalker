#ifndef CODEWALKER_GPU_SCENE
#define CODEWALKER_GPU_SCENE

// The tables of the GPU scene, as laid out in SceneRows.cs. Shader model 5.1; the registers are those of
// IndirectCommands.cs. Nothing here may need the old compiler only: no legacy effects syntax, no implicit truncation.

#define MAX_CASCADES 8
#define MAX_GROUPS 32
#define NO_ROW 0xFFFFFFFF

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

cbuffer Draw : register(b0)
{
    uint DrawFirstInstance;
    uint DrawMesh;
};

cbuffer Frame : register(b1)
{
    float3 SceneOrigin;
    uint EntityCount;
    uint ItemCount;
    uint MeshCount;
    uint CascadeCount;
    uint MeshStride;    // rows per cascade in the counters and commands
    uint VisibleStride; // entries per cascade in the list of visible instances
    uint3 FramePad;
    float4 WindVector;
    Cascade Cascades[MAX_CASCADES];
    uint4 Groups[MAX_GROUPS]; // first command, number of commands
};

cbuffer DrawPass : register(b2)
{
    uint PassCascade;
};

StructuredBuffer<Entity> Entities : register(t0);
StructuredBuffer<Item> Items : register(t1);
StructuredBuffer<Mesh> Meshes : register(t2);
StructuredBuffer<Material> Materials : register(t3);

#endif
