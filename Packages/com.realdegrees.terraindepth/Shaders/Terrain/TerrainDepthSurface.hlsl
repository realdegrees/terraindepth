#ifndef TERRAIN_DEPTH_TERRAIN_SURFACE_INCLUDED
#define TERRAIN_DEPTH_TERRAIN_SURFACE_INCLUDED

// The terrain surface with its tiling broken up, a second scale over it and the layers' height drawn as depth. Included
// by TerrainLitPasses.hlsl after its own mixers, and only where one of the keywords below is on; everything else takes
// URP's own path untouched.
//
//   _TILEBREAK_HEX       three overlapping hex cells per pixel, each with its own offset and rotation, blended by
//                        weights sharpened with the layer's height (Mikkelsen, Practical Real-Time Hex-Tiling).
//   _TILEBREAK_VARIANTS  a low-frequency noise picks between eight shifted and turned copies of the tile and blends the
//                        two nearest (Quilez, Texture Repetition, technique 3).
//   _TERRAIN_MACRO       the same layer at a larger, non-integer scale, mixed in by world noise, with a tint ramp.
//   _TERRAIN_PARALLAX    a height march along the view ray, self-shadow toward the main light and cavity darkening.
//
// Every map of a layer (albedo, normal, mask) and the march read the same per-pixel taps, so they stay in register.

#if defined(_TILEBREAK_HEX)
    #define TERRAIN_DEPTH_TAPS 3
#elif defined(_TILEBREAK_VARIANTS)
    #define TERRAIN_DEPTH_TAPS 2
#else
    #define TERRAIN_DEPTH_TAPS 1
#endif

#include "Packages/com.realdegrees.terraindepth/Shaders/Terrain/HexTiling.hlsl"
#include "Packages/com.realdegrees.terraindepth/Shaders/Tracks.hlsl"

// Smooth value noise for the macro variation's blend.
float TerrainDepthGroundHash(float2 p)
{
    p = frac(p * float2(233.34, 851.73));
    p += dot(p, p + 23.45);
    return frac(p.x * p.y);
}

float TerrainDepthGroundNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(TerrainDepthGroundHash(i), TerrainDepthGroundHash(i + float2(1, 0)), f.x),
                lerp(TerrainDepthGroundHash(i + float2(0, 1)), TerrainDepthGroundHash(i + float2(1, 1)), f.x), f.y);
}

#define TERRAIN_DEPTH_LIVE_WEIGHT 0.004h

struct TerrainDepthTaps
{
    float2 uv[3];
    float2 cs[3];   // the tap's rotation as (cos, sin)
    float w[3];     // blend weight
    float2 dx[3];
    float2 dy[3];
};

// rotation: 0 keeps the tile upright, 1 turns it freely. breakup: 0 leaves the tile exactly as authored (all taps on it).
TerrainDepthTaps TerrainDepthMakeTaps(float2 st, float rotation, float breakup)
{
    TerrainDepthTaps t = (TerrainDepthTaps)0;
    float2 dx = ddx(st);
    float2 dy = ddy(st);

#if defined(_TILEBREAK_HEX)
    float2 uv[3];
    float2 cs[3];
    float3 w;
    TerrainDepthHexCells(st, _TileBreakScale, rotation, breakup, uv, cs, w);
    [unroll]
    for (int k = 0; k < 3; k++)
    {
        t.uv[k] = uv[k];
        t.cs[k] = cs[k];
        t.w[k] = w[k];
        t.dx[k] = TerrainDepthRotate(dx, cs[k]);
        t.dy[k] = TerrainDepthRotate(dy, cs[k]);
    }
#elif defined(_TILEBREAK_VARIANTS)
    float index = TerrainDepthGroundNoise(st * _TileBreakScale * 0.35) * 8.0;
    float i = floor(index);
    float b = smoothstep(0.25, 0.75, index - i);

    [unroll]
    for (int k = 0; k < 2; k++)
    {
        float variant = i + k;
        float2 offset = TerrainDepthHash2(float2(variant, variant * 1.7 + 3.1)) * breakup;
        float angle = floor(frac(variant * 0.618034) * 4.0) * HALF_PI * rotation * breakup;
        float2 cs = float2(cos(angle), sin(angle));
        t.uv[k] = TerrainDepthRotate(st, cs) + offset;
        t.cs[k] = cs;
        t.w[k] = k == 0 ? 1.0 - b : b;
        t.dx[k] = TerrainDepthRotate(dx, cs);
        t.dy[k] = TerrainDepthRotate(dy, cs);
    }
#else
    t.uv[0] = st;
    t.cs[0] = float2(1, 0);
    t.w[0] = 1.0;
    t.dx[0] = dx;
    t.dy[0] = dy;
#endif
    return t;
}

