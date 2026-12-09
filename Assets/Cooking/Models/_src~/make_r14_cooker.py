# Rice cooker game asset from Blend Swap #29091 "National cooker" by biwochan (CC BY 4.0), Blender 4.5:
#   blender -b <National_cooker.blend from blendswap.com/blend/29091> --factory-startup --python make_r14_cooker.py -- <out dir>
# Writes <out>/ricecooker.fbx (Form0 > cooker_body, cooker_panel, cooker_lid, cooker_rice; metres, base on z = 0, body
# axis on the origin, panel toward +x; FBX -Z forward, Y up as the kitchen's other foods), <out>/ricecooker_body_albedo.png
# (1024, enamel / plastic / steel colours with baked AO), <out>/ricecooker_body_mg.png (R metallic, A smoothness) and
# preview renders. The CAD-from-STL parts: GN auto-smooth applied, faces nobody can see deleted (hidden inner shells, the
# pot below the rice), faces seen only from behind flipped, open sheets seen from both sides doubled (never see-through),
# coplanar fans dissolved and the rest collapse-decimated, one shared UV atlas. The separate lift-off lid leans against
# the cooker's back on its rim (the original has no hinge). The logo plate is left plain steel (no brand on it).
import bpy, bmesh, sys, os, math, json
from mathutils import Vector, Matrix
from mathutils.bvhtree import BVHTree

OUT = sys.argv[sys.argv.index("--") + 1:][0]
os.makedirs(OUT, exist_ok=True)
INFO = {}
RZ = 0.160          # rice surface at the pot wall (the dome rises 8 mm more in the middle)

# ------------------------------------------------------------------------------------------------- flatten the source
for o in list(bpy.data.objects):
    if o.type != "MESH": bpy.data.objects.remove(o)
dg = bpy.context.evaluated_depsgraph_get()
src = {}
for o in list(bpy.data.objects):
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg))
    me.transform(o.matrix_world)
    n = bpy.data.objects.new(o.name + "_m", me); bpy.context.scene.collection.objects.link(n)
    src[o.name] = n
for nm in list(src):
    o = bpy.data.objects[nm]; bpy.data.objects.remove(o)
for nm, o in src.items(): o.name = nm
for me in list(bpy.data.meshes):
    if me.users == 0: bpy.data.meshes.remove(me)

def tris_of(o): return sum(len(p.vertices) - 2 for p in o.data.polygons)
INFO["source_tris"] = sum(tris_of(o) for o in bpy.data.objects)

# ------------------------------------------------------------------------------------------------- our materials
#            name        albedo sRGB         metal smooth
PAL = {"enamel": ((236, 229, 210), 0.0, 0.62), "plastic": ((30, 30, 32), 0.0, 0.45), "pot": ((196, 198, 201), 0.75, 0.55),
       "steel": ((205, 207, 210), 0.8, 0.72), "chrome": ((226, 228, 232), 0.9, 0.88), "glass": ((44, 50, 54), 0.0, 0.94),
       "seal": ((36, 34, 34), 0.0, 0.22), "rice": ((245, 243, 236), 0.0, 0.4)}
MAP = {"White_paint": "enamel", "Black_plastic": "plastic", "Aluminium": "pot", "StainlessSteel": "steel", "Plated_chrome": "chrome",
       "Glass-Clear": "glass", "Logo": "steel"}
def lin(c): return tuple(((x / 255) / 12.92 if x / 255 <= 0.04045 else ((x / 255 + 0.055) / 1.055) ** 2.4) for x in c)
MATS = {}
for k, (c, mt, sm) in PAL.items():
    m = bpy.data.materials.new("rc_" + k); m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]; b.inputs["Base Color"].default_value = lin(c) + (1,)
    b.inputs["Metallic"].default_value = mt; b.inputs["Roughness"].default_value = 1 - sm
    MATS[k] = m
for o in bpy.data.objects:
    names = [MAP.get(s.material.name if s.material else "", "enamel") for s in o.material_slots] or ["enamel"]
    o.data.materials.clear()
    for k in names: o.data.materials.append(MATS[k])

GROUPS = {"cooker_body": ["Cooker", "Cooker.001", "Inner_container", "Inner_container.001", "Leg", "Body_handle"],
          "cooker_panel": ["Connector_panel", "Power_connectors", "Switch", "Logo_plate"],
          "cooker_lid": ["Cover", "Cover.001", "Cover_glass_panel", "Cover_handle", "Cover_handle-2"]}
for g, ns in GROUPS.items():
    for n in ns: assert n in bpy.data.objects, n

