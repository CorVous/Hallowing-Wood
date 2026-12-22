# Models the two-pole dome tent for Assets/CampfireTent from code (12-21 redesign; shape in tent_geo.py).
#   tent_pitch.fbx  tent_body (panels, roof cap, windows, zipper, pockets; blend shapes "mid" raise 0.5 and "down"
#                   raise 0), tent_door (same shapes), tent_pole_0/1 (same shapes), tent_corner, tent_door_roll, tent_floor
#   tent_parts.fbx  tent_stake, tent_sack, tent_pole_straight, tent_pole_folded, tent_zip, tent_hook, tent_roll, tent_mark
# Each model is split into one mesh per material, <model>__<material>. The TentKits prefab points at these mesh names, so
# keep the names and the pivots. Grab points, grommets, the stake hole and the pole length are TentManager's numbers.
# Built in Unity coordinates; Blender point = (x, z, y) with bake_space_transform and Unity's bakeAxisConversion.
# Usage: blender -b --factory-startup -P make_tent.py -- <models dir>
import bpy, sys, os, json, math
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from tent_geo import *
OUT = sys.argv[sys.argv.index("--") + 1]
RS = (1.0, 0.5, 0.0)
report = {}
DARK = (0.5, 0.012)            # a charcoal spot of the body texture (the tub), for trim that must ride in the body mesh
V3 = lambda *a: np.array(a, float)
unit = lambda v: v / max(np.linalg.norm(v), 1e-9)


class MB:
    """mesh builder; every vertex has one position per shape"""
    def __init__(self, n=1): self.n = n; self.S = [[] for _ in range(n)]; self.F = []; self.M = []; self.u0 = []; self.u1 = []

    def v(self, ps, uv=(.5, .5), uv1=None):
        ps = list(ps) if isinstance(ps, (list, tuple)) else [ps]
        for k in range(self.n): self.S[k].append(np.asarray(ps[k if len(ps) > 1 else 0], float))
        self.u0.append(uv); self.u1.append(uv if uv1 is None else uv1); return len(self.u0) - 1

    def f(self, *ids, m=0): 
        if len(set(ids)) > 2: self.F.append(ids); self.M.append(m)


# ---------------------------------------------------------------- general pieces
def frames(cs, ref=None):
    """parallel-transported frames along a polyline"""
    cs = [np.asarray(c, float) for c in cs]; out = []; n = None
    for i in range(len(cs)):
        t = unit(cs[min(i + 1, len(cs) - 1)] - cs[max(i - 1, 0)])
        if n is None: n = np.asarray(ref, float) if ref is not None else (V3(0, 1, 0) if abs(t[1]) < .9 else V3(1, 0, 0))
        n = unit(n - t * n.dot(t)); out.append((cs[i], t, n, np.cross(t, n)))
    return out


def tube(mb, paths, radii, sides, m=0, cap=True, uvl=0.1, uv=None, flat=1.0, ref=None):
    """paths: one polyline per shape (or one); radii: number or per point"""
    paths = [paths] if not isinstance(paths[0][0], (list, tuple, np.ndarray)) else paths
    fr = [frames(p, ref) for p in paths]; n = len(paths[0]); rings = []; l = 0
    rad = [radii] * n if np.isscalar(radii) else list(radii)
    for i in range(n):
        if i: l += np.linalg.norm(fr[0][i][0] - fr[0][i - 1][0])
        ring = []
        for j in range(sides + 1):
            a = 2 * math.pi * j / sides
            ring.append(mb.v([c + (nn * math.cos(a) * flat + b * math.sin(a)) * rad[i] for c, t, nn, b in (x[i] for x in fr)],
                             uv or (j / sides, l / uvl), (j / sides * 2, l / uvl)))
        rings.append(ring)
    for i in range(n - 1):
        for j in range(sides): mb.f(rings[i][j], rings[i][j + 1], rings[i + 1][j + 1], rings[i + 1][j], m=m)
    if cap:
        for e, sg in ((0, 1), (n - 1, -1)):
            ids = [mb.v([mb.S[k][q] for k in range(mb.n)], uv or (.5, .5)) for q in rings[e][:-1]]
            mb.f(*(ids[::-1] if sg > 0 else ids), m=m)


def box(mb, c, size, m=0, ax=None, uv=(.5, .5), bev=0.0):
    """box with split edges; ax = three axes; bev chamfers the four edges along the third axis"""
    ax = np.eye(3) if ax is None else np.array([unit(np.asarray(a, float)) for a in ax]); hx, hy, hz = np.asarray(size, float) / 2
    b = min(bev, hx * .9, hy * .9)
    pr = [(-hx + b, -hy), (hx - b, -hy), (hx, -hy + b), (hx, hy - b), (hx - b, hy), (-hx + b, hy), (-hx, hy - b), (-hx, -hy + b)] if b else [(-hx, -hy), (hx, -hy), (hx, hy), (-hx, hy)]
    P = lambda x, y, z: np.asarray(c, float) + ax[0] * x + ax[1] * y + ax[2] * z
    n = len(pr); flip = np.dot(np.cross(ax[0], ax[1]), ax[2]) < 0
    def face(ps): 
        ids = [mb.v(p, uv) for p in ps]; mb.f(*(ids[::-1] if flip else ids), m=m)
    for i in range(n):
        a, d = pr[i], pr[(i + 1) % n]; face([P(*a, -hz), P(*d, -hz), P(*d, hz), P(*a, hz)])
    face([P(*a, hz) for a in pr]); face([P(*a, -hz) for a in pr[::-1]])


