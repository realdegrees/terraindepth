# Terrain Depth

Marks and tracks pressed into URP terrain: footprints, burrows and drags left as things move, and wheel ruts drawn
along splines with cracked lips, foot trails and a ground of their own. Everything is a decal or a map the terrain
reads, so nothing is baked into textures or the heightmap, and a track can be edited live.

It has four parts, each usable on its own:

- **Marks**: the shape a mark leaves (one or more looks, each a shade and an impression), the pooled service that lays
  marks as things happen (steps, burrows, slides) and fades them over their surface's life, and the surfaces that
  decide how deep a mark reads and how long it lasts.
- **Tracks**: wheel ruts drawn along splines into a paged top-down map of how far the ground sinks, how dark it is and
  which ground a rut shows, with cracked lips and foot trails walked along them.
- **Terrain shader**: URP's Terrain Lit with tile breakup, parallax depth that traces the track map, and decals read on
  the parallax floor; a component sets a terrain up with it in one click.
- **Mark generator** (editor): generates a mark's textures from a mesh's underside or a drawn outline: a boot's sole,
  the crumbly floor, the lip of pushed-up clumps and the cracks around it.

> **Status: in development (0.1).**

## Quick start

1. Check the [requirements](#requirements): the Decal renderer feature and a `Ground Marks` rendering layer on your
   terrain.
2. Import the **Demo** sample and drop *Terrain Depth Demo* into a scene with a directional light: a dirt road with
   wheel ruts and boot trails through a meadow.
3. On your own terrain: add a **Terrain Depth** component and press **Use Terrain Depth shader**; add an empty object
   with a **Track Mask** (give it a Mark Surface Map), and under it an object with a **Spline Container** and a
   **Track Path**. Draw the spline: the track follows as you drag the knots.

## Requirements

- Unity 6000.3 or later, URP 17.3 or later.
- Splines (`com.unity.splines`), pulled in as a dependency.
- The URP **Decal** renderer feature on your renderer, technique **DBuffer**.
- **Rendering layers** enabled, with a layer named `Ground Marks`. Marks land only on renderers in that layer, so a body
  standing on the ground never wears one: put your terrains (and any ground mesh that takes marks) in it.

## Install

Add to `Packages/manifest.json`:

```json
"com.realdegrees.terraindepth": "https://github.com/realdegrees/terraindepth.git?path=Packages/com.realdegrees.terraindepth#v0.1.1"
```

## Surfaces: what a mark lands on

A mark needs a surface: the decal material it is drawn with, how deep it reads and how long it lasts.

- **Without a surface system of your own:** create a **Mark Surface** per kind of ground (Create ▸ Terrain Depth ▸ Mark
  Surface) with a decal material made from URP's Decal Shader Graph, and a **Mark Surface Map** that names the surface
  of each terrain layer plus a fallback. On a terrain the most heavily painted layer decides the surface, and the
  share of the ground it makes up scales how deep the mark reads.
- **With a surface system of your own:** implement `IMarkSurface` on your surface type and `IMarkSurfaces` on whatever
  resolves a point to a surface, and hand that in (see below).

## Marks

A **Mark Shape** (Create ▸ Terrain Depth ▸ Mark Shape) holds one or more looks and the size of its texture in metres.
A look is:

- **shade**, linear (sRGB off): mid grey leaves the ground as it is, darker shades it, lighter lifts it; alpha is where
  it applies. Draw cracks and a crumbly floor darker, pushed-up clumps a shade lighter.
- **normal**: the impression, a tangent-space normal map.

A shape is drawn pointing up its texture; a mirrored mark (a left foot) flips it.

Lay marks through a `MarkService` on any object:

```csharp
var marks = gameObject.AddComponent<MarkService>();
marks.Initialize(() => Time.time, () => 0);   // the clock marks age on, and a version that clears them all when it changes

// a step: where, which way it points, mirrored for a left foot, on what, how much of the ground there it is
var surface = surfaceMap.Resolve(hit.collider, hit.point, out float share);
marks.Stamp(hit.point, hit.normal, transform.forward, left, surface, share, bootShape, footSize);

// a slide: a streak stretched from one point to the next
marks.Smear(from, to, hit.normal, surface, share, smearShape);
```

The service keeps a fixed ring of 2048 decals and reuses the oldest; marks fade over the second half of their life.
A mark can be flagged when it is laid and found again through `Flagged` (to stir up sand where a step landed under
water, say).

## Tracks

1. Add a **Track Mask** to an empty object. It owns the map every track under it is drawn into; the terrain reads one
   map at a time, so keep one Track Mask per scene and put every track under it. Assign its **Surface
   Map**, or hand surfaces in from code: `mask.Surfaces = mySurfaces;` (in the editor too, so marks show while you
   edit).
2. Add a child with a **Spline Container** and a **Track Path**, and draw the path with Unity's spline tool. The track
   redraws as you drag knots; only the pages it touches are redrawn.

A track's settings:

| Section | What it sets |
|---|---|
| Ruts | Gauge (distance between the ruts' centres), rut width and depth, a drawn profile and how long one repeat of it is, the lip pushed up beside each rut, and how far each rut wanders on its own (wobble and its length). |
| Centre | How deep the ground between the ruts is trodden down. |
| Breakup | How much a rut's edge wanders, how much its depth swells along it, and small bumps over the whole track. |
| Cracks | A crack Mark Shape laid in stretches along every rut edge, fading in across the lip: how many, their size, spacing, offset from the edge and depth. |
| Foot trails | The Mark Shapes walked along the track, how many trails walk along the spline and how many walk back, and ranges each trail draws from: offset across the track, foot size, stride, step width, depth and age (older trails are shallower and fainter). |
| Look | How much darker the rut floor and the centre are, a terrain layer the ruts show instead of the ground they cross (mud in a grass track) and how fully, and the fade at both ends. |

**Drawing a rut profile:** a texture where across is across the rut and up runs along the track and repeats, so its
top and bottom rows must match. White is untouched ground, black is the full depth; transparent counts as white.
Values are read raw, so 50% grey is half depth whatever the import settings; import it uncompressed, or compression
turns smooth walls into steps. Empty uses a rounded rut.

**Texel size** (on the mask, 2 cm by default) sets the finest detail the map keeps; every 2.56 m page that a track
reaches costs 130 × 130 × 8 bytes.

## Terrain shader

The track map gives real depth only to a terrain shader that traces it: ruts, prints and cracks sink into the ground
with walls you can see into and their own shadow, through the shader's parallax. Marks are drawn "pressed" as well: the
ground multiplies its colour by the remainder of the decal's coverage plus twice its colour, so mid grey leaves it as
it is, and the shader reads the decal at the point the parallax moved the ground to, so a print lies on the floor of
its own dip.

Add a **Terrain Depth** component to a terrain. It says which of three setups the terrain is in:

1. **Decals only.** The terrain's shader knows nothing of the package. Tracks and marks still draw as decals, without
   depth.
2. **The bundled shader.** Press **Use Terrain Depth shader**: the terrain gets a material on *Terrain Depth/Terrain
   Lit* (URP's Terrain Lit with everything below), made beside the scene with every setting your old material shares
   with it. **Restore** puts your old material back.
3. **Your own shader.** Declare the SubShader tag `"TerrainDepth" = "Tracks"` and trace the track map where your shader
   marches its height. The component then reports it as supported.

### The bundled shader

*Terrain Depth/Terrain Lit* is URP's Terrain Lit with these on top, each behind a material keyword:

| Keyword | What it does |
|---|---|
| `_TILEBREAK_HEX` | Hides tiling: three overlapping hex cells per pixel, each turned and shifted, blended by the layers' own height so a stone stays whole. |
| `_TILEBREAK_VARIANTS` | Cheaper tile breakup: a low-frequency noise picks between eight shifted, turned copies of the tile. |
| `_TERRAIN_MACRO` | The same layer at a larger scale mixed in by world noise, with a tint ramp, against repetition seen from afar. |
| `_TERRAIN_PARALLAX` | Real depth: a height march through every layer's height (and the track map), self-shadow toward the main light and cavity darkening. |

A layer's parallax depth, as a multiple of the material's Parallax Depth, is its diffuse remap max's alpha; its tile
breakup and cell rotation are its Smoothness and Metallic (a layer with a mask map reads those from the mask, so they
are free to carry this). Height blending runs inside every pass, so terrains with more than four layers blend by
height too.

**Colouring the ground your own way:** copy the shader file, include a file of your own between
`TerrainDepthLitInput.hlsl` and `TerrainDepthLitPasses.hlsl`, and in it define
`TERRAIN_DEPTH_GROUND_COLOR(albedo, positionWS)`. It runs on the mixed layer colour before the tracks lay their rut
surface and darken it.

### Your own shader

```hlsl
#include "Packages/com.realdegrees.terraindepth/Shaders/Tracks.hlsl"

float sink = TerrainTrackDepth(positionWS.xz);   // metres the ground sinks here (negative where pushed up)
half darker = TerrainTrackShade(positionWS.xz);  // 0 to 1
float2 slope = TerrainTrackSlope(positionWS.xz); // add to a tangent-space normal's xy (terrain tangents run along x and z)
float room = TerrainTrackHeadroom(positionWS.xz);// the deepest sink nearby: extend your march by this much
```

Read decals the pressed way with `Shaders/PressedDecal.hlsl` (`TerrainDepthApplyPressedDecal`).

**Shader Graph:** add a Custom Function node (Type File, Source `Shaders/ShaderGraph/TerrainTracksNode.hlsl`, Name
`TerrainTracks`) taking the world position and giving Sink, Shade, Slope and Headroom.

## Generating marks

A **Mark Recipe** (Create ▸ Terrain Depth ▸ Mark Recipe) generates a mark's textures and writes them into a Mark Shape.
Press **Generate** in its inspector.

- **Shape:** a mesh or prefab whose underside presses the ground, pointing along +Z (a boot, a foot, a hoof): seen from
  above, everything within the contact depth of its lowest point presses, the lower the deeper, so the tread comes from
  the geometry. **Side** keeps one half of a mesh that holds a pair of feet. Or a drawn outline, white where it presses.
- **The ground it breaks:** a crumbly floor, a lip pushed up and broken into clumps, and cracks running out from the
  edge (how many, how long, how wide), in as many looks as you like, each cracking differently.
- **Variants:** the mark with only its front or its back pressed, and the mark of a braking foot, deeper and cracked
  wider.

Prints are drawn as the right foot and mirrored for the left; **Mirror** turns a left foot's mesh into a right foot's
print.

## Tools

The repository's `tools/` folder holds the scripts the samples come from (Python with Pillow and numpy, seeded, so a
re-run reproduces the same pixels):

- `tools/marks/generate.py`: footprints (boot, bare foot, straw foot, each in several looks, whole or as front, heel
  and braking variants), drags, burrows and rut-edge cracks. `--out`, `--prefix`, `--looks`, `--whole`.
- `tools/tracks/generate.py`: rut profiles (round, tread, a wheel whose rim mark presses the strip wider once a turn).

## Samples

**Demo** (Package Manager ▸ Terrain Depth ▸ Samples): drop *Terrain Depth Demo* into a scene with a directional light.
A 40 m terrain on the bundled shader with a dirt road through a meadow:

- the road's ruts are pressed by a wheel with a mark on its rim (the notched profile), with cracked lips and three boot
  trails each way;
- a track over the meadow whose ruts show the dirt layer instead of the grass;
- the surfaces (a Mark Surface Map: the dirt takes marks fully, the meadow at half strength), the boot and crack Mark
  Shapes, and the three rut profiles.

Everything in it is generated: the marks and rut profiles by the tools above, the meadow and the cracked dirt by the
same generator that makes the grounds of the game this package came from. Your project needs the `Ground Marks` rendering layer and the Decal
renderer feature (see Requirements).

## License

MIT, see `LICENSE.md`.
