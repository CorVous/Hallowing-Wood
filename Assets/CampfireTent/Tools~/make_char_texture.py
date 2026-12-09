# Char mask for the burning fuel (Cor 12-02 round 6 #30: things on the fire char and glow). Made here from noise, no
# photo, no AI model (CC0, this project). Writes ../Textures/char_cracks_ms.png, 256 px, tileable, linear data ("_ms." makes CampfireImport import it linear):
#   R  crack mask: 1 in the cracks between the char blocks ("alligator" char), 0 on the block tops
#   G  blotch noise: where char spreads first (low values char first)
#   B  per-block shade: a little variation between blocks
# The blocks are a Voronoi pattern stretched along the grain (texture v), like charred wood that cracks across and
# along the grain. Usage: python make_char_texture.py
import os
import numpy as np
from PIL import Image

N = 256
rng = np.random.default_rng(26)
here = os.path.dirname(os.path.abspath(__file__))
out = os.path.join(here, "..", "Textures", "char_cracks_ms.png")

# ---- R, B: anisotropic Voronoi blocks, wrapped so the texture tiles --------------------------------------------
CX, CY = 10, 6                      # cells across / along the grain
pts = []
for j in range(CY):
    for i in range(CX):
        pts.append(((i + 0.15 + 0.7 * rng.random()) / CX, (j + 0.15 + 0.7 * rng.random()) / CY, rng.random()))
pts = np.array(pts)
y, x = np.mgrid[0:N, 0:N] / N
f1 = np.full((N, N), 9.0); f2 = np.full((N, N), 9.0); shade = np.zeros((N, N))
for px, py, s in pts:
    for ox in (-1, 0, 1):
        for oy in (-1, 0, 1):
            dx = (x - (px + ox)) * CX; dy = (y - (py + oy)) * CY
            d = np.sqrt(dx * dx + dy * dy)
            closer = d < f1
            f2 = np.where(closer, f1, np.minimum(f2, d))
            shade = np.where(closer, s, shade)
            f1 = np.where(closer, d, f1)
edge = f2 - f1                                           # 0 on a crack
# wobble the crack width with a little noise so the cracks are not ruler-even
def fbm(octaves, base, seed):
    r = np.random.default_rng(seed); acc = np.zeros((N, N)); amp = 1.0; tot = 0.0
    for o in range(octaves):
        g = base * (2 ** o)
        grid = r.random((g, g))
        gx = x * g; gy = y * g
        x0 = np.floor(gx).astype(int) % g; y0 = np.floor(gy).astype(int) % g
        x1 = (x0 + 1) % g; y1 = (y0 + 1) % g
        tx = gx - np.floor(gx); ty = gy - np.floor(gy)
        tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty)
        v = (grid[y0, x0] * (1 - tx) + grid[y0, x1] * tx) * (1 - ty) + (grid[y1, x0] * (1 - tx) + grid[y1, x1] * tx) * ty
        acc += v * amp; tot += amp; amp *= 0.5
    return acc / tot
wob = fbm(3, 8, 7)
width = 0.10 + 0.10 * wob
crack = np.clip(1.0 - edge / width, 0.0, 1.0) ** 1.5
# ---- G: blotches where the char takes first -----------------------------------------------------------------------
blot = fbm(4, 4, 3)
blot = (blot - blot.min()) / (blot.max() - blot.min())
img = np.stack([crack, blot, 0.25 + 0.75 * shade], -1)
Image.fromarray((np.clip(img, 0, 1) * 255 + 0.5).astype(np.uint8), "RGB").save(out)
print("wrote", os.path.abspath(out), "crack mean %.3f" % crack.mean())
