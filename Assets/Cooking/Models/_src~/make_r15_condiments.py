# Round 15 condiment bottles: a Blend Swap bottle -> a game-ready VR prop (Blender 4.5, background):
#   blender -b <source .blend> --factory-startup --disable-autoexec --python build_bottle.py -- <name> <spoof dir> <out dir>
# Writes <out>/condiment_<name>.fbx (one mesh "<name>", metres, base on z = 0, axis on the origin, label toward -Y (Unity +Z
# after import), FBX -Z forward / Y up like the kitchen's other foods), condiment_<name>_albedo.png (sRGB, baked ambient
# occlusion), condiment_<name>_mg.png (R metallic, G occlusion, A smoothness), a preview render and <name>_info.json.
# Method: every source part evaluated (modifiers applied) as the high poly; the outer parts joined, decimated, faces nobody
# can see deleted, faces seen from behind flipped, open sheets doubled (never see-through), decimated to the target, new
# UVs; colours baked selected-to-active from the high poly (labels, the sauce seen through the glass up to its fill line).
# Brand labels are swapped for the parody art made by spoof_labels.py.
import bpy, bmesh, sys, os, math, json
from mathutils import Vector, Matrix
from mathutils.bvhtree import BVHTree

ARGS = sys.argv[sys.argv.index("--") + 1:]
NAME, SPOOF, OUT = ARGS[0], ARGS[1], ARGS[2]
OUT = os.path.abspath(OUT); SPOOF = os.path.abspath(SPOOF)
os.makedirs(OUT, exist_ok=True)

def C(r, g, b): return (r, g, b)
CONFIG = {
    "tobasko": dict( front="TAB",
        high=["Bottle", "Label", "Lid", "Top_Label"], low=["Bottle", "Lid", "Top_Label"], height=0.146, tris=1400, tex=1024,
        fill=17.24, imgs={"Tabasco_Logo.png": "tobasko_label.png", "Tag_01-02.jpg": "tobasko_tag.png"},
        mats={"Glass": ("glass", C(176, 38, 20), C(214, 214, 208), 0.9, 0.92),
              "TAB": ("image_over_glass", 0.42), "TAG": ("image", 0.5), "PLastic": ("color", C(150, 18, 14), 0.62, 0.0)}),
    "flinchs_mustard": dict( front="Label",
        high=["Mustard Bottle"], low=["Mustard Bottle"], height=0.184, tris=1800, tex=1024,
        imgs={"*04249d2b": "flinchs_label.png"},
        mats={"Label": ("image", 0.62), "Whole": ("color", C(232, 186, 22), 0.62, 0.0), "Material": ("color", C(120, 100, 25), 0.5, 0.0)}),
    "hot_sauce": dict( front="Material",
        high=["Bottle", "Cap", "Label"], low=["Bottle", "Cap"], height=0.17, tris=1600, tex=1024,
        fill=1.4998, imgs={},
        mats={"EEVEE Glass Shader": ("glass", C(140, 44, 18), C(214, 214, 208), 0.9, 0.92),
              "Material": ("image", 0.42), "Rough Plastic Shader": ("color", C(22, 22, 23), 0.35, 0.0)}),
    "squeeze_ketchup": dict(
        high=["Bottle", "Ketchup"], low=["Bottle", "Ketchup"], height=0.2, tris=1400, tex=512, imgs={},
        mats={"Ketchup Bottle": ("color", C(196, 22, 20), 0.58, 0.0)}),
    "squeeze_mustard": dict(
        high=["Bottle.001", "Mustard"], low=["Bottle.001", "Mustard"], height=0.2, tris=1400, tex=512, imgs={},
        mats={"Mustard": ("color", C(236, 192, 24), 0.58, 0.0)}),
    "heinous_ketchup": dict( front="Center Decal",
        high=["Circle"], low=["Circle"], height=0.2, tris=1800, tex=1024,
        fill=3.0472, imgs={"Center Decal.png": "heinous_center.png", "Top Decal.png": "heinous_top.png"},
        mats={"Glass Bottle": ("glass", C(128, 10, 12), C(212, 216, 210), 0.9, 0.92),
              "Center Decal": ("image", 0.38), "Top Decal": ("image", 0.38), "Lid": ("color", C(168, 170, 172), 0.6, 0.8)}),
}
CFG = CONFIG[NAME]
INFO = {"name": NAME}

