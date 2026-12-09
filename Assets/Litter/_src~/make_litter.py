# Litter kit for the Campsite world, modelled from scratch here (CC0): cans (whole and crushed, three labels), a
# plastic bottle, crumpled paper and newsprint, a newspaper sheet, a cardboard piece, a chip bag, a candy wrapper,
# a paper cup and a foam take-out box; a trash grabber (body + two jaws) and a trash bag (rim + body).
# Everything uses one material and one 4x4 atlas (litter_textures.py), so the pieces GPU-instance.
# Usage: blender -b --python make_litter.py      -> out/litter.fbx, out/litter_preview.png
import bpy, bmesh, math, os, random
from mathutils import Vector, noise

HERE = os.path.dirname(os.path.abspath(__file__)); OUT = os.path.join(HERE, "..", "out")
rnd = random.Random(3)
bpy.ops.wm.read_factory_settings(use_empty=True)

M = bpy.data.materials.new("litter"); M.use_nodes = True; nt = M.node_tree; bsdf = nt.nodes["Principled BSDF"]
tex = nt.nodes.new("ShaderNodeTexImage"); tex.image = bpy.data.images.load(os.path.join(OUT, "litter_albedo.png")); nt.links.new(tex.outputs[0], bsdf.inputs["Base Color"])
bsdf.inputs["Roughness"].default_value = 0.6

def cuv(cell, u, v):
    u = min(max(u, 0.0), 1.0); v = min(max(v, 0.0), 1.0)
    cx, cy = cell % 4, cell // 4
    return ((cx + 0.03 + 0.94 * u) / 4, 1 - (cy + 1) / 4 + (0.03 + 0.94 * v) / 4)

class B:
    def __init__(self): self.bm = bmesh.new(); self.uv = self.bm.loops.layers.uv.new("UVMap")
    def face(self, verts, uvs):
        f = self.bm.faces.new(verts)
        for l, t in zip(f.loops, uvs): l[self.uv].uv = t
        return f
    def v(self, p): return self.bm.verts.new(p)

def finish(name, b, smooth=True, loc=(0, 0, 0)):
    bmesh.ops.remove_doubles(b.bm, verts=[], dist=0)   # keep seams: nothing merged
    me = bpy.data.meshes.new(name); b.bm.to_mesh(me); b.bm.free(); me.materials.append(M)
    for p in me.polygons: p.use_smooth = smooth
    o = bpy.data.objects.new(name, me); o.location = loc; bpy.context.scene.collection.objects.link(o)
    return o

def lathe(b, prof, segs, cells, close_bottom=None, close_top=None, inner=False):
    # prof: [(r, z)] bottom to top; cells: atlas cell for each band (len(prof)-1); u runs around, v along the band
    rings = []
    for (r, z) in prof:
        rings.append([b.v((r * math.cos(2 * math.pi * k / segs), r * math.sin(2 * math.pi * k / segs), z)) for k in range(segs + 1)])
    zs = [p[1] for p in prof]
    for j in range(len(prof) - 1):
        c, (z0, z1) = cells[j], (zs[j], zs[j + 1])
        span = [k for k in range(j, -1, -1) if cells[k] == c]; j0 = min(span)
        span_up = j
        while span_up + 1 < len(cells) and cells[span_up + 1] == c: span_up += 1
        za, zb = zs[j0], zs[span_up + 1]
        va, vb = (z0 - za) / (zb - za + 1e-9), (z1 - za) / (zb - za + 1e-9)
        for k in range(segs):
            q = [rings[j][k], rings[j][k + 1], rings[j + 1][k + 1], rings[j + 1][k]]
            uvs = [cuv(c, k / segs, va), cuv(c, (k + 1) / segs, va), cuv(c, (k + 1) / segs, vb), cuv(c, k / segs, vb)]
            if inner: q.reverse(); uvs.reverse()
            b.face(q, uvs)
    def cap(ring, cell, flip):
        vs = ring[:segs]; ctr = Vector((0, 0, 0))
        for x in vs: ctr += x.co
        ctr /= segs; cv = b.v(ctr)
        for k in range(segs):
            a0, a1 = 2 * math.pi * k / segs, 2 * math.pi * (k + 1) / segs
            q = [cv, vs[k], vs[(k + 1) % segs]]
            uvs = [cuv(cell, 0.5, 0.5), cuv(cell, 0.5 + 0.48 * math.cos(a0), 0.5 + 0.48 * math.sin(a0)), cuv(cell, 0.5 + 0.48 * math.cos(a1), 0.5 + 0.48 * math.sin(a1))]
            if flip: q.reverse(); uvs.reverse()
            b.face(q, uvs)
    if close_bottom is not None: cap(rings[0], close_bottom, True)
    if close_top is not None: cap(rings[-1], close_top, False)
    return rings

