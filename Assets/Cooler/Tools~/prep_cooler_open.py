"""Blender 4.5: split the prepared cooler (../stage/Models/esky_cooler.fbx) into the body (mesh esky_cooler, same name so
Unity keeps the scene's reference) and the lid (mesh esky_lid, pivot on the back hinge line), export
../stage/Models/esky_cooler_open.fbx and a preview ../open_preview.png with the lid open. Lid = every loose part whose
lowest point is above the body's rim (z > LIDZ). Run: blender -b --factory-startup -P prep_cooler_open.py"""
import bpy, os, math
from mathutils import Vector, Matrix
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..'))
LIDZ = 0.2805
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=os.path.join(ROOT, 'stage', 'Models', 'esky_cooler.fbx'))
ob = [o for o in bpy.context.scene.objects if o.type == 'MESH'][0]
for o in list(bpy.context.scene.objects):
    if o != ob: bpy.data.objects.remove(o)
bpy.context.view_layer.objects.active = ob; ob.select_set(True)
bpy.ops.object.parent_clear(type='CLEAR_KEEP_TRANSFORM'); bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.separate(type='LOOSE'); bpy.ops.object.mode_set(mode='OBJECT')
parts = [o for o in bpy.context.scene.objects if o.type == 'MESH']
lid, body = [], []
for o in parts:
    z = min(v.co.z for v in o.data.vertices)
    (lid if z > LIDZ else body).append(o)
print('[open] body parts', len(body), 'lid parts', len(lid))
def join(objs, name):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs: o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    if len(objs) > 1: bpy.ops.object.join()
    o = bpy.context.view_layer.objects.active; o.name = o.data.name = name; return o
B = join(body, 'esky_cooler'); L = join(lid, 'esky_lid')
ys = [v.co.y for v in B.data.vertices]; zt = max(v.co.z for v in B.data.vertices)
hinge = Vector((0, max(ys), LIDZ))
print('[open] hinge', tuple(round(c, 4) for c in hinge), 'lid z', round(min(v.co.z for v in L.data.vertices), 4), round(max(v.co.z for v in L.data.vertices), 4))
for v in L.data.vertices: v.co -= hinge
L.location = hinge; L.data.update()
bpy.ops.object.select_all(action='SELECT')
bpy.ops.export_scene.fbx(filepath=os.path.join(ROOT, 'stage', 'Models', 'esky_cooler_open.fbx'), use_selection=False, object_types={'MESH'},
                         bake_space_transform=True, apply_scale_options='FBX_SCALE_UNITS', mesh_smooth_type='FACE', add_leaf_bones=False, path_mode='STRIP')
# preview: lid swung open about the hinge (X axis), seen from the front and above
L.rotation_euler = (math.radians(-105), 0, 0)
m = bpy.data.materials.new('pv'); m.use_nodes = True; nt = m.node_tree; bsdf = nt.nodes['Principled BSDF']
img = nt.nodes.new('ShaderNodeTexImage'); img.image = bpy.data.images.load(os.path.join(ROOT, 'src', 'img0.jpg')); nt.links.new(img.outputs[0], bsdf.inputs['Base Color'])
for o in (B, L): o.data.materials.clear(); o.data.materials.append(m)
sc = bpy.context.scene; sc.render.engine = 'BLENDER_EEVEE_NEXT'; sc.render.resolution_x, sc.render.resolution_y = 900, 700
cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera = cam
cam.location = (0.0, -1.25, 1.2); cam.rotation_euler = (math.radians(48), 0, 0)
sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN')); sun.data.energy = 3; sun.rotation_euler = (math.radians(35), 0, math.radians(20)); sc.collection.objects.link(sun)
w = bpy.data.worlds.new('w'); sc.world = w; w.use_nodes = True; w.node_tree.nodes['Background'].inputs[1].default_value = 0.8
sc.render.filepath = os.path.join(ROOT, 'open_preview.png'); bpy.ops.render.render(write_still=True)
