# Shared shape of the 4-person dome tent, used by make_tent_tex.py (textures, system Python) and make_tent.py
# (meshes + renders, Blender). Everything is in tent-local Unity coordinates: X right, Y up, Z front (the door).
# The body and the fly are parametric surfaces over (a, b) in [-1, 1]^2; UV0 = ((a+1)/2, (b+1)/2), so textures
# painted in parameter space line up with the geometry. r is the raise: 0 lying (poles bowed low), 1 standing.
import numpy as np

H = 1.3          # half footprint (TentManager.half)
APEX = 1.3       # TentManager.apex
C = 0.6          # pole profile: f(s) = (1 - s^2)(1 + C s^2): ellipse-like, meets the ground at ~66 degrees
K0 = 0.23        # pole arch height fraction while lying (both ends in, not raised)
POLE_R = 0.0055
TUB = 0.13       # bathtub floor height up the walls
FLY_GAP = 0.07
FLY_HEM = 0.2

# D door on the front wall: straight edge on the left (x = DX0), half ellipse to the right
DX0, DY0, DRX, DRY = -0.40, 0.57, 0.75, 0.43


def w(t): return np.sin(np.pi * 0.5 * t)


def f(s):
    s2 = np.clip(s * s, 0.0, 1.0)
    return (1.0 - s2) * (1.0 + C * s2)


def hh(t): return np.sqrt(np.maximum(f(t), 0.0))


def noise(a, b, seed=0):
    """smooth deterministic noise in about [-1, 1]"""
    rng = np.random.RandomState(7 + seed)
    n = 0.0
    for k in range(6):
        fa, fb = rng.uniform(1.5, 5.5, 2) * (1 + 0.5 * k)
        pa, pb = rng.uniform(0, 6.283, 2)
        n = n + np.sin(fa * a + pa + 1.7 * np.sin(fb * 0.5 * b + pb)) * np.cos(fb * b + pb * 0.7) / (1 + 0.6 * k)
    return n / 1.6


def diag_dist(u, v): return np.minimum(np.abs(u - v), np.abs(u + v))


def body(a, b, r, droop_scale=1.0):
    """body fabric point(s) at raise r -> X, Y, Z"""
    a = np.asarray(a, float); b = np.asarray(b, float)
    u, v = w(a), w(b)
    X, Z = H * u, H * v
    k = K0 + (1.0 - K0) * r
    dn = diag_dist(u, v)
    droop = (0.07 + 0.55 * (1.0 - r)) * droop_scale
    e = hh(u) * hh(v)
    Y = APEX * k * e * (1.0 - droop * dn ** 1.3)
    lr = 1.0 - r
    if lr > 0:
        n1, n2, n3 = noise(a, b, 1), noise(a, b, 2), noise(a, b, 3)
        fold = np.sin(9.0 * np.arctan2(v, u + 1e-9) + 3.0 * n2) * np.sin(np.pi * np.minimum(e * 2.5, 1))
        Y = Y + lr * (0.05 * n1 + 0.035 * fold) * np.minimum(e * 3, 1) * np.minimum(dn * 4, 1)
        Y = np.maximum(Y, 0.006 + lr * 0.016 * (1 + n2))
        X = X + lr * 0.025 * n3 * np.minimum(e * 3, 1)
        Z = Z + lr * 0.025 * n2 * np.minimum(e * 3, 1)
    else:
        Y = np.maximum(Y, 0.004)
    return X, Y, Z


def body_normal(a, b, r, eps=1e-3):
    a = np.clip(np.asarray(a, float), -0.985, 0.985); b = np.clip(np.asarray(b, float), -0.985, 0.985)
    p = np.array(body(a, b, r))
    pa = np.array(body(np.clip(a + eps, -1, 1), b, r)) - np.array(body(np.clip(a - eps, -1, 1), b, r))
    pb = np.array(body(a, np.clip(b + eps, -1, 1), r)) - np.array(body(a, np.clip(b - eps, -1, 1), r))
    n = np.cross(pa, pb, axis=0)
    n = n / np.maximum(np.linalg.norm(n, axis=0), 1e-9)
    # outward: compare with the direction from the centre floor
    out = p
    s = np.sign(np.sum(n * out, axis=0)); s = np.where(s == 0, 1, s)
    return n * s


def pole(d, s, r):
    """pole d (0: corners 0-2, 1: corners 1-3) at s in [-1, 1] -> X, Y, Z (centre line)"""
    s = np.asarray(s, float)
    k = K0 + (1.0 - K0) * r
    if d == 0: X, Z = s * H, -s * H          # s=-1: corner 0 (-H, +H); s=+1: corner 2 (+H, -H)
    else: X, Z = -s * H, -s * H              # s=-1: corner 1 (+H, +H); s=+1: corner 3 (-H, -H)
    Y = APEX * k * f(np.abs(s)) + POLE_R + 0.004
    if d == 1: Y = Y + 2.3 * POLE_R * np.exp(-(s / 0.1) ** 2)      # crosses over pole 0 at the apex
    return X, Y, Z


def door_sd(x, y):
    """signed distance-ish (metres, <0 inside) to the D door outline in front-wall (x, y)"""
    x = np.asarray(x, float); y = np.asarray(y, float)
    ex = np.maximum(x - DX0, 0.0) / DRX
    ey = (y - DY0) / DRY
    ell = (np.sqrt(ex * ex + ey * ey) - 1.0) * min(DRX, DRY)
    left = DX0 - x
    return np.maximum(ell, left)


def in_front(a, b):
    X, Y, Z = body(a, b, 1.0)
    return Z > 0.35 * H


def fly(a, b):
    """fly point(s): body without most of the sag, pushed out along the normal, hem lifted, vestibule at the front"""
    a = np.asarray(a, float); b = np.asarray(b, float)
    X, Y, Z = body(a, b, 1.0, droop_scale=0.9)
    n = body_normal(a, b, 1.0)
    X = X + n[0] * FLY_GAP; Y = Y + n[1] * FLY_GAP; Z = Z + n[2] * FLY_GAP
    top = APEX + FLY_GAP
    hem = FLY_HEM
    # vestibule: the front panel goes out to a staked tip in front of the door
    bell = np.where(np.abs(X) < 1.15, np.cos(np.pi * 0.5 * X / 1.15) ** 2, 0.0)
    frontw = np.clip((Z / H - 0.25) / 0.6, 0, 1)
    low = np.clip(1.0 - Y / top, 0, 1)
    vz = 0.7 * bell * frontw * low ** 1.1
    hem = hem - 0.12 * bell * frontw
    Y = hem + Y * (1.0 - hem / top)
    spread = 1.0 + 0.05 * low * low
    X = X * spread; Z = Z * spread + vz
    return X, Y, Z


def fly_corner(c):
    a = -1.0 if c in (0, 3) else 1.0
    b = 1.0 if c in (0, 1) else -1.0
    return [float(t) for t in fly(np.array(a), np.array(b))]


# raise points (grab loops sewn on the side walls), guy-out points on the fly (sides and back)
LIFT = [(0.62, 0.0), (-0.62, 0.0)]
GUY = [(0.6, 0.0), (-0.6, 0.0), (0.0, -0.6)]
CLIP_STEP = 0.33   # metres of pole between body clips
