#ifndef TERRAIN_TRACK_MASK_INCLUDED
#define TERRAIN_TRACK_MASK_INCLUDED

// Tracks pressed into the ground, published by TrackMask as square pages of a top-down map: per texel, how far the
// ground sinks there in metres (red, negative where it is pushed up), how much darker the pressed ground is (green), how
// fully it shows a rut surface (blue) and which one (alpha, a slot from 1; the layers are published beside the map).
// An index over the pages holds each page's slice (0 = none) and the deepest sink in it and around it. The terrain's
// parallax traces the ground lowered by the map, its normals bend with its slope and its colour darkens, so a track has
// real walls on any layer.
TEXTURE2D_ARRAY(_TerrainTrackPages);
TEXTURE2D(_TerrainTrackIndex);
float4 _TerrainTrackGrid;   // xy = world min (x, z) of the index, z = page size in metres, w = 1 / page size
float4 _TerrainTrackParams; // xy = index size in pages, z = texels across a page's inside, w = 1 while published

#define TERRAIN_TRACK_LAYERS 8
TEXTURE2D_ARRAY(_TerrainTrackLayerAlbedo);
TEXTURE2D_ARRAY(_TerrainTrackLayerNormal);
TEXTURE2D_ARRAY(_TerrainTrackLayerMask);
SAMPLER(sampler_TrilinearRepeat_Aniso4);
float4 _TerrainTrackLayerST[TERRAIN_TRACK_LAYERS];     // xy = 1 / tile size, zw = tile offset / tile size
float4 _TerrainTrackLayerTint[TERRAIN_TRACK_LAYERS];   // the layer's diffuse remap
float4 _TerrainTrackLayerParams[TERRAIN_TRACK_LAYERS]; // x = normal scale, y = parallax depth multiplier, z = has a mask map

// The page under a point: x = its slice + 1 (0 = no page), y = the deepest sink in and around it.
float2 TerrainTrackPage(float2 xz, out float2 local)
{
    float2 p = (xz - _TerrainTrackGrid.xy) * _TerrainTrackGrid.w;
    float2 cell = floor(p);
    local = p - cell;
    if (_TerrainTrackParams.w < 0.5 || any(cell < 0.0) || any(cell >= _TerrainTrackParams.xy))
        return 0.0;
    return LOAD_TEXTURE2D_LOD(_TerrainTrackIndex, int2(cell), 0).rg;
}

// Sink, darkening, surface share and surface slot at a point.
float4 TerrainTrackSample(float2 xz)
{
    float2 local;
    float2 page = TerrainTrackPage(xz, local);
    if (page.x < 0.5)
        return 0.0;
    // A page's slice has a one-texel border on every side, so filtering reads its neighbours' edge.
    float n = _TerrainTrackParams.z;
    float2 uv = (local * n + 1.0) / (n + 2.0);
    return SAMPLE_TEXTURE2D_ARRAY_LOD(_TerrainTrackPages, sampler_LinearClamp, uv, page.x - 1.0, 0);
}

// The rut surface layer of a sample (0-based), -1 where it shows none.
int TerrainTrackLayer(float4 track)
{
    return track.b > 0.001 ? (int)round(track.a) - 1 : -1;
}

float2 TerrainTrackLayerUV(float2 xz, int layer)
{
    return xz * _TerrainTrackLayerST[layer].xy + _TerrainTrackLayerST[layer].zw;
}

// A rut surface's height at a point, in metres (its mask's height times the layer's parallax depth).
float TerrainTrackLayerHeight(float2 xz, int layer, float parallaxDepth)
{
    if (_TerrainTrackLayerParams[layer].z < 0.5)
        return 0.5 * parallaxDepth * _TerrainTrackLayerParams[layer].y;
    float h = SAMPLE_TEXTURE2D_ARRAY_LOD(_TerrainTrackLayerMask, sampler_TrilinearRepeat_Aniso4, TerrainTrackLayerUV(xz, layer), layer, 0).b;
    return h * parallaxDepth * _TerrainTrackLayerParams[layer].y;
}

// A rut surface's colour and tangent-space normal at a point; dx and dy are the point's world xz derivatives.
void TerrainTrackLayerSurface(float2 xz, float2 dx, float2 dy, int layer, out half3 albedo, out half3 normalTS)
{
    float2 uv = TerrainTrackLayerUV(xz, layer);
    float2 scale = _TerrainTrackLayerST[layer].xy;
    albedo = (half3)(SAMPLE_TEXTURE2D_ARRAY_GRAD(_TerrainTrackLayerAlbedo, sampler_TrilinearRepeat_Aniso4, uv, layer, dx * scale, dy * scale).rgb
        * _TerrainTrackLayerTint[layer].rgb);
    half4 packed = (half4)SAMPLE_TEXTURE2D_ARRAY_GRAD(_TerrainTrackLayerNormal, sampler_TrilinearRepeat_Aniso4, uv, layer, dx * scale, dy * scale);
    normalTS = UnpackNormalScale(packed, (half)_TerrainTrackLayerParams[layer].x);
}

// How far the ground sinks at a point, in metres.
float TerrainTrackDepth(float2 xz)
{
    return TerrainTrackSample(xz).r;
}

// How much darker the pressed ground is at a point, 0 to 1.
half TerrainTrackShade(float2 xz)
{
    return (half)TerrainTrackSample(xz).g;
}

// The deepest sink in reach of a point, which the parallax adds below the ground there so a track has room to go down.
// Away from tracks it is 0, and the parallax keeps its own range and its step size.
float TerrainTrackHeadroom(float2 xz)
{
    float2 local;
    return max(TerrainTrackPage(xz, local).y, 0.0);
}

// The sunk ground's slope as a tangent-space normal offset (terrain tangent space runs along world x and z).
float2 TerrainTrackSlope(float2 xz)
{
    float2 local;
    float2 page = TerrainTrackPage(xz, local);
    if (page.x < 0.5 && page.y <= 0.0)
        return 0.0;
    float e = _TerrainTrackGrid.z / max(_TerrainTrackParams.z, 1.0);
    float dx = TerrainTrackDepth(xz + float2(e, 0)) - TerrainTrackDepth(xz - float2(e, 0));
    float dz = TerrainTrackDepth(xz + float2(0, e)) - TerrainTrackDepth(xz - float2(0, e));
    return float2(dx, dz) / (2.0 * e);
}

#endif
