"""Blender 4.5:  blender -b --factory-startup -P build_beds.py -- <dl_dir> <out_dir> [key ...]

Builds the five cabin beds for Campsite r32 (Cor 12-04 "vary the beds in the cabins"; the pier cabin keeps its day bed):
  bed_iron    MaintenanceShed   Poly Haven "Old Bed Frame" (rusty iron, springs dropped: under the mattress), ticking
                                mattress, grey herringbone army blanket, pillow
  bed_bunk    RangerCabin       stained-pine bunk bed, end ladder, upper guard rails, red check + olive fleece blankets
  bed_pallet  OldHut            low weathered plank platform, hessian straw-tick mattress, crumpled brown tartan blanket
  bed_log     TrailCaretaker_1  peeled-log frame bed, teal plaid wool blanket, cream sheet, pillow
  bed_cot     TrailMossHut_1    folding camp cot (olive canvas, wooden rails, X legs), folded green windowpane blanket
Everything is modelled here from primitives (no generated/AI assets) and textured with CC0 Poly Haven / ambientCG
materials from cc0.cor.home; blankets are draped by Blender's cloth simulation. Each bed is baked to ONE 1024 atlas:
<key>_albedo.png, <key>_normal.png (OpenGL tangent), <key>_rough.png, <key>_ao.png, <key>_metal.png; pack_beds.py
turns them into the Prop Fade set (_albedo.jpg, _normal.jpg, _ms.png).
Blender axes: X = the bed's length, +Y = its FRONT (the side toward the room), Z up, origin at the bottom centre.
The FBX also holds box meshes col_<n> (BoxColliders), chk_<n> (overlap-check only: legs) and mark_front (a tiny
marker at the front) so the Unity patch reads every box in the imported frame, whatever the axis conversion does."""
import bpy, bmesh, sys, os, json, math, random
from mathutils import Vector, Matrix

A = sys.argv[sys.argv.index('--') + 1:]
DL, OUT = A[0], A[1]
ONLY = set(A[2:])
os.makedirs(OUT, exist_ok=True)
RES = 1024

# ---------------------------------------------------------------------------------------------------------------------
def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'; sc.cycles.device = 'CPU'; sc.cycles.samples = 16
    sc.unit_settings.system = 'METRIC'; sc.unit_settings.scale_length = 1.0
    sc.render.bake.margin = 6

def tex_paths(key):
    d = os.path.join(DL, key, 'textures'); fs = os.listdir(d)
    def f(*subs):
        for s in subs:
            for x in fs:
                if s in x.lower(): return os.path.join(d, x)
        return None
    return f('_diff_', '_col_', '_color'), f('_nor_gl_', '_normalgl'), f('_rough_', '_roughness'), f('_arm_')

MATS = {}
def mat(name, key, tint=(1, 1, 1), metal=0.0, nstrength=1.0, rough_add=0.0, uv='tex', gray=False):
    """a Principled material from a CC0 texture set, sampled with the 'tex' UV map; Emission = metalness (baked as EMIT)"""
    if name in MATS: return MATS[name]
    m = bpy.data.materials.new(name); m.use_nodes = True
    nt = m.node_tree; N = nt.nodes; L = nt.links
    p = N['Principled BSDF']
    uvn = N.new('ShaderNodeUVMap'); uvn.uv_map = uv
    diff, nor, rough, arm = tex_paths(key)
    def img(path, color=True):
        t = N.new('ShaderNodeTexImage'); t.image = bpy.data.images.load(path, check_existing=True)
        if not color: t.image.colorspace_settings.name = 'Non-Color'
        L.new(uvn.outputs['UV'], t.inputs['Vector']); return t
    d = img(diff)
    mix = N.new('ShaderNodeMix'); mix.data_type = 'RGBA'; mix.blend_type = 'MULTIPLY'; mix.inputs['Factor'].default_value = 1.0
    if gray:
        bw = N.new('ShaderNodeRGBToBW'); L.new(d.outputs['Color'], bw.inputs['Color']); L.new(bw.outputs['Val'], mix.inputs['A'])
    else:
        L.new(d.outputs['Color'], mix.inputs['A'])
    mix.inputs['B'].default_value = (*tint, 1)
    L.new(mix.outputs['Result'], p.inputs['Base Color'])
    if nor:
        n = img(nor, False); nm = N.new('ShaderNodeNormalMap'); nm.uv_map = uv; nm.inputs['Strength'].default_value = nstrength
        L.new(n.outputs['Color'], nm.inputs['Color']); L.new(nm.outputs['Normal'], p.inputs['Normal'])
    met = None
    if arm:
        a = img(arm, False); sep = N.new('ShaderNodeSeparateColor'); L.new(a.outputs['Color'], sep.inputs['Color'])
        r_out = sep.outputs['Green']; met = sep.outputs['Blue'] if metal < 0 else None
    elif rough:
        r_out = img(rough, False).outputs['Color']
    else:
        r_out = None
    if r_out is not None:
        add = N.new('ShaderNodeMath'); add.operation = 'ADD'; add.use_clamp = True; add.inputs[1].default_value = rough_add
        L.new(r_out, add.inputs[0]); L.new(add.outputs['Value'], p.inputs['Roughness'])
    # metalness into Emission (EMIT bake); metal < 0 = from the ARM map's blue channel
    p.inputs['Emission Strength'].default_value = 1.0
    if met is not None:
        L.new(met, p.inputs['Emission Color'])
    else:
        p.inputs['Emission Color'].default_value = (max(metal, 0), max(metal, 0), max(metal, 0), 1)
    p.inputs['Metallic'].default_value = 0.0   # keep the bake's colour pass plain (metal goes in its own map)
    MATS[name] = m
    return m

