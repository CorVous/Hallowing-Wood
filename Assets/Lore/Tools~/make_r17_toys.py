# Old toys for the dig boxes (R9Boxes, Cor 12-03: "make the baubles like old toys"). Blender 4.5, background:
#   blender -b --factory-startup -P make_r17_toys.py -- <elephant.gltf> <train.gltf> <rocket.glb> <peg.glb> <outdir>
# Writes <outdir>/toy_<name>.fbx (real size, metres, origin at the bottom centre, Blender Z up -> Unity Y up with the
# kit's FBX settings) and toys_report.json. Textures are made by make_r17_toy_textures.py (PIL).
#   toy_elephant  Poly Haven "Carved Wooden Elephant" (CC0), decimated 2.75k -> ~1.8k tris, 8.5 cm long
#   toy_train     KayKit Holiday Bits "train_locomotive" (CC0), 1.9k tris, 10 cm long, the pack's colour atlas (faded)
#   toy_rocket    The Base Mesh "rocket toy 01" (CC0), 0.85k tris, 12 cm tall, painted tin (palette UVs per face)
#   toy_peg       The Base Mesh "peg person" (CC0), 0.34k tris, 8 cm tall, painted wooden peg doll (palette UVs)
import bpy, bmesh, sys, os, json, math
from mathutils import Matrix, Vector

argv = sys.argv[sys.argv.index("--") + 1:]
ELEPHANT, TRAIN, ROCKET, PEG, OUT = argv[:5]
os.makedirs(OUT, exist_ok=True)
report = {}

def tris(o): return sum(len(p.vertices) - 2 for p in o.data.polygons)

def clear():
    for o in list(bpy.data.objects): bpy.data.objects.remove(o)
    for m in list(bpy.data.meshes): bpy.data.meshes.remove(m)

def load(path):
    clear()
    bpy.ops.import_scene.gltf(filepath=path)
    ms = [o for o in bpy.data.objects if o.type == "MESH"]
    for o in ms:
        o.data = o.data.copy(); o.data.transform(o.matrix_world); o.parent = None; o.matrix_world = Matrix.Identity(4)
    for o in [o for o in bpy.data.objects if o.type != "MESH"]: bpy.data.objects.remove(o)
    if len(ms) > 1:
        for o in bpy.data.objects: o.select_set(o in ms)
        bpy.context.view_layer.objects.active = ms[0]
        bpy.ops.object.join()
    o = [o for o in bpy.data.objects if o.type == "MESH"][0]
    return o

def triangulate(o):
    bm = bmesh.new(); bm.from_mesh(o.data); bmesh.ops.triangulate(bm, faces=bm.faces[:]); bm.to_mesh(o.data); bm.free()

def decimate(o, target):
    triangulate(o)
    n = tris(o)
    if n <= target: return
    m = o.modifiers.new("dec", "DECIMATE"); m.ratio = target / n; m.use_collapse_triangulate = True
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg)); o.modifiers.clear(); o.data = me
    triangulate(o)