# the lid's seal: the steel lid's outer rim band where it sits in the pot -> dark seal, split off into its own object so
# decimation keeps its edge clean
for n in ("Cover", "Cover.001"):
    o = bpy.data.objects[n]
    bm = bmesh.new(); bm.from_mesh(o.data)
    # the bottom lip (all of it below 19.65 cm) and, underneath, the inner skirt it presses into the pot with
    if n == "Cover": band = [f for f in bm.faces if all(v.co.z < 0.1965 for v in f.verts)]
    else: band = [f for f in bm.faces if all(math.hypot(v.co.x, v.co.y) > 0.0895 for v in f.verts)]
    me2 = bpy.data.meshes.new(n + "_seal"); bm2 = bmesh.new()
    vm = {}
    for f in band:
        vs = []
        for v in f.verts:
            if v not in vm: vm[v] = bm2.verts.new(v.co)
            vs.append(vm[v])
        try: bm2.faces.new(vs)
        except ValueError: pass
    bm2.to_mesh(me2); bm2.free()
    bmesh.ops.delete(bm, geom=band, context="FACES"); bm.to_mesh(o.data); bm.free()
    so = bpy.data.objects.new(n + "_seal", me2); bpy.context.scene.collection.objects.link(so); me2.materials.append(MATS["seal"])
    GROUPS["cooker_lid"].append(so.name)

# merge split vertices (CAD/STL)
for o in bpy.data.objects:
    bm = bmesh.new(); bm.from_mesh(o.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)
    bm.to_mesh(o.data); bm.free()

# ------------------------------------------------------------------------------------------------- the rice
def bvh_of(objs):
    vs, ps = [], []
    for o in objs:
        base = len(vs); vs += [v.co.copy() for v in o.data.vertices]
        ps += [[base + i for i in p.vertices] for p in o.data.polygons]
    return BVHTree.FromPolygons(vs, ps, epsilon=0.0)

body_objs = [bpy.data.objects[n] for n in GROUPS["cooker_body"]]
bb = bvh_of(body_objs)
radii = []
for k in range(24):
    a = k / 24 * 2 * math.pi
    hit = bb.ray_cast(Vector((0, 0, RZ)), Vector((math.cos(a), math.sin(a), 0)))
    if hit[0] is not None: radii.append(hit[3])
POT_R = min(radii)
INFO["pot_r_at_rice"] = round(POT_R, 4)
top_hits = [bb.ray_cast(Vector((0.08 * math.cos(a), 0.08 * math.sin(a), 0.4)), Vector((0, 0, -1))) for a in (0, 1.5, 3, 4.5)]
INFO["pot_floor_or_rim_z_at_r0.08"] = [round(h[0].z, 4) if h[0] else None for h in top_hits]

bm = bmesh.new(); uv = bm.loops.layers.uv.new("UVMap")
SEG, NR = 32, 4; RR = POT_R + 0.0015
rings = []
for i in range(NR):
    s = 1 - i / NR
    rings.append([bm.verts.new((RR * s * math.cos(k / SEG * 2 * math.pi), RR * s * math.sin(k / SEG * 2 * math.pi), RZ + 0.008 * (1 - s * s))) for k in range(SEG)])
ctr = bm.verts.new((0, 0, RZ + 0.008))
def ruv(v): return (0.5 + 0.5 * v.co.x / RR * 1.6, 0.5 + 0.5 * v.co.y / RR * 1.6)
for i in range(NR - 1):
    for k in range(SEG):
        k2 = (k + 1) % SEG
        f = bm.faces.new((rings[i][k], rings[i][k2], rings[i + 1][k2], rings[i + 1][k]))
for k in range(SEG):
    bm.faces.new((rings[NR - 1][k], rings[NR - 1][(k + 1) % SEG], ctr))
bmesh.ops.triangulate(bm, faces=bm.faces)
for f in bm.faces:
    f.normal_update()
    if f.normal.z < 0: f.normal_flip()
    for l in f.loops: l[uv].uv = ruv(l.vert)
me = bpy.data.meshes.new("cooker_rice"); bm.to_mesh(me); bm.free()
for p in me.polygons: p.use_smooth = True
rice = bpy.data.objects.new("cooker_rice", me); bpy.context.scene.collection.objects.link(rice); me.materials.append(MATS["rice"])

# ------------------------------------------------------------------------------------------------- visibility: cull / flip / double
def fib_dirs(n):
    out = []; g = math.pi * (3 - math.sqrt(5))
    for i in range(n):
        z = 1 - 2 * (i + 0.5) / n; r = math.sqrt(1 - z * z); out.append(Vector((r * math.cos(g * i), r * math.sin(g * i), z)))
    return out
