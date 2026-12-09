# Picnic-table kitchen models for Cor's 12-02 VR notes #13 #15 #16, built with make_cut_food.py's helpers (its code up
# to the foods section is run first, so the atlas UV helpers, MB, lathe, export_food and render are the same).
#   blender -b --factory-startup --python make_kitchen_models.py -- <Unity Assets> <out root> <renders dir> <mirror dl dir>
# <out root>/Cooking/Models/food must hold the textures (bread, pantry, rice, ricecooker) for the preview renders.
# Writes (real metres, base on z = 0, Form0..FormN empties as make_cut_food.py):
#   food/bread/bread_slice.fbx          one sandwich slice lying flat (Form0) / cut in two halves (Form1)  [#16]
#   food/ricecooker/ricecooker.fbx      rice cooker, lid open, inner pot full of cooked rice (static prop)  [#13]
#   food/ricecooker/ricecooker_spoon.fbx  rice spoon (The Base Mesh rice_spoon, CC0), a "Head" empty at its bowl
#   food/rice/rice_bits.fbx             rice_mound (a dish's cooked rice, flat-bottomed dome) and rice_clump (on the spoon)
#   food/pantry/pantry_chili_sauce.fbx, pantry_bbq_sauce.fbx, pantry_mayo.fbx: The Base Mesh sauce_bottle, bottle_02 and
#       glass_jar_01 (CC0) re-UV'd onto the pantry label atlas (generic labels, no brands)                [#15]
import bpy, bmesh, sys, os, math, random
from mathutils import Vector, Matrix

_src = os.path.join(sys.argv[sys.argv.index("--") + 1], "Cooking", "Models", "_src~", "make_cut_food.py")
_txt = open(_src, encoding="utf8").read()
exec(compile(_txt[:_txt.index("# =================================================================================================== foods")], _src, "exec"))
DL = a[3]

def C(cx, cy, u, v, inset=0.03):
    """pantry atlas cell (cx, cy) of 4x4, image rows from the top (as make_cut_food.C)"""
    u = inset + (1 - 2 * inset) * min(max(u, 0), 1); v = inset + (1 - 2 * inset) * min(max(v, 0), 1)
    return ((cx + u) / 4, 1 - (cy + 1 - v) / 4)

# ------------------------------------------------------------------------------------------------- #16 bread slices
def slice_outline(n=28):
    """sandwich-loaf slice in x/y: squarish bottom, a domed top a little wider than the base; counter-clockwise"""
    A, B = 0.054, 0.056
    pts = []
    for i in range(n):
        t = i / n * 2 * math.pi
        c, s = math.cos(t), math.sin(t)
        x = A * math.copysign(abs(c) ** 0.55, c); y = B * math.copysign(abs(s) ** (0.5 if s < 0 else 0.8), s)
        if y > 0: x *= 1 + 0.1 * (y / B) ** 0.5
        pts.append((x, y))
    return pts

def clip_x(pts, keep_neg, at):
    """Sutherland-Hodgman against the line x = at"""
    inside = (lambda p: p[0] <= at) if keep_neg else (lambda p: p[0] >= at)
    out = []
    for i in range(len(pts)):
        p, q = pts[i], pts[(i + 1) % len(pts)]
        if inside(p): out.append(p)
        if inside(p) != inside(q):
            t = (at - p[0]) / (q[0] - p[0]); out.append((at, p[1] + t * (q[1] - p[1])))
    return out

