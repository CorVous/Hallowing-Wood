# Round 6 cooking models (Cor's 12-02 VR test notes #15 #16 #24 #33 #34), built with make_cut_food.py's helpers (its
# code up to the foods section runs first: MB, prism, lathe, jitter_box, leaf_mesh-free helpers, export_food, render).
#   blender -b --factory-startup --python make_r10_food.py -- <Unity Assets> <staged Assets> <renders dir>
# Textures: make_r10_textures.py (run it first; <staged Assets>/Cooking/Models/food/<food>/<food>_cut_albedo.png).
# Writes, real metres, base on z = 0, the whole food's base centre at the origin (the same frame as the food's old FBX):
#   food/<food>/<food>_cut.fbx  empties P0..Pn-1 = each piece the whole is cut into, laid out where it falls from the
#                               knife (each its own pickup in Unity, #34), and D0..Dn-1 = that piece diced (its bits);
#                               tomato wedges with seeds, potato rounds, mushroom slices, chicken strips, lettuce leaves
#                               (#33); corn: P0 the bare cob, P1 the kernels cut off it (#15)
#   food/bread/bread_r10.fbx    a better sandwich slice (#24): Form0 the slice, P0/P1 its two halves
#   food/pantry/pantry_cupnoodles.fbx  a paper cup of instant noodles with its lid (#16), on the pantry label atlas
import bpy, bmesh, sys, os, math, random
from mathutils import Vector, Matrix

_src = os.path.join(sys.argv[sys.argv.index("--") + 1], "Cooking", "Models", "_src~", "make_cut_food.py")
_txt = open(_src, encoding="utf8").read()
exec(compile(_txt[:_txt.index("# =================================================================================================== foods")], _src, "exec"))
R = random.Random(61)

def mush_outline(n_cap=14):
    """make_cut_food.mush_outline: the cross-section, x -1..1 across the cap, y 0..1.3, counter-clockwise"""
    pts = []
    for i in range(n_cap + 1):
        x = 1 - 2 * i / n_cap; x = math.copysign(abs(x) ** 0.8, x)
        pts.append((x, 0.55 + 0.75 * math.sqrt(max(0, 1 - x * x))))
    pts += [(-0.98, 0.56), (-0.7, 0.6), (-0.32, 0.63), (-0.3, 0.3), (-0.34, 0.03), (-0.2, 0.0), (0.2, 0.0), (0.34, 0.03), (0.3, 0.3), (0.32, 0.63), (0.7, 0.6), (0.98, 0.56)]
    return pts

def cut_mat(food, rough=0.5):
    return material("cut_" + food, os.path.join(FOOD, food, food + "_cut_albedo.png"), rough=rough)

def pantry_mat(): return material("pantry", os.path.join(FOOD, "pantry", "pantry_albedo.png"), rough=0.35)

def C4(cx, cy, u, v, inset=0.02):
    """pantry atlas cell (cx, cy) of 4x4, image rows from the top (make_cut_food.C)"""
    u = inset + (1 - 2 * inset) * min(max(u, 0), 1); v = inset + (1 - 2 * inset) * min(max(v, 0), 1)
    return ((cx + u) / 4, 1 - (cy + 1 - v) / 4)

def pieces_render(name, groups, gap=0.03):
    """lay P and D empties out in two rows for the preview"""
    bpy.context.view_layer.update()
    x = 0.0
    for g in groups:
        kids = [o for o in g.children]
        if not kids: continue
        lo = min((o.matrix_world @ Vector(b)).x for o in kids for b in o.bound_box); hi = max((o.matrix_world @ Vector(b)).x for o in kids for b in o.bound_box)
        g.location.x += x - lo + (0 if g.name.startswith("P") else 0); x += hi - lo + gap
        if g.name.startswith("D"): g.location.y -= 0.12
    render(name, tag="r10")

def piece_set(n):
    P = [empty("P%d" % k) for k in range(n)]; D = [empty("D%d" % k) for k in range(n)]
    return P, D

def settle(o):
    """put an object's lowest point on z = 0 (its parent empty's frame)"""
    bpy.context.view_layer.update()
    zmin = min((o.matrix_world @ Vector(b)).z for b in o.bound_box)
    o.location.z -= zmin - (o.parent.matrix_world.translation.z if o.parent else 0)

