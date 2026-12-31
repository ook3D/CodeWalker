#include "EntityAmbient.hlsli"
#include "MaterialAlpha.hlsli"
#include "BasicPS.hlsli"


float4 main(VS_OUTPUT input) : SV_TARGET
{
    ShaderGlobalLightParams materialLights = BasicMaterialLights();
    // Calculate parallax offset if height mapping is enabled
    float2 parallaxTexOffset = float2(0, 0);
    float parallaxSelfShadow = 1.0;
    float3 norm = normalize(input.Normal);
    if (EnableHeightMap && RenderMode == 0)
    {
        float3 viewDir = -normalize(input.CamRelPos); // Negate to get direction FROM surface TO camera
        float3 tang0 = normalize(input.Tangent.xyz);
        float3 bitang0 = normalize(input.Bitangent.xyz);
        parallaxTexOffset = ParallaxOffset(
            Heightmap, TextureSS, input.Texcoord0,
            viewDir, norm, tang0, bitang0,
            heightScale, heightBias);

        // Parallax self-shadow, transform light dir to tangent space and trace
        float3 tanLightDir;
        tanLightDir.x = dot(tang0, materialLights.LightDir.xyz);
        tanLightDir.y = dot(bitang0, materialLights.LightDir.xyz);
        tanLightDir.z = dot(norm, materialLights.LightDir.xyz);
        float shadowAmount = TraceSelfShadow(Heightmap, TextureSS,
            input.Texcoord0 + parallaxTexOffset,
            tanLightDir, 1.0, heightScale);
        parallaxSelfShadow = 1.0 - shadowAmount * PARALLAX_SELF_SHADOW_AMOUNT;
    }

    // Apply parallax offset to base texture coordinates
    float2 texc0 = input.Texcoord0 + parallaxTexOffset;

    float4 c = float4(0.5, 0.5, 0.5, 1);
    if (RenderMode == 0) c = float4(1, 1, 1, 1);
    if (EnableTexture > 0)
    {
        float2 texc = texc0;
        if (RenderMode >= 5)
        {
            if (RenderSamplerCoord == 2) texc = input.Texcoord1 + parallaxTexOffset;
            else if (RenderSamplerCoord == 3) texc = input.Texcoord2 + parallaxTexOffset;
        }

        if (EnableTexture & 1) //diffuse2 may be there alone, while diffuse1 is still loading
        {
            c = Colourmap.Sample(TextureSS, texc);
        }

        if (EnableTexture > 1) //2+ enables diffuse2
        {
            float4 c2 = Colourmap2.Sample(TextureSS, input.Texcoord1);
            c = c2.a * c2 + (1 - c2.a) * c;
        }
        if (EnableTint == 2)
        {
            c = ApplyWeaponPalette(c);
        }

        if (IsDistMap) c = float4(c.rgb*2, (c.r+c.g+c.b) - 1);
        c.a = HairCoverage(c.a, texc0);
        if (AlphaMode == 3) c.a = 1;
        if (AlphaMode == 5) ClipGrassCoverage(c.a);
        if (AlphaMode == 6) ClipTreeCoverage(c.a * AlphaScale, HardAlphaBlend);
        if (AlphaMode == 4) c.a = MaterialAlphaCoverage(c.a, HardAlphaBlend);
        if (AlphaMode == 1) ClipMaterialCoverage(c.a * AlphaScale, HardAlphaBlend);
        if ((AlphaMode == 0) && (IsDecal == 0) && (c.a <= 0.33)) discard;
        if ((IsDecal == 1) && (c.a <= 0.0)) discard;
        if ((IsDecal >= 3) && (c.a <= 0.0)) discard;
        if ((IsDecal == 0) && (AlphaMode != 2) && (AlphaMode != 4) && (AlphaMode != 5)) c.a = 1;
		if (IsDecal == 2)
		{
			float4 mask = TextureAlphaMask * c;
			c.a = saturate(mask.r + mask.g + mask.b + mask.a);
			c.rgb = 0;
		}
        c.a = saturate(c.a*AlphaScale);
    }
    if (EnableTint == 1)
    {
        c.rgb *= input.Tint.rgb;
    }
    if (IsDecal == 1)
    {
        c.a *= input.Colour0.a;
    }

    if (RenderMode == 1) //normals
    {
        c.rgb = norm*0.5+0.5;
    }
    else if (RenderMode == 2) //tangents
    {
        c.rgb = normalize(input.Tangent.rgb)*0.5+0.5;
    }
    else if (RenderMode == 3) //colours
    {
        c.rgb = input.Colour0.rgb;
        if (RenderModeIndex == 2) c.rgb = input.Colour1.rgb;
    }
    else if (RenderMode == 4) //texcoords
    {
        c.rgb = float3(input.Texcoord0, 0);
        if (RenderModeIndex == 2) c.rgb = float3(input.Texcoord1, 0);
        if (RenderModeIndex == 3) c.rgb = float3(input.Texcoord2, 0);
    }


    float3 spec = 0;
    float diffuseScale = 1;
    float3 environmentSpec = 0;

    if (RenderMode == 0)
    {

        MaterialSpecular material;
        float normalAlpha;
        SampleBasicMaterial(input, texc0, norm, material, normalAlpha);
        float3 hairColour = ApplyHairMaterial(input, texc0, material);
        if (HairFlags.x != 0) c.rgb = sqrt(max(c.rgb * c.rgb + hairColour, 0));
        float3 viewDir = LightingDirection(-input.CamRelPos);
        float specularLight = MaterialSpecularLight(material, norm, materialLights.LightDir, viewDir);
        spec = materialLights.LightDirColour.rgb * specularLight;
        float3 reflected = reflect(-viewDir, norm);
        float reflectionAmount = MaterialReflectionAmount(material, norm, viewDir);
        environmentSpec = AmbientEnvironment(reflected, ApplyEntityAmbient(input.Colour0).rg, materialLights)
            * reflectionAmount
            * MaterialReflectionNormalization(material);
        diffuseScale = 1.0 - reflectionAmount;
        if (SpecOnly == 1)
        {
            c.a *= (EnableSpecMap == 0) ? normalAlpha : saturate(specularLight);
        }

    }


    if (RenderMode == 0) c.rgb = MaterialDiffuseColour(c.rgb);
    if (RenderMode == 0) c.rgb += WeaponSecondarySpecular(input, texc0, norm, materialLights.LightDir.xyz);
    float4 fc = c;

    c.rgb = FullLighting(c.rgb * diffuseScale, spec, norm, ApplyEntityAmbient(input.Colour0), materialLights, EnableShadows, input.Shadows.x, input.LightShadow, parallaxSelfShadow);
    c.rgb += environmentSpec;


    if (IsEmissive==1)
    {
        c.rgb += fc.rgb * input.Colour0.b;
    }

    c.a = (AlphaMode == 3) ? 1.0 : saturate(c.a);
    if (IsDecal == 3) //normal_only: no gbuffer to write normals into, so approximate with the shading change the decal normal causes
    {
        float4 vc0 = ApplyEntityAmbient(input.Colour0);
        float3 decalLit = FullLighting(1, spec, norm, vc0, materialLights, EnableShadows, input.Shadows.x, input.LightShadow, parallaxSelfShadow);
        float3 baseLit = FullLighting(1, 0, normalize(input.Normal), vc0, materialLights, EnableShadows, input.Shadows.x, input.LightShadow, parallaxSelfShadow);
        float lum = dot(decalLit, float3(0.299, 0.587, 0.114));
        float baseLum = max(dot(baseLit, float3(0.299, 0.587, 0.114)), 0.001);
        float ratio = lum / baseLum;
        float a = c.a * input.Colour0.a;
        if (RenderMode != 0) a = 0;
        //blending black darkens the surface below by exactly the ratio, blending white approximates brightening
        c = (ratio < 1) ? float4(0, 0, 0, (1 - ratio) * a) : float4(1, 1, 1, saturate(ratio - 1) * a);
    }
    return c;
}
