"""Blender 4.5: import "Esky Cooler" (rileylane, CC-BY 4.0) from ../src/esky_cooler.glb, one mesh, pivot at the bottom
centre, longest side along X scaled to LEN m, export ../stage/Models/esky_cooler.fbx and a preview ../preview.png.
Run: blender -b --factory-startup -P prep_cooler.py"""
import bpy, os, math, sys
from mathutils import Vector
LEN = 0.80   # a 70 qt family chest cooler is about 0.8 m long
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..'))
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=os.path.join(ROOT, 'src', 'esky_cooler.glb'))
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
ob.name = ob.data.name = 'esky_cooler'
vs = [v.co for v in ob.data.vertices]
mn = Vector((min(v.x for v in vs), min(v.y for v in vs), min(v.z for v in vs))); mx = Vector((max(v.x for v in vs), max(v.y for v in vs), max(v.z for v in vs)))
size = mx - mn
print('[cooler] raw size', tuple(round(c, 3) for c in size), 'tris', sum(len(p.vertices) - 2 for p in ob.data.polygons))
s = LEN / max(size.x, size.y)
off = Vector(((mn.x + mx.x) / 2, (mn.y + mx.y) / 2, mn.z))
rot90 = size.y > size.x
for v in ob.data.vertices:
    c = (v.co - off) * s
    v.co = Vector((-c.y, c.x, c.z)) if rot90 else c
ob.data.update()
vs = [v.co for v in ob.data.vertices]
print('[cooler] final size', [round(max(v[i] for v in vs) - min(v[i] for v in vs), 3) for i in range(3)])
ob.data.materials.clear(); ob.data.materials.append(bpy.data.materials.new('esky_cooler'))
bpy.ops.export_scene.fbx(filepath=os.path.join(ROOT, 'stage', 'Models', 'esky_cooler.fbx'), use_selection=False, object_types={'MESH'},
                         bake_space_transform=True, apply_scale_options='FBX_SCALE_UNITS', mesh_smooth_type='FACE', add_leaf_bones=False, path_mode='STRIP')
# preview with the source textures
m = ob.data.materials[0]; m.use_nodes = True; nt = m.node_tree; bsdf = nt.nodes['Principled BSDF']
img = nt.nodes.new('ShaderNodeTexImage'); img.image = bpy.data.images.load(os.path.join(ROOT, 'src', 'img0.jpg')); nt.links.new(img.outputs[0], bsdf.inputs['Base Color'])
sc = bpy.context.scene; sc.render.engine = 'BLENDER_EEVEE_NEXT'; sc.render.resolution_x, sc.render.resolution_y = 1000, 700
cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera = cam
cam.location = (1.3, -1.2, 0.95); cam.rotation_euler = (math.radians(62), 0, math.radians(47))
sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN')); sun.data.energy = 4; sun.rotation_euler = (0.6, 0.2, 0.8); sc.collection.objects.link(sun)
sc.world = bpy.data.worlds.new('w'); sc.world.use_nodes = True; sc.world.node_tree.nodes['Background'].inputs[1].default_value = 1.0
sc.render.filepath = os.path.join(ROOT, 'preview.png'); bpy.ops.render.render(write_still=True)