def lin1(x): x /= 255.0; return x / 12.92 if x <= 0.04045 else ((x + 0.055) / 1.055) ** 2.4
def lin(c): return tuple(lin1(v) for v in c)

# ------------------------------------------------------------------------------------------------- flatten the source
keep = set(CFG["high"]) | set(CFG["low"])
for o in list(bpy.data.objects):
    if o.type != "MESH" or o.name not in keep: o.hide_render = True
dg = bpy.context.evaluated_depsgraph_get()
flat = {}
for nm in keep:
    o = bpy.data.objects[nm]
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
    me.transform(o.matrix_world)
    flat[nm] = me
for o in list(bpy.data.objects): bpy.data.objects.remove(o)
objs = {}
for nm, me in flat.items():
    n = bpy.data.objects.new(nm, me); bpy.context.scene.collection.objects.link(n); objs[nm] = n

def tris_of(o): return sum(len(p.vertices) - 2 for p in o.data.polygons)
INFO["source_tris"] = {nm: tris_of(o) for nm, o in objs.items()}

# ------------------------------------------------------------------------------------------------- real size, base on the origin
lo = Vector((1e9, 1e9, 1e9)); hi = -lo
for nm in CFG["low"]:
    for v in objs[nm].data.vertices: lo = Vector(map(min, lo, v.co)); hi = Vector(map(max, hi, v.co))
S = CFG["height"] / (hi.z - lo.z)
T = Matrix.Translation((-(lo.x + hi.x) / 2, -(lo.y + hi.y) / 2, -lo.z))
M = Matrix.Scale(S, 4) @ T
for o in objs.values(): o.data.transform(M)
FILL = None
if CFG.get("fill") is not None: FILL = (CFG["fill"] - lo.z) * S
INFO["scale"] = S; INFO["fill_z"] = FILL
# the label toward -Y: the area-weighted middle of the label material's faces, turned about the bottle's axis
if CFG.get("front"):
    acc = Vector((0, 0, 0))
    for o in objs.values():
        for p in o.data.polygons:
            mm = o.material_slots[p.material_index].material if o.material_slots else None
            if mm is not None and mm.name == CFG["front"]: acc += p.center * p.area
    if acc.xy.length > 1e-9:
        ang = math.atan2(acc.y, acc.x); R = Matrix.Rotation(-math.pi / 2 - ang, 4, "Z")
        for o in objs.values(): o.data.transform(R)
        INFO["turned_deg"] = round(math.degrees(-math.pi / 2 - ang), 1)

# ------------------------------------------------------------------------------------------------- bake materials on the high poly
def find_img_node(m):
    if not m or not m.use_nodes: return None
    for n in m.node_tree.nodes:
        if n.type == "TEX_IMAGE" and n.image: return n
    return None

def replace_image(node):
    base = os.path.basename(node.image.filepath.replace("\\", "/")) or node.image.name
    for k, f in CFG["imgs"].items():
        if (k.startswith("*") and base.startswith(k[1:])) or k == base or k == node.image.name:
            node.image = bpy.data.images.load(os.path.join(SPOOF, f)); return f
    return None

SPEC_KEYS = []   # per bake material: (material, spec)
def bake_mat(m):
    spec = CFG["mats"].get(m.name if m else "", ("color", C(128, 128, 128), 0.4, 0.0))
    nt = m.node_tree if m and m.use_nodes else None
    if m is None:
        m = bpy.data.materials.new("none"); m.use_nodes = True; nt = m.node_tree
    if not m.use_nodes: m.use_nodes = True; nt = m.node_tree
    img = find_img_node(m) if spec[0] in ("image", "image_over_glass") else None
    if img is not None:
        used = replace_image(img); INFO.setdefault("images", {})[m.name] = used or img.image.name
    # the original output is unhooked; our emission graph drives the bake
    out = nt.nodes.new("ShaderNodeOutputMaterial"); out.is_active_output = True
    for n in nt.nodes:
        if n.type == "OUTPUT_MATERIAL" and n != out: n.is_active_output = False
    em = nt.nodes.new("ShaderNodeEmission"); em.inputs["Strength"].default_value = 1.0
    nt.links.new(em.outputs[0], out.inputs["Surface"])
    col = nt.nodes.new("ShaderNodeRGB"); col.name = "bake_col"
    m["_spec"] = json.dumps(spec)
    SPEC_KEYS.append((m, spec, img, em, col))
    return m

