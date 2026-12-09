"""Blender: import each Sketchfab glTF in ../dl, clean it, export FBX + material manifest + preview render to ../out/<name>/.
Run: blender -b -P prep_buildings.py -- [names...]"""
import bpy, os, sys, json, math
from mathutils import Vector

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..'))
DL, OUT, ACG = os.path.join(ROOT, 'dl'), os.path.join(ROOT, 'out'), os.path.join(ROOT, 'dl', 'acg')

# per-model fixes
DROP_MATS = {'22_abandoned_hut': {'Ground', 'Grass', 'Grass_PNG', 'Black'}}
SCALE = {'01_outhouse': 1.4, '37_old_shack': 130.0, '31_forest_hut_leanto': 1.4, '19_log_cabin': 0.00032}
MERGE_BY_IMAGE = {'37_old_shack'}  # many materials sharing a few textures
DOUBLE = {'22_abandoned_hut', '32_wooden_shelter', '31_forest_hut_leanto', '37_old_shack'}  # single-sided walls: add back faces
CUBE_UV = {'01_outhouse': 2.0}  # re-UV by box projection (metres per texture tile)
RETEX = {  # material -> ambientCG set (base, normal, roughness, metal)
    '01_outhouse': {
        'Pngtreevintage_timber_fence_texture_18759283': 'WoodSiding003',
        'Old_Metal': 'Rust004',
        'Corrugated_Metal_Roofs.001': 'CorrugatedSteel005',
    }
}

def acg(set_, kind):
    p = os.path.join(ACG, set_, f'{set_}_2K-JPG_{kind}.jpg')
    return p if os.path.exists(p) else None

def clear():
    bpy.ops.wm.read_factory_settings(use_empty=True)

def img_of(socket):
    """Follow links back to an Image Texture node (through normal map / separate nodes)."""
    if not socket.is_linked: return None
    n = socket.links[0].from_node
    seen = 0
    while n and seen < 6:
        if n.type == 'TEX_IMAGE' and n.image: return bpy.path.abspath(n.image.filepath) or n.image.name
        nxt = None
        for i in n.inputs:
            if i.is_linked: nxt = i.links[0].from_node; break
        n = nxt; seen += 1
    return None

def set_img(nt, bsdf, input_name, path, non_color=False, normal=False):
    tex = nt.nodes.new('ShaderNodeTexImage'); tex.image = bpy.data.images.load(path)
    if non_color: tex.image.colorspace_settings.name = 'Non-Color'
    sock = bsdf.inputs[input_name]
    for l in list(sock.links): nt.links.remove(l)
    if normal:
        nm = nt.nodes.new('ShaderNodeNormalMap'); nt.links.new(tex.outputs['Color'], nm.inputs['Color']); nt.links.new(nm.outputs['Normal'], sock)
    else:
        nt.links.new(tex.outputs['Color'], sock)

