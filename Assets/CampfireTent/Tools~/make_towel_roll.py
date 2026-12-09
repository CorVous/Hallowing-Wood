# Kitchen roll for the campfire kit, modelled here (replaces the rescaled Base Mesh toilet roll): 12 cm x 24 cm paper
# roll on a brown cardboard core (inner radius 19 mm, wall 1.5 mm). Same objects and materials as before so
# CampfireSetup keeps working: "paper" (slots: paper, cardboard_inner) and "core" (cardboard_inner).
# UVs follow towel_textures.py's paper_roll atlas: the outside on v 0.5..1 (u once around), both ends on the end disc
# (u,v 0..0.5, the bottom mirrored and turned so the spiral does not repeat). The core is UV'd in metres / 0.2 like
# the old smart_uv(…, 0.2) so cardboard004 keeps its scale.
# Usage: blender -b --factory-startup --python make_towel_roll.py -- <out dir> [preview textures dir]
# Axis: exported like prep_kit.py (forward -Z, up Y, bake_space_transform); Unity CampfireImport bakes the axis.
import bpy, bmesh, sys, os, math, json
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:]
OUT = argv[0]; os.makedirs(OUT, exist_ok=True)
H, RO, RC_IN, RC_OUT = 0.24, 0.06, 0.019, 0.0205
SEG = 48
bpy.ops.wm.read_factory_settings(use_empty=True)

def new_obj(name, bm, mats):
    me = bpy.data.meshes.new(name); bm.to_mesh(me); bm.free()
    for m in mats: me.materials.append(m)
    for p in me.polygons: p.use_smooth = True
    o = bpy.data.objects.new(name, me); bpy.context.scene.collection.objects.link(o)
    return o

def mat(name):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name); m.use_nodes = True; return m
M_PAPER, M_CARD = mat("paper"), mat("cardboard_inner")
M_CORE = mat("cardboard_core")      # its own material object: a shared one made the FBX list cardboard before paper on "paper"

def mark_sharp(bm, deg):
    for e in bm.edges:
        lf = e.link_faces
        if len(lf) == 2 and (lf[0].material_index != lf[1].material_index or e.calc_face_angle(0) > math.radians(deg)): e.smooth = False

# ---- paper: a slightly barrelled outside, ends a touch concave and rounded at the rim, the bore (hidden by the core)
bm = bmesh.new(); uvl = bm.loops.layers.uv.new("UVMap")
def face(pts, uvs, m):
    f = bm.faces.new([bm.verts.new(p) for p in pts]); f.material_index = m
    for l, t in zip(f.loops, uvs): l[uvl].uv = t
    return f
rows = [(0.0, RO - 0.0012), (0.0025, RO - 0.0002), (0.06, RO), (0.12, RO + 0.0004), (0.18, RO), (H - 0.0025, RO - 0.0002), (H, RO - 0.0012)]
def ang(j): return 2 * math.pi * j / SEG
for j in range(SEG):
    for k in range(len(rows) - 1):
        (z0, r0), (z1, r1) = rows[k], rows[k + 1]
        a0, a1 = ang(j), ang(j + 1)
        pts = [Vector((math.cos(a0) * r0, math.sin(a0) * r0, z0)), Vector((math.cos(a1) * r0, math.sin(a1) * r0, z0)),
               Vector((math.cos(a1) * r1, math.sin(a1) * r1, z1)), Vector((math.cos(a0) * r1, math.sin(a0) * r1, z1))]
        u0, u1 = j / SEG, (j + 1) / SEG
        face(pts, [(u0, 0.5 + 0.5 * z0 / H), (u1, 0.5 + 0.5 * z0 / H), (u1, 0.5 + 0.5 * z1 / H), (u0, 0.5 + 0.5 * z1 / H)], 0)
