import bpy, sys, os, bmesh
MD = r"D:\VRChat Worlds\Campsite\Unity\Assets\Buildings\Models"
a = sys.argv[sys.argv.index('--') + 1:]
out = open(a[0], 'w')
for spec in a[1:]:
    name, obj, axis, lo, hi = spec.split(':'); axis = int(axis); lo = float(lo); hi = float(hi)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=os.path.join(MD, name, name + '.fbx'))
    o = bpy.data.objects[obj]
    bm = bmesh.new(); bm.from_mesh(o.data); bm.transform(o.matrix_world)
    uv = bm.loops.layers.uv.active
    print(f"== {name}/{obj} faces with all verts at axis{axis} in [{lo},{hi}]  matrix {[list(map(lambda v: round(v,3), r)) for r in o.matrix_world]}", file=out)
    for f in bm.faces:
        if all(lo <= v.co[axis] <= hi for v in f.verts):
            print(f"  f{f.index} n({f.normal.x:.2f},{f.normal.y:.2f},{f.normal.z:.2f}) " + ' '.join(f"({l.vert.co.x:.2f},{l.vert.co.y:.2f},{l.vert.co.z:.2f}|{l[uv].uv.x:.3f},{l[uv].uv.y:.3f})" for l in f.loops), file=out)
out.close()
