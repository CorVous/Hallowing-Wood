import bpy, sys, os, bmesh
MD = r"D:\VRChat Worlds\Campsite\Unity\Assets\Buildings\Models"
a = sys.argv[sys.argv.index('--') + 1:]
out = open(a[0], 'w')
for spec in a[1:]:
    name, obj = spec.split(':')
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=os.path.join(MD, name, name + '.fbx'))
    o = bpy.data.objects[obj]
    bm = bmesh.new(); bm.from_mesh(o.data); bm.transform(o.matrix_world)
    seen = set()
    for f in bm.faces:
        if f.index in seen: continue
        stack = [f]; isl = []
        while stack:
            x = stack.pop()
            if x.index in seen: continue
            seen.add(x.index); isl.append(x)
            for e in x.edges:
                for y in e.link_faces:
                    if y.index not in seen: stack.append(y)
        vs = [v.co for x in isl for v in x.verts]
        print(f"{name}/{obj}: x {min(v.x for v in vs):.2f}..{max(v.x for v in vs):.2f} y {min(v.y for v in vs):.2f}..{max(v.y for v in vs):.2f} z {min(v.z for v in vs):.2f}..{max(v.z for v in vs):.2f}", file=out)
out.close()
