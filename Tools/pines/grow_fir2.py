# Douglas firs with real branch whorls: each limb carries a fir bough card from above, crossed by one seen from the side.
# Writes trees/<name>2.blend (for review renders and the impostor bake) and export/<name>2.bin (read by the Unity swap tool).
# Usage: blender -b --python grow_fir2.py -- <name> <seed> H=.. base=.. R=.. r0=.. [bark_from=<old blend>]
import bpy, sys, os, json, math, random, struct
import numpy as np
from mathutils import Vector, Matrix, noise
ROOT = r"D:\VRChat Worlds\Campsite"
argv = sys.argv[sys.argv.index("--") + 1:]; NAME, SEED = argv[0], int(argv[1]); O = dict(a.split("=", 1) for a in argv[2:])
H = float(O.get("H", 30)); BASE = float(O.get("base", .1)); RMAX = float(O.get("R", 5)); R0 = float(O.get("r0", .5)); GAP = float(O.get("gap", .62)); BS = float(O.get("bough", 1))
rng = random.Random(SEED * 131 + 7); U = rng.uniform; vr = random.Random(SEED)
for o in list(bpy.data.objects): bpy.data.objects.remove(o)
ATLAS = json.load(open(os.path.join(ROOT, "cards", "fir2_cards.json")))
TILE = 1.5 * max(1, R0 / .6)
ph = U(0, 9); lean = (U(-.25, .25), U(-.25, .25))
def axis(z):
    t = z / H; return Vector((lean[0] * t * t + .10 * math.sin(z * .33 + ph) * t, lean[1] * t * t + .10 * math.cos(z * .27 + ph) * t, z))
def trunk_r(z):
    t = max(0, min(1, z / H)); return R0 * ((1 - t) ** .85 * .97 + .012)

class M:      # one mesh with three lists: bark, cards
    def __init__(s): s.v, s.n, s.uv, s.ao, s.t = [], [], [], [], {"bark": [], "cards": []}
    def add(s, vs, ns, uvs, aos, tris, k):
        b = len(s.v); s.v += vs; s.n += ns; s.uv += uvs; s.ao += aos; s.t[k] += [tuple(b + i for i in t) for t in tris]
LOD = [M(), M(), M()]

cb = H * BASE
def crown_r(z):                       # crown radius at height z: widest a little above its base, a pointed top
    u = (z - cb) / (H - cb)
    if u < 0: return 0
    u = min(u, 1)
    return RMAX * min(1, .70 + u * 3.0) * (1 - u) ** .9 + .12
def ao_at(p):
    a = axis(p.z); d = min(1, math.hypot(p.x - a.x, p.y - a.y) / max(crown_r(p.z), .5)); u = p.z / H
    g = .45 + .55 * min(1, max(0, p.z / 2.0))
    if p.z < cb: return (.80) * g
    return (.40 + .60 * d ** .8) * (.74 + .26 * u) * g

def tube(m, pts, rs, sides, utile, fl=None):
    vs, ns, uvs, aos, T = [], [], [], [], []; vl = 0
    nrm = None
    for k, p in enumerate(pts):
        t = (pts[min(k + 1, len(pts) - 1)] - pts[max(k - 1, 0)]).normalized()
        if nrm is None: nrm = t.cross(Vector((0, 0, 1)) if abs(t.z) < .9 else Vector((1, 0, 0))).normalized()
        nrm = (nrm - t * nrm.dot(t)).normalized(); bi = t.cross(nrm)
        if k: vl += (pts[k] - pts[k - 1]).length
        for j in range(sides + 1):
            a = 2 * math.pi * j / sides; d = nrm * math.cos(a) + bi * math.sin(a); r = rs[k] * (fl(p, math.atan2(d.y, d.x)) if fl else 1)
            q = p + d * r; vs.append(q); ns.append(d); uvs.append((utile * j / sides, vl / TILE)); aos.append(ao_at(q))
        if k:
            b = (k - 1) * (sides + 1)
            for j in range(sides): T += [(b + j, b + j + 1, b + sides + 2 + j), (b + j, b + sides + 2 + j, b + sides + 1 + j)]
    m.add(vs, ns, uvs, aos, T, "bark")

