# Canned-sardine game asset from Cor's CC0 scan "Sardine (Sardinops melanostictus)" (sardine.glb), Blender 4.5:
#   blender -b --factory-startup --python make_r14_sardine.py -- <sardine.glb (Sketchfab c62e1491ce5144358bacb09b9b539177)> <out dir> [length m] [tris]
# The whole fish (the scan reads as a sardine with its head on; heads off would need a cut face the scan does not have),
# scaled to <length> (default 9.2 cm), lying on its side (the kitchen's convention: Form0 > fish, length along x, back to
# belly along y, base on z = 0; FBX -Z forward, Y up). The colour chart cube is dropped. Low poly by collapse decimation,
# the dorsal fin trimmed off (three fish lie side by side in the tin; it would stick into the next one), new UVs,
# albedo + tangent-space normal (OpenGL, as Unity) baked from the 480k-vertex scan at 1024 px.
import bpy, bmesh, sys, os, math, json
from mathutils import Vector, Matrix

a = sys.argv[sys.argv.index("--") + 1:]
GLB, OUT = a[0], a[1]
LENGTH = float(a[2]) if len(a) > 2 else 0.092
TRIS = int(a[3]) if len(a) > 3 else 1300
os.makedirs(OUT, exist_ok=True)
INFO = {}
for o in list(bpy.data.objects): bpy.data.objects.remove(o)
bpy.ops.import_scene.gltf(filepath=GLB)
parts = [o for o in bpy.data.objects if o.type == "MESH" and o.name != "Object_4"]   # Object_4: the colour chart
for o in bpy.data.objects:
    if o not in parts: bpy.data.objects.remove(o)
for o in parts:
    o.data.transform(o.matrix_world); o.parent = None; o.matrix_world = Matrix.Identity(4)
bpy.ops.object.select_all(action="DESELECT")
for o in parts: o.select_set(True)
bpy.context.view_layer.objects.active = parts[0]; bpy.ops.object.join()
hi = bpy.context.view_layer.objects.active; hi.name = "scan"
bm = bmesh.new(); bm.from_mesh(hi.data); bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-4); bm.to_mesh(hi.data); bm.free()
INFO["scan_tris"] = len(hi.data.polygons)

# scan frame: head at -x, tail at +x, back +z, sides +-y. Lying on its side: sides -> up/down (rotate x +90: back -> -y)
vs = [v.co for v in hi.data.vertices]
lo_ = Vector([min(v[i] for v in vs) for i in range(3)]); hi_ = Vector([max(v[i] for v in vs) for i in range(3)])
s = LENGTH / (hi_.x - lo_.x)
ctr = (lo_ + hi_) / 2
M = Matrix.Rotation(math.radians(90), 4, "X") @ Matrix.Scale(s, 4) @ Matrix.Translation(-ctr)
hi.data.transform(M)
vs = [v.co for v in hi.data.vertices]
zmin = min(v.z for v in vs); cy = (min(v.y for v in vs) + max(v.y for v in vs)) / 2
hi.data.transform(Matrix.Translation((0, -cy, -zmin)))
def to_new(x, z_back):   # scan (x, z) -> new frame (x, y)
    p = M @ Vector((x, 0, z_back)); return p.x, p.y - cy
INFO["scale"] = s

# ------------------------------------------------------------------------------------------------- low poly
lo = hi.copy(); lo.data = hi.data.copy(); lo.name = "fish"; bpy.context.scene.collection.objects.link(lo)
m = lo.modifiers.new("dec", "DECIMATE"); m.decimate_type = "COLLAPSE"; m.ratio = (TRIS * 1.08) / len(lo.data.polygons); m.use_collapse_triangulate = True
bpy.ops.object.select_all(action="DESELECT"); lo.select_set(True); bpy.context.view_layer.objects.active = lo
bpy.ops.object.modifier_apply(modifier="dec")
# dorsal fin off: scan x -0.6..1.3, any face reaching 1.0 above the scan's axis (the back line is at ~0.9 there; the fin
# rises to 1.8) -> in the new frame: y beyond that line (the back is -y)
xa, yb = to_new(-0.6, 1.0); xb, _ = to_new(1.3, 1.0)
x0, x1 = min(xa, xb), max(xa, xb)
bm = bmesh.new(); bm.from_mesh(lo.data)
back_sign = -1.0
cut = [f for f in bm.faces if x0 <= f.calc_center_median().x <= x1 and any(v.co.y * back_sign > yb * back_sign for v in f.verts)]
bmesh.ops.delete(bm, geom=cut, context="FACES")
loose = [v for v in bm.verts if not v.link_faces]; bmesh.ops.delete(bm, geom=loose, context="VERTS")
edges = [e for e in bm.edges if e.is_boundary]
bmesh.ops.holes_fill(bm, edges=edges, sides=64)
bmesh.ops.triangulate(bm, faces=bm.faces)
bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
bm.to_mesh(lo.data); bm.free()
INFO["dorsal_cut_faces"] = len(cut)
for p in lo.data.polygons: p.use_smooth = True
INFO["tris"] = len(lo.data.polygons)
# fins: keep their edges from smoothing into the body
bpy.ops.object.shade_smooth_by_angle(angle=math.radians(60), keep_sharp_edges=True)