DIRS = fib_dirs(220)
TABLE = None
def table_plane():
    me = bpy.data.meshes.new("table"); s = 2.0
    me.from_pydata([(-s, -s, -0.0005), (s, -s, -0.0005), (s, s, -0.0005), (-s, s, -0.0005)], [], [(0, 1, 2, 3)])
    o = bpy.data.objects.new("table", me); bpy.context.scene.collection.objects.link(o); return o

DOUBLE = {}
def visibility(objs, occluders, delete=True, double=True, tag=""):
    """per face: rays out over each side's hemisphere that escape (cf front, cb back). Nobody sees it -> deleted; seen
    mostly from behind -> flipped; well seen from both sides (an open sheet) -> doubled later (after the AO bake, so the
    copy does not shade its twin). A few rays leaking through CAD gaps do not count."""
    tree = bvh_of(objs + occluders)
    stats = {"kept": 0, "flipped": 0, "deleted": 0, "doubled": 0}
    for o in objs:
        bm = bmesh.new(); bm.from_mesh(o.data); bm.faces.ensure_lookup_table()
        dele, flip, dup = [], [], []
        for f in bm.faces:
            if f.calc_area() < 1e-12: dele.append(f); continue
            c = f.calc_center_median(); n = f.normal
            cnt = [0, 0]
            for si, sg in enumerate((1.0, -1.0)):
                start = c + n * (sg * 2.5e-4)
                for d in DIRS:
                    if sg * d.dot(n) < 0.12: continue
                    if tree.ray_cast(start, d, 5.0)[0] is None: cnt[si] += 1
            cf, cb = cnt
            if cf == 0 and cb == 0 and delete:
                # hidden at its middle: try its corners and edge middles too (a big CAD triangle may poke out of hiding)
                pts = [v.co.lerp(c, 0.04) for v in f.verts] + [((e.verts[0].co + e.verts[1].co) / 2).lerp(c, 0.04) for e in f.edges]
                seen = False
                for q in pts:
                    for sg in (1.0, -1.0):
                        start = q + n * (sg * 2.5e-4)
                        for d in DIRS:
                            if sg * d.dot(n) < 0.12: continue
                            if tree.ray_cast(start, d, 5.0)[0] is None: seen = True; break
                        if seen: break
                    if seen: break
                if not seen: dele.append(f)
            elif cf == 0 and cb == 0: pass
            elif min(cf, cb) >= 8: dup.append(f)
            elif cb >= 3 and cb > 2 * cf: flip.append(f)
        for f in flip: f.normal_flip()
        stats["flipped"] += len(flip)
        if double: DOUBLE[o.name] = [f.index for f in dup]; stats["doubled"] += len(dup)
        if delete:
            stats["deleted"] += len(dele)
            bmesh.ops.delete(bm, geom=dele, context="FACES")
        bm.to_mesh(o.data); bm.free(); o.data.update()
        stats["kept"] += len(o.data.polygons)
    INFO["vis_" + tag] = stats
    print("VIS", tag, stats)

def apply_double(o):
    idx = set(DOUBLE.get(o.name, []))
    if not idx: return
    bm = bmesh.new(); bm.from_mesh(o.data); bm.faces.ensure_lookup_table()
    r = bmesh.ops.duplicate(bm, geom=[bm.faces[i] for i in idx])
    bmesh.ops.reverse_faces(bm, faces=[g for g in r["geom"] if isinstance(g, bmesh.types.BMFace)])
    bm.to_mesh(o.data); bm.free()

TABLE = table_plane()
bodyp = [bpy.data.objects[n] for n in GROUPS["cooker_body"] + GROUPS["cooker_panel"]]
lidp = [bpy.data.objects[n] for n in GROUPS["cooker_lid"]]
visibility(bodyp, [rice, TABLE], delete=True, double=False, tag="body_pass1")
visibility(lidp, [], delete=True, double=False, tag="lid_pass1")
for o in bodyp + lidp:
    if len(o.data.polygons) == 0: print("EMPTIED", o.name)

# ------------------------------------------------------------------------------------------------- decimate
TARGET = {"Cooker": 900, "Inner_container": 900, "Inner_container.001": 300, "Leg": 220, "Body_handle": 420,
          "Connector_panel": 420, "Power_connectors": 110, "Cover": 480, "Cover.001": 300, "Cover_glass_panel": 160,
          "Cover_handle": 320, "Cover_handle-2": 150, "Cover_seal": 120, "Cover.001_seal": 80}
