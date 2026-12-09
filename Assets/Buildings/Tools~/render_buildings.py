"""Blender -b -P render_buildings.py -- outdir [cutz per model as name=z ...]
Per building: a top-down ortho section (everything above cut z clipped) and four side elevations, Workbench, with a
1 m grid and axis marks. Blender coords (Z up)."""
import bpy, sys, os, math
from mathutils import Vector

MD = r"D:\VRChat Worlds\Campsite\Unity\Assets\Buildings\Models"
args = sys.argv[sys.argv.index('--') + 1:]
OUT = args[0]; os.makedirs(OUT, exist_ok=True)
CUT = {a.split('=')[0]: float(a.split('=')[1]) for a in args[1:] if '=' in a}
ONLY = [a for a in args[1:] if '=' not in a]

def setup_scene():
    sc = bpy.context.scene
    sc.render.engine = 'BLENDER_WORKBENCH'
    sc.display.shading.light = 'STUDIO'; sc.display.shading.color_type = 'RANDOM'
    sc.display.shading.show_cavity = True; sc.display.shading.show_backface_culling = False
    sc.render.resolution_x = 900; sc.render.resolution_y = 900
    sc.render.film_transparent = False
    sc.world = bpy.data.worlds.new('w') if not sc.world else sc.world
    return sc

for name in sorted(os.listdir(MD)):
    if ONLY and name not in ONLY: continue
    f = os.path.join(MD, name, name + '.fbx')
    if not os.path.exists(f) or name == '30_info_kiosk': continue
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=f)
    sc = setup_scene()
    objs = [o for o in bpy.data.objects if o.type == 'MESH']
    lo = Vector((1e9,)*3); hi = Vector((-1e9,)*3)
    for o in objs:
        for c in o.bound_box:
            w = o.matrix_world @ Vector(c); lo = Vector(map(min, lo, w)); hi = Vector(map(max, hi, w))
    # 1 m grid on the floor (z=0) as thin bars, and a red bar on +X, green on +Y
    def bar(p, s, col):
        bpy.ops.mesh.primitive_cube_add(location=p); b = bpy.context.object; b.scale = s
        m = bpy.data.materials.new('c'); m.diffuse_color = col; b.data.materials.append(m)
    for x in range(math.floor(lo.x), math.ceil(hi.x) + 1): bar((x, (lo.y+hi.y)/2, -0.01), (0.01, (hi.y-lo.y)/2+0.5, 0.005), (0.2,0.2,0.2,1))
    for y in range(math.floor(lo.y), math.ceil(hi.y) + 1): bar(((lo.x+hi.x)/2, y, -0.01), ((hi.x-lo.x)/2+0.5, 0.01, 0.005), (0.2,0.2,0.2,1))
    bar((hi.x + 0.6, 0, 0.05), (0.4, 0.05, 0.05), (1,0,0,1))   # +X marker
    bar((0, hi.y + 0.6, 0.05), (0.05, 0.4, 0.05), (0,0.8,0,1))   # +Y marker
    span = max(hi.x - lo.x, hi.y - lo.y, hi.z - lo.z) + 2
    cam = bpy.data.cameras.new('c'); cam.type = 'ORTHO'; cam.ortho_scale = span
    co = bpy.data.objects.new('cam', cam); sc.collection.objects.link(co); sc.camera = co
    cx, cy = (lo.x + hi.x) / 2, (lo.y + hi.y) / 2
    cut = CUT.get(name, lo.z + 1.7)
    views = {
        'top': ((cx, cy, cut), (0, 0, 0), 0.001),
        'front_-y': ((cx, lo.y - 10, (lo.z+hi.z)/2), (math.pi/2, 0, 0), 0.1),
        'back_+y': ((cx, hi.y + 10, (lo.z+hi.z)/2), (math.pi/2, 0, math.pi), 0.1),
        'left_-x': ((lo.x - 10, cy, (lo.z+hi.z)/2), (math.pi/2, 0, -math.pi/2), 0.1),
        'right_+x': ((hi.x + 10, cy, (lo.z+hi.z)/2), (math.pi/2, 0, math.pi/2), 0.1),
    }
    for v, (loc, rot, cs) in views.items():
        co.location = loc; co.rotation_euler = rot; cam.clip_start = cs; cam.clip_end = 100
        sc.render.filepath = os.path.join(OUT, f"{name}_{v}.png")
        bpy.ops.render.render(write_still=True)
    print("done", name, "cut", cut)
