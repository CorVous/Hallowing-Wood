import bpy, sys, os, bmesh
from mathutils import Vector
MD = r"D:\VRChat Worlds\Campsite\Unity\Assets\Buildings\Models"
out = open(sys.argv[sys.argv.index('--') + 1], 'w')
for name in ['06_worn_shed','07_old_wooden_shed','18_scandi_log_cabin','19_log_cabin','21_old_forest_hut','22_abandoned_hut','36_caretaker_shack']:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=os.path.join(MD, name, name + '.fbx'))
    A = 0; C = Vector((0,0,0)); lo = Vector((1e9,)*3); hi = Vector((-1e9,)*3)
    for o in bpy.data.objects:
        if o.type != 'MESH': continue
        if name == '36_caretaker_shack' and o.name in ('Object_8', 'Icosphere'): continue   # dropped in the scene
        bm = bmesh.new(); bm.from_mesh(o.data); bm.transform(o.matrix_world); bmesh.ops.triangulate(bm, faces=bm.faces)
        for f in bm.faces:
            a = f.calc_area(); A += a; C += f.calc_center_median() * a
        for v in bm.verts: lo = Vector(map(min, lo, v.co)); hi = Vector(map(max, hi, v.co))
    C /= A
    print(f'{name}: lo ({lo.x:.4f}f, {lo.y:.4f}f, {lo.z:.4f}f) hi ({hi.x:.4f}f, {hi.y:.4f}f, {hi.z:.4f}f) centroid ({C.x:.4f}f, {C.y:.4f}f, {C.z:.4f}f)', file=out)
out.close()
