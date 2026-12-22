# Shared shape of the two-pole dome tent (12-21 redesign), used by make_tent_tex.py (textures, system Python) and
# make_tent.py (meshes, Blender). Tent-local Unity coordinates: X right, Y up, Z front (the door).
# Four flat-ish fabric panels hang between the two crossed poles, so every horizontal section is a square with crisp
# corners on the poles. A point is (p, s, q): panel p (0 front +Z, 1 right +X, 2 back, 3 left), s 0 at the top .. 1 at
# the ground, q -1..1 across the panel. Layout: u = x/H, v = z/H before the sag, UV0 = (2/pi asin(u) + 1) / 2, the same
# plan as TentSetup.SheetMeshes (the unrolling strips). r is the raise: 1 standing, 0 lying.
# TentSetup.StandingBody repeats the standing shape in C# for the colliders: change both together.
import numpy as np

H = 1.3          # half footprint (TentManager.half)
APEX = 1.3       # TentManager.apex
C = 0.95         # pole profile f(s) = (1 - s^2)(1 + C s^2)
K0 = 0.23        # arch height fraction while lying
SAG = 0.035      # the panels pull in this far between the poles
POLE_R = 0.0055
POLE_OFF = 0.0095   # pole centre line above the ridge
TUB = 0.14       # bathtub floor height
# D door on the front panel: straight edge at x = DX0, half ellipse to the right
DX0, DY0, DRX, DRY = -0.40, 0.57, 0.75, 0.43
WIN = (0.38, 0.80, 0.60)      # side and back windows: y from, y to, |q| to


def w(t): return np.sin(np.pi * 0.5 * t)
def winv(u): return 2 / np.pi * np.arcsin(np.clip(u, -1, 1))


def f(s):
    q = np.clip(np.asarray(s, float) ** 2, 0, 1)
    return (1 - q) * (1 + C * q)


def finv(y):
    """s where the standing tent is y high"""
    g = np.clip(np.asarray(y, float) / APEX, 0, 1)
    b = 1 - C
    return np.sqrt((-b + np.sqrt(b * b + 4 * C * (1 - g))) / (2 * C))


_NC = {}


def noise(a, b, seed=0):
    if seed not in _NC:
        rng = np.random.RandomState(7 + seed)
        _NC[seed] = [(*(rng.uniform(1.5, 5.5, 2) * (1 + 0.5 * k)), *rng.uniform(0, 6.283, 2)) for k in range(6)]
    n = 0.0
    for k, (fa, fb, pa, pb) in enumerate(_NC[seed]):
        n = n + np.sin(fa * a + pa + 1.7 * np.sin(fb * 0.5 * b + pb)) * np.cos(fb * b + pb * 0.7) / (1 + 0.6 * k)
    return n / 1.6


def turn(p, x, z):
    p = np.asarray(p) % 4
    return (np.choose(p, [x, z, -x, -z]), np.choose(p, [z, -x, -z, x]))


def sag(s, q): return SAG * np.sin(np.pi * np.clip(s, 0, 1) ** 1.3) * (1 - q * q)


def pt(p, s, q, r=1.0):
    """body fabric -> array [X, Y, Z]"""
    s = np.asarray(s, float); q = np.asarray(q, float)
    x, z = turn(p, s * q, s)                       # u, v
    lr = 1 - r
    Y = APEX * (K0 + (1 - K0) * r) * f(s) * (1 - 0.5 * lr * (1 - q * q) * np.minimum(s * 1.5, 1))
    X, Z = turn(p, H * s * q, H * s - sag(s, q) * (1 - 0.6 * lr))
    if lr > 0:
        e = np.minimum(f(s) * 4, 1) * np.minimum((1 - np.abs(q)) * 4, 1) * np.minimum(s * 4, 1)
        n1, n2, n3 = noise(x, z, 1), noise(x, z, 2), noise(x, z, 3)
        Y = Y + lr * e * (0.035 * n1 + 0.022 * np.sin(9 * np.arctan2(z, x + 1e-9) + 3 * n2) + 0.02)
        X = X + lr * e * 0.02 * n3; Z = Z + lr * e * 0.02 * n2
    # lying, the fabric stays above the floor slab even squashed to a quarter (TentManager's `flat`)
    return np.array([X, np.maximum(Y, 0.004 + lr * 0.060 * np.minimum((1 - s) * 14, 1)), Z])


def nrm(p, s, q, r=1.0):
    e = 2e-3
    s = np.clip(np.asarray(s, float), 0.02, 1 - e); q = np.clip(np.asarray(q, float), -1 + e, 1 - e)
    a = pt(p, s + e, q, r) - pt(p, s - e, q, r); b = pt(p, s, q + e, r) - pt(p, s, q - e, r)
    n = np.cross(a, b, axis=0); n = n / np.maximum(np.linalg.norm(n, axis=0), 1e-9)
    ox, oz = turn(p, 0 * s, 0 * s + 1.0)
    sg = np.sign(n[0] * ox + n[1] * 1.0 + n[2] * oz)
    return n * np.where(sg == 0, 1, sg)


def pole(d, t, r):
    """centre line of pole d (0: corners 0-2, 1: corners 1-3), t -1..1"""
    t = np.asarray(t, float); k = APEX * (K0 + (1 - K0) * r)
    sx = -1.0 if d == 0 else 1.0
    q = t * t
    dy = k * (-2 * t * (1 + C * q) + (1 - q) * 2 * C * t); dl = H * np.sqrt(2)      # slope against the plan diagonal
    L = np.sqrt(dy * dy + dl * dl)
    off = POLE_OFF + (2.3 * POLE_R * np.exp(-(t / 0.1) ** 2) if d == 1 else 0)
    z = -(t * H + (-dy / L) * off / np.sqrt(2))         # plan position plus the outward part of the offset
    return np.array([sx * z, k * f(np.abs(t)) + off * dl / L * 0.9 + 0.002, z])


def door_sd(x, y):
    ex = np.maximum(np.asarray(x, float) - DX0, 0) / DRX; ey = (np.asarray(y, float) - DY0) / DRY
    return np.maximum((np.sqrt(ex * ex + ey * ey) - 1) * min(DRX, DRY), DX0 - x)


def door_win_sd(x, y):
    """<0 inside the door's mesh window"""
    x0, y0, rx, ry = DX0 + 0.09, 0.62, DRX - 0.21, 0.26
    ex = np.maximum(np.asarray(x, float) - x0, 0) / rx; ey = np.maximum(np.asarray(y, float) - y0, 0) / ry
    return np.maximum(np.maximum((np.sqrt(ex * ex + ey * ey) - 1) * ry, x0 - x), y0 - y)


def cap_edge(p, q):
    """s of the roof cap's lower edge"""
    mid = np.where(np.asarray(p) == 0, 0.60, 0.62)
    return mid + (0.84 - mid) * np.abs(q) ** 2.2


def cap_off(p, s, q):
    """how far the cap stands off the body"""
    rho = np.clip(s / cap_edge(p, q), 0, 1)
    lift = np.where(np.asarray(p) == 0, 0.10, np.where(np.asarray(p) == 2, 0.045, 0.012))
    return 0.046 - 0.018 * rho + lift * rho ** 4 * (1 - q * q) ** 1.5
