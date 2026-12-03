"""Generates mark decal textures for Terrain Depth: each mark's shade and its impression. A boot, a bare foot and a
straw foot in four looks that crack the ground around them differently, each look whole, as its front and heel halves
and pressed by a braking foot; five rough streaks a sliding foot or body drags; three looks of a burrow; and four
stretches of the cracked lip beside a wheel rut.

    python tools/marks/generate.py [--out DIR] [--prefix NAME] [--looks N] [--whole] [boot] [bare] [straw] [smear]
                                   [burrow] [rut]

With no names it writes them all. --out is where the textures go (the package's demo sample by default), --looks how
many looks of each to draw, --whole skips a print's front, heel and braking variants. The package's sample is
`--looks 2 --whole boot rut`.

Pillow and numpy, seeded, so a re-run reproduces the same pixels. Each print is a right foot seen from above, toe at
the top, big toe on the left; the left foot is the same print mirrored by its projector. The ground takes a decal by
multiplying its own colour by twice the decal's (the package's pressed-decal shader include), so the colour here is a neutral shade around
mid grey: darker on the sole's crumbly floor, in its lug grooves and in the cracks, never black. Alpha covers the
print, its cracks and the broken ground around it. The normal map is the impression (OpenGL convention, as Unity reads
it): firm walls down into the print, a boot's shallow tread lugs, clumps of ground pushed up around it and the cracks
running out from its edge. Shade and impression are drawn at CONTRAST times what pale sand needs, and each surface's
mark strength scales them back (sand's to about half), so dark and busy ground can take a print that reads.
"""
import argparse
import random
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "Packages/com.realdegrees.terraindepth/Samples~/Demo/Marks/Textures"
# A print's front, heel and braking variants are drawn too unless only the whole print is asked for.
WHOLE = False
# Every file is named {PREFIX}_{Mark}{look}_{Albedo|Normal}.png.
PREFIX = "Mark"

# A print is drawn W x H and laid on a canvas PAD wider on every side, room for the cracks and clumps around it. A
# braking foot's cracks run farther, so its canvas is BRAKE_PAD wider.
W, H = 128, 256
PAD = 112
BRAKE_PAD = 176
LOOKS = 4
SEED = 7
CONTRAST = 2.0
# The darkest shade a mark takes, so a crack at full strength never turns the ground black.
SHADE_FLOOR = 0.12


def noise(size, cell, seed):
    """Seeded value noise in 0..1: random bytes on a coarse grid, smoothed up to `size`."""
    w, h = size
    rng = random.Random(seed)
    sw, sh = max(round(w / cell), 2), max(round(h / cell), 2)
    grid = Image.frombytes("L", (sw, sh), bytes(rng.getrandbits(8) for _ in range(sw * sh)))
    return np.asarray(grid.resize((w, h), Image.BICUBIC), dtype=np.float32) / 255.0


def sole():
    """The boot's outline, 1 inside: a broad forefoot leaning to the big toe, a narrow waist, a round heel."""
    img = Image.new("L", (W, H), 0)
    d = ImageDraw.Draw(img)
    d.ellipse((14, 14, 112, 132), fill=255)   # forefoot
    d.ellipse((10, 22, 70, 92), fill=255)     # big toe side
    d.polygon([(30, 110), (100, 104), (88, 176), (40, 176)], fill=255)  # waist
    d.ellipse((30, 158, 98, 242), fill=255)   # heel
    return np.asarray(img.filter(ImageFilter.GaussianBlur(2.5)), dtype=np.float32) / 255.0


def lugs():
    """Tread: chevron lugs across the forefoot, bars across the heel, 1 on a lug, 0 in a groove."""
    img = Image.new("L", (W, H), 0)
    d = ImageDraw.Draw(img)
    for y in range(22, 136, 14):
        d.line([(8, y + 6), (64, y), (120, y + 6)], fill=255, width=7)
    for y in range(166, 242, 13):
        d.line([(24, y), (104, y)], fill=255, width=7)
    return np.asarray(img.filter(ImageFilter.GaussianBlur(1.2)), dtype=np.float32) / 255.0