def fit(o, size, axis):
    # scale so the extent along `axis` (0 x, 1 y, 2 z) is `size`; origin at the bottom centre
    vs = [v.co for v in o.data.vertices]
    lo = Vector([min(v[i] for v in vs) for i in range(3)]); hi = Vector([max(v[i] for v in vs) for i in range(3)])
    s = size / (hi[axis] - lo[axis])
    c = Vector(((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, lo.z))
    o.data.transform(Matrix.Diagonal((s, s, s, 1)) @ Matrix.Translation(-c))

def one_material(o, name):
    o.data.materials.clear()
    o.data.materials.append(bpy.data.materials.get(name) or bpy.data.materials.new(name))
    for p in o.data.polygons: p.material_index = 0

# palette UVs: every face's UVs on the centre of one swatch of a 4 x 4 grid (the texture is 128 px, 32 px swatches)
def swatch_uv(o, pick):
    me = o.data
    if not me.uv_layers: me.uv_layers.new(name="UVMap")
    uv = me.uv_layers.active.data
    zs = [v.co.z for v in me.vertices]; z0 = min(zs); H = max(zs) - z0
    for f in me.polygons:
        c = f.center; n = f.normal
        r = math.hypot(c.x, c.y); rd = (c.x / r, c.y / r) if r > 1e-6 else (0.0, 0.0)
        # height: the middle of the face's z span (glTF meshes come triangulated: both halves of a ring quad share it,
        # so band edges stay straight)
        fz = [me.vertices[i].co.z for i in f.vertices]
        k = pick(((min(fz) + max(fz)) / 2 - z0) / H, r, abs(n.x * rd[0] + n.y * rd[1]), math.degrees(math.atan2(c.y, c.x)), n.z)
        u = ((k % 4) + 0.5) / 4.0; v = 1.0 - ((k // 4) + 0.5) / 4.0
        for li in f.loop_indices: uv[li].uv = (u, v)

def export(o, name):
    o.name = name; o.data.name = name
    for x in bpy.data.objects: x.select_set(x == o)
    bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, name + ".fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL",
                             axis_forward="-Z", axis_up="Y", mesh_smooth_type="FACE", add_leaf_bones=False, bake_anim=False,
                             path_mode="STRIP", object_types={"MESH"}, bake_space_transform=True)
    vs = [v.co for v in o.data.vertices]
    lo = [min(v[i] for v in vs) for i in range(3)]; hi = [max(v[i] for v in vs) for i in range(3)]
    report[name] = {"tris": tris(o), "size_xyz_blender": [round(hi[i] - lo[i], 4) for i in range(3)]}

# ---- carved wooden elephant -----------------------------------------------------------------------------------------
o = load(ELEPHANT)
decimate(o, 1800)
fit(o, 0.085, 0)                      # trunk to tail along x
one_material(o, "toy_elephant")
for p in o.data.polygons: p.use_smooth = True
export(o, "toy_elephant")

# ---- train locomotive (KayKit) ----------------------------------------------------------------------------------------
o = load(TRAIN)
triangulate(o)
vs = [v.co for v in o.data.vertices]
ext = [max(v[i] for v in vs) - min(v[i] for v in vs) for i in range(3)]
fit(o, 0.10, 0 if ext[0] >= ext[1] else 1)
one_material(o, "toy_train")
export(o, "toy_train")

# ---- tin rocket -------------------------------------------------------------------------------------------------------
# swatches: 0 red body, 1 cream nose / fins / band, 2 navy porthole, 3 red tip
o = load(ROCKET)
fit(o, 0.12, 2)
def rocket(h, r, tang, ang, nz):
    if h > 0.96: return 3
    if h > 0.78: return 1
    if h < 0.42 and (tang < 0.5 or r > 0.031 * 0.12 / 0.1502): return 1
    if 0.40 <= h <= 0.45: return 1
    if 0.55 <= h <= 0.69 and abs(ang) < 32: return 2
    return 0
swatch_uv(o, rocket)                  # on the source quads (a triangle split would zig-zag the paint edges)
triangulate(o)
one_material(o, "toy_rocket")
for p in o.data.polygons: p.use_smooth = True
export(o, "toy_rocket")

# ---- peg doll ---------------------------------------------------------------------------------------------------------
# swatches: 0 bare beech (head, foot), 1 blue coat, 2 red belt / collar, 3 dark hair
o = load(PEG)
fit(o, 0.08, 2)
def peg(h, r, tang, ang, nz):
    if h > 0.9 or (h > 0.78 and nz > 0.35): return 3
    if h > 0.6: return 0
    if h < 0.08: return 0
    if 0.33 <= h <= 0.40 or 0.52 <= h <= 0.6: return 2
    return 1
swatch_uv(o, peg)
triangulate(o)
one_material(o, "toy_peg")
for p in o.data.polygons: p.use_smooth = True
export(o, "toy_peg")

with open(os.path.join(OUT, "toys_report.json"), "w") as f: json.dump(report, f, indent=1)
print("TOYS", json.dumps(report))
