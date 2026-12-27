// Output resolution depth for the overlays drawn after upscaling. Nearest sample, with the jitter taken back out.
#include "UpscaleVars.hlsli"

Texture2D<float> DepthTex : register(t0);

float main(VS_Output input) : SV_DEPTH
{
    float2 pixel = clamp(input.Tex * RenderSize + Jitter, 0, RenderSize - 1);
    return DepthTex.Load(int3(pixel, 0));
}
