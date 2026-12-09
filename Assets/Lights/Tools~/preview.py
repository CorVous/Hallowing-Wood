# workbench preview of the exported FBX files side by side (front = Unity -Z... camera looks along Blender +Y)
import bpy, sys, os, math
argv = sys.argv[sys.argv.index("--") + 1:]
OUT = argv[0]
for o in list(bpy.data.objects): bpy.data.objects.remove(o)
x = 0
for f, s in (("light_hurricane.fbx", 10), ("light_streetlamp.fbx", 1)):
    bpy.ops.import_scene.fbx(filepath=os.path.join(OUT, f))
    for o in bpy.context.selected_objects: o.scale = (s, s, s); o.location.x = x
    x += 2
cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam")); bpy.context.scene.collection.objects.link(cam)
cam.location = (1, -9, 2); cam.rotation_euler = (math.radians(85), 0, 0); bpy.context.scene.camera = cam
sc = bpy.context.scene; sc.render.engine = "BLENDER_WORKBENCH"; sc.render.resolution_x = 800; sc.render.resolution_y = 600
sc.display.shading.light = "STUDIO"; sc.display.shading.color_type = "MATERIAL"
sc.render.filepath = os.path.join(OUT, "preview.png"); bpy.ops.render.render(write_still=True)
