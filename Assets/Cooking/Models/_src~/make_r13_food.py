# Round 9 cooking models (Cor's 12-03 VR notes #17 #18 #20 #24), built with make_cut_food.py's helpers (its code up to
# the foods section runs first: MB, prism, lathe, jitter_box, export_food, render).
#   blender -b --factory-startup --python make_r13_food.py -- <Unity Assets> <stage Assets> <renders dir>
# Textures (make_r13_textures.py, and the current ones) must already be in <stage Assets>/Cooking/Models/food.
# Writes, real metres, base on z = 0, the whole food's base centre at the origin (the same frame as the whole's FBX):
#   tomato/tomato_cut.fbx       P0..P3 four round slices across the fruit lying flat in a shingled row (#18: slices, not
#                               wedges), D0..D3 each slice diced
#   chicken/chicken_cut.fbx     P0..P4 five slices across the breast, fallen onto their cut faces in a row (#24),
#                               D0..D4 each slice diced
#   pantry/pantry_cupnoodles.fbx  Form0: "cup" (outer wall with the label, rolled rim, white inside wall and floor),
#                               "lid_closed", "lid_open" (peeled back, standing at the back), "noodles" and "broth"
#                               (ready ramen 2.5 cm under the rim) (#17), "noodles_dry" (the dry brick it starts as)
#                               and "water" (the poured water, at the broth level)
#   ramen/ramen_bowl.fbx        Form0: "noodles" (a low wavy mound, r 0.045) and "broth" (disc r 0.05), base z = 0, for
#                               any bowl (scaled to its inner radius in Unity) (#17)
#   ricecooker/ricecooker.fbx   the r9 cooker with its faces fixed (#20): the rice and the front panel faced inward (in
#                               Unity you saw through to the table and the buttons were on the inside), the panel drawn
#                               mirrored; plus a white inside of the lid dome and a steel pot floor
import bpy, bmesh, sys, os, math, random
from mathutils import Vector, Matrix

_src = os.path.join(sys.argv[sys.argv.index("--") + 1], "Cooking", "Models", "_src~", "make_cut_food.py")
_txt = open(_src, encoding="utf8").read()
exec(compile(_txt[:_txt.index("# =================================================================================================== foods")], _src, "exec"))
R = random.Random(1309)

def cut_mat(food, rough=0.5):
    return material("cut_" + food, os.path.join(FOOD, food, food + "_cut_albedo.png"), rough=rough)

def C4(cx, cy, u, v, inset=0.02):
    u = inset + (1 - 2 * inset) * min(max(u, 0), 1); v = inset + (1 - 2 * inset) * min(max(v, 0), 1)
    return ((cx + u) / 4, 1 - (cy + 1 - v) / 4)

def piece_set(n):
    return [empty("P%d" % k) for k in range(n)], [empty("D%d" % k) for k in range(n)]

def dice(parent, M, count, size, face_uv, seed, spread=0.018):
    """bits lying in one layer (no stacked ones: #21 spreads them flat, #19 lands them on the board)"""
    r = random.Random(seed)
    for c in range(count):
        mb = MB(); sz = size * r.uniform(0.85, 1.15)
        jitter_box(mb, (0, 0, sz * 0.4), (sz, sz * r.uniform(0.85, 1.1), sz * r.uniform(0.7, 0.9)), face_uv(c), seed=seed + c, jit=0.14)
        o = mb.obj("bit%d" % c, M, parent)
        a = c / max(1, count) * 6.283 + r.uniform(-0.4, 0.4); rr = spread * (0.45 + 0.55 * (c % 3) / 2)
        o.location = (math.cos(a) * rr, math.sin(a) * rr, o.location.z)
    return parent

def check_normals(o, centre=None, up=None):
    """fraction of faces whose normal points away from `centre` (outward) or along `up`"""
    me = o.data; n = len(me.polygons); good = 0
    for p in me.polygons:
        nw = (o.matrix_world.to_3x3() @ p.normal)
        if up is not None: good += nw.dot(Vector(up)) > 0
        else: good += nw.dot((o.matrix_world @ p.center) - Vector(centre)) > 0
    return good / max(1, n)