# trunk with a gentle root flare: a few low ridges that fade out by ~1.6 m
nr = rng.choice((5, 6, 7)); ra = [2 * math.pi * i / nr + U(-.3, .3) for i in range(nr)]; rh = [U(.6, 1.2) for _ in ra]
def flare(p, a):
    h = p.z / max(1, R0 / .5); f = max(0, 1 - h / 1.5)
    if f <= 0 : return 1 + .035 * math.sin(a * 3 + p.z * .9 + ph)
    rid = max(math.exp(-((a - x + math.pi) % (2 * math.pi) - math.pi) ** 2 / .10) * y for x, y in zip(ra, rh))
    return 1 + .30 * f ** 1.5 + .75 * rid * f ** 2.6 + .035 * math.sin(a * 3 + p.z * .9 + ph)
hs = max(1, R0 / .5); zs0 = [-1.2 * hs, -.3 * hs, .15 * hs, .5 * hs, .95 * hs, 1.6 * hs]
def trunk(m, n, sides, low):
    z = (zs0 if low else [-1.2 * hs, .2 * hs, 1.4 * hs]); z = z + [z[-1] + (H * .985 - z[-1]) * (i / n) ** .95 for i in range(1, n + 1)]
    ut = max(1, round(2 * math.pi * R0 / TILE))
    tube(m, [axis(q) for q in z], [trunk_r(max(0, q)) for q in z], sides, ut, flare if low else (lambda p, a: 1 + .3 * max(0, 1 - p.z / hs / 1.5) ** 1.5))
if "bark_from" not in O:
    trunk(LOD[0], 8, 14, True); trunk(LOD[1], 4, 8, True); trunk(LOD[2], 4, 6, False)
else:                                   # the big tree keeps its trunk and roots (things are built round them)
    fh = open(O["bark_from"], "rb")          # dumped from the world's own mesh: position, normal, uv per vertex, then triangles
    for m in LOD:
        n, = struct.unpack("<i", fh.read(4)); D = np.frombuffer(fh.read(n * 32), "<f4").reshape(n, 8); k, = struct.unpack("<i", fh.read(4)); T = np.frombuffer(fh.read(k * 4), "<i4").reshape(-1, 3)
        P = np.stack([-D[:, 0], -D[:, 2], D[:, 1]], 1); Q = np.stack([-D[:, 3], -D[:, 5], D[:, 4]], 1)
        par = list(range(n))
        def find(x):
            while par[x] != x: par[x] = par[par[x]]; x = par[x]
            return x
        seen = {}
        for i in sorted(set(T.ravel().tolist())): par[find(i)] = find(seen.setdefault(tuple(np.round(P[i], 3)), i))
        for t in T: par[find(t[0])] = find(t[1]); par[find(t[1])] = find(t[2])
        zr = {}
        for i in set(T.ravel().tolist()): f = find(i); z = P[i, 2]; lo, hi = zr.get(f, (1e9, -1e9)); zr[f] = (min(lo, z), max(hi, z))
        keep = {f for f, (lo, hi) in zr.items() if lo < H * .12 or hi - lo > H * .5}
        T = [t for t in T if find(t[0]) in keep]; ids = sorted({int(i) for t in T for i in t}); mp = {i: j for j, i in enumerate(ids)}
        vs = [Vector(P[i]) for i in ids]
        m.add(vs, [Vector(Q[i]) for i in ids], [(float(D[i, 6]), float(D[i, 7])) for i in ids], [ao_at(v) for v in vs], [(mp[t[2]], mp[t[1]], mp[t[0]]) for t in T], "bark")
        print("COUNTS BARK kept", len(T), "islands", len(keep), "of", len(zr))
    top = sorted(((v.z, v) for v in LOD[0].v if 18 < v.z < 22), key=lambda q: q[0]); print("COUNTS AXIS at 20 m", sum((v for _, v in top), Vector()) / max(1, len(top)), "r", max(math.hypot(v.x, v.y) for _, v in top) if top else 0)