def obj_from_bm(name, bm):
    me = bpy.data.meshes.new(name); bm.to_mesh(me); bm.free()
    o = bpy.data.objects.new(name, me); bpy.context.scene.collection.objects.link(o); return o

def set_mat(o, m):
    o.data.materials.clear(); o.data.materials.append(m)

def apply_all(o):
    bpy.context.view_layer.objects.active = o
    for x in bpy.context.selected_objects: x.select_set(False)
    o.select_set(True)
    for md in list(o.modifiers): bpy.ops.object.modifier_apply(modifier=md.name)

def box_uv(o, scale, along=None, grain='u', uv='tex', off=(0, 0)):
    """box mapping at a real-world scale (scale = metres per texture tile). along: the axis the grain follows on the
    side faces ('x','y','z'); grain: which texture direction the source grain runs in ('u' horizontal, 'v' vertical)"""
    me = o.data
    if uv not in me.uv_layers: me.uv_layers.new(name=uv)
    bm = bmesh.new(); bm.from_mesh(me); lay = bm.loops.layers.uv[uv]
    ax = {'x': 0, 'y': 1, 'z': 2}
    for f in bm.faces:
        n = f.normal; d = max(range(3), key=lambda i: abs(n[i]))
        plane = [i for i in range(3) if i != d]
        for l in f.loops:
            c = l.vert.co
            if along is not None and ax[along] in plane:
                a = c[ax[along]]; b = c[[i for i in plane if i != ax[along]][0]]
                u, v = (a, b) if grain == 'u' else (b, a)
            else:
                u, v = c[plane[0]], c[plane[1]]
            l[lay].uv = (u / scale + off[0], v / scale + off[1])
    bm.to_mesh(me); bm.free()

def cube(name, size, centre, m, bevel=0.0, seg=2, along=None, grain='u', scale=1.0, off=(0, 0)):
    bm = bmesh.new(); bmesh.ops.create_cube(bm, size=1.0)
    for v in bm.verts: v.co = Vector((v.co.x * size[0], v.co.y * size[1], v.co.z * size[2])) + Vector(centre)
    o = obj_from_bm(name, bm); set_mat(o, m)
    if bevel > 0:
        md = o.modifiers.new('bev', 'BEVEL'); md.width = bevel; md.segments = seg; md.limit_method = 'NONE'
        apply_all(o)
    box_uv(o, scale, along, grain, off=off)
    return o

def cyl(name, r, p0, p1, m, seg=12, scale=1.0, grain='v', caps=True, taper=1.0):
    """a log/pole between p0 and p1, UV wrapped round it (u = around, v = along when grain == 'v')"""
    p0, p1 = Vector(p0), Vector(p1); axis = (p1 - p0); Lh = axis.length; z = axis.normalized()
    x = z.orthogonal().normalized(); y = z.cross(x)
    bm = bmesh.new(); lay = bm.loops.layers.uv.new('tex')
    rings = []
    for k, (pt, rr) in enumerate(((p0, r), (p1, r * taper))):
        ring = []
        for i in range(seg + 1):
            a = 2 * math.pi * i / seg
            ring.append(bm.verts.new(pt + (x * math.cos(a) + y * math.sin(a)) * rr))
        rings.append(ring)
    circ = 2 * math.pi * r
    for i in range(seg):
        f = bm.faces.new((rings[0][i], rings[0][i + 1], rings[1][i + 1], rings[1][i]))
        for l, (ii, kk) in zip(f.loops, ((i, 0), (i + 1, 0), (i + 1, 1), (i, 1))):
            a = circ * ii / seg / scale; b = Lh * kk / scale
            l[lay].uv = (a, b) if grain == 'v' else (b, a)
    if caps:
        for k, ring in enumerate(rings):
            vs = ring[:-1] if k == 1 else list(reversed(ring[:-1]))
            f = bm.faces.new(vs)
            for l in f.loops:
                d = l.vert.co - (p0 if k == 0 else p1)
                l[lay].uv = (d.dot(x) / scale * 0.6 + 0.37, d.dot(y) / scale * 0.6 + 0.61)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)
    bm.normal_update()
    o = obj_from_bm(name, bm); set_mat(o, m)
    for p in o.data.polygons: p.use_smooth = True
    return o

def pillow(name, size, centre, m, scale=0.5, squash=0.3):
    bm = bmesh.new(); bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.subdivide_edges(bm, edges=bm.edges, cuts=5, use_grid_fill=True)
    for v in bm.verts:
        x, y, z = v.co.x * 2, v.co.y * 2, v.co.z * 2           # -1..1
        puff = (1 - x * x) * (1 - y * y)                        # 0 at the seams, 1 in the middle
        k = 1 - 0.12 * (1 - puff) * (abs(z) < 0.99)
        v.co = Vector((x * size[0] / 2 * (0.94 + 0.06 * (1 - y * y)), y * size[1] / 2 * (0.94 + 0.06 * (1 - x * x)), z * size[2] / 2 * (squash + (1 - squash) * puff))) + Vector(centre)
    o = obj_from_bm(name, bm); set_mat(o, m)
    for p in o.data.polygons: p.use_smooth = True
    box_uv(o, scale)
    return o