def blur(field, radius):
    img = Image.fromarray((np.clip(field, 0, 1) * 255).astype(np.uint8))
    return np.asarray(img.filter(ImageFilter.GaussianBlur(radius)), dtype=np.float32) / 255.0


def bare_foot():
    """A bare right foot's outline, 1 where it presses: a round heel, the outer edge carrying through to the ball while
    the arch lifts clear on the inner (left) side, the ball, and five toes apart from it, the big toe on the left."""
    img = Image.new("L", (W, H), 0)
    d = ImageDraw.Draw(img)
    d.ellipse((36, 170, 96, 246), fill=255)    # heel
    d.polygon([(70, 196), (96, 196), (104, 120), (80, 108)], fill=255)  # outer edge
    d.ellipse((22, 82, 112, 140), fill=255)    # ball
    d.ellipse((60, 110, 104, 150), fill=255)   # outer ball into the edge
    # The arch: lifted off the ground on the inner side.
    d.ellipse((14, 128, 66, 206), fill=0)
    toes = [(22, 36, 46, 70), (52, 46, 66, 66), (67, 52, 79, 70), (81, 60, 92, 76), (94, 70, 104, 84)]
    for box in toes:
        d.ellipse(box, fill=255)
    return np.asarray(img.filter(ImageFilter.GaussianBlur(2.0)), dtype=np.float32) / 255.0


def straw_foot():
    """The straw dummy's foot, 1 where it presses: three flat sacks one behind the other, toes, arch and heel, each a
    slightly rounded rectangle, with a gap between them where the ties pinch the sacks off the ground. Measured from
    the puppet's foot sacks on its rig (ankle to ball 13.8 cm), toe narrowest."""
    img = Image.new("L", (W, H), 0)
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((17, 12, 111, 81), radius=24, fill=255)   # toes
    d.rounded_rectangle((16, 93, 112, 154), radius=18, fill=255)  # arch
    d.rounded_rectangle((14, 163, 114, 245), radius=26, fill=255)  # heel
    return np.asarray(img.filter(ImageFilter.GaussianBlur(2.0)), dtype=np.float32) / 255.0


def straw_outline():
    """The straw foot's outer outline, its three sacks with the gaps between them filled."""
    img = Image.new("L", (W, H), 0)
    ImageDraw.Draw(img).rounded_rectangle((14, 12, 114, 245), radius=24, fill=255)
    return np.asarray(img.filter(ImageFilter.GaussianBlur(2.0)), dtype=np.float32) / 255.0


def write_print(name, inside, tread, weight, seed, keep, brake=False, outline=None):
    """Writes one look of a print, its shade ({PREFIX}{name}_Albedo) and impression ({PREFIX}{name}_Normal), on the
    padded canvas. keep is how much of the print stays at each texel (a partial step's half, faded out toward the
    middle). The floor is crumbly rather than smooth, the ground just outside is pushed up in broken clumps, and cracks
    run out from the edge where the ground gave: all seeded per look, so each look cracks differently. A braking foot
    presses deeper and breaks the ground wider: a broader band of bigger clumps and more, longer, wider cracks. A print
    in several pieces gives its outer `outline`, so cracks run out from around the whole print and not between them."""
    size = (inside.shape[1], inside.shape[0])
    grain = noise(size, 6, seed)
    blotch = noise(size, 28, seed + 1)
    crumb = noise(size, 7, seed + 2)

    # Firm walls a couple of pixels wide, the floor uneven where the ground crumbled under the sole.
    floor = blur(inside, 2.5) * weight * (0.85 + 0.25 * blotch) * (0.92 + 0.16 * crumb) * keep * (1.4 if brake else 1.0)
    depth = floor * (0.72 + 0.28 * (1.0 - tread))
    groove = (1.0 - tread) * inside * keep

    # The band of ground just outside the edge, pushed up: a low lip broken along its length, and clumps on it.
    band = np.clip(blur(inside, 11.0 if brake else 7.0) - inside, 0, 1)
    band /= max(float(band.max()), 1e-6)
    lip = band * (0.4 + 0.6 * noise(size, 9, seed + 3)) * keep
    clumps = smoothstep(0.45 if brake else 0.55, 0.72 if brake else 0.78, noise(size, 5, seed + 4)) * band * keep
    edge = inside if outline is None else outline
    cracks = crack_lines(edge, np.random.default_rng(seed + 5), brake) * (1.0 - edge) * keep

    height = lip * (0.18 if brake else 0.12) + clumps * (0.38 if brake else 0.28) - depth - cracks * (1.3 if brake else 1.0)
    # Shade around mid grey (neutral), stored linear (the importer has sRGB off), so 128 is exactly neutral: the floor,
    # grooves and cracks a shade darker, never dark: the impression does the rest. The clumps barely lighter.
    shade = np.clip(0.5 - 0.06 * depth - 0.025 * groove - 0.22 * cracks + 0.015 * clumps + 0.015 * (grain - 0.5), 0, 1)
    alpha = np.clip(blur(inside, 2.5) * (0.85 + 0.25 * grain) * keep + cracks * 0.9 + clumps * 0.35 + lip * 0.2, 0, 1)
    save(name, shade, alpha, height, 14.0)


