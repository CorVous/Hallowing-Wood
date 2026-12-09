# Lake toys (Cor 12-04: "scatter a bunch of toys in the water"). Blender 4.5, background:
#   blender -b --factory-startup -P make_lake_toys.py -- <dl dir> <out dir>
# Every model: the CC0 source from Cor's mirror (cc0.cor.home), meshes joined with their transforms applied, decimated
# where it is heavy, scaled so its longest side is the toy's real size, origin at the bottom centre, one material,
# exported as FBX (Blender Z up -> Unity Y up, bake_space_transform so no node rotation is left). Writes
# <out>/lake_<name>.fbx and laketoys_report.json (tris, size, height / longest, the KayKit ball's material colours).
# The beach ball's faces get swatch UVs (a 4 x 4 grid, one swatch per source material); its palette PNG and the other
# textures are written by make_lake_toy_textures.py (PIL).
# The Base Mesh pieces have no materials: they get one flat colour each in Unity (R9LakeToys table).
import bpy, bmesh, sys, os, json
from mathutils import Matrix, Vector

argv = sys.argv[sys.argv.index("--") + 1:]
DL, OUT = argv[:2]
os.makedirs(OUT, exist_ok=True)
report = {}

def tris(o): return sum(len(p.vertices) - 2 for p in o.data.polygons)

def clear():
    for o in list(bpy.data.objects): bpy.data.objects.remove(o)
    for m in list(bpy.data.meshes): bpy.data.meshes.remove(m)
    for im in list(bpy.data.images): bpy.data.images.remove(im)

def load(path, slot_by_object=False):
    clear()
    bpy.ops.import_scene.gltf(filepath=path)
    ms = [o for o in bpy.data.objects if o.type == "MESH"]
    for k, o in enumerate(ms):
        o.data = o.data.copy(); o.data.transform(o.matrix_world); o.parent = None; o.matrix_world = Matrix.Identity(4)
        if slot_by_object:   # remember which source object each face came from (in the face's material index)
            o.data.materials.clear()
            for j in range(len(ms)): o.data.materials.append(bpy.data.materials.get("obj%d" % j) or bpy.data.materials.new("obj%d" % j))
            for p in o.data.polygons: p.material_index = k
    for o in [o for o in bpy.data.objects if o.type != "MESH"]: bpy.data.objects.remove(o)
    if len(ms) > 1:
        for o in bpy.data.objects: o.select_set(o in ms)
        bpy.context.view_layer.objects.active = ms[0]
        bpy.ops.object.join()
    return [o for o in bpy.data.objects if o.type == "MESH"][0]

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

def fit(o, longest):
    vs = [v.co for v in o.data.vertices]
    lo = Vector([min(v[i] for v in vs) for i in range(3)]); hi = Vector([max(v[i] for v in vs) for i in range(3)])
    s = longest / max(hi - lo)
    c = Vector(((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, lo.z))
    o.data.transform(Matrix.Diagonal((s, s, s, 1)) @ Matrix.Translation(-c))

def one_material(o, name):
    o.data.materials.clear()
    o.data.materials.append(bpy.data.materials.get(name) or bpy.data.materials.new(name))
    for p in o.data.polygons: p.material_index = 0

def save_image(img, path, size):
    img2 = img.copy(); img2.scale(size, size)
    img2.filepath_raw = path; img2.file_format = "PNG"; img2.save()

def export(o, name, height_axis_note=""):
    o.name = name; o.data.name = name
    for x in bpy.data.objects: x.select_set(x == o)
    bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, name + ".fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL",
                             axis_forward="-Z", axis_up="Y", mesh_smooth_type="FACE", add_leaf_bones=False, bake_anim=False,
                             path_mode="STRIP", object_types={"MESH"}, bake_space_transform=True)
    vs = [v.co for v in o.data.vertices]
    lo = [min(v[i] for v in vs) for i in range(3)]; hi = [max(v[i] for v in vs) for i in range(3)]
    size = [round(hi[i] - lo[i], 4) for i in range(3)]
    report[name] = {"tris": tris(o), "size_xyz_blender": size, "height_over_longest": round(size[2] / max(size), 4)}

# ---- rubber duck (Poly Haven, Plat251): 4.3k -> 1.5k tris, 12 cm, diffuse 512 + normal 256 ----------------------------
o = load(os.path.join(DL, "ph/rubber_duck_toy/rubber_duck_toy_2k.gltf"))
decimate(o, 1500)
fit(o, 0.12)
one_material(o, "lake_duck")
for p in o.data.polygons: p.use_smooth = True
export(o, "lake_duck")

# ---- beach ball (KayKit Mini-Game Variety Pack "ball", 540 tris): 40 cm, palette of its 4 material colours ----------
o = load(os.path.join(DL, "kay-kit-mini-game-variety-pack/Models/gltf/ball.gltf.glb"))
cols = []
for m in o.data.materials:
    c = (1, 1, 1, 1)
    if m and m.use_nodes:
        b = m.node_tree.nodes.get("Principled BSDF")
        if b: c = tuple(b.inputs["Base Color"].default_value)
    cols.append(c)
me = o.data
if not me.uv_layers: me.uv_layers.new(name="UVMap")
uv = me.uv_layers.active.data
for f in me.polygons:
    k = f.material_index
    u = ((k % 4) + 0.5) / 4.0; v = 1.0 - ((k // 4) + 0.5) / 4.0
    for li in f.loop_indices: uv[li].uv = (u, v)
triangulate(o)
fit(o, 0.40)
one_material(o, "lake_ball")
for p in o.data.polygons: p.use_smooth = True
export(o, "lake_ball")
report["lake_ball"]["palette_srgb_linear"] = [list(map(lambda x: round(x, 3), c)) for c in cols]

# ---- toy sailboat (Kenney Watercraft Kit "boat-sail-a", 386 tris): 30 cm long, the kit's colormap ------------------
o = load(os.path.join(DL, "kenney-watercraft-kit/Models/GLB format/boat-sail-a.glb"))
triangulate(o)
fit(o, 0.30)
one_material(o, "lake_sailboat")
export(o, "lake_sailboat")

# ---- The Base Mesh pieces (CC0, no materials: one flat colour each in Unity) ----------------------------------------
for src, name, longest, target in [
        ("wooden-boat-01/wooden_boat_01.glb", "lake_woodboat", 0.35, 1200),
        ("volleyball/volleyball.glb", "lake_volleyball", 0.21, 1200),
        ("bucket/bucket.glb", "lake_bucket", 0.18, 900),
        ("shovel-01/shovel_01.glb", "lake_spade", 0.32, 900),
        ("rocket-toy-02/rocket_toy_02.glb", "lake_rocket", 0.15, 700),
        ("watering-can-01/watering_can_01.glb", "lake_can", 0.24, 1200)]:
    o = load(os.path.join(DL, "thebasemesh", src))
    decimate(o, target)
    fit(o, longest)
    one_material(o, name)
    for p in o.data.polygons: p.use_smooth = True
    export(o, name)

with open(os.path.join(OUT, "laketoys_report.json"), "w") as f: json.dump(report, f, indent=1)
print("LAKETOYS", json.dumps(report))
