# Builds the 4-person dome tent for Assets/CampfireTent (all geometry procedural, see tent_geo.py) and renders previews.
#   tent_pitch.fbx  body (outer+inner skin, lift loops; blend shapes "mid" and "down"), door panel (same shapes),
#                   pole arcs 0/1 (segmented with ferrules + body clips; same shapes), fly back/front (static, with
#                   guy-out loops, guy lines and stakes), corner hardware (webbing, grommet, buckle, stake loop),
#                   rolled-up door, floor slab
#   tent_parts.fbx  shepherd's-hook stake, stuff sack, folded pole, straight pole, folded fly, zip pull, lift tab
# Unity: blend shape 0 "mid" = raise 0.5, 1 "down" = raise 0 (poles in, lying); base mesh = standing.
# Axis: built in Unity coordinates. FBX forward -Z up Y + bake_space_transform, Unity bakeAxisConversion: Blender
# (x, y, z) arrives in Unity as (x, z, y) (seen in Cor's 12-03 VR run: with the old Blender point (-X, -Z, Y) the whole
# tent arrived turned 180 degrees, door at -Z, so the door tab, the doorway collider and the corner loops were on the
# wrong side). Blender point = (X, Z, Y) now (round 13).
# Usage: blender -b --factory-startup -P make_tent.py -- <models out> <textures dir> <renders dir> [render]
import bpy, bmesh, sys, os, json, math
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from tent_geo import *

argv = sys.argv[sys.argv.index("--") + 1:]
OUT, TEX, REN = argv[0], argv[1], argv[2]
RENDER = len(argv) > 3 and argv[3] == "render"
os.makedirs(OUT, exist_ok=True); os.makedirs(REN, exist_ok=True)
RS = (1.0, 0.5, 0.0)          # base, mid, down
report = {}


def to_b(P): P = np.asarray(P, float); return np.stack([P[:, 0], P[:, 2], P[:, 1]], 1)


def clear():
    for o in list(bpy.data.objects): bpy.data.objects.remove(o)
    for m in list(bpy.data.meshes): bpy.data.meshes.remove(m)


def mat(name):
    return bpy.data.materials.get(name) or bpy.data.materials.new(name)


class MB:
    """mesh builder in Unity coordinates; shapes = one vertex list per raise state"""
    def __init__(self, nshapes=1):
        self.S = [[] for _ in range(nshapes)]; self.F = []; self.M = []; self.uv0 = []; self.uv1 = []

    def nv(self): return len(self.S[0])

    def add_v(self, ps, uv0=(0, 0), uv1=None):
        for k in range(len(self.S)): self.S[k].append(tuple(float(t) for t in ps[k if len(ps) > 1 else 0]))
        self.uv0.append(tuple(uv0)); self.uv1.append(tuple(uv1 if uv1 is not None else uv0))
        return self.nv() - 1

    def tri(self, a, b, c, m=0): self.F.append((a, b, c)); self.M.append(m)

    def quad(self, a, b, c, d, m=0): self.F.append((a, b, c, d)); self.M.append(m)

    def ntris(self): return sum(len(f) - 2 for f in self.F)


def build(name, mb, matnames, shape_names=("mid", "down"), recalc=False):
    me = bpy.data.meshes.new(name)
    vb = to_b(mb.S[0])
    faces = [tuple(reversed(f)) for f in mb.F]          # the axis swap mirrors: keep outward winding
    me.from_pydata(vb.tolist(), [], faces); me.update()
    for n in matnames: me.materials.append(mat(n))
    me.polygons.foreach_set("material_index", mb.M)
    me.polygons.foreach_set("use_smooth", [True] * len(faces))
    for lname, uvs in (("UV0", mb.uv0), ("UV1", mb.uv1)):
        lay = me.uv_layers.new(name=lname)
        vi = np.zeros(len(me.loops), int); me.loops.foreach_get("vertex_index", vi)
        arr = np.asarray(uvs, float)[vi]
        lay.data.foreach_set("uv", arr.ravel())
    if recalc:
        bm = bmesh.new(); bm.from_mesh(me); bmesh.ops.recalc_face_normals(bm, faces=bm.faces); bm.to_mesh(me); bm.free()
    o = bpy.data.objects.new(name, me); bpy.context.scene.collection.objects.link(o)
    if len(mb.S) > 1:
        o.shape_key_add(name="Basis")
        for k, sn in enumerate(shape_names):
            sk = o.shape_key_add(name=sn, from_mix=False)
            sk.data.foreach_set("co", to_b(mb.S[k + 1]).ravel())
    report[name] = {"tris": mb.ntris(), "verts": mb.nv()}
    print("MESH", name, mb.ntris(), "tris")
    return o


# ================================================= body ===========================================================
NG = 40
ga = np.linspace(-1, 1, NG + 1)


def snap_door(a, b):
    """moves grid points close to the D outline onto it (smooth door edge)"""
    A2, B2 = np.meshgrid(a, b, indexing="ij")
    X, Y, Z = body(A2, B2, 1.0)
    cell = 1.6 / NG
    for _ in range(8):
        X, Y, Z = body(A2, B2, 1.0)
        sd = door_sd(X, Y)
        near = (Z > 0.35 * H) & (np.abs(sd) < 0.06) & (np.abs(A2) < 0.999) & (np.abs(B2) < 0.999)
        e = 1e-4
        Xa, Ya, _ = body(A2 + e, B2, 1.0); Xb, Yb, _ = body(A2, B2 + e, 1.0)
        ga_ = (door_sd(Xa, Ya) - sd) / e; gb_ = (door_sd(Xb, Yb) - sd) / e
        g2 = ga_ ** 2 + gb_ ** 2 + 1e-12
        step_a = -sd * ga_ / g2; step_b = -sd * gb_ / g2
        ok = near & (np.abs(step_a) < cell * 0.6) & (np.abs(step_b) < cell * 0.6)
        A2 = np.where(ok, A2 + step_a, A2); B2 = np.where(ok, B2 + step_b, B2)
    return A2, B2


