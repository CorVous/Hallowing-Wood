"""Blender 4.5: the six shell colours side by side -> ../bag_variants.png. Run after prep_bag.py."""
import bpy, os, math
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..'))
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=os.path.join(ROOT, 'stage', 'Models', 'sleeping_bag.fbx'))
src = [o for o in bpy.context.scene.objects if o.type == 'MESH'][0]
T = os.path.join(ROOT, 'stage', 'Textures')
tints = [l.split() for l in open(os.path.join(ROOT, 'tints.txt'))]
alb = bpy.data.images.load(os.path.join(T, 'bag_albedo.png'))
nrm = bpy.data.images.load(os.path.join(T, 'bag_normal.png')); nrm.colorspace_settings.name = 'Non-Color'
def mat(name, tint):
    m = bpy.data.materials.new(name); m.use_nodes = True; nt = m.node_tree; bsdf = nt.nodes['Principled BSDF']
    im = nt.nodes.new('ShaderNodeTexImage'); im.image = alb
    mix = nt.nodes.new('ShaderNodeMix'); mix.data_type = 'RGBA'; mix.blend_type = 'MULTIPLY'; mix.inputs['Factor'].default_value = 1
    A = next(i for i in mix.inputs if i.identifier == 'A_Color'); B = next(i for i in mix.inputs if i.identifier == 'B_Color'); R = next(o for o in mix.outputs if o.identifier == 'Result_Color')
    nt.links.new(im.outputs[0], A); B.default_value = (*[c ** 2.2 for c in tint], 1)   # Unity converts _Color to linear too
    nt.links.new(R, bsdf.inputs['Base Color']); bsdf.inputs['Roughness'].default_value = 0.85
    nm = nt.nodes.new('ShaderNodeTexImage'); nm.image = nrm; nn = nt.nodes.new('ShaderNodeNormalMap')
    nt.links.new(nm.outputs[0], nn.inputs[1]); nt.links.new(nn.outputs[0], bsdf.inputs['Normal'])
    return m
lining = mat('lining', (1, 1, 1))
for i, (n, *t) in enumerate(tints):
    o = src if i == 0 else src.copy()
    if i: o.data = src.data.copy(); bpy.context.scene.collection.objects.link(o)
    o.location = ((i % 3) * 1.25 - 1.25, (i // 3) * -2.3, 0); o.rotation_euler = (0, 0, 0)
    o.material_slots[0].material = lining; o.material_slots[1].material = mat(n, tuple(float(x) for x in t))
sc = bpy.context.scene; sc.render.engine = 'BLENDER_EEVEE_NEXT'; sc.render.resolution_x, sc.render.resolution_y = 1400, 1000
cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera = cam
cam.location = (0, -7.2, 5.2); cam.rotation_euler = (math.radians(50), 0, 0)
sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN')); sun.data.energy = 4; sun.rotation_euler = (0.5, 0.3, 0.6); sc.collection.objects.link(sun)
sc.world = bpy.data.worlds.new('w'); sc.world.use_nodes = True; bg = sc.world.node_tree.nodes['Background']; bg.inputs[0].default_value = (0.55, 0.6, 0.55, 1); bg.inputs[1].default_value = 0.8
sc.view_settings.view_transform = 'Standard'
sc.render.filepath = os.path.join(ROOT, 'bag_variants.png'); bpy.ops.render.render(write_still=True)