def bread_piece(name, out, M, parent, cut_x=None):
    """a flat slab (thickness th, in z) on outline `out`: crumb faces with a 4 mm crust ring, crust round the side
    (crumb on a cut edge x = cut_x); bread atlas quadrants as make_cut_food.bread()"""
    W, Hh, th = 0.12, 0.12, 0.013
    n = len(out); cx = sum(p[0] for p in out) / n; cy = sum(p[1] for p in out) / n
    sc_ = 0.92
    inner = [(cx + (x - cx) * sc_, cy + (y - cy) * sc_) for x, y in out]
    on_cut = [cut_x is not None and abs(p[0] - cut_x) < 1e-6 for p in out]
    for i in range(n):   # the crumb runs right up to the cut edge
        if on_cut[i]: inner[i] = out[i]
    mb = MB()
    uvc = lambda x, y: Q(1, 0.5 + x / W, 0.5 + y / Hh)
    for z, up in ((th, True), (0, False)):
        idx = list(range(n)) if up else list(reversed(range(n)))
        mb.ngon([(inner[j][0], inner[j][1], z) for j in idx], [uvc(*inner[j]) for j in idx])
        for j in range(n):
            j1 = (j + 1) % n
            if on_cut[j] and on_cut[j1]: continue
            q = [(out[j][0], out[j][1], z), (out[j1][0], out[j1][1], z), (inner[j1][0], inner[j1][1], z), (inner[j][0], inner[j][1], z)]
            u = [Q(2, j / n, 0.2), Q(2, (j + 1) / n, 0.2), Q(2, (j + 1) / n, 0.3), Q(2, j / n, 0.3)]
            if not up: q.reverse(); u.reverse()
            if len({tuple(round(c, 7) for c in p) for p in q}) < 3: continue
            mb.ngon(q, u)
    for j in range(n):   # side band
        j1 = (j + 1) % n
        p0, p1 = out[j], out[j1]
        cut = on_cut[j] and on_cut[j1]
        f = lambda i_, jj: (Q(1, 0.5 + (p0 if jj == 0 else p1)[1] / Hh, 0.45 + 0.1 * i_) if cut else Q(0, (j + jj) / n, 0.3 + 0.4 * i_))
        mb.ngon([(p0[0], p0[1], 0), (p1[0], p1[1], 0), (p1[0], p1[1], th), (p0[0], p0[1], th)], [f(0, 0), f(0, 1), f(1, 1), f(1, 0)], smooth=not cut)
    return mb.obj(name, M, parent)

def bread_slice():
    clear(); M = material("bread", tex("bread"), tex("bread", "normal"))
    f0, f1 = empty("Form0"), empty("Form1")
    out = slice_outline()
    bread_piece("slice", out, M, f0)
    gap = 0.002
    for k, neg in enumerate((True, False)):
        h = clip_x(out, neg, 0.0)
        o = bread_piece("half%d" % k, h, M, f1, cut_x=0.0)
        o.location.x += -gap if neg else gap
    export_food("bread_slice", [f0, f1])

# ------------------------------------------------------------------------------------------------- #13 rice cooker
RC_POT_R, RC_RICE_Z, RC_TOP = 0.094, 0.152, 0.2

def disc_uv(q, r):
    return lambda x, y: Q(q, 0.5 + 0.5 * x / r, 0.5 + 0.5 * y / r)

