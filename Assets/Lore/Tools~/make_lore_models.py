# Lore props (Cor 12-03: buckets on the trees, the bucket cabin, the padlock and key, the fairy ring). Makes the meshes
# R7Lore places, from CC0 sources, exported like the campfire kit (Tools~/prep_kit.py: FBX forward -Z, up Y, Unity
# bakeAxisConversion; LoreImport.cs sets the importer):
#   lore_bucket.fbx   Poly Haven Wooden Bucket 01, body and handle split:
#                     lore_bucket_body / _lod1        the bucket, base centre at the origin (the cabin's buckets)
#                     lore_bucket_holed / _lod1       the same with a ragged hole (~14 cm) and a small one cut through
#                                                     the bottom boards; the cut faces are the 2nd material (dark edge)
#                     lore_bucket_handle / _lod1      the bail, its lug axis through the origin (rotate it about X)
#   lore_padlock.fbx  The Base Mesh "padlock": lore_padlock_body, lore_padlock_shackle, both relative to the hang point
#                     (inside top of the shackle's bow)
#   lore_key.fbx      The Base Mesh "key 01" (skeleton key), long axis on Unity Z, centred
#   lore_mushroom.fbx KIRI Engine A79 mushroom scan (the project's Assets/Campsite/Kiri copy), decimated to ~360 tris,
#                     7 cm tall, base at 0
# Usage: blender -b --factory-startup --python make_lore_models.py -- <wooden_bucket_01_2k.gltf> <padlock.glb>
#        <key_01.glb> <A79_Mushroom_mid.fbx> <out dir>
import bpy, bmesh, sys, os, json, math, random
from mathutils import Matrix, Vector

argv = sys.argv[sys.argv.index("--") + 1:]
BUCKET, PADLOCK, KEY, MUSHROOM, OUT = argv[:5]
os.makedirs(OUT, exist_ok=True)
report = {}

def U(v): return [round(-v.x, 4), round(v.z, 4), round(-v.y, 4)]
def tris(o): return sum(len(p.vertices) - 2 for p in o.data.polygons)

def clear():
    for o in list(bpy.data.objects): bpy.data.objects.remove(o)
    for m in list(bpy.data.meshes): bpy.data.meshes.remove(m)

def load(path):
    clear()
    if path.endswith(".fbx"): bpy.ops.import_scene.fbx(filepath=path)
    else: bpy.ops.import_scene.gltf(filepath=path)
    ms = [o for o in bpy.data.objects if o.type == "MESH"]
    for o in ms:
        o.data = o.data.copy(); o.data.transform(o.matrix_world); o.parent = None; o.matrix_world = Matrix.Identity(4)
    for o in [o for o in bpy.data.objects if o.type != "MESH"]: bpy.data.objects.remove(o)
    return ms

def dup(o, name):
    c = o.copy(); c.data = o.data.copy(); c.name = name; c.data.name = name
    bpy.context.collection.objects.link(c); return c

def triangulate(o):
    bm = bmesh.new(); bm.from_mesh(o.data); bmesh.ops.triangulate(bm, faces=bm.faces[:]); bm.to_mesh(o.data); bm.free()

def decimate(o, target):
    triangulate(o)
    n = tris(o)
    if n <= target: return
    m = o.modifiers.new("dec", "DECIMATE"); m.ratio = target / n; m.use_collapse_triangulate = True
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg)); o.modifiers.clear(); o.data = me

def mats(o, names):
    o.data.materials.clear()
    for n in names: o.data.materials.append(bpy.data.materials.get(n) or bpy.data.materials.new(n))

def verts(o): return [v.co.copy() for v in o.data.vertices]

def bounds(objs):
    vs = [v for o in objs for v in verts(o)]
    return Vector([min(v[i] for v in vs) for i in range(3)]), Vector([max(v[i] for v in vs) for i in range(3)])

def export(objs, name, **points):
    for o in objs: o.data.name = o.name
    for o in bpy.data.objects: o.select_set(o in objs)
    bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, name + ".fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL",
                             axis_forward="-Z", axis_up="Y", mesh_smooth_type="FACE", add_leaf_bones=False, bake_anim=False,
                             path_mode="STRIP", object_types={"MESH"}, bake_space_transform=True)
    rep = {"objects": {}}
    for o in objs:
        mn, mx = bounds([o])
        rep["objects"][o.name] = {"tris": tris(o), "min": U(mn), "max": U(mx), "materials": [s.material.name if s.material else "" for s in o.material_slots]}
    rep.update(points)
    report[name] = rep
    print("ITEM", name, json.dumps(rep))

# ---- the bucket ---------------------------------------------------------------------------------------------------------
ms = load(BUCKET)
body = [m for m in ms if not m.name.endswith("handle")][0]; body.name = "lore_bucket_body"
handle = [m for m in ms if m.name.endswith("handle")][0]; handle.name = "lore_bucket_handle"
mats(body, ["wood"]); mats(handle, ["wood"])
# the bail's ends hook through the ears: the pivot is the middle of the two end loops
ends = [v for v in verts(handle) if abs(v.x) > 0.160]
piv = Vector((0, sum(v.y for v in ends) / len(ends), sum(v.z for v in ends) / len(ends)))
handle.data.transform(Matrix.Translation(-piv))
rim = max(v.z for v in verts(body) if math.hypot(v.x, v.y) > 0.15)

