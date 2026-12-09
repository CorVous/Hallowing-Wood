# Prepares the campfire/tent kit models from the CC0 mirror downloads: joins, decimates, orients each into the
# pickup frame CampfireSetup/TentSetup use, sets pivots, and exports one FBX per item plus a JSON report
# (bounds and key points in Unity coordinates).
# Usage: blender -b --factory-startup --python prep_kit.py -- <dl dir> <out dir>
# Axis: FBX export forward -Z, up Y, Unity bakeAxisConversion -> Blender (x, y, z) shows in Unity as (-x, z, -y).
import bpy, bmesh, sys, os, json, math
from mathutils import Matrix, Vector

argv = sys.argv[sys.argv.index("--") + 1:]
DL, OUT = argv[0], argv[1]
os.makedirs(OUT, exist_ok=True)
PH = os.path.join(DL, "polyhaven", "models")
QS = os.path.join(DL, "packs", "quaternius-lowpoly-survival-pack", "Survival Pack - Sept 2020", "FBX")
BM = os.path.join(DL, "packs", "thebasemesh")
report = {}

def U(v): return [round(-v.x, 4), round(v.z, 4), round(-v.y, 4)]       # Blender point -> Unity point
def B(u): return Vector((-u[0], -u[2], u[1]))                            # Unity point -> Blender point
def tris(o): return sum(len(p.vertices) - 2 for p in o.data.polygons)

def clear():
    for o in list(bpy.data.objects): bpy.data.objects.remove(o)
    for m in list(bpy.data.meshes): bpy.data.meshes.remove(m)

def load(path):
    clear()
    if path.endswith(".fbx"): bpy.ops.import_scene.fbx(filepath=path)
    else: bpy.ops.import_scene.gltf(filepath=path)
    ms = [o for o in bpy.data.objects if o.type == "MESH"]
    for o in ms:   # bake world transforms into the meshes
        o.data = o.data.copy(); o.data.transform(o.matrix_world); o.parent = None; o.matrix_world = Matrix.Identity(4)
    for o in [o for o in bpy.data.objects if o.type != "MESH"]: bpy.data.objects.remove(o)
    return ms

def join(objs, name):
    root = objs[0]
    if len(objs) > 1:
        with bpy.context.temp_override(active_object=root, selected_editable_objects=objs, object=root):
            bpy.ops.object.join()
    root.name = name; root.data.name = name
    return root

def decimate(o, target):
    n = tris(o)
    if n <= target: return
    m = o.modifiers.new("dec", "DECIMATE"); m.ratio = target / n; m.use_collapse_triangulate = True
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg)); o.modifiers.clear(); o.data = me

def xf(objs, mat):
    for o in objs: o.data.transform(mat)

def verts(objs): return [v.co.copy() for o in objs for v in o.data.vertices]

def bounds(objs):
    vs = verts(objs)
    return Vector([min(v[i] for v in vs) for i in range(3)]), Vector([max(v[i] for v in vs) for i in range(3)])

def unity_bounds(objs):
    us = [U(v) for v in verts(objs)]
    mn = [min(u[i] for u in us) for i in range(3)]; mx = [max(u[i] for u in us) for i in range(3)]
    return [round(x, 4) for x in mn], [round(x, 4) for x in mx]

def export(objs, name, **points):
    for o in objs: o.data.name = o.name          # Unity names the mesh assets after these
    for o in bpy.data.objects: o.select_set(o in objs)
    path = os.path.join(OUT, name + ".fbx")
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
                             mesh_smooth_type="FACE", add_leaf_bones=False, bake_anim=False, path_mode="STRIP", object_types={"MESH"}, bake_space_transform=True)
    mn, mx = unity_bounds(objs)
    rep = {"tris": sum(tris(o) for o in objs), "min": mn, "max": mx,
           "objects": {o.name: {"tris": tris(o), "materials": [s.material.name if s.material else "" for s in o.material_slots],
                                "colors": [list(s.material.diffuse_color)[:3] if s.material else None for s in o.material_slots]} for o in objs}}
    for k, v in points.items(): rep[k] = U(v) if isinstance(v, Vector) else v
    report[name] = rep
    print("ITEM", name, json.dumps(rep))