def torus(mb, c, axis, R, r, m, n1=16, n2=6):
    axis = unit(np.asarray(axis, float)); e1 = unit(np.cross(axis, V3(1, 0, 0) if abs(axis[0]) < .9 else V3(0, 0, 1))); e2 = np.cross(axis, e1)
    g = [[mb.v(np.asarray(c, float) + (e1 * math.cos(2 * math.pi * i / n1) + e2 * math.sin(2 * math.pi * i / n1)) * (R + r * math.cos(2 * math.pi * j / n2)) + axis * r * math.sin(2 * math.pi * j / n2)) for j in range(n2)] for i in range(n1)]
    for i in range(n1):
        for j in range(n2): mb.f(g[i][j], g[(i + 1) % n1][j], g[(i + 1) % n1][(j + 1) % n2], g[i][(j + 1) % n2], m=m)


# ---------------------------------------------------------------- fabric
def uvs(p, s, q):
    u, v = turn(p, s * q, s); y = float(pt(p, s, q)[1])
    return ((float(winv(u)) + 1) / 2, (float(winv(v)) + 1) / 2), (H * s * q / .05, (y if s > .55 else 2 - H * s) / .05)


_pt, _nrm, _C = pt, nrm, {}


def _memo(fn, tag):
    def g(p, s, q, r=1.0):
        k = (tag, int(p), float(s), float(q), r)
        if k not in _C: _C[k] = fn(p, s, q, r)
        return _C[k]
    return g


pt, nrm = _memo(_pt, 0), _memo(_nrm, 1)


def surf(p, s, q, off):
    return [pt(p, s, q, r) + nrm(p, s, q, r) * off for r in RS]


def grid(mb, p, S_, Q_, off, inward=False, cut=None, m=0):
    """panel p over rows S_ x columns Q_, off = metres outward; cut = (sd(x, y), keep_inside) trims it along sd = 0"""
    cache = {}; sd = cut[0] if cut else None
    def V(s, q):
        k = (round(s, 7), round(q, 7))
        if k not in cache: cache[k] = mb.v(surf(p, s, q, off), *uvs(p, s, q))
        return cache[k]
    def val(s, q):
        P = pt(p, s, q); return float(sd(P[0], P[1]))
    def emit(poly):
        ids = [V(*a) for a in poly]
        for i in range(1, len(ids) - 1): mb.f(*((ids[0], ids[i + 1], ids[i]) if inward else (ids[0], ids[i], ids[i + 1])), m=m)
    for i in range(len(S_) - 1):
        for j in range(len(Q_) - 1):
            c = [(S_[i], Q_[j]), (S_[i + 1], Q_[j]), (S_[i + 1], Q_[j + 1]), (S_[i], Q_[j + 1])]
            if not cut: emit(c); continue
            for tri in ((c[0], c[1], c[2]), (c[0], c[2], c[3])):
                vs = [val(*a) * (-1 if cut[1] else 1) for a in tri]             # keep vs > 0
                if min(vs) >= -1e-6: emit(tri); continue
                if max(vs) <= 1e-6: continue
                out = []
                for a in range(3):
                    b = (a + 1) % 3
                    if vs[a] >= 0: out.append(tri[a])
                    if vs[a] * vs[b] < 0:
                        A_, B_ = np.array(tri[a]), np.array(tri[b]); lo, hi = 0., 1.
                        if tri[a] > tri[b]: A_, B_ = B_, A_                     # same cut from both neighbours
                        sg = val(*A_)
                        for _ in range(26):
                            mid = (lo + hi) / 2
                            if val(*(A_ + (B_ - A_) * mid)) * sg > 0: lo = mid
                            else: hi = mid
                        out.append(tuple(A_ + (B_ - A_) * (lo + hi) / 2))
                emit(out)


def sq(x, y):
    """front-style panel point at (across, height) -> (s, q)"""
    s = float(finv(y)); return s, float(np.clip(x / (H * s), -.999, .999))


