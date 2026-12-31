#include "Common.hlsli"
#ifdef GPU_SCENE
#include "GpuDraw.hlsli"
#endif

#ifndef GPU_SCENE
Texture2D<float4> Colourmap : register(t0);
#endif
SamplerState TextureSS : register(s0);


cbuffer PSSceneVars : register(b0)
{
    ShaderGlobalLightParams GlobalLights;
}
#ifdef GPU_SCENE
cbuffer MaterialVars : register(b2)
#else
cbuffer PSEntityVars : register(b1)
#endif
{
    uint EnableTexture;
    uint Pad1;
    uint Pad2;
    uint Pad3;
#ifdef GPU_SCENE
    float4 PixelPad[14];
    MATERIAL_SHARED
#endif
}
#ifdef GPU_SCENE
#define Colourmap Textures[PixelTextures[0].x]
#endif


struct VS_OUTPUT
{
    float4 Position : SV_POSITION;
    float3 Normal : NORMAL;
    float2 Texcoord : TEXCOORD0;
    float4 Colour : COLOR0;
};

struct PS_OUTPUT
{
    float4 Diffuse : SV_Target0;
    float4 Normal : SV_Target1;
    float4 Specular : SV_Target2;
    float4 Irradiance : SV_Target3;
};

