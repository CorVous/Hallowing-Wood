# Whole fir boughs with needles near life size, laid out from Poly Haven fir twigs (CC0) and baked top-down.
# top_a/b/c: a bough seen from above. side_a/b: a bough seen from the side with its hanging twigs. tip: a short leader.
# Usage: blender -b <fir_tree_01.blend> --python bake_boughs.py -- <outdir> <px_per_m>
import bpy, sys, os, math, random, json
from mathutils import Vector, Matrix
ROOT = r"D:\VRChat Worlds\Campsite"
code = open(os.path.join(ROOT, "tools", "bake_cards.py")).read()
exec(code[:code.index("# ---- per object")])
MAIN = [o.name for o in bpy.data.objects if "twig_main" in o.name and "LOD" not in o.name]
TIP = [o.name for o in bpy.data.objects if "twig_tip" in o.name and "LOD" not in o.name]
print("SRC", MAIN, TIP)
dg0 = bpy.context.evaluated_depsgraph_get()
for n in MAIN + TIP:          # measured in their own view layer
    bpy.data.objects[n].hide_set(False); bpy.data.objects[n].hide_viewport = False
SRC = {}
for n in MAIN + TIP:
    so = bpy.data.objects[n]; tmp = so.copy(); scene.collection.objects.link(tmp); tmp.hide_render = False
    dg = scene.view_layers[0].depsgraph; dg.update(); ev = tmp.evaluated_get(dg)
    me = bpy.data.meshes.new_from_object(ev, preserve_all_data_layers=True, depsgraph=dg)
    R = so.matrix_world.to_3x3().to_4x4()
    me.transform(R)
    ys = [v.co.y for v in me.vertices]; SRC[n] = (me, max(ys)); print("MESH", n, len(me.vertices), round(max(ys), 2))
    bpy.data.objects.remove(tmp)
wood = bpy.data.materials.new("boughwood"); wood.use_nodes = True
wood.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.045, 0.03, 0.02, 1)

def stem(pts, r0, r1, obs):
    vs, fs = [], []
    for i, p in enumerate(pts):
        t = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized(); s = t.cross(Vector((0, 0, 1))).normalized(); u = s.cross(t)
        r = r0 + (r1 - r0) * i / (len(pts) - 1)
        for k in range(6):
            a = k * math.pi / 3; vs.append(p + s * (math.cos(a) * r) + u * (math.sin(a) * r))
        if i:
            b = (i - 1) * 6
            fs += [(b + k, b + (k + 1) % 6, b + 6 + (k + 1) % 6, b + 6 + k) for k in range(6)]
    vs = [v - Vector((0, 0, 0.07)) for v in vs]
    me = bpy.data.meshes.new("stem"); me.from_pydata([tuple(v) for v in vs], [], fs); me.materials.append(wood)
    ob = bpy.data.objects.new("stem", me); scene.collection.objects.link(ob); obs.append(ob)

def twig(rng, pos, ang, length, obs, roll=0.0, tip=False, lift=0.0):
    """a twig at pos; ang = degrees from +Y, clockwise; length in metres"""
    n = rng.choice(TIP if tip else MAIN); me, L = SRC[n]
    s = length / L
    ob = bpy.data.objects.new("tw", me)
    ob.matrix_world = (Matrix.Translation(pos) @ Matrix.Rotation(math.radians(-ang), 4, "Z") @ Matrix.Rotation(math.radians(lift), 4, "X")
                       @ Matrix.Rotation(math.radians(roll), 4, "Y") @ Matrix.Scale(s * (1 if rng.random() < .5 else 1), 4))
    scene.collection.objects.link(ob); obs.append(ob)

def top(seed, L=2.4, W=0.85):
    rng = random.Random(seed); obs = []
    axis = lambda y: Vector((0.05 * math.sin(y * 1.9 + seed), y, 0))
    stem([axis(L * i / 12) for i in range(13)], 0.013, 0.003, obs)
    y, side = 0.22, 1
    while y < L - 0.22:
        f = y / L
        ln = W * (0.55 + 0.9 * f if f < 0.42 else 1.0 * (1 - f) / 0.58 * 0.93 + 0.16) * rng.uniform(0.78, 1.12)
        a = side * (62 - 16 * f + rng.uniform(-7, 7)); d = Vector((math.sin(math.radians(a)), math.cos(math.radians(a)), 0))
        p = axis(y); z = rng.uniform(-0.04, 0.04)
        bend = Vector((0, 0.16 * ln, 0))
        pt = lambda t: p + d * (ln * t) + bend * t * t + Vector((0, 0, z * t))
        stem([pt(t / 5) for t in range(6)], 0.005, 0.0015, obs)
        # side shoots along the side branch, then its own end
        t, s2 = 0.16, rng.choice((-1, 1))
        while t < 0.86 and ln > 0.3:
            twig(rng, pt(t), a + s2 * rng.uniform(34, 50) - side * 10 * t, rng.uniform(0.44, 0.58) * (1.05 - 0.4 * t), obs, rng.uniform(-25, 25))
            t += rng.uniform(0.095, 0.13) / ln; s2 = -s2
        twig(rng, pt(0.72), a - side * 14, max(0.36, ln * 0.5), obs, rng.uniform(-15, 15))
        twig(rng, p, a * 0.75, rng.uniform(0.38, 0.5), obs, rng.uniform(-20, 20))   # covers the fork at the main stem
        y += rng.uniform(0.085, 0.125); side = -side
    twig(rng, axis(L - 0.34), rng.uniform(-6, 6), 0.42, obs)
    return obs

