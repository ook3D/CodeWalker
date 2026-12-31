#ifndef CODEWALKER_GPU_WORLD
#define CODEWALKER_GPU_WORLD

// How the GPU picks what is drawn: the rules of RenderLodManager and Renderer.RenderWorld, with the operations in the same
// order. The entities are looked at in pages of 256, which follow each other in the drawing order. The place of an entity
// is the number of its page in this frame and its index in there.

#include "GpuSceneRows.hlsli"

#define NONE 0xFFFFFFFF
#define MAX_DEPTH 16

struct Node // NodeRow in WorldRows.cs, with the same row number as the entity
{
    float LodDist;
    float ChildLodDist;
    uint Parent;
    uint Archetype;
    float3 BoxMin;
    uint Flags;
    float3 BoxMax;
    uint Pad;
};

#define NODE_USED 1
#define NODE_COMPLETE 2 // has children, and as many as the map says
#define NODE_INTERIOR 4
#define NODE_MLO 8      // the entity is an interior
#define NODE_PROXY 16
#define NODE_HIDDEN 32
#define NODE_OLD 64     // all of it is drawn by the CPU
#define NODE_LEVEL_SHIFT 8

struct Archetype
{
    uint FirstPart;
    uint PartCount;
    uint Flags;
    uint Hours; // a bit for each in which it is shown
};

#define ARCHETYPE_READY 1
#define ARCHETYPE_TIMED 2

struct Part
{
    uint Mesh; // the highest bit is set if it casts a shadow
    uint Batch;
};
#define CASTS_SHADOW 0x80000000

struct Page
{
    uint Nodes[256];
};

struct Batch
{
    uint FirstList; // the draws of a batch are cut into lists where the CPU draws something in between
    uint FirstSplit;
    uint Splits;
    uint Pad;
};

cbuffer Draw : register(b0)
{
    uint Step;
    uint StepCount;
};

cbuffer WorldFrame : register(b1)
{
    float4 Planes[5];
    float3 FrustumPosition;
    uint FrameFlags;
    float3 CameraPosition;
    float LodDistMult;
    float MapViewDist;
    uint HourBit;
    uint RootLevels;  // a bit for each level of which something can be shown
    uint ChildLevels; // and of which the children can be
    uint PageCount;
    uint NodeCount;
    uint ItemCapacity;
    uint ListCount;
    uint2 Materials;
    uint MaterialSize;
    uint MeshCount;
};

#define FRAME_MAP 1          // the map view: one distance for all
#define FRAME_CULL_INSIDE 2  // what is inside of interiors is tested against the view
#define FRAME_PROXIES 4
#define FRAME_TIMED 8
#define FRAME_TIMED_ALWAYS 16
#define FRAME_WAIT 32        // a model is shown until all that take its place are loaded

StructuredBuffer<Entity> Entities : register(t0);
StructuredBuffer<EntityDraw> EntityDraws : register(t1);
StructuredBuffer<Node> Nodes : register(t2);
StructuredBuffer<Archetype> Archetypes : register(t3);
StructuredBuffer<Page> Pages : register(t4);
StructuredBuffer<uint> PageList : register(t5); // of this frame

RWStructuredBuffer<uint> State : register(u0); // of each node
RWStructuredBuffer<uint> FirstChild : register(u1); // of each node: the first place of a child that is shown

#define STATE_NEAR_CHILD 1       // a child is close enough to be shown
#define STATE_MISSING_CHILD 2    // a child is not loaded
#define STATE_VISIBLE 4          // it is the one to show, and in view
#define STATE_SHOWN 8            // and nothing else hides it
#define STATE_CHILDREN_SOON 16   // the children will be needed when the camera comes closer
#define STATE_DECIDED 32         // the CPU has decided the two below
#define STATE_IN 64
#define STATE_OPEN 128

// places in the results
#define RESULT_LOST 0
#define RESULT_DRAWS 1
#define RESULT_NEEDED 16
#define RESULT_SOON (RESULT_NEEDED + 2048)
#define RESULT_COUNT (RESULT_SOON + 2048)

float GetDistance(uint node)
{
    precise float3 d = Entities[node].Position - CameraPosition;
    precise float square = ((d.x * d.x) + (d.y * d.y)) + (d.z * d.z);
    precise float result = sqrt(square);
    return (FrameFlags & FRAME_MAP) ? MapViewDist : result;
}

bool IsWithin(float distance, float lodDist)
{
    precise float limit = lodDist * LodDistMult;
    return distance <= limit;
}

// Within the distance at which models are loaded ahead.
bool IsClose(float distance, float lodDist)
{
    precise float limit = lodDist * LodDistMult;
    precise float margin = limit * 0.2f;
    precise float wide = limit + min(100, max(10, margin));
    return distance <= wide;
}

bool HasLevel(uint levels, Node node)
{
    return ((levels >> ((node.Flags >> NODE_LEVEL_SHIFT) & 15)) & 1) != 0;
}

#endif
