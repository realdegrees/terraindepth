"""Sample rut profiles for Terrain Depth's tracks, drawn white on black (white = untouched ground, black = full depth).
A profile runs across the rut left to right and along the track bottom to top, repeating, so its top and bottom rows
match; a track's Profile Length sets how many metres one repeat covers.

    python tools/tracks/generate.py [--out DIR]

Round: the rounded rut a track uses with no profile, to draw over. Tread: a flat-bottomed rut with chevron cleats.
WheelNotch: a flat-bottomed strip pressed by a wheel with a mark on its rim, which presses the strip wider once a turn
(set Profile Length to the wheel's circumference, a few metres).
"""
import argparse
from pathlib import Path

import numpy as np
from PIL import Image

OUT = Path(__file__).resolve().parents[2] / "Packages/com.realdegrees.terraindepth/Samples~/Demo/Tracks/Textures"


def save(out, name, depth):
    img = (np.clip(1.0 - depth, 0.0, 1.0) * 255.0 + 0.5).astype(np.uint8)
    Image.fromarray(img, "L").convert("RGB").save(out / f"{name}.png")


def grid(w, h):
    x = (np.arange(w) + 0.5) / w
    y = (np.arange(h) + 0.5) / h
    return np.meshgrid(x, y[::-1])


def smoothstep(a, b, x):
    t = np.clip((x - a) / (b - a), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def round_profile():
    x, _ = grid(128, 64)
    u = x * 2.0 - 1.0
    return 1.0 - u * u


def tread_profile():
    x, y = grid(128, 256)
    u = x * 2.0 - 1.0
    base = smoothstep(0.0, 0.25, 1.0 - np.abs(u))
    phase = (y * 4.0 + np.abs(u) * 0.35) % 1.0
    cleat = np.clip(1.0 - np.abs(phase - 0.5) / 0.12, 0.0, 1.0)
    return base * (1.0 - 0.35 * cleat * (np.abs(u) < 0.85))


def wheel_notch_profile():
    # The strip is pressed to 70% of the rut's width; once a turn the rim's mark widens it to the full width for a short
    # stretch, with rounded corners, as a block pressed into the ground beside the band.
    x, y = grid(128, 1024)
    u = np.abs(x * 2.0 - 1.0)
    notch = smoothstep(0.42, 0.44, y) * (1.0 - smoothstep(0.56, 0.58, y))
    half = 0.7 + 0.25 * notch
    return smoothstep(0.0, 0.06, half - u)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Generates sample rut profiles.")
    parser.add_argument("--out", type=Path, default=OUT, help="folder the textures are written to")
    out = parser.parse_args().out.resolve()
    out.mkdir(parents=True, exist_ok=True)
    save(out, "TrackProfile_Round", round_profile())
    save(out, "TrackProfile_Tread", tread_profile())
    save(out, "TrackProfile_WheelNotch", wheel_notch_profile())
    print(f"wrote {out}")