def ribbon(mb, p, line, width, m, lift=.003, side=1, uv=(.5, .5), crown=.0015, closed=False, base=0.006, shift=0):
    """a flat tape along line = [(s, q)] on panel p, outside (side 1) or inside (-1); crown raises its middle"""
    n = len(line); rows = []
    for i, (s, q) in enumerate(line):
        a, b = (line[(i - 1) % n], line[(i + 1) % n]) if closed else (line[max(i - 1, 0)], line[min(i + 1, n - 1)])
        ps = [[] for _ in range(4)]
        for r in RS:
            c = pt(p, s, q, r); nn = nrm(p, s, q, r); t = pt(p, *b, r) - pt(p, *a, r); t = unit(t - nn * nn.dot(t)); w_ = np.cross(nn, t)
            o = nn * side; h0 = 0 if side > 0 else base + .0035      # the inner skin is coarser: clear its flats
            for k, (e, h) in enumerate(((-.5, .0006 if side > 0 else -.003), (-.22, lift + crown), (.22, lift + crown), (.5, .0006 if side > 0 else -.003))): ps[k].append(c + o * (h0 + h) + w_ * (e * width + shift))
        rows.append([mb.v(x, uv, (k * width / .15, i * .2)) for k, x in enumerate(ps)])
    for i in range(n if closed else n - 1):
        for k in range(3):
            a = rows[i][k], rows[i][k + 1], rows[(i + 1) % n][k + 1], rows[(i + 1) % n][k]
            mb.f(*(a if side < 0 else a[::-1]), m=m)


def arc_door(n=30, grow=0.0):
    th = np.linspace(-math.pi / 2, math.pi / 2, n)
    return [sq(DX0 + (DRX + grow) * math.cos(a), DY0 + (DRY + grow) * math.sin(a)) for a in th]


BODY, WEB = 0, 1
Sr = lambda n: [float(x) for x in w(np.linspace(0, 1, n + 1))]
Ql = lambda n: [float(x) for x in np.linspace(-1, 1, n + 1)]
body = MB(3); door = MB(3)
for p in range(4):
    cut = (door_sd, False) if p == 0 else None
    grid(body, p, Sr(24), Ql(22 if p == 0 else 14), 0, cut=cut)
    grid(body, p, Sr(20 if p == 0 else 12), Ql(18 if p == 0 else 10), -.006, inward=True, cut=cut)
grid(door, 0, Sr(24), Ql(22), 0, cut=(door_sd, True)); grid(door, 0, Sr(24), Ql(22), -.006, inward=True, cut=(door_sd, True))

# roof cap: a second skin over the poles, brow over the door, vent at the back
for p in range(4):
    NR, NQ = 9, 16; sk = []
    for side, d in ((1, 0), (-1, -.004)):
        g = []
        for i in range(NR + 1):
            row = []
            for q in Ql(NQ):
                s = float(cap_edge(p, q)) * (i / NR); o = float(cap_off(p, s, q)) + d
                ps = []
                for r in RS:
                    n = nrm(p, s, q, r); up = V3(0, 1, 0); n = unit(n * min(1, s * 4) + up * max(0, 1 - s * 4) + up * .0)
                    if abs(q) > .98: n = unit(nrm(p, s, q, r) + nrm((p + (1 if q > 0 else 3)) % 4, s, -q, r) + up * .02)   # both panels meet on the ridge
                    ps.append(pt(p, s, q, r) + n * o * (.45 + .55 * r))
                row.append(body.v(ps, *uvs(p, s, q)))
            g.append(row)
        for i in range(NR):
            for j in range(NQ):
                a = g[i][j], g[i + 1][j], g[i + 1][j + 1], g[i][j + 1]; body.f(*(a if side > 0 else a[::-1]))
        sk.append(g)
    # bound edge: a dark hem wrapped round both skins
    rows = []
    for j in range(NQ + 1):
        a, b = sk[0][NR][j], sk[1][NR][j]; up = sk[0][NR - 1][j]; ps = [[] for _ in range(4)]
        for k in range(3):
            A_, B_, U_ = body.S[k][a], body.S[k][b], unit(body.S[k][up] - body.S[k][a]); n = unit(A_ - B_)
            for e, x in enumerate((A_ + U_ * .016 + n * .0012, A_ - U_ * .003 + n * .0022, B_ - U_ * .003 - n * .0022, B_ + U_ * .016 - n * .0012)): ps[e].append(x)
        rows.append([body.v(x) for x in ps])
    for j in range(NQ):
        for e in range(3): body.f(rows[j][e], rows[j][e + 1], rows[j + 1][e + 1], rows[j + 1][e], m=WEB)

# windows: bound edges, a rolled-up storm flap under each sill with three ties
y0, y1, qm = WIN
for p in (1, 2, 3):
    col = lambda y, k: (float(finv(y)), k * qm)
    loop = [col(y0, k) for k in np.linspace(-1, 1, 11)] + [col(y, 1) for y in np.linspace(y0, y1, 7)[1:]] + [col(y1, k) for k in np.linspace(1, -1, 9)[1:]] + [col(y, -1) for y in np.linspace(y1, y0, 7)[1:-1]]
    ribbon(body, p, loop, .024, WEB, lift=.0016, crown=.0004, closed=True); ribbon(body, p, loop, .024, WEB, lift=.0016, crown=.0004, side=-1, closed=True)
    ss = float(finv(y0 - .045)); ks = np.linspace(-.97, .97, 15)
    path = [[pt(p, ss, k * qm, r) + nrm(p, ss, k * qm, r) * .024 for k in ks] for r in RS]
    rad = [.012] + [.021 + .0025 * math.sin(i * 2.1 + p) for i in range(1, 14)] + [.012]
    tube(body, path, rad, 8, BODY, uv=uvs(p, float(finv(.34)), .3)[0])
    for i in (2, 7, 12):
        tube(body, [[P[i] + unit(P[i + 1] - P[i - 1]) * e for e in (-.007, .007)] for P in path], .0255, 9, WEB)

