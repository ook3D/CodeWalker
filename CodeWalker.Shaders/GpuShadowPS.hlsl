#include "MaterialAlpha.hlsli"
#include "GpuScene.hlsli"

// ShadowPS for draws made by the GPU: the same rules, for depth alone.

Texture2D<float4> Textures[] : register(t0, space1);
SamplerState TextureSS : register(s0);

struct VS_OUTPUT
{
    float4 Position : SV_POSITION;
    float2 Texcoord : TEXCOORD0;
};

void main(VS_OUTPUT input)
{
    Material material = Materials[DrawMesh];
    if (material.EnableTexture == 1)
    {
        // the same number for the whole draw, so the index is uniform
        float alpha = Textures[material.Texture].Sample(TextureSS, input.Texcoord).a;
        if ((material.EnableTint == 2) || (material.AlphaParams.x == 3))
        {
            alpha = 1;
        }
        if (material.AlphaParams.x == 6)
        {
            ClipTreeCoverage(alpha * material.AlphaParams.z * 2.0, material.AlphaParams.w);
        }
        else if ((material.AlphaParams.x == 1) || (material.AlphaParams.x == 4))
        {
            ClipMaterialCoverage(alpha, material.AlphaParams.y);
        }
        else if (alpha <= 0.33)
        {
            discard;
        }
    }
}
