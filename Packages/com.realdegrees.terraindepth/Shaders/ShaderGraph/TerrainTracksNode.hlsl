#ifndef TERRAIN_TRACKS_NODE_INCLUDED
#define TERRAIN_TRACKS_NODE_INCLUDED

// For a Shader Graph Custom Function node (Type: File, Name: TerrainTracks): the track map and the live marks' dents at a
// world position. Offset
// the ground's height by Sink before any height-based effect, darken the colour by Shade, add Slope to the
// tangent-space normal's xy (terrain tangents run along world x and z), and extend a parallax march by Headroom.
#include "Packages/com.realdegrees.terraindepth/Shaders/Tracks.hlsl"
#include "Packages/com.realdegrees.terraindepth/Shaders/Marks.hlsl"

void TerrainTracks_float(float3 PositionWS, out float Sink, out float Shade, out float2 Slope, out float Headroom)
{
    float markHeadroom = TerrainMarkHeadroom(PositionWS.xz);
    Sink = TerrainTrackDepth(PositionWS.xz) + (markHeadroom > 0.0 ? TerrainMarkDepth(PositionWS.xz) : 0.0);
    Shade = 1.0 - (1.0 - TerrainTrackShade(PositionWS.xz)) * (1.0 - TerrainMarkShade(PositionWS.xz));
    Slope = TerrainTrackSlope(PositionWS.xz) + TerrainMarkSlope(PositionWS.xz);
    Headroom = TerrainTrackHeadroom(PositionWS.xz) + markHeadroom;
}

void TerrainTracks_half(float3 PositionWS, out half Sink, out half Shade, out half2 Slope, out half Headroom)
{
    float sink, shade, headroom;
    float2 slope;
    TerrainTracks_float(PositionWS, sink, shade, slope, headroom);
    Sink = (half)sink;
    Shade = (half)shade;
    Slope = (half2)slope;
    Headroom = (half)headroom;
}

#endif
