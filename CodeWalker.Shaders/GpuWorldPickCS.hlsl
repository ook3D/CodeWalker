#include "GpuWorld.hlsli"
#include "GpuView.hlsli"

// Decides which entities are shown, in three steps, as each needs what the one before has found out about others.

#define STEP_DISTANCES 0
#define STEP_VISIBLE 1
#define STEP_LOADING 2

RWStructuredBuffer<uint> Results : register(u2);

bool IsInMapView(Node node)
{
    // Frustum.ContainsAABBNoFrontClipNoOpt
    precise float3 c = ((node.BoxMax + node.BoxMin) * 0.5f) - FrustumPosition;
    precise float3 e = (node.BoxMax - node.BoxMin) * 0.5f;
    bool result = true;
    [unroll]
    for (uint i = 0; i < 4; i++)
    {
        float3 pn = Planes[i].xyz;
        precise float d = ((c.x * pn.x) + (c.y * pn.y)) + (c.z * pn.z);
        precise float r = ((e.x * abs(pn.x)) + (e.y * abs(pn.y))) + (e.z * abs(pn.z));
        precise float s = d + r;
        if (s < -Planes[i].w)
        {
            result = false;
        }
    }
    return result;
}

bool IsInView(uint index, Node node)
{
    bool result = true;
    if ((FrameFlags & FRAME_MAP) && !(node.Flags & NODE_INTERIOR))
    {
        result = IsInMapView(node);
    }
    else if (!(node.Flags & NODE_INTERIOR) || (FrameFlags & FRAME_CULL_INSIDE))
    {
        EntityDraw entity = EntityDraws[index];
        result = IsInFrustum(entity.BoxCentre, entity.BoxExtent) || ((entity.Boxes > 1) && IsInFrustum(entity.LightsCentre, entity.LightsExtent));
    }
    return result;
}

// Whether the children are shown instead of it.
bool IsOpen(uint index, Node node)
{
    uint state = State[index];
    bool result = (node.Flags & NODE_COMPLETE) && HasLevel(ChildLevels, node) && ((state & STATE_NEAR_CHILD) || IsWithin(GetDistance(index), node.ChildLodDist));
    return (state & STATE_DECIDED) ? ((state & STATE_OPEN) != 0) : result;
}

bool IsRootIn(uint index, Node node)
{
    uint state = State[index];
    bool result = HasLevel(RootLevels, node) && IsWithin(GetDistance(index), node.LodDist);
    return (state & STATE_DECIDED) ? ((state & STATE_IN) != 0) : result;
}

// Whether all above it are open.
bool IsReached(uint index, Node node)
{
    bool result = true; // only the interiors in view have a page in the frame
    if (!(node.Flags & NODE_INTERIOR))
    {
        uint steps = 0;
        [loop]
        while (result && (node.Parent != NONE))
        {
            index = node.Parent;
            node = Nodes[index];
            result = IsOpen(index, node) && (++steps <= MAX_DEPTH);
        }
        result = result && IsRootIn(index, node);
    }
    return result;
}

// Renderer.RenderIsEntityFinalRender
bool IsFinal(Node node)
{
    bool result = false;
    [branch]
    if (node.Archetype != NONE)
    {
        Archetype archetype = Archetypes[node.Archetype];
        result = !(node.Flags & NODE_PROXY) || (FrameFlags & FRAME_PROXIES);
        if (archetype.Flags & ARCHETYPE_TIMED)
        {
            result = result && (FrameFlags & FRAME_TIMED) && ((FrameFlags & FRAME_TIMED_ALWAYS) || (archetype.Hours & HourBit));
        }
    }
    return result;
}

void Request(uint first, uint archetype)
{
    if (archetype != NONE)
    {
        InterlockedOr(Results[first + (archetype >> 5)], 1u << (archetype & 31));
    }
}

void FindDistances(uint index, Node node)
{
    if (node.Parent == NONE)
    {
        return;
    }
    uint found = 0;
    if (IsWithin(GetDistance(index), node.LodDist))
    {
        found |= STATE_NEAR_CHILD;
    }
    // A child without an archetype draws nothing and never will. Two conditions in one would both be looked at.
    [branch]
    if (node.Archetype != NONE)
    {
        if (!(Archetypes[node.Archetype].Flags & ARCHETYPE_READY))
        {
            found |= STATE_MISSING_CHILD;
        }
    }
    if (found)
    {
        InterlockedOr(State[node.Parent], found);
    }
}

void FindVisible(uint index, Node node, uint place)
{
    if (!IsReached(index, node) || (!(node.Flags & NODE_INTERIOR) && IsOpen(index, node)) || !IsInView(index, node))
    {
        return;
    }
    uint found = STATE_VISIBLE;
    if (!(FrameFlags & FRAME_MAP) && !(node.Flags & NODE_INTERIOR))
    {
        [branch]
        if (node.Parent != NONE)
        {
            Request(RESULT_SOON, Nodes[node.Parent].Archetype);
        }
        if (HasLevel(ChildLevels, node) && IsClose(GetDistance(index), node.ChildLodDist))
        {
            found |= STATE_CHILDREN_SOON;
        }
    }
    if (IsFinal(node))
    {
        found |= STATE_SHOWN;
        Request(RESULT_NEEDED, node.Archetype);
        if ((FrameFlags & FRAME_WAIT) && (node.Parent != NONE) && !(node.Flags & NODE_MLO))
        {
            InterlockedMin(FirstChild[node.Parent], place);
        }
    }
    InterlockedOr(State[index], found);
}

void FindLoading(uint index, Node node)
{
    if (node.Parent != NONE)
    {
        uint state = State[node.Parent];
        if (FirstChild[node.Parent] != NONE)
        {
            Request(RESULT_NEEDED, node.Archetype);
        }
        else if ((state & STATE_VISIBLE) && !(FrameFlags & FRAME_MAP) && HasLevel(ChildLevels, Nodes[node.Parent])
            && ((state & STATE_CHILDREN_SOON) || IsClose(GetDistance(index), node.LodDist)))
        {
            Request(RESULT_SOON, node.Archetype);
        }
    }
    if ((FirstChild[index] != NONE) && (State[index] & STATE_MISSING_CHILD))
    {
        Request(RESULT_NEEDED, node.Archetype);
    }
}

[numthreads(256, 1, 1)]
void main(uint3 group : SV_GroupID, uint index : SV_GroupIndex)
{
    if (group.x >= PageCount)
    {
        return;
    }
    uint number = Pages[PageList[group.x]].Nodes[index];
    if (number >= NodeCount)
    {
        return;
    }
    Node node = Nodes[number];
    if (!(node.Flags & NODE_USED))
    {
        return;
    }
    if (Step == STEP_DISTANCES)
    {
        FindDistances(number, node);
    }
    else if (Step == STEP_VISIBLE)
    {
        FindVisible(number, node, (group.x * 256) + index);
    }
    else
    {
        FindLoading(number, node);
    }
}