# door: zipper round the curve, seam at the hinge, bound window, ties for the rolled door
for sd in (1, -1):
    ribbon(body, 0, arc_door(34, .008), .034, WEB, side=sd, lift=.0014, crown=.0004)
    zp = arc_door(40, .003); zo = .0035 if sd > 0 else -.0125            # the coil on its tape
    tube(body, [[pt(0, s, q, r) + nrm(0, s, q, r) * zo for s, q in zp] for r in RS], .0034, 6, WEB)
    ribbon(body, 0, [sq(DX0 - .008, y) for y in np.linspace(DY0 - DRY, DY0 + DRY, 10)], .020, WEB, side=sd, lift=.0014, crown=.0004)
    x0, wy0, rx, ry = DX0 + .09, .62, DRX - .21, .26
    loop = [sq(x0 + rx * math.cos(a), wy0 + ry * math.sin(a)) for a in np.linspace(0, math.pi / 2, 14)] + [sq(x0, y) for y in np.linspace(wy0 + ry, wy0, 6)[1:]] + [sq(x, wy0) for x in np.linspace(x0, x0 + rx, 8)[1:-1]]
    ribbon(door, 0, loop, .020, BODY, side=sd, uv=DARK, lift=.0016, crown=.0004, closed=True)

# gear pockets inside the side walls
for p in (1, 3):
    for q0 in (-.52, .06):
        top, bot = float(finv(.36)), float(finv(.17)); qs = np.linspace(q0, q0 + .46, 9); g = []
        for i, s in enumerate((bot, (bot * 2 + top) / 3, top)):
            g.append([body.v([pt(p, s, q, r) - nrm(p, s, q, r) * (.007 + (0, .02, .022)[i] * math.sin(math.pi * k / 8) ** .5 * (.4 + .6 * r)) for r in RS], DARK, (k, i * 3)) for k, q in enumerate(qs)])
        for i in range(2):
            for k in range(8): body.f(g[i][k], g[i][k + 1], g[i + 1][k + 1], g[i + 1][k])
        for i in range(2):
            for k in range(8): body.f(*[body.v([body.S[r][x] for r in range(3)], DARK) for x in (g[i][k], g[i + 1][k], g[i + 1][k + 1], g[i][k + 1])])
        rim = [[body.S[r][x] for x in g[2]] for r in range(3)]
        tube(body, rim, .004, 5, WEB)

# ---------------------------------------------------------------- poles
def pole_mesh(d):
    mb = MB(3); ts = np.linspace(-1, 1, 1601); P = pole(d, ts, 1.0)
    L = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(P, axis=1), axis=0))]); tot = L[-1]; sec = tot / 9
    at = lambda l: float(np.interp(l, L, ts))
    path = lambda ls: [[pole(d, at(l), r) for l in ls] for r in RS]
    ref = V3(1, 0, 1 if d == 0 else -1) / math.sqrt(2)
    for k in range(9):                                                   # sections, ferrules, end tips
        tube(mb, path(np.linspace(k * sec, (k + 1) * sec, 9)), POLE_R, 8, 0, cap=False, ref=ref)
        if k: c = k * sec; tube(mb, path([c - .034, c - .032, c + .032, c + .034]), [POLE_R, POLE_R + .0013, POLE_R + .0013, POLE_R], 8, 1, ref=ref)
    for a, b in ((0, 1), (tot, -1)):
        tube(mb, path([a, a + b * .003, a + b * .045, a + b * .048]), [.004, POLE_R + .0014, POLE_R + .0014, POLE_R], 8, 1, ref=ref)
    for l in [x for e in (.22, .5, .78) for x in (e, tot - e)] + ([tot / 2] if d else []):
        hub = l == tot / 2; hw = .024 if hub else .015
        tube(mb, path([l - hw, l - hw + .004, l + hw - .004, l + hw]), [POLE_R + .001, POLE_R + .0045, POLE_R + .0045, POLE_R + .001], 8, 2, ref=ref)
        if not hub:                                                      # the clip's hook down onto the seam
            t = at(l); rows = []
            for e in (-.009, .009):
                for o in (0, 1):
                    ps = []
                    for r in RS:
                        c = pole(d, at(l + e), r); tg = unit(pole(d, at(l + .01), r) - pole(d, at(l - .01), r)); n = np.cross(tg, ref); n *= np.sign(n[1] + 1e-9)
                        ps.append((c, n))
                    rows.append([[c + ref * sx * .004 - n * (.013 * o) for c, n in ps] for sx in (-1, 1)])
            q = [mb.v(x) for r_ in rows for x in r_]
            for a in ((0, 2, 6, 4), (1, 5, 7, 3), (0, 1, 3, 2), (4, 6, 7, 5)): mb.f(*a, m=2); mb.f(*a[::-1], m=2)
    return mb