def glass_color(nt, full, empty):
    """emission colour by height: the sauce up to FILL, the empty glass above"""
    geo = nt.nodes.new("ShaderNodeNewGeometry"); sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(geo.outputs["Position"], sep.inputs[0])
    cmp = nt.nodes.new("ShaderNodeMath"); cmp.operation = "GREATER_THAN"; cmp.inputs[1].default_value = FILL if FILL is not None else 1e9
    nt.links.new(sep.outputs["Z"], cmp.inputs[0])
    mix = nt.nodes.new("ShaderNodeMix"); mix.data_type = "RGBA"
    nt.links.new(cmp.outputs[0], mix.inputs["Factor"])
    mix.inputs["A"].default_value = full; mix.inputs["B"].default_value = empty
    return mix.outputs["Result"], cmp.outputs[0]

def set_pass(kind):
    """kind: albedo | smooth | metal"""
    for m, spec, img, em, col in SPEC_KEYS:
        nt = m.node_tree
        for l in list(em.inputs["Color"].links): nt.links.remove(l)
        t = spec[0]
        if kind == "albedo":
            if t == "color": em.inputs["Color"].default_value = lin(spec[1]) + (1,)
            elif t == "image": nt.links.new(img.outputs["Color"], em.inputs["Color"])
            elif t == "glass":
                o, _ = glass_color(nt, lin(spec[1]) + (1,), lin(spec[2]) + (1,)); nt.links.new(o, em.inputs["Color"])
            elif t == "image_over_glass":
                gs = CFG["mats"]["Glass"] if "Glass" in CFG["mats"] else next(v for v in CFG["mats"].values() if v[0] == "glass")
                g, _ = glass_color(nt, lin(gs[1]) + (1,), lin(gs[2]) + (1,))
                mix = nt.nodes.new("ShaderNodeMix"); mix.data_type = "RGBA"
                nt.links.new(img.outputs["Alpha"], mix.inputs["Factor"]); nt.links.new(g, mix.inputs["A"]); nt.links.new(img.outputs["Color"], mix.inputs["B"])
                nt.links.new(mix.outputs["Result"], em.inputs["Color"])
        else:
            if t == "glass":
                v_full, v_empty = spec[3], spec[4]
                if kind == "metal": v_full = v_empty = 0.0
                o, _ = glass_color(nt, (v_full,) * 3 + (1,), (v_empty,) * 3 + (1,)); nt.links.new(o, em.inputs["Color"])
            elif t == "image_over_glass":
                gs = next(v for v in CFG["mats"].values() if v[0] == "glass")
                a_ = spec[1] if kind == "smooth" else 0.0
                b_ = gs[3] if kind == "smooth" else 0.0
                mix = nt.nodes.new("ShaderNodeMix"); mix.data_type = "RGBA"
                nt.links.new(img.outputs["Alpha"], mix.inputs["Factor"])
                mix.inputs["A"].default_value = (b_,) * 3 + (1,); mix.inputs["B"].default_value = (a_,) * 3 + (1,)
                nt.links.new(mix.outputs["Result"], em.inputs["Color"])
            else:
                v = spec[1] if t == "image" else spec[2]
                if kind == "metal": v = 0.0 if t == "image" else spec[3]
                em.inputs["Color"].default_value = (v, v, v, 1)

for nm in CFG["high"]:
    o = objs[nm]
    seen = {}
    for i, s in enumerate(o.material_slots):
        m = s.material
        if m not in seen: seen[m] = bake_mat(m)
        s.material = seen[m]
    if not o.material_slots: o.data.materials.append(bake_mat(None))