void TerrainDepthShiftTaps(inout TerrainDepthTaps t, float2 shift)
{
    [unroll]
    for (int k = 0; k < TERRAIN_DEPTH_TAPS; k++)
        t.uv[k] += TerrainDepthRotate(shift, t.cs[k]);
}

#define TERRAIN_DEPTH_TAP(tex, t, k) SAMPLE_TEXTURE2D_GRAD(tex, sampler_Splat0, t.uv[k], t.dx[k], t.dy[k])
#define TERRAIN_DEPTH_MASK_TAP(tex, t, k) SAMPLE_TEXTURE2D_GRAD(tex, sampler_Mask0, t.uv[k], t.dx[k], t.dy[k])
#define TERRAIN_DEPTH_NORMAL_TAP(tex, t, k) SAMPLE_TEXTURE2D_GRAD(tex, sampler_Normal0, t.uv[k], t.dx[k], t.dy[k])

// A pixel's final tap weights, by height blending: each tap scores its height (scaled by the height contrast) plus its
// cell weight, and only taps within a thin band of the best score contribute. A stone shows where its own cell is about
// the leading one and the switch to the dirt beside it is sharp, so it neither fades through the dirt nor turns up from
// a cell that barely reaches the pixel. A higher sharpness makes the band thinner. The march, the masks and the colour
// all use these weights, so the height that is traced is the surface that is drawn.
float3 TerrainDepthTapWeights(TerrainDepthTaps t, float3 heights)
{
    if (TERRAIN_DEPTH_TAPS == 1) return float3(1.0, 0.0, 0.0);
    float3 w = float3(t.w[0], t.w[1], TERRAIN_DEPTH_TAPS > 2 ? t.w[2] : 0.0);
    w /= max(w.x + w.y + w.z, 1e-5);
    float3 score = heights * _TileBreakHeightContrast + w;
    if (TERRAIN_DEPTH_TAPS < 3) score.z = -1e4;
    float best = max(max(score.x, score.y), score.z);
    float band = 0.4 / max(_TileBreakSharpness, 0.5);
    float3 share = max(score - best + band, 0.0);
    return share / max(share.x + share.y + share.z, 1e-5);
}

