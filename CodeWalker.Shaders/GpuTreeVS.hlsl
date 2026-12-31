#define GPU_SCENE
#define GPU_VERTEX
#include "TreeVS.hlsli"
#include "GpuVertex.hlsli"

// The same as the files called TreeVS_..., with what they do for each vertex type chosen by its flags.

VS_OUTPUT main(VS_INPUT input)
{
    VS_OUTPUT output;
    float3 normal = GetNormal(input);
    float3 opos = TreeModelTransform(input.Position.xyz, input.Colour0.xyz, normal);
    float4 cpos = ScreenTransform(opos);
    float3 bnorm = NormalTransform(normal);
    float3 btang = 0.5;

    float4 tnt = ColourTint(HasVertex(VERTEX_COLOUR1) ? input.Colour1.b : input.Colour0.b);

    float4 lightspacepos;
    float shadowdepth = ShadowmapSceneDepth(opos, lightspacepos);
    output.LightShadow = lightspacepos;
    output.Shadows = float4(shadowdepth, 0, 0, 0);

    output.Position = cpos;
    output.CamRelPos = opos;
    output.Normal = bnorm;
    output.Texcoord0 = GetTexcoord0(input);
    output.Texcoord1 = 0.5;
    output.Texcoord2 = 0.5;
    output.Colour0 = input.Colour0;
    output.Colour1 = HasVertex(VERTEX_COLOUR1) ? input.Colour1 : float4(0.5, 0.5, 0.5, 1);
    output.Tint = tnt;
    output.Tangent = float4(btang, 1);
    output.Bitangent = float4(cross(btang, bnorm), 0);
    return output;
}