S = lambda s: Matrix.Scale(s, 4)
T = lambda v: Matrix.Translation(Vector(v))
R = lambda deg, ax: Matrix.Rotation(math.radians(deg), 4, ax)

# ================= retextured low-poly shapes: fresh UVs at real-world texel density, named materials =============
def material(name):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name); return m

def smart_uv(o, tile):
    bpy.ops.object.select_all(action="DESELECT"); o.select_set(True); bpy.context.view_layer.objects.active = o
    bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(60), island_margin=0.02)
    bpy.ops.object.mode_set(mode="OBJECT")
    me = o.data; uv = me.uv_layers.active.data
    a3 = sum(p.area for p in me.polygons)
    a2 = 0.0
    for p in me.polygons:
        pts = [uv[li].uv for li in p.loop_indices]
        a2 += abs(sum(pts[i].x * pts[i - 1].y - pts[i - 1].x * pts[i].y for i in range(len(pts)))) / 2
    k = math.sqrt(a3 / max(a2, 1e-9)) / tile
    for l in uv: l.uv = l.uv * k

def set_mats(o, names, face_mat):
    o.data.materials.clear()
    for n in names: o.data.materials.append(material(n))
    for p in o.data.polygons: p.material_index = face_mat(p)

def fit(o, size, center=True):
    mn, mx = bounds([o]); d = mx - mn
    xf([o], Matrix.Diagonal((size[0] / d.x, size[1] / d.y, size[2] / d.z, 1)) @ T(-(mn + mx) / 2))


# ---- shovel: length along Unity +Z, blade at +Z with its centre at (0,0,0.54), blade face up -------------------
o = join(load(os.path.join(PH, "rusted_spade_01", "rusted_spade_01_2k.gltf")), "kit_shovel")
mn, mx = bounds([o])
vs = verts([o])
def width(z0, z1): w = [v.x for v in vs if z0 <= v.z <= z1]; return (max(w) - min(w)) if w else 0
bladeTop = width(mx.z - 0.1, mx.z) > width(mn.z, mn.z + 0.1)
xf([o], R(90 if bladeTop else -90, "X"))          # blade end -> Blender -Y (Unity +Z); thin axis -> Blender Z
mn, mx = bounds([o])
bv = [v for v in verts([o]) if v.y < mn.y + 0.28]  # the blade: last 28 cm
bc = Vector([sum(v[i] for v in bv) / len(bv) for i in range(3)])
xf([o], T(B([0, 0, 0.54]) - bc))
decimate(o, 2500)
export([o], "kit_shovel", blade=B([0, 0, 0.54]))

# ---- bucket: base at 0, rim height reported ---------------------------------------------------------------
ms = load(os.path.join(PH, "wooden_bucket_01", "wooden_bucket_01_2k.gltf"))
body = [m for m in ms if not m.name.endswith("handle")][0]
mn, mx = bounds([body]); rim = mx.z
def rad(z0, z1): r = [math.hypot(v.x, v.y) for v in verts([body]) if z0 <= v.z <= z1]; return max(r)
r_low, r_rim = rad(0.03, 0.06), rad(rim - 0.03, rim)
o = join(ms, "kit_bucket"); decimate(o, 2600)
export([o], "kit_bucket", rim_height=round(rim, 4), radius_low=round(r_low, 4), radius_rim=round(r_rim, 4))

# ---- lantern: pivot at the top of the handle ring (the hook), scaled to 27 cm -----------------------------------
o = join(load(os.path.join(PH, "wooden_lantern_01", "wooden_lantern_01_2k.gltf")), "kit_lantern")
mn, mx = bounds([o]); s = 0.27 / (mx.z - mn.z)
xf([o], S(s) @ T((0, 0, -mx.z)))
decimate(o, 3000)
gmn, gmx = mn, mx
export([o], "kit_lantern", light=Vector((0, 0, -(mx.z - 0.19) * s)), scale=round(s, 4))