// One layer's height (mask blue, remapped) under its taps' final weights, for the march.
#define TERRAIN_DEPTH_LAYER_HEIGHT(i, t, result)                                                                            \
    {                                                                                                              \
        float3 tapH = 0;                                                                                           \
        [unroll] for (int k = 0; k < TERRAIN_DEPTH_TAPS; k++)                                                               \
            tapH[k] = TERRAIN_DEPTH_MASK_TAP(_Mask##i, t, k).b;                                                             \
        float3 tapW = TerrainDepthTapWeights(t, tapH);                                                                     \
        half layerH = (half)dot(tapW, tapH);                                                                       \
        result = lerp(0.5h, layerH, _LayerHasMask##i) * _MaskMapRemapScale##i.b + _MaskMapRemapOffset##i.b;        \
    }

// Each layer's parallax depth as a multiple of _ParallaxDepth, carried in its diffuse remap alpha (TerrainLayer
// diffuseRemapMax.w): that alpha only scales smoothness on a layer without a mask map, so a layer that uses it needs one.
half4 TerrainDepthLayerDepths()
{
    return max(half4(_DiffuseRemapScale0.w, _DiffuseRemapScale1.w, _DiffuseRemapScale2.w, _DiffuseRemapScale3.w), 0.01h);
}

// The pass's deepest layer sets the march depth; the others' heights are scaled down against it, so each layer is traced
// at its own depth.
half TerrainDepthPassDepthScale()
{
    half4 d = TerrainDepthLayerDepths();
    return max(max(d.x, d.y), max(d.z, d.w));
}

#if defined(_MASKMAP)
half TerrainDepthPassHeight(TerrainDepthTaps t0, TerrainDepthTaps t1, TerrainDepthTaps t2, TerrainDepthTaps t3, half4 splat)
{
    half h0 = 0.5h, h1 = 0.5h, h2 = 0.5h, h3 = 0.5h;
    UNITY_BRANCH if (splat.x > TERRAIN_DEPTH_LIVE_WEIGHT) TERRAIN_DEPTH_LAYER_HEIGHT(0, t0, h0)
    UNITY_BRANCH if (splat.y > TERRAIN_DEPTH_LIVE_WEIGHT) TERRAIN_DEPTH_LAYER_HEIGHT(1, t1, h1)
    UNITY_BRANCH if (splat.z > TERRAIN_DEPTH_LIVE_WEIGHT) TERRAIN_DEPTH_LAYER_HEIGHT(2, t2, h2)
    UNITY_BRANCH if (splat.w > TERRAIN_DEPTH_LIVE_WEIGHT) TERRAIN_DEPTH_LAYER_HEIGHT(3, t3, h3)
    half4 depths = TerrainDepthLayerDepths() / TerrainDepthPassDepthScale();
    return dot(splat, half4(h0, h1, h2, h3) * depths) / max(dot(splat, 1.0h), 1e-4h);
}

// A height in the march's range: the layers' height over the pass depth, lowered by the tracks (in metres) at that
// point. The range is the pass depth plus the deepest track below it, so ground away from any track sits at the same
// depth below the top as without tracks and shifts exactly as before.
// range: x = the pass depth, y = the headroom the tracks add below it, both in metres and fixed for the pixel's march.
float TerrainDepthWithTracks(float layerHeight, float2 xz, float2 range)
{
    float4 track = TerrainTrackSample(xz);
    float ground = layerHeight * range.x;
    int layer = TerrainTrackLayer(track);
    if (layer >= 0)
        ground = lerp(ground, TerrainTrackLayerHeight(xz, layer, _ParallaxDepth), track.b);
    float surface = ground - track.r;
    return saturate((surface + range.y) / (range.x + range.y));
}

// The pass's height with every layer's taps shifted by one control-UV offset, at the world point that offset reaches.
half TerrainDepthHeightAt(TerrainDepthTaps t0, TerrainDepthTaps t1, TerrainDepthTaps t2, TerrainDepthTaps t3, half4 splat, float2 shift, float2 xz,
    float2 uvPerMetre, float2 range)
{
    TerrainDepthShiftTaps(t0, shift * _Splat0_ST.xy);
    TerrainDepthShiftTaps(t1, shift * _Splat1_ST.xy);
    TerrainDepthShiftTaps(t2, shift * _Splat2_ST.xy);
    TerrainDepthShiftTaps(t3, shift * _Splat3_ST.xy);
    return (half)TerrainDepthWithTracks(TerrainDepthPassHeight(t0, t1, t2, t3, splat), xz + shift / max(uvPerMetre, 1e-6), range);
}
#endif

// Mask taps under the final tap weights, which the colour and normal then reuse.
#define TERRAIN_DEPTH_LAYER_MASK(i, t, mask)                                                                                \
    {                                                                                                              \
        half4 m[3]; m[0] = 0.5h; m[1] = 0.5h; m[2] = 0.5h;                                                         \
        float3 tapH = 0;                                                                                           \
        [unroll] for (int k = 0; k < TERRAIN_DEPTH_TAPS; k++)                                                               \
        {                                                                                                          \
            m[k] = lerp(0.5h, TERRAIN_DEPTH_MASK_TAP(_Mask##i, t, k), _LayerHasMask##i);                                    \
            tapH[k] = m[k].b;                                                                                      \
        }                                                                                                          \
        float3 tapW = TerrainDepthTapWeights(t, tapH);                                                                     \
        mask = 0;                                                                                                  \
        [unroll] for (int k2 = 0; k2 < TERRAIN_DEPTH_TAPS; k2++)                                                            \
        {                                                                                                          \
            t.w[k2] = tapW[k2];                                                                                    \
            mask += (half)tapW[k2] * m[k2];                                                                        \
        }                                                                                                          \
        mask = mask * _MaskMapRemapScale##i + _MaskMapRemapOffset##i;                                              \
    }

#define TERRAIN_DEPTH_LAYER_WEIGHTS_NOMASK(t)                                                                               \
    {                                                                                                              \
        float3 tapW = TerrainDepthTapWeights(t, float3(0.5, 0.5, 0.5));                                                    \
        [unroll] for (int k2 = 0; k2 < TERRAIN_DEPTH_TAPS; k2++)                                                            \
            t.w[k2] = tapW[k2];                                                                                    \
    }

#define TERRAIN_DEPTH_LAYER_ALBEDO(i, t, st, xz, albedo)                                                                    \
    {                                                                                                              \
        albedo = 0;                                                                                                \
        [unroll] for (int k = 0; k < TERRAIN_DEPTH_TAPS; k++)                                                               \
            albedo += t.w[k] * TERRAIN_DEPTH_TAP(_Splat##i, t, k);                                                          \
        TerrainDepthApplyMacro(albedo, SAMPLE_TEXTURE2D(_Splat##i, sampler_Splat0, TerrainDepthMacroUV(st)), xz);                  \
        albedo.rgb *= _DiffuseRemapScale##i.rgb;                                                                   \
    }

#define TERRAIN_DEPTH_LAYER_NORMAL(i, t, normal)                                                                            \
    {                                                                                                              \
        normal = 0;                                                                                                \
        [unroll] for (int k = 0; k < TERRAIN_DEPTH_TAPS; k++)                                                               \
        {                                                                                                          \
            half3 n = UnpackNormalScale(TERRAIN_DEPTH_NORMAL_TAP(_Normal##i, t, k), _NormalScale##i);                       \
            n.xy = TerrainDepthRotate(n.xy, float2(t.cs[k].x, -t.cs[k].y));                                                \
            normal += t.w[k] * n;                                                                                  \
        }                                                                                                          \
    }

float2 TerrainDepthMacroUV(float2 st)
{
    return TerrainDepthRotate(st * _MacroScale, float2(0.8, 0.6)) + 0.37;
}

void TerrainDepthApplyMacro(inout half4 albedo, half4 macro, float2 xz)
{
#if defined(_TERRAIN_MACRO)
    float n = TerrainDepthGroundNoise(xz / max(_MacroNoiseSize, 0.1)) * 0.65 + TerrainDepthGroundNoise(xz / max(_MacroNoiseSize, 0.1) * 2.3 + 11.7) * 0.35;
    half mixAmount = smoothstep(0.3, 0.7, n) * _MacroStrength;
    albedo.rgb = lerp(albedo.rgb, macro.rgb, mixAmount);
    float tintNoise = TerrainDepthGroundNoise(xz / max(_MacroNoiseSize * 1.7, 0.1) + 5.3);
    albedo.rgb *= lerp(_MacroTintLow.rgb, _MacroTintHigh.rgb, smoothstep(0.2, 0.8, tintNoise));
#endif
}

// Control-UV per metre along x and z, exact for the terrain's planar mapping.
float2 TerrainDepthControlUVPerMetre(float2 uv, float2 xz)
{
    float2 dux = ddx(uv), duy = ddy(uv);
    float2 dpx = ddx(xz), dpy = ddy(xz);
    float ax = (dux.x * dpx.x + duy.x * dpy.x) / max(dpx.x * dpx.x + dpy.x * dpy.x, 1e-10);
    float az = (dux.y * dpx.y + duy.y * dpy.y) / max(dpx.y * dpx.y + dpy.y * dpy.y, 1e-10);
    return abs(float2(ax, az));
}

struct TerrainDepthTerrainInput
{
    float2 uvControl;
    float4 uvSplat01;
    float4 uvSplat23;
    float3 positionWS;
};

// Everything SplatmapMix and ComputeMasks produce, from the broken-up, parallax-shifted taps. The depth-normals pass
// calls it too, without colour, so the normals the screen-space effects read match the lit surface exactly.
void TerrainDepthTerrainSurface(TerrainDepthTerrainInput IN, bool withColor, inout half4 splatControl, out half4 masks[4], out half weight,
    out half4 mixedDiffuse, out half4 defaultSmoothness, inout half3 mixedNormal, out half selfShadow, out float2 trackXZ,
    out half4 trackSurface)
{
    float2 xz = IN.positionWS.xz;
    // A layer's breakup and cell rotation ride in its Smoothness and Metallic: the engine hands those to every splat
    // pass per layer, and a layer with a mask map takes its smoothness and metallic from the mask instead.
    TerrainDepthTaps t0 = TerrainDepthMakeTaps(IN.uvSplat01.xy, _Metallic0, _Smoothness0);
    TerrainDepthTaps t1 = TerrainDepthMakeTaps(IN.uvSplat01.zw, _Metallic1, _Smoothness1);
    TerrainDepthTaps t2 = TerrainDepthMakeTaps(IN.uvSplat23.xy, _Metallic2, _Smoothness2);
    TerrainDepthTaps t3 = TerrainDepthMakeTaps(IN.uvSplat23.zw, _Metallic3, _Smoothness3);
    mixedDiffuse = 0.0h;
    defaultSmoothness = 0.0h;
    selfShadow = 1.0h;
    // Where the tracks are read for colour and normal: the visible point, moved with the parallax.
    trackXZ = xz;

#if defined(_TERRAIN_PARALLAX) && defined(_MASKMAP)
    {
        float dist = distance(_WorldSpaceCameraPos, IN.positionWS);
        float fadeEnd = _TerrainBasemapDistance > 0.0 ? min(_ParallaxFadeEnd, _TerrainBasemapDistance) : _ParallaxFadeEnd;
        float fade = saturate((fadeEnd - dist) / max(fadeEnd - _ParallaxFadeStart, 0.01));
        UNITY_BRANCH if (fade > 0.0 && dot(splatControl, 1.0h) > TERRAIN_DEPTH_LIVE_WEIGHT)
        {
            float2 uvPerMetre = TerrainDepthControlUVPerMetre(IN.uvControl, xz);
            // Depth eases out toward edge-on views, where any parallax shows its slices.
            float3 v = GetWorldSpaceNormalizeViewDir(IN.positionWS);
            float2 range = float2(_ParallaxDepth * TerrainDepthPassDepthScale(), TerrainTrackHeadroom(xz));
            float depth = (range.x + range.y) * fade * saturate(v.y * 2.5);
            float2 fullShift = -v.xz / max(v.y, 0.2) * depth * uvPerMetre;

            float stepGrowth = (range.x + range.y) / max(range.x, 1e-4);
            int steps = clamp((int)(lerp(_ParallaxSteps * 2.0, _ParallaxSteps * 0.5, saturate(v.y)) * stepGrowth), 4, 64);
            float stepSize = 1.0 / steps;
            float rayHeight = 1.0;
            float2 shift = 0;
            int taken = 0;

            [loop]
            for (int i = 0; i <= 64; i++)
            {
                if (TerrainDepthHeightAt(t0, t1, t2, t3, splatControl, shift, xz, uvPerMetre, range) >= rayHeight || i >= steps)
                    break;
                rayHeight -= stepSize;
                shift += fullShift * stepSize;
                taken++;
            }

            // Bisect between the last step above the surface and the first below it.
            float hitHeight = rayHeight;
            if (taken > 0)
            {
                float2 above = shift - fullShift * stepSize, below = shift;
                float aboveRay = rayHeight + stepSize, belowRay = rayHeight;
                [unroll]
                for (int b = 0; b < 8; b++)
                {
                    float2 mid = (above + below) * 0.5;
                    float midRay = (aboveRay + belowRay) * 0.5;
                    if (TerrainDepthHeightAt(t0, t1, t2, t3, splatControl, mid, xz, uvPerMetre, range) >= midRay) { below = mid; belowRay = midRay; }
                    else { above = mid; aboveRay = midRay; }
                }
                shift = below;
                hitHeight = belowRay;
            }

            TerrainDepthShiftTaps(t0, shift * _Splat0_ST.xy);
            TerrainDepthShiftTaps(t1, shift * _Splat1_ST.xy);
            TerrainDepthShiftTaps(t2, shift * _Splat2_ST.xy);
            TerrainDepthShiftTaps(t3, shift * _Splat3_ST.xy);
            trackXZ = xz + shift / max(uvPerMetre, 1e-6);

            Light mainLight = GetMainLight();
            float3 l = mainLight.direction;
            UNITY_BRANCH if (withColor && l.y > 0.05 && _SelfShadowStrength > 0.0)
            {
                float2 towardLight = l.xz / max(l.y, 0.2) * depth * uvPerMetre;
                float occlusion = 0.0;
                const int shadowSteps = 6;
                [loop]
                for (int j = 1; j <= shadowSteps; j++)
                {
                    float rise = (1.0 - hitHeight) * j / shadowSteps;
                    float2 at = towardLight * rise;
                    TerrainDepthTaps s0 = t0; TerrainDepthTaps s1 = t1; TerrainDepthTaps s2 = t2; TerrainDepthTaps s3 = t3;
                    TerrainDepthShiftTaps(s0, at * _Splat0_ST.xy);
                    TerrainDepthShiftTaps(s1, at * _Splat1_ST.xy);
                    TerrainDepthShiftTaps(s2, at * _Splat2_ST.xy);
                    TerrainDepthShiftTaps(s3, at * _Splat3_ST.xy);
                    float h = TerrainDepthWithTracks(TerrainDepthPassHeight(s0, s1, s2, s3, splatControl), trackXZ + at / max(uvPerMetre, 1e-6),
                        range);
                    occlusion = max(occlusion, (h - (hitHeight + rise)) * (1.0 - (float)(j - 1) / shadowSteps));
                }
                selfShadow = (half)(1.0 - saturate(occlusion * 8.0) * _SelfShadowStrength * fade);
            }
        }
    }
#endif

#if defined(_MASKMAP)
    TERRAIN_DEPTH_LAYER_MASK(0, t0, masks[0])
    TERRAIN_DEPTH_LAYER_MASK(1, t1, masks[1])
    TERRAIN_DEPTH_LAYER_MASK(2, t2, masks[2])
    TERRAIN_DEPTH_LAYER_MASK(3, t3, masks[3])
#else
    TERRAIN_DEPTH_LAYER_WEIGHTS_NOMASK(t0)
    TERRAIN_DEPTH_LAYER_WEIGHTS_NOMASK(t1)
    TERRAIN_DEPTH_LAYER_WEIGHTS_NOMASK(t2)
    TERRAIN_DEPTH_LAYER_WEIGHTS_NOMASK(t3)
    masks[0] = 0.5h * _MaskMapRemapScale0 + _MaskMapRemapOffset0;
    masks[1] = 0.5h * _MaskMapRemapScale1 + _MaskMapRemapOffset1;
    masks[2] = 0.5h * _MaskMapRemapScale2 + _MaskMapRemapOffset2;
    masks[3] = 0.5h * _MaskMapRemapScale3 + _MaskMapRemapOffset3;
#endif

#ifdef _TERRAIN_BLEND_HEIGHT
    {
        half passWeight = dot(splatControl, 1.0h);
        if (passWeight > 0.0h)
        {
            half4 normalized = splatControl / passWeight;
            HeightBasedSplatModify(normalized, masks);
            splatControl = normalized * passWeight;
        }
    }
#endif

    half4 albedo[4];
    albedo[0] = 0; albedo[1] = 0; albedo[2] = 0; albedo[3] = 0;
    if (withColor)
    {
        TERRAIN_DEPTH_LAYER_ALBEDO(0, t0, IN.uvSplat01.xy, xz, albedo[0])
        TERRAIN_DEPTH_LAYER_ALBEDO(1, t1, IN.uvSplat01.zw, xz, albedo[1])
        TERRAIN_DEPTH_LAYER_ALBEDO(2, t2, IN.uvSplat23.xy, xz, albedo[2])
        TERRAIN_DEPTH_LAYER_ALBEDO(3, t3, IN.uvSplat23.zw, xz, albedo[3])

        defaultSmoothness = half4(albedo[0].a, albedo[1].a, albedo[2].a, albedo[3].a);
        defaultSmoothness *= half4(_Smoothness0, _Smoothness1, _Smoothness2, _Smoothness3);
    }

    weight = dot(splatControl, 1.0h);
#ifdef TERRAIN_SPLAT_ADDPASS
    clip(weight <= 0.005h ? -1.0h : 1.0h);
#endif
    splatControl /= (weight + HALF_MIN);

    mixedDiffuse = 0.0h;
    mixedDiffuse += half4(albedo[0].rgb * splatControl.r, albedo[0].a);
    mixedDiffuse += half4(albedo[1].rgb * splatControl.g, albedo[1].a);
    mixedDiffuse += half4(albedo[2].rgb * splatControl.b, albedo[2].a);
    mixedDiffuse += half4(albedo[3].rgb * splatControl.a, albedo[3].a);

#if defined(_NORMALMAP)
    half3 n0, n1, n2, n3;
    TERRAIN_DEPTH_LAYER_NORMAL(0, t0, n0)
    TERRAIN_DEPTH_LAYER_NORMAL(1, t1, n1)
    TERRAIN_DEPTH_LAYER_NORMAL(2, t2, n2)
    TERRAIN_DEPTH_LAYER_NORMAL(3, t3, n3)
    half3 nrm = n0 * splatControl.r + n1 * splatControl.g + n2 * splatControl.b + n3 * splatControl.a;
    nrm.z += 1e-3h;
    mixedNormal = normalize(nrm);
#endif
    // The tracks' slope bends the normal the way the sunk ground faces, over whatever the layers' normals say.
    // A rut surface takes over the colour (applied by the pass, after the ground takes the grass colour) and the normals.
    trackSurface = 0.0h;
    {
        float2 dx = ddx(xz), dy = ddy(xz);
        float4 track = TerrainTrackSample(trackXZ);
        int layer = TerrainTrackLayer(track);
        if (layer >= 0)
        {
            half3 layerAlbedo, layerNormal;
            TerrainTrackLayerSurface(trackXZ, dx, dy, layer, layerAlbedo, layerNormal);
            mixedNormal = normalize(lerp(mixedNormal, layerNormal, (half)track.b));
            trackSurface = half4(layerAlbedo, (half)track.b);
        }
    }
    float2 trackSlope = TerrainTrackSlope(trackXZ);
    mixedNormal = normalize(half3(mixedNormal.xy + (half2)trackSlope, mixedNormal.z));
}

// Crevices darken in direct light too: the mask's occlusion and the self-shadow, on the albedo, which every path
// (forward and deferred) lights the same way.
half3 TerrainDepthTerrainCavity(half3 albedo, half occlusion, half selfShadow)
{
#if defined(_TERRAIN_PARALLAX)
    return albedo * lerp(1.0h, occlusion * selfShadow, _CavityStrength);
#else
    return albedo;
#endif
}

#endif
