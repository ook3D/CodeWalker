#define GPU_SCENE
#define GPU_VERTEX
#include "BasicVS.hlsli"
#include "GpuVertex.hlsli"

// The same as the files called BasicVS_..., with what they do for each vertex type chosen by its flags.

VS_OUTPUT main(VS_INPUT input)
{
    VS_OUTPUT output;
    float3 normal = GetNormal(input);
    float4 tangent = GetTangent(input);
    float3 opos = ModelTransform(input.Position.xyz, input.Colour0.xyz, input.Colour0.xyz, 0);
    float4 cpos = ScreenTransform(opos);
    float3 bnorm = NormalTransform(normal);
    float3 btang = 0.5;
    float btangw = 1;
    if (HasVertex(VERTEX_TANGENT))
    {
        btang = NormalTransform(tangent.xyz);
        btangw = tangent.w;
    }

    float4 tnt = ColourTint(input.Colour0.b, HasVertex(VERTEX_COLOUR1) ? input.Colour1.b : 0, 0); //colour tinting if enabled

    float4 lightspacepos;
    float shadowdepth = ShadowmapSceneDepth(opos, lightspacepos);
    output.LightShadow = lightspacepos;
    output.Shadows = float4(shadowdepth, 0, 0, 0);

    output.Position = cpos;
    output.CamRelPos = opos;
    output.Normal = bnorm;
    output.Texcoord0 = GlobalUVAnim(GetTexcoord0(input));
    output.Texcoord1 = HasVertex(VERTEX_TEXCOORD1) ? input.Texcoord1 : 0.5;
    output.Texcoord2 = HasVertex(VERTEX_TEXCOORD2) ? input.Texcoord2 : 0.5;
    output.Colour0 = input.Colour0;
    output.Colour1 = HasVertex(VERTEX_COLOUR1) ? input.Colour1 : float4(0.5, 0.5, 0.5, 1);
    output.Tint = tnt;
    output.Tangent = float4(btang, btangw);
    output.Bitangent = float4(cross(btang, bnorm) * btangw, 0);
    return output;
}