def rice_cooker():
    clear(); M = material("ricecooker", tex("ricecooker"), rough=0.35); MR = material("rice", tex("rice"), rough=0.45)
    f0 = empty("Form0"); SEG = 40
    # shell: dark foot ring, cream body bulging a little, a top deck that rolls into the inner pot's rim
    body = [(0.112, 0.0), (0.12, 0.004), (0.124, 0.012)]
    mb = MB(); lathe(mb, body, SEG, lambda i, j: Q(1, j, i / 2)); mb.ngon([(0.112 * math.cos(-k / SEG * 6.283), 0.112 * math.sin(-k / SEG * 6.283), 0) for k in range(SEG)], [Q(1, 0.5, 0.5)] * SEG)
    shell = [(0.124, 0.012), (0.13, 0.04), (0.132, 0.1), (0.13, 0.16), (0.124, 0.188), (0.114, 0.198), (0.104, RC_TOP)]
    lathe(mb, shell, SEG, lambda i, j: Q(0, j, i / (len(shell) - 1)))
    rim = [(0.104, RC_TOP), (0.099, RC_TOP + 0.002), (0.096, RC_TOP - 0.002)]
    lathe(mb, rim, SEG, lambda i, j: Q(1, j, i / 2))
    # inner pot: brushed steel wall from the rim down to the rice (faces inward)
    wall = [(RC_POT_R, RC_RICE_Z - 0.01), (0.096, RC_TOP - 0.002)]
    lathe(mb, wall, SEG, lambda i, j: Q(2, j, i), flip=True)
    o = mb.obj("cooker_body", M, f0)
    # front panel: a curved plate standing proud of the body on -y, the panel quadrant drawn on it
    mb = MB(); NA, NZ = 10, 4; a0, a1 = math.radians(-90 - 34), math.radians(-90 + 34); z0, z1 = 0.05, 0.135
    P = [[(0.1335 * math.cos(a0 + (a1 - a0) * j / NA), 0.1335 * math.sin(a0 + (a1 - a0) * j / NA), z0 + (z1 - z0) * i / NZ) for j in range(NA + 1)] for i in range(NZ + 1)]
    mb.grid(P, lambda i, j: Q(3, 1 - j / NA, i / NZ, inset=False), flip=True)
    mb.obj("cooker_panel", M, f0)
    # cooked rice filling the pot, a little domed
    mb = MB(); RR = RC_POT_R + 0.001; NR = 5
    P = [[(RR * (1 - i / NR) * math.cos(k / SEG * 6.283), RR * (1 - i / NR) * math.sin(k / SEG * 6.283), RC_RICE_Z + 0.008 * (1 - (1 - i / NR) ** 2)) for k in range(SEG)] for i in range(NR + 1)]
    mb.grid(P, lambda i, j: (0.5 + 0.5 * (1 - i / NR) * math.cos(j / SEG * 6.283) * 1.6, 0.5 + 0.5 * (1 - i / NR) * math.sin(j / SEG * 6.283) * 1.6), closed=True, flip=True)
    mb.obj("cooker_rice", MR, f0)
    # the lid, hinged open at the back: a cream dome with a steel inner plate, a dark steam vent and a front latch
    mb = MB(); LR = 0.128
    dome = [(LR, 0.0), (LR - 0.001, 0.012), (0.112, 0.024), (0.07, 0.033), (0.0, 0.036)]
    lathe(mb, dome, SEG, lambda i, j: Q(0, j, i / 4))
    mb.ngon([(LR * math.cos(-k / SEG * 6.283), LR * math.sin(-k / SEG * 6.283), 0) for k in range(SEG)], [QD(2, 1, -k / SEG * 6.283) for k in range(SEG)])
    vent = [(0.014, 0.033), (0.014, 0.043), (0.01, 0.046), (0.0, 0.046)]
    lathe(mb, [(x, z) for x, z in vent], 12, lambda i, j: Q(1, j, i / 3))
    prism(mb, [(-0.02, -LR - 0.012), (0.02, -LR - 0.012), (0.02, -LR + 0.004), (-0.02, -LR + 0.004)], 0.004, 0.022, lambda x, y, top, j: Q(1, 0.5, 0.5), lambda s, i_: Q(1, s, i_))
    lid = mb.obj("cooker_lid", M, f0)
    # open: turn about the hinge on its back edge until it stands a little past upright
    hinge_l = Vector((0, LR, 0)); hinge_w = Vector((0, 0.118, RC_TOP + 0.004))
    lid.data.transform(Matrix.Translation(lid.location))   # vertices back to lid space (pivot at origin)
    lid.location = (0, 0, 0)
    lid.data.transform(Matrix.Translation(hinge_w) @ Matrix.Rotation(math.radians(-104), 4, "X") @ Matrix.Translation(-hinge_l))
    # hinge block
    mb = MB(); prism(mb, [(-0.03, 0.112), (0.03, 0.112), (0.03, 0.134), (-0.03, 0.134)], RC_TOP - 0.02, RC_TOP + 0.01, lambda x, y, top, j: Q(1, 0.5, 0.5), lambda s, i_: Q(1, s, i_))
    mb.obj("cooker_hinge", M, f0)
    export_food("ricecooker", [f0])
    print("RICECOOKER pot r", RC_POT_R, "rice z", RC_RICE_Z, "top", RC_TOP)
    return f0