# ---- lighter: bottom at 0, tip just above the chimney -------------------------------------------------------
ms = load(os.path.join(PH, "vintage_lighter", "vintage_lighter_2k.gltf"))
fl = [m for m in ms if m.name.endswith("flintstone")][0]; hm = [m for m in ms if m.name.endswith("hammer")][0]
fmn, fmx = bounds([fl]); hmn, hmx = bounds([hm])
cx = (fmn.x + hmx.x) / 2
o = join(ms, "kit_lighter")
mn, mx = bounds([o])
top = max(v.z for v in verts([o]) if abs(v.x - cx) < 0.006 and abs(v.y) < 0.006)
xf([o], T((-cx, 0, -mn.z)))
decimate(o, 2000)
export([o], "kit_lighter", tip=Vector((0, 0, top - mn.z + 0.012)))

# ---- matchbox: long axis Unity X, thin axis up, 10 cm long ------------------------------------------------------
o = join(load(os.path.join(QS, "Matchbox.fbx")), "kit_matchbox")
mn, mx = bounds([o]); c = (mn + mx) / 2
P = Matrix(((0, 0, 1, 0), (1, 0, 0, 0), (0, 1, 0, 0), (0, 0, 0, 1)))   # new x = old z (long), new y = old x, new z = old y (thin)
xf([o], P @ S(0.1 / (mx.z - mn.z)) @ T(-c))
export([o], "kit_matchbox")

# ---- match: 8 cm, head toward Unity +Z, head split into its own object ---------------------------------------
ms = load(os.path.join(QS, "Match.fbx")); o = ms[0]
mn, mx = bounds([o]); s = 0.08 / (mx.z - mn.z)
xf([o], R(90, "X") @ S(s) @ T(-(mn + mx) / 2))   # +z -> -y (Unity +Z)
bpy.context.view_layer.objects.active = o; o.select_set(True)
bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.separate(type="MATERIAL"); bpy.ops.object.mode_set(mode="OBJECT")
parts = [x for x in bpy.data.objects if x.type == "MESH"]
usedMat = lambda x: x.material_slots[x.data.polygons[0].material_index].material.name
head = [x for x in parts if usedMat(x).startswith("Red")][0]; stick = [x for x in parts if x is not head][0]
for x in parts:   # each part keeps only its own material slot
    with bpy.context.temp_override(object=x, active_object=x):
        bpy.ops.object.material_slot_remove_unused()
hmn, hmx = bounds([head]); hc = (hmn + hmx) / 2
head.name = "head"; stick.name = "stick"
xf([head], T(-hc)); head.location = hc        # head pivot at its centre (FireMatch tints it, the flame sits at it)
export([stick, head], "kit_match", head=hc)

# ---- tent stake: 30 cm, centred --------------------------------------------------------------------------------
o = join(load(os.path.join(BM, "tent-peg-01", "tent_peg_01.glb")), "kit_stake")
mn, mx = bounds([o]); s = 0.30 / (mx.z - mn.z)
xf([o], S(s) @ T(-(mn + mx) / 2))
set_mats(o, ["steel"], lambda p: 0); smart_uv(o, 0.15)
export([o], "kit_stake")

# ---- mallet: handle along Unity Y, head centre at (0, 0.17, 0) ---------------------------------------------------
o = join(load(os.path.join(BM, "wooden-mallet", "wooden_mallet.glb")), "kit_mallet")
vs = verts([o]); mn, mx = bounds([o])
wide = lambda z0, z1: max([abs(v.x) for v in vs if z0 <= v.z <= z1] or [0])
headTop = wide(mx.z - 0.03, mx.z) > wide(mn.z, mn.z + 0.03)
if not headTop: xf([o], R(180, "X")); mn, mx = bounds([o])
hv = [v.co for v in o.data.vertices if abs(v.co.x) > 0.04]      # head verts stick out past the handle
hz = sum(v.z for v in hv) / len(hv)
xf([o], T((-(mn.x + mx.x) / 2, -(mn.y + mx.y) / 2, 0.17 - hz)))
set_mats(o, ["wood"], lambda p: 0); smart_uv(o, 0.3)
export([o], "kit_mallet", head=B([0, 0.17, 0]))