def crack_lines(inside, rng, brake=False):
    """Hairline cracks running out from a print's edge, 1 in a crack: each starts on the edge, heads outward and
    wanders, thinning out toward its end, and some fork. A braking foot's are more, longer, wider and fork more."""
    scale = 2
    ch, cw = inside.shape
    img = Image.new("L", (cw * scale, ch * scale), 0)
    d = ImageDraw.Draw(img)
    soft = blur(inside, 6.0)
    gy, gx = np.gradient(soft)
    rows, cols = np.nonzero((inside > 0.35) & (inside < 0.65))

    def crack(x, y, angle, out, length, strength, width):
        step = 3.0
        for i in range(int(length / step)):
            # Wanders, but keeps heading away from the print.
            angle += rng.normal(0.0, 0.25) + 0.12 * np.angle(np.exp(1j * (out - angle)))
            nx, ny = x + np.cos(angle) * step, y + np.sin(angle) * step
            progress = i * step / length
            fade = strength * (1.0 - 0.6 * progress)
            thick = max(2, int(round(width * scale * (1.0 - 0.6 * progress))))
            d.line([(x * scale, y * scale), (nx * scale, ny * scale)], fill=int(255 * fade), width=thick)
            x, y = nx, ny
        return x, y, angle

    count = rng.integers(11, 16) if brake else rng.integers(6, 10)
    for _ in range(int(count)):
        k = int(rng.integers(0, len(rows)))
        y, x = float(rows[k]), float(cols[k])
        out = float(np.arctan2(-gy[rows[k], cols[k]], -gx[rows[k], cols[k]]))
        length = rng.uniform(100.0, 165.0) if brake else rng.uniform(60.0, 120.0)
        strength = rng.uniform(0.85, 1.0) if brake else rng.uniform(0.7, 1.0)
        width = rng.uniform(11.0, 16.0) if brake else rng.uniform(7.0, 11.0)
        mx, my, ma = crack(x, y, out + rng.normal(0.0, 0.3), out, length * 0.5, strength, width)
        crack(mx, my, ma, out, length * 0.5, strength * 0.7, width * 0.6)
        for _ in range(int(rng.integers(1, 4) if brake else rng.integers(0, 3))):
            crack(mx, my, ma + rng.choice([-1, 1]) * rng.uniform(0.5, 1.0), out, length * rng.uniform(0.25, 0.5),
                  strength * 0.6, width * 0.5)
    small = img.resize((cw, ch), Image.LANCZOS).filter(ImageFilter.GaussianBlur(1.0))
    return np.asarray(small, dtype=np.float32) / 255.0


def save(name, shade, alpha, height, strength):
    shade = np.clip(0.5 + CONTRAST * (shade - 0.5), SHADE_FLOOR, 1)
    strength *= CONTRAST
    grey = (shade * 255).astype(np.uint8)
    Image.fromarray(np.dstack([grey, grey, grey, (alpha * 255).astype(np.uint8)]), "RGBA").save(OUT / f"{PREFIX}{name}_Albedo.png")
    # Impression normal from the height field. Image rows run down, texture v runs up.
    gy, gx = np.gradient(height.astype(np.float64))
    nx, ny, nz = -gx * strength, gy * strength, np.ones_like(gx)
    length = np.sqrt(nx * nx + ny * ny + nz * nz)
    normal = np.dstack([nx / length, ny / length, nz / length]) * 0.5 + 0.5
    Image.fromarray((normal * 255).astype(np.uint8), "RGB").save(OUT / f"{PREFIX}{name}_Normal.png")


