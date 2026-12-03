# terraindepth

Marks and tracks pressed into URP terrain, as a Unity package: footprints, burrows and drags left as things move, and
wheel ruts drawn along splines with cracked lips, foot trails and a ground of their own, given real depth by the
terrain's parallax.

![A dirt road with wheel ruts through a meadow](docs/images/road.png)

| | |
|---|---|
| ![Ruts up close, with boot prints between them](docs/images/ruts.png) | ![Boot trails walking both ways, seen from above](docs/images/trails.png) |
| Ruts sink into the ground with walls and shadow, pressed by a wheel with a mark on its rim; boot prints between them. | Trails walk along and back, each a different age: crisp and deep, or faint and washed out. |
| ![A track over grass whose ruts show the dirt](docs/images/meadow.png) | ![The demo terrain from above](docs/images/wide.png) |
| A rut can show another ground than the one it crosses: dirt in a track over grass. | The demo: a 40 m terrain, everything in it generated. |

## What's in it

- **Marks:** a pooled decal service for marks left as things happen (steps, burrows, slides), fading over their
  surface's life, and the surfaces that decide how deep a mark reads and how long it lasts.
- **Tracks:** wheel ruts along splines, drawn into a paged map the terrain sinks by, with drawn rut profiles, wobble,
  breakup, cracked lips, foot trails both ways and a rut surface; edited live.
- **Terrain shader:** URP Terrain Lit with tile breakup, parallax depth that traces the track map, and decals read on
  the parallax floor; one click on a terrain to set it up, or one function for your own shader.
- **Mark generator** (editor): generates a mark from a mesh's underside or a drawn outline.

Setup, every setting and the API are in the [package README](Packages/com.realdegrees.terraindepth/README.md). To build
ground textures to go with it (fewer leaves, more pebbles, parts of your own), see
[Rescatter](https://github.com/realdegrees/rescatter).

## Install

Add to `Packages/manifest.json` (needs Unity 6000.3 and URP 17.3 or later):

```json
"com.realdegrees.terraindepth": "https://github.com/realdegrees/terraindepth.git?path=Packages/com.realdegrees.terraindepth#v0.1.0"
```

Then import the **Demo** sample from the Package Manager and drop *Terrain Depth Demo* into a scene.

`tools/` holds the Python scripts the demo's marks and rut profiles come from.

## License

MIT, see [LICENSE](LICENSE).
