// The box around all casters, as six numbers that can be compared without a sign: the minimum and the maximum.

uint GetSortable(float value)
{
    uint bits = asuint(value);
    return (bits & 0x80000000) ? ~bits : (bits | 0x80000000);
}

float GetValue(uint sortable)
{
    return asfloat((sortable & 0x80000000) ? (sortable & 0x7FFFFFFF) : ~sortable);
}
