"""Blender -b -P measure_buildings.py -- out.txt : per building FBX, parts + a top-down interior map.
Coordinates are Blender's (Z up). Each cell: floor = lowest upward surface, ceil = next surface above floor+0.3."""
import bpy, sys, os, math
from mathutils import Vector
from mathutils.bvhtree import BVHTree
import bmesh

MD = r"D:\VRChat Worlds\Campsite\Unity\Assets\Buildings\Models"
out = open(sys.argv[sys.argv.index('--') + 1], 'w')
def P(*a): print(*a, file=out); out.flush()

for name in sorted(os.listdir(MD)):
    f = os.path.join(MD, name, name + '.fbx')
    if not os.path.exists(f): continue
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=f)
    objs = [o for o in bpy.data.objects if o.type == 'MESH']
    P(f"\n===== {name}: {len(objs)} meshes")
    bm = bmesh.new()
    lo = Vector((1e9,)*3); hi = Vector((-1e9,)*3)
    for o in objs:
        me = o.evaluated_get(bpy.context.evaluated_depsgraph_get()).to_mesh()
        me.transform(o.matrix_world)
        bm.from_mesh(me)
        vs = [v.co for v in me.vertices]
        if vs:
            a = Vector((min(v.x for v in vs), min(v.y for v in vs), min(v.z for v in vs)))
            b = Vector((max(v.x for v in vs), max(v.y for v in vs), max(v.z for v in vs)))
            lo = Vector(map(min, lo, a)); hi = Vector(map(max, hi, b))
            if len(objs) <= 40 or any(k in o.name.lower() for k in ('door', 'box129', 'object095', 'object099', 'cylinder.000', 'object_8')):
                P(f"  {o.name:45s} min({a.x:.2f},{a.y:.2f},{a.z:.2f}) max({b.x:.2f},{b.y:.2f},{b.z:.2f}) v{len(vs)}")
    P(f"  ALL min({lo.x:.2f},{lo.y:.2f},{lo.z:.2f}) max({hi.x:.2f},{hi.y:.2f},{hi.z:.2f}) size {hi.x-lo.x:.2f} x {hi.y-lo.y:.2f} x {hi.z-lo.z:.2f}")
    bvh = BVHTree.FromBMesh(bm)
    step = 0.25
    nx = int((hi.x - lo.x) / step) + 1; ny = int((hi.y - lo.y) / step) + 1
    rows = []
    stats = []
    for j in range(ny - 1, -1, -1):
        row = ''
        for i in range(nx):
            x = lo.x + (i + 0.5) * step; y = lo.y + (j + 0.5) * step
            zs = []
            o = Vector((x, y, hi.z + 1)); d = Vector((0, 0, -1))
            for _ in range(30):
                h = bvh.ray_cast(o, d)
                if h[0] is None: break
                zs.append(h[0].z); o = h[0] + d * 0.002
            zs.sort()
            if not zs: row += ' '; continue
            floor = zs[0]
            ceil = next((z for z in zs if z > floor + 0.3), None)
            if ceil is None: row += '.'; continue   # only a floor (or only roof)
            clr = ceil - floor
            stats.append((x, y, floor, ceil))
            row += '#' if clr < 1.0 else ('-' if clr < 1.9 else ('o' if clr < 2.3 else 'O'))
        rows.append(row)
    P(f"  map step {step} m, x {lo.x:.2f}..{hi.x:.2f} left->right, y {hi.y:.2f} (top) .. {lo.y:.2f}; ' ' nothing, '.' one surface, '#' <1m, '-' <1.9, 'o' <2.3, 'O' >=2.3 clear")
    for r in rows: P("   |" + r + "|")
    if stats:
        fl = sorted(s[2] for s in stats); P(f"  floor z (2-surface cells): min {fl[0]:.2f} median {fl[len(fl)//2]:.2f} max {fl[-1]:.2f}")
out.close()