def dice(parent, M, count, size, face_uv, seed, spread=0.018):
    for c in range(count):
        mb = MB(); sz = size * R.uniform(0.85, 1.15)
        jitter_box(mb, (0, 0, sz / 2), (sz, sz * R.uniform(0.85, 1.1), sz * R.uniform(0.75, 1.0)), face_uv(c), seed=seed + c, jit=0.14)
        o = mb.obj("bit%d" % c, M, parent)
        a = c / max(1, count) * 6.283 + R.uniform(-0.4, 0.4); r = spread * (0.35 + 0.65 * (c % 3) / 2)
        o.location = (math.cos(a) * r, math.sin(a) * r, o.location.z)
        if c >= 4: o.location.z += size * 0.8
    return parent

# =================================================================================================== tomato: 4 wedges
def tomato_cut():
    clear(); M = cut_mat("tomato", 0.3)
    Rr, Hh, SEG, RING = 0.032, 0.05, 6, 12
    def surf(i, phi):
        th = i / RING * math.pi; r = Rr * math.sin(th); z = Hh / 2 * (1 - math.cos(th))
        if i == RING: r = 0.0; z = Hh - 0.004
        if i == RING - 1: z -= 0.002
        r *= 1 + 0.035 * math.cos(5 * phi) * math.sin(th)
        return r, z
    P, D = piece_set(4)
    for k in range(4):
        p0 = k * math.pi / 2 + 0.3; mb = MB()
        phis = [p0 + j / SEG * math.pi / 2 for j in range(SEG + 1)]
        G = [[(surf(i, ph)[0] * math.cos(ph), surf(i, ph)[0] * math.sin(ph), surf(i, ph)[1]) for ph in phis] for i in range(RING + 1)]
        mb.grid(G, lambda i, j: Q(0, 0.1 + 0.8 * j / SEG, 1 - i / RING), smooth=True)
        # the two cut faces: axis column to the skin, u = how far out (core 0 .. skin 1), v = height
        for side, ph in ((0, phis[0]), (1, phis[-1])):
            F = [[(0.0, 0.0, surf(i, ph)[1]), (0.5 * surf(i, ph)[0] * math.cos(ph), 0.5 * surf(i, ph)[0] * math.sin(ph), surf(i, ph)[1]),
                  (surf(i, ph)[0] * math.cos(ph), surf(i, ph)[0] * math.sin(ph), surf(i, ph)[1])] for i in range(RING + 1)]
            mb.grid(F, lambda i, j: Q(1, j / 2, F[i][0][2] / Hh), smooth=False, flip=(side == 1))
        o = mb.obj("wedge", M, P[k])
        # fallen open from the knife: each wedge 7 mm out from the middle
        mid = p0 + math.pi / 4
        P[k].location = (math.cos(mid) * 0.007, math.sin(mid) * 0.007, 0)
        D[k].location = P[k].location
        dice(D[k], M, 4, 0.012, lambda c: (lambda fi, kk, cu: Q(0 if fi == 5 else 2, 0.2 + 0.6 * cu[0], 0.2 + 0.6 * cu[1])), 700 + k * 10)
    export_food("tomato_cut", P + D); pieces_render("tomato_cut", P + D)

# =================================================================================================== potato: 4 rounds
def potato_cut():
    clear(); M = cut_mat("potato", 0.45)
    P, D = piece_set(4)
    for k in range(4):
        t = (k - 1.5) / 2.2; s = math.sqrt(max(0.2, 1 - t * t))
        out = outline_ellipse(0.03 * s, 0.022 * s, 20, wob=0.06, seed=80 + k)
        th = [math.atan2(y, x) for x, y in out]
        mb = MB()
        prism(mb, out, 0, 0.01, lambda x, y, top, j: QD(1, 1.0, th[j] + k), lambda s_, i_: Q(0, s_, 0.4 + 0.2 * i_))
        o = mb.obj("round", M, P[k])
        # lying flat in a shingled row along the potato's length
        P[k].location = (-0.033 + k * 0.022, 0, 0); P[k].rotation_euler = (0, math.radians(-10 if k < 3 else 0), 0)
        D[k].location = (-0.033 + k * 0.022, 0, 0)
        dice(D[k], M, 5, 0.012, lambda c: (lambda fi, kk, cu, c=c: Q(0 if (fi == 2 and c % 2) else 2, 0.2 + 0.6 * cu[0], 0.2 + 0.6 * cu[1])), 720 + k * 10)
    export_food("potato_cut", P + D); pieces_render("potato_cut", P + D)

