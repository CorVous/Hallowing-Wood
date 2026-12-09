# Blender: Poly Haven namaqualand_rocks_01 (4 rocks) + namaqualand_boulders_01 (2 boulders), CC0 -> decimated whole rocks
# for the fire rings. Each rock: origin at its bottom centre, LOD0 ~640 tris, LOD1 ~200 tris. FBX, bake_space_transform.
import bpy, sys, bmesh
from mathutils import Vector
argv = sys.argv[sys.argv.index("--") + 1:]
dl, out = argv[0], argv[1]
bpy.ops.wm.read_factory_settings(use_empty=True)
sets = [("namaqualand_rocks_01", "fr_rocks_a"), ("namaqualand_boulders_01", "fr_rocks_b")]
made = []
for name, mat in sets:
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=f"{dl}/{name}/{name}_2k.gltf")
    objs = [o for o in bpy.data.objects if o not in before and o.type == 'MESH']
    for i, o in enumerate(sorted(objs, key=lambda o: o.name)):
        bpy.ops.object.select_all(action='DESELECT'); o.select_set(True); bpy.context.view_layer.objects.active = o
        o.parent = None
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
        for m in o.material_slots: m.material.name = mat
        ws = [v.co for v in o.data.vertices]
        mn = Vector((min(v.x for v in ws), min(v.y for v in ws), min(v.z for v in ws)))
        mx = Vector((max(v.x for v in ws), max(v.y for v in ws), max(v.z for v in ws)))
        piv = Vector(((mn.x + mx.x) / 2, (mn.y + mx.y) / 2, mn.z))
        for v in o.data.vertices: v.co -= piv
        bm = bmesh.new(); bm.from_mesh(o.data); bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5); bm.to_mesh(o.data); bm.free()   # weld the UV seams
        o.location = (0, 0, 0)
        tag = f"{'a' if mat.endswith('a') else 'b'}{i}"
        tris = sum(len(p.vertices) - 2 for p in o.data.polygons)
        lod1 = o.copy(); lod1.data = o.data.copy(); bpy.context.collection.objects.link(lod1)
        for ob, target, nm in ((o, 640, f"ringrock_{tag}"), (lod1, 200, f"ringrock_{tag}_lod1")):
            ob.name = nm; ob.data.name = nm
            md = ob.modifiers.new("dec", 'DECIMATE'); md.ratio = min(1.0, target / max(1, tris))
            bpy.ops.object.select_all(action='DESELECT'); ob.select_set(True); bpy.context.view_layer.objects.active = ob
            bpy.ops.object.modifier_apply(modifier="dec")
            bpy.ops.object.shade_smooth()
            # open edges after the collapse (should be none)
            bm = bmesh.new(); bm.from_mesh(ob.data); openE = sum(1 for e in bm.edges if e.is_boundary); bm.free()
            made.append(f"{nm}: {sum(len(p.vertices)-2 for p in ob.data.polygons)} tris, open edges {openE}, size {tuple(round(d,3) for d in ob.dimensions)}")
for o in list(bpy.data.objects):
    if o.type != 'MESH': bpy.data.objects.remove(o)
bpy.ops.export_scene.fbx(filepath=f"{out}/fire_ring_rocks.fbx", use_selection=False, object_types={'MESH'}, apply_scale_options='FBX_SCALE_UNITS',
                         axis_forward='-Z', axis_up='Y', bake_space_transform=True, mesh_smooth_type='FACE', path_mode='STRIP', embed_textures=False, add_leaf_bones=False, bake_anim=False)
print("MADE\n" + "\n".join(made))
