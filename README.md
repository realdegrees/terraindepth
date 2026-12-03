# Terrain Depth

Marks and tracks pressed into URP terrain, as a Unity package: footprints, burrows and drags left as things move, and
wheel ruts drawn along splines with cracked lips, foot trails and a ground of their own, given real depth by the terrain
shader's parallax. Everything is a decal or a map the terrain reads, so nothing is baked into textures or the heightmap,
and a track can be edited live.

![Shaping ruts: the spline moved in the scene, then rut depth, width, the distance between the ruts, the lip and the wobble](docs/images/ruts.gif)

![Foot trails along a track: trails each way, stride and age](docs/images/trails.gif)

![Footprints up close: foot size, print depth, toes out and how far prints stray](docs/images/footprints.gif)

![A track over grass whose ruts show the dirt](docs/images/meadow.png)

A rut can show another ground than the one it crosses: dirt in a track over grass.

## Requirements

- Unity 6000.3 or later, URP 17.3 or later.
- Splines (`com.unity.splines`), pulled in as a dependency.
- The URP **Decal** renderer feature on your renderer, technique **DBuffer**.
- **Rendering layers** enabled, with a layer named `Ground Marks`. Marks land only on renderers in that layer, so a body
  standing on the ground never wears one: put your terrains (and any ground mesh that takes marks) in it.

## Install

Add to `Packages/manifest.json`:

```json
"com.realdegrees.terraindepth": "https://github.com/realdegrees/terraindepth.git?path=Packages/com.realdegrees.terraindepth#v0.4.0"
```

## Setup

1. Check the [requirements](#requirements): the Decal renderer feature and a `Ground Marks` rendering layer on your
   terrain.
2. To see it working, import the **Demo** sample from the Package Manager and drop *Terrain Depth Demo* into a scene with
   a directional light: a dirt road with wheel ruts and boot trails through a meadow.
3. On your own terrain: add a **Terrain Depth** component and press **Use Terrain Depth shader**; add an empty object
   with a **Track Mask** (give it a Mark Surface Map), and under it an object with a **Spline Container** and a
   **Track Path**. Draw the spline: the track follows as you drag the knots.

## Surfaces: what a mark lands on

A mark needs a surface: the decal material it is drawn with, how deep it reads and how long it lasts.

- **Without a surface system of your own:** create a **Mark Surface** per kind of ground (Create ▸ Terrain Depth ▸ Mark
  Surface) with a decal material made from URP's Decal Shader Graph, and a **Mark Surface Map** that names the surface
  of each terrain layer plus a fallback. On a terrain the most heavily painted layer decides the surface, and the
  share of the ground it makes up scales how deep the mark reads.
- **With a surface system of your own:** implement `IMarkSurface` on your surface type and `IMarkSurfaces` on whatever
  resolves a point to a surface, and hand that in (see below).

## Marks

A **Mark Shape** (Create ▸ Terrain Depth ▸ Mark Shape) holds one or more looks, the size of its texture in metres and
how deep it presses (3 cm by default; 0 leaves it a decal only). A look is:

- **shade**, linear (sRGB off): mid grey leaves the ground as it is, darker shades it, lighter lifts it; alpha is where
  it applies. Draw cracks and a crumbly floor darker, pushed-up clumps a shade lighter.
- **normal**: the impression, a tangent-space normal map.

A shape is drawn pointing up its texture; a mirrored mark (a left foot) flips it.

Lay marks through a `MarkService` on any object:

```csharp
var marks = gameObject.AddComponent<MarkService>();
// the clock marks age on, a version that clears them all when it changes, and where dents are drawn around
marks.Initialize(() => Time.time, () => 0, () => camera.transform.position);

// a step: where, which way it points, mirrored for a left foot, on what, how much of the ground there it is
var surface = surfaceMap.Resolve(hit.collider, hit.point, out float share);
marks.Stamp(hit.point, hit.normal, transform.forward, left, surface, share, bootShape, footSize);

// a slide: a streak stretched from one point to the next
marks.Smear(from, to, hit.normal, surface, share, smearShape);
```

The service keeps a fixed ring of 2048 decals and reuses the oldest; marks fade over the second half of their life.
A mark can be flagged when it is laid and found again through `Flagged` (to stir up sand where a step landed under
water, say).

**Dents.** A stamped mark whose shape has a depth also presses into a terrain that shows depth: its shade sinks the
ground the way a track print's does (darker than mid grey sinks it, the darkest point to the shape's depth, lighter
pushes it up) and fades with the decal. The service draws every live mark's dent on the GPU into a square map centred
on the focus point, redrawn a few times a second and whenever the focus moves a cell, and publishes it beside the track
map. Its size is **Dent Resolution** × **Dent Texel** (2048 × 2 cm by default: about 20 m every way, 16 MB); beyond it,
marks are decals only. Streaks laid with `Smear` stay decals. **Dents** turns it off, and a service initialised without
a focus draws none.

![A cart's ruts and a walker's boot prints laid at runtime, then settling back to flat ground over their life](docs/images/expiring.gif)

**Ruts at runtime.** A wheel, a sled or anything dragged leaves a rut through `Roll`, called as it moves with the point
under it:

```csharp
// one key per wheel; the rut is laid in pieces behind it once it has moved far enough
marks.Roll(wheelId, hit.point, surface, share, rutShape);
marks.Lift(wheelId);   // the wheel left the ground: its next roll starts a new rut
```