# ends: rings from the rim in to the core, slightly dished
ER = [(RO - 0.0012, 0.0), (0.05, -0.0006), (0.035, -0.0009), (RC_OUT, -0.0004)]
for z, top, rot in ((H, True, 0.0), (0.0, False, 2.1)):
    for j in range(SEG):
        for k in range(len(ER) - 1):
            ring = []
            for jj, (r, dz) in ((j, ER[k]), (j + 1, ER[k]), (j + 1, ER[k + 1]), (j, ER[k + 1])):
                a = ang(jj); zz = z + (dz if top else -dz)
                ua = a + rot; rr = r / RO * 0.245
                uv = (0.25 + rr * math.cos(ua), 0.25 + rr * (math.sin(ua) if top else -math.sin(ua)))
                ring.append((Vector((math.cos(a) * r, math.sin(a) * r, zz)), uv))
            if not top: ring = ring[::-1]
            face([p for p, _ in ring], [t for _, t in ring], 0)
# bore: inward-facing paper wall against the core (cardboard material, as before)
for j in range(SEG):
    a0, a1 = ang(j), ang(j + 1)
    pts = [Vector((math.cos(a0) * RC_OUT, math.sin(a0) * RC_OUT, 0.0004)), Vector((math.cos(a0) * RC_OUT, math.sin(a0) * RC_OUT, H - 0.0004)),
           Vector((math.cos(a1) * RC_OUT, math.sin(a1) * RC_OUT, H - 0.0004)), Vector((math.cos(a1) * RC_OUT, math.sin(a1) * RC_OUT, 0.0004))]
    face(pts, [(a0 * RC_OUT / 0.2, 0.0), (a0 * RC_OUT / 0.2, H / 0.2), (a1 * RC_OUT / 0.2, H / 0.2), (a1 * RC_OUT / 0.2, 0.0)], 1)
bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)
bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
# recalc on an open shell can pick the wrong side: make the outside face out
for f in bm.faces:
    c = f.calc_center_median()
    if f.material_index == 0 and math.hypot(c.x, c.y) > RO * 0.95 and f.normal.dot(Vector((c.x, c.y, 0))) < 0: f.normal_flip()
mark_sharp(bm, 35)
paper = new_obj("paper", bm, [M_PAPER, M_CARD])

# ---- core: closed cardboard tube (inner wall, outer wall, two end rims), 1 mm proud of the paper at each end
bm = bmesh.new(); uvl = bm.loops.layers.uv.new("UVMap"); CS = 32
z0, z1 = -0.0006, H + 0.0006
def cuv(a, r, z): return (a * r / 0.2, z / 0.2)
for j in range(CS):
    a0, a1 = 2 * math.pi * j / CS, 2 * math.pi * (j + 1) / CS
    def P(a, r, z): return Vector((math.cos(a) * r, math.sin(a) * r, z))
    for r, out in ((RC_OUT, True), (RC_IN, False)):
        q = [(a0, z0), (a1, z0), (a1, z1), (a0, z1)]
        if not out: q = q[::-1]
        face([P(a, r, z) for a, z in q], [cuv(a, r, z) for a, z in q], 0)
    for z, top in ((z1, True), (z0, False)):
        q = [(a0, RC_IN), (a1, RC_IN), (a1, RC_OUT), (a0, RC_OUT)]
        if not top: q = q[::-1]
        face([P(a, r, z) for a, r in q], [(0.5 + r * math.cos(a) / 0.2, 0.5 + r * math.sin(a) / 0.2) for a, r in q], 0)
bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)
bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
mark_sharp(bm, 35)
core = new_obj("core", bm, [M_CORE])

def tris(o): return sum(len(p.vertices) - 2 for p in o.data.polygons)
print("ROLLTRIS", {"paper": tris(paper), "core": tris(core)})
for o in bpy.data.objects: o.select_set(o in (paper, core)); o.data.name = o.name
bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, "kit_towel_roll.fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
                         mesh_smooth_type="FACE", add_leaf_bones=False, bake_anim=False, path_mode="STRIP", object_types={"MESH"}, bake_space_transform=True)
print("ROLLDONE", json.dumps({"core_radius": RC_IN, "outer_radius": RO, "height": H}))