def process(name):
    clear()
    src = os.path.join(DL, name, 'scene.gltf')
    bpy.ops.import_scene.gltf(filepath=src)
    drop = DROP_MATS.get(name, set())
    for o in list(bpy.data.objects):
        if o.type == 'MESH' and any(s.material and s.material.name in drop for s in o.material_slots):
            bpy.data.objects.remove(o, do_unlink=True)
    meshes = [o for o in bpy.data.objects if o.type == 'MESH']
    # bake hierarchy transforms into meshes, drop empties
    for o in meshes:
        mw = o.matrix_world.copy(); o.parent = None; o.matrix_world = mw
    for o in list(bpy.data.objects):
        if o.type != 'MESH': bpy.data.objects.remove(o, do_unlink=True)
    bpy.ops.object.select_all(action='DESELECT')
    for o in meshes: o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    # unit fix: some exports are in centimetres
    lo = Vector((1e9,) * 3); hi = Vector((-1e9,) * 3)
    for o in meshes:
        for v in o.data.vertices:
            lo = Vector(map(min, lo, v.co)); hi = Vector(map(max, hi, v.co))
    k = SCALE.get(name, 0.01 if max(hi - lo) > 50 else 1.0)
    if k != 1.0:
        for o in meshes: o.data.transform(__import__('mathutils').Matrix.Scale(k, 4))
    if name in CUBE_UV:
        for o in meshes:
            bpy.ops.object.select_all(action='DESELECT'); o.select_set(True); bpy.context.view_layer.objects.active = o
            bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT')
            bpy.ops.uv.cube_project(cube_size=CUBE_UV[name], correct_aspect=True, clip_to_bounds=False, scale_to_bounds=False)
            bpy.ops.object.mode_set(mode='OBJECT')
    if name in DOUBLE:
        for o in meshes:
            bpy.ops.object.select_all(action='DESELECT'); o.select_set(True); bpy.context.view_layer.objects.active = o
            bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT')
            bpy.ops.mesh.duplicate(); bpy.ops.mesh.flip_normals()
            bpy.ops.object.mode_set(mode='OBJECT')
    if name in MERGE_BY_IMAGE:
        keep = {}
        for o in meshes:
            for sl in o.material_slots:
                m = sl.material; b = next((n for n in m.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'), None) if m and m.node_tree else None
                k = img_of(b.inputs['Base Color']) if b else None
                if k in keep: sl.material = keep[k]
                else: keep[k] = m
        for o in meshes:
            bpy.ops.object.select_all(action='DESELECT'); o.select_set(True); bpy.context.view_layer.objects.active = o
            bpy.ops.object.material_slot_remove_unused()
    # retexture
    for mname, set_ in RETEX.get(name, {}).items():
        m = bpy.data.materials.get(mname)
        if not m: print('!! missing material', mname); continue
        nt = m.node_tree; bsdf = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
        set_img(nt, bsdf, 'Base Color', acg(set_, 'Color'))
        set_img(nt, bsdf, 'Roughness', acg(set_, 'Roughness'), non_color=True)
        set_img(nt, bsdf, 'Normal', acg(set_, 'NormalGL'), non_color=True, normal=True)
        if acg(set_, 'Metalness'): set_img(nt, bsdf, 'Metallic', acg(set_, 'Metalness'), non_color=True)
        else:
            for l in list(bsdf.inputs['Metallic'].links): nt.links.remove(l)
            bsdf.inputs['Metallic'].default_value = 0.0
        for l in list(bsdf.inputs['Alpha'].links): nt.links.remove(l)
        bsdf.inputs['Alpha'].default_value = 1.0
        if hasattr(m, 'blend_method'): m.blend_method = 'OPAQUE'
        if hasattr(m, 'surface_render_method'): m.surface_render_method = 'DITHERED'
        m.name = f'{set_}_{mname[:12]}'
    # ground the model: bbox bottom-centre to origin
    lo = Vector((1e9,) * 3); hi = Vector((-1e9,) * 3)
    for o in meshes:
        for v in o.data.vertices:
            lo = Vector(map(min, lo, v.co)); hi = Vector(map(max, hi, v.co))
    off = Vector(((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, lo.z))
    for o in meshes: o.data.transform(__import__('mathutils').Matrix.Translation(-off))
    size = hi - lo
    od = os.path.join(OUT, name); os.makedirs(od, exist_ok=True)
    # manifest
    mats = {}
    tris = 0
    for o in meshes:
        tris += sum(len(p.vertices) - 2 for p in o.data.polygons)
        for s in o.material_slots:
            m = s.material
            if not m or m.name in mats: continue
            b = next((n for n in m.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'), None) if m.node_tree else None
            if not b: mats[m.name] = {}; continue
            mats[m.name] = dict(base=img_of(b.inputs['Base Color']), normal=img_of(b.inputs['Normal']),
                                rough=img_of(b.inputs['Roughness']), metal=img_of(b.inputs['Metallic']),
                                alpha=img_of(b.inputs['Alpha']) is not None or b.inputs['Alpha'].default_value < 1,
                                color=list(b.inputs['Base Color'].default_value),
                                rough_v=b.inputs['Roughness'].default_value, metal_v=b.inputs['Metallic'].default_value,
                                blend=getattr(m, 'blend_method', ''))
    json.dump(dict(name=name, tris=tris, size=[size.x, size.y, size.z], materials=mats), open(os.path.join(od, 'manifest.json'), 'w'), indent=1)
    bpy.ops.export_scene.fbx(filepath=os.path.join(od, name + '.fbx'), use_selection=False, object_types={'MESH'},
                             bake_space_transform=True, apply_scale_options='FBX_SCALE_UNITS', path_mode='STRIP', mesh_smooth_type='FACE')
    # preview render
    scn = bpy.context.scene
    scn.render.engine = 'BLENDER_EEVEE_NEXT' if 'BLENDER_EEVEE_NEXT' in [e.identifier for e in bpy.types.RenderSettings.bl_rna.properties['engine'].enum_items] else 'BLENDER_EEVEE'
    scn.render.resolution_x, scn.render.resolution_y = 900, 700
    world = bpy.data.worlds.new('w'); world.color = (0.55, 0.6, 0.65); scn.world = world
    sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN')); sun.data.energy = 3.5
    sun.rotation_euler = (math.radians(50), 0, math.radians(35)); scn.collection.objects.link(sun)
    r = max(size.x, size.y, size.z)
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); scn.collection.objects.link(cam); scn.camera = cam
    cam.data.lens = 35; cam.data.clip_end = 10000
    cam.location = Vector((r * 1.5, -r * 1.9, size.z * 0.5 + r * 0.8))
    tgt = Vector((0, 0, size.z * 0.45))
    cam.rotation_euler = (tgt - cam.location).to_track_quat('-Z', 'Y').to_euler()
    scn.render.filepath = os.path.join(od, 'preview.png')
    bpy.ops.render.render(write_still=True)
    print('DONE', name, 'tris', tris, 'size', [round(x, 2) for x in size], 'mats', len(mats))

names = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
names = names or sorted(d for d in os.listdir(DL) if os.path.exists(os.path.join(DL, d, 'scene.gltf')))
for n in names:
    try: process(n)
    except Exception as e:
        import traceback; traceback.print_exc(); print('FAIL', n, e)