def card(m, kind, lod, org, Y, up, scale, curve, fold, roll=0, hang=False):
    """lay a bough card: origin, outward axis Y, 'up' hint; curve(t) = downward offset along it; fold = sides drop"""
    c = ATLAS[kind]["lods"][lod]; X = Y.cross(up).normalized(); Z = X.cross(Y).normalized()
    if hang: X, Z = -Z, X             # card +X points down
    if roll: rm = Matrix.Rotation(roll, 3, Y); X = rm @ X; Z = rm @ Z
    warm = vr.uniform(.93, 1.10); shade = vr.uniform(.78, 1.2) * (.82 if hang else 1)      # no two boughs quite the same green
    L = ATLAS[kind]["L"] * scale; vs, ns, aos = [], [], []
    for x, y in c["v"]:
        x *= scale; y *= scale; t = max(0, y) / L
        p = org + Y * y + X * x - Vector((0, 0, 1)) * (curve * L * t * t) - (Z * (fold * abs(x)) if not hang else Vector())
        a = axis(p.z); out = Vector((p.x - a.x, p.y - a.y, 0)); out = out.normalized() if out.length > .05 else Vector((0, 0, 1))
        ref = (out * .75 + Vector((0, 0, .65))).normalized()
        g = ao_at(p) * shade; aos.append((g * warm, g, g * (2 - warm) ** 1.5)); cn = Z if Z.dot(ref) >= 0 else -Z
        vs.append(p); ns.append((cn * .75 + ref * .55).normalized())
    m.add(vs, ns, [tuple(u) for u in c["uv"]], aos, c["t"], "cards")

