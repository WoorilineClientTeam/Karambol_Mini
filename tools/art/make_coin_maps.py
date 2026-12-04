"""Builds the carrom coins' textures: a colour map per coin and one shared normal map.

The colour maps start from plain lacquered-wood swatches (coin_swatches/, made with the image generator and
holding no grooves, highlights or shadows). This script matches each swatch to its coin's colour, then turns two
grooves into the face: in the colour map only as colour (bare wood showing in the groove, a little darker at its
bottom), and as shape in the normal map, so the scene's own light and reflections fall into the grooves from
wherever they come.

The grooves are circles on the texture, which the disc mesh maps across its face (ProceduralArt.DiscMesh: the face
spans 98% of the texture's radius, the side takes the ring at 97%), so they stay clear of the rim.

Usage (from the repository root):
    python tools/art/make_coin_maps.py
Writes Assets/Karambol/Art/Textures/Coin_White.png, Coin_Black.png, Coin_Queen.png and Coin_Normal.png.
"""

import os

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "..", "..", "Assets", "Karambol", "Art", "Textures")

SIZE = 512
SUPERSAMPLE = 4          # the grooves are drawn at 4x and averaged down, so their edges stay smooth

# Grooves: centre and half width as fractions of the texture's radius, and depth in the same units. Each groove
# has a flat bottom over the middle of its width and steep rounded walls, like a cut made on a lathe.
GROOVES = [(0.60, 0.03), (0.78, 0.03)]
FLAT = 0.4               # the flat bottom's share of the half width
DEPTH = 0.012            # about 47 degrees at the steepest part of each wall

# Per coin: the face colour to match (the earlier textures' face colour), how much stronger to make the grain,
# and the colour at a groove's bottom with how far towards it the groove goes.
COINS = {
    "White": dict(swatch="white.png", face=(233, 211, 177), grain=1.8, groove=(196, 164, 124), amount=1.0),
    "Black": dict(swatch="black.png", face=(28, 28, 28), grain=1.3, groove=(96, 90, 82), amount=0.9),
    "Queen": dict(swatch="queen.png", face=(164, 7, 5), grain=1.6, groove=(214, 44, 30), amount=0.9),
}


def groove_field(size):
    """Groove depth (0 on the face, 1 at a groove's bottom) and its slope along u and v, on a size x size grid.

    Rows run down the image, so v (up in Unity, whose textures start at the bottom row) is minus the row direction.
    """
    centres = (np.arange(size) + 0.5) / size * 2 - 1
    u = centres[np.newaxis, :]
    v = -centres[:, np.newaxis]
    r = np.hypot(u, v)
    depth = np.zeros((size, size))
    slope = np.zeros((size, size))   # d(depth)/dr
    for centre, half in GROOVES:
        # Depth 1 - smoothstep from the flat bottom's edge to the groove's edge.
        t = (r - centre) / half
        x = np.clip((np.abs(t) - FLAT) / (1 - FLAT), 0, 1)
        g = 1 - x * x * (3 - 2 * x)
        dg = -6 * x * (1 - x) / ((1 - FLAT) * half) * np.sign(t)
        take = g > depth
        depth = np.where(take, g, depth)
        slope = np.where(take, dg, slope)
    safe_r = np.maximum(r, 1e-6)
    return depth, slope * u / safe_r, slope * v / safe_r


def shrink(a, factor):
    """Box-averages an (n*f, n*f, ...) array down to (n, n, ...)."""
    n = a.shape[0] // factor
    return a.reshape(n, factor, n, factor, *a.shape[2:]).mean(axis=(1, 3))


def normal_map():
    big = SIZE * SUPERSAMPLE
    _, du, dv = groove_field(big)
    # Height is -DEPTH * depth, so the surface normal is (DEPTH * du, DEPTH * dv, 1) normalised.
    n = np.stack([DEPTH * du, DEPTH * dv, np.ones_like(du)], axis=-1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    n = shrink(n, SUPERSAMPLE)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    return Image.fromarray(np.round((n * 0.5 + 0.5) * 255).astype(np.uint8), "RGB")


def colour_map(coin, depth):
    swatch = np.asarray(Image.open(os.path.join(HERE, "coin_swatches", coin["swatch"])).convert("RGB"), float)
    if swatch.shape[0] != SIZE:
        swatch = np.asarray(Image.fromarray(swatch.astype(np.uint8)).resize((SIZE, SIZE), Image.LANCZOS), float)
    # Strengthen the grain around the mean, then match the face colour channel by channel.
    mean = swatch.reshape(-1, 3).mean(axis=0)
    swatch = mean + (swatch - mean) * coin["grain"]
    face = np.clip(swatch * (np.array(coin["face"], float) / mean), 0, 255)
    # Into the groove: towards the groove colour, keeping the grain (scaled with the colour change).
    groove = face * (np.array(coin["groove"], float) / np.array(coin["face"], float).clip(1))
    w = (depth ** 1.5 * coin["amount"])[..., np.newaxis]   # the colour mostly at the bottom, the walls left to the light
    out = face * (1 - w) + groove * w
    return Image.fromarray(np.clip(np.round(out), 0, 255).astype(np.uint8), "RGB")


def main():
    depth = shrink(groove_field(SIZE * SUPERSAMPLE)[0], SUPERSAMPLE)
    for name, coin in COINS.items():
        path = os.path.join(OUT, f"Coin_{name}.png")
        colour_map(coin, depth).save(path, optimize=True)
        print("wrote", os.path.normpath(path))
    path = os.path.join(OUT, "Coin_Normal.png")
    normal_map().save(path, optimize=True)
    print("wrote", os.path.normpath(path))


if __name__ == "__main__":
    main()
