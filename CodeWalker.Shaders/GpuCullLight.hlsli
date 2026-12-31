// as in LodLightsVS.hlsl
struct LODLight
{
    float3 Position;
    uint Colour;
    float3 Direction;
    uint TimeAndStateFlags;
    float4 TangentX;
    float4 TangentY;
    float Falloff;
    float FalloffExponent;
    float InnerAngle;
    float OuterAngleOrCapExt; // half of its length
};
