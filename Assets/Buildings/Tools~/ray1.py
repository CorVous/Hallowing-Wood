import bpy, sys, os
from mathutils import Vector
MD = r"D:\VRChat Worlds\Campsite\Unity\Assets\Buildings\Models"
a = sys.argv[sys.argv.index('--') + 1:]
out = open(a[0], 'w')
for spec in a[1:]:
    name, ox, oy, oz, dx, dy, dz = spec.split(':')
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=os.path.join(MD, name, name + '.fbx'))
    dg = bpy.context.evaluated_depsgraph_get()
    o = Vector((float(ox), float(oy), float(oz))); d = Vector((float(dx), float(dy), float(dz))).normalized()
    for i in range(6):
        hit, loc, nrm, idx, ob, m = bpy.context.scene.ray_cast(dg, o, d)
        if not hit: print(f"{spec}: #{i} nothing", file=out); break
        print(f"{spec}: #{i} {ob.name} at ({loc.x:.2f},{loc.y:.2f},{loc.z:.2f}) n({nrm.x:.2f},{nrm.y:.2f},{nrm.z:.2f})", file=out)
        o = loc + d * 0.003
out.close()
