# Kitchen roll textures (made here; fibre detail from ambientCG Paper001, CC0). Writes to <out>:
#  paper001_albedo.jpg / paper001_normal.png  the loose sheets, flap and held sheet (cube faces, one tile = 0.16 m):
#                                             bright white (linear ~0.85), quilted emboss: dots on a diamond lattice with
#                                             pressed quilting lines every 4 cells, seamless.
#  paper_roll_albedo.png / paper_roll_normal.png  the roll's own atlas (make_towel_roll.py UVs):
#     v 0.5..1: the outside, u = once around (0.377 m), v = bottom..top (0.24 m); same emboss, perforation lines
#               across the roll every 0.28 m of sheet.
#     u,v 0..0.5: the end disc (centre 0.25,0.25; radius 0.245 = 6 cm): the wound sheet edges, a spiral of layers.
# Usage: python -I towel_textures.py <ambientCG Paper001 dir> <out dir>
import sys, os, math
import numpy as np
from PIL import Image
from scipy.ndimage import gaussian_filter, map_coordinates

SRC, OUT = sys.argv[1], sys.argv[2]
os.makedirs(OUT, exist_ok=True)
WHITE = 0.85                                   # linear albedo
def lin2srgb(c): c = np.clip(c, 0, 1); return np.where(c <= 0.0031308, c * 12.92, 1.055 * c ** (1 / 2.4) - 0.055)
def to8(a): return (np.clip(a, 0, 1) * 255 + 0.5).astype(np.uint8)
def normal_from(h, k, wrap=True):
    if wrap:
        gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) / 2; gy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) / 2
    else:
        gy, gx = np.gradient(h)
    n = np.dstack([-gx * k, gy * k, np.ones_like(h)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    return n
def enc(n): return to8(n * 0.5 + 0.5)

def emboss(um, vm, p):
    """height of the quilted emboss at (u, v) in metres; p = dot pitch along the diagonals."""
    s = (um + vm) / p; d = (um - vm) / p
    fs, fd = s - np.floor(s) - 0.5, d - np.floor(d) - 0.5
    dots = np.exp(-(fs ** 2 + fd ** 2) / (2 * 0.17 ** 2))
    qs, qd = (s / 4) - np.floor(s / 4), (d / 4) - np.floor(d / 4)
    line = np.exp(-(np.minimum(qs, 1 - qs) * 4 / 0.12) ** 2) + np.exp(-(np.minimum(qd, 1 - qd) * 4 / 0.12) ** 2)
    return dots * 0.8 - np.clip(line, 0, 1) * 0.9

# Paper001 fibre detail (high-passed, tiled)
fib_c = np.asarray(Image.open(os.path.join(SRC, "Paper001_Color.jpg")).convert("L").resize((1024, 1024), Image.LANCZOS), float) / 255
fib_c = fib_c - gaussian_filter(fib_c, 16, mode="wrap")
fib_n = np.asarray(Image.open(os.path.join(SRC, "Paper001_NormalGL.jpg")).convert("RGB").resize((1024, 1024), Image.LANCZOS), float) / 255 * 2 - 1

def blend_n(a, b):
    n = np.dstack([a[..., 0] + b[..., 0], a[..., 1] + b[..., 1], a[..., 2] * b[..., 2]]); return n / np.linalg.norm(n, axis=2, keepdims=True)

# ---- sheets: one tile = 0.16 m, 24 dot pitches -> seamless
N = 1024; TILE = 0.16
y, x = np.mgrid[0:N, 0:N]; um = (x + 0.5) / N * TILE; vm = (1 - (y + 0.5) / N) * TILE
h = emboss(um, vm, TILE / 24)
hs = gaussian_filter(h, 1.2, mode="wrap")
alb = WHITE * (1 + 0.025 * (hs - hs.mean()) + 0.25 * fib_c)
Image.fromarray(to8(lin2srgb(np.dstack([alb, alb, alb * 0.985])))).save(os.path.join(OUT, "paper001_albedo.jpg"), quality=93)
n = blend_n(normal_from(hs, 2.2), fib_n * np.array([0.5, 0.5, 1]))
Image.fromarray(enc(n)).save(os.path.join(OUT, "paper001_normal.png"))
print("sheets ok", round(float(alb.mean()), 3))

# ---- roll atlas
N = 1024; CIRC = 2 * math.pi * 0.06; H = 0.24
y, x = np.mgrid[0:N, 0:N]; U = (x + 0.5) / N; V = 1 - (y + 0.5) / N
alb = np.full((N, N), WHITE); hgt = np.zeros((N, N))
# outside: v 0.5..1
side = V >= 0.5
um = U * CIRC; vm = (V - 0.5) / 0.5 * H
h = gaussian_filter(emboss(um, vm, CIRC / 56), 1.0)
perf = np.zeros((N, N))
for x0 in (0.02, 0.02 + 0.28):                            # perforation line across the roll every 0.28 m of sheet
    du = np.abs(um - x0) * N / CIRC                        # px from the line
    slit = ((vm / 0.0042) % 1.0) < 0.78                    # 3.3 mm slits, 0.9 mm bridges
    perf = np.maximum(perf, np.clip(1.6 - du, 0, 1) * slit)
alb_side = WHITE * (1 + 0.025 * (h - h.mean()) + 0.25 * fib_c) * (1 - 0.22 * perf)
h_side = h - perf * 1.5
# end disc: u,v in 0..0.5, centre (0.25, 0.25), radius 0.245 <-> 6 cm
du, dv = U - 0.25, V - 0.25
r = np.hypot(du, dv) / 0.245 * 0.06                        # metres
a = np.arctan2(dv, du)
R0, R1, NL = 0.0205, 0.06, 64
t = (r - R0) / (R1 - R0) * NL - (a + math.pi) / (2 * math.pi)   # spiral: one layer per turn
rng = np.random.default_rng(3)
lay = np.floor(t); fr = t - lay
# each wound layer sits a little proud or sunk, varying smoothly along the sheet (sheet coordinate = layer + turn
# fraction, continuous across the spiral's start line)
walk = gaussian_filter(rng.normal(0, 1, (NL + 4) * 8), 3); walk /= walk.std()
ell = np.clip(lay + 1 + (a + math.pi) / (2 * math.pi), 0, NL + 3.9)
stepv = np.interp(ell * 8, np.arange(walk.size), walk)
gap = np.exp(-(np.minimum(fr, 1 - fr) / 0.13) ** 2)            # the dark line between two wound layers
wob = gaussian_filter(rng.normal(0, 1, (N, N)), 6)
wob /= wob.std()
alb_end = WHITE * (0.97 + 0.025 * stepv / 2) * (1 - 0.22 * gap) * (1 + 0.15 * fib_c + 0.01 * wob)
h_end = stepv * 0.35 - gap * 0.6 + 0.08 * wob
in_end = (U < 0.5) & (V < 0.5)
alb = np.where(side, alb_side, np.where(in_end, alb_end, WHITE * (1 + 0.2 * fib_c)))
hgt = np.where(side, h_side, np.where(in_end, h_end, 0))
Image.fromarray(to8(lin2srgb(np.dstack([alb, alb, alb * 0.985])))).save(os.path.join(OUT, "paper_roll_albedo.png"))
n = normal_from(hgt, 2.0, wrap=False)
n = blend_n(n, fib_n * np.array([0.5, 0.5, 1]))
Image.fromarray(enc(n)).save(os.path.join(OUT, "paper_roll_normal.png"))
print("roll ok")