# =================================================================================================== mushroom: 3 slices
def mushroom_cut():
    clear(); M = cut_mat("mushroom", 0.5)
    base = mush_outline(); ncap = 15
    P, D = piece_set(3)
    capW = 0.058; s = capW / 2
    for k in range(3):
        kk = [0.86, 1.0, 0.9][k]
        out = [(x * s * kk, y * s * kk) for x, y in base]
        mb = MB()
        n = len(out)
        mb.ngon([(x, y, 0.004) for x, y in out], [Q(1, (base[j][0] + 1) / 2, base[j][1] / 1.3) for j in range(n)])
        mb.ngon([(out[j][0], out[j][1], 0) for j in reversed(range(n))], [Q(1, (base[j][0] + 1) / 2, base[j][1] / 1.3) for j in reversed(range(n))])
        for j in range(n):
            j1 = (j + 1) % n; q = 0 if j < ncap else 2
            mb.ngon([(out[j][0], out[j][1], 0), (out[j1][0], out[j1][1], 0), (out[j1][0], out[j1][1], 0.004), (out[j][0], out[j][1], 0.004)],
                    [Q(q, j / n, 0.3), Q(q, (j + 1) / n, 0.3), Q(q, (j + 1) / n, 0.7), Q(q, j / n, 0.7)], smooth=True)
        o = mb.obj("slice", M, P[k])
        # the outline is built standing (y up the stem): lay it down flat, cap toward +x
        o.rotation_euler = (0, 0, math.radians(-90)); P[k].location = (-0.028 + k * 0.028, 0, 0)
        D[k].location = P[k].location
        dice(D[k], M, 4, 0.01, lambda c: (lambda fi, kk_, cu, c=c: Q(0 if (fi == 5 and c % 2 == 0) else 2, 0.2 + 0.6 * cu[0], 0.2 + 0.6 * cu[1])), 740 + k * 10, 0.014)
    export_food("mushroom_cut", P + D); pieces_render("mushroom_cut", P + D)

# =================================================================================================== chicken: 3 strips
def chicken_cut():
    clear(); M = cut_mat("chicken", 0.35)
    P, D = piece_set(3)
    for k in range(3):
        mb = MB(); NS, NA = 7, 10; Ls = R.uniform(0.12, 0.14); wd, hh = R.uniform(0.016, 0.019), R.uniform(0.01, 0.012)
        prof = lambda s_: 1 - 0.55 * (2 * s_ / NS - 1) ** 6
        G = [[(s_ / NS * Ls - Ls / 2, wd * math.cos(a_ / NA * 6.283) * prof(s_), hh * (1 + math.sin(a_ / NA * 6.283)) * prof(s_) ** 0.5)
              for a_ in range(NA)] for s_ in range(NS + 1)]
        mb.grid(G, lambda i, j: Q(1 if (j % NA) in (0, 1, 4, 5, 6, 9) else 0, j / NA, i / NS), closed=True)
        for end in (0, NS):
            ring_ = G[end] if end else list(reversed(G[end])); mb.ngon(ring_, [Q(2, 0.5 + 0.3 * math.cos(a_), 0.5 + 0.3 * math.sin(a_)) for a_ in range(NA)])
        o = mb.obj("strip", M, P[k])
        P[k].location = (0, -0.026 + k * 0.026, 0); P[k].rotation_euler = (0, 0, math.radians(R.uniform(-6, 6)))
        D[k].location = P[k].location
        dice(D[k], M, 4, 0.016, lambda c: (lambda fi, kk, cu, c=c: Q(0 if fi == 5 else 1, 0.2 + 0.6 * cu[0], 0.2 + 0.6 * cu[1])), 760 + k * 10, 0.02)
    export_food("chicken_cut", P + D); pieces_render("chicken_cut", P + D)

# =================================================================================================== lettuce: 4 leaves
def leaf(mb, length, width, cup, seed, xform):
    r = random.Random(seed); NU, NV = 9, 11
    G = []
    for i in range(NV):
        v = i / (NV - 1); w = width * (math.sin(math.pi * (0.1 + 0.88 * v)) ** 0.65)
        row = []
        for j in range(NU):
            u = j / (NU - 1) * 2 - 1
            z = cup * u * u * (0.4 + v) + 0.004 * math.sin(11 * v + 4 * u + seed) * abs(u) ** 1.5 + 0.0025 * math.sin(23 * v * abs(u) + seed) * (abs(u) > 0.6)
            row.append(tuple(xform @ Vector((v * length, u * w / 2, z))))
        G.append(row)
    uv = lambda i, j: (0.5 * (0.02 + 0.96 * j / (NU - 1)), 0.02 + 0.96 * i / (NV - 1))
    mb.grid(G, uv, smooth=True, flip=True)
    mb.grid([[tuple(Vector(p) - Vector((0, 0, 0.0007))) for p in row] for row in G], uv, smooth=True)

