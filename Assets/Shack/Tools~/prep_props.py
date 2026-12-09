"""Blender -b -P prep_props.py -- srcdir outdir key=folder:maxtris ... : Poly Haven glTF (or a .glb) -> one joined mesh,
transforms applied, origin at the bottom centre, decimated to maxtris, FBX (Unity axes as prep_buildings.py) +
<key>.json (materials -> texture files, size). Textures are converted by prep_tex.py afterwards."""
import bpy, sys, os, json, glob
from mathutils import Vector

a = sys.argv[sys.argv.index('--') + 1:]
SRC, OUT = a[0], a[1]
for spec in a[2:]:
    key, rest = spec.split('='); folder, maxtris = rest.split(':'); maxtris = int(maxtris)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    d = os.path.join(SRC, folder)
    f = (glob.glob(os.path.join(d, '*.gltf')) + glob.glob(os.path.join(d, '*.glb')))[0]
    bpy.ops.import_scene.gltf(filepath=f)
    meshes = [o for o in bpy.data.objects if o.type == 'MESH']
    for o in bpy.data.objects: o.select_set(False)
    for o in meshes: o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    # unparent keeping transforms, then join and apply
    bpy.ops.object.parent_clear(type='CLEAR_KEEP_TRANSFORM')
    if len(meshes) > 1: bpy.ops.object.join()
    o = bpy.context.view_layer.objects.active
    for x in list(bpy.data.objects):
        if x != o: bpy.data.objects.remove(x, do_unlink=True)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    me = o.data
    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    if tris > maxtris:
        m = o.modifiers.new('dec', 'DECIMATE'); m.ratio = maxtris / tris; m.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier='dec')
    tris2 = sum(len(p.vertices) - 2 for p in o.data.polygons)
    vs = [v.co for v in o.data.vertices]
    lo = Vector((min(v.x for v in vs), min(v.y for v in vs), min(v.z for v in vs)))
    hi = Vector((max(v.x for v in vs), max(v.y for v in vs), max(v.z for v in vs)))
    c = Vector(((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, lo.z))
    for v in o.data.vertices: v.co -= c
    o.name = key; o.data.name = key
    mats = {}
    gl = json.load(open(f)) if f.endswith('.gltf') else None
    for i, s in enumerate(o.material_slots):
        mn = s.material.name if s.material else f'm{i}'
        ent = {'slot': i}
        if gl:
            for gm in gl.get('materials', []):
                if gm.get('name') == mn:
                    def img(texinfo):
                        if not texinfo: return None
                        return os.path.basename(gl['images'][gl['textures'][texinfo['index']]['source']]['uri'])
                    pbr = gm.get('pbrMetallicRoughness', {})
                    ent['diff'] = img(pbr.get('baseColorTexture')); ent['nor'] = img(gm.get('normalTexture'))
                    ent['arm'] = img(pbr.get('metallicRoughnessTexture'))
                    ent['color'] = pbr.get('baseColorFactor'); ent['alpha'] = gm.get('alphaMode')
        if s.material: s.material.name = f'{key}_{i}'
        mats[f'{key}_{i}'] = ent
    od = os.path.join(OUT, key); os.makedirs(od, exist_ok=True)
    bpy.ops.export_scene.fbx(filepath=os.path.join(od, key + '.fbx'), use_selection=False, object_types={'MESH'},
                             bake_space_transform=True, apply_scale_options='FBX_SCALE_UNITS', path_mode='STRIP', mesh_smooth_type='FACE')
    size = hi - lo
    json.dump({'key': key, 'source': folder, 'size_blender_xyz': [round(size.x, 4), round(size.y, 4), round(size.z, 4)],
               'tris_source': tris, 'tris': tris2, 'materials': mats}, open(os.path.join(od, key + '.json'), 'w'), indent=1)
    print(f"PROP {key}: {size.x:.3f} x {size.y:.3f} x {size.z:.3f} m (w x d x h), tris {tris} -> {tris2}, mats {list(mats)}")
