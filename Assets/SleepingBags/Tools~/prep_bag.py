"""Blender 4.5: import the Sketchfab glTF of "Sleeping bag" (Tactical_Gamer, CC-BY 4.0) from ../src, join it into one
mesh with two material slots (0 lining, 1 shell: faces whose UV centre falls in ../shell_mask.png, so the shell
can be tinted per colour while the lining material is shared), put the pivot at the bottom centre, report its size, export ../stage/Models/sleeping_bag.fbx
and a preview render ../bag_preview.png.  Run: blender -b --factory-startup -P prep_bag.py"""
import bpy, os, math
from mathutils import Vector
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..'))
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=os.path.join(ROOT, 'src', 'scene.gltf'))
meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
bpy.ops.object.select_all(action='DESELECT')
for o in meshes: o.select_set(True)
bpy.context.view_layer.objects.active = meshes[0]
if len(meshes) > 1: bpy.ops.object.join()
ob = bpy.context.view_layer.objects.active
bpy.ops.object.parent_clear(type='CLEAR_KEEP_TRANSFORM')
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
for o in list(bpy.context.scene.objects):
    if o != ob: bpy.data.objects.remove(o)
ob.name = ob.data.name = 'sleeping_bag'
ob.data.materials.clear()
ob.data.materials.append(bpy.data.materials.new('lining')); ob.data.materials.append(bpy.data.materials.new('shell'))
mask = bpy.data.images.load(os.path.join(ROOT, 'shell_mask.png')); W, H = mask.size; px = mask.pixels[:]
uv = ob.data.uv_layers.active.data; nshell = 0
for p in ob.data.polygons:
    u = sum(uv[i].uv.x for i in p.loop_indices) / p.loop_total; v = sum(uv[i].uv.y for i in p.loop_indices) / p.loop_total
    x = min(W - 1, max(0, int(u % 1.0 * W))); y = min(H - 1, max(0, int(v % 1.0 * H)))   # Blender pixels start bottom-left, like UV
    p.material_index = 1 if px[(y * W + x) * 4] > 0.5 else 0; nshell += p.material_index
print('[bag] shell faces', nshell, 'of', len(ob.data.polygons))
vs = [ob.matrix_world @ v.co for v in ob.data.vertices]
mn = Vector((min(v.x for v in vs), min(v.y for v in vs), min(v.z for v in vs))); mx = Vector((max(v.x for v in vs), max(v.y for v in vs), max(v.z for v in vs)))
size = mx - mn
print('[bag] raw size', tuple(round(c, 3) for c in size), 'tris', sum(len(p.vertices) - 2 for p in ob.data.polygons))
# a real rectangular bag is about 2 m long: scale so the longest side is 2.0 m
s = 2.0 / max(size.x, size.y)
off = Vector(((mn.x + mx.x) / 2, (mn.y + mx.y) / 2, mn.z))
for v in ob.data.vertices: v.co = (v.co - off) * s
ob.data.update()
vs = [v.co for v in ob.data.vertices]
print('[bag] final size', round(max(v.x for v in vs) - min(v.x for v in vs), 3), round(max(v.y for v in vs) - min(v.y for v in vs), 3), round(max(v.z for v in vs) - min(v.z for v in vs), 3))
bpy.ops.export_scene.fbx(filepath=os.path.join(ROOT, 'stage', 'Models', 'sleeping_bag.fbx'), use_selection=False, object_types={'MESH'},
                         bake_space_transform=True, apply_scale_options='FBX_SCALE_UNITS', mesh_smooth_type='FACE', add_leaf_bones=False, path_mode='STRIP')
# preview
sc = bpy.context.scene; sc.render.engine = 'BLENDER_EEVEE_NEXT'; sc.render.resolution_x, sc.render.resolution_y = 1200, 700
cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera = cam
cam.location = (2.2, -2.0, 1.6); cam.rotation_euler = (math.radians(62), 0, math.radians(47))
sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN')); sun.data.energy = 4; sun.rotation_euler = (0.6, 0.2, 0.8); sc.collection.objects.link(sun)
sc.world = bpy.data.worlds.new('w'); sc.world.use_nodes = True; sc.world.node_tree.nodes['Background'].inputs[1].default_value = 1.0
sc.render.filepath = os.path.join(ROOT, 'bag_preview.png'); bpy.ops.render.render(write_still=True)