def curtain(seed, L=2.4, D=0.75):
    """side view: the bough runs along +Y (its end dips), twigs hang toward +X (down)"""
    rng = random.Random(seed); obs = []
    axis = lambda y: Vector((0.10 * (y / L) ** 2 + 0.03 * math.sin(y * 2.3 + seed), y, 0))
    stem([axis(L * i / 12) for i in range(13)], 0.013, 0.003, obs)
    y = 0.12
    while y < L - 0.1:
        f = y / L
        ln = D * (0.45 + 0.75 * math.sin(math.pi * min(1, f * 0.95 + 0.08))) * rng.uniform(0.45, 1.15)
        a = 90 - 24 * rng.uniform(0.3, 1.3); d = Vector((math.sin(math.radians(a)), math.cos(math.radians(a)), 0))
        p = axis(y) + Vector((0, 0, rng.uniform(-0.08, 0.08)))
        pt = lambda t: p + d * (ln * t) + Vector((0.10 * ln * t * t, -0.10 * ln * t * t, 0))
        stem([pt(t / 4) for t in range(5)], 0.0035, 0.001, obs)
        t = 0.05
        while t < 0.8:
            twig(rng, pt(t), a + rng.uniform(-32, 24), rng.uniform(0.34, 0.48), obs, rng.uniform(-80, 80)); t += 0.17 / max(ln, .2)
        twig(rng, pt(0.65), a + 5, max(0.28, ln * 0.5), obs, rng.uniform(-60, 60))
        if rng.random() < 0.55:      # short upright twigs on top of the bough
            twig(rng, p, -rng.uniform(30, 60), rng.uniform(0.2, 0.32), obs, rng.uniform(-60, 60))
        y += rng.uniform(0.07, 0.12)
    twig(rng, axis(L - 0.32), 14, 0.42, obs)
    return obs

def leader(seed, L=1.1):
    rng = random.Random(seed); obs = []
    stem([Vector((0, L * i / 6, 0)) for i in range(7)], 0.012, 0.003, obs)
    y, side = 0.1, 1
    while y < L - 0.15:
        twig(rng, Vector((0, y, 0)), side * rng.uniform(38, 58), 0.46 * (1 - y / L) + 0.15, obs, rng.uniform(-30, 30)); side = -side; y += 0.06
    twig(rng, Vector((0, L - 0.3, 0)), 0, 0.34, obs)
    return obs

meta = {}
SPECS = {"top_a": lambda: top(3), "top_b": lambda: top(8, W=0.78), "top_c": lambda: top(15, 2.2, 0.72), "side_a": lambda: curtain(4), "side_b": lambda: curtain(9, 2.2, 0.62), "leader": lambda: leader(5)}
for name, fn in SPECS.items():
    for c in list(scene.collection.objects):
        if c != cam: scene.collection.objects.unlink(c)
    obs = fn(); scene.view_layers[0].depsgraph.update()
    for ob in obs:
        for m in ob.data.materials:
            if m: prepare(m)
    lo = Vector((1e9,) * 3); hi = -lo
    for ob in obs:
        for c in ob.bound_box:
            w = ob.matrix_world @ Vector(c)
            for i in range(3): lo[i] = min(lo[i], w[i]); hi[i] = max(hi[i], w[i])
    w, h = hi.x - lo.x, hi.y - lo.y; ctr = (lo + hi) / 2
    cam.location = (ctr.x, ctr.y, hi.z + 5); cam_data.ortho_scale = max(w, h); cam_data.clip_end = 100
    scene.render.resolution_x, scene.render.resolution_y = round(w * PPM), round(h * PPM); scene.render.resolution_percentage = 100
    for mode in ("albedo", "normal", "ao"):
        set_mode(mode); scene.render.filepath = os.path.join(OUT, f"{name}_{mode}.png"); bpy.ops.render.render(write_still=True, scene=scene.name)
    meta[name] = {"min": list(lo), "max": list(hi), "pad": 0, "w": w, "h": h, "origin": [0, 0, 0], "res": [scene.render.resolution_x, scene.render.resolution_y]}
    print("CARD", name, len(obs), round(w, 2), round(h, 2))
    for ob in obs: bpy.data.objects.remove(ob)
json.dump(meta, open(os.path.join(OUT, "cards_meta.json"), "w"), indent=1)
