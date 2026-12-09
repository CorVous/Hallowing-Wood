"""Blender -b -P openings.py -- out.txt names... : per side, an elevation map of where a horizontal ray from outside gets
deeper than `deep` m past the side's outermost wall (= an opening into the building). Blender coords (Z up).
Rows: z from top; cols: along the side, left->right as seen from outside."""
import bpy, sys, os, bmesh
from mathutils import Vector
from mathutils.bvhtree import BVHTree

MD = r"D:\VRChat Worlds\Campsite\Unity\Assets\Buildings\Models"
a = sys.argv[sys.argv.index('--') + 1:]
out = open(a[0], 'w')
def P(*x): print(*x, file=out); out.flush()
for name in a[1:]:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=os.path.join(MD, name, name + '.fbx'))
    bm = bmesh.new(); lo = Vector((1e9,)*3); hi = Vector((-1e9,)*3)
    for o in bpy.data.objects:
        if o.type != 'MESH': continue
        me = o.to_mesh(); me.transform(o.matrix_world); bm.from_mesh(me)
        for v in me.vertices: lo = Vector(map(min, lo, v.co)); hi = Vector(map(max, hi, v.co))
    bvh = BVHTree.FromBMesh(bm)
    P(f"===== {name} min {tuple(round(c,2) for c in lo)} max {tuple(round(c,2) for c in hi)}")
    st = 0.1
    # side: (axis, sign of outward normal)
    for axis, sgn, label in ((1, -1, '-y'), (1, 1, '+y'), (0, -1, '-x'), (0, 1, '+x')):
        other = 1 - axis
        # find the wall's plane: median first-hit depth along the side at mid height
        u0, u1 = lo[other], hi[other]
        nu = int((u1 - u0) / st)
        rows = []
        face = hi[axis] if sgn > 0 else lo[axis]
        depths = []
        for k in range(int((hi.z - lo.z) / st) - 1, -1, -1):
            z = lo.z + (k + 0.5) * st; row = ''
            for i in range(nu):
                u = u0 + (i + 0.5) * st
                p = Vector((0, 0, z)); p[other] = u; p[axis] = face + sgn * 2
                d = Vector((0, 0, 0)); d[axis] = -sgn
                h = bvh.ray_cast(p, d)
                pen = 99 if h[0] is None else (face - h[0][axis]) * sgn * -1 * -1
                pen = 99 if h[0] is None else abs(face - h[0][axis])
                depths.append(pen)
                row += ' ' if h[0] is None else ('#' if pen < 0.4 else ('+' if pen < 1.0 else ('o' if pen < 2.0 else 'O')))
            if sgn < 0 and axis == 1: pass
            # as seen from outside: for -y side looking +y, +x is to the right; for +y, +x to the left; -x: -y right... keep raw (u increasing) and say so
            rows.append(f"{z:5.2f} |{row}|")
        P(f"  side {label}: u = {'x' if other == 0 else 'y'} from {u0:.2f} (left of text) to {u1:.2f}; '#' wall <0.4 m in, '+' <1 m, 'o' <2 m, 'O' deeper, ' ' through")
        for r in rows: P("   " + r)
out.close()
