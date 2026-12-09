# Cooking test meshes from the CC0 mirror, run in Blender:
#   blender -b --factory-startup --python make_food_meshes.py -- <raw dir> <out Models dir>
# knife: The Base Mesh kitchen_knife, split into Blade/Handle materials by thickness, long axis on +X, pivot at
#        the balance point between blade and handle, lying flat.
# patty: Quaternius BurgerPatty_Raw with box-projected UVs (the original has none) for the mince texture.
# mince_lump / mince_crumb: noise-displaced icospheres (made here) for the ground-beef lump and crumbles.
import bpy, bmesh, sys, os, math, random
from mathutils import Vector, noise
a = sys.argv[sys.argv.index("--") + 1:]; RAW, OUT = a[0], a[1]

def clear():
    for o in list(bpy.data.objects): bpy.data.objects.remove(o)
    for m in list(bpy.data.meshes): bpy.data.meshes.remove(m)

def mat(name):
    return bpy.data.materials.get(name) or bpy.data.materials.new(name)

def export(o, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT"); o.select_set(True); bpy.context.view_layer.objects.active = o
    print("MESH", os.path.basename(path), sum(len(p.vertices) - 2 for p in o.data.polygons), "tris",
          [round(d, 4) for d in o.dimensions], [s.material.name for s in o.material_slots if s.material])
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, apply_scale_options="FBX_SCALE_ALL",
                             axis_forward="-Z", axis_up="Y", mesh_smooth_type="FACE", path_mode="STRIP")

def box_uv(o, scale):
    bm = bmesh.new(); bm.from_mesh(o.data); uv = bm.loops.layers.uv.verify()
    for f in bm.faces:
        n = f.normal; ax = max(range(3), key=lambda i: abs(n[i]))
        for l in f.loops:
            c = l.vert.co; u, v = [(c.y, c.z), (c.x, c.z), (c.x, c.y)][ax]
            l[uv].uv = (u / scale + 0.5, v / scale + 0.5)
    bm.to_mesh(o.data); bm.free()

def joined_import(path):
    bpy.ops.wm.obj_import(filepath=path)
    ms = [o for o in bpy.data.objects if o.type == "MESH"]
    for o in ms: o.data.transform(o.matrix_world); o.matrix_world.identity()
    if len(ms) > 1:
        with bpy.context.temp_override(active_object=ms[0], selected_editable_objects=ms, object=ms[0]): bpy.ops.object.join()
    return ms[0]

# ---- knife
clear(); o = joined_import(os.path.join(RAW, "knife", "kitchen_knife.obj")); o.name = "kitchen_knife"
me = o.data; vs = [v.co.copy() for v in me.vertices]
dims = [max(v[i] for v in vs) - min(v[i] for v in vs) for i in range(3)]
L = max(range(3), key=lambda i: dims[i]); T = min(range(3), key=lambda i: dims[i]); W = 3 - L - T
lo, hi = min(v[L] for v in vs), max(v[L] for v in vs)
# thickness per slice along the long axis; the handle is the thick end
N = 40; tmin = [9.0] * N; tmax = [-9.0] * N
for v in vs:
    k = min(N - 1, int((v[L] - lo) / (hi - lo) * N)); tmin[k] = min(tmin[k], v[T]); tmax[k] = max(tmax[k], v[T])
th = [max(0.0, tmax[k] - tmin[k]) for k in range(N)]   # empty slices count as 0
thick = max(th); handle_hi = th[N - 1] > th[0]   # which end is thicker
cut = None
order = range(N - 1, -1, -1) if handle_hi else range(N)
for k in order:
    if 0 < th[k] < thick * 0.6: cut = lo + (k + (1 if handle_hi else 0)) / N * (hi - lo); break
me.materials.clear(); me.materials.append(mat("Blade")); me.materials.append(mat("Handle"))
for p in me.polygons:
    c = p.center[L]; p.material_index = 1 if ((c > cut) if handle_hi else (c < cut)) else 0
# re-orient: long axis -> X with the blade toward +X, width -> Y, thickness -> Z (Blender up: lying flat), pivot at the cut
for v in me.vertices:
    c = v.co.copy(); x = (c[L] - cut) * (-1 if handle_hi else 1)
    v.co = Vector((x, c[W], c[T]))
zs = [v.co.z for v in me.vertices]; zmin = min(zs)
for v in me.vertices: v.co.z -= zmin
me.update(); export(o, os.path.join(OUT, "knife", "kitchen_knife.fbx"))

# ---- patty with UVs
clear(); o = joined_import(os.path.join(RAW, "patty", "BurgerPatty_Raw.obj")); o.name = "patty"
me = o.data; vs = [v.co for v in me.vertices]
cx = sum(v.x for v in vs) / len(vs); cy = sum(v.y for v in vs) / len(vs); zmin = min(v.z for v in vs)
for v in me.vertices: v.co.x -= cx; v.co.y -= cy; v.co.z -= zmin
me.materials.clear(); me.materials.append(mat("Mince"))
box_uv(o, max(o.dimensions)); me.update(); export(o, os.path.join(OUT, "beef", "patty.fbx"))

# ---- mince lump and crumb (procedural)
def lump(name, subdiv, radius, squash, amp, seed):
    clear(); bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=subdiv, radius=radius); o = bpy.context.object; o.name = name
    random.seed(seed); off = Vector((random.random() * 50, random.random() * 50, random.random() * 50))
    for v in o.data.vertices:
        n = v.co.normalized()
        d = 1 + amp * noise.noise(n * 3.2 + off) + amp * 0.5 * noise.noise(n * 9 + off)
        v.co = n * radius * d; v.co.z *= squash
    zmin = min(v.co.z for v in o.data.vertices)
    for v in o.data.vertices: v.co.z -= zmin
    o.data.materials.append(mat("Mince")); box_uv(o, radius * 2)
    o.data.update(); return o

export(lump("mince_lump", 4, 0.5, 0.75, 0.12, 1), os.path.join(OUT, "beef", "mince_lump.fbx"))
export(lump("mince_crumb", 2, 0.5, 0.8, 0.22, 2), os.path.join(OUT, "beef", "mince_crumb.fbx"))
