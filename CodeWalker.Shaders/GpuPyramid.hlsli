#ifndef CODEWALKER_GPU_PYRAMID
#define CODEWALKER_GPU_PYRAMID

// Where a box is on the screen at most, and whether something is in front of all of it. ViewProj, ViewSize, DepthMargin and
// LevelCount have to be declared before this is included.

struct DepthLevel
{
    uint First;
    uint Width;
    uint Height;
    uint Pad;
};

struct ScreenBox
{
    bool Known;   // false if it reaches the plane of the camera, and may be anywhere
    float2 Low;   // in pixels, with some to spare
    float2 High;
    float Nearest; // the greatest depth
};

ScreenBox BeginBox()
{
    ScreenBox box;
    box.Known = true;
    box.Low = 1e30;
    box.High = -1e30;
    box.Nearest = -1e30;
    return box;
}

void AddCorner(inout ScreenBox box, float3 position)
{
    float4 projected = mul(float4(position, 1), ViewProj);
    if (!((projected.w > 0) && (projected.z <= projected.w))) // so that what is not a number counts as well
    {
        box.Known = false;
    }
    float3 place = projected.xyz / projected.w;
    float2 pixel = float2((place.x * 0.5) + 0.5, 0.5 - (place.y * 0.5)) * ViewSize;
    box.Low = min(box.Low, pixel);
    box.High = max(box.High, pixel);
    box.Nearest = max(box.Nearest, place.z);
}

void EndBox(inout ScreenBox box)
{
    box.Low -= 1;
    box.High += 1;
    box.Nearest += (abs(box.Nearest) * 1e-5) + DepthMargin;
}

bool IsBehind(ScreenBox box, StructuredBuffer<float> pyramid, StructuredBuffer<DepthLevel> levels)
{
    float farthest = -1e30;
    [branch]
    if (box.Known)
    {
        uint2 low = (uint2)clamp(floor(box.Low), 0, ViewSize - 1);
        uint2 high = (uint2)clamp(floor(box.High), 0, ViewSize - 1);
        // the finest level in which it covers four cells in each direction at most
        uint number = 0;
        [loop]
        while (((number + 1) < LevelCount) && any(((high >> (number + 2)) - (low >> (number + 2))) > 3))
        {
            number++;
        }
        DepthLevel level = levels[number];
        low >>= number + 2;
        high >>= number + 2;
        farthest = 1;
        [loop]
        for (uint y = low.y; y <= high.y; y++)
        {
            [loop]
            for (uint x = low.x; x <= high.x; x++)
            {
                farthest = min(farthest, pyramid[level.First + (y * level.Width) + x]);
            }
        }
    }
    return box.Nearest < farthest;
}

#endif