def deform(b, fn):
    for v in b.bm.verts: v.co = fn(v.co.copy())

def n3(p, s, seed=0.0): return noise.noise(Vector((p.x * s + seed, p.y * s + seed * 1.7, p.z * s - seed)))

objs = []

# ---- cans: 12 oz, whole (dented) and crushed ------------------------------------------------------------------
R, H = 0.033, 0.122
def can(name, cell, crushed, seed):
    b = B()
    prof = [(R * 0.82, 0), (R, 0.008), (R, H - 0.012), (R * 0.82, H)]
    lathe(b, prof, 12, [3, cell, 3], close_bottom=3, close_top=3)
    if crushed:
        def f(p):
            # stepped on: flattened across, ends folded, a few creases
            t = p.z / H
            sq = 0.3 + 0.25 * (1 - math.sin(t * math.pi)) + 0.08 * n3(p, 45, seed)
            wide = 1 + 0.35 * math.sin(t * math.pi) + 0.06 * n3(p, 50, seed + 2)
            z = p.z * (0.85 + 0.05 * n3(p, 20, seed)) + 0.004 * math.sin(t * 14 + seed)
            return Vector((p.x * wide, p.y * sq, z))
    else:
        def f(p):
            d = max(0.0, n3(p, 30, seed) - 0.25) * 0.012
            r = Vector((p.x, p.y, 0)); l = r.length
            if l > 1e-6 and 0.01 < p.z < H - 0.01: r = r * ((l - d) / l)
            return Vector((r.x, r.y, p.z))
    deform(b, f)
    # lie it on its side
    for v in b.bm.verts: v.co = Vector((v.co.x, v.co.z - (H * (0.43 if crushed else 0.5)), v.co.y))
    return finish(name, b)
for i, (lab, cell) in enumerate([("red", 0), ("green", 1), ("blue", 2)]):
    objs.append(can("can_" + lab, cell, False, i * 3.1))
    objs.append(can("can_crushed_" + lab, cell, True, i * 5.3 + 1))

# ---- plastic water bottle, half crushed ------------------------------------------------------------------------
def bottle():
    b = B()
    prof = [(0.026, 0), (0.031, 0.006), (0.032, 0.05), (0.032, 0.11), (0.03, 0.15), (0.015, 0.185), (0.012, 0.192), (0.013, 0.193), (0.013, 0.21)]
    lathe(b, prof, 10, [10, 10, 9, 10, 10, 10, 12, 12], close_bottom=10, close_top=12)
    def f(p):
        if p.z < 0.15:
            sq = 0.55 + 0.25 * n3(p, 25, 2)
            return Vector((p.x, p.y * sq, p.z)) + Vector((0, 0, 0.003 * n3(p, 50)))
        return p
    deform(b, f)
    for v in b.bm.verts: v.co = Vector((v.co.x, v.co.z - 0.105, v.co.y))
    return finish("bottle", b)
objs.append(bottle())

# ---- crumpled paper balls --------------------------------------------------------------------------------------
def ball(name, cell, r, seed):
    b = B()
    bmesh.ops.create_icosphere(b.bm, subdivisions=2, radius=r)
    for v in b.bm.verts:
        n = v.co.normalized()
        v.co = n * r * (1 + 0.28 * n3(v.co, 70, seed) + 0.18 * (rnd.random() - 0.5))
    for f in b.bm.faces:
        n = f.normal; ax = max(range(3), key=lambda k: abs(n[k])); a, c = [k for k in range(3) if k != ax]
        for l in f.loops: l[b.uv].uv = cuv(cell, 0.5 + l.vert.co[a] / (2.6 * r), 0.5 + l.vert.co[c] / (2.6 * r))
    return finish(name, b, smooth=False)