def lettuce_cut():
    clear(); M = cut_mat("lettuce", 0.4)
    P, D = piece_set(4)
    for k in range(4):
        mb = MB()
        L = R.uniform(0.12, 0.15)
        leaf(mb, L, R.uniform(0.09, 0.11), 0.018, k, Matrix.Translation((-L / 2, 0, 0.003)))
        o = mb.obj("leaf", M, P[k])
        P[k].location = (R.uniform(-0.01, 0.01), -0.045 + k * 0.03, k * 0.006); P[k].rotation_euler = (0, 0, R.uniform(-0.5, 0.5))
        D[k].location = (P[k].location.x, P[k].location.y, 0)
        for c in range(3):
            mb = MB()
            for rib in range(4):
                Lr = R.uniform(0.035, 0.055); wdr = R.uniform(0.004, 0.006); NS_ = 6; ph = R.uniform(0, 6.28); rot = Matrix.Rotation(R.uniform(0, 6.28), 3, 'Z')
                off = Vector((R.uniform(-0.008, 0.008), R.uniform(-0.008, 0.008), 0.002 + rib * 0.0015))
                G = [[tuple(off + rot @ Vector((s_ / NS_ * Lr - Lr / 2, e * wdr + 0.005 * math.sin(s_ / NS_ * 3 + ph), 0.0025 * math.sin(s_ / NS_ * 5 + ph) + 0.003))) for e in (-0.5, 0.5)] for s_ in range(NS_ + 1)]
                v0 = R.uniform(0, 0.6); uv = lambda i, j, v0=v0: (0.5 + 0.5 * (0.1 + 0.8 * j), v0 + 0.4 * i / NS_)
                mb.grid(G, uv, flip=True); mb.grid([[(x, y, z - 0.0006) for x, y, z in row] for row in G], uv)
            o = mb.obj("shred%d" % c, M, D[k]); o.location = (R.uniform(-0.02, 0.02), R.uniform(-0.02, 0.02), o.location.z)
    export_food("lettuce_cut", P + D); pieces_render("lettuce_cut", P + D)

# =================================================================================================== corn: bare cob + kernels (#15)
def corn_cut():
    clear(); M = cut_mat("corn", 0.45)
    LEN, RAD, SEG = 0.17, 0.0155, 16
    P = [empty("P0"), empty("P1")]
    mb = MB(); NL = 10
    def rr(t): return RAD * (1 - 0.3 * t * t)
    rings = [[(-LEN / 2 + t * LEN, rr(t) * math.cos(j / SEG * 6.283), rr(t) * math.sin(j / SEG * 6.283) + RAD) for j in range(SEG)] for t in [i / NL for i in range(NL + 1)]]
    mb.grid(rings, lambda i, j: Q(0, j / SEG, i / NL), closed=True)
    mb.ngon(list(reversed(rings[0])), [QD(2, 1.0, -j / SEG * 6.283) for j in reversed(range(SEG))])
    mb.ngon(rings[-1], [QD(2, 0.7, j / SEG * 6.283) for j in range(SEG)])
    sh = [[(-LEN / 2 - d, 0.008 * math.cos(j / 8 * 6.283), RAD + 0.008 * math.sin(j / 8 * 6.283)) for j in range(8)] for d in (0.0, 0.012)]
    mb.grid(sh, lambda i, j: Q(2, 0.5, 0.5), closed=True, flip=True)
    mb.obj("cob", M, P[0])
    # the kernels sliced off: 6 clumps of 6, a loose pile beside the cob
    for p in range(6):
        mb = MB()
        for c in range(6):
            cc = (R.uniform(-0.009, 0.009), R.uniform(-0.009, 0.009), 0.0025 + R.uniform(0, 0.004))
            jitter_box(mb, cc, (0.0085, 0.0075, 0.005), lambda fi, kk, cu: Q(1, 0.15 + 0.7 * cu[0], (0.15 + 0.7 * cu[1]) if fi < 4 else 0.9), seed=800 + p * 6 + c, jit=0.15)
        o = mb.obj("kernels%d" % p, M, P[1]); a = p / 6 * 6.283; o.location = (math.cos(a) * 0.02, math.sin(a) * 0.014, o.location.z)
    P[1].location = (0, 0.05, 0)
    export_food("corn_cut", P); pieces_render("corn_cut", P)