A2, B2 = np.meshgrid(ga, ga, indexing="ij")   # plain grid: the D door is cut exactly by clip_skin (round 13, #12)
SHAPES = [np.array(body(A2, B2, r)) for r in RS]                        # 3 x (3, n, n)
NORMS = [body_normal(A2, B2, r) for r in RS]
sdv = door_sd(SHAPES[0][0], SHAPES[0][1])
frontv = SHAPES[0][2] > 0.35 * H


def uv1_metric(P):
    """cumulative arc length along the grid lines of the standing shape, in 5 cm ripstop tiles"""
    X, Y, Z = P
    da = np.sqrt(np.diff(X, axis=0) ** 2 + np.diff(Y, axis=0) ** 2 + np.diff(Z, axis=0) ** 2)
    db = np.sqrt(np.diff(X, axis=1) ** 2 + np.diff(Y, axis=1) ** 2 + np.diff(Z, axis=1) ** 2)
    ua = np.concatenate([np.zeros((1, P.shape[2])), np.cumsum(da, 0)], 0)
    vb = np.concatenate([np.zeros((P.shape[1], 1)), np.cumsum(db, 1)], 1)
    return ua / 0.05, vb / 0.05


U1a, U1b = uv1_metric(SHAPES[0])


def skin(mb, pick_face, inset=0.004, matidx=0):
    """outer and inner skin over the grid quads pick_face(i, j) accepts"""
    idx = {}
    for side in (0, 1):
        ids = -np.ones((NG + 1, NG + 1), int)
        for i in range(NG):
            for j in range(NG):
                if not pick_face(i, j): continue
                for (ii, jj) in ((i, j), (i + 1, j), (i, j + 1), (i + 1, j + 1)):
                    if ids[ii, jj] >= 0: continue
                    ps = []
                    for k in range(3):
                        p = SHAPES[k][:, ii, jj] - (NORMS[k][:, ii, jj] * inset if side else 0)
                        ps.append(p)
                    ids[ii, jj] = mb.add_v(ps, ((A2[ii, jj] + 1) / 2, (B2[ii, jj] + 1) / 2), (U1a[ii, jj], U1b[ii, jj]))
        for i in range(NG):
            for j in range(NG):
                if not pick_face(i, j): continue
                v00, v10, v01, v11 = ids[i, j], ids[i + 1, j], ids[i, j + 1], ids[i + 1, j + 1]
                ac, bc = (ga[i] + ga[i + 1]) / 2, (ga[j] + ga[j + 1]) / 2
                if ac * bc > 0: tris = [(v00, v01, v11), (v00, v11, v10)]     # split along the a=b diagonal
                else: tris = [(v00, v01, v10), (v10, v01, v11)]
                for t in tris:
                    if side: t = (t[0], t[2], t[1])
                    mb.tri(*t, m=matidx)


def face_in_door(i, j):
    c = [(i, j), (i + 1, j), (i, j + 1), (i + 1, j + 1)]
    if not all(frontv[q] for q in c): return False
    sdc = door_sd(np.mean([SHAPES[0][0][q] for q in c]), np.mean([SHAPES[0][1][q] for q in c]))
    return sdc < 0


def sd_ab(a, b):
    """door signed distance at body parameter (a, b) (standing shape); off the front wall: far outside"""
    X, Y, Z = body(np.array(a, float), np.array(b, float), 1.0)
    return float(door_sd(X, Y)) if float(Z) > 0.35 * H else 9.0


def clip_skin(mb, want_door, inset=0.004, matidx=0):
    """outer and inner skin of the whole grid cut exactly along the D door outline (Cor 12-03 #12: the old whole-quad
    split left a stray body triangle in the doorway and a gap at its top). Triangles crossing the outline are split at
    sd = 0 (found by bisection in (a, b)); the new vertices are evaluated on the surface for every raise shape, so the
    body (want_door False) and the door panel (True) meet edge to edge in all three shapes."""
    eps = 2e-4
    SD = np.vectorize(sd_ab)(A2, B2)
    for side in (0, 1):
        cache = {}

        def vert(key, a, b, u1):
            if key in cache: return cache[key]
            ps = []
            for k in range(3):
                p = np.array(body(np.array(a), np.array(b), RS[k]), float)
                if side: p = p - np.array(body_normal(np.array(a), np.array(b), RS[k]), float) * inset
                ps.append(p)
            cache[key] = mb.add_v(ps, ((a + 1) / 2, (b + 1) / 2), u1)
            return cache[key]

        def gv(i, j):
            return {"key": ("g", i, j), "a": A2[i, j], "b": B2[i, j], "s": SD[i, j], "u1": (U1a[i, j], U1b[i, j])}

        def cut(p, q):
            key = ("e",) + tuple(sorted((p["key"], q["key"])))
            lo, hi = 0.0, 1.0
            sp = p["s"]
            for _ in range(40):
                t = (lo + hi) / 2
                st = sd_ab(p["a"] + (q["a"] - p["a"]) * t, p["b"] + (q["b"] - p["b"]) * t)
                if (st < 0) == (sp < 0): lo = t
                else: hi = t
            t = (lo + hi) / 2
            return {"key": key, "a": p["a"] + (q["a"] - p["a"]) * t, "b": p["b"] + (q["b"] - p["b"]) * t, "s": 0.0,
                    "u1": tuple(p["u1"][m] + (q["u1"][m] - p["u1"][m]) * t for m in range(2))}

        def emit(poly):
            if len(poly) < 3: return
            ids = [vert(v["key"], v["a"], v["b"], v["u1"]) for v in poly]
            for k in range(1, len(ids) - 1):
                t = (ids[0], ids[k], ids[k + 1])
                if len(set(t)) < 3: continue
                if side: t = (t[0], t[2], t[1])
                mb.tri(*t, m=matidx)

        for i in range(NG):
            for j in range(NG):
                v00, v10, v01, v11 = gv(i, j), gv(i + 1, j), gv(i, j + 1), gv(i + 1, j + 1)
                ac, bc = (ga[i] + ga[i + 1]) / 2, (ga[j] + ga[j + 1]) / 2
                tris = [(v00, v01, v11), (v00, v11, v10)] if ac * bc > 0 else [(v00, v01, v10), (v10, v01, v11)]
                for tri in tris:
                    cls = [0 if abs(v["s"]) <= eps else (1 if v["s"] > 0 else -1) for v in tri]
                    if -1 not in cls:
                        if not want_door: emit(list(tri))
                        continue
                    if 1 not in cls:
                        if want_door: emit(list(tri))
                        continue
                    pos, neg = [], []
                    for k in range(3):
                        p, q = tri[k], tri[(k + 1) % 3]
                        cp, cq = cls[k], cls[(k + 1) % 3]
                        if cp >= 0: pos.append(p)
                        if cp <= 0: neg.append(p)
                        if cp * cq < 0:
                            c = cut(p, q); pos.append(c); neg.append(c)
                    emit(neg if want_door else pos)