def rice_bits():
    clear(); MR = material("rice", tex("rice"), rough=0.45); f0 = empty("Form0")
    # mound: flat-bottomed dome, radius 0.05, 0.025 high (the dishes scale it per scoop)
    mb = MB(); SEG, NR = 24, 6; R0, H0 = 0.05, 0.025
    rnd = random.Random(3); wob = [1 + rnd.uniform(-0.05, 0.05) for _ in range(SEG)]
    P = [[(R0 * math.sin((1 - i / NR) * math.pi / 2) * wob[k] * (1 if i < NR else 0) * math.cos(k / SEG * 6.283),
           R0 * math.sin((1 - i / NR) * math.pi / 2) * wob[k] * (1 if i < NR else 0) * math.sin(k / SEG * 6.283),
           H0 * math.cos((1 - i / NR) * math.pi / 2)) for k in range(SEG)] for i in range(NR + 1)]
    mb.grid(P, lambda i, j: (0.5 + 0.9 * (1 - i / NR) * math.cos(j / SEG * 6.283), 0.5 + 0.9 * (1 - i / NR) * math.sin(j / SEG * 6.283)), closed=True, flip=True)
    mb.ngon([(R0 * wob[k] * math.cos(-k / SEG * 6.283), R0 * wob[k] * math.sin(-k / SEG * 6.283), 0) for k in range(SEG)], [(0.5, 0.5)] * SEG)
    mb.obj("rice_mound", MR, f0)
    # clump: a lumpy blob 34 x 28 x 20 mm, flat-ish underneath (it sits in the spoon's bowl)
    bm = bmesh.new(); bmesh.ops.create_icosphere(bm, subdivisions=2, radius=1.0)
    uvl = bm.loops.layers.uv.verify(); r2 = random.Random(9)
    for v in bm.verts:
        d = v.co.normalized(); k = 1 + 0.12 * math.sin(3.1 * d.x + 1.3) * math.cos(2.7 * d.y) + r2.uniform(-0.05, 0.05)
        v.co = Vector((d.x * 0.017 * k, d.y * 0.014 * k, (d.z * 0.012 * k) if d.z > 0 else d.z * 0.006 * k))
    for f in bm.faces:
        for l in f.loops: l[uvl].uv = (0.5 + l.vert.co.x * 12, 0.5 + l.vert.co.y * 12)
        f.smooth = True
    me = bpy.data.meshes.new("rice_clump"); bm.to_mesh(me); bm.free()
    o = bpy.data.objects.new("rice_clump", me); bpy.context.scene.collection.objects.link(o); me.materials.append(MR); o.parent = f0
    o.location.x = 0.09
    place_on_ground([o])
    export_food("rice_bits", [f0])

def import_mesh(path):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    new = [x for x in bpy.data.objects if x not in before]
    ms = [x for x in new if x.type == "MESH"]
    for x in ms: x.data.transform(x.matrix_world); x.parent = None; x.matrix_world = Matrix.Identity(4)
    for x in new:
        if x.type != "MESH": bpy.data.objects.remove(x)
    if len(ms) > 1:
        with bpy.context.temp_override(active_object=ms[0], selected_editable_objects=ms, object=ms[0]): bpy.ops.object.join()
    o = ms[0]; o.data.materials.clear()
    return o

def rice_spoon():
    clear(); M = material("ricecooker", tex("ricecooker"), rough=0.35); f0 = empty("Form0")
    o = import_mesh(os.path.join(DL, "packs", "thebasemesh", "rice-spoon", "rice_spoon.fbx"))
    o.name = "spoon"; o.data.materials.append(M)
    vs = [v.co for v in o.data.vertices]
    lo = Vector([min(v[i] for v in vs) for i in range(3)]); hi = Vector([max(v[i] for v in vs) for i in range(3)])
    print("SPOON src bounds", tuple(lo), tuple(hi))
    # the bowl is the wide end (-y); turn it to +x, handle to -x, 0.2 m long overall
    k = 0.2 / (hi.y - lo.y)
    o.data.transform(Matrix.Rotation(math.radians(-90), 4, "Z"))   # long axis y -> x
    vs = [v.co for v in o.data.vertices]
    wide_x = max(vs, key=lambda v: abs(v.y)).x                       # the widest point is in the bowl
    if wide_x < 0: o.data.transform(Matrix.Rotation(math.pi, 4, "Z"))
    o.data.transform(Matrix.Scale(k, 4))
    vs = [v.co for v in o.data.vertices]
    lo = Vector([min(v[i] for v in vs) for i in range(3)]); hi = Vector([max(v[i] for v in vs) for i in range(3)])
    o.data.transform(Matrix.Translation(Vector((-(lo.x + hi.x) / 2, -(lo.y + hi.y) / 2, -lo.z))))
    vs = [v.co for v in o.data.vertices]
    lo = Vector([min(v[i] for v in vs) for i in range(3)]); hi = Vector([max(v[i] for v in vs) for i in range(3)])
    # the bowl: vertices in the outer 38% toward +x; its centre and its floor (lowest inner point)
    bowl = [v for v in vs if v.x > hi.x - 0.38 * (hi.x - lo.x)]
    bx = sum(v.x for v in bowl) / len(bowl)
    for p in o.data.polygons: p.use_smooth = True
    uvl = o.data.uv_layers.active or o.data.uv_layers.new()
    for l in o.data.loops: uvl.data[l.index].uv = Q(0, 0.45 + 0.1 * random.random(), 0.45 + 0.1 * random.random())
    o.parent = f0
    head = empty("Head", f0); head.location = (bx, 0, 0.006)
    print("SPOON size", tuple(round(x, 4) for x in (hi - lo)), "head", tuple(head.location), "tris", tris(o))
    export_food("ricecooker_spoon", [f0])

