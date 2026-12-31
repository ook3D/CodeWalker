#ifndef CODEWALKER_GPU_DRAW
#define CODEWALKER_GPU_DRAW

// The shaders of the world view are compiled twice. With GPU_SCENE defined (the files called Gpu...) they are for draws
// whose commands the GPU writes: what the CPU sets for each entity and geometry otherwise comes from here, under the
// same names. Shader model 5.1; the registers are those of the draw layout in IndirectCommands.cs.

#include "GpuSceneRows.hlsli"

// brought along by each command
cbuffer DrawConstants : register(b3)
{
    uint DrawEntity;
    uint DrawTint; // row of the tint palette; the highest bit is set inside an interior
    float2 DrawAmbient;
};

cbuffer PassConstants : register(b4)
{
    float3 CameraPosition;
    float PassTimer;
    uint ShadowTexture;
    uint3 PassPad;
};

StructuredBuffer<Entity> Entities : register(t0, space2);
Texture2D<float4> Textures[] : register(t0, space1);
SamplerState TintClampSS : register(s0, space1);
SamplerState TintWrapSS : register(s1, space1);

// The constants of the material (b2, MaterialConstants in SceneRows.cs) start with those of the family's pixel shader,
// which take 240 bytes at most, and end with those of its vertex shader, from byte 384 on.
#ifdef GPU_VERTEX
#define MATERIAL_FLAGS uint VertexFlags; // see GpuVertex.hlsli
#define HasTransforms (VertexFlags & 1)
#else
#define MATERIAL_FLAGS uint HasTransforms;
#endif
#define MATERIAL_SHARED \
    uint4 PixelTextures[4]; /* by the register that the texture has in the other version of the shader */ \
    MATERIAL_FLAGS \
    uint TintTexture; \
    float TintHeight; \
    uint TintWraps;
#define MATERIAL_VERTEX_HEAD \
    float4 PixelVars[15]; \
    MATERIAL_SHARED \
    float4x4 Transform;

float3 GetCamRel()
{
    // the CPU subtracts the same way
    precise float3 camrel = Entities[DrawEntity].Position - CameraPosition;
    return camrel;
}

float GetTintRow(float height)
{
    return (height > 0) ? ((DrawTint & 0x7FFFFFFF) + 0.5) / height : 0;
}

float GetInterior()
{
    return (DrawTint >> 31) ? 1.0 : 0.0;
}

float4 SampleTint(uint texnum, float height, uint wraps, float tx)
{
    float2 tc = float2(tx, GetTintRow(height));
    return wraps ? Textures[texnum].SampleLevel(TintWrapSS, tc, 0) : Textures[texnum].SampleLevel(TintClampSS, tc, 0);
}

// functions, because the old compiler does not expand a macro that has its own name in it
float4 GetOrientation()
{
    return Entities[DrawEntity].Orientation;
}

float3 GetScale()
{
    return Entities[DrawEntity].Scale;
}

#define CamRel float4(GetCamRel(), 0)
#define Orientation GetOrientation()
#define Scale GetScale()

#endif
