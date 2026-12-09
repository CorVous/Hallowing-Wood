"""Blender -b -P rooms.py -- out.txt model:cx:cy:zguess ... : floor/ceiling at the centre, and a top-down occupancy map
(geometry between floor+0.05 and floor+1.95: '#'; open floor '.'; no floor below within 0.3: ' '). Blender coords."""
import bpy, sys, os, bmesh, math
from mathutils import Vector
from mathutils.bvhtree import BVHTree
MD = r"D:\VRChat Worlds\Campsite\Unity\Assets\Buildings\Models"
a = sys.argv[sys.argv.index('--') + 1:]
out = open(a[0], 'w')
def P(*x): print(*x, file=out); out.flush()
cache = {}
for spec in a[1:]:
    name, cx, cy, zg = spec.split(':'); cx, cy, zg = float(cx), float(cy), float(zg)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=os.path.join(MD, name, name + '.fbx'))
    bm = bmesh.new(); lo = Vector((1e9,)*3); hi = Vector((-1e9,)*3)
    for o in bpy.data.objects:
        if o.type != 'MESH': continue
        me = o.to_mesh(); me.transform(o.matrix_world); bm.from_mesh(me)
        for v in me.vertices: lo = Vector(map(min, lo, v.co)); hi = Vector(map(max, hi, v.co))
    bvh = BVHTree.FromBMesh(bm)
    h = bvh.ray_cast(Vector((cx, cy, zg + 1.0)), Vector((0, 0, -1)))
    floor = h[0].z if h[0] else 0.0
    hc = bvh.ray_cast(Vector((cx, cy, floor + 0.05)), Vector((0, 0, 1)))
    ceil = hc[0].z if hc[0] else None
    P(f"===== {name} centre ({cx},{cy}) floor {floor:.3f} ceiling {ceil if ceil is None else round(ceil,3)}")
    for hz in (0.3, 1.0, 1.7):
        ds = []
        for k in range(0, 360, 15):
            d = Vector((math.cos(math.radians(k)), math.sin(math.radians(k)), 0))
            r = bvh.ray_cast(Vector((cx, cy, floor + hz)), d)
            ds.append(f"{k}:{(r[3] if r[0] else 99):.2f}")
        P(f"  walls at +{hz}: " + ' '.join(ds))
    st = 0.1
    P(f"  map x {lo.x:.2f}..{hi.x:.2f} (left->right), y {hi.y:.2f} (top) .. {lo.y:.2f}, step {st}")
    for j in range(int((hi.y - lo.y) / st), -1, -1):
        y = lo.y + (j + 0.5) * st; row = ''
        for i in range(int((hi.x - lo.x) / st) + 1):
            x = lo.x + (i + 0.5) * st
            r = bvh.ray_cast(Vector((x, y, floor + 1.95)), Vector((0, 0, -1)), 1.9)
            if r[0] is not None: row += '#'; continue
            r2 = bvh.ray_cast(Vector((x, y, floor + 0.05)), Vector((0, 0, -1)), 0.3)
            row += '.' if r2[0] is not None else ' '
        P(f"  {y:6.2f} |{row}|")
out.close()
