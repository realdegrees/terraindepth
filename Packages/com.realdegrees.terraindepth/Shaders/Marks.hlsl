#ifndef TERRAIN_DEPTH_MARKS_INCLUDED
#define TERRAIN_DEPTH_MARKS_INCLUDED

// The live marks' dents (steps, burrows), published by MarkService as a square top-down map around the camera: red is
// how far the ground sinks there in metres, green how far it is pushed up. Beside it, a coarse grid holds the deepest
// dent in and around each cell, which the parallax adds below the ground there so a dent has room to go down. Outside
// the map, or with nothing published, there is no dent.
TEXTURE2D(_TerrainMarkDepth);
TEXTURE2D(_TerrainMarkHeadroom);
float4 _TerrainMarkGrid;   // xy = world min (x, z) of the map, z = its size in metres, w = 1 / size
float4 _TerrainMarkParams; // x = headroom cells across, w = 1 while published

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

// How far the marks sink the ground at a point, in metres (negative where they push it up).
float TerrainMarkDepth(float2 xz)
{
    float2 uv = (xz - _TerrainMarkGrid.xy) * _TerrainMarkGrid.w;
    float2 dent = SAMPLE_TEXTURE2D_LOD(_TerrainMarkDepth, sampler_LinearClamp, uv, 0).rg;
    return dent.r - dent.g;
}

#endif
