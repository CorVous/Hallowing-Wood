# OS3A avatar-garden Bridge01 (CC0, Polygonal Mind) -> Unity FBX + PNG maps. Long axis -> +Z, base at y=0, centred.
import bpy, sys, os
a = sys.argv[sys.argv.index("--") + 1:]; src, outdir = a[0], a[1]
for o in list(bpy.data.objects): bpy.data.objects.remove(o)
bpy.ops.import_scene.gltf(filepath=src)
ms = [o for o in bpy.data.objects if o.type == "MESH"]
for o in ms:
    o.data = o.data.copy(); o.data.transform(o.matrix_world); o.parent = None; o.matrix_world.identity()
with bpy.context.temp_override(active_object=ms[0], selected_editable_objects=ms, object=ms[0]):
    bpy.ops.object.join()
o = ms[0]; o.name = "os3a_bridge01"
vs = [v.co for v in o.data.vertices]
mn = [min(v[i] for v in vs) for i in range(3)]; mx = [max(v[i] for v in vs) for i in range(3)]
print("BOUNDS", mn, mx)
cx = (mn[0]+mx[0])/2; cy = (mn[1]+mx[1])/2
for v in o.data.vertices: v.co.x -= cx; v.co.y -= cy; v.co.z -= mn[2]
for im in bpy.data.images:
    if im.size[0] > 0 and im.name.endswith(("Albedo", "Normal", "Metallic")):
        im.filepath_raw = os.path.join(outdir, im.name + ".png"); im.file_format = "PNG"; im.save()
for s in o.material_slots:
    if s.material: s.material.name = s.material.name.split(".")[0]
bpy.ops.object.select_all(action="DESELECT"); o.select_set(True)
bpy.ops.export_scene.fbx(filepath=os.path.join(outdir, "os3a_bridge01.fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y", mesh_smooth_type="FACE", path_mode="STRIP")
print("DONE", [s.material.name for s in o.material_slots if s.material])