# ---- flint: lying flat, ~10 cm long ---------------------------------------------------------------------------
o = join(load(os.path.join(BM, "flint-tool", "flint_tool.glb")), "kit_flint")
mn, mx = bounds([o])
xf([o], R(90, "Y") @ S(0.6) @ T(-(mn + mx) / 2))
mn, mx = bounds([o])
if (mx.y - mn.y) < (mx.z - mn.z): xf([o], R(90, "X"))           # keep the thin side facing up
set_mats(o, ["flint"], lambda p: 0); smart_uv(o, 0.12)
export([o], "kit_flint")

# ---- rocks: the fire pit's stones as separate pieces, pivot at each stone's centre ------------------------------
o = join(load(os.path.join(PH, "stone_fire_pit", "stone_fire_pit_2k.gltf")), "pit")
bpy.context.view_layer.objects.active = o; o.select_set(True)
bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.separate(type="LOOSE"); bpy.ops.object.mode_set(mode="OBJECT")
stones = [x for x in bpy.data.objects if x.type == "MESH"]
info = []
for x in stones:
    mn, mx = bounds([x]); d = mx - mn
    info.append((x, tris(x), d))
print("STONES", len(stones), sorted([(t, round(d.x, 2), round(d.y, 2), round(d.z, 2)) for _, t, d in info], reverse=True)[:30])
big = [i for i in info if 0.15 < max(i[2].x, i[2].y) < 0.6 and i[1] >= 60]
big.sort(key=lambda i: -i[1])
pick = big[:8]
for x in stones:
    if x not in [p[0] for p in pick]: bpy.data.objects.remove(x)
rk = []
for n, (x, t, d) in enumerate(pick):
    mn, mx = bounds([x]); c = (mn + mx) / 2
    xf([x], S(0.7) @ T(-c)); x.name = "rock_%d" % n; x.location = Vector((0.4 * n, 0, 0))
    rk.append(x)
export(rk, "kit_rocks", sizes=[[round(0.7 * v, 3) for v in (p[2].x, p[2].z, p[2].y)] for p in pick])

# ---- water barrel: lid off, base at 0 ----------------------------------------------------------------------
ms = load(os.path.join(PH, "wine_barrel_01", "wine_barrel_01_2k.gltf"))
for m in [m for m in ms if m.name.endswith("_Lid")]: bpy.data.objects.remove(m)
ms = [m for m in bpy.data.objects if m.type == "MESH"]
o = join(ms, "kit_barrel"); decimate(o, 3200)
mn, mx = bounds([o])
xf([o], T((-(mn.x + mx.x) / 2, -(mn.y + mx.y) / 2, -mn.z)))
export([o], "kit_barrel", top=round(mx.z - mn.z, 4), radius=round((mx.x - mn.x) / 2, 4))

json.dump(report, open(os.path.join(OUT, "kit_report.json"), "w"), indent=1)
print("DONE", len(report))

# ---- steel striker: KayKit file, 15 cm, along Unity Z with the steel end at +Z -------------------------------------
o = join(load(os.path.join(DL, "packs", "rpg-tools-bits", "KayKit_RPGToolsBits_1.0_FREE", "Assets", "gltf", "file.gltf")), "kit_striker")
mn, mx = bounds([o]); s = 0.15 / (mx.z - mn.z)
xf([o], R(90, "X") @ S(s) @ T(-(mn + mx) / 2))
mn, mx = bounds([o])
export([o], "kit_striker", tip=B([0, 0, 0.075 - 0.012]))
json.dump(report, open(os.path.join(OUT, "kit_report.json"), "w"), indent=1)

# striker: KayKit file; its palette UVs tell the steel from the wooden handle
o = bpy.data.objects.get("kit_striker")
img = bpy.data.images.load(os.path.join(DL, "packs", "rpg-tools-bits", "KayKit_RPGToolsBits_1.0_FREE", "Assets", "gltf", "tools_bits_texture.png"))
W, H = img.size; px = list(img.pixels)
uvd = o.data.uv_layers.active.data
def is_steel(p):
    u = sum(uvd[li].uv.x for li in p.loop_indices) / p.loop_total; v = sum(uvd[li].uv.y for li in p.loop_indices) / p.loop_total
    x = min(W - 1, max(0, int(u * W))); y = min(H - 1, max(0, int(v * H))); i = (y * W + x) * 4
    r, g, b = px[i:i + 3]
    return b >= r   # blue-grey steel vs brown wood