objs.append(ball("paper_ball", 4, 0.038, 1.0))
objs.append(ball("news_ball", 5, 0.05, 4.0))

# ---- sheets: newspaper, cardboard, chip bag, wrapper ------------------------------------------------------------
def sheet(name, cell, w, h, nx, ny, zfn, thick=0.0015, pillow=None):
    b = B(); top, bot = [], []
    for j in range(ny + 1):
        rt, rb = [], []
        for i in range(nx + 1):
            u, v = i / nx, j / ny
            x, y = (u - 0.5) * w, (v - 0.5) * h
            z = zfn(u, v, x, y)
            pz = pillow(u, v) if pillow else 0
            rt.append((b.v((x, y, z + pz + thick / 2)), (u, v)))
            rb.append((b.v((x, y, z - pz - thick / 2)), (u, v)))
        top.append(rt); bot.append(rb)
    for j in range(ny):
        for i in range(nx):
            q = [top[j][i], top[j][i + 1], top[j + 1][i + 1], top[j + 1][i]]
            b.face([a for a, _ in q], [cuv(cell, *t) for _, t in q])
            q = [bot[j][i], bot[j + 1][i], bot[j + 1][i + 1], bot[j][i + 1]]
            b.face([a for a, _ in q], [cuv(cell, 1 - t[0], t[1]) for _, t in q])
    # edges
    ring = [(i, 0) for i in range(nx)] + [(nx, j) for j in range(ny)] + [(i, ny) for i in range(nx, 0, -1)] + [(0, j) for j in range(ny, 0, -1)]
    for k in range(len(ring)):
        (i0, j0), (i1, j1) = ring[k], ring[(k + 1) % len(ring)]
        q = [bot[j0][i0][0], bot[j1][i1][0], top[j1][i1][0], top[j0][i0][0]]
        try: b.face(q, [cuv(cell, 0.01, 0.01)] * 4)
        except ValueError: pass
    bmesh.ops.recalc_face_normals(b.bm, faces=b.bm.faces)
    return b

def crinkle(amp, s, seed):
    return lambda u, v, x, y: amp * noise.noise(Vector((x * s + seed, y * s, seed)))

b = sheet("newspaper", 5, 0.29, 0.21, 6, 4, lambda u, v, x, y: 0.03 * max(0, u - 0.55) ** 1.5 * 6 + 0.006 * noise.noise(Vector((x * 18, y * 18, 1))))
objs.append(finish("newspaper", b))
b = sheet("cardboard", 6, 0.32, 0.22, 4, 3, lambda u, v, x, y: 0.035 * abs(u - 0.5) * 2 * (1 if u > 0.5 else 0.3) + 0.004 * noise.noise(Vector((x * 10, y * 10, 2))), thick=0.005)
objs.append(finish("cardboard", b, smooth=False))
def pil(u, v, hmax):
    e = min(u, 1 - u) * 2; f = min(v, 1 - v) * 2
    return hmax * min(1.0, e * 2.5) * math.sin(math.pi * v) ** 0.6 * (0.8 + 0.2 * f)
b = sheet("chip_bag", 7, 0.15, 0.2, 6, 4, crinkle(0.006, 25, 3), thick=0.001, pillow=lambda u, v: pil(v, u, 0.022) * (0.6 + 0.4 * abs(noise.noise(Vector((u * 5, v * 5, 7))))))
objs.append(finish("chip_bag", b, smooth=False))
b = sheet("wrapper", 8, 0.11, 0.035, 5, 2, crinkle(0.004, 60, 5), thick=0.001, pillow=lambda u, v: pil(v, u, 0.005))
objs.append(finish("wrapper", b, smooth=False))

# ---- paper coffee cup, lying, a little squashed -----------------------------------------------------------------
def cup():
    b = B()
    prof = [(0.027, 0), (0.033, 0.03), (0.037, 0.075), (0.041, 0.105), (0.043, 0.11)]
    lathe(b, prof, 12, [11, 11, 11, 11], close_bottom=11)
    prof_in = [(r - 0.0015, z) for r, z in prof[:-1]] + [(0.0415, 0.11)]
    lathe(b, [(0.0255, 0.004)] + prof_in[1:], 12, [13, 13, 13, 13], inner=True, close_bottom=13)
    deform(b, lambda p: Vector((p.x, p.y * (0.78 + 0.1 * n3(p, 30, 4)), p.z)))
    for v in b.bm.verts: v.co = Vector((v.co.x, v.co.z - 0.055, v.co.y))
    return finish("cup", b)