def sel_only(objs):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs: o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
for g, ns in GROUPS.items():
    objs = [bpy.data.objects[n] for n in ns if len(bpy.data.objects[n].data.polygons)]
    for o in objs:   # coplanar CAD fans -> ngons -> triangles
        bm = bmesh.new(); bm.from_mesh(o.data)
        bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(1.0), verts=bm.verts, edges=bm.edges, delimit={"MATERIAL", "NORMAL"})
        bmesh.ops.triangulate(bm, faces=bm.faces, quad_method="BEAUTY", ngon_method="BEAUTY")
        bm.to_mesh(o.data); bm.free()
    tot = sum(tris_of(o) for o in objs)
    for o in objs:
        t = tris_of(o); want = TARGET.get(o.name, t)
        if t > want * 1.05:
            m = o.modifiers.new("dec", "DECIMATE"); m.decimate_type = "COLLAPSE"; m.ratio = want / t; m.use_collapse_triangulate = True
            sel_only([o]); bpy.ops.object.modifier_apply(modifier=m.name)
    # one object per group
    sel_only(objs); bpy.ops.object.join(); j = bpy.context.view_layer.objects.active; j.name = g; j.data.name = g
    bm = bmesh.new(); bm.from_mesh(j.data); bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=2e-5); bm.to_mesh(j.data); bm.free()

body, panel, lid = bpy.data.objects["cooker_body"], bpy.data.objects["cooker_panel"], bpy.data.objects["cooker_lid"]
# second pass on the low poly: flip what decimation turned round, double open sheets seen from both sides
visibility([body, panel], [rice, TABLE], delete=False, double=True, tag="body_pass2")
visibility([lid], [], delete=False, double=True, tag="lid_pass2")
for o in (body, panel, lid):
    sel_only([o]); bpy.ops.object.shade_smooth_by_angle(angle=math.radians(38), keep_sharp_edges=True)

# ------------------------------------------------------------------------------------------------- the lid off, leaning on the cooker's back
# turn it on its edge (handle away from the cooker, its underside toward it), 15 degrees off upright, rim on the table
lc = Vector((0, 0, 0.207))
lid.data.transform(Matrix.Translation(-lc))
lid.data.transform(Matrix.Rotation(math.radians(-75), 4, "Y"))
zmin = min(v.co.z for v in lid.data.vertices); lid.data.transform(Matrix.Translation((0, 0, -zmin)))
bt = bvh_of([body]); lo_x, hi_x = -0.6, 0.0   # the lid's x offset: far behind -> touching
def touching(dx):
    lid.data.transform(Matrix.Translation((dx, 0, 0)))
    t = bvh_of([lid]); hit = len(bt.overlap(t)) > 0
    # within 2 mm counts as touching too
    if not hit:
        for v in list(lid.data.vertices)[::3]:
            r = bt.find_nearest(v.co, 0.002)
            if r[0] is not None: hit = True; break
    lid.data.transform(Matrix.Translation((-dx, 0, 0)))
    return hit
for _ in range(30):
    mid = (lo_x + hi_x) / 2
    if touching(mid): hi_x = mid
    else: lo_x = mid
lid.data.transform(Matrix.Translation((lo_x, 0, 0)))
INFO["lid_x_shift"] = round(lo_x, 4)

# ------------------------------------------------------------------------------------------------- UVs: one atlas for body, panel and lid
parts = [body, panel, lid]
sel_only(parts)
for o in parts:
    while o.data.uv_layers: o.data.uv_layers.remove(o.data.uv_layers[0])
    o.data.uv_layers.new(name="UVMap")
bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.uv.smart_project(angle_limit=math.radians(60), island_margin=0.004, area_weight=0.0, correct_aspect=True, scale_to_bounds=False)
bpy.ops.uv.select_all(action="SELECT")
bpy.ops.uv.pack_islands(udim_source="CLOSEST_UDIM", rotate=True, margin=0.004)
bpy.ops.object.mode_set(mode="OBJECT")

# ------------------------------------------------------------------------------------------------- bake: albedo (with soft AO), metallic/smoothness
sc = bpy.context.scene
sc.render.engine = "CYCLES"; sc.cycles.device = "CPU"; sc.cycles.samples = 64
w = bpy.data.worlds.new("W"); sc.world = w; w.use_nodes = True; w.node_tree.nodes["Background"].inputs[0].default_value = (1, 1, 1, 1)
w.light_settings.distance = 0.06
N = 1024
def new_img(name, alpha=False, data=False):
    im = bpy.data.images.new(name, N, N, alpha=alpha, float_buffer=False)
    if data: im.colorspace_settings.name = "Non-Color"
    return im
