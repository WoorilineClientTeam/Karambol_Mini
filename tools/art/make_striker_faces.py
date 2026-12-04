"""Builds the patterned striker faces for the looks screen from the striker's own face (Striker_Face.png).

Each keeps that face's layout, its three rings and the dot to aim by, and its soft shading towards the rim, and changes
what lies under and on them: marble or lapis from the bought PBR pack (pass its folder with --pack or
KARAMBOL_PBR_PACK, as for the coin sets; only the finished faces are kept in this repository), or the cream face with a
compass star inlaid in walnut. Their outer ring fades to the face's mean colour, so the striker's side comes out plain.

Usage (from the repository root):
    python tools/art/make_striker_faces.py --pack "<folder holding the pack's category folders>"
Writes Assets/Karambol/Art/Textures/StrikerFaces/Striker_<id>.png (ids as in Cosmetics.Strikers).
"""

import argparse
import math
import os
import sys

import numpy as np
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from make_coin_maps import RIM, pack_swatch  # noqa: E402  (the same crop and rim as the coin sets)

TEXTURES = os.path.join(HERE, "..", "..", "Assets", "Karambol", "Art", "Textures")
SOURCE = os.path.join(TEXTURES, "Striker_Face.png")
OUT = os.path.join(TEXTURES, "StrikerFaces")

# Per face: what lies under the rings (a pack material, or the cream face itself) and the rings' and dot's colour.
FACES = {
    "marble": dict(pack="Randoms/white_Crystal_004", crop=0.35, rings=(38, 38, 42)),
    "compass": dict(star=((112, 72, 46), (178, 130, 82)), rings=(92, 56, 34)),
    "lapis": dict(pack="Other/blueish_Crystal_004", crop=0.5, rings=(228, 180, 74)),
}

STAR_LONG, STAR_SHORT, STAR_WAIST = 0.50, 0.33, 0.11   # compass star: N/E/S/W tips, diagonal tips, waist (face radii)


def blur(a, sigma):
    """Gaussian blur of a 2-D array (separable, edges held)."""
    radius = int(3 * sigma)
    x = np.arange(-radius, radius + 1)
    k = np.exp(-x * x / (2 * sigma * sigma))
    k /= k.sum()
    padded = np.pad(a, radius, mode="edge")
    rows = np.apply_along_axis(lambda v: np.convolve(v, k, mode="valid"), 1, padded)
    return np.apply_along_axis(lambda v: np.convolve(v, k, mode="valid"), 0, rows)


def compass_star(size, colours, samples=4):
    """The compass star's colour and coverage: each point split down its middle into a dark and a light half."""
    big = size * samples
    image = Image.new("RGB", (big, big), (0, 0, 0))
    cover = Image.new("L", (big, big), 0)
    paint, mask = ImageDraw.Draw(image), ImageDraw.Draw(cover)
    centre = big / 2

    def at(radius, angle):   # face radius and angle (counter-clockwise from up) to pixels; rows run down
        return centre + radius * centre * math.sin(-angle), centre - radius * centre * math.cos(angle)

    for i in range(8):
        angle = i * math.pi / 4
        tip = at(STAR_LONG if i % 2 == 0 else STAR_SHORT, angle)
        left, right = at(STAR_WAIST, angle + math.pi / 8), at(STAR_WAIST, angle - math.pi / 8)
        for half, colour in (((centre, centre), tip, left), colours[0]), (((centre, centre), tip, right), colours[1]):
            paint.polygon(half, fill=colour)
            mask.polygon(half, fill=255)

    image = np.asarray(image.resize((size, size), Image.BOX), float)
    cover = np.asarray(cover.resize((size, size), Image.BOX), float)[..., np.newaxis] / 255
    # The resize averages the colour with the black around it: divide that back out where there is coverage.
    return np.where(cover > 0, image / np.maximum(cover, 1e-6), 0), cover


def main():
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--pack", default=os.environ.get("KARAMBOL_PBR_PACK"),
                        help="folder of the PBR pack (holding Randoms, Other, ...); default KARAMBOL_PBR_PACK")
    args = parser.parse_args()

    source = np.asarray(Image.open(SOURCE).convert("RGB"), float)
    size = source.shape[0]
    centres = (np.arange(size) + 0.5) / size * 2 - 1
    r = np.hypot(centres[np.newaxis, :], centres[:, np.newaxis])

    # The rings and the dot: red against cream (soft at their edges).
    rings = np.clip((source[..., 0] - source[..., 1] - 20) / 150, 0, 1)[..., np.newaxis]
    plain = (rings[..., 0] < 0.05) & (r < 0.9)
    cream = np.median(source[plain], axis=0)

    # The face's shading (its rim's bevel): brightness against the cream, smoothed, and carried under the rings.
    lum = source @ np.array([0.2126, 0.7152, 0.0722])
    weight = (rings[..., 0] < 0.05).astype(float)
    shade = blur(lum / (cream @ np.array([0.2126, 0.7152, 0.0722])) * weight, 6) / np.maximum(blur(weight, 6), 1e-6)
    shade = shade[..., np.newaxis]

    rim = np.clip((r - RIM[0]) / (RIM[1] - RIM[0]), 0, 1)[..., np.newaxis]
    rim = rim * rim * (3 - 2 * rim)
    os.makedirs(OUT, exist_ok=True)
    for face_id, face in FACES.items():
        if "pack" in face:
            if args.pack is None:
                print(f"skipped {face_id}: it needs the PBR pack (--pack)")
                continue
            base = pack_swatch(args.pack, face["pack"], face["crop"], 0.5)
        else:
            base = np.broadcast_to(cream, source.shape).copy()
        if "star" in face:
            star, cover = compass_star(size, face["star"])
            base = base * (1 - cover) + star * cover
        mean = base.reshape(-1, 3).mean(axis=0)
        base = base + (mean - base) * rim
        out = base * shade
        out = out * (1 - rings) + np.array(face["rings"], float) * shade * rings
        path = os.path.join(OUT, f"Striker_{face_id}.png")
        Image.fromarray(np.clip(np.round(out), 0, 255).astype(np.uint8), "RGB").save(path, optimize=True)
        print("wrote", os.path.normpath(path))


if __name__ == "__main__":
    main()