TOPS, SIDES = ["top_a", "top_b", "top_c"], ["side_a", "side_b"]
az = U(0, 6.28); z = cb + U(0, .3); nb = 0
while z < H - .8:
    u = (z - cb) / (H - cb); k = 5 if u < .75 else 4
    k = max(3, k + rng.choice((-1, 0, 0, 1)))
    for i in range(k):
        zz = z + U(-.3, .3) * min(1, H / 30); a = az + 2 * math.pi * i / k + U(-.28, .28)
        lob = 1 + .34 * noise.noise(Vector((math.cos(a) * 1.3 + SEED, math.sin(a) * 1.3, zz * .16)))
        L = crown_r(zz) * rng.triangular(.55, 1.22, .98) * lob
        if u < .45 and rng.random() < .07: L *= .5
        p0 = axis(zz); d = Vector((math.cos(a), math.sin(a), 0))
        el = math.radians(-16 + 62 * u ** 1.25 + U(-13, 13)); sag = .16 * (1 - u) * U(.7, 1.3)
        L = max(L, .32)
        pt = lambda s: p0 + d * (math.cos(el) * s) + Vector((0, 0, math.sin(el) * s - sag * s * s / L + .9 * sag * (max(0, s / L - .55) ** 2) * L))
        tan = lambda s: (pt(s + .05) - pt(s - .05)).normalized()
        keep = rng.random(); nb += 1; r = max(.014, .013 * L + .006) * max(1, R0 / .9)
        S = min(1.35, max(.28, L / 2.75)) * BS; Lc = 2.45 * S; s0 = max(0, L - Lc * .97); Y = tan(s0 + Lc * .5); org = pt(s0 + Lc * .5) - Y * (Lc * .5)
        top, side = rng.choice(TOPS), rng.choice(SIDES); rl = U(-.38, .38); cv = U(.04, .16); up = Vector((0, 0, 1))
        if L > .9:                     # the limb lies in the card it carries, under the needles
            drop = lambda q: org + Y * q - Vector((0, 0, cv * Lc * (q / Lc) ** 2 + .03 + r * .5))
            ln = [p0, drop(.12 * Lc), drop(.58 * Lc)] if s0 < .5 else [p0, drop(0), drop(.55 * Lc)]
            tube(LOD[0], ln, [r, r * .72, r * .25], 4 if r > .055 else 3, 1)
            if L > 2.6 and keep < .6: tube(LOD[1], [ln[0], ln[2]], [r, r * .3], 3, 1)
        if u > .93: top = "leader"; S = L / 1.2; Y = tan(L * .5); org = p0
        card(LOD[0], top, "full", org, Y, up, S, cv, U(.2, .5), rl)
        card(LOD[0], side, "full" if u < .6 else "lite", org - Vector((0, 0, .03)), Y, up, S * U(.82, 1), cv, 0, U(-.2, .2), True)
        if L > 2.7:                    # side boughs fill the wide part of the crown
            for sg in (-1, 1):
                q = s0 + U(-.15, .35); q = max(.5, q); yy = (Matrix.Rotation(sg * U(.62, .95), 3, "Z") @ tan(q)); yy.z -= .08
                card(LOD[0], rng.choice(TOPS), "lite", pt(q), yy.normalized(), up, S * U(.62, .8), U(.05, .15), U(.1, .25), U(-.35, .35))
                if sg > 0 and keep < .5: card(LOD[1], rng.choice(TOPS), "min", pt(q), yy.normalized(), up, S * .85, .1, .1, U(-.35, .35))
        if L > 3.9 * BS:               # an inner bough hides the trunk in big crowns
            q = U(.5, 1.0); card(LOD[0], rng.choice(SIDES), "lite", pt(q), tan(q), up, S * .7, .05, 0, U(-.4, .4), True)
        q = s0 - 1.5 * S
        while q > 1.6 and L > 5.5:      # long limbs of the big tree: more side boughs further in
            for sg in (-1, 1):
                yy = (Matrix.Rotation(sg * U(.7, 1.1), 3, "Z") @ tan(q)).normalized(); tp = rng.choice(TOPS)
                card(LOD[0], tp, "lite", pt(q), yy, up, S * U(.7, .95), U(.05, .15), U(.1, .25), U(-.35, .35))
                if sg > 0: card(LOD[1], tp, "min", pt(q), yy, up, S * 1.05, .1, .1, U(-.3, .3))
            q -= 1.9 * S
        card(LOD[1], top, "lite", org, Y, up, S * 1.05, cv, .18, rl)
        card(LOD[1], side, "min", org, Y, up, S * 1.05, cv, 0, U(-.2, .2), True)
        if keep < .62 or u > .9:
            card(LOD[2], top, "min", org, Y, up, S * 1.25, cv, .1, rl)
            if keep < .40: card(LOD[2], side, "min", org, Y, up, S * 1.3, cv, 0, U(-.3, .3), True)
    az += 2.4; z += GAP * U(.8, 1.2) * (1 - .45 * u) * (H / 30 if H > 40 else 1)
z = cb - .2                           # dead limbs below a high crown
while BASE > .2 and z > 3.2 * max(1, H / 40):
    a = U(0, 6.28); d = Vector((math.cos(a), math.sin(a), U(-.35, .1))); l = U(.4, 1.9) * (.5 + .5 * z / cb) * max(1, H / 40); r = U(.018, .035) * max(1, H / 40); p0 = axis(z)
    tube(LOD[0], [p0, p0 + d * (l * .6 + R0), p0 + d * (l + R0) - Vector((0, 0, l * .15))], [r, r * .7, r * .2], 3, 1); z -= U(.25, 1.1) * max(1, H / 40)
for i, m in enumerate(LOD):           # the leader at the very top
    tp = axis(H - 1.15)
    for q in range(2 if i < 2 else 1):
        card(m, "leader", ["full", "lite", "min"][i], tp, Vector((.04, .03, 1)).normalized(), Vector((math.cos(q * 1.57), math.sin(q * 1.57), 0)), 1.0, 0, 0)

