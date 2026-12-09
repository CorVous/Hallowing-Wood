# Paints the tent's fabric textures in parameter space (see tent_geo.py), all procedural, no source images:
#   tent_body_albedo/normal/ms  1024  pale stone ripstop, charcoal bathtub floor, upper mesh panels, D-door zipper,
#                                     pole-line clip webbing, seams, tension wrinkles from the corners
#   tent_fly_albedo/normal/ms   1024  muted rust fly: pole-line seams, hem binding, vestibule zipper + storm flap,
#                                     vents, guy-out patches, tension wrinkles
#   tent_ripstop_normal          256  tiling ripstop weave (detail normal on UV1, 5 cm per tile)
#   tent_fabric_normal/ms        512  tiling ripstop + soft creases for the stuff sack, roll, floor, folded fly
# ms = Unity Standard metallic/gloss: R metal, G occlusion, A smoothness (CampfireSetup.Pbr reads it).
# Usage: python -I make_tent_tex.py <out dir>
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from PIL import Image
from tent_geo import *

OUT = sys.argv[1]
os.makedirs(OUT, exist_ok=True)


def save(arr, name):
    a = np.clip(arr[::-1], 0, 1)
    im = Image.fromarray((a * 255 + 0.5).astype(np.uint8))
    p = os.path.join(OUT, name)
    if name.endswith(".jpg"): im.convert("RGB").save(p, quality=93)
    else: im.save(p)
    print(name, arr.shape)


