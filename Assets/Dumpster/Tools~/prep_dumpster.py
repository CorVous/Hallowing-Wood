# Dumpster (12-11): "Dumpster" by jacobsiepker (Blend Swap 17893, CC BY 3.0). Keeps only the dumpster mesh ("Cube"; the
# floors and the hidden spare are dropped), scales it to 0.75 (2.1 x 1.2 x 1.5 m), puts its origin at the bottom centre,
# and exports stage/Models/dumpster.fbx. Textures (PIL, 1024): albedo = base colour x AO with the two brand/recycling
# stickers painted out from the plain paint beside them; normal as is; ms = R metallic 0, G AO, A smoothness (1-rough).
# Textures: prep_dumpster_tex.py. Run: blender -b --factory-startup src/Dumpster.blend --python prep_dumpster.py
import bpy, os
here = os.path.dirname(bpy.data.filepath); out = os.path.join(here, '..', 'stage')
for o in list(bpy.data.objects):
    if o.name != 'Cube': bpy.data.objects.remove(o)
o = bpy.data.objects['Cube']; o.name = 'dumpster'; o.data.name = 'dumpster'
bpy.context.view_layer.objects.active = o; o.select_set(True)
o.scale = (0.75, 0.75, 0.75); bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
me = o.data; xs = [v.co.x for v in me.vertices]; ys = [v.co.y for v in me.vertices]; zs = [v.co.z for v in me.vertices]
c = ((min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2, min(zs))
for v in me.vertices: v.co.x -= c[0]; v.co.y -= c[1]; v.co.z -= c[2]
print('size', round(max(xs) - min(xs), 3), round(max(ys) - min(ys), 3), round(max(zs) - min(zs), 3), 'faces', len(me.polygons))
bpy.ops.export_scene.fbx(filepath=os.path.join(out, 'Models', 'dumpster.fbx'), use_selection=True, apply_scale_options='FBX_SCALE_UNITS',
    axis_forward='-Z', axis_up='Y', mesh_smooth_type='FACE', use_mesh_modifiers=True, bake_space_transform=True, add_leaf_bones=False, path_mode='STRIP', embed_textures=False)
print('done')