cnt = {f"LOD{i}": dict(bark=len(m.t["bark"]), cards=len(m.t["cards"]), verts=len(m.v)) for i, m in enumerate(LOD)}; cnt["limbs"] = nb
allp = np.array([tuple(v) for v in LOD[0].v]); cnt["rmax"] = round(float(np.hypot(allp[:, 0], allp[:, 1]).max()), 2); cnt["zmax"] = round(float(allp[:, 2].max()), 2)
print("COUNTS", NAME, json.dumps(cnt))

# ---- materials and review meshes
def img(f, nc=False):
    im = bpy.data.images.load(os.path.join(ROOT, "cards", f), check_existing=True)
    if nc: im.colorspace_settings.name = "Non-Color"
    return im
def mat(name, alb, nor, cutout):
    m = bpy.data.materials.new(name); m.use_nodes = True; nt = m.node_tree; N = nt.nodes.new; L = nt.links.new; b = nt.nodes["Principled BSDF"]
    t = N("ShaderNodeTexImage"); t.image = img(alb); n = N("ShaderNodeTexImage"); n.image = img(nor, True); nm = N("ShaderNodeNormalMap")
    ao = N("ShaderNodeVertexColor"); ao.layer_name = "AO"; mx = N("ShaderNodeVectorMath"); mx.operation = "MULTIPLY"
    L(t.outputs["Color"], mx.inputs[0]); L(ao.outputs["Color"], mx.inputs[1]); L(mx.outputs[0], b.inputs["Base Color"]); L(n.outputs["Color"], nm.inputs["Color"]); L(nm.outputs[0], b.inputs["Normal"])
    b.inputs["Roughness"].default_value = .8; b.inputs["Specular IOR Level"].default_value = .25
    if cutout:
        g = N("ShaderNodeMath"); g.operation = "GREATER_THAN"; g.inputs[1].default_value = .4; L(t.outputs["Alpha"], g.inputs[0]); L(g.outputs[0], b.inputs["Alpha"])
    return m
MB, MC = mat("fir_bark", "fir_bark2_albedo.png", "fir_bark2_normal.png", False), mat("fir_cards", "fir2_albedo.png", "fir2_normal.png", True)
for i, m in enumerate(LOD):
    for k, mt in (("bark", MB), ("cards", MC)):
        me = bpy.data.meshes.new(f"{NAME}_{k}_LOD{i}"); me.from_pydata([tuple(v) for v in m.v], [], m.t[k])
        uv = me.uv_layers.new(name="UVMap")
        for l in me.loops: uv.data[l.index].uv = m.uv[l.vertex_index]
        ca = me.color_attributes.new("AO", "FLOAT_COLOR", "POINT")
        for j, a in enumerate(m.ao): ca.data[j].color = (*(a if isinstance(a, tuple) else (a, a, a)), 1)
        for p in me.polygons: p.use_smooth = True
        me.normals_split_custom_set_from_vertices([tuple(n) for n in m.n]); me.materials.append(mt)
        bm = bpy.data.objects.new(me.name, me); bpy.context.scene.collection.objects.link(bm)
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(ROOT, "trees", NAME + "2.blend"))
# Unity = (-x, z, -y), which mirrors, so triangles flip
with open(os.path.join(ROOT, "export", NAME + "2.bin"), "wb") as f:
    f.write(struct.pack("<i", 3))
    for m in LOD:
        V = np.array([tuple(v) for v in m.v], np.float32)[:, [0, 2, 1]] * np.array([-1, 1, -1], np.float32); Nn = np.array([tuple(v) for v in m.n], np.float32)[:, [0, 2, 1]] * np.array([-1, 1, -1], np.float32)
        f.write(struct.pack("<i", len(V))); f.write(V.astype("<f4").tobytes()); f.write(Nn.astype("<f4").tobytes()); f.write(np.array(m.uv, "<f4").tobytes()); f.write(np.array([a if isinstance(a, tuple) else (a, a, a) for a in m.ao], "<f4").tobytes())
        for k in ("bark", "cards"):
            T = np.array(m.t[k], "<i4")[:, ::-1]; f.write(struct.pack("<i", T.size)); f.write(T.tobytes())
