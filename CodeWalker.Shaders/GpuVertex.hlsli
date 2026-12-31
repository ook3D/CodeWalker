// Vertices of the draws whose commands the GPU writes. One pipeline takes all vertex types, so that the draws of a list need
// not be sorted by them. Each attribute has a buffer slot of its own, and the command points it at the right place in the
// buffer of the mesh. What a vertex does not have reads something else instead: the flags of the material say what counts.
// Attributes that come in two formats are declared once for each, and so converted as for the other shaders.

#define VERTEX_TRANSFORM 1
#define VERTEX_PACKED_NORMAL 2
#define VERTEX_HALF_TEXCOORD 4
#define VERTEX_HALF_TANGENT 8
#define VERTEX_COLOUR1 16
#define VERTEX_TEXCOORD1 32
#define VERTEX_TEXCOORD2 64
#define VERTEX_TANGENT 128

struct VS_INPUT
{
    float4 Position       : POSITION;
    float3 Normal         : NORMAL0;
    float3 PackedNormal   : NORMAL1;
    float4 Colour0        : COLOR0;
    float4 Colour1        : COLOR1;
    float2 Texcoord0      : TEXCOORD0;
    float2 Texcoord1      : TEXCOORD1;
    float2 Texcoord2      : TEXCOORD2;
    float2 HalfTexcoord0  : TEXCOORD8;
    float4 Tangent        : TANGENT0;
    float4 HalfTangent    : TANGENT1;
};

bool HasVertex(uint flag)
{
    return (VertexFlags & flag) != 0;
}

float3 GetNormal(VS_INPUT input)
{
    return HasVertex(VERTEX_PACKED_NORMAL) ? input.PackedNormal : input.Normal;
}

float2 GetTexcoord0(VS_INPUT input)
{
    return HasVertex(VERTEX_HALF_TEXCOORD) ? input.HalfTexcoord0 : input.Texcoord0;
}

float4 GetTangent(VS_INPUT input)
{
    return HasVertex(VERTEX_HALF_TANGENT) ? input.HalfTangent : input.Tangent;
}
