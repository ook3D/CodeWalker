#include "GpuOcclusion.hlsli"

// Makes a level of the pyramid from the finer one before it.

cbuffer Draw : register(b0)
{
    uint Level;
    uint LevelPad;
};

StructuredBuffer<DepthLevel> Levels : register(t0);
RWStructuredBuffer<float> Pyramid : register(u0);

[numthreads(8, 8, 1)]
void main(uint3 group : SV_GroupID, uint3 thread : SV_GroupThreadID)
{
    DepthLevel level = Levels[Level];
    DepthLevel finer = Levels[Level - 1];
    uint tiles = (level.Width + 7) / 8;
    uint2 cell = (uint2(group.x % tiles, group.x / tiles) * 8) + thread.xy;
    if ((cell.x >= level.Width) || (cell.y >= level.Height))
    {
        return;
    }
    float farthest = 1;
    [unroll]
    for (uint i = 0; i < 4; i++)
    {
        uint2 child = (cell * 2) + uint2(i & 1, i >> 1);
        if ((child.x < finer.Width) && (child.y < finer.Height)) // the size may be odd
        {
            farthest = min(farthest, Pyramid[finer.First + (child.y * finer.Width) + child.x]);
        }
    }
    Pyramid[level.First + (cell.y * level.Width) + cell.x] = farthest;
}