A **Rut Shape** (Create ▸ Terrain Depth ▸ Rut Shape) sets the rut's width and depth, the lip pushed up beside it and how
far it reaches, how much darker its floor is, and its cross-section: rounded, or drawn like a track's profile (across
is across the rut, up runs along it and repeats; white untouched, black the full depth; import it with sRGB off). Ruts
are drawn into the dent map, so they have depth, darken the ground and bend its normals near the focus, fade like
marks over the surface's mark life (the service keeps the newest 4096 pieces), and draw no decal. A wheel that jumps
more than 2 m between calls starts a new rut. As a mark or rut ages its outline stays put and only its depth settles,
along with its colour, its lip and its darker floor, until the ground is flat again. Authored tracks that stay for good are Track Paths.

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

The track map and the marks' dents give real depth only to a terrain shader that traces them: ruts, prints, cracks and
stamped marks sink into the ground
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

*Terrain Depth/Terrain Lit* is URP's Terrain Lit with this on top, behind a material keyword:

| Keyword | What it does |
|---|---|
| `_TERRAIN_PARALLAX` | Real depth: a height march through every layer's height (and the track map), self-shadow toward the main light and cavity darkening. |

A layer's parallax depth, as a multiple of the material's Parallax Depth, is its diffuse remap max's alpha. Height
blending runs inside every pass, so terrains with more than four layers blend by height too.

**Tile breakup** lives in the Tilebreak package (`com.realdegrees.tilebreak`). A shader combines the two
by including `Tilebreak.hlsl` before `TerrainDepthLitInput.hlsl`: the surface code then reads every layer through
Tilebreak's taps and weights, so the parallax march, the masks, the colour and the normals stay in register. To get
Tilebreak's material properties into the same `UnityPerMaterial` buffer (which the SRP batcher needs), define
`TERRAIN_DEPTH_MATERIAL_PROPERTIES` as the list of declarations to add before including the input file:

```hlsl
#include "Packages/com.realdegrees.tilebreak/Shaders/Tilebreak.hlsl"
#define TERRAIN_DEPTH_MATERIAL_PROPERTIES TILEBREAK_MATERIAL_PROPERTIES
#include "Packages/com.realdegrees.terraindepth/Shaders/Terrain/TerrainDepthLitInput.hlsl"
#include "Packages/com.realdegrees.terraindepth/Shaders/Terrain/TerrainDepthLitPasses.hlsl"
```

Do this in every pass, with Tilebreak's keywords declared in the passes that read layers, so the buffer is the same in
all of them. Without Tilebreak the layers are read through one plain tap.

**Colouring the ground your own way:** copy the shader file, include a file of your own between
`TerrainDepthLitInput.hlsl` and `TerrainDepthLitPasses.hlsl`, and in it define
`TERRAIN_DEPTH_GROUND_COLOR(albedo, positionWS)`. It runs on the mixed layer colour before the tracks lay their rut
surface and darken it.

### Your own shader

```hlsl
#include "Packages/com.realdegrees.terraindepth/Shaders/Tracks.hlsl"
#include "Packages/com.realdegrees.terraindepth/Shaders/Marks.hlsl"

float sink = TerrainTrackDepth(positionWS.xz);   // metres the ground sinks here (negative where pushed up)
half darker = TerrainTrackShade(positionWS.xz);  // 0 to 1
float2 slope = TerrainTrackSlope(positionWS.xz); // add to a tangent-space normal's xy (terrain tangents run along x and z)
float room = TerrainTrackHeadroom(positionWS.xz);// the deepest sink nearby: extend your march by this much

float markRoom = TerrainMarkHeadroom(positionWS.xz);                        // the deepest dent nearby, 0 away from marks
float dent = markRoom > 0.0 ? TerrainMarkDepth(positionWS.xz) : 0.0;        // metres the marks sink the ground here
```

Read decals the pressed way with `Shaders/PressedDecal.hlsl` (`TerrainDepthApplyPressedDecal`).

**Shader Graph:** add a Custom Function node (Type File, Source `Shaders/ShaderGraph/TerrainTracksNode.hlsl`, Name
`TerrainTracks`) taking the world position and giving Sink, Shade, Slope and Headroom, the marks' dents included in Sink
and Headroom.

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

The repository's `tools/` folder holds Python scripts (Pillow and numpy, seeded, so a re-run reproduces the same
pixels) that generate marks and rut profiles:

- `tools/marks/generate.py`: footprints (boot, bare foot, straw foot, each in several looks, whole or as front, heel
  and braking variants), drags, burrows and rut-edge cracks. `--out`, `--prefix`, `--looks`, `--whole`.
- `tools/tracks/generate.py`: rut profiles (round, tread, a wheel whose rim mark presses the strip wider once a turn).

## Samples

**Demo** (Package Manager ▸ Terrain Depth ▸ Samples): drop *Terrain Depth Demo* into a scene with a directional light.
A 40 m terrain on the bundled shader with a dirt road through a meadow:

- the road's ruts on the default rut settings, with cracked lips and two boot trails each way;
- a track over the meadow whose ruts show the dirt layer instead of the grass;
- the surfaces (a Mark Surface Map: the dirt takes marks fully, the meadow at half strength), the boot and crack Mark
  Shapes, and three rut profiles to try.

Your project needs the `Ground Marks` rendering layer and the Decal renderer feature (see Requirements).

## License

MIT, see [LICENSE](LICENSE).
