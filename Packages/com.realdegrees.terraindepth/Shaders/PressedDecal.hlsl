#ifndef TERRAIN_DEPTH_PRESSED_DECAL_INCLUDED
#define TERRAIN_DEPTH_PRESSED_DECAL_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"

// Decals on the terrain are pressed into it rather than painted over it: a decal's
// colour is a shade the ground's own colour is multiplied by, mid grey leaving it as it is, darker shading it and
// lighter lifting it, so a foot mark shades sand, mud or a grassy layer in its own hue with a lit rim and a shaded floor, and its
// normal bends the light as the impression would. The DBuffer holds the decal's colour premultiplied by its coverage
// and one minus that coverage, so the multiplier is the remainder plus twice the colour: 1 where nothing landed, twice
// the shade where a decal fully covers.
void TerrainDepthApplyPressedDecal(float4 positionCS, inout half3 albedo, inout half3 normalWS)
{
#if defined(_DBUFFER)
    FETCH_DBUFFER(DBuffer, _DBufferTexture, int2(positionCS.xy));
    DecalSurfaceData decal;
    DECODE_FROM_DBUFFER(DBuffer, decal);
    albedo *= decal.baseColor.w + decal.baseColor.rgb * 2.0;
    #if defined(_DBUFFER_MRT2) || defined(_DBUFFER_MRT3)
    if (decal.normalWS.w < 1.0)
        normalWS = SafeNormalize(normalWS * decal.normalWS.w + decal.normalWS.xyz);
    #endif
#endif
}

#endif