# =================================================================================================== bread v2 (#24)
def loaf_outline(n=40):
    """a sandwich-loaf slice: flat bottom with rounded corners, straight sides, a domed top that overhangs a little"""
    W, Hb, Ht = 0.1, 0.075, 0.03
    pts = []
    def corner(cx, cy, r, a0, a1, k):
        return [(cx + r * math.cos(a0 + (a1 - a0) * t / k), cy + r * math.sin(a0 + (a1 - a0) * t / k)) for t in range(k + 1)]
    rc = 0.012
    pts += corner(W / 2 - rc, rc, rc, -math.pi / 2, 0, 4)                    # bottom right
    pts += [(W / 2, Hb * 0.5)]
    pts += [(W / 2 + 0.004, Hb)]                                               # the top flares over the sides
    for t in range(1, 16):                                                     # the dome, right to left
        a = t / 16 * math.pi
        pts.append(((W / 2 + 0.004) * math.cos(a), Hb + Ht * math.sin(a) * (1 - 0.15 * math.cos(a) ** 2)))
    pts += [(-W / 2 - 0.004, Hb), (-W / 2, Hb * 0.5)]
    pts += corner(-W / 2 + rc, rc, rc, math.pi, 1.5 * math.pi, 4)
    # centre it on y
    cy = (min(p[1] for p in pts) + max(p[1] for p in pts)) / 2
    return [(x, y - cy) for x, y in pts]

def bread_slab(name, out, M, parent, cut_x=None, th=0.013):
    n = len(out); cx = sum(p[0] for p in out) / n; cy = sum(p[1] for p in out) / n
    W = max(p[0] for p in out) - min(p[0] for p in out) if cut_x is None else 0.108; Hh = 0.11
    band = 0.0035
    # inner ring: the outline pulled in by the crust band (along the centroid direction)
    inner = []
    for x, y in out:
        dx, dy = x - cx, y - cy; L = math.hypot(dx, dy) or 1
        inner.append((x - dx / L * band, y - dy / L * band))
    on_cut = [cut_x is not None and abs(p[0] - cut_x) < 1e-6 for p in out]
    for i in range(n):
        if on_cut[i]: inner[i] = out[i]
    mb = MB()
    uvc = lambda x, y: Q(1, 0.5 + x / 0.12, 0.5 + y / 0.12)
    for z, up in ((th, True), (0, False)):
        idx = list(range(n)) if up else list(reversed(range(n)))
        mb.ngon([(inner[j][0], inner[j][1], z) for j in idx], [uvc(*inner[j]) for j in idx])
        for j in range(n):
            j1 = (j + 1) % n
            if on_cut[j] and on_cut[j1]: continue
            q = [(out[j][0], out[j][1], z), (out[j1][0], out[j1][1], z), (inner[j1][0], inner[j1][1], z), (inner[j][0], inner[j][1], z)]
            u = [Q(2, j / n, 0.05), Q(2, (j + 1) / n, 0.05), Q(2, (j + 1) / n, 0.95), Q(2, j / n, 0.95)]
            if not up: q.reverse(); u.reverse()
            if len({tuple(round(c, 7) for c in p) for p in q}) < 3: continue
            mb.ngon(q, u)
    for j in range(n):
        j1 = (j + 1) % n; p0, p1 = out[j], out[j1]; cut = on_cut[j] and on_cut[j1]
        if cut:
            f = lambda i_, jj: Q(3, 0.5 + (p0 if jj == 0 else p1)[1] / Hh, 0.4 + 0.2 * i_)
        else:
            f = lambda i_, jj, j=j: Q(0, (j + jj) / n, 0.3 + 0.4 * i_)
        mb.ngon([(p0[0], p0[1], 0), (p1[0], p1[1], 0), (p1[0], p1[1], th), (p0[0], p0[1], th)], [f(0, 0), f(0, 1), f(1, 1), f(1, 0)], smooth=not cut)
    return mb.obj(name, M, parent)