def mattress(name, L, W, T, z0, m, scale=0.5, lumpy=0.0, along='x', grain='u', centre=(0, 0)):
    o = cube(name, (L, W, T), (centre[0], centre[1], z0 + T / 2), m, bevel=min(0.04, T * 0.3), seg=3, along=along, grain=grain, scale=scale)
    if lumpy > 0:
        rnd = random.Random(7)
        bm = bmesh.new(); bm.from_mesh(o.data)
        bmesh.ops.subdivide_edges(bm, edges=[e for e in bm.edges if all(v.co.z > z0 + T * 0.6 for v in e.verts)], cuts=3, use_grid_fill=True)
        for v in bm.verts:
            if v.co.z > z0 + T * 0.8:
                v.co.z += lumpy * (math.sin(v.co.x * 7.3 + 1.1) * math.sin(v.co.y * 9.1) + 0.6 * math.sin(v.co.x * 17 + v.co.y * 5)) - lumpy * 0.6 * (abs(v.co.x) < 0.25)
        bm.to_mesh(o.data); bm.free()
        box_uv(o, scale, along, grain)
    for p in o.data.polygons: p.use_smooth = True
    return o

def collider(o):
    md = o.modifiers.new('col', 'COLLISION'); o.collision.thickness_outer = 0.012; o.collision.cloth_friction = 10; o.collision.damping = 0.5
    return o

def blanket(name, L, W, centre, z, m, scale, colliders, cuts=(36, 22), frames=45, rot=0.0, stiff=8, bend=0.4, mass=0.35, pin_back=False, selfcol=False):
    """a cloth sheet dropped over the bed and simulated; UVs follow the flat sheet so the pattern drapes with it"""
    bpy.ops.mesh.primitive_grid_add(x_subdivisions=cuts[0], y_subdivisions=cuts[1], size=1.0)
    o = bpy.context.active_object; o.name = name; o.data.name = name
    for v in o.data.vertices: v.co = Vector((v.co.x * L, v.co.y * W, 0))
    me = o.data; uvl = me.uv_layers.new(name='tex')
    for l in me.loops:
        c = me.vertices[l.vertex_index].co; uvl.data[l.index].uv = (c.x / scale + 0.5, c.y / scale + 0.5)
    o.rotation_euler = (0, 0, rot); o.location = (centre[0], centre[1], z)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    set_mat(o, m)
    for c in colliders: collider(c)
    cl = o.modifiers.new('cloth', 'CLOTH'); s = cl.settings
    s.quality = 14; s.mass = mass; s.tension_stiffness = stiff; s.compression_stiffness = stiff; s.shear_stiffness = stiff
    s.bending_stiffness = bend; s.air_damping = 6.0; s.tension_damping = 10; s.compression_damping = 10; s.shear_damping = 10
    cl.collision_settings.distance_min = 0.01; cl.collision_settings.use_self_collision = selfcol; cl.collision_settings.self_distance_min = 0.008; cl.collision_settings.collision_quality = 8
    if pin_back:
        vg = o.vertex_groups.new(name='pin')
        ymin = min(v.co.y for v in o.data.vertices)
        vg.add([v.index for v in o.data.vertices if v.co.y < ymin + 0.01], 1.0, 'REPLACE'); s.vertex_group_mass = 'pin'
    sc = bpy.context.scene; sc.frame_start = 1; sc.frame_end = frames
    cl.point_cache.frame_start = 1; cl.point_cache.frame_end = frames
    for f in range(1, frames + 1): sc.frame_set(f)
    apply_all(o)
    for c in colliders:
        for md in [md for md in c.modifiers if md.type == 'COLLISION']: c.modifiers.remove(md)
    for p in o.data.polygons: p.use_smooth = True
    return o

def tris_of(objs):
    return sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in objs)