# ---------------------------------------------------------------- small pitched parts
def corner_mesh():
    """origin at the body corner on the ground, +Z out along the diagonal: pole grommet at 0, stake hole at 0.075"""
    mb = MB()
    box(mb, (0, .0035, .032), (.040, .004, .150), 0, bev=.001); box(mb, (0, .0060, .032), (.032, .0025, .146), 0, bev=.0008)
    for a in (-1, 1): box(mb, (a * .040, .0045, -.045), (.026, .003, .115), 0, ax=((math.cos(a * .78), 0, math.sin(a * .78)), (0, 1, 0), (-math.sin(a * .78), 0, math.cos(a * .78))))
    tube(mb, [V3(0, .006, 0), V3(0, .0090, 0), V3(0, .0098, 0)], [.024, .024, .022], 20, 2)
    torus(mb, (0, .0105, 0), (0, 1, 0), .0145, .0042, 1, 22, 8); torus(mb, (0, .0085, .075), (0, 1, 0), .0115, .0034, 1, 20, 8)
    tube(mb, [V3(0, .0098, 0), V3(0, .0102, 0)], .0120, 16, 2)
    # ladder-lock buckle between them, strap tail through it
    for x in (-.021, .021): box(mb, (x, .010, .040), (.006, .007, .030), 2, bev=.0015)
    for z in (.028, .040, .052): box(mb, (0, .0105, z), (.040, .005, .005), 2, bev=.0012)
    return mb


def door_roll_mesh():
    mb = MB(); ys = np.linspace(.155, .985, 18); cs = []
    for y in ys: s, q = sq(DX0 - .035, y); cs.append(pt(0, s, q) + nrm(0, s, q) * .037)
    rad = [.030 + .003 * math.sin(i * 1.7) + .002 * math.sin(i * 4.1) for i in range(18)]; rad[0] = rad[-1] = .026
    c0 = uvs(0, *sq(.0, .42))[0]
    tube(mb, cs, rad, 12, 0, uv=c0)
    for e, sg in ((0, -1), (17, 1)):                                     # the rolled layers at the ends
        t = unit(cs[1] - cs[0]) if e == 0 else unit(cs[-1] - cs[-2]); b1 = unit(np.cross(t, V3(0, 0, 1))); b2 = np.cross(t, b1)
        tube(mb, [cs[e] + t * sg * .002 + (b1 * math.cos(a) + b2 * math.sin(a)) * (.005 + a * .0013) for a in np.linspace(0, 14, 34)], .0021, 4, 0, uv=c0)
    for i in (4, 13):
        t = unit(cs[i + 1] - cs[i - 1]); tube(mb, [cs[i] - t * .009, cs[i] - t * .008, cs[i] + t * .008, cs[i] + t * .009], [.033, .0365, .0365, .033], 14, 1)
        tube(mb, [cs[i] + V3(.012, 0, .034), cs[i] + V3(-.022, -.006, .036)], .005, 7, 1)
    return mb


def floor_mesh():
    mb = MB(); t = 2 * H / .25                                           # unit slab, top at +0.5; TentManager scales it
    mb.f(*[mb.v(V3(x, .5, z), ((x + .5) * t, (z + .5) * t)) for x, z in ((-.5, -.5), (-.5, .5), (.5, .5), (.5, -.5))])
    for (x0, z0), (x1, z1) in (((-.5, -.5), (.5, -.5)), ((.5, -.5), (.5, .5)), ((.5, .5), (-.5, .5)), ((-.5, .5), (-.5, -.5))):
        mb.f(*[mb.v(V3(*a), (0, 0)) for a in ((x0, -.5, z0), (x0, .5, z0), (x1, .5, z1), (x1, -.5, z1))])
    return mb


def zip_mesh():
    """slider and pull on the door's edge; pivot at the slider, +Z out"""
    mb = MB()
    box(mb, (0, 0, .004), (.013, .024, .007), 0, bev=.003); box(mb, (0, .002, .009), (.005, .015, .004), 0, bev=.001)
    torus(mb, (0, -.012, .009), (0, .3, 1), .006, .0014, 0, 12, 5)
    tube(mb, [V3(0, -.017, .009), V3(.002, -.035, .012), V3(-.001, -.055, .011)], .0016, 6, 1)
    tube(mb, [V3(-.001, -.052, .011), V3(-.001, -.056, .011), V3(0, -.088, .011), V3(0, -.092, .011)], [.004, .0062, .0052, .003], 10, 2)
    return mb