objs.append(cup())

# ---- foam take-out box -------------------------------------------------------------------------------------------
def takeout():
    b = B()
    W, D, Hh = 0.16, 0.15, 0.06
    bmesh.ops.create_cube(b.bm, size=1)
    for v in b.bm.verts:
        x, y, z = v.co
        k = 0.88 if z < 0 else 1.0   # tapers to the bottom
        v.co = Vector((x * W * k, y * D * k, (z + 0.5) * Hh))
    for v in list(b.bm.verts): v.co += Vector((0, 0, 0.002 * n3(v.co, 30)))
    for f in b.bm.faces:
        n = f.normal; ax = max(range(3), key=lambda k: abs(n[k])); a, c = [k for k in range(3) if k != ax]
        for l in f.loops: l[b.uv].uv = cuv(13, 0.5 + l.vert.co[a] / 0.34, 0.5 + l.vert.co[c] / 0.34)
    # hinge line: a thin dark-ish seam strip is just the edge highlight; keep it flat-shaded
    return finish("takeout", b, smooth=False)
objs.append(takeout())

# ---- trash grabber: vertical, handle up, jaws down ---------------------------------------------------------------
def grabber():
    b = B()
    L = 0.82
    lathe(b, [(0.0105, -L), (0.0105, -0.02)], 8, [3], close_bottom=3, close_top=3)
    # pistol handle: a box angled back, plus a cuff at the top of the pole
    def box(c, s, cell, rot=0.0):
        g = bmesh.ops.create_cube(b.bm, size=1)
        for v in g["verts"]:
            p = Vector((v.co.x * s[0], v.co.y * s[1], v.co.z * s[2]))
            ca, sa = math.cos(rot), math.sin(rot)
            p = Vector((p.x, p.y * ca - p.z * sa, p.y * sa + p.z * ca))
            v.co = p + Vector(c)
        for f in {f for v in g["verts"] for f in v.link_faces}:
            n = f.normal; ax = max(range(3), key=lambda k: abs(n[k])); a, cc = [k for k in range(3) if k != ax]
            for l in f.loops: l[b.uv].uv = cuv(cell, 0.5 + (l.vert.co[a] - c[a]) * 4, 0.5 + (l.vert.co[cc] - c[cc]) * 4)
    box((0, 0, 0.0), (0.03, 0.05, 0.08), 12)                    # cuff housing
    box((0, -0.045, 0.045), (0.028, 0.035, 0.12), 12, rot=-0.45)  # grip, sloping back
    box((0, 0.012, 0.03), (0.01, 0.025, 0.04), 15, rot=0.3)      # trigger
    box((0, 0.0, -L - 0.008), (0.05, 0.02, 0.03), 12)            # jaw head
    o = finish("grabber_body", b, smooth=False)
    jaws = []
    for side in (-1, 1):
        jb = B()
        # a curved finger from the hinge (origin) down, opening outward, with a rubber pad on the inside
        pts = [(0.0, 0.0), (0.012, -0.03), (0.016, -0.06), (0.008, -0.09)]
        for k in range(len(pts) - 1):
            (x0, z0), (x1, z1) = pts[k], pts[k + 1]
            cell = 12 if k < 2 else 15
            g = bmesh.ops.create_cube(jb.bm, size=1)
            mid = Vector(((x0 + x1) / 2 * side, 0, (z0 + z1) / 2)); ln = math.hypot(x1 - x0, z1 - z0)
            ang = math.atan2((x1 - x0) * side, -(z1 - z0))
            for v in g["verts"]:
                p = Vector((v.co.x * 0.008, v.co.y * 0.022, v.co.z * (ln + 0.004)))
                p = Vector((p.x * math.cos(ang) + p.z * math.sin(ang), p.y, -p.x * math.sin(ang) + p.z * math.cos(ang)))
                v.co = p + mid
            for f in {f for v in g["verts"] for f in v.link_faces}:
                for l in f.loops: l[jb.uv].uv = cuv(cell, 0.5 + l.vert.co.y * 10, 0.5 + l.vert.co.z * 5)
        jo = finish("grabber_jaw_" + ("l" if side < 0 else "r"), jb, smooth=False, loc=(side * 0.014, 0, -L - 0.02))
        jaws.append(jo)
    tip = bpy.data.objects.new("grabber_tip", None); tip.location = (0, 0, -L - 0.1); bpy.context.scene.collection.objects.link(tip)
    return [o] + jaws + [tip]
