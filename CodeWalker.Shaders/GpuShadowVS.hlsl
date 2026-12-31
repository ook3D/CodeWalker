#include "Common.hlsli"
#include "Quaternion.hlsli"
#include "GpuScene.hlsli"

// ShadowVS for draws made by the GPU: the same steps, with everything looked up in the tables.

StructuredBuffer<uint> VisibleInstances : register(t5);

struct VS_INPUT
{
    float4 Position : POSITION;
    float3 Normal   : NORMAL;
    float2 Texcoord : TEXCOORD0;
    float4 Colour   : COLOR0;
    uint Instance   : SV_InstanceID;
};

struct VS_OUTPUT
{
    float4 Position : SV_POSITION;
    float2 Texcoord : TEXCOORD0;
};

VS_OUTPUT main(VS_INPUT input)
{
    VS_OUTPUT output;
    Entity entity = Entities[VisibleInstances[DrawFirstInstance + input.Instance]];
    Mesh mesh = Meshes[DrawMesh];
    Material material = Materials[DrawMesh];
    float3 ipos = input.Position.xyz;
    float3 tpos = ipos;
    if (mesh.HasTransform != 0)
    {
        float4 p = float4(ipos, 1);
        tpos = float3(dot(p, mesh.Transform[0]), dot(p, mesh.Transform[1]), dot(p, mesh.Transform[2]));
    }
    float3 spos = tpos * entity.Scale;
    float3 bpos = mulvq(spos, entity.Orientation);
    if (material.EnableWind != 0)
    {
        bpos = GeomWindMotion(bpos, input.Colour.xyz, WindVector, material.WindOverrideParams);
    }
    precise float3 scenepos = entity.Position - SceneOrigin;
    float3 opos = scenepos + bpos;
    output.Position = mul(float4(opos, 1), Cascades[PassCascade].ViewProj);
    output.Texcoord = input.Texcoord;
    return output;
}