def hook_mesh():
    """webbing from the ceiling (0.124 above the pivot) down to a ring for a lantern"""
    mb = MB()
    box(mb, (0, .066, 0), (.020, .118, .002), 0); box(mb, (0, .062, .0035), (.020, .100, .002), 0); box(mb, (0, .122, 0), (.055, .003, .030), 0, bev=.001)
    box(mb, (0, .014, .0015), (.022, .010, .007), 0, bev=.002)
    torus(mb, (0, -.004, .0015), (0, 0, 1), .0135, .0024, 1, 18, 7)
    return mb


# ---------------------------------------------------------------- pickup parts
def stake_mesh():
    """shepherd's hook, tip at -0.15, hook toward +Z"""
    mb = MB(); r = .0029; R = .0135; top = .128
    pts = [V3(0, -.15, 0), V3(0, -.128, 0), V3(0, -.05, 0), V3(0, .05, 0), V3(0, top, 0)] + [V3(0, top + R * math.sin(a), R - R * math.cos(a)) for a in np.linspace(.3, 3.75, 13)]
    tube(mb, pts, [.0005, r, r, r, r] + [r] * 12 + [r * .75], 10, 0, ref=(1, 0, 0)); return mb


def sack_mesh():
    """compression sack along X, 0.5 m: 0 cloth, 1 webbing, 2 plastic"""
    mb = MB(); nx, nr = 26, 20
    prof = lambda t: (.100 * (1 - max(0, (.10 - t) / .10) ** 2.6) ** .5 if t < .10 else (.100 - .074 * ((t - .84) / .16) ** 1.4 if t > .84 else .100))
    P = lambda t, a: (lambda x, rr: V3(x, rr * math.cos(a) * .97, rr * math.sin(a)))(-.25 + .5 * t,
        max(prof(t), .004) * (1 + .018 * math.sin(3 * a + 8 * t) + .012 * math.sin(7 * a - 21 * t)) * (1 - .055 * sum(math.exp(-((t - c) / .035) ** 2) for c in (.28, .68))) * (1 + (.16 * (t - .84) / .16 * math.sin(10 * a) if t > .84 else 0)))
    tt = [0, .012, .035, .065] + list(np.linspace(.10, .84, nx - 9)) + [.88, .92, .96, .985, 1.0]
    g = [[mb.v(P(t, 2 * math.pi * j / nr), (j / nr * 2.5, t * 2)) for j in range(nr + 1)] for t in tt]
    for i in range(len(g) - 1):
        for j in range(nr): mb.f(g[i][j], g[i][j + 1], g[i + 1][j + 1], g[i + 1][j])
    for e, x in ((0, -.25), (-1, .247)):
        c = mb.v(V3(x, 0, 0), (0, 0)); 
        for j in range(nr): mb.f(*((c, g[e][j + 1], g[e][j]) if e == 0 else (c, g[e][j], g[e][j + 1])))
    for t in (.28, .68):                                                 # compression straps with buckles
        x = -.25 + .5 * t; rows = []
        for j in range(nr + 1):
            a = 2 * math.pi * j / nr; b = P(t, a); o = unit(V3(0, b[1], b[2])); rows.append([mb.v(b * V3(0, 1, 1) + V3(x + dx, 0, 0) + o * h, (dx * 20, j)) for dx, h in ((-.0125, -.001), (-.0115, .0032), (.0115, .0032), (.0125, -.001))])
        for j in range(nr):
            for k in range(3): mb.f(rows[j][k], rows[j + 1][k], rows[j + 1][k + 1], rows[j][k + 1], m=1)
        b = P(t, 1.05); o = unit(V3(0, b[1], b[2])); s = np.cross(V3(1, 0, 0), o)
        box(mb, b * V3(0, 1, 1) + V3(x, 0, 0) + o * .005, (.030, .007, .030), 2, ax=(V3(1, 0, 0), o, s), bev=.003)
        box(mb, b * V3(0, 1, 1) + V3(x, 0, 0) + o * .0055 - s * .021, (.022, .005, .020), 2, ax=(V3(1, 0, 0), o, s), bev=.002)
        for e in (-.0125, .0125): box(mb, b * V3(0, 1, 1) + V3(x + e, 0, 0) + o * .0055 - s * .016, (.005, .006, .018), 2, ax=(V3(1, 0, 0), o, s), bev=.0015)   # side release
    hy = lambda x: .097 + .013 * math.sin(math.pi * (x + .11) / .20)     # grab handle between them
    hp = [V3(x, hy(x), 0) for x in np.linspace(-.11, .09, 11)]; rows = []
    for c in hp: rows.append([mb.v(c + V3(0, dy, dz)) for dz, dy in ((-.012, 0), (.012, 0), (.012, -.003), (-.012, -.003))])
    for i in range(10):
        for k in range(4): mb.f(rows[i][k], rows[i][(k + 1) % 4], rows[i + 1][(k + 1) % 4], rows[i + 1][k], m=1)
    torus(mb, (.232, 0, 0), (1, 0, 0), .036, .0032, 1, 18, 6)            # drawcord, lock and tails
    tube(mb, [V3(.236, .034, .008), V3(.252, .030, .010), V3(.262, .018, .012)], .0022, 5, 1)
    box(mb, (.266, .012, .013), (.014, .022, .014), 2, bev=.004)
    for z in (-.004, .006): tube(mb, [V3(.267, .002, .013 + z), V3(.272, -.022, .016 + z * 2), V3(.268, -.045, .018 + z * 4)], .0019, 5, 1)
    return mb


