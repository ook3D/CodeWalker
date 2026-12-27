cbuffer UpscaleVars : register(b0)
{
    float4x4 ClipToPrevClip; // unjittered, relative to each frame's own camera position
    float2 RenderSize;
    float2 Jitter; // offset of the rendered image in pixels, y down
};

struct VS_Output { float4 Pos : SV_POSITION; float2 Tex : TEXCOORD0; };