def set_bake_target(img, emit_fn):
    """every atlas material: emission = emit_fn(key) (or untouched for AO), image node active"""
    for k, m in MATS.items():
        if k == "rice": continue
        nt = m.node_tree
        tn = nt.nodes.get("bake_img") or nt.nodes.new("ShaderNodeTexImage"); tn.name = "bake_img"; tn.image = img
        nt.nodes.active = tn
        b = nt.nodes["Principled BSDF"]
        if emit_fn is not None:
            b.inputs["Emission Color"].default_value = emit_fn(k) + (1,); b.inputs["Emission Strength"].default_value = 1.0
def bake(kind, img, emit_fn=None):
    set_bake_target(img, emit_fn)
    sel_only(parts)
    bpy.ops.object.bake(type=kind, margin=6, use_clear=True, use_selected_to_active=False)

alb = new_img("alb"); bake("EMIT", alb, lambda k: lin(PAL[k][0]))
# AO with the rice, the table and the leaning lid in place
ao = new_img("ao", data=True)
sel_only(parts + [rice, TABLE])
for k, m in MATS.items():
    b = m.node_tree.nodes["Principled BSDF"]; b.inputs["Emission Strength"].default_value = 0.0
sc.cycles.samples = 128
set_bake_target(ao, None); sel_only(parts)
for o in (rice, TABLE): o.hide_render = False
bpy.ops.object.bake(type="AO", margin=6, use_clear=True)
mt = new_img("metal", data=True); sc.cycles.samples = 1; bake("EMIT", mt, lambda k: (PAL[k][1],) * 3)
sm = new_img("smooth", data=True); bake("EMIT", sm, lambda k: (PAL[k][2],) * 3)

import numpy as np
def px(im): return np.array(im.pixels[:], dtype=np.float32).reshape(N, N, 4)
A, O, M_, S = px(alb), px(ao), px(mt), px(sm)
def to_srgb(x): return np.where(x <= 0.0031308, x * 12.92, 1.055 * np.power(np.clip(x, 0, 1), 1 / 2.4) - 0.055)
a_lin = A[..., :3]   # emission bake writes linear values
ao_k = 0.55 + 0.45 * np.clip(O[..., :1], 0, 1)
out = np.concatenate([to_srgb(a_lin * ao_k), np.ones((N, N, 1), np.float32)], -1)
fa = bpy.data.images.new("ricecooker_body_albedo", N, N); fa.pixels = out.ravel().tolist()
fa.filepath_raw = os.path.join(OUT, "ricecooker_body_albedo.png"); fa.file_format = "PNG"; fa.save()
mg = np.concatenate([M_[..., :1], O[..., :1], np.zeros((N, N, 1), np.float32), S[..., :1]], -1)
fm = bpy.data.images.new("ricecooker_body_mg", N, N, alpha=True); fm.colorspace_settings.name = "Non-Color"; fm.pixels = mg.ravel().tolist()
fm.filepath_raw = os.path.join(OUT, "ricecooker_body_mg.png"); fm.file_format = "PNG"; fm.save()

# ------------------------------------------------------------------------------------------------- export
for o in parts: apply_double(o)
for o in parts:   # one material slot per part (the atlas), rice keeps its own
    o.data.materials.clear(); o.data.materials.append(bpy.data.materials.get("ricecooker") or bpy.data.materials.new("ricecooker"))
rice.data.materials.clear(); rice.data.materials.append(bpy.data.materials.get("rice") or bpy.data.materials.new("rice"))
bpy.data.objects.remove(TABLE)
f0 = bpy.data.objects.new("Form0", None); sc.collection.objects.link(f0)
for o in parts + [rice]: o.parent = f0
bpy.ops.object.select_all(action="DESELECT")
for o in [f0] + parts + [rice]: o.select_set(True)
path = os.path.join(OUT, "ricecooker.fbx")
bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={"EMPTY", "MESH"}, apply_scale_options="FBX_SCALE_ALL",
                         axis_forward="-Z", axis_up="Y", mesh_smooth_type="OFF", path_mode="STRIP", use_mesh_modifiers=True, add_leaf_bones=False)
for o in parts + [rice]:
    ws = [v.co for v in o.data.vertices]
    INFO[o.name] = {"tris": tris_of(o), "lo": [round(min(v[i] for v in ws), 4) for i in range(3)], "hi": [round(max(v[i] for v in ws), 4) for i in range(3)]}
INFO["total_tris"] = sum(INFO[o.name]["tris"] for o in parts + [rice])
INFO["rice_top_z"] = RZ + 0.008; INFO["rice_r"] = round(RR, 4)
json.dump(INFO, open(os.path.join(OUT, "cooker_info.json"), "w"), indent=1)
print("INFO", json.dumps(INFO))
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, "ricecooker_game.blend"))