def mark_mesh():
    """floats over a grommet a held pole can go into: a ring round it and an arrow down to it"""
    mb = MB(); torus(mb, (0, .012, 0), (0, 1, 0), .075, .007, 0, 24, 6)
    tube(mb, [V3(0, y, 0) for y in (.09, .19, .192, .34)], [.001, .042, .014, .014], 10, 0, ref=(1, 0, 0)); return mb


def pole_straight_mesh():
    mb = MB(); Lp = 3.7; sec = Lp / 9; P = lambda *l: [V3(0, x - Lp / 2, 0) for x in l]
    tube(mb, P(0, Lp), POLE_R, 10, 0, cap=False, ref=(1, 0, 0))
    for k in range(1, 9): c = k * sec; tube(mb, P(c - .034, c - .032, c + .032, c + .034), [POLE_R, POLE_R + .0013, POLE_R + .0013, POLE_R], 10, 1, ref=(1, 0, 0))
    for a, b in ((0, 1), (Lp, -1)): tube(mb, P(*sorted((a, a + b * .003, a + b * .045, a + b * .048))), [.004, POLE_R + .0014, POLE_R + .0014, POLE_R][::b], 10, 1, ref=(1, 0, 0))
    return mb


def pole_folded_mesh():
    """nine 0.42 m sections in a hexagonal bundle on their shock cord, along Y, two straps"""
    mb = MB(); d = .0137; pts = [(0, 0)] + [(d * math.cos(a), d * math.sin(a)) for a in np.arange(6) * math.pi / 3 + .2] + [(d * 1.75 * math.cos(a), d * 1.75 * math.sin(a)) for a in (.72, 1.77)]
    lo, hi = [], []
    for k, (x, z) in enumerate(pts):
        o = .005 * math.sin(k * 2.3); a, b = V3(x, -.21 + o, z), V3(x, .21 + o, z); lo.append(a); hi.append(b); u = V3(0, 1, 0)
        tube(mb, [a, b], POLE_R, 9, 0, ref=(1, 0, 0)); e, s = (b, -1) if k % 2 else (a, 1)
        tube(mb, [e + u * s * y for y in ((-.002, 0, .055, .057) if s > 0 else (.057, .055, 0, -.002))], [POLE_R, POLE_R + .0013, POLE_R + .0013, POLE_R], 9, 1, ref=(1, 0, 0))
    for k in range(8):                                                   # cord loops from section to section
        a, b, s = (hi[k], hi[k + 1], 1) if k % 2 == 0 else (lo[k], lo[k + 1], -1)
        tube(mb, [a, a + V3(0, s * .010, 0), (a + b) / 2 + V3(0, s * .017, 0), b + V3(0, s * .010, 0), b], .0014, 5, 2)
    c = V3(.006, 0, .009)
    for y in (-.11, .10): tube(mb, [c + V3(0, y + e, 0) for e in (-.010, -.009, .009, .010)], [.027, .0295, .0295, .027], 14, 2, cap=True)
    return mb


def roll_mesh():
    """the tent still rolled up, in the space of Unity's cylinder (radius 0.5, y -1..1): TentManager stretches it"""
    mb = MB(); ny, nr = 36, 20; rs = np.random.RandomState(3); ph = rs.uniform(0, 6.28, 8)
    def R(y, a): return .488 + .012 * math.sin(y * 21 + ph[0] + 1.2 * math.sin(a + ph[1])) * math.sin(2 * a + ph[2]) - .02 * sum(math.exp(-((y - c) / .02) ** 2) for c in (-.55, .55)) - (.03 if abs(y) > .995 else 0)
    a0 = .6
    ys = np.linspace(-1, 1, ny + 1); g = [[mb.v(V3(R(y, a) * math.cos(a), y, R(y, a) * math.sin(a)), (a / 2.1, y * 5.2)) for a in np.linspace(0, 2 * math.pi, nr + 1)] for y in ys]
    for i in range(ny):
        for j in range(nr): mb.f(g[i][j], g[i + 1][j], g[i + 1][j + 1], g[i][j + 1])
    for e, s in ((0, -1), (ny, 1)):                                      # spiral of layers at both ends
        turns = 4.0; n = 72; o = []
        for k in range(n + 1):
            a = 2 * math.pi * turns * k / n; r0 = .04 + .42 * k / n; r1 = r0 + .105
            o.append([mb.v(V3(r * math.cos(a), s * y, r * math.sin(a)), (a / 2.1, y)) for r, y in ((r0, .985), (r0 + .012, .999), (min(r1 - .035, .47), .999), (min(r1, .475), .985))])
        for k in range(n):
            for j in range(3): q = (o[k][j], o[k + 1][j], o[k + 1][j + 1], o[k][j + 1]); mb.f(*(q if s < 0 else q[::-1]))
        c = mb.v(V3(0, s * .984, 0)); ring = [mb.v(V3(.47 * math.cos(a), s * .984, .47 * math.sin(a))) for a in np.linspace(0, 2 * math.pi, nr + 1)]
        for j in range(nr): mb.f(*((c, ring[j], ring[j + 1]) if s < 0 else (c, ring[j + 1], ring[j])))
    return mb


