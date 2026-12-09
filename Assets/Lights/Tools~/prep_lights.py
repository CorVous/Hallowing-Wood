# Prepares Poly Haven "Lantern 01" (hurricane lantern) and "Street Lamp 01" for Assets/Lights: bakes transforms,
# decimates the body (glass and bulb kept), puts the pivot at the base centre, exports FBX + a JSON report of key
# points in Unity coordinates. Usage: blender -b --factory-startup --python prep_lights.py -- <dl dir> <out dir>
# Axis (same as campfire kit prep_kit.py): Blender (x, y, z) shows in Unity as (-x, z, -y).
import bpy, sys, os, json
from mathutils import Matrix, Vector

argv = sys.argv[sys.argv.index("--") + 1:]
DL, OUT = argv[0], argv[1]
os.makedirs(OUT, exist_ok=True)
PH = os.path.join(DL, "polyhaven", "models")
report = {}

def U(v): return [round(-v.x, 4), round(v.z, 4), round(-v.y, 4)]
def tris(o): return sum(len(p.vertices) - 2 for p in o.data.polygons)

def load(path):
    for o in list(bpy.data.objects): bpy.data.objects.remove(o)
    bpy.ops.import_scene.gltf(filepath=path)
    ms = [o for o in bpy.data.objects if o.type == "MESH"]
    for o in ms:
        o.data = o.data.copy(); o.data.transform(o.matrix_world); o.parent = None; o.matrix_world = Matrix.Identity(4)
    for o in [o for o in bpy.data.objects if o.type != "MESH"]: bpy.data.objects.remove(o)
    return ms

def bounds(objs, mat=None):
    vs = [v.co for o in objs for v in o.data.vertices if mat is None or o.material_slots[0].material.name == mat]
    return Vector([min(v[i] for v in vs) for i in range(3)]), Vector([max(v[i] for v in vs) for i in range(3)])

def mat_bounds(o, matname):
    idx = [i for i, s in enumerate(o.material_slots) if s.material and s.material.name == matname]
    vs = set()
    for p in o.data.polygons:
        if p.material_index in idx: vs.update(p.vertices)
    cs = [o.data.vertices[i].co for i in vs]
    return Vector([min(v[i] for v in cs) for i in range(3)]), Vector([max(v[i] for v in cs) for i in range(3)])

def join(objs, name):
    root = objs[0]
    if len(objs) > 1:
        with bpy.context.temp_override(active_object=root, selected_editable_objects=objs, object=root):
            bpy.ops.object.join()
    root.name = name; root.data.name = name
    return root

def decimate_mat(o, keep, target):
    # decimate only the faces whose material is not in keep: vertex group on the kept faces, protected
    n = tris(o)
    keepIdx = [i for i, s in enumerate(o.material_slots) if s.material and s.material.name in keep]
    keepT = sum(len(p.vertices) - 2 for p in o.data.polygons if p.material_index in keepIdx)
    if n - keepT <= target: return
    vg = o.vertex_groups.new(name="body")
    body = set()
    for p in o.data.polygons:
        if p.material_index not in keepIdx: body.update(p.vertices)
    kept = set()
    for p in o.data.polygons:
        if p.material_index in keepIdx: kept.update(p.vertices)
    vg.add(list(body - kept), 1.0, "REPLACE")
    m = o.modifiers.new("dec", "DECIMATE"); m.ratio = target / (n - keepT); m.use_collapse_triangulate = True
    m.vertex_group = "body"
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg)); o.modifiers.clear(); o.data = me
    o.vertex_groups.clear()

def export(o, name, **points):
    o.data.name = o.name
    for x in bpy.data.objects: x.select_set(x is o)
    bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, name + ".fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
                             mesh_smooth_type="FACE", add_leaf_bones=False, bake_anim=False, path_mode="STRIP", object_types={"MESH"}, bake_space_transform=True)
    mn, mx = bounds([o])
    rep = {"tris": tris(o), "min": U(Vector((mx.x, mx.y, mn.z))), "max": U(Vector((mn.x, mn.y, mx.z))),
           "materials": [s.material.name for s in o.material_slots]}
    for k, v in points.items(): rep[k] = U(v) if isinstance(v, Vector) else v
    report[name] = rep
    print("ITEM", name, json.dumps(rep))

# ---- hurricane lantern: base centre at 0; light at the glass centre; handle top reported ----------------------
o = join(load(os.path.join(PH, "Lantern_01", "Lantern_01_2k.gltf")), "light_hurricane")
mn, mx = bounds([o]); c = (mn + mx) / 2
o.data.transform(Matrix.Translation((-c.x, -c.y, -mn.z)))
decimate_mat(o, {"Lantern_01_glass"}, 7000)
gmn, gmx = mat_bounds(o, "Lantern_01_glass"); mn, mx = bounds([o])
export(o, "light_hurricane", light=(gmn + gmx) / 2, glass_r=round((gmx.x - gmn.x) / 2, 4), top=Vector((0, 0, mx.z)))

# ---- street lamp: base centre at 0; light at the bulb ------------------------------------------------------------
o = join(load(os.path.join(PH, "street_lamp_01", "street_lamp_01_2k.gltf")), "light_streetlamp")
mn, mx = bounds([o])
o.data.transform(Matrix.Translation((0, 0, -mn.z)))
decimate_mat(o, {"street_lamp_01_glass", "street_lamp_01_bulb"}, 5000)
bmn, bmx = mat_bounds(o, "street_lamp_01_bulb"); gmn, gmx = mat_bounds(o, "street_lamp_01_glass")
export(o, "light_streetlamp", light=(bmn + bmx) / 2, glass_min=Vector((gmx.x, gmx.y, gmn.z)), glass_max=Vector((gmn.x, gmn.y, gmx.z)))

json.dump(report, open(os.path.join(OUT, "lights_report.json"), "w"), indent=1)
