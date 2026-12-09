"""Blender -b -P islands.py -- out.txt model : connected mesh islands (by shared vertices) with bbox and face count,
listing the ones that could be a door leaf / door relief (0.5..1.3 wide, 1.0..2.4 tall, thin). Also the wall-ish ones."""
import bpy, sys, os, bmesh
from mathutils import Vector
MD = r"D:\VRChat Worlds\Campsite\Unity\Assets\Buildings\Models"
a = sys.argv[sys.argv.index('--') + 1:]
out = open(a[0], 'w')
def P(*x): print(*x, file=out); out.flush()
for name in a[1:]:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=os.path.join(MD, name, name + '.fbx'))
    for o in bpy.data.objects:
        if o.type != 'MESH': continue
        bm = bmesh.new(); bm.from_mesh(o.data); bm.transform(o.matrix_world)
        bm.verts.ensure_lookup_table()
        # merge-by-distance islands: union-find on positions rounded to 1 mm
        parent = list(range(len(bm.verts)))
        def f(i):
            while parent[i] != i: parent[i] = parent[parent[i]]; i = parent[i]
            return i
        key = {}
        for v in bm.verts:
            k = tuple(round(c, 3) for c in v.co)
            if k in key: parent[f(v.index)] = f(key[k])
            else: key[k] = v.index
        for e in bm.edges: parent[f(e.verts[0].index)] = f(e.verts[1].index)
        isl = {}
        for fc in bm.faces:
            r = f(fc.verts[0].index); isl.setdefault(r, []).append(fc)
        P(f"===== {name} / {o.name}: {len(isl)} islands, {len(bm.faces)} faces")
        rows = []
        for r, fs in isl.items():
            vs = [v.co for fc in fs for v in fc.verts]
            lo = Vector((min(v.x for v in vs), min(v.y for v in vs), min(v.z for v in vs)))
            hi = Vector((max(v.x for v in vs), max(v.y for v in vs), max(v.z for v in vs)))
            s = hi - lo
            rows.append((lo, hi, s, len(fs)))
        for lo, hi, s, n in sorted(rows, key=lambda t: -t[2].z * max(t[2].x, t[2].y)):
            w = max(s.x, s.y); th = min(s.x, s.y)
            tag = 'DOOR?' if 0.45 < w < 1.4 and 0.9 < s.z < 2.5 and th < 0.25 else ''
            if tag or s.z > 1.5 or n > 200:
                P(f"  {tag:5s} faces {n:5d} min({lo.x:.2f},{lo.y:.2f},{lo.z:.2f}) max({hi.x:.2f},{hi.y:.2f},{hi.z:.2f}) size({s.x:.2f},{s.y:.2f},{s.z:.2f})")
out.close()