# ---------------------------------------------------------------------------------------------------------------------
# the beds: each returns (render objects, blankets (solidified after the bake), colliders [(centre, size)], checks)
def bed_iron():
    path = os.path.join(DL, 'old_bed_frame', 'old_bed_frame_2k.gltf')
    bpy.ops.import_scene.gltf(filepath=path)
    fr = [o for o in bpy.data.objects if o.type == 'MESH'][0]
    for o in bpy.data.objects:
        if o.type != 'MESH': bpy.data.objects.remove(o, do_unlink=True)
    bpy.context.view_layer.objects.active = fr; fr.select_set(True)
    bpy.ops.object.parent_clear(type='CLEAR_KEEP_TRANSFORM'); bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    fr.rotation_mode = 'XYZ'
    fr.data.uv_layers[0].name = 'tex'
    # drop the spring deck (wire grid + coils, 0.46..0.52 m inside the rails): the mattress hides it
    bm = bmesh.new(); bm.from_mesh(fr.data)
    islands = []; seen = set()
    for v in bm.verts:
        if v.index in seen: continue
        stack = [v]; isl = []; seen.add(v.index)
        while stack:
            w = stack.pop(); isl.append(w)
            for e in w.link_edges:
                o2 = e.other_vert(w)
                if o2.index not in seen: seen.add(o2.index); stack.append(o2)
        islands.append(isl)
    kill = []
    for isl in islands:
        zs = [w.co.z for w in isl]; xs = [w.co.x for w in isl]; ys = [w.co.y for w in isl]
        if min(zs) > 0.455 and max(zs) < 0.525 and max(abs(x) for x in xs) < 0.41 and max(abs(y) for y in ys) < 0.935: kill += isl
    bmesh.ops.delete(bm, geom=kill, context='VERTS'); bm.to_mesh(fr.data); bm.free()
    # long axis to X, then fit the width to the old bed's 0.855 m (0.905 -> 0.85: x0.94)
    fr.rotation_euler = (0, 0, math.pi / 2); s = 0.85 / 0.905; fr.scale = (s, s, s)
    bpy.ops.object.select_all(action='DESELECT'); fr.select_set(True); bpy.context.view_layer.objects.active = fr
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    vs = [v.co for v in fr.data.vertices]
    lo = Vector((min(v.x for v in vs), min(v.y for v in vs), min(v.z for v in vs))); hi = Vector((max(v.x for v in vs), max(v.y for v in vs), max(v.z for v in vs)))
    c = Vector(((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, lo.z))
    for v in fr.data.vertices: v.co -= c
    L = hi.x - lo.x; W = hi.y - lo.y; H = hi.z - lo.z
    set_mat(fr, mat('iron', 'old_bed_frame', metal=-1))
    # the head is the TALL end (Poly Haven: +Y before the turn): find it
    head = 1 if max((v.co.z for v in fr.data.vertices if v.co.x > L / 4), default=0) > max((v.co.z for v in fr.data.vertices if v.co.x < -L / 4), default=0) else -1
    deck = 0.50 * s   # spring deck top
    inner = L - 2 * 0.07; innerW = W - 2 * 0.045
    mt = mattress('mattress', inner - 0.01, innerW - 0.01, 0.13, deck, mat('ticking', 'Fabric005', tint=(0.92, 0.95, 1.0)), scale=0.6)
    pl = pillow('pillow', (0.36, 0.58, 0.12), (head * (inner / 2 - 0.26), 0, deck + 0.13 + 0.05), mat('pillow_cream', 'terlenka', tint=(1.0, 0.98, 0.94)), scale=0.5)
    pl.rotation_euler = (0, 0, math.radians(3)); bpy.context.view_layer.objects.active = pl; apply_all(pl); bpy.ops.object.transform_apply(rotation=True)
    bl = blanket('blanket', inner * 0.78, innerW + 0.16, (-head * inner * 0.11, 0.06, 0), deck + 0.13 + 0.16, mat('army_grey', 'poly_wool_herringbone', tint=(0.82, 0.84, 0.8)), 0.7, [mt, pl, fr], cuts=(34, 20), bend=0.6)
    top = deck + 0.13
    cols = [((0, 0, (0.36 + top + 0.03) / 2), (L - 0.02, W - 0.02, top + 0.03 - 0.36)),            # rails + mattress + blanket slab
            ((head * (L / 2 - 0.035), 0, H / 2), (0.07, W, H)),                                   # head end (to the floor)
            ((-head * (L / 2 - 0.035), 0, (0.84 * s) / 2), (0.07, W, 0.84 * s))]                   # foot end
    return [fr, mt, pl], [bl], cols, [], {'length': L, 'width': W, 'height': H}

def bed_bunk():
    L, W = 1.95, 0.85; P = 0.075                                    # posts 75 mm square
    wood = mat('pine', 'stained_pine', tint=(1.05, 0.95, 0.9))
    parts = []
    for i, x in enumerate((-L / 2 + P / 2, L / 2 - P / 2)):
        for j, y in enumerate((-W / 2 + P / 2, W / 2 - P / 2)):
            parts.append(cube(f'post{i}{j}', (P, P, 1.70), (x, y, 0.85), wood, bevel=0.006, along='z', scale=1.2, off=(i * 0.31 + j * 0.17, 0)))
    for k, z in enumerate((0.30, 1.20)):                            # the two decks: side rails + end rails + slats
        for j, y in enumerate((-W / 2 + 0.02, W / 2 - 0.02)):
            parts.append(cube(f'rail{k}{j}', (L - 2 * P, 0.04, 0.14), (0, y, z), wood, bevel=0.004, along='x', scale=1.2, off=(0, k * 0.4 + j * 0.2)))
        for i, x in enumerate((-L / 2 + P / 2, L / 2 - P / 2)):
            parts.append(cube(f'endrail{k}{i}', (0.035, W - 2 * P, 0.14), (x, 0, z), wood, bevel=0.004, along='y', scale=1.2, off=(0.5, k * 0.3)))
        for n in range(7):
            x = -L / 2 + P + (L - 2 * P) * (n + 0.5) / 7
            parts.append(cube(f'slat{k}{n}', (0.09, W - 0.08, 0.02), (x, 0, z + 0.03), wood, along='y', scale=1.2, off=(n * 0.13, 0)))
    # headboard panels (two boards per end, both levels) at the head end (-X); ladder rungs at the foot end (+X)
    for k, z in enumerate((0.55, 0.72, 1.45, 1.6)):
        parts.append(cube(f'headboard{k}', (0.025, W - 2 * P, 0.12), (-L / 2 + P / 2, 0, z), wood, bevel=0.004, along='y', scale=1.2, off=(0.2, k * 0.25)))
    for k, z in enumerate((0.55, 0.80, 1.05)):
        parts.append(cyl(f'rung{k}', 0.017, (L / 2 - P / 2, -W / 2 + P, z), (L / 2 - P / 2, W / 2 - P, z), wood, seg=8, scale=1.2, caps=False))
    # upper guard rails: the back full length, the front from the head to 0.55 m short of the ladder end
    parts.append(cube('guard_b', (L - 2 * P, 0.035, 0.1), (0, -W / 2 + 0.02, 1.52), wood, bevel=0.004, along='x', scale=1.2, off=(0.1, 0.7)))
    parts.append(cube('guard_f', (L - 2 * P - 0.55, 0.035, 0.1), (-0.275, W / 2 - 0.02, 1.52), wood, bevel=0.004, along='x', scale=1.2, off=(0.3, 0.9)))
    parts.append(cube('guard_post', (0.05, 0.05, 0.24), (L / 2 - P - 0.55 - 0.025, W / 2 - 0.035, 1.40), wood, bevel=0.004, along='z', scale=1.2))
    tick = mat('ticking', 'Fabric005', tint=(0.92, 0.95, 1.0)); pil = mat('pillow_jersey', 'cotton_jersey', tint=(1.05, 1.05, 1.05))
    out = []
    for k, (z, bk, tint, sc, name) in enumerate(((0.30, 'fabric_pattern_07', (0.95, 0.9, 0.9), 0.55, 'red_check'),
                                                  (1.20, 'knitted_fleece', (1.15, 1.18, 1.05), 0.6, 'olive_fleece'))):
        top = z + 0.05 + 0.13
        mt = mattress(f'mattress{k}', L - 2 * P - 0.01, W - 0.09, 0.13, z + 0.04, tick, scale=0.6); parts.append(mt)
        pl = pillow(f'pillow{k}', (0.34, 0.56, 0.11), (-L / 2 + P + 0.21, 0, top + 0.045), pil); parts.append(pl)
        cols_k = [mt, pl] + [p for p in parts if p.name.startswith(('rail', 'endrail', 'post', 'guard', 'headboard'))]
        bl = blanket(f'blanket{k}', (L - 2 * P) * 0.76, W + 0.14 if k == 0 else W - 0.13, (0.19, 0.06 if k == 0 else 0.0, 0), top + 0.14,
                     mat(name, bk, tint=tint), sc, cols_k, cuts=(30, 18), bend=0.5)
        out.append(bl)
    cols = [((0, 0, 0.30 + 0.14 / 2 + 0.1), (L - 0.01, W - 0.01, 0.34)),       # lower deck: rails 0.23 .. blanket 0.57
            ((0, 0, 1.20 + 0.14 / 2 + 0.1), (L - 0.01, W - 0.01, 0.34)),       # upper deck
            ((-L / 2 + P / 2, 0, 0.85), (P, W, 1.70)),                         # head end (posts + boards)
            ((L / 2 - P / 2, 0, 0.85), (P, W, 1.70)),                          # ladder end
            ((0, -W / 2 + 0.02, 1.52), (L - 0.02, 0.04, 0.12)),                # back guard rail
            ((-0.275, W / 2 - 0.02, 1.52), (L - 2 * P - 0.55, 0.04, 0.12))]    # front guard rail
    return parts, out, cols, [], {'length': L, 'width': W, 'height': 1.70}

def bed_pallet():
    L, W = 1.92, 0.82
    wood = mat('weathered', 'rough_wood', tint=(0.95, 0.93, 0.9))
    parts = []
    for i, x in enumerate((-L / 2 + 0.06, 0, L / 2 - 0.06)):                     # three bearers on the floor
        parts.append(cube(f'bearer{i}', (0.09, W, 0.09), (x, 0, 0.045), wood, bevel=0.005, along='y', grain='v', scale=1.0, off=(i * 0.21, 0)))
    n = 6
    for k in range(n):                                                          # boards along the length, small gaps
        y = -W / 2 + W * (k + 0.5) / n
        parts.append(cube(f'board{k}', (L, W / n - 0.012, 0.022), (0, y, 0.09 + 0.011), wood, bevel=0.003, along='x', grain='v', scale=1.0, off=(k * 0.17, k * 0.37)))
    deck = 0.112
    mt = mattress('mattress', L - 0.06, W - 0.04, 0.15, deck, mat('straw_tick', 'hessian_230', tint=(0.95, 0.9, 0.82)), scale=0.5, lumpy=0.012); parts.append(mt)
    pl = pillow('pillow', (0.32, 0.52, 0.10), (-L / 2 + 0.24, -0.02, deck + 0.15 + 0.03), mat('pillow_old', 'terlenka', tint=(0.93, 0.88, 0.8)), squash=0.5)
    pl.rotation_euler = (0, 0, math.radians(-8)); apply_all(pl); bpy.context.view_layer.objects.active = pl; bpy.ops.object.transform_apply(rotation=True)
    parts.append(pl)
    # the tartan blanket thrown on crooked (turned 9 degrees, dropped from higher: it crumples on the way down)
    bl = blanket('blanket', L * 0.8, W + 0.10, (0.16, 0.0, 0), deck + 0.15 + 0.20, mat('tartan', 'wool_boucle', tint=(0.92, 0.85, 0.8)), 0.55,
                 [mt, pl] + parts[:3 + n], cuts=(34, 20), rot=math.radians(6), bend=0.15, stiff=5, frames=55, selfcol=True)
    cols = [((0, 0, 0.32 / 2), (L, W, 0.32))]
    return parts, [bl], cols, [], {'length': L, 'width': W, 'height': 0.40}

def bed_log():
    L, W = 1.95, 0.85; R = 0.055
    log = mat('peeled_log', 'oak_veneer_01', tint=(0.95, 0.82, 0.62), nstrength=0.6)
    parts = []
    xs = (-L / 2 + R, L / 2 - R); ys = (-W / 2 + R, W / 2 - R)
    for i, x in enumerate(xs):
        top = 0.98 if i == 0 else 0.68                                         # head end (-X) taller
        for j, y in enumerate(ys):
            parts.append(cyl(f'post{i}{j}', R, (x, y, 0), (x, y, top), log, seg=12, scale=0.8))
    rz = 0.30
    for j, y in enumerate(ys):                                                 # side rails, sitting inside the posts
        parts.append(cyl(f'rail{j}', 0.045, (xs[0] + R * 0.7, y, rz), (xs[1] - R * 0.7, y, rz), log, seg=10, scale=0.8))
    for i, x in enumerate(xs):
        for k, z in enumerate((rz, (0.56 if i else 0.62), (0.0 if i else 0.86))):
            if z <= 0: continue
            parts.append(cyl(f'end{i}{k}', 0.04 if k == 0 else 0.045, (x, ys[0] + R * 0.6, z), (x, ys[1] - R * 0.6, z), log, seg=10, scale=0.8))
        if i == 0:   # head: short split-log spindles between the two upper logs
            for s in range(4):
                y = -W / 2 + R + (W - 2 * R) * (s + 0.5) / 4
                parts.append(cyl(f'spindle{s}', 0.022, (x, y, 0.62), (x, y, 0.86), log, seg=8, scale=0.8, caps=False))
    for n in range(6):                                                         # slats on the rails
        x = xs[0] + R + (L - 4 * R) * (n + 0.5) / 6
        parts.append(cube(f'slat{n}', (0.08, W - 2 * R - 0.01, 0.02), (x, 0, rz + 0.045 + 0.01), log, along='y', grain='v', scale=0.8))
    deck = rz + 0.065
    mt = mattress('mattress', L - 4 * R - 0.01, W - 2 * R - 0.02, 0.15, deck, mat('sheet', 'terlenka', tint=(1.04, 1.02, 0.98)), scale=0.5); parts.append(mt)
    pl = pillow('pillow', (0.36, 0.58, 0.12), (xs[0] + R + 0.23, 0, deck + 0.15 + 0.05), mat('pillow_jersey', 'cotton_jersey', tint=(1.05, 1.05, 1.05))); parts.append(pl)
    bl = blanket('blanket', (L - 4 * R) * 0.8, W + 0.12, (0.12, 0.05, 0), deck + 0.15 + 0.16, mat('teal_plaid', 'curly_teddy_checkered'), 0.75,
                 [mt, pl] + parts[:-2], cuts=(34, 20), bend=0.5)
    top = deck + 0.15 + 0.03
    cols = [((0, 0, (0.25 + top) / 2), (L - 0.02, W, top - 0.25)),            # rails .. blanket
            ((xs[0], 0, 0.49), (2 * R, W, 0.98)),                             # head end
            ((xs[1], 0, 0.34), (2 * R, W, 0.68))]                             # foot end
    return parts, [bl], cols, [], {'length': L, 'width': W, 'height': 0.98}

def bed_cot():
    L, W = 1.90, 0.66
    wood = mat('cot_wood', 'oak_veneer_01', tint=(0.78, 0.66, 0.5), nstrength=0.5)
    canvas = mat('canvas', 'rough_linen', tint=(0.40, 0.40, 0.16), rough_add=0.1, gray=True)
    parts = []
    rz = 0.42
    for j, y in enumerate((-W / 2 + 0.025, W / 2 - 0.025)):
        parts.append(cyl(f'rail{j}', 0.022, (-L / 2, y, rz), (L / 2, y, rz), wood, seg=10, scale=0.8))
    # X legs near each end: two crossing poles per end in the end's plane (YZ), a stretcher bar at the top
    for i, x in enumerate((-L / 2 + 0.12, L / 2 - 0.12)):
        for s in (-1, 1):
            parts.append(cyl(f'leg{i}{s}', 0.016, (x + s * 0.012, -s * (W / 2 - 0.025), 0.0), (x + s * 0.012, s * (W / 2 - 0.025), rz), wood, seg=8, scale=0.8))
        parts.append(cyl(f'foot{i}', 0.014, (x, -W / 2 + 0.025, 0.012), (x, W / 2 - 0.025, 0.012), wood, seg=8, scale=0.8))
    for i, x in enumerate((-L / 2 + 0.02, L / 2 - 0.02)):
        parts.append(cyl(f'endbar{i}', 0.018, (x, -W / 2 + 0.025, rz + 0.01), (x, W / 2 - 0.025, rz + 0.01), wood, seg=8, scale=0.8))
    # the canvas: a sheet wrapped over the rails, sagging a little in the middle
    bm = bmesh.new(); lay = bm.loops.layers.uv.new('tex')
    nx, ny = 24, 10; grid = []
    for i in range(nx + 1):
        row = []
        for j in range(ny + 1):
            x = -L / 2 + 0.03 + (L - 0.06) * i / nx; t = j / ny; y = -W / 2 + 0.005 + (W - 0.01) * t
            sag = 0.05 * math.sin(math.pi * t) * (0.4 + 0.6 * math.sin(math.pi * i / nx))
            row.append(bm.verts.new((x, y, rz + 0.024 - sag)))
        grid.append(row)
    for i in range(nx):
        for j in range(ny):
            f = bm.faces.new((grid[i][j], grid[i + 1][j], grid[i + 1][j + 1], grid[i][j + 1]))
            for l in f.loops:
                c = l.vert.co; l[lay].uv = (c.x / 0.6, c.y / 0.6)
    o = obj_from_bm('canvas', bm); set_mat(o, canvas)
    sol = o.modifiers.new('sol', 'SOLIDIFY'); sol.thickness = 0.004; sol.offset = 0; apply_all(o)
    for p in o.data.polygons: p.use_smooth = True
    parts.append(o)
    # a folded green windowpane blanket at the foot, a small pillow at the head
    fb = cube('folded', (0.42, W - 0.08, 0.07), (L / 2 - 0.36, 0, rz + 0.025 + 0.035), mat('green_pane', 'fabric_pattern_05', tint=(0.92, 0.98, 0.9)), bevel=0.025, seg=4, scale=0.55)
    for p in fb.data.polygons: p.use_smooth = True
    parts.append(fb)
    pl = pillow('pillow', (0.30, 0.48, 0.10), (-L / 2 + 0.26, 0, rz + 0.025 + 0.04), mat('pillow_red', 'Fabric006', tint=(0.95, 0.9, 0.9)), scale=0.4)
    parts.append(pl)
    cols = [((0, 0, (0.33 + 0.53) / 2), (L, W, 0.20)),                        # canvas + rails + bedding
            ((-L / 2 + 0.12, 0, 0.17), (0.06, W, 0.34)),                       # X legs
            ((L / 2 - 0.12, 0, 0.17), (0.06, W, 0.34))]
    return parts, [], cols, [], {'length': L, 'width': W, 'height': 0.55}

BEDS = {'bed_iron': bed_iron, 'bed_bunk': bed_bunk, 'bed_pallet': bed_pallet, 'bed_log': bed_log, 'bed_cot': bed_cot}

# ---------------------------------------------------------------------------------------------------------------------
def bake(key, objs, od):
    sc = bpy.context.scene
    # floor for the contact AO (not exported)
    bpy.ops.mesh.primitive_plane_add(size=6, location=(0, 0, -0.001)); floor = bpy.context.active_object; floor.name = 'aofloor'
    floor.data.materials.append(bpy.data.materials.new('floor'))
    for o in objs:
        if 'atlas' not in o.data.uv_layers: o.data.uv_layers.new(name='atlas')
        o.data.uv_layers.active = o.data.uv_layers['atlas']
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs: o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.smart_project(angle_limit=math.radians(60), island_margin=0.006, area_weight=0.0, correct_aspect=True, scale_to_bounds=False)
    bpy.ops.uv.pack_islands(margin=0.006, rotate=True)
    bpy.ops.object.mode_set(mode='OBJECT')
    imgs = {}
    for kind, nonc, fill in (('albedo', False, (0.5, 0.5, 0.5, 1)), ('normal', True, (0.5, 0.5, 1, 1)), ('rough', True, (0.8, 0.8, 0.8, 1)),
                             ('ao', True, (1, 1, 1, 1)), ('metal', True, (0, 0, 0, 1))):
        im = bpy.data.images.new(f'{key}_{kind}', RES, RES, alpha=False); im.generated_color = fill
        if nonc: im.colorspace_settings.name = 'Non-Color'
        imgs[kind] = im
    mats = {s.material for o in objs for s in o.material_slots if s.material}
    nodes = {}
    for m in mats:
        t = m.node_tree.nodes.new('ShaderNodeTexImage'); u = m.node_tree.nodes.new('ShaderNodeUVMap'); u.uv_map = 'atlas'
        m.node_tree.links.new(u.outputs['UV'], t.inputs['Vector']); nodes[m] = t
    def run(kind, typ, samples=1, **kw):
        sc.cycles.samples = samples
        for m, t in nodes.items():
            t.image = imgs[kind]; m.node_tree.nodes.active = t
        bpy.ops.object.bake(type=typ, margin=6, use_clear=True, **kw)
        imgs[kind].filepath_raw = os.path.join(od, f'{key}_{kind}.png'); imgs[kind].file_format = 'PNG'; imgs[kind].save()
    run('albedo', 'DIFFUSE', 1, pass_filter={'COLOR'})
    run('normal', 'NORMAL', 1, normal_space='TANGENT')
    run('rough', 'ROUGHNESS', 1)
    run('metal', 'EMIT', 1)
    run('ao', 'AO', 96)
    bpy.data.objects.remove(floor, do_unlink=True)
    return imgs

def final_material(key, imgs):
    m = bpy.data.materials.new(key); m.use_nodes = True; N = m.node_tree.nodes; Lk = m.node_tree.links; p = N['Principled BSDF']
    u = N.new('ShaderNodeUVMap'); u.uv_map = 'atlas'
    def t(kind):
        n = N.new('ShaderNodeTexImage'); n.image = imgs[kind]; Lk.new(u.outputs['UV'], n.inputs['Vector']); return n
    a = t('albedo'); ao = t('ao'); mul = N.new('ShaderNodeMix'); mul.data_type = 'RGBA'; mul.blend_type = 'MULTIPLY'; mul.inputs['Factor'].default_value = 1
    Lk.new(a.outputs['Color'], mul.inputs['A']); Lk.new(ao.outputs['Color'], mul.inputs['B']); Lk.new(mul.outputs['Result'], p.inputs['Base Color'])
    nm = N.new('ShaderNodeNormalMap'); nm.uv_map = 'atlas'; Lk.new(t('normal').outputs['Color'], nm.inputs['Color']); Lk.new(nm.outputs['Normal'], p.inputs['Normal'])
    Lk.new(t('rough').outputs['Color'], p.inputs['Roughness']); Lk.new(t('metal').outputs['Color'], p.inputs['Metallic'])
    return m

def box_obj(name, centre, size):
    bm = bmesh.new(); bmesh.ops.create_cube(bm, size=1.0)
    for v in bm.verts: v.co = Vector((v.co.x * size[0], v.co.y * size[1], v.co.z * size[2])) + Vector(centre)
    return obj_from_bm(name, bm)

def render_thumb(key, obj, od, cols):
    sc = bpy.context.scene
    world = bpy.data.worlds.new('w'); sc.world = world; world.use_nodes = True
    world.node_tree.nodes['Background'].inputs['Color'].default_value = (0.55, 0.6, 0.66, 1); world.node_tree.nodes['Background'].inputs['Strength'].default_value = 0.25
    bpy.ops.mesh.primitive_plane_add(size=8, location=(0, 0, 0)); fl = bpy.context.active_object
    fm = bpy.data.materials.new('fl'); fm.use_nodes = True; fm.node_tree.nodes['Principled BSDF'].inputs['Base Color'].default_value = (0.32, 0.26, 0.2, 1); fl.data.materials.append(fm)
    bpy.ops.mesh.primitive_plane_add(size=8, location=(0, -0.48, 4), rotation=(math.pi / 2, 0, 0)); wl = bpy.context.active_object
    wm = bpy.data.materials.new('wl'); wm.use_nodes = True; wm.node_tree.nodes['Principled BSDF'].inputs['Base Color'].default_value = (0.42, 0.36, 0.3, 1); wl.data.materials.append(wm)
    bpy.ops.object.light_add(type='SUN', location=(2, 3, 4)); sun = bpy.context.active_object; sun.data.energy = 1.6
    sun.rotation_euler = (math.radians(50), 0, math.radians(150))
    bpy.ops.object.light_add(type='AREA', location=(-1.5, 2.5, 2.2)); ar = bpy.context.active_object; ar.data.energy = 30; ar.data.size = 2
    ar.rotation_euler = (math.radians(55), 0, math.radians(-150))
    h = max(v.co.z for v in obj.data.vertices)
    bpy.ops.object.camera_add(location=(1.35, 2.25, 0.8 + h * 0.75)); cam = bpy.context.active_object; sc.camera = cam
    cam.data.lens = 26
    tgt = bpy.data.objects.new('tgt', None); sc.collection.objects.link(tgt); tgt.location = (0, 0, h * 0.42)
    con = cam.constraints.new('TRACK_TO'); con.target = tgt; con.track_axis = 'TRACK_NEGATIVE_Z'; con.up_axis = 'UP_Y'
    sc.render.resolution_x = 640; sc.render.resolution_y = 480; sc.cycles.samples = 48; sc.cycles.use_denoising = True
    sc.view_settings.view_transform = 'Standard'; sc.view_settings.look = 'None'
    sc.render.filepath = os.path.join(od, f'{key}_thumb.png'); sc.render.image_settings.file_format = 'PNG'
    bpy.ops.render.render(write_still=True)

def build(key):
    reset(); MATS.clear(); random.seed(1)
    objs, blankets, cols, chks, info = BEDS[key]()
    od = os.path.join(OUT, key); os.makedirs(od, exist_ok=True)
    allr = objs + blankets
    for o in allr:
        for md in [md for md in o.modifiers]: o.modifiers.remove(md)
    imgs = bake(key, allr, od)
    # blankets: thickness after the bake (the inner face reuses the outer face's atlas islands)
    for b in blankets:
        sol = b.modifiers.new('sol', 'SOLIDIFY'); sol.thickness = 0.006; sol.offset = -1; sol.use_rim = True
        apply_all(b)
    # one object: drop the 'tex' UVs, keep the atlas as the only UV map
    bpy.ops.object.select_all(action='DESELECT')
    for o in allr: o.select_set(True)
    bpy.context.view_layer.objects.active = allr[0]
    bpy.ops.object.join(); bed = bpy.context.active_object; bed.name = key; bed.data.name = key
    for u in [u for u in bed.data.uv_layers if u.name != 'atlas']: bed.data.uv_layers.remove(u)
    bed.data.materials.clear(); bed.data.materials.append(final_material(key, imgs))
    bpy.context.view_layer.objects.active = bed
    try: bpy.ops.object.shade_smooth_by_angle(angle=math.radians(40), keep_sharp_edges=True)
    except Exception: bpy.ops.object.shade_auto_smooth(angle=math.radians(40))
    for md in [md for md in bed.modifiers if md.type != 'NODES']: pass
    apply_all(bed)
    zmin = min(v.co.z for v in bed.data.vertices)
    for v in bed.data.vertices: v.co.z -= zmin
    vs = [v.co for v in bed.data.vertices]
    lo = Vector((min(v.x for v in vs), min(v.y for v in vs), min(v.z for v in vs))); hi = Vector((max(v.x for v in vs), max(v.y for v in vs), max(v.z for v in vs)))
    tris = tris_of([bed])
    cen = sum(vs, Vector()) / len(vs)
    # boxes + front marker (exported with the bed; the Unity patch reads them in the imported frame)
    extra = []
    for i, (c, s) in enumerate(cols): extra.append(box_obj(f'col_{i}', c, s))
    for i, (c, s) in enumerate(chks): extra.append(box_obj(f'chk_{i}', c, s))
    extra.append(box_obj('mark_front', (0, 0.3, 0.01), (0.02, 0.02, 0.02)))
    bpy.ops.object.select_all(action='DESELECT')
    for o in [bed] + extra: o.select_set(True)
    bpy.ops.export_scene.fbx(filepath=os.path.join(od, key + '.fbx'), use_selection=True, object_types={'MESH'}, bake_space_transform=True,
                             apply_scale_options='FBX_SCALE_UNITS', path_mode='STRIP', mesh_smooth_type='OFF', use_tspace=False,
                             add_leaf_bones=False, embed_textures=False)
    # thumb: hide the boxes, render the baked bed
    for o in extra: o.hide_render = True
    render_thumb(key, bed, od, cols)
    info.update({'key': key, 'tris': tris, 'bounds_lo': [round(x, 4) for x in lo], 'bounds_hi': [round(x, 4) for x in hi],
                 'centroid': [round(x, 4) for x in cen], 'colliders': [[list(map(lambda v: round(v, 4), c)), list(map(lambda v: round(v, 4), s))] for c, s in cols]})
    json.dump(info, open(os.path.join(od, key + '.json'), 'w'), indent=1)
    print(f"BED {key}: {hi.x - lo.x:.3f} x {hi.y - lo.y:.3f} x {hi.z - lo.z:.3f} m (L x W x H), tris {tris}, lo {tuple(round(x, 3) for x in lo)}")

for k in BEDS:
    if ONLY and k not in ONLY: continue
    build(k)
