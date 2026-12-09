import bpy, sys, os, mathutils
a = sys.argv[sys.argv.index("--") + 1:]
for o in list(bpy.data.objects): bpy.data.objects.remove(o)
bpy.ops.import_scene.gltf(filepath=a[0])
for o in list(bpy.data.objects):
    if o.type == "MESH" and "tape" not in o.name: bpy.data.objects.remove(o)
o = [x for x in bpy.data.objects if x.type == "MESH"][0]
o.data = o.data.copy(); o.data.transform(o.matrix_world); o.parent = None; o.matrix_world.identity()
vs = [v.co for v in o.data.vertices]
mn = [min(v[i] for v in vs) for i in range(3)]; mx = [max(v[i] for v in vs) for i in range(3)]
c = [(mn[i] + mx[i]) / 2 for i in range(3)]
for v in o.data.vertices: v.co -= mathutils.Vector(c)
print("TAPE size", [mx[i] - mn[i] for i in range(3)], "tris", sum(len(p.vertices) - 2 for p in o.data.polygons), "mats", [m.name for m in o.data.materials])
# label face: faces whose normal is +-Z (Blender) and largest area, report UV bounds of the top/bottom faces
import collections
for sgn in (1, -1):
    us = [] ; vs2 = []
    uvl = o.data.uv_layers.active.data
    for p in o.data.polygons:
        if p.normal.z * sgn > 0.95 and abs(p.center.z - sgn * (mx[2]-mn[2])/2) < 0.0008:
            for li in p.loop_indices: us.append(uvl[li].uv.x); vs2.append(uvl[li].uv.y)
    if us: print("FACE", sgn, "uv", min(us), max(us), min(vs2), max(vs2), "loops", len(us))
bpy.ops.object.select_all(action="DESELECT"); o.select_set(True); o.name = "cassette"
bpy.ops.export_scene.fbx(filepath=a[1], use_selection=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y", mesh_smooth_type="FACE", path_mode="STRIP")
sc = bpy.context.scene; sc.render.resolution_x = 900; sc.render.resolution_y = 600
w = bpy.data.worlds.new("w"); sc.world = w; w.color = (0.6, 0.6, 0.6)
cam = bpy.data.cameras.new("c"); cam.type = "ORTHO"; cam.ortho_scale = 0.12; cam.clip_start = 0.001; cobj = bpy.data.objects.new("c", cam); sc.collection.objects.link(cobj)
l = bpy.data.lights.new("l", "SUN"); lo = bpy.data.objects.new("l", l); sc.collection.objects.link(lo); l.energy = 4
for name, loc, rot in [("y_neg", (0, -0.2, 0), (1.5708, 0, 0)), ("y_pos", (0, 0.2, 0), (1.5708, 0, 3.14159)), ("z_pos", (0, 0, 0.2), (0, 0, 0))]:
    cobj.location = loc; cobj.rotation_euler = rot; lo.rotation_euler = rot; sc.camera = cobj
    sc.render.filepath = a[2] + "/tape_" + name + ".png"; bpy.ops.render.render(write_still=True)
