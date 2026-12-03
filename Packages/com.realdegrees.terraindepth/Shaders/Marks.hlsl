#ifndef TERRAIN_DEPTH_MARKS_INCLUDED
#define TERRAIN_DEPTH_MARKS_INCLUDED

// The live marks' dents (steps, burrows) and runtime ruts, published by MarkService as a square top-down map around
// the camera: red is how far the ground sinks there in metres, green how far it is pushed up, blue how much darker it
// is. Wherever a rut lies blue is at least a hair, and only there do the dents bend the normals: a stamped mark brings
// its normals through its decal. Beside the map, a coarse grid holds the deepest dent in and around each cell, which
// the parallax adds below the ground there so a dent has room to go down. Outside the map, or with nothing published,
// there is nothing.
TEXTURE2D(_TerrainMarkDepth);
TEXTURE2D(_TerrainMarkHeadroom);
float4 _TerrainMarkGrid;   // xy = world min (x, z) of the map, z = its size in metres, w = 1 / size
float4 _TerrainMarkParams; // x = headroom cells across, y = texel size in metres, w = 1 while published

#define TERRAIN_MARK_RUT_FLAG 0.002

// The deepest dent in reach of a point, in metres; 0 away from any mark.
float TerrainMarkHeadroom(float2 xz)
{
    if (_TerrainMarkParams.w < 0.5)
        return 0.0;
    float2 uv = (xz - _TerrainMarkGrid.xy) * _TerrainMarkGrid.w;
    if (any(uv < 0.0) || any(uv >= 1.0))
        return 0.0;
    return LOAD_TEXTURE2D_LOD(_TerrainMarkHeadroom, int2(uv * _TerrainMarkParams.x), 0).r;
}

// Sink, rise and darkening at a point. Read only where TerrainMarkHeadroom is above 0.
float3 TerrainMarkSample(float2 xz)
{
    float2 uv = (xz - _TerrainMarkGrid.xy) * _TerrainMarkGrid.w;
    return SAMPLE_TEXTURE2D_LOD(_TerrainMarkDepth, sampler_LinearClamp, uv, 0).rgb;
}

// How far the marks sink the ground at a point, in metres (negative where they push it up).
float TerrainMarkDepth(float2 xz)
{
    float3 dent = TerrainMarkSample(xz);
    return dent.r - dent.g;
}

// How much darker the ruts leave the ground at a point, 0 to 1.
half TerrainMarkShade(float2 xz)
{
    if (TerrainMarkHeadroom(xz) <= 0.0)
        return 0.0h;
    return (half)saturate(TerrainMarkSample(xz).b - TERRAIN_MARK_RUT_FLAG);
}

// The ruts' slope as a tangent-space normal offset (terrain tangent space runs along world x and z).
float2 TerrainMarkSlope(float2 xz)
{
    if (TerrainMarkHeadroom(xz) <= 0.0)
        return 0.0;
    float rut = saturate(TerrainMarkSample(xz).b / TERRAIN_MARK_RUT_FLAG * 2.0 - 1.0);
    if (rut <= 0.0)
        return 0.0;
    float e = _TerrainMarkParams.y;
    float dx = TerrainMarkDepth(xz + float2(e, 0)) - TerrainMarkDepth(xz - float2(e, 0));
    float dz = TerrainMarkDepth(xz + float2(0, e)) - TerrainMarkDepth(xz - float2(0, e));
    return float2(dx, dz) / (2.0 * e) * rut;
}

#endif