# =================================================================================================== #18 tomato rounds
def tomato_cut():
    clear(); M = cut_mat("tomato", 0.3)
    Rr, Hh = 0.032, 0.05
    P, D = piece_set(4)
    # four 9 mm rounds from the middle 80% of the fruit (the ends are left on the board, as people do)
    zs = [0.009, 0.019, 0.029, 0.039]
    for k, zc in enumerate(zs):
        th = math.acos(1 - 2 * (zc + 0.0045) / Hh); rk = Rr * math.sin(th) * 0.98
        out = outline_ellipse(rk, rk, 28, wob=0.02, seed=40 + k, lobes=5, lobe_amp=0.025)
        ang = [math.atan2(y, x) for x, y in out]; rot = R.uniform(0, 6.28)
        mb = MB()
        prism(mb, out, 0, 0.008, lambda x, y, top, j: QD(1, 1.0, ang[j] + rot if top else -ang[j] + rot), lambda s, i_: Q(0, s, 0.4 + 0.2 * i_))
        o = mb.obj("round", M, P[k])
        # fallen in a shingled row along x, each leaning on the one before
        P[k].location = (-0.045 + k * 0.03, 0, 0); P[k].rotation_euler = (0, math.radians(-9 if k > 0 else 0), 0)
        D[k].location = (-0.045 + k * 0.03, 0, 0)
        dice(D[k], M, 5, 0.011, lambda c: (lambda fi, kk, cu: Q(0 if fi == 5 else 2, 0.2 + 0.6 * cu[0], 0.2 + 0.6 * cu[1])), 1800 + k * 10, 0.016)
    bpy.context.view_layer.update()
    for p in P: settle_group(p)
    export_food("tomato_cut", P + D); pieces_render("tomato_cut", P + D)

def settle_group(g):
    """the group's lowest point onto z = 0"""
    bpy.context.view_layer.update()
    kids = [o for o in g.children if o.type == "MESH"]
    zmin = min((o.matrix_world @ Vector(b)).z for o in kids for b in o.bound_box)
    g.location.z -= zmin

def pieces_render(name, groups, gap=0.03):
    bpy.context.view_layer.update()
    x = 0.0
    for g in groups:
        kids = [o for o in g.children]
        if not kids: continue
        lo = min((o.matrix_world @ Vector(b)).x for o in kids for b in o.bound_box); hi = max((o.matrix_world @ Vector(b)).x for o in kids for b in o.bound_box)
        g.location.x += x - lo; x += hi - lo + gap
        if g.name.startswith("D"): g.location.y -= 0.12
    render(name, tag="r13")

# =================================================================================================== #24 chicken slices
def chicken_cut():
    clear(); M = cut_mat("chicken", 0.35)
    L, W, T = 0.075, 0.042, 0.03            # the whole breast (make_cut_food.chicken): x -L..L, y +-W, z 0..~1.25T
    n = 5; P, D = piece_set(n)
    for k in range(n):
        xc = -L * 0.82 + (k + 0.5) / n * L * 1.64     # this slice's place along the breast
        s = math.sqrt(max(0.12, 1 - (xc / L) ** 2))
        w = W * s * (1 - 0.45 * max(0, xc / L)); t = T * 1.2 * s ** 0.7
        # the cross-section (a flat-bottomed dome), lying on its cut face: across = y, its height = x here
        NO = 22; out = []
        for i in range(NO):
            a = i / NO * 2 * math.pi
            x_ = math.sin(a) * t * 0.5; y_ = math.cos(a) * w
            if x_ < -t * 0.32: x_ = -t * 0.32 + (x_ + t * 0.32) * 0.25
            out.append((x_ * (1 + 0.04 * math.sin(3 * a + k)), y_))
        out.reverse()   # counter-clockwise, as prism wants
        ang = [math.atan2(y, x) for x, y in out]
        mb = MB(); th_ = R.uniform(0.012, 0.015)
        prism(mb, out, 0, th_, lambda x, y, top, j: Q(1, 0.5 + x / (2.2 * t), 0.5 + y / (2.2 * w)), lambda s_, i_: Q(0, s_, 0.4 + 0.2 * i_))
        o = mb.obj("slice", M, P[k])
        P[k].location = (-0.06 + k * 0.03, R.uniform(-0.004, 0.004), 0)
        P[k].rotation_euler = (math.radians(R.uniform(-4, 4)), math.radians(-12 if k > 0 else 0), math.radians(R.uniform(-8, 8)))
        D[k].location = (P[k].location.x, 0, 0)
        dice(D[k], M, 4, 0.014, lambda c: (lambda fi, kk, cu: Q(0 if fi == 5 else 1, 0.2 + 0.6 * cu[0], 0.2 + 0.6 * cu[1])), 1900 + k * 10, 0.016)
    for p in P: settle_group(p)
    export_food("chicken_cut", P + D); pieces_render("chicken_cut", P + D)