def frame(k, a, b):
    p = np.array(body(np.array(a), np.array(b), RS[k]), float)
    n = body_normal(np.array(a), np.array(b), RS[k]); n = np.array(n, float)
    e = 1e-3
    ta = np.array(body(np.array(a + e), np.array(b), RS[k])) - np.array(body(np.array(a - e), np.array(b), RS[k]))
    ta = ta / np.linalg.norm(ta)
    tb = np.cross(n, ta); tb /= np.linalg.norm(tb)
    return p, n, ta, tb


def ribbon_loop(mb, k_frames, radius, width, m, segs=8, sweep=math.pi):
    """a webbing loop standing out of the surface: semicircle in the (ta, n) plane, width along tb"""
    base = mb.nv()
    rows = []
    for s in range(segs + 1):
        th = sweep * s / segs
        row = []
        for side in (-1, 1):
            ps = []
            for (p, n, ta, tb) in k_frames:
                ps.append(p + ta * radius * math.cos(th) + n * (radius * math.sin(th) + 0.002) + tb * side * width / 2)
            row.append(mb.add_v(ps, (0.5, 0.5)))
        rows.append(row)
    for s in range(segs):
        a0, a1 = rows[s]; b0, b1 = rows[s + 1]
        mb.quad(a0, b0, b1, a1, m); mb.quad(a1, b1, b0, a0, m)     # both sides


body_mb = MB(3)
clip_skin(body_mb, False)
lift_report = []
for (la, lb) in LIFT:
    fr = [frame(k, la, lb) for k in range(3)]
    ribbon_loop(body_mb, fr, 0.03, 0.025, 1)
    lift_report.append([[round(float(t), 4) for t in (fr[k][0] + fr[k][1] * 0.045)] for k in range(3)])
report["lift"] = lift_report       # tab grab point at raise 1, 0.5, 0 (local)
door_mb = MB(3)
clip_skin(door_mb, True)

# ================================================= poles ==========================================================
def arc_s(d, r=1.0, n=2001):
    s = np.linspace(-1, 1, n); P = np.array(pole(d, s, r))
    L = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(P, axis=1), axis=0))])
    return s, L


def ring(mb, centers, tangents, nP, radius, sides, uvv, m):
    ids = []
    for q in range(sides):
        th = 2 * math.pi * q / sides
        ps = []
        for c, t in zip(centers, tangents):
            e2 = np.cross(t, nP); e2 /= np.linalg.norm(e2)
            ps.append(c + (nP * math.cos(th) + e2 * math.sin(th)) * radius)
        ids.append(mb.add_v(ps, (q / sides, uvv)))
    return ids


def tube(mb, rings, m_of, sides, cap=False):
    """rings: list of id lists; m_of(segment index) material"""
    for k in range(len(rings) - 1):
        a, b = rings[k], rings[k + 1]
        for q in range(sides):
            q2 = (q + 1) % sides
            mb.quad(a[q], a[q2], b[q2], b[q], m_of(k))