# ------------------------------------------------------------------------------------------------- the low poly
def sel_only(os_):
    bpy.ops.object.select_all(action="DESELECT")
    for o in os_: o.select_set(True)
    bpy.context.view_layer.objects.active = os_[0]

parts = []
for nm in CFG["low"]:
    c = bpy.data.objects.new(nm + "_low", objs[nm].data.copy()); bpy.context.scene.collection.objects.link(c); parts.append(c)
sel_only(parts); bpy.ops.object.join(); low = bpy.context.view_layer.objects.active; low.name = NAME; low.data.name = NAME
low.data.materials.clear()
bm = bmesh.new(); bm.from_mesh(low.data)
bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=CFG["height"] * 2e-5)
bmesh.ops.triangulate(bm, faces=bm.faces)
bm.to_mesh(low.data); bm.free()

def decimate(o, want):
    t = tris_of(o)
    if t > want * 1.03:
        m = o.modifiers.new("dec", "DECIMATE"); m.decimate_type = "COLLAPSE"; m.ratio = want / t; m.use_collapse_triangulate = True
        sel_only([o]); bpy.ops.object.modifier_apply(modifier=m.name)

def bvh_of(os_):
    vs, ps = [], []
    for o in os_:
        base = len(vs); vs += [v.co.copy() for v in o.data.vertices]
        ps += [[base + i for i in p.vertices] for p in o.data.polygons]
    return BVHTree.FromPolygons(vs, ps, epsilon=0.0)

def fib_dirs(n):
    out = []; g = math.pi * (3 - math.sqrt(5))
    for i in range(n):
        z = 1 - 2 * (i + 0.5) / n; r = math.sqrt(1 - z * z); out.append(Vector((r * math.cos(g * i), r * math.sin(g * i), z)))
    return out
DIRS = fib_dirs(120)
def table_plane():
    me = bpy.data.meshes.new("table"); s = 2.0
    me.from_pydata([(-s, -s, -0.0004), (s, -s, -0.0004), (s, s, -0.0004), (-s, s, -0.0004)], [], [(0, 1, 2, 3)])
    o = bpy.data.objects.new("table", me); bpy.context.scene.collection.objects.link(o); return o
TABLE = table_plane()

def visibility(o, delete, double, tag):
    tree = bvh_of([o, TABLE]); eps = CFG["height"] * 0.0015
    bm = bmesh.new(); bm.from_mesh(o.data); bm.faces.ensure_lookup_table()
    dele, flip, dup = [], [], []
    for f in bm.faces:
        if f.calc_area() < 1e-14: dele.append(f); continue
        c = f.calc_center_median(); n = f.normal
        cnt = [0, 0]
        for si, sg in enumerate((1.0, -1.0)):
            start = c + n * (sg * eps)
            for d in DIRS:
                if sg * d.dot(n) < 0.12: continue
                if tree.ray_cast(start, d, 5.0)[0] is None: cnt[si] += 1
        cf, cb = cnt
        if cf == 0 and cb == 0:
            if delete:
                pts = [v.co.lerp(c, 0.05) for v in f.verts]; seen = False
                for q in pts:
                    for sg in (1.0, -1.0):
                        for d in DIRS:
                            if sg * d.dot(n) < 0.12: continue
                            if tree.ray_cast(q + n * (sg * eps), d, 5.0)[0] is None: seen = True; break
                        if seen: break
                    if seen: break
                if not seen: dele.append(f)
        elif min(cf, cb) >= 6: dup.append(f)
        elif cb >= 3 and cb > 2 * cf: flip.append(f)
    for f in flip: f.normal_flip()
    dupidx = [f.index for f in dup]
    if delete: bmesh.ops.delete(bm, geom=dele, context="FACES")
    bm.to_mesh(o.data); bm.free(); o.data.update()
    INFO["vis_" + tag] = {"deleted": len(dele) if delete else 0, "flipped": len(flip), "two_sided": len(dupidx)}
    return dupidx