# =================================================================================================== #17 cup noodles
CUP_H, CUP_R0, CUP_R1 = 0.092, 0.033, 0.045
def cup_r(z): return CUP_R0 + (CUP_R1 - CUP_R0) * max(0.0, z - 0.004) / (CUP_H - 0.004)

def cup_noodles():
    clear(); MP = material("pantry", os.path.join(FOOD, "pantry", "pantry_albedo.png"), rough=0.35)
    MR = material("ramen", os.path.join(FOOD, "ramen", "ramen_albedo.png"), rough=0.25)
    f0 = empty("Form0"); SEG = 40; Hc, r0, r1 = CUP_H, CUP_R0, CUP_R1
    prof = [(r0, 0.0), (r0 + 0.0005, 0.004)] + [(r0 + (r1 - r0) * t, 0.004 + (Hc - 0.004) * t) for t in (0.25, 0.5, 0.75, 1.0)]
    mb = MB(); half = SEG // 2
    for h in range(2):
        G = [[(r * math.cos(math.pi * (h + j / half) - math.pi), r * math.sin(math.pi * (h + j / half) - math.pi), z) for j in range(half + 1)] for r, z in prof]
        mb.grid(G, lambda i, j: C4(2, 1, j / half, prof[i][1] / Hc, 0.0), smooth=True)
    rim = [(r1, Hc), (r1 + 0.0025, Hc + 0.0005), (r1 + 0.003, Hc + 0.002), (r1 + 0.0015, Hc + 0.0035), (r1 - 0.0005, Hc + 0.003)]
    lathe(mb, rim, SEG, lambda i, j: C4(3, 1, 0.5 + 0.47 * math.cos(j * 6.283), 0.5 + 0.47 * math.sin(j * 6.283), 0.0))
    # the inside: white paper wall (faces inward) down to a white floor 4 mm up
    inner = [(r0 - 0.0008, 0.004), (r1 - 0.0012, Hc + 0.0025)]
    lathe(mb, inner, SEG, lambda i, j: C4(3, 3, j, i), flip=True)
    mb.ngon([((r0 - 0.0008) * math.cos(k / SEG * 6.283), (r0 - 0.0008) * math.sin(k / SEG * 6.283), 0.004) for k in range(SEG)], [C4(3, 3, 0.5, 0.5)] * SEG)
    mb.ngon([(r0 * math.cos(-k / SEG * 6.283), r0 * math.sin(-k / SEG * 6.283), 0) for k in range(SEG)], [C4(3, 3, 0.5, 0.5)] * SEG)
    cup = mb.obj("cup", MP, f0)
    def lid_mesh(name):
        mb = MB()
        lid = [(r1 * math.cos(k / SEG * 6.283), r1 * math.sin(k / SEG * 6.283), Hc + 0.0032) for k in range(SEG)]
        mb.ngon(lid, [C4(3, 1, 0.5 + 0.47 * math.cos(k / SEG * 6.283), 0.5 + 0.47 * math.sin(k / SEG * 6.283), 0.0) for k in range(SEG)])
        mb.ngon([(x, y, z - 0.0004) for x, y, z in reversed(lid)], [C4(3, 3, 0.5, 0.5)] * SEG)    # the foil underside
        tab = [(-0.008, r1 - 0.002, Hc + 0.0034), (0.008, r1 - 0.002, Hc + 0.0034), (0.006, r1 + 0.012, Hc + 0.0034), (-0.006, r1 + 0.012, Hc + 0.0034)]
        mb.ngon(tab, [C4(3, 1, 0.45, 0.06), C4(3, 1, 0.55, 0.06), C4(3, 1, 0.55, 0.02), C4(3, 1, 0.45, 0.02)])
        mb.ngon(list(reversed(tab)), [C4(3, 1, 0.45, 0.02), C4(3, 1, 0.55, 0.02), C4(3, 1, 0.55, 0.06), C4(3, 1, 0.45, 0.06)])
        return mb.obj(name, MP, f0)
    lid_mesh("lid_closed")
    lo = lid_mesh("lid_open")
    # peeled back: hinged on the back edge (-y, opposite the tab), a little past upright, curling a touch
    hinge = Vector((0, -r1, Hc + 0.0032))
    lo.data.transform(Matrix.Translation(lo.location)); lo.location = (0, 0, 0)
    lo.data.transform(Matrix.Translation(hinge) @ Matrix.Rotation(math.radians(112), 4, "X") @ Matrix.Translation(-hinge))
    for v in lo.data.vertices:
        d = (v.co - hinge).length; v.co.y -= 0.06 * d * d     # the peeled paper curls back
    c = sum((Vector(b) for b in lo.bound_box), Vector()) / 8; lo.data.transform(Matrix.Translation(-c)); lo.location = c
    # ready ramen: the noodle tangle 2.5-3 cm under the rim, the broth just over most of it (strands break through)
    zN, zB = Hc - 0.032, Hc - 0.027
    mb = MB(); NR = 6
    P = []
    for i in range(NR + 1):
        rr_ = cup_r(zN) * 0.985 * (1 - i / NR)
        P.append([(rr_ * math.cos(k / SEG * 6.283), rr_ * math.sin(k / SEG * 6.283),
                   zN + 0.006 * (1 - (rr_ / cup_r(zN)) ** 2) + 0.0035 * math.sin(k * 1.7 + i * 2.3) * math.sin(i / NR * 3.1)) for k in range(SEG)])
    mb.grid(P, lambda i, j: Q(0, 0.5 + 0.48 * (1 - i / NR) * math.cos(j / SEG * 6.283), 0.5 + 0.48 * (1 - i / NR) * math.sin(j / SEG * 6.283), inset=False), closed=True)
    nood = mb.obj("noodles", MR, f0)
    mb = MB(); rb = cup_r(zB) * 0.99
    mb.ngon([(rb * math.cos(k / SEG * 6.283), rb * math.sin(k / SEG * 6.283), zB) for k in range(SEG)], [Q(1, 0.5 + 0.48 * math.cos(k / SEG * 6.283), 0.5 + 0.48 * math.sin(k / SEG * 6.283), inset=False) for k in range(SEG)])
    broth = mb.obj("broth", MR, f0)
    # ramen round 2 (Cor 12-03: it needs boiling water): the dry noodle brick the cup starts with, sitting low in the cup
    # (a wavy-topped puck of strands), and the water poured in, a plain disc at the broth level ("water" material)
    z0d, z1d = 0.03, 0.058; rd = cup_r(z0d) * 0.97
    mb = MB(); NR = 5
    side = [[(cup_r(z) * 0.97 * math.cos(k / SEG * 6.283), cup_r(z) * 0.97 * math.sin(k / SEG * 6.283), z) for k in range(SEG)] for z in (z0d, z1d)]
    mb.grid(side, lambda i, j: Q(0, j / SEG, 0.3 + 0.4 * i), closed=True)
    Pt = []
    for i in range(NR + 1):
        rr_ = cup_r(z1d) * 0.97 * (1 - i / NR)
        Pt.append([(rr_ * math.cos(k / SEG * 6.283), rr_ * math.sin(k / SEG * 6.283), z1d + 0.002 * math.sin(k * 2.3 + i * 1.7) * (i > 0)) for k in range(SEG)])
    mb.grid(Pt, lambda i, j: Q(0, 0.5 + 0.45 * (1 - i / NR) * math.cos(j / SEG * 6.283), 0.5 + 0.45 * (1 - i / NR) * math.sin(j / SEG * 6.283), inset=False), closed=True)
    dry = mb.obj("noodles_dry", MR, f0)
    MW = material("water", os.path.join(FOOD, "ramen", "ramen_albedo.png"), rough=0.05)
    mb = MB()
    mb.ngon([(rb * math.cos(k / SEG * 6.283), rb * math.sin(k / SEG * 6.283), zB) for k in range(SEG)], [Q(3, 0.5, 0.5)] * SEG)
    water = mb.obj("water", MW, f0)
    bpy.context.view_layer.update()
    print("CUP dry top up", round(check_normals(dry, up=(0, 0, 1)), 3), "water up", round(check_normals(water, up=(0, 0, 1)), 3))
    bpy.context.view_layer.update()
    print("CUP normals: rice-style up noodles", round(check_normals(nood, up=(0, 0, 1)), 3), "broth", round(check_normals(broth, up=(0, 0, 1)), 3),
          "| broth z", round(zB, 4), "r", round(rb, 4), "noodles z", round(zN, 4))
    export_food("pantry_cupnoodles", [f0]); render("cupnoodles_open", tag="r13")