# ---------------------------------------------------------------- build and export
def build(name, mb, mats, recalc=False):
    """one object per material; normals stay split where the builder split the vertices"""
    out = []; tris = 0
    for k, mn in enumerate(mats):
        fs = [f for f, m in zip(mb.F, mb.M) if m == k]
        if not fs: print("EMPTY", name, mn); continue
        ids = sorted({i for f in fs for i in f}); ix = {v: i for i, v in enumerate(ids)}
        B = lambda S: [(float(S[i][0]), float(S[i][2]), float(S[i][1])) for i in ids]
        nm = name + "__" + mn; me = bpy.data.meshes.new(nm); me.from_pydata(B(mb.S[0]), [], [tuple(ix[i] for i in f)[::-1] for f in fs])
        me.materials.append(bpy.data.materials.get("tent_" + mn) or bpy.data.materials.new("tent_" + mn))
        for ln, uv in (("UV0", mb.u0), ("UV1", mb.u1)):
            la = me.uv_layers.new(name=ln)
            for lp in me.loops: la.data[lp.index].uv = [float(x) for x in uv[ids[lp.vertex_index]]]
        me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
        o = bpy.data.objects.new(nm, me); bpy.context.scene.collection.objects.link(o)
        if recalc:
            import bmesh
            bm = bmesh.new(); bm.from_mesh(me); bmesh.ops.recalc_face_normals(bm, faces=bm.faces); bm.to_mesh(me); bm.free()
        if mb.n > 1:
            o.shape_key_add(name="Basis")
            for q, sn in ((1, "mid"), (2, "down")):
                kb = o.shape_key_add(name=sn, from_mix=False); kb.data.foreach_set("co", np.array(B(mb.S[q])).ravel())
        n = sum(len(f) - 2 for f in fs); tris += n; out.append(o); print("  %-32s %6d tris %6d verts" % (nm, n, len(ids)))
    co = np.array(mb.S[0]); report[name] = {"tris": tris, "min": co.min(0).round(3).tolist(), "max": co.max(0).round(3).tolist()}
    return out


def export(objs, name):
    for o in bpy.data.objects: o.select_set(o in objs)
    bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, name + ".fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
                             mesh_smooth_type="OFF", add_leaf_bones=False, bake_anim=False, path_mode="STRIP", object_types={"MESH"}, bake_space_transform=True, use_mesh_modifiers=False)


for o in list(bpy.data.objects): bpy.data.objects.remove(o)
pitch = build("tent_body", body, ["body", "webbing"]) + build("tent_door", door, ["body"])
for d in (0, 1): pitch += build("tent_pole_%d" % d, pole_mesh(d), ["pole", "alu", "plastic"])
pitch += build("tent_corner", corner_mesh(), ["webbing", "alu", "plastic"], True) + build("tent_door_roll", door_roll_mesh(), ["body", "webbing"], True) + build("tent_floor", floor_mesh(), ["floor"])
parts = build("tent_stake", stake_mesh(), ["alu"], True) + build("tent_sack", sack_mesh(), ["fly_tile", "webbing", "plastic"], True) + build("tent_pole_straight", pole_straight_mesh(), ["pole", "alu"], True)
parts += build("tent_pole_folded", pole_folded_mesh(), ["pole", "alu", "cord"], True) + build("tent_zip", zip_mesh(), ["alu", "cord", "plastic"], True) + build("tent_hook", hook_mesh(), ["webbing", "alu"], True) + build("tent_roll", roll_mesh(), ["roll"]) + build("tent_mark", mark_mesh(), ["ghost"], True)
export(pitch, "tent_pitch"); export(parts, "tent_parts")
tab = lambda x, y, o: [x, y, round(float(pt(0, *sq(x, y))[2]) + o, 3)]
report["doorTabShut"] = tab(.27, .554, .014); report["doorTabOpen"] = tab(-.42, .52, .07)
json.dump(report, open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "tent_report.json"), "w"), indent=1)
print({k: (v["tris"], v["min"], v["max"]) if isinstance(v, dict) else v for k, v in report.items()})