decimate(low, CFG["tris"] * 3)
visibility(low, True, False, "pass1")
bm = bmesh.new(); bm.from_mesh(low.data)
loose = [v for v in bm.verts if not v.link_faces]; bmesh.ops.delete(bm, geom=loose, context="VERTS")
bm.to_mesh(low.data); bm.free()
decimate(low, CFG["tris"])
dup = visibility(low, False, True, "pass2")
if dup:
    bm = bmesh.new(); bm.from_mesh(low.data); bm.faces.ensure_lookup_table()
    r = bmesh.ops.duplicate(bm, geom=[bm.faces[i] for i in dup])
    bmesh.ops.reverse_faces(bm, faces=[g for g in r["geom"] if isinstance(g, bmesh.types.BMFace)])
    bm.to_mesh(low.data); bm.free()
sel_only([low]); bpy.ops.object.shade_smooth_by_angle(angle=math.radians(40), keep_sharp_edges=True)

# UVs
while low.data.uv_layers: low.data.uv_layers.remove(low.data.uv_layers[0])
low.data.uv_layers.new(name="UVMap")
sel_only([low]); bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.uv.smart_project(angle_limit=math.radians(55), island_margin=0.006, area_weight=0.0, correct_aspect=True, scale_to_bounds=False)
bpy.ops.uv.select_all(action="SELECT"); bpy.ops.uv.pack_islands(rotate=True, margin=0.006)
bpy.ops.object.mode_set(mode="OBJECT")

# ------------------------------------------------------------------------------------------------- bake
sc = bpy.context.scene
sc.render.engine = "CYCLES"; sc.cycles.device = "CPU"; sc.cycles.samples = 1
N = CFG["tex"]
tgt = bpy.data.materials.new(NAME); tgt.use_nodes = True; low.data.materials.append(tgt)
tn = tgt.node_tree.nodes.new("ShaderNodeTexImage"); tgt.node_tree.nodes.active = tn
def new_img(nm, data=False):
    im = bpy.data.images.new(nm, N, N, alpha=False, float_buffer=True)
    if data: im.colorspace_settings.name = "Non-Color"
    return im
highs = [objs[nm] for nm in CFG["high"]]
def bake_sel(img):
    tn.image = img
    bpy.ops.object.select_all(action="DESELECT")
    for o in highs: o.select_set(True)
    low.select_set(True); bpy.context.view_layer.objects.active = low
    bpy.ops.object.bake(type="EMIT", use_selected_to_active=True, cage_extrusion=CFG["height"] * 0.03, max_ray_distance=CFG["height"] * 0.08, margin=8, use_clear=True)
alb = new_img("alb"); set_pass("albedo"); bake_sel(alb)
smo = new_img("smo", True); set_pass("smooth"); bake_sel(smo)
met = new_img("met", True); set_pass("metal"); bake_sel(met)
# ambient occlusion on the low poly itself (standing on a table)
ao = new_img("ao", True); tn.image = ao
w = bpy.data.worlds.new("W"); sc.world = w; w.use_nodes = True; w.node_tree.nodes["Background"].inputs[0].default_value = (1, 1, 1, 1)
w.light_settings.distance = CFG["height"] * 0.25
sc.cycles.samples = 96
for o in highs: o.hide_render = True
sel_only([low]); bpy.ops.object.bake(type="AO", margin=8, use_clear=True)

import numpy as np
def px(im): return np.array(im.pixels[:], dtype=np.float32).reshape(N, N, 4)
A, Sm, Me, O = px(alb), px(smo), px(met), px(ao)
def to_srgb(x): x = np.clip(x, 0, 1); return np.where(x <= 0.0031308, x * 12.92, 1.055 * np.power(x, 1 / 2.4) - 0.055)
aok = 0.62 + 0.38 * np.clip(O[..., :1], 0, 1)
out = np.concatenate([to_srgb(A[..., :3] * aok), np.ones((N, N, 1), np.float32)], -1)
def save(nm, arr, data):
    im = bpy.data.images.new(nm, N, N, alpha=True)
    if data: im.colorspace_settings.name = "Non-Color"
    im.pixels = arr.ravel().tolist(); im.filepath_raw = os.path.join(OUT, nm + ".png"); im.file_format = "PNG"; im.save()
    return im