# ------------------------------------------------------------------------------------------------- #15 sauce bottles
def label_bottle(name, src, body_cell, cap_cell, bottom_cell, body_top, cap_from):
    """The Base Mesh bottle `src`: the label cell wraps the front half (+y, as make_cut_food.bottle) from the base up to
    body_top, the cell's top band covers the shoulder up to cap_from, the cap cell above; flat bottoms get bottom_cell"""
    clear(); M = material("pantry", tex("pantry"), rough=0.35); f0 = empty("Form0")
    o = import_mesh(os.path.join(DL, src)); o.name = name; o.data.materials.append(M)
    me = o.data; uvl = me.uv_layers.active or me.uv_layers.new()
    for p in me.polygons:
        c = p.center; ang_c = math.atan2(c.y, c.x)
        bottom = p.normal.z < -0.9 and c.z < 0.01
        for li in p.loop_indices:
            v = me.vertices[me.loops[li].vertex_index].co
            if bottom: uv = C(*bottom_cell, 0.5, 0.5); uvl.data[li].uv = uv; continue
            if c.z >= cap_from:
                ang = math.atan2(v.y, v.x)
                if ang - ang_c > math.pi: ang -= 2 * math.pi
                elif ang_c - ang > math.pi: ang += 2 * math.pi
                uvl.data[li].uv = C(*cap_cell, (ang % (2 * math.pi)) / (2 * math.pi), min(1, (v.z - cap_from) / 0.03)); continue
            vv = min(1.0, v.z / body_top) if c.z < body_top else 0.985
            if 0 <= ang_c <= math.pi:
                ang = math.atan2(v.y, v.x)
                if ang < -math.pi / 2: ang += 2 * math.pi
                uvl.data[li].uv = C(*body_cell, min(max(ang / math.pi, 0), 1), vv, inset=0.0)
            else:
                uvl.data[li].uv = C(*body_cell, 0.985, vv, inset=0.0)
    o.parent = f0
    print("BOTTLE", name, "tris", tris(o))
    export_food("pantry_" + name, [f0])

def bottles():
    label_bottle("chili_sauce", "packs/thebasemesh/sauce-bottle/sauce_bottle.fbx", (0, 0), (1, 0), (0, 3), 0.14, 0.145)
    label_bottle("bbq_sauce", "packs/thebasemesh/bottle-02/bottle_02.fbx", (2, 0), (3, 0), (1, 3), 0.145, 0.168)
    label_bottle("mayo", "packs/thebasemesh/glass-jar-01/glass_jar_01.fbx", (0, 1), (1, 1), (3, 3), 0.097, 0.0985)

# ------------------------------------------------------------------------------------------------- run
os.makedirs(RENDERS, exist_ok=True)
bread_slice(); render("bread_slice", sorted([x for x in bpy.data.objects if x.type == "EMPTY" and x.name.startswith("Form")], key=lambda x: x.name), tag="r9")
rice_cooker(); render("ricecooker", tag="r9")
rice_bits(); render("rice_bits", tag="r9")
rice_spoon(); render("ricecooker_spoon", tag="r9")
bottles()
clear(); x = 0.0
for n in ["chili_sauce", "bbq_sauce", "mayo"]:
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=os.path.join(FOOD, "pantry", "pantry_" + n + ".fbx"))
    new = [o for o in bpy.data.objects if o not in before]
    for o in new:
        if o.type == "MESH":
            for s in o.material_slots: s.material = material("pantry", tex("pantry"), rough=0.35)
    bpy.context.view_layer.update()
    ms = [o for o in new if o.type == "MESH"]
    lo = min((o.matrix_world @ Vector(b)).x for o in ms for b in o.bound_box); hi = max((o.matrix_world @ Vector(b)).x for o in ms for b in o.bound_box)
    for r_ in [o for o in new if o.parent is None]: r_.location.x += x - lo
    x += hi - lo + 0.03
render("bottles", tag="r9")
