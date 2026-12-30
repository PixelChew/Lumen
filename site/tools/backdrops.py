"""Draws the site's four backgrounds with the same maths and colours as Lumen's own wallpaper (Look/Backdrop.cs)."""
from math import exp
from pathlib import Path
import numpy as np
from PIL import Image

ACROSS, DOWN = 12, 9
PLACES = [(.08, .08), (.92, .06), (.40, .30), (.00, .68), (.32, .96), (.80, .80), (.70, .44)]
POOLS = {
    "dawn": "46458A 6E6CB0 B0608E F28C6A EDA27C 3F8CA8 D0749A",
    "day": "2444A8 3C8CE0 1C66D2 5C68D8 48A8F4 0098B4 1886DC",
    "sunset": "5E2F6E 54468C D04C5C FA7A14 FA9E24 B83A72 EE5C24",
    "night": "171A40 10204C 2C2260 3C2858 26357E 06425A 182654",
}


def weights(size, count):
    s = np.linspace(0, 1, size) * (count - 3)
    at = np.minimum(s.astype(int), count - 4)
    t = s - at
    w = np.stack([(1 - t) ** 3, 3 * t**3 - 6 * t**2 + 4, -3 * t**3 + 3 * t**2 + 3 * t + 1, t**3]) / 6
    grid = np.zeros((size, count))
    for k in range(4):
        grid[np.arange(size), at + k] += w[k]
    return grid


def draw(pools, width, height):
    colours = [[int(c[i:i + 2], 16) for i in (0, 2, 4)] for c in pools.split()]
    points = np.zeros((DOWN, ACROSS, 3))
    for d in range(DOWN):
        for a in range(ACROSS):
            x, y = (a - 1) / (ACROSS - 3), (d - 1) / (DOWN - 3)
            w = [exp(-(((x - px) * 1.4) ** 2 + (y - py) ** 2) / .11) + 1e-6 for px, py in PLACES]
            points[d, a] = np.average(colours, axis=0, weights=w)
    picture = np.einsum("yd,dac,xa->yxc", weights(height, DOWN), points, weights(width, ACROSS))
    ys, xs = np.mgrid[:height, :width]
    grain = (((xs * 13 + ys * 7) % 16) ^ ((xs * 5 + ys * 11) % 16)) / 16
    return Image.fromarray(np.clip(picture + grain[..., None], 0, 255).astype("uint8"))


out = Path(__file__).parent.parent / "src/assets/backdrops"
out.mkdir(parents=True, exist_ok=True)
for name, pools in POOLS.items():
    draw(pools, 960, 604).save(out / f"{name}.webp", quality=92, method=6)
