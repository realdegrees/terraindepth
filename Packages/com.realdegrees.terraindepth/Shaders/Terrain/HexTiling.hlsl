#ifndef TERRAIN_DEPTH_HEX_TILING_INCLUDED
#define TERRAIN_DEPTH_HEX_TILING_INCLUDED

// Hex-tiling (Mikkelsen, Practical Real-Time Hex-Tiling): three overlapping hex cells per pixel, each sampling the tile
// with its own offset and rotation, blended by weights the caller sharpens (ideally with the texture's own height so a
// stone stays a whole stone). Breakup 0 puts all three cells on the original tile, so the result is the plain texture.

float2 TerrainDepthRotate(float2 v, float2 cs)
{
    return float2(cs.x * v.x - cs.y * v.y, cs.y * v.x + cs.x * v.y);
}

float2 TerrainDepthHash2(float2 p)
{
    float2 r = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)));
    return frac(sin(r) * 43758.5453);
}

// uv: each cell's sample position; cs: its rotation as (cos, sin), to turn derivatives and normals; w: base weights.
void TerrainDepthHexCells(float2 st, float cellsPerTile, float rotation, float breakup, out float2 uv[3], out float2 cs[3], out float3 w)
{
    const float sqrt3x2 = 3.46410162;
    float2 g = st * cellsPerTile * sqrt3x2;
    float2 skewed = float2(g.x, -0.57735027 * g.x + 1.15470054 * g.y);
    float2 baseCell = floor(skewed);
    float3 f = float3(frac(skewed), 0);
    f.z = 1.0 - f.x - f.y;
    float s = step(0.0, -f.z);
    float s2 = 2.0 * s - 1.0;
    w = float3(-f.z * s2, s - f.y * s2, s - f.x * s2);
    float2 cell[3] = { baseCell + float2(s, s), baseCell + float2(s, 1.0 - s), baseCell + float2(1.0 - s, s) };

    [unroll]
    for (int k = 0; k < 3; k++)
    {
        float2 v = cell[k];
        float angle = abs(v.x * v.y) + abs(v.x + v.y) + PI;
        angle = fmod(angle, TWO_PI);
        angle = angle > PI ? angle - TWO_PI : angle;
        angle *= rotation * breakup;
        cs[k] = float2(cos(angle), sin(angle));
        float2 centre = float2(v.x + 0.5 * v.y, 0.8660254 * v.y) / (sqrt3x2 * cellsPerTile);
        uv[k] = TerrainDepthRotate(st - centre, cs[k]) + centre + TerrainDepthHash2(v) * breakup;
    }
}

#endif