# UVs
while lo.data.uv_layers: lo.data.uv_layers.remove(lo.data.uv_layers[0])
lo.data.uv_layers.new(name="UVMap")
bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.uv.smart_project(angle_limit=math.radians(70), island_margin=0.006, area_weight=0.0, correct_aspect=True, scale_to_bounds=False)
bpy.ops.uv.pack_islands(rotate=True, rotate_method="ANY", shape_method="CONCAVE", margin=0.006)
bpy.ops.object.mode_set(mode="OBJECT")
# the islands are long and pack into a tall strip: stretch u to fill the square (more texels across the fish)
uvl = lo.data.uv_layers[0].data
umax = max(l.uv.x for l in uvl); vmax = max(l.uv.y for l in uvl)
for l in uvl: l.uv = (l.uv.x * 0.995 / umax, l.uv.y * 0.995 / vmax)
INFO["uv_stretch"] = [round(0.995 / umax, 3), round(0.995 / vmax, 3)]

# ------------------------------------------------------------------------------------------------- bake from the scan
sc = bpy.context.scene; sc.render.engine = "CYCLES"; sc.cycles.device = "CPU"; sc.cycles.samples = 4
mat = bpy.data.materials.new("sardine"); mat.use_nodes = True; lo.data.materials.clear(); lo.data.materials.append(mat)
N = 1024
def bake(kind, colorspace, **kw):
    img = bpy.data.images.new("b_" + kind, N, N, alpha=False); img.colorspace_settings.name = colorspace
    nt = mat.node_tree; t = nt.nodes.get("bake") or nt.nodes.new("ShaderNodeTexImage"); t.name = "bake"; t.image = img; nt.nodes.active = t
    bpy.ops.object.select_all(action="DESELECT"); hi.select_set(True); lo.select_set(True); bpy.context.view_layer.objects.active = lo
    bpy.ops.object.bake(type=kind, use_selected_to_active=True, cage_extrusion=0.002, max_ray_distance=0.0, margin=8, use_clear=True, **kw)
    return img
# the scan's materials are unlit (KHR_materials_unlit): bake their texture straight through an emission shader
for hm in hi.data.materials:
    nt = hm.node_tree
    tex = max((n for n in nt.nodes if n.type == "TEX_IMAGE" and n.image), key=lambda n: n.image.size[0] * n.image.size[1])
    em = nt.nodes.new("ShaderNodeEmission"); out = nt.nodes.new("ShaderNodeOutputMaterial")
    nt.links.new(tex.outputs[0], em.inputs[0]); nt.links.new(em.outputs[0], out.inputs[0]); nt.nodes.active = out; out.is_active_output = True
    for n in nt.nodes:
        if n.type == "OUTPUT_MATERIAL" and n != out: n.is_active_output = False
alb = bake("EMIT", "sRGB")
alb.filepath_raw = os.path.join(OUT, "sardine_albedo.png"); alb.file_format = "PNG"; alb.save()
nrm = bake("NORMAL", "Non-Color", normal_space="TANGENT")
nrm.filepath_raw = os.path.join(OUT, "sardine_normal.png"); nrm.file_format = "PNG"; nrm.save()

# ------------------------------------------------------------------------------------------------- export
bpy.data.objects.remove(hi)
t = mat.node_tree.nodes.get("bake"); t.image = alb
mat.node_tree.links.new(t.outputs[0], mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"])
f0 = bpy.data.objects.new("Form0", None); sc.collection.objects.link(f0); lo.parent = f0
bpy.ops.object.select_all(action="DESELECT"); f0.select_set(True); lo.select_set(True)
bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, "sardine.fbx"), use_selection=True, object_types={"EMPTY", "MESH"}, apply_scale_options="FBX_SCALE_ALL",
                         axis_forward="-Z", axis_up="Y", mesh_smooth_type="OFF", path_mode="STRIP", use_mesh_modifiers=True, add_leaf_bones=False)
vs = [v.co for v in lo.data.vertices]
INFO["size"] = [round(max(v[i] for v in vs) - min(v[i] for v in vs), 4) for i in range(3)]
INFO["final_tris"] = len(lo.data.polygons)
json.dump(INFO, open(os.path.join(OUT, "sardine_info.json"), "w"), indent=1)
print("INFO", json.dumps(INFO))
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, "sardine_game.blend"))