# the holes: ragged prisms through the bottom boards (z 0.024-0.048; the staves' chime below them is outside r 0.129)
holed = dup(body, "lore_bucket_holed")
def cutter(name, cx, cy, r, n, seed, jag):
    rnd = random.Random(seed)
    bm = bmesh.new()
    lo, hi = [], []
    for k in range(n):
        a = 2 * math.pi * k / n + rnd.uniform(-0.12, 0.12)
        rr = r * (1 + rnd.uniform(-jag, jag)) * (1.25 if k % 4 == 1 else 1)   # a few splinter points
        x, y = cx + math.cos(a) * rr, cy + math.sin(a) * rr * 0.85
        lo.append(bm.verts.new((x, y, -0.02))); hi.append(bm.verts.new((x, y, 0.075)))
    bm.faces.new(lo[::-1]); bm.faces.new(hi)
    for k in range(n): bm.faces.new((lo[k], lo[(k + 1) % n], hi[(k + 1) % n], hi[k]))
    me = bpy.data.meshes.new(name); bm.to_mesh(me); bm.free()
    o = bpy.data.objects.new(name, me); bpy.context.collection.objects.link(o)
    mats(o, ["hole_edge"])
    return o
c1 = cutter("cut_big", 0.016, 0.01, 0.068, 17, 7, 0.26)
c2 = cutter("cut_small", -0.088, -0.068, 0.021, 9, 3, 0.3)
mats(holed, ["wood", "hole_edge"])
for c in (c1, c2):
    m = holed.modifiers.new("cut", "BOOLEAN"); m.operation = "DIFFERENCE"; m.solver = "EXACT"; m.object = c
    try: m.material_mode = "TRANSFER"
    except Exception: pass
    bpy.context.view_layer.objects.active = holed
    bpy.ops.object.modifier_apply(modifier=m.name)
for c in (c1, c2): bpy.data.objects.remove(c)
# cut faces: whatever has no UV-sensible place gets the dark edge slot (faces inside the cutters' outlines, vertical)
for p in holed.data.polygons:
    if abs(p.normal.z) < 0.5 and p.center.z < 0.06 and math.hypot(p.center.x, p.center.y) < 0.125: p.material_index = 1
print("HOLE edge faces", sum(1 for p in holed.data.polygons if p.material_index == 1))
# check: nothing left of the bottom over the big hole's middle
mid = Vector((0.018, 0.012))
left = [p for p in holed.data.polygons if p.center.z < 0.06 and (Vector((p.center.x, p.center.y)) - mid).length < 0.03 and abs(p.normal.z) > 0.5]
print("HOLE faces left over the big hole's middle:", len(left))

lods = []
for o, t0, t1 in ((body, 1700, 420), (holed, 1800, 460), (handle, 300, 90)):
    l1 = dup(o, o.name + "_lod1")
    decimate(o, t0); decimate(l1, t1); lods.append(l1)
export([body, holed, handle] + lods, "lore_bucket", rim=round(rim, 4), handle_pivot_blender=[round(x, 4) for x in piv],
       handle_reach=round(max((v - Vector((0, 0, 0))).length for v in verts(handle)), 4))

# ---- padlock --------------------------------------------------------------------------------------------------------------
ms = load(PADLOCK)
pb = [m for m in ms if "shackle" not in m.name][0]; ps = [m for m in ms if "shackle" in m.name][0]
pb.name = "lore_padlock_body"; ps.name = "lore_padlock_shackle"
mn, mx = bounds([ps])
hang = Vector(((mn.x + mx.x) / 2, (mn.y + mx.y) / 2, mx.z - 0.0055))
for o in (pb, ps):
    o.data.transform(Matrix.Translation(-hang)); mats(o, ["brass" if o is pb else "steel"])
    if not o.data.uv_layers:
        bpy.context.view_layer.objects.active = o
        for q in bpy.data.objects: q.select_set(q is o)
        bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.select_all(action="SELECT"); bpy.ops.uv.smart_project(); bpy.ops.object.mode_set(mode="OBJECT")
export([pb, ps], "lore_padlock")

# ---- key ------------------------------------------------------------------------------------------------------------------
ms = load(KEY)
k = ms[0]; k.name = "lore_key"
mn, mx = bounds([k]); k.data.transform(Matrix.Translation(-(mn + mx) / 2))
# which end is the bit: the narrower one
vs = verts(k); zlo, zhi = min(v.z for v in vs), max(v.z for v in vs)
w = lambda a, b: (max(v.x for v in vs if a <= v.z <= b) - min(v.x for v in vs if a <= v.z <= b))
bitTop = w(zhi - 0.02, zhi) < w(zlo, zlo + 0.02)
k.data.transform(Matrix.Rotation(math.radians(90 if bitTop else -90), 4, "X"))   # bit -> Blender -Y
mats(k, ["iron"])
if not k.data.uv_layers:
    bpy.context.view_layer.objects.active = k
    for q in bpy.data.objects: q.select_set(q is k)
    bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.select_all(action="SELECT"); bpy.ops.uv.smart_project(); bpy.ops.object.mode_set(mode="OBJECT")
export([k], "lore_key", bit_end_blender_y=round(min(v.y for v in verts(k)), 4))

# ---- mushroom --------------------------------------------------------------------------------------------------------------
ms = load(MUSHROOM)
m = ms[0]; m.name = "lore_mushroom"
mn, mx = bounds([m]); s = 0.07 / (mx.z - mn.z)
m.data.transform(Matrix.Scale(s, 4) @ Matrix.Translation(Vector((-(mn.x + mx.x) / 2, -(mn.y + mx.y) / 2, -mn.z))))
mats(m, ["mushroom"])
decimate(m, 360)
export([m], "lore_mushroom")

with open(os.path.join(OUT, "lore_models_report.json"), "w") as f: json.dump(report, f, indent=1)