steel_faces = [is_steel(p) for p in o.data.polygons]
set_mats(o, ["steel_dark", "wood"], lambda p: 0 if steel_faces[p.index] else 1)
smart_uv(o, 0.12)
export([o], "kit_striker", tip=B([0, 0, 0.075 - 0.012]))

# matchbox: cardboard tray and sleeve, a striking strip, match ends inside
o = join(load(os.path.join(QS, "Matchbox.fbx")), "kit_matchbox")
src = [s.material.name for s in o.material_slots]
mn, mx = bounds([o]); c = (mn + mx) / 2
P = Matrix(((0, 0, 1, 0), (1, 0, 0, 0), (0, 1, 0, 0), (0, 0, 0, 1)))
xf([o], P @ S(0.1 / (mx.z - mn.z)) @ T(-c))
names = {"Yellow": "cardboard", "DarkYellow": "cardboard_inner", "Red": "strike_strip", "Match": "wood_light"}
oldidx = [src[p.material_index] for p in o.data.polygons]
order = ["cardboard", "cardboard_inner", "strike_strip", "wood_light"]
set_mats(o, order, lambda p: order.index(names.get(oldidx[p.index].split(".")[0], "cardboard")))
smart_uv(o, 0.12)
export([o], "kit_matchbox")

# match: re-export with fresh UVs on the stick (wood) and the head
ms = load(os.path.join(QS, "Match.fbx")); o = ms[0]
mn, mx = bounds([o]); s = 0.08 / (mx.z - mn.z)
xf([o], R(90, "X") @ S(s) @ T(-(mn + mx) / 2))
src = [sl.material.name for sl in o.material_slots]; oldidx = [src[p.material_index] for p in o.data.polygons]
set_mats(o, ["wood_light", "match_head"], lambda p: 1 if oldidx[p.index].startswith("Red") else 0)
smart_uv(o, 0.05)
bpy.context.view_layer.objects.active = o; o.select_set(True)
bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.separate(type="MATERIAL"); bpy.ops.object.mode_set(mode="OBJECT")
parts = [x for x in bpy.data.objects if x.type == "MESH"]
head = [x for x in parts if x.material_slots[x.data.polygons[0].material_index].material.name == "match_head"][0]
stick = [x for x in parts if x is not head][0]
for x in parts:
    with bpy.context.temp_override(object=x, active_object=x): bpy.ops.object.material_slot_remove_unused()
hmn, hmx = bounds([head]); hc = (hmn + hmx) / 2
head.name = "head"; stick.name = "stick"
xf([head], T(-hc)); head.location = hc
export([stick, head], "kit_match", head=hc)


# fire starter: Base Mesh brick shape, 14 x 4 x 9 cm, pressed-sawdust board material
o = join(load(os.path.join(BM, "brick", "brick.glb")), "kit_starter")
mn, mx = bounds([o]); d = mx - mn
ax = sorted(range(3), key=lambda i: d[i])          # thinnest -> Blender Z (Unity up), longest -> X
M = Matrix.Identity(4); rows = [ax[2], ax[1], ax[0]]
M = Matrix([[1 if j == rows[i] else 0 for j in range(3)] + [0] for i in range(3)] + [[0, 0, 0, 1]])
xf([o], M); fit(o, (0.14, 0.09, 0.04))
set_mats(o, ["starter"], lambda p: 0); smart_uv(o, 0.25)
export([o], "kit_starter")

# kitchen roll: modelled by make_towel_roll.py since 2026-12-02 (real paper roll with a cardboard core, spiral ends,
# perforations; textures by towel_textures.py). Run: blender -b --factory-startup --python make_towel_roll.py -- <out dir>

# tarp: Base Mesh awning (scalloped front edge) as the tarp sheet, 4.3 x 2.9 m, gentle slope
o = join(load(os.path.join(BM, "awning-02", "awning_02.glb")), "kit_tarp")
mn, mx = bounds([o]); d = mx - mn
fit(o, (4.3, 2.9, 0.32))
set_mats(o, ["tarp"], lambda p: 0); smart_uv(o, 1.0)
export([o], "kit_tarp")
json.dump(report, open(os.path.join(OUT, "kit_report.json"), "w"), indent=1)