def pad(field, by=PAD):
    return np.pad(field, ((by, by), (by, by)))


def write_prints(name, inside, tread, weight, seed, front=(0.42, 0.6), heel=(0.55, 0.72), outline=None):
    """Every look of a print, each whole, as its front half (ball and toes) and its heel half, each half fading out
    toward the middle over the share of its length `front` and `heel` give, and pressed by a braking foot on its own
    wider canvas."""
    padded = pad(inside), pad(tread), pad(weight)
    ch, cw = padded[0].shape
    ys = ((np.arange(ch, dtype=np.float32) - PAD) / H)[:, None] * np.ones((1, cw), np.float32)
    braking = pad(inside, BRAKE_PAD), pad(tread, BRAKE_PAD), pad(weight, BRAKE_PAD)
    edge = None if outline is None else pad(outline)
    brake_edge = None if outline is None else pad(outline, BRAKE_PAD)
    for look in range(1, LOOKS + 1):
        at = seed + 1000 * look
        write_print(f"{name}{look}", *padded, at, np.ones_like(padded[0]), outline=edge)
        if WHOLE:
            continue
        write_print(f"{name}_Front{look}", *padded, at, 1.0 - smoothstep(*front, ys), outline=edge)
        write_print(f"{name}_Heel{look}", *padded, at, smoothstep(*heel, ys), outline=edge)
        write_print(f"{name}_Brake{look}", *braking, at + 300, np.ones_like(braking[0]), brake=True, outline=brake_edge)