def ramen_bowl():
    clear(); MR = material("ramen", os.path.join(FOOD, "ramen", "ramen_albedo.png"), rough=0.25)
    f0 = empty("Form0"); SEG = 36; NR = 6; R0 = 0.05
    mb = MB(); P = []
    for i in range(NR + 1):
        rr_ = 0.045 * (1 - i / NR)
        P.append([(rr_ * math.cos(k / SEG * 6.283), rr_ * math.sin(k / SEG * 6.283),
                   0.009 * (1 - (rr_ / 0.045) ** 2) + 0.003 * math.sin(k * 1.9 + i * 2.1) * math.sin(i / NR * 3.1)) for k in range(SEG)])
    mb.grid(P, lambda i, j: Q(0, 0.5 + 0.48 * (1 - i / NR) * math.cos(j / SEG * 6.283), 0.5 + 0.48 * (1 - i / NR) * math.sin(j / SEG * 6.283), inset=False), closed=True)
    mb.obj("noodles", MR, f0)
    mb = MB()
    mb.ngon([(R0 * math.cos(k / SEG * 6.283), R0 * math.sin(k / SEG * 6.283), 0.005) for k in range(SEG)], [Q(2, 0.5 + 0.48 * math.cos(k / SEG * 6.283), 0.5 + 0.48 * math.sin(k / SEG * 6.283), inset=False) for k in range(SEG)])
    mb.obj("broth", MR, f0)
    export_food("ramen_bowl", [f0]); render("ramen_bowl", tag="r13")