def clip_x(pts, keep_neg, at):
    inside = (lambda p: p[0] <= at) if keep_neg else (lambda p: p[0] >= at)
    out = []
    for i in range(len(pts)):
        p, q = pts[i], pts[(i + 1) % len(pts)]
        if inside(p): out.append(p)
        if inside(p) != inside(q):
            t = (at - p[0]) / (q[0] - p[0]); out.append((at, p[1] + t * (q[1] - p[1])))
    return out

def bread_r10():
    clear(); M = material("cut_bread", os.path.join(FOOD, "bread", "bread_cut_albedo.png"), rough=0.7)
    f0 = empty("Form0"); P = [empty("P0"), empty("P1")]
    out = loaf_outline()
    bread_slab("slice", out, M, f0)
    for k, neg in enumerate((True, False)):
        h = clip_x(out, neg, 0.0)
        bread_slab("half", h, M, P[k], cut_x=0.0)
        P[k].location.x = -0.003 if neg else 0.003
    export_food("bread_r10", [f0] + P); pieces_render("bread_r10", [f0] + P)

# =================================================================================================== cup noodles (#16)
def cup_noodles():
    clear(); M = pantry_mat(); f0 = empty("Form0"); mb = MB()
    SEG = 40; Hc = 0.092; r0, r1 = 0.033, 0.045
    prof = [(r0, 0.0), (r0 + 0.0005, 0.004)] + [(r0 + (r1 - r0) * t, 0.004 + (Hc - 0.004) * t) for t in (0.25, 0.5, 0.75, 1.0)]
    # the wall in two halves, the label once round each (front and back read the same)
    half = SEG // 2
    for h in range(2):
        G = [[(r * math.cos(math.pi * (h + j / half) - math.pi), r * math.sin(math.pi * (h + j / half) - math.pi), z) for j in range(half + 1)] for r, z in prof]
        mb.grid(G, lambda i, j: C4(2, 1, j / half, prof[i][1] / Hc, 0.0), smooth=True)
    # rolled rim
    rim = [(r1, Hc), (r1 + 0.0025, Hc + 0.0005), (r1 + 0.003, Hc + 0.002), (r1 + 0.0015, Hc + 0.0035), (r1 - 0.0005, Hc + 0.003)]
    lathe(mb, rim, SEG, lambda i, j: C4(3, 1, 0.5 + 0.47 * math.cos(j * 6.283), 0.5 + 0.47 * math.sin(j * 6.283), 0.0))
    # the lid: a flat disc on the rim, its pull tab sticking out at the front (+y)
    lid = [(r1 * math.cos(k / SEG * 6.283), r1 * math.sin(k / SEG * 6.283), Hc + 0.0032) for k in range(SEG)]
    mb.ngon(lid, [C4(3, 1, 0.5 + 0.47 * math.cos(k / SEG * 6.283), 0.5 + 0.47 * math.sin(k / SEG * 6.283), 0.0) for k in range(SEG)])
    tab = [(-0.008, r1 - 0.002, Hc + 0.0034), (0.008, r1 - 0.002, Hc + 0.0034), (0.006, r1 + 0.012, Hc + 0.0034), (-0.006, r1 + 0.012, Hc + 0.0034)]
    mb.ngon(tab, [C4(3, 1, 0.45, 0.06), C4(3, 1, 0.55, 0.06), C4(3, 1, 0.55, 0.02), C4(3, 1, 0.45, 0.02)])
    mb.ngon(list(reversed(tab)), [C4(3, 1, 0.45, 0.02), C4(3, 1, 0.55, 0.02), C4(3, 1, 0.55, 0.06), C4(3, 1, 0.45, 0.06)])
    mb.ngon([(r0 * math.cos(-k / SEG * 6.283), r0 * math.sin(-k / SEG * 6.283), 0) for k in range(SEG)], [C4(3, 3, 0.5, 0.5)] * SEG)
    mb.obj("cup", M, f0)
    export_food("pantry_cupnoodles", [f0]); render("cupnoodles", tag="r10")

# =================================================================================================== run
os.makedirs(RENDERS, exist_ok=True)
for fn in (tomato_cut, potato_cut, mushroom_cut, chicken_cut, lettuce_cut, corn_cut, bread_r10, cup_noodles):
    fn()
import json
json.dump(MANIFEST, open(os.path.join(RENDERS, "manifest_r10.json"), "w"), indent=1)