def pole_mesh(d):
    mb = MB(3)
    s, L = arc_s(d)
    total = L[-1]
    sec = total / 9
    nP = np.array([1.0, 0, 1.0]) / math.sqrt(2) if d == 0 else np.array([1.0, 0, -1.0]) / math.sqrt(2)
    def s_at(l): return float(np.interp(l, L, s))
    marks = []                                  # (length, radius, material)
    base = list(np.linspace(0, total, 90))
    fer = [sec * k for k in range(1, 9)]
    ev = []
    for l in base: ev.append((l, POLE_R, 0))
    for f in fer:
        ev += [(f - 0.02, POLE_R, 1), (f - 0.019, POLE_R + 0.0011, 1), (f + 0.019, POLE_R + 0.0011, 1), (f + 0.02, POLE_R, 0)]
    for e_ in (0.0, total):
        sgn = 1 if e_ == 0 else -1
        ev += [(e_ + sgn * 0.001, POLE_R + 0.0008, 1), (e_ + sgn * 0.03, POLE_R + 0.0008, 1), (e_ + sgn * 0.031, POLE_R, 0)]
    ev = sorted([x for x in ev if -1e-6 <= x[0] <= total + 1e-6], key=lambda x: x[0])
    rings = []; mats = []
    for (l, rad, m) in ev:
        sv = s_at(l)
        cs, ts = [], []
        for k in range(3):
            c = np.array(pole(d, np.array(sv), RS[k]), float)
            c2 = np.array(pole(d, np.array(min(sv + 1e-3, 1.0)), RS[k]), float); c1 = np.array(pole(d, np.array(max(sv - 1e-3, -1.0)), RS[k]), float)
            t = c2 - c1; t /= np.linalg.norm(t)
            cs.append(c); ts.append(t)
        rings.append(ring(mb, cs, ts, nP, rad, 8, l / 0.1, 0)); mats.append(m)
    tube(mb, rings, lambda k: 1 if (mats[k] == 1 and mats[k + 1] == 1) else 0, 8)
    # body clips every CLIP_STEP (and a hub clip where pole 1 crosses over pole 0)
    clips = [l for l in np.arange(0.35, total - 0.3, CLIP_STEP)]
    if d == 1: clips.append(total / 2)
    for l in clips:
        hub = d == 1 and abs(l - total / 2) < 1e-6
        half = 0.022 if hub else 0.016
        rr = POLE_R + (0.0065 if hub else 0.0035)
        rs_ = []
        for dl_, rad in ((-half, POLE_R + 0.0005), (-half + 0.003, rr), (half - 0.003, rr), (half, POLE_R + 0.0005)):
            sv = s_at(l + dl_)
            cs, ts = [], []
            for k in range(3):
                c = np.array(pole(d, np.array(sv), RS[k]), float)
                c2 = np.array(pole(d, np.array(min(sv + 1e-3, 1.0)), RS[k]), float); c1 = np.array(pole(d, np.array(max(sv - 1e-3, -1.0)), RS[k]), float)
                t = c2 - c1; t /= np.linalg.norm(t); cs.append(c); ts.append(t)
            rs_.append(ring(mb, cs, ts, nP, rad, 6, 0, 2))
        tube(mb, rs_, lambda k: 2, 6)
    report["pole_length_standing"] = round(float(total), 3)
    return mb


# ================================================== fly ===========================================================
NF = 40
fa = np.linspace(-1, 1, NF + 1)
FA, FB = np.meshgrid(fa, fa, indexing="ij")
FP = np.array(fly(FA, FB))
e = 1e-3
FPa = np.array(fly(np.clip(FA + e, -1, 1), FB)) - np.array(fly(np.clip(FA - e, -1, 1), FB))
FPb = np.array(fly(FA, np.clip(FB + e, -1, 1))) - np.array(fly(FA, np.clip(FB - e, -1, 1)))
FN = np.cross(FPa, FPb, axis=0); FN /= np.maximum(np.linalg.norm(FN, axis=0), 1e-9)
FN *= np.sign(np.sum(FN * FP, axis=0))
FU1a, FU1b = uv1_metric(FP)


def fly_front_face(i, j):
    c = FP[:, i:i + 2, j:j + 2].reshape(3, -1).mean(1)
    return c[2] > H * 0.62 and abs(c[0]) < 0.5


def fly_skin(mb, pick):
    for side in (0, 1):
        ids = -np.ones((NF + 1, NF + 1), int)
        for i in range(NF):
            for j in range(NF):
                if not pick(i, j): continue
                for (ii, jj) in ((i, j), (i + 1, j), (i, j + 1), (i + 1, j + 1)):
                    if ids[ii, jj] < 0:
                        p = FP[:, ii, jj] - (FN[:, ii, jj] * 0.003 if side else 0)
                        ids[ii, jj] = mb.add_v([p], ((FA[ii, jj] + 1) / 2, (FB[ii, jj] + 1) / 2), (FU1a[ii, jj], FU1b[ii, jj]))
        for i in range(NF):
            for j in range(NF):
                if not pick(i, j): continue
                v00, v10, v01, v11 = ids[i, j], ids[i + 1, j], ids[i, j + 1], ids[i + 1, j + 1]
                ac, bc = (fa[i] + fa[i + 1]) / 2, (fa[j] + fa[j + 1]) / 2
                tris = [(v00, v01, v11), (v00, v11, v10)] if ac * bc > 0 else [(v00, v01, v10), (v10, v01, v11)]
                for t in tris:
                    mb.tri(*((t[0], t[2], t[1]) if side else t), m=0)


def cyl(mb, p0, p1, rad, sides, m, uvv=(0, 1)):
    p0 = np.asarray(p0, float); p1 = np.asarray(p1, float)
    t = p1 - p0; L = np.linalg.norm(t); t /= L
    ref = np.array([0, 1.0, 0]) if abs(t[1]) < 0.9 else np.array([1.0, 0, 0])
    nP = np.cross(t, ref); nP /= np.linalg.norm(nP)
    r0 = ring(mb, [p0], [t], nP, rad, sides, uvv[0], m); r1 = ring(mb, [p1], [t], nP, rad, sides, uvv[1], m)
    tube(mb, [r0, r1], lambda k: m, sides)


def stake_geo(mb, base, m, up=np.array([0, 1.0, 0]), out=np.array([0, 0, 1.0]), length=0.28, rod=0.0022):
    """shepherd's hook stake: rod from base (tip) up, hook curling toward `out`"""
    base = np.asarray(base, float)
    top = base + up * length
    pts = [base + up * 0.012, top]
    tip = ring(mb, [base], [up], out, 0.0004, 6, 0, m)
    rings = [tip]
    for p in pts: rings.append(ring(mb, [p], [up], np.cross(up, out), rod, 6, 0, m))
    R = 0.013
    c = top + out * R
    for k in range(1, 10):
        th = math.pi * k / 9 * 1.15
        p = c - out * R * math.cos(th) + up * R * math.sin(th)
        t = out * math.sin(th) + up * math.cos(th)
        rings.append(ring(mb, [p], [t], np.cross(up, out), rod, 6, 0, m))
    tube(mb, rings, lambda k: m, 6)