# =================================================================================================== #20 rice cooker
RC_POT_R, RC_RICE_Z, RC_TOP = 0.094, 0.152, 0.2

def rice_cooker():
    clear(); M = material("ricecooker", os.path.join(FOOD, "ricecooker", "ricecooker_albedo.png"), rough=0.35)
    MR = material("rice", os.path.join(FOOD, "rice", "rice_albedo.png"), rough=0.45)
    f0 = empty("Form0"); SEG = 40
    body = [(0.112, 0.0), (0.12, 0.004), (0.124, 0.012)]
    mb = MB(); lathe(mb, body, SEG, lambda i, j: Q(1, j, i / 2)); mb.ngon([(0.112 * math.cos(-k / SEG * 6.283), 0.112 * math.sin(-k / SEG * 6.283), 0) for k in range(SEG)], [Q(1, 0.5, 0.5)] * SEG)
    shell = [(0.124, 0.012), (0.13, 0.04), (0.132, 0.1), (0.13, 0.16), (0.124, 0.188), (0.114, 0.198), (0.104, RC_TOP)]
    lathe(mb, shell, SEG, lambda i, j: Q(0, j, i / (len(shell) - 1)))
    rim = [(0.104, RC_TOP), (0.099, RC_TOP + 0.002), (0.096, RC_TOP - 0.002)]
    lathe(mb, rim, SEG, lambda i, j: Q(1, j, i / 2))
    wall = [(RC_POT_R, RC_RICE_Z - 0.01), (0.096, RC_TOP - 0.002)]
    lathe(mb, wall, SEG, lambda i, j: Q(2, j, i), flip=True)
    # steel floor under the rice (seen only if the rice is ever hidden)
    mb.ngon([(RC_POT_R * math.cos(k / SEG * 6.283), RC_POT_R * math.sin(k / SEG * 6.283), RC_RICE_Z - 0.01) for k in range(SEG)], [Q(2, 0.5, 0.5)] * SEG)
    o = mb.obj("cooker_body", M, f0)
    # front panel on -y, facing out (was facing in), the drawing the right way round
    mb = MB(); NA, NZ = 10, 4; a0, a1 = math.radians(-90 - 34), math.radians(-90 + 34); z0, z1 = 0.05, 0.135
    P = [[(0.1335 * math.cos(a0 + (a1 - a0) * j / NA), 0.1335 * math.sin(a0 + (a1 - a0) * j / NA), z0 + (z1 - z0) * i / NZ) for j in range(NA + 1)] for i in range(NZ + 1)]
    mb.grid(P, lambda i, j: Q(3, j / NA, i / NZ, inset=False))
    panel = mb.obj("cooker_panel", M, f0)
    # cooked rice, domed, facing up (was facing down: you saw the table through the cooker)
    mb = MB(); RR = RC_POT_R + 0.001; NR = 5
    P = [[(RR * (1 - i / NR) * math.cos(k / SEG * 6.283), RR * (1 - i / NR) * math.sin(k / SEG * 6.283), RC_RICE_Z + 0.008 * (1 - (1 - i / NR) ** 2)) for k in range(SEG)] for i in range(NR + 1)]
    mb.grid(P, lambda i, j: (0.5 + 0.5 * (1 - i / NR) * math.cos(j / SEG * 6.283) * 1.6, 0.5 + 0.5 * (1 - i / NR) * math.sin(j / SEG * 6.283) * 1.6), closed=True)
    rice = mb.obj("cooker_rice", MR, f0)
    # the lid, hinged open at the back: cream dome outside, steel plate under it, a white inner dome, vent and latch
    mb = MB(); LR = 0.128
    dome = [(LR, 0.0), (LR - 0.001, 0.012), (0.112, 0.024), (0.07, 0.033), (0.0, 0.036)]
    lathe(mb, dome, SEG, lambda i, j: Q(0, j, i / 4))
    mb.ngon([(LR * math.cos(-k / SEG * 6.283), LR * math.sin(-k / SEG * 6.283), 0) for k in range(SEG)], [QD(2, 1, -k / SEG * 6.283) for k in range(SEG)])
    vent = [(0.014, 0.033), (0.014, 0.043), (0.01, 0.046), (0.0, 0.046)]
    lathe(mb, vent, 12, lambda i, j: Q(1, j, i / 3))
    prism(mb, [(-0.02, -LR - 0.012), (0.02, -LR - 0.012), (0.02, -LR + 0.004), (-0.02, -LR + 0.004)], 0.004, 0.022, lambda x, y, top, j: Q(1, 0.5, 0.5), lambda s, i_: Q(1, s, i_))
    lid = mb.obj("cooker_lid", M, f0)
    hinge_l = Vector((0, LR, 0)); hinge_w = Vector((0, 0.118, RC_TOP + 0.004))
    lid.data.transform(Matrix.Translation(lid.location)); lid.location = (0, 0, 0)
    lid.data.transform(Matrix.Translation(hinge_w) @ Matrix.Rotation(math.radians(-104), 4, "X") @ Matrix.Translation(-hinge_l))
    c = sum((Vector(b) for b in lid.bound_box), Vector()) / 8; lid.data.transform(Matrix.Translation(-c)); lid.location = c
    mb = MB(); prism(mb, [(-0.03, 0.112), (0.03, 0.112), (0.03, 0.134), (-0.03, 0.134)], RC_TOP - 0.02, RC_TOP + 0.01, lambda x, y, top, j: Q(1, 0.5, 0.5), lambda s, i_: Q(1, s, i_))
    mb.obj("cooker_hinge", M, f0)
    bpy.context.view_layer.update()
    print("RICECOOKER normals: rice up", round(check_normals(rice, up=(0, 0, 1)), 3), "panel out", round(check_normals(panel, up=(0, -1, 0)), 3),
          "body out", round(check_normals(o, centre=(0, 0, 0.1)), 3))
    export_food("ricecooker", [f0])
    # a render with backface culling on (as Unity draws it), from the front and above
    for m in bpy.data.materials: m.use_backface_culling = True
    render("ricecooker_culled", tag="r13")

os.makedirs(RENDERS, exist_ok=True)
for fn in (tomato_cut, chicken_cut, cup_noodles, ramen_bowl, rice_cooker):
    fn()
import json
json.dump(MANIFEST, open(os.path.join(RENDERS, "manifest_r13.json"), "w"), indent=1)
