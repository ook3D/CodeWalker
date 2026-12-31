#include "GpuOcclusion.hlsli"

// The finest level of the pyramid: the farthest depth of each 4x4 pixels, which is the smallest.

#ifdef MULTISAMPLED
Texture2DMS<float> Depths[] : register(t0, space1);
#else
Texture2D<float> Depths[] : register(t0, space1);
#endif

cbuffer Draw : register(b0)
{
    uint Level;
    uint Samples;
};

cbuffer DrawPass : register(b2)
{
    uint DepthTexture;
};

StructuredBuffer<DepthLevel> Levels : register(t0);
RWStructuredBuffer<float> Pyramid : register(u0);

[numthreads(8, 8, 1)]
void main(uint3 group : SV_GroupID, uint3 thread : SV_GroupThreadID)
{
    DepthLevel level = Levels[0];
    uint tiles = (level.Width + 7) / 8;
    uint2 cell = (uint2(group.x % tiles, group.x / tiles) * 8) + thread.xy;
    if ((cell.x >= level.Width) || (cell.y >= level.Height))
    {
        return;
    }
    uint2 size = (uint2)ViewSize;
    float farthest = 1;
    [loop]
    for (uint i = 0; i < 16; i++)
    {
        uint2 pixel = (cell * 4) + uint2(i % 4, i / 4);
        if ((pixel.x < size.x) && (pixel.y < size.y))
        {
#ifdef MULTISAMPLED
            [loop]
            for (uint j = 0; j < Samples; j++)
            {
                farthest = min(farthest, Depths[DepthTexture].Load(pixel, j));
            }
#else
            farthest = min(farthest, Depths[DepthTexture].Load(uint3(pixel, 0)));
#endif
        }
    }
    Pyramid[level.First + (cell.y * level.Width) + cell.x] = farthest;
}