def normal_from_height(hgt, du, dv, strength=1.0, wrap=False):
    """hgt metres; du/dv metres per texel along U (columns) and V (rows, v up). OpenGL (Unity) normal map."""
    if wrap:
        gx = (np.roll(hgt, -1, 1) - np.roll(hgt, 1, 1)) / 2
        gy = (np.roll(hgt, -1, 0) - np.roll(hgt, 1, 0)) / 2
    else:
        gx = np.gradient(hgt, axis=1); gy = np.gradient(hgt, axis=0)
    n = np.stack([-gx / du * strength, -gy / dv * strength, np.ones_like(hgt)], -1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    return n * 0.5 + 0.5


def band(d, width):      # ~1 inside |d| < width
    return np.clip((width - np.abs(d)) / (0.35 * width + 1e-4) + 0.5, 0, 1)


def ridge(d, width):     # smooth bump
    return np.exp(-(d / width) ** 2)


def grid(n):
    t = (np.arange(n) + 0.5) / n * 2 - 1
    return np.meshgrid(t, t)          # rows: b (v up), columns: a


def metric(P):
    X, Y, Z = P
    du = np.sqrt(sum(np.gradient(q, axis=1) ** 2 for q in P))
    dv = np.sqrt(sum(np.gradient(q, axis=0) ** 2 for q in P))
    return np.maximum(du, 2e-4), np.maximum(dv, 2e-4)


def corner_xz(c): return ((H if c in (1, 2) else -H), (H if c in (0, 1) else -H))


def fan(X, Y, Z, cx, cy, cz, count, reach, amp):
    """tension wrinkles radiating from a point"""
    dx, dy, dz = X - cx, Y - cy, Z - cz
    rho = np.sqrt(dx * dx + dy * dy + dz * dz)
    phi = np.arctan2(dz, dx) + 0.6 * np.arctan2(dy, np.sqrt(dx * dx + dz * dz) + 1e-6)
    env = np.exp(-rho / reach) * np.clip(rho / 0.04, 0, 1)
    return amp * np.sin(phi * count + 1.3 * np.sin(rho * 9)) ** 3 * env


rs = np.random.RandomState(4)


def blur_noise(n, scale_px, amp):
    small = rs.randn(max(2, n // scale_px), max(2, n // scale_px))
    small = (small - small.min()) / (np.ptp(small) + 1e-9)
    im = Image.fromarray((small * 255).astype(np.uint8)).resize((n, n), Image.BICUBIC)
    return (np.asarray(im, float) / 255 - 0.5) * 2 * amp


def ms_map(ao, sm):
    n = ao.shape[0]
    return np.stack([np.zeros((n, n)), np.clip(ao, 0, 1), np.zeros((n, n)), np.clip(sm, 0, 1)], -1)


# =========================================== body =================================================================
N = 1024
A, B = grid(N)
P = body(A, B, 1.0); X, Y, Z = P
du, dv = metric(P)
u, v = w(A), w(B)
dl = H * diag_dist(u, v) / np.sqrt(2)                 # metres to the nearest pole line (horizontal)
front = Z > 0.35 * H
sd = np.where(front, door_sd(X, Y), 9.0)
door_in = sd < 0
lift_pts = [[float(t) for t in body(np.array(a), np.array(b), 1.0)] for a, b in LIFT]

col = np.zeros((N, N, 3)); col[:] = (0.60, 0.585, 0.53)
col *= (1 + blur_noise(N, 24, 0.025))[..., None]
sm = np.full((N, N), 0.30); ao = np.ones((N, N)); hgt = np.zeros((N, N))

# upper mesh panels between the poles, and a mesh window in the top of the door
mesh_d = np.minimum(np.minimum(Y - 0.50, 1.0 - Y), dl - 0.24)
mesh_d = np.where(front & (sd < 0.06), -1.0, mesh_d)
mesh_d = np.where(door_in & (Y > 0.66), np.minimum(Y - 0.66, -sd - 0.07), mesh_d)
mesh = mesh_d > 0
ii, jj = np.meshgrid(np.arange(N), np.arange(N))
net = 0.5 + 0.5 * np.sin(ii * 2.1) * np.sin(jj * 2.1)
mcol = np.stack([0.13 + 0.03 * net] * 3, -1) * np.array([1.0, 1.03, 1.05])
col = np.where(mesh[..., None], mcol, col); sm = np.where(mesh, 0.10, sm)
hgt += np.where(mesh, 0.00025 * net, 0)
up = Y > 0.4
tape = (mesh_d > -0.016) & (mesh_d <= 0.0) & up
col = np.where(tape[..., None], col * 0.62, col)
hgt += 0.0012 * ridge(mesh_d + 0.008, 0.006) * up
ao *= 1 - 0.18 * ridge(mesh_d, 0.006) * up

# bathtub floor up the walls, its seam
tub = Y < TUB
col = np.where(tub[..., None], np.array([0.125, 0.13, 0.14]) * (1 + blur_noise(N, 30, 0.03))[..., None], col)
sm = np.where(tub, 0.48, sm)
hgt += 0.0018 * ridge(Y - TUB, 0.004); ao *= 1 - 0.25 * ridge(Y - TUB, 0.005)
col *= (1 - 0.35 * band(Y - TUB, 0.0035))[..., None]

# pole lines: clip webbing strip, raised seams either side, a little pucker
pl = band(dl, 0.011) * (Y > 0.02)
col = col * (1 - pl[..., None]) + np.array([0.22, 0.22, 0.21]) * pl[..., None]
hgt += 0.0016 * ridge(dl - 0.014, 0.004) + 0.001 * ridge(dl, 0.01)
ao *= 1 - 0.2 * ridge(dl - 0.013, 0.005)
hgt += 0.0005 * np.sin((np.abs(X) + np.abs(Z)) * 2 * np.pi / 0.03) * ridge(dl - 0.016, 0.006)

# D door: zipper coil and tape
coil = band(sd, 0.0035) * front; taped = band(sd, 0.013) * front
col = col * (1 - 0.55 * taped[..., None]); col = col * (1 - coil[..., None]) + 0.03 * coil[..., None]
hgt += front * (0.0022 * ridge(sd, 0.004) + 0.0008 * np.sin(np.arctan2(Y - DY0, X - DX0) * 900) * ridge(sd, 0.003))
sm = np.where(coil > 0.5, 0.55, sm); ao *= 1 - 0.25 * front * ridge(sd, 0.012)

# reinforcement patches under the lift loops and at the corners, tension fans
for (lx, ly, lz) in lift_pts:
    side = np.abs(X - lx) < 0.25
    d = np.maximum(np.abs(Y - ly), np.abs(Z - lz))
    col = np.where(((d < 0.05) & side)[..., None], col * 0.7, col)
    hgt += 0.0012 * ridge(d - 0.05, 0.004) * side
    hgt += fan(X, Y, Z, lx, ly, lz, 18, 0.22, 0.0012) * ~mesh
for c in range(4):
    cx, cz = corner_xz(c)
    rr = np.sqrt((X - cx) ** 2 + (Z - cz) ** 2 + Y ** 2)
    pt = rr < 0.16
    col = np.where(pt[..., None], np.array([0.09, 0.095, 0.1]), col); sm = np.where(pt, 0.4, sm)
    hgt += 0.0012 * ridge(rr - 0.16, 0.004)
    hgt += fan(X, Y, Z, cx, 0.0, cz, 26, 0.32, 0.0022) * ~tub
hgt += blur_noise(N, 40, 0.0012) * ~mesh + blur_noise(N, 12, 0.0003)

save(col, "tent_body_albedo.jpg")
save(normal_from_height(hgt, du, dv), "tent_body_normal.png")
save(ms_map(ao, sm), "tent_body_ms.png")

# ============================================ fly =================================================================
P = fly(A, B); X, Y, Z = P
du, dv = metric(P)
col = np.zeros((N, N, 3)); col[:] = (0.31, 0.2, 0.14)
col *= (1 + blur_noise(N, 24, 0.03))[..., None]
sm = np.full((N, N), 0.40); ao = np.ones((N, N)); hgt = np.zeros((N, N))
pl = band(dl, 0.009)                                    # the fly sits on the poles: seams along the pole lines
vfade = np.clip(1 - (Z - H) / 0.1, 0, 1)
pl = pl * vfade
col = col * (1 - 0.25 * pl[..., None]); hgt += 0.0016 * ridge(dl - 0.01, 0.004) * vfade
ao *= 1 - 0.18 * ridge(dl - 0.01, 0.005)
edge = 1 - np.maximum(np.abs(A), np.abs(B))              # hem binding 2.5 cm
em = edge / (2.0 / N) * np.where(np.abs(A) > np.abs(B), du, dv)
hb = em < 0.025
col = np.where(hb[..., None], col * 0.45, col); hgt += 0.0016 * ridge(em - 0.025, 0.004); sm = np.where(hb, 0.3, sm)
vest = Z > H + 0.12                                      # vestibule zipper + storm flap down the front
fl = band(X, 0.035) * vest
col = col * (1 - 0.22 * fl[..., None])
hgt += vest * (0.0018 * ridge(np.abs(X) - 0.035, 0.004) + 0.001 * ridge(X - 0.004, 0.003))
ao *= 1 - 0.2 * vest * ridge(np.abs(X) - 0.035, 0.006)
for ga, gb in GUY:                                       # guy-out patches + tension
    gx, gy, gz = [float(t) for t in fly(np.array(ga), np.array(gb))]
    d = np.sqrt((X - gx) ** 2 + (Y - gy) ** 2 + (Z - gz) ** 2)
    col = np.where((d < 0.06)[..., None], col * 0.6, col); hgt += 0.0012 * ridge(d - 0.06, 0.004)
    hgt += fan(X, Y, Z, gx, gy, gz, 12, 0.25, 0.0008)
for c in range(4):
    fx, fy, fz = fly_corner(c)
    d = np.sqrt((X - fx) ** 2 + (Y - fy) ** 2 + (Z - fz) ** 2)
    col = np.where((d < 0.07)[..., None], col * 0.75, col); hgt += 0.0012 * ridge(d - 0.07, 0.004)
    hgt += fan(X, Y, Z, fx, fy, fz, 14, 0.3, 0.0008)
vx, vy, vz = [float(t) for t in fly(np.array(0.0), np.array(1.0))]
hgt += fan(X, Y, Z, vx, vy, vz, 12, 0.35, 0.0009)
hgt += blur_noise(N, 50, 0.001) + blur_noise(N, 12, 0.00025)
save(col, "tent_fly_albedo.jpg")
save(normal_from_height(hgt, du, dv), "tent_fly_normal.png")
save(ms_map(ao, sm), "tent_fly_ms.png")


# ======================================== tiling fabric ===========================================================
def ripstop(n, cells):
    i, j = np.meshgrid(np.arange(n), np.arange(n))
    p = n / cells
    weave = 0.4 * np.sin(i * np.pi * 2 * (n // 4) / n) * np.sin(j * np.pi * 2 * (n // 4) / n)
    rip = ridge(((i + p / 2) % p) - p / 2, max(0.9, p / 14)) + ridge(((j + p / 2) % p) - p / 2, max(0.9, p / 14))
    return weave + rip


px = 0.05 / 256
save(normal_from_height(0.00012 * ripstop(256, 8), px, px, wrap=True), "tent_ripstop_normal.png")


def periodic_noise(n, k_lo, k_hi, count, seed):
    r = np.random.RandomState(seed)
    i, j = np.meshgrid(np.arange(n) / n, np.arange(n) / n)
    out = np.zeros((n, n))
    for _ in range(count):
        kx, ky = r.randint(k_lo, k_hi + 1, 2) * r.choice([-1, 1], 2)
        out += np.sin(2 * np.pi * (kx * i + ky * j) + r.uniform(0, 6.283)) / np.hypot(kx, ky)
    return out / np.abs(out).max()


n = 512; px = 0.25 / n
creases = (1 - np.abs(periodic_noise(n, 1, 5, 10, 8))) ** 3
h = 0.00015 * ripstop(n, 40) + 0.0012 * creases
save(normal_from_height(h, px, px, wrap=True), "tent_fabric_normal.png")
save(ms_map(0.82 + 0.18 * (1 - creases), np.full((n, n), 0.35)), "tent_fabric_ms.png")