def fly_back_mesh():
    mb = MB(1)
    fly_skin(mb, lambda i, j: not fly_front_face(i, j))
    # guy-out loops, lines and stakes; mats: 0 fly, 1 cord, 2 alu, 3 webbing
    guys = []
    for ga_, gb_ in GUY:
        g = np.array([float(t) for t in fly(np.array(ga_), np.array(gb_))])
        out = np.array([g[0], 0, g[2]]); out /= np.linalg.norm(out)
        ground = g + out * 0.95; ground[1] = 0.0
        a = g + out * 0.02
        cyl(mb, a, ground + np.array([0, 0.06, 0]), 0.0018, 4, 1)
        cyl(mb, g, a, 0.006, 4, 3)
        stake_geo(mb, ground + np.array([0, -0.2, 0]) - out * 0.02, 2, out=-out)
        guys.append([round(float(t), 3) for t in ground])
    vt = np.array([float(t) for t in fly(np.array(0.0), np.array(1.0))])
    stake_geo(mb, vt + np.array([0, -0.22, 0.03]), 2, out=np.array([0, 0, -1.0]))
    report["guy_ground"] = guys
    return mb


def fly_roll_mesh():
    """the vestibule's front panel rolled back to both sides of its opening (shown while the door is open)"""
    mb = MB(1)
    for sx in (-1, 1):
        cs = []
        for j in range(NF // 2, NF + 1):
            X, Z = FP[0, :, j], FP[2, :, j]
            i = int(np.argmin(np.abs(X - sx * 0.5)))
            if Z[i] <= H * 0.62: continue
            cs.append(FP[:, i, j] + FN[:, i, j] * 0.03)
        cs = [np.array(c) for c in cs]
        rings = []
        for k, c in enumerate(cs):
            t = cs[min(k + 1, len(cs) - 1)] - cs[max(k - 1, 0)]; t /= np.linalg.norm(t)
            ref = np.array([1.0, 0, 0]); nP = ref - t * np.dot(ref, t); nP /= np.linalg.norm(nP)
            rings.append(ring(mb, [c], [t], nP, 0.028 + 0.004 * math.sin(k * 1.9), 8, 0, 0))
        tube(mb, rings, lambda k: 0, 8)
        for k in (len(cs) // 3, 2 * len(cs) // 3):
            torus(mb, cs[k], cs[k + 1] - cs[k - 1], 0.031, 0.003, 1, 10, 4)
    mb.uv0 = [(0.5 + 0.03 * (k % 8) / 8, 0.27) for k in range(mb.nv())]
    mb.uv1 = [(k % 8, k // 8) for k in range(mb.nv())]
    return mb


def fly_front_mesh():
    mb = MB(1); fly_skin(mb, fly_front_face); return mb


# ============================================ small static parts ==================================================
def box(mb, c, size, m, uv=(0.5, 0.5)):
    c = np.asarray(c, float); hx, hy, hz = np.asarray(size, float) / 2
    vs = [mb.add_v([c + np.array([sx * hx, sy * hy, sz * hz])], uv) for sx in (-1, 1) for sy in (-1, 1) for sz in (-1, 1)]
    q = lambda a, b, c_, d: mb.quad(vs[a], vs[b], vs[c_], vs[d], m)
    # index = sx*4 + sy*2 + sz (0/1)
    q(0, 1, 3, 2); q(4, 6, 7, 5); q(0, 4, 5, 1); q(2, 3, 7, 6); q(0, 2, 6, 4); q(1, 5, 7, 3)


def torus(mb, c, axis, R, r, m, n1=12, n2=5):
    c = np.asarray(c, float); axis = np.asarray(axis, float); axis /= np.linalg.norm(axis)
    ref = np.array([1.0, 0, 0]) if abs(axis[0]) < 0.9 else np.array([0, 0, 1.0])
    e1 = np.cross(axis, ref); e1 /= np.linalg.norm(e1); e2 = np.cross(axis, e1)
    ids = [[mb.add_v([c + (e1 * math.cos(2 * math.pi * i / n1) + e2 * math.sin(2 * math.pi * i / n1)) * (R + r * math.cos(2 * math.pi * j / n2)) + axis * r * math.sin(2 * math.pi * j / n2)], (0.5, 0.5)) for j in range(n2)] for i in range(n1)]
    for i in range(n1):
        for j in range(n2):
            a, b = ids[i][j], ids[(i + 1) % n1][j]; c_, d = ids[(i + 1) % n1][(j + 1) % n2], ids[i][(j + 1) % n2]
            mb.quad(a, b, c_, d, m)


CORNER_STAKE = 0.075   # the stake grommet: this far out along the diagonal from the corner (TentManager.stakeOut)


def corner_mesh():
    """local frame: origin at the body corner on the ground, +Z out along the diagonal. 0 webbing, 1 metal rings
    (TentSetup gives the corners a brighter grommet material), 2 plastic.
    Round 13 (Cor 12-03 #9, #10): one short webbing tab sewn to the corner, lying on the ground, with two big metal
    grommets: the pole grommet right at the corner (on a dark plastic washer so the ring stands out) and, just past it,
    the stake hole the stake goes straight down through. No pull tab, stake loop or fly buckle any more."""
    mb = MB(1)
    box(mb, (0, 0.0035, 0.035), (0.05, 0.004, 0.15), 0)                  # webbing tab, -0.04 .. 0.11 along the diagonal
    box(mb, (0, 0.0035, -0.035), (0.075, 0.003, 0.035), 0)               # where it is sewn under the corner, wider
    cyl(mb, (0, 0.0045, 0.0), (0, 0.0075, 0.0), 0.024, 16, 2)            # washer under the pole grommet
    c0 = mb.add_v([(0, 0.0075, 0)], (0.5, 0.5))                          # its top
    rim = [mb.add_v([(0.024 * math.cos(2 * math.pi * q / 16), 0.0075, 0.024 * math.sin(2 * math.pi * q / 16))], (0.5, 0.5)) for q in range(16)]
    for q in range(16): mb.tri(c0, rim[(q + 1) % 16], rim[q], 2)
    torus(mb, (0, 0.010, 0.0), (0, 1, 0), 0.015, 0.0045, 1, 20, 8)       # pole grommet (pole tip seats here)
    torus(mb, (0, 0.007, CORNER_STAKE), (0, 1, 0), 0.0115, 0.0035, 1, 18, 8)   # stake grommet (the stake goes down through it)
    return mb


def door_roll_mesh():
    """the opened D door, rolled up along its straight left edge and tied"""
    mb = MB(1)
    ys = np.linspace(0.16, 0.97, 10)
    cs = []
    for y in ys:
        best = None
        aa, bb = np.meshgrid(np.linspace(-0.6, 0.0, 121), np.linspace(0.3, 1.0, 141), indexing="ij")
        X, Y, Z = body(aa, bb, 1.0)
        d = (X - (DX0 - 0.03)) ** 2 + (Y - y) ** 2
        k = np.unravel_index(np.argmin(d), d.shape)
        n = body_normal(aa[k], bb[k], 1.0)
        cs.append(np.array([X[k], Y[k], Z[k]]) + np.array(n, float) * 0.035)
    rings = []
    for i, c in enumerate(cs):
        t = (cs[min(i + 1, len(cs) - 1)] - cs[max(i - 1, 0)]); t /= np.linalg.norm(t)
        rings.append(ring(mb, [c], [t], np.array([1.0, 0, 0]), 0.032 + 0.004 * math.sin(i * 1.7), 8, 0, 0))
    tube(mb, rings, lambda k: 0, 8)
    for q in mb.uv0: pass
    mb.uv0 = [(0.5 + 0.08 * (k % 8) / 8, 0.3 + 0.05 * (k // 8) / 10) for k in range(mb.nv())]   # plain fabric patch
    mb.uv1 = [(k % 8, k // 8) for k in range(mb.nv())]
    for y in (0.35, 0.8):                                                                     # ties
        i = int(np.argmin(np.abs(ys - y)))
        torus(mb, cs[i], (cs[i + 1] - cs[i - 1]), 0.035, 0.004, 1, 10, 4)
    return mb


def floor_mesh():
    """unit floor slab (TentManager scales it to the footprint): top at +0.5, UV tiles every 0.25 m of 2.6 m"""
    mb = MB(1)
    t = 2 * H / 0.25
    vs = [mb.add_v([(x, 0.5, z)], ((x + 0.5) * t, (z + 0.5) * t)) for x in (-0.5, 0.5) for z in (-0.5, 0.5)]
    mb.quad(vs[0], vs[1], vs[3], vs[2], 0)
    box(mb, (0, 0, 0), (1, 0.98, 1), 0, (0, 0))
    return mb


def zip_mesh():
    """zipper slider + pull cord with a toggle; pivot at the slider, +Z out of the door"""
    mb = MB(1)
    box(mb, (0, 0, 0.003), (0.012, 0.022, 0.006), 0)
    box(mb, (0, -0.016, 0.008), (0.008, 0.02, 0.003), 0)
    cyl(mb, (0, -0.026, 0.008), (0, -0.07, 0.01), 0.0015, 4, 1)
    cyl(mb, (0, -0.07, 0.01), (0, -0.09, 0.01), 0.0045, 6, 2)
    return mb


def lift_tab_mesh():
    """orange pull tab hanging from the lift loop; pivot at its top"""
    mb = MB(1)
    box(mb, (0, -0.04, 0), (0.026, 0.08, 0.003), 0)
    torus(mb, (0, -0.075, 0.0), (0, 0, 1), 0.007, 0.002, 1, 8, 4)
    return mb


def hook_mesh():
    mb = MB(1)
    box(mb, (0, 0.02, 0), (0.02, 0.02, 0.012), 0)
    torus(mb, (0, -0.005, 0), (1, 0, 0), 0.012, 0.0025, 1, 10, 4)
    return mb


# ============================================== pickup parts ======================================================
def stake_mesh():
    mb = MB(1)
    stake_geo(mb, (0, -0.15, 0), 0, length=0.28)       # tip at -0.15, top of hook ~ +0.145
    return mb


def sack_mesh():
    """stuff sack along X: 0.5 m, radius 0.1, closed round at -X, drawstring at +X. 0 fabric, 1 webbing, 2 plastic"""
    mb = MB(1)
    nx, nr = 24, 16
    rings = []
    for i in range(nx + 1):
        t = i / nx
        x = -0.25 + 0.5 * t
        if t < 0.12: rad = 0.1 * math.sqrt(1 - ((0.12 - t) / 0.12) ** 2) + 0.002
        elif t > 0.86: rad = 0.1 - 0.075 * ((t - 0.86) / 0.14) ** 1.5
        else: rad = 0.1
        row = []
        for q in range(nr):
            th = 2 * math.pi * q / nr
            wob = 1 + 0.03 * math.sin(th * 3 + t * 9) + 0.02 * math.sin(th * 5 - t * 17)
            if t > 0.86: wob *= 1 + 0.12 * ((t - 0.86) / 0.14) * math.sin(th * 8)
            row.append(mb.add_v([(x, rad * wob * math.cos(th), rad * wob * math.sin(th))], (q / nr * 2.5, t * 2)))
        rings.append(row)
    for i in range(nx):
        for q in range(nr):
            q2 = (q + 1) % nr
            mb.quad(rings[i][q], rings[i + 1][q], rings[i + 1][q2], rings[i][q2], 0)
    c0 = mb.add_v([(-0.25, 0, 0)], (0, 0)); c1 = mb.add_v([(0.25, 0, 0)], (0, 0))
    for q in range(nr):
        q2 = (q + 1) % nr
        mb.tri(c0, rings[0][q2], rings[0][q], 0); mb.tri(c1, rings[-1][q], rings[-1][q2], 0)
    for x in (-0.1, 0.1):
        torus(mb, (x, 0, 0), (1, 0, 0), 0.103, 0.0025, 1, 16, 4)
    cyl(mb, (0.25, 0.0, 0.0), (0.29, 0.012, 0.0), 0.002, 4, 1)
    box(mb, (0.295, 0.014, 0), (0.016, 0.022, 0.012), 2)
    cyl(mb, (0.3, 0.02, 0.0), (0.33, 0.0, 0.01), 0.002, 4, 1)
    return mb


def pole_straight_mesh():
    """the 3.7 m pole snapped straight, along Unity Y, centred. 0 anodized, 1 ferrule alu"""
    mb = MB(1)
    Lp = 3.7; sec = Lp / 9
    ev = [(l, POLE_R, 0) for l in np.linspace(0, Lp, 2)]
    for k in range(1, 9):
        f = sec * k
        ev += [(f - 0.02, POLE_R, 1), (f - 0.019, POLE_R + 0.0011, 1), (f + 0.019, POLE_R + 0.0011, 1), (f + 0.02, POLE_R, 0)]
    ev += [(0.001, POLE_R + 0.0008, 1), (0.03, POLE_R + 0.0008, 1), (0.031, POLE_R, 0), (Lp - 0.031, POLE_R, 0), (Lp - 0.03, POLE_R + 0.0008, 1), (Lp - 0.001, POLE_R + 0.0008, 1)]
    ev = sorted(ev, key=lambda x: x[0])
    up = np.array([0, 1.0, 0]); nP = np.array([1.0, 0, 0])
    rings = []; mats = []
    for l, rad, m in ev:
        rings.append(ring(mb, [np.array([0, l - Lp / 2, 0])], [up], nP, rad, 8, l / 0.1, 0)); mats.append(m)
    tube(mb, rings, lambda k: 1 if (mats[k] == 1 and mats[k + 1] == 1) else 0, 8)
    return mb


def pole_folded_mesh():
    """nine 0.42 m sections bundled on their shock cord, along Unity Y, centred"""
    mb = MB(1)
    sec = 0.42
    pts = [(0, 0)] + [(0.0125 * math.cos(2 * math.pi * k / 6), 0.0125 * math.sin(2 * math.pi * k / 6)) for k in range(6)] + [(0.025, 0.0), (-0.025, 0.0)]
    up = np.array([0, 1.0, 0])
    for k, (x, z) in enumerate(pts):
        off = 0.004 * math.sin(k * 2.3)
        b0 = np.array([x, -sec / 2 + off, z]); b1 = np.array([x, sec / 2 + off, z])
        cyl(mb, b0, b1 - up * 0.04, POLE_R, 8, 0)
        cyl(mb, b1 - up * 0.04, b1, POLE_R + 0.0011, 8, 1)
    for y in (-0.22, 0.22):
        for k in range(3):
            cyl(mb, (pts[k][0], y, pts[k][1]), (pts[k + 1][0], y + 0.01, pts[k + 1][1]), 0.0012, 4, 2)
    return mb


def fly_folded_mesh():
    """the fly folded into a soft bundle 0.35 x 0.08 x 0.28 with a strap"""
    mb = MB(1)
    n = 10
    size = np.array([0.35, 0.08, 0.28])
    idx = {}
    def P(i, j, k):
        p = np.array([i / n - 0.5, j / n - 0.5, k / n - 0.5]) * 2
        q = p / max(np.abs(p).max(), 1e-9)
        sq = q * (np.abs(q) ** 0.15)
        out = sq * size / 2
        out[1] *= 1 + 0.08 * math.sin(out[0] * 40) * math.cos(out[2] * 30)
        if abs(out[0]) < 0.17 and out[1] > 0: out[1] -= 0.004 * math.cos(out[0] * 60)
        return out
    # six faces as grids
    faces = []
    for axis in range(3):
        for sgn in (-1, 1):
            grid_ = []
            for u in range(n + 1):
                row = []
                for v in range(n + 1):
                    ijk = [0, 0, 0]
                    oth = [a for a in range(3) if a != axis]
                    ijk[axis] = n if sgn > 0 else 0
                    ijk[oth[0]] = u; ijk[oth[1]] = v
                    key = tuple(ijk)
                    if key not in idx: idx[key] = mb.add_v([P(*ijk)], (u / n, v / n))
                    row.append(idx[key])
                grid_.append(row)
            for u in range(n):
                for v in range(n):
                    a, b, c, d = grid_[u][v], grid_[u + 1][v], grid_[u + 1][v + 1], grid_[u][v + 1]
                    if (sgn > 0) == (axis == 1): mb.quad(a, b, c, d, 0)
                    else: mb.quad(a, d, c, b, 0)
    torus(mb, (0, 0, 0), (1, 0, 0), 0.001, 0.0, 1, 3, 3) if False else None
    box(mb, (0.0, 0.0, 0.0), (0.03, 0.086, 0.286), 1)
    return mb


# ================================================ build + export ==================================================
def split(o):
    """one object per material, named <mesh>__<material without tent_>: Unity gets single-material meshes, so no
    submesh order to rely on (the FBX exporter does not keep the slot order)"""
    out = []
    for k, m in enumerate(o.data.materials):
        o2 = o.copy(); o2.data = o.data.copy(); bpy.context.scene.collection.objects.link(o2)
        o2.name = o.name + "__" + m.name.replace("tent_", "")
        bm = bmesh.new(); bm.from_mesh(o2.data)
        bmesh.ops.delete(bm, geom=[f for f in bm.faces if f.material_index != k], context="FACES")
        bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
        for f in bm.faces: f.material_index = 0
        bm.to_mesh(o2.data); bm.free()
        o2.data.materials.clear(); o2.data.materials.append(m)
        o2.hide_render = True
        out.append(o2)
    return out


def export(objs, name):
    objs = [p for o in objs for p in split(o)]
    for o in bpy.data.objects: o.select_set(o in objs)
    for o in objs: o.data.name = o.name
    path = os.path.join(OUT, name + ".fbx")
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
                             mesh_smooth_type="OFF", add_leaf_bones=False, bake_anim=False, path_mode="STRIP", object_types={"MESH"},
                             bake_space_transform=True, use_mesh_modifiers=False)
    print("EXPORT", path)


clear()
O = {}
O["tent_body"] = build("tent_body", body_mb, ["tent_body", "tent_webbing"])
O["tent_door"] = build("tent_door", door_mb, ["tent_body"])
for d in (0, 1): O["tent_pole_%d" % d] = build("tent_pole_%d" % d, pole_mesh(d), ["tent_pole", "tent_alu", "tent_plastic"])
O["tent_fly_back"] = build("tent_fly_back", fly_back_mesh(), ["tent_fly", "tent_cord", "tent_alu", "tent_webbing"])
O["tent_fly_front"] = build("tent_fly_front", fly_front_mesh(), ["tent_fly"])
O["tent_fly_roll"] = build("tent_fly_roll", fly_roll_mesh(), ["tent_fly", "tent_webbing"])
O["tent_corner"] = build("tent_corner", corner_mesh(), ["tent_webbing", "tent_alu", "tent_plastic"], recalc=True)
O["tent_door_roll"] = build("tent_door_roll", door_roll_mesh(), ["tent_body", "tent_webbing"], recalc=True)
O["tent_floor"] = build("tent_floor", floor_mesh(), ["tent_floor"], recalc=True)
pitch = list(O.values())
P_ = {}
P_["tent_stake"] = build("tent_stake", stake_mesh(), ["tent_alu"])
P_["tent_sack"] = build("tent_sack", sack_mesh(), ["tent_fly_tile", "tent_webbing", "tent_plastic"], recalc=True)
P_["tent_pole_straight"] = build("tent_pole_straight", pole_straight_mesh(), ["tent_pole", "tent_alu"])
P_["tent_pole_folded"] = build("tent_pole_folded", pole_folded_mesh(), ["tent_pole", "tent_alu", "tent_cord"])
P_["tent_fly_folded"] = build("tent_fly_folded", fly_folded_mesh(), ["tent_fly_tile", "tent_webbing"], recalc=True)
P_["tent_zip"] = build("tent_zip", zip_mesh(), ["tent_alu", "tent_cord", "tent_plastic"], recalc=True)
P_["tent_lift_tab"] = build("tent_lift_tab", lift_tab_mesh(), ["tent_grip", "tent_alu"], recalc=True)
P_["tent_hook"] = build("tent_hook", hook_mesh(), ["tent_webbing", "tent_alu"], recalc=True)
me = O["tent_body"].data
outer = [p for p in me.polygons if p.center.z > 0.5 and p.material_index == 0]
print("ORIENT body outward fraction", sum(1 for p in outer if p.normal.dot(p.center) > 0) / max(1, len(outer)))
export(pitch, "tent_pitch")
export(list(P_.values()), "tent_parts")

# key points for TentSetup / TentManager (Unity local)
zp = []
for th in np.linspace(math.radians(-70), math.radians(85), 8):
    x = DX0 + DRX * math.cos(th); y = DY0 + DRY * math.sin(th)
    aa, bb = np.meshgrid(np.linspace(-0.7, 0.7, 141), np.linspace(0.3, 1.0, 141), indexing="ij")
    X, Y, Z = body(aa, bb, 1.0)
    k = np.unravel_index(np.argmin((X - x) ** 2 + (Y - y) ** 2), X.shape)
    n = np.array(body_normal(aa[k], bb[k], 1.0), float)
    zp.append([round(float(t), 4) for t in np.array([X[k], Y[k], Z[k]]) + n * 0.012])
report["zip_path"] = zp
report["fly_corner"] = [[round(t, 4) for t in fly_corner(c)] for c in range(4)]
report["fly_apex"] = round(float(fly(np.array(0.0), np.array(0.0))[1]), 4)
report["tris_pitched"] = sum(report[n]["tris"] for n in O)
report["tris_parts"] = sum(report[n]["tris"] for n in P_)
json.dump(report, open(os.path.join(OUT, "tent_report.json"), "w"), indent=1)
print("REPORT", json.dumps({k: v for k, v in report.items() if not isinstance(v, dict)}))

if RENDER:
    exec(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "tent_render.py")).read())
