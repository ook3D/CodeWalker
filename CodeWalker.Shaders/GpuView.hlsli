// The test of RenderLodManager.EntityInFrustum, with the operations in the same order, so that both come to the same
// result. Planes and FrustumPosition have to be declared before this is included.

bool IsInFrustum(float3 centre, float3 e)
{
    precise float3 c = centre - FrustumPosition;
    bool result = true;
    [unroll]
    for (uint i = 0; i < 5; i++)
    {
        float3 pn = Planes[i].xyz;
        precise float d = ((c.x * pn.x) + (c.y * pn.y)) + (c.z * pn.z);
        precise float r = ((e.x * abs(pn.x)) + (e.y * abs(pn.y))) + (e.z * abs(pn.z));
        precise float s = d + r;
        if (s < 0)
        {
            result = false;
        }
    }
    return result;
}