grab = grabber()

# ---- trash bag: rim + body (body origin at the rim so it can be scaled to look fuller) ------------------------------
def bag():
    rb = B()
    prof = [(0.17, -0.03), (0.185, -0.01), (0.19, 0.012), (0.175, 0.02)]
    lathe(rb, prof, 14, [14, 14, 14])
    lathe(rb, [(0.168, -0.03), (0.168, 0.018)], 14, [14], inner=True)
    rim = finish("bag_rim", rb)
    bb = B()
    prof = [(0.0, -0.62), (0.09, -0.6), (0.19, -0.5), (0.21, -0.3), (0.2, -0.12), (0.172, -0.03)]
    lathe(bb, prof, 14, [14] * 5)
    deform(bb, lambda p: p + Vector((p.x, p.y, 0)).normalized() * 0.018 * n3(p, 9, 2) + Vector((0, 0, 0.01 * n3(p, 12, 5))) if Vector((p.x, p.y, 0)).length > 1e-4 else p)
    body = finish("bag_body", bb)
    mouth = bpy.data.objects.new("bag_mouth", None); mouth.location = (0, 0, 0); bpy.context.scene.collection.objects.link(mouth)
    return [rim, body, mouth]
bagobjs = bag()

counts = {o.name: sum(len(p.vertices) - 2 for p in o.data.polygons) for o in objs + grab + bagobjs if o.type == "MESH"}
print("LITTERTRIS", counts)
bpy.ops.object.select_all(action="DESELECT")
for o in objs + grab + bagobjs: o.select_set(True)
bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, "litter.fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL",
                         axis_forward="-Z", axis_up="Y", mesh_smooth_type="FACE", add_leaf_bones=False, bake_anim=False, path_mode="STRIP",
                         object_types={"MESH", "EMPTY"})

# ---- preview ---------------------------------------------------------------------------------------------------
for k, o in enumerate(objs):
    o.location = ((k % 6) * 0.2 - 0.5, (k // 6) * 0.25 - 0.25, 0); o.rotation_euler = (0, 0, rnd.random() * 6.28)
    bpy.context.view_layer.update()
    o.location.z -= min((o.matrix_world @ v.co).z for v in o.data.vertices)
for o in grab:
    o.location += Vector((0.75, 0, 0.95)) if o.type == "MESH" else Vector((0, 0, 0))
for o in bagobjs: o.location += Vector((-0.95, 0.1, 0.62))
sc = bpy.context.scene; sc.render.engine = "CYCLES"; sc.cycles.samples = 48; sc.cycles.use_denoising = True
try:
    prefs = bpy.context.preferences.addons["cycles"].preferences; prefs.compute_device_type = "OPTIX"; prefs.get_devices()
    for d in prefs.devices: d.use = True
    sc.cycles.device = "GPU"
except Exception: pass
w = bpy.data.worlds.new("w"); w.use_nodes = True; sc.world = w; w.node_tree.nodes["Background"].inputs[0].default_value = (0.5, 0.55, 0.6, 1); w.node_tree.nodes["Background"].inputs[1].default_value = 0.7
sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN")); sun.data.energy = 3; sun.rotation_euler = (math.radians(40), 0, math.radians(30)); sc.collection.objects.link(sun)
bpy.ops.mesh.primitive_plane_add(size=6); g = bpy.context.active_object
gm = bpy.data.materials.new("g"); gm.use_nodes = True; gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.09, 0.075, 0.05, 1); g.data.materials.append(gm)
cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam")); sc.collection.objects.link(cam); sc.camera = cam
cam.location = (0.0, -1.9, 1.15); cam.rotation_euler = (math.radians(62), 0, 0); cam.data.lens = 32
sc.render.resolution_x, sc.render.resolution_y = 1600, 900
sc.render.filepath = os.path.join(OUT, "litter_preview.png"); bpy.ops.render.render(write_still=True)
print("done")