def smoothstep(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def write_smear(index, seed):
    """One streak a sliding foot or body drags, rough rather than clean: a scrape that wanders and swells and pinches,
    with ragged edges, gaps where the foot lifted, broken scratches along it and clumps of ground pushed aside. It fades
    out toward both ends on a squared-sine window, so streaks laid at half their length from each other join up."""
    w, h = 64, 256
    rng = np.random.default_rng(seed)
    xs = np.linspace(-1, 1, w, dtype=np.float32)[None, :]
    vs = np.linspace(0, 1, h, dtype=np.float32)[:, None]
    wobble = noise((w, h), 40, seed)[:, :1] - 0.5
    centre = 0.18 * np.sin(2 * np.pi * (vs * rng.uniform(0.6, 1.4) + rng.uniform(0, 1))) + 0.35 * wobble
    swell = 0.55 + 0.45 * noise((w, h), 32, seed + 1)[:, :1]
    across = np.clip(1.0 - ((xs - centre) / (0.75 * swell)) ** 2, 0, 1)
    ragged = noise((w, h), 5, seed + 2)
    across = across * smoothstep(0.25, 0.6, across + 0.35 * (ragged - 0.5))

    # Gaps where the foot lifted: more in some streaks than others.
    gaps = smoothstep(rng.uniform(0.25, 0.45), rng.uniform(0.55, 0.7), noise((w, h), rng.integers(10, 22), seed + 3))

    # Scratches: a few narrow grooves along the streak, each wandering a little and breaking off.
    scratch = np.zeros((h, w), np.float32)
    for k in range(int(rng.integers(3, 7))):
        x0 = rng.uniform(-0.55, 0.55)
        path = centre + x0 * swell + 0.06 * (noise((w, h), 18, seed + 10 + k)[:, :1] - 0.5)
        line = np.exp(-((xs - path) / rng.uniform(0.03, 0.07)) ** 2)
        broken = smoothstep(0.35, 0.6, noise((w, h), rng.integers(12, 30), seed + 20 + k)[:, :1])
        scratch = np.maximum(scratch, line * broken * rng.uniform(0.5, 1.0))
    scratch *= across

    # Clumps of ground pushed aside at the edges.
    clumps = smoothstep(0.62, 0.8, noise((w, h), 7, seed + 4)) * np.clip(1.0 - np.abs(across - 0.25) * 4.0, 0, 1)

    window = np.sin(np.pi * vs) ** 2
    body = across * gaps * (0.45 + 0.55 * noise((w, h), 9, seed + 5))
    depth = (body + scratch * 0.8) * window
    height = clumps * 0.25 * window - depth
    shade = np.clip(0.5 - 0.13 * depth - 0.05 * scratch * window + 0.015 * clumps * window, 0, 1)
    alpha = np.clip((body * 1.2 + scratch * 0.9 + clumps * 0.3) * window, 0, 1)
    save(f"_Smear{index}", shade, alpha, height, 16.0)


def write_burrow(look, seed):
    """One look of the burrow a crab digs itself into: a ragged pit, its floor crumbling and darker the deeper it goes
    but never black, the sand it threw out heaped in clumps on one side and scattered thinner all round, and short
    scratches where its legs dug. Drawn on a square canvas, the pit about a third of it across."""
    n = 256
    rng = np.random.default_rng(seed)
    ys, xs = np.mgrid[0:n, 0:n].astype(np.float32)
    dx, dy = (xs - n / 2) / (n / 2), (ys - n / 2) / (n / 2)
    radius = np.sqrt(dx * dx + dy * dy)
    angle = np.arctan2(dy, dx)
    wobble = 1.0 + 0.12 * (noise((n, n), 24, seed) - 0.5) + 0.06 * np.sin(3 * angle + rng.uniform(0, 6.3))
    r = radius / wobble
    pit_r = 0.3
    pit = np.clip(1.0 - (r / pit_r) ** 2, 0, 1)
    rim = smoothstep(pit_r * 0.7, pit_r, r) * (1.0 - smoothstep(pit_r, pit_r * 1.5, r))

    # the spoil: thrown out to one side, heaped near the pit and thinning out away from it
    toward = rng.uniform(0, 2 * np.pi)
    side = 0.5 + 0.5 * np.cos(angle - toward)
    reach = np.clip(1.0 - (r - pit_r) / (0.62 - pit_r), 0, 1) * (r > pit_r * 0.85)
    lumps = smoothstep(0.5, 0.75, noise((n, n), 6, seed + 1))
    grains = smoothstep(0.6, 0.85, noise((n, n), 3, seed + 2))
    spoil = reach * (side ** 1.5 * (0.6 * lumps + 0.4) + 0.35 * grains * reach)

    scratches = np.zeros((n, n), np.float32)
    for _ in range(int(rng.integers(4, 8))):
        a = rng.uniform(0, 2 * np.pi)
        start = pit_r * rng.uniform(0.9, 1.1)
        length = rng.uniform(0.1, 0.22)
        width = rng.uniform(0.012, 0.025)
        along = (dx * np.cos(a) + dy * np.sin(a) - start) / length
        across = (-dx * np.sin(a) + dy * np.cos(a)) / width
        scratches = np.maximum(scratches, np.exp(-across ** 2) * np.clip(along, 0, 1) * (along < 1) * (1 - along))

    crumb = noise((n, n), 7, seed + 3)
    depth = pit * (0.8 + 0.4 * crumb)
    height = rim * 0.25 + spoil * 0.3 - depth * 1.2 - scratches * 0.5
    shade = np.clip(0.5 - 0.14 * depth - 0.05 * scratches + 0.02 * spoil + 0.015 * (crumb - 0.5), 0, 1)
    alpha = np.clip(smoothstep(pit_r * 1.25, pit_r * 0.9, r) * (0.9 + 0.1 * crumb) + spoil * 0.6 + scratches * 0.7, 0, 1)
    save(f"_Burrow{look}", shade, alpha, height, 14.0)


# A stretch of a rut's edge, drawn at the prints' scale (about 985 px a metre): RUT_W across, the rut's edge RUT_EDGE
# from the left, RUT_H along. Laid as overlapping decals along a track, so it fades out toward both ends.
RUT_W, RUT_H, RUT_EDGE = 352, 704, 56


def write_rut(look, seed):
    """One stretch of the ground beside a wheel rut, the rut to the left and the ground outward to the right: the lip
    pushed up in broken clumps along the edge and cracks running out from it, as around a print, fading in across the
    lip. Nothing is drawn in the rut itself; the track draws the rut."""
    rng = np.random.default_rng(seed)
    size = (RUT_W, RUT_H)
    xs = np.arange(RUT_W, dtype=np.float32)[None, :]
    ys = np.linspace(0, 1, RUT_H, dtype=np.float32)[:, None]
    wander = (noise((1, RUT_H), 40, seed + 9)[:, :1].T.reshape(RUT_H, 1) - 0.5) * 14.0
    inside = np.clip((RUT_EDGE + wander - xs) / 3.0 + 0.5, 0, 1)
    keep = smoothstep(0.0, 0.18, ys) * (1.0 - smoothstep(0.82, 1.0, ys)) * np.ones((RUT_H, RUT_W), np.float32)
    grain = noise(size, 6, seed)

    band = np.clip(blur(inside, 9.0) - inside, 0, 1)
    band /= max(float(band.max()), 1e-6)
    lip = band * (0.4 + 0.6 * noise(size, 9, seed + 3)) * keep
    clumps = smoothstep(0.5, 0.76, noise(size, 5, seed + 4)) * band * keep
    # The cracks fade in across the lip, from nothing at the rut's edge to full a few centimetres out.
    lip_fade = smoothstep(0.0, 1.0, (xs - (RUT_EDGE + wander)) / 45.0)
    cracks = crack_lines(inside, rng, brake=rng.random() < 0.35) * (1.0 - inside) * keep * lip_fade

    height = lip * 0.14 + clumps * 0.32 - cracks * 1.15
    shade = np.clip(0.5 - 0.22 * cracks + 0.015 * clumps + 0.015 * (grain - 0.5), 0, 1)
    alpha = np.clip(cracks * 0.9 + clumps * 0.35 + lip * 0.2, 0, 1) * (1.0 - inside)
    save(f"_RutCrack{look}", shade, alpha, height, 14.0)


def main(only):
    """Writes every mark, or only the ones named on the command line (boot, bare, straw, smear, burrow, rut)."""
    OUT.mkdir(parents=True, exist_ok=True)
    ys = np.linspace(0, 1, H, dtype=np.float32)[:, None]

    def wanted(name):
        return not only or name in only

    # The boot, the default shoe print: the heel and the ball press deepest, the waist barely touches.
    if wanted("boot"):
        boot = sole()
        weight = (1.0 - 0.55 * np.exp(-((ys - 0.58) / 0.1) ** 2)) * np.ones((H, W), np.float32)
        write_prints("_Boot", boot, lugs() * boot, weight, SEED)

    # The bare foot: heel and ball deepest, the toes lighter, no tread.
    if wanted("bare"):
        bare = bare_foot()
        toes = np.clip((0.32 - ys) / 0.05, 0, 1)
        write_prints("_Bare", bare, np.ones_like(bare), (1.0 - 0.35 * toes) * np.ones((H, W), np.float32), SEED + 500)

    # The straw foot: flat, every sack pressing evenly. Its front is the toe sack alone and its heel the heel sack,
    # each cut off in the gap before the arch.
    if wanted("straw"):
        straw = straw_foot()
        write_prints("_Straw", straw, np.ones_like(straw), np.ones((H, W), np.float32), SEED + 900,
                     front=(0.32, 0.36), heel=(0.605, 0.635), outline=straw_outline())

    if wanted("smear"):
        for i in range(1, 6):
            write_smear(i, SEED + 100 * i)

    if wanted("burrow"):
        for i in range(1, 4):
            write_burrow(i, SEED + 700 + 10 * i)

    if wanted("rut"):
        for i in range(1, LOOKS + 1):
            write_rut(i, SEED + 1300 + 10 * i)
    print(f"wrote {OUT}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Generates mark decal textures.")
    parser.add_argument("--out", type=Path, default=OUT, help="folder the textures are written to")
    parser.add_argument("--looks", type=int, default=LOOKS, help="looks drawn of each mark")
    parser.add_argument("--whole", action="store_true", help="only whole prints, no front, heel or braking variants")
    parser.add_argument("--prefix", default=PREFIX, help="start of every file name")
    parser.add_argument("names", nargs="*", help="boot, bare, straw, smear, burrow, rut (all when none)")
    args = parser.parse_args()
    OUT, LOOKS, WHOLE, PREFIX = args.out.resolve(), args.looks, args.whole, args.prefix
    main(set(args.names))