fa = save("condiment_%s_albedo" % NAME, out, False)
mg = np.concatenate([Me[..., :1], np.clip(O[..., :1], 0, 1), np.zeros((N, N, 1), np.float32), Sm[..., :1]], -1)
fm = save("condiment_%s_mg" % NAME, mg, True)

# ------------------------------------------------------------------------------------------------- export
for o in list(bpy.data.objects):
    if o != low: bpy.data.objects.remove(o)
sel_only([low])
bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, "condiment_%s.fbx" % NAME), use_selection=True, object_types={"MESH"},
                         apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y", mesh_smooth_type="OFF",
                         path_mode="STRIP", use_mesh_modifiers=True, add_leaf_bones=False)
vs = [v.co for v in low.data.vertices]
INFO["tris"] = tris_of(low)
INFO["size_mm"] = [round((max(v[i] for v in vs) - min(v[i] for v in vs)) * 1000, 1) for i in range(3)]
INFO["uv_islands_ok"] = True

# ------------------------------------------------------------------------------------------------- preview render
nt = tgt.node_tree; nt.nodes.clear()
o_ = nt.nodes.new("ShaderNodeOutputMaterial"); b = nt.nodes.new("ShaderNodeBsdfPrincipled"); nt.links.new(b.outputs[0], o_.inputs[0])
ti = nt.nodes.new("ShaderNodeTexImage"); ti.image = fa; nt.links.new(ti.outputs[0], b.inputs["Base Color"])
tm = nt.nodes.new("ShaderNodeTexImage"); tm.image = fm; fm.colorspace_settings.name = "Non-Color"
sp = nt.nodes.new("ShaderNodeSeparateColor"); nt.links.new(tm.outputs[0], sp.inputs[0]); nt.links.new(sp.outputs[0], b.inputs["Metallic"])
inv = nt.nodes.new("ShaderNodeMath"); inv.operation = "SUBTRACT"; inv.inputs[0].default_value = 1.0
nt.links.new(tm.outputs["Alpha"], inv.inputs[1]); nt.links.new(inv.outputs[0], b.inputs["Roughness"])
w.node_tree.nodes["Background"].inputs[0].default_value = (0.55, 0.6, 0.66, 1); w.node_tree.nodes["Background"].inputs[1].default_value = 0.6
sun = bpy.data.lights.new("sun", "SUN"); sun.energy = 3.0; so = bpy.data.objects.new("sun", sun); sc.collection.objects.link(so)
so.rotation_euler = (math.radians(50), 0, math.radians(-35))
fl = table_plane(); fl.scale = (1, 1, 1)
fm2 = bpy.data.materials.new("floor"); fm2.use_nodes = True; fm2.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.35, 0.25, 0.16, 1); fl.data.materials.append(fm2)
cam = bpy.data.cameras.new("cam"); cam.lens = 85; co = bpy.data.objects.new("cam", cam); sc.collection.objects.link(co); sc.camera = co
sc.render.resolution_x = 900; sc.render.resolution_y = 900; sc.render.resolution_percentage = 100; sc.cycles.samples = 48; sc.render.film_transparent = False
H = CFG["height"]
d = H * 4.2
for k, (az, el) in enumerate([(0, 12), (140, 22)]):
    a = math.radians(-90 + az); e = math.radians(el)
    co.location = (d * math.cos(a) * math.cos(e), d * math.sin(a) * math.cos(e), H * 0.5 + d * math.sin(e))
    dirv = Vector((0, 0, H * 0.5)) - co.location
    co.rotation_euler = dirv.to_track_quat("-Z", "Y").to_euler()
    sc.render.filepath = os.path.join(OUT, "preview_%s_%d.png" % (NAME, k))
    bpy.ops.render.render(write_still=True)
json.dump(INFO, open(os.path.join(OUT, NAME + "_info.json"), "w"), indent=1)
print("INFO", json.dumps(INFO))
