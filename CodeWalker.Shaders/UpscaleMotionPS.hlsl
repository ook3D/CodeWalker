// Screen motion of the static scene, in render pixels, from this frame's position to the previous one.
#include "UpscaleVars.hlsli"

Texture2D<float> DepthTex : register(t0);

float2 main(VS_Output input) : SV_TARGET
{
    float depth = DepthTex.Load(int3(input.Pos.xy, 0));
    float2 pixel = input.Pos.xy - Jitter;
    float2 clip = pixel / RenderSize * float2(2, -2) + float2(-1, 1);
    float4 prev = mul(float4(clip, depth, 1), ClipToPrevClip);
    if (prev.w <= 0)
    {
        return 0; // was behind the previous camera
    }
    return (prev.xy / prev.w - clip) * RenderSize * float2(0.5, -0.5);
}
