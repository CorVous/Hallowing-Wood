# Cookable picnic-table food for the Campsite cooking kit (Cor 12-02 #9/#10): every food as ONE FBX holding empties
# Form0..FormN, each with its pieces as separate meshes (pivot at the piece's centre, so CookFood can lay them out),
# plus the packaged stand-ins (pantry). Real metres, base on z = 0, centred on the origin. Textures come from
# make_food_textures.py (same quadrant layout, see Q() below). Whole forms of potato, mushroom, lettuce and bread are
# the KIRI / ambientCG scans already in the project, decimated here.
#   blender -b --factory-startup --python make_cut_food.py -- <Unity Assets> <staged Assets> <renders dir> [before]
import bpy, bmesh, sys, os, math, random, json
from mathutils import Vector, Matrix

a = sys.argv[sys.argv.index("--") + 1:]
ASSETS, STAGE, RENDERS = a[0], a[1], a[2]
FOOD = os.path.join(STAGE, "Cooking", "Models", "food")
KIRI = os.path.join(ASSETS, "Campsite", "Kiri")
MANIFEST = {}
R = random.Random(5)

# ---------------------------------------------------------------------------------------------------------- scene
def clear():
    for o in list(bpy.data.objects): bpy.data.objects.remove(o)
    for m in list(bpy.data.meshes): bpy.data.meshes.remove(m)

def img(path):
    for i in bpy.data.images:
        if i.filepath == path: return i
    return bpy.data.images.load(path)

def material(name, albedo, normal=None, rough=0.6, tint=None):
    """tint: the raw cook colour CookFood multiplies in Unity (render preview only; not exported as a texture)"""
    m = bpy.data.materials.get(name)
    if m: return m
    m = bpy.data.materials.new(name); m.use_nodes = True
    nt = m.node_tree; b = nt.nodes["Principled BSDF"]; b.inputs["Roughness"].default_value = rough
    t = nt.nodes.new("ShaderNodeTexImage"); t.image = img(albedo); nt.links.new(t.outputs[0], b.inputs["Base Color"])
    if tint:
        mix = nt.nodes.new("ShaderNodeMix"); mix.data_type = "RGBA"; mix.blend_type = "MULTIPLY"; mix.inputs[0].default_value = 1.0
        nt.links.new(t.outputs[0], mix.inputs[6]); mix.inputs[7].default_value = (*tint, 1); nt.links.new(mix.outputs[2], b.inputs["Base Color"])
    if normal:
        n = nt.nodes.new("ShaderNodeTexImage"); n.image = img(normal); n.image.colorspace_settings.name = "Non-Color"
        nm = nt.nodes.new("ShaderNodeNormalMap"); nt.links.new(n.outputs[0], nm.inputs["Color"]); nt.links.new(nm.outputs[0], b.inputs["Normal"])
    return m

def flat_material(name, rgb, rough=0.5):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name); m.use_nodes = True
    m.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (*rgb, 1); m.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = rough
    return m

def empty(name, parent=None):
    e = bpy.data.objects.new(name, None); bpy.context.scene.collection.objects.link(e); e.parent = parent
    return e

def tris(o): return sum(len(p.vertices) - 2 for p in o.data.polygons)

# ---------------------------------------------------------------------------------------------------------- atlas UVs
def Q(q, u, v, inset=True):
    """atlas uv in quadrant q (0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right; v up), u, v in 0..1"""
    ox, oy = (q % 2) * 0.5, (0.5 if q < 2 else 0.0)
    if inset: u = 0.02 + 0.96 * min(max(u, 0), 1); v = 0.02 + 0.96 * min(max(v, 0), 1)
    return (ox + 0.5 * u, oy + 0.5 * v)

def QD(q, rho, th):
    """disc mapping: rho 0..1 of the outline, angle th -> the drawn disc (radius 0.485 of the quadrant)"""
    return Q(q, 0.5 + 0.485 * rho * math.cos(th), 0.5 + 0.485 * rho * math.sin(th), inset=False)

# ---------------------------------------------------------------------------------------------------------- bmesh
class MB:
    """mesh builder: faces with per-corner uvs, smooth flag; becomes one object"""
    def __init__(self): self.bm = bmesh.new(); self.uv = self.bm.loops.layers.uv.verify()
    def v(self, p): return self.bm.verts.new(Vector(p))
    def face(self, verts, uvs, smooth=False):
        try: f = self.bm.faces.new(verts)
        except ValueError: return None
        for l, uv in zip(f.loops, uvs): l[self.uv].uv = uv
        f.smooth = smooth
        return f
    def ngon(self, pts, uvs, smooth=False): return self.face([self.v(p) for p in pts], uvs, smooth)
    def grid(self, P, UV, closed=False, smooth=True, flip=False):
        """P[i][j] rows of points; UV(i, j) -> uv, j may equal the column count on a closed grid"""
        V = []
        for row in P:   # a row whose points all coincide (a pole) shares one vertex, so its quads become triangles
            if max((Vector(p) - Vector(row[0])).length for p in row) < 1e-7: shared = self.v(row[0]); V.append([shared] * len(row))
            else: V.append([self.v(p) for p in row])
        nr, nc = len(P), len(P[0])
        for i in range(nr - 1):
            for j in range(nc if closed else nc - 1):
                j1 = (j + 1) % nc
                vs = [V[i][j], V[i][j1], V[i + 1][j1], V[i + 1][j]]; uvs = [UV(i, j), UV(i, j + 1), UV(i + 1, j + 1), UV(i + 1, j)]
                if flip: vs.reverse(); uvs.reverse()
                if len(set(vs)) < 4:   # collapsed pole: triangle
                    keep = [(x, y) for k, (x, y) in enumerate(zip(vs, uvs)) if vs.index(x) == k]
                    if len(keep) == 3: self.face([k[0] for k in keep], [k[1] for k in keep], smooth)
                    continue
                self.face(vs, uvs, smooth)
        return V
    def obj(self, name, mat, parent):
        bmesh.ops.triangulate(self.bm, faces=self.bm.faces[:])
        me = bpy.data.meshes.new(name); self.bm.to_mesh(me); self.bm.free()
        o = bpy.data.objects.new(name, me); bpy.context.scene.collection.objects.link(o)
        me.materials.append(mat)
        # pivot at the bounds centre
        c = sum((Vector(b) for b in o.bound_box), Vector()) / 8
        me.transform(Matrix.Translation(-c)); o.location = c; o.parent = parent
        return o

def prism(mb, outline, z0, z1, face_uv, side_uv, smooth_side=True, bottom=True):
    """outline: [(x, y)] counter-clockwise; flat top/bottom caps with their own verts, sides smooth"""
    n = len(outline)
    per = [0.0]
    for i in range(n): per.append(per[-1] + (Vector(outline[(i + 1) % n]) - Vector(outline[i])).length)
    L = per[-1]
    mb.ngon([(x, y, z1) for x, y in outline], [face_uv(x, y, True, i) for i, (x, y) in enumerate(outline)])
    if bottom:
        rev = list(reversed(range(n)))
        mb.ngon([(outline[i][0], outline[i][1], z0) for i in rev], [face_uv(outline[i][0], outline[i][1], False, i) for i in rev])
    P = [[(x, y, z0) for x, y in outline], [(x, y, z1) for x, y in outline]]
    mb.grid(P, lambda i, j: side_uv(per[j] / L, i), closed=True, smooth=smooth_side)

def outline_ellipse(a, b, n, wob=0.0, seed=0, lobes=0, lobe_amp=0.0):
    r = random.Random(seed); ph = [r.uniform(0, 6.28) for _ in range(3)]
    pts = []
    for i in range(n):
        t = i / n * 2 * math.pi
        k = 1 + wob * (math.sin(2 * t + ph[0]) * 0.5 + math.sin(3 * t + ph[1]) * 0.3 + math.sin(5 * t + ph[2]) * 0.2)
        if lobes: k *= 1 + lobe_amp * math.cos(lobes * t)
        pts.append((a * k * math.cos(t), b * k * math.sin(t)))
    return pts

def jitter_box(mb, c, size, face_uv, seed, jit=0.14, rot=None):
    """an irregular cube: 8 jittered corners, flat faces; face_uv(face index 0..5, corner 0..3) -> uv"""
    r = random.Random(seed); sx, sy, sz = size
    rot = rot if rot is not None else Matrix.Rotation(r.uniform(0, 6.28), 3, 'Z') @ Matrix.Rotation(r.uniform(-0.3, 0.3), 3, 'X')
    C = []
    for k in range(8):
        p = Vector((((k & 1) * 2 - 1) * sx / 2, (((k >> 1) & 1) * 2 - 1) * sy / 2, (((k >> 2) & 1) * 2 - 1) * sz / 2))
        p += Vector((r.uniform(-1, 1) * sx, r.uniform(-1, 1) * sy, r.uniform(-1, 1) * sz)) * jit
        C.append(Vector(c) + rot @ p)
    F = [(0, 2, 6, 4), (1, 5, 7, 3), (0, 4, 5, 1), (2, 3, 7, 6), (0, 1, 3, 2), (4, 6, 7, 5)]
    cu = [(0, 0), (1, 0), (1, 1), (0, 1)]
    cen = sum(C, Vector()) / 8
    for fi, f in enumerate(F):
        pts = [C[i] for i in f]; uvs = [face_uv(fi, k, cu[k]) for k in range(4)]
        if (pts[1] - pts[0]).cross(pts[2] - pts[0]).dot(sum(pts, Vector()) / 4 - cen) < 0: pts.reverse(); uvs.reverse()
        mb.ngon(pts, uvs)

def sub_uv(q, seed, span=0.35):
    r = random.Random(seed); ou, ov = r.uniform(0, 1 - span), r.uniform(0, 1 - span)
    return lambda u, v: Q(q, ou + u * span, ov + v * span)

def lathe(mb, prof, seg, uv_fn, z_rot=0.0, smooth=True, flip=False):
    """prof: [(r, z)] bottom to top; uv_fn(i, j_frac) -> uv"""
    P = [[(r * math.cos(j / seg * 2 * math.pi + z_rot), r * math.sin(j / seg * 2 * math.pi + z_rot), z) for j in range(seg)] for r, z in prof]
    V = mb.grid(P, lambda i, j: uv_fn(i, j / seg), closed=True, smooth=smooth, flip=flip)
    return V

def place_on_ground(objs):
    zmin = min((o.matrix_world @ Vector(b)).z for o in objs for b in o.bound_box)
    for o in objs:
        if o.parent is None or o.parent.type == 'EMPTY': o.location.z -= zmin

# ---------------------------------------------------------------------------------------------------------- scans
def import_scan(path, mat_name, size, ratio, albedo, normal=None, rot=None):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    new = [o for o in bpy.data.objects if o not in before]
    ms = [o for o in new if o.type == "MESH"]
    for o in ms:
        o.data.transform(o.matrix_world); o.parent = None; o.matrix_world = Matrix.Identity(4)
    for o in new:
        if o.type != "MESH": bpy.data.objects.remove(o)
    if len(ms) > 1:
        with bpy.context.temp_override(active_object=ms[0], selected_editable_objects=ms, object=ms[0]): bpy.ops.object.join()
    o = ms[0]
    if rot: o.data.transform(rot)
    if ratio < 1:
        mod = o.modifiers.new("dec", "DECIMATE"); mod.ratio = ratio
        with bpy.context.temp_override(object=o, active_object=o): bpy.ops.object.modifier_apply(modifier="dec")
    vs = [v.co for v in o.data.vertices]
    lo = Vector((min(v.x for v in vs), min(v.y for v in vs), min(v.z for v in vs))); hi = Vector((max(v.x for v in vs), max(v.y for v in vs), max(v.z for v in vs)))
    k = size / max(hi - lo)
    o["dims"] = list((hi - lo) * k)
    o.data.transform(Matrix.Scale(k, 4) @ Matrix.Translation(-Vector(((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, lo.z))))
    for p in o.data.polygons: p.use_smooth = True
    o.data.materials.clear(); o.data.materials.append(material(mat_name, albedo, normal))
    c = sum((Vector(b) for b in o.bound_box), Vector()) / 8
    o.data.transform(Matrix.Translation(-c)); o.location = c
    return o

# ---------------------------------------------------------------------------------------------------------- export
def export_food(name, forms, extra=None):
    d = os.path.join(FOOD, name.split("_")[0] if name not in ("pantry",) else "pantry"); os.makedirs(d, exist_ok=True)
    path = os.path.join(d, name + ".fbx")
    objs = [o for o in bpy.data.objects]
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs: o.select_set(True)
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={"EMPTY", "MESH"}, apply_scale_options="FBX_SCALE_ALL",
                             axis_forward="-Z", axis_up="Y", mesh_smooth_type="OFF", path_mode="STRIP", use_mesh_modifiers=True, add_leaf_bones=False)
    info = {}
    for f in forms:
        kids = [o for o in f.children if o.type == "MESH"]
        lo = [min((o.matrix_world @ Vector(b))[i] for o in kids for b in o.bound_box) for i in range(3)]
        hi = [max((o.matrix_world @ Vector(b))[i] for o in kids for b in o.bound_box) for i in range(3)]
        info[f.name] = {"pieces": len(kids), "tris": sum(tris(o) for o in kids), "size": [round(hi[i] - lo[i], 4) for i in range(3)]}
    MANIFEST[name] = info
    print("FOOD", name, json.dumps(info))

def render(name, forms=None, gap=None, tag="after"):
    """lay the forms out in a row and render them from 3/4 above"""
    sc = bpy.context.scene
    if forms:
        x = 0.0; gap = gap or 0.04
        for f in forms:
            kids = [o for o in f.children]
            lo = min((o.matrix_world @ Vector(b)).x for o in kids for b in o.bound_box); hi = max((o.matrix_world @ Vector(b)).x for o in kids for b in o.bound_box)
            f.location.x += x - lo; x += (hi - lo) + gap
            f.hide_render = False
            for o in kids: o.hide_render = False
    bpy.context.view_layer.update()
    meshes = [o for o in sc.objects if o.type == "MESH" and not o.hide_render]
    lo = Vector([min((o.matrix_world @ Vector(b))[i] for o in meshes for b in o.bound_box) for i in range(3)])
    hi = Vector([max((o.matrix_world @ Vector(b))[i] for o in meshes for b in o.bound_box) for i in range(3)])
    c = (lo + hi) / 2; ext = hi - lo
    # ground plane + camera + light
    bpy.ops.mesh.primitive_plane_add(size=1, location=(c.x, c.y, lo.z - 0.0005)); g = bpy.context.object
    g.scale = (ext.x * 3 + 0.3, ext.y * 3 + 0.3, 1); g.data.materials.append(flat_material("ground", (0.32, 0.25, 0.18), 0.8))
    cam = bpy.data.cameras.new("cam"); cam.type = "ORTHO"; cam.ortho_scale = max(ext.x, ext.y * 1.6) * 1.18 + 0.02
    co = bpy.data.objects.new("cam", cam); sc.collection.objects.link(co); sc.camera = co
    el = math.radians(38); dist = 2.0
    co.location = c + Vector((0, -math.cos(el), math.sin(el))) * dist
    co.rotation_euler = (math.pi / 2 - el, 0, 0)
    ld = bpy.data.lights.new("sun", "SUN"); ld.energy = 3.2; ld.angle = math.radians(8)
    lo_ = bpy.data.objects.new("sun", ld); sc.collection.objects.link(lo_); lo_.rotation_euler = (math.radians(40), math.radians(15), math.radians(30))
    w = bpy.data.worlds.get("W") or bpy.data.worlds.new("W"); w.use_nodes = True; w.node_tree.nodes["Background"].inputs[0].default_value = (0.55, 0.58, 0.62, 1); w.node_tree.nodes["Background"].inputs[1].default_value = 0.9
    sc.world = w
    sc.render.engine = "BLENDER_EEVEE_NEXT"; sc.render.resolution_x = 1200; sc.render.resolution_y = int(1200 * min(0.75, max(0.4, (ext.y * 0.8 + ext.z) / max(ext.x, 0.05) + 0.15)))
    sc.render.filepath = os.path.join(RENDERS, tag + "_" + name + ".png"); sc.view_settings.view_transform = "Standard"
    bpy.ops.render.render(write_still=True)
    print("RENDER", sc.render.filepath)

def tex(food, kind="albedo"): return os.path.join(FOOD, food, food + "_" + kind + ".png")

# =================================================================================================== foods
def potato(variant, scan):
    clear(); M = material("potato", tex("potato"), tex("potato", "normal"))
    f0, f1, f2 = empty("Form0"), empty("Form1"), empty("Form2")
    w = import_scan(os.path.join(KIRI, scan + ".fbx"), "kiri_" + scan, 0.09, 0.36, os.path.join(KIRI, scan + "_albedo.jpg"), os.path.join(KIRI, scan + "_normal.png"))
    w.parent = f0; w.name = "whole"
    # slices: 6 oval discs 4 mm thick, skin round the rim, shingled as they fall off the knife
    for i in range(6):
        t = (i - 2.5) / 3.2; k = math.sqrt(max(0.15, 1 - t * t))
        out = outline_ellipse(0.036 * k, 0.024 * k, 18, wob=0.07, seed=ord(variant) * 10 + i)
        mb = MB()
        th = {}
        for j, (x, y) in enumerate(out): th[j] = math.atan2(y, x)
        prism(mb, out, 0, 0.004, lambda x, y, top, j: QD(2, 1.0, th[j]), lambda s, i_: Q(0, s, 0.4 + 0.2 * i_))
        o = mb.obj("slice%d" % i, M, f1)
        o.rotation_euler = (0, math.radians(-14), math.radians(R.uniform(-8, 8))); o.location = (-0.036 + i * 0.0145, R.uniform(-0.003, 0.003), 0.006 + 0.0012 * i)
    # diced: 14 irregular 13-16 mm cubes, about one face in four still has skin; 10 pieces
    k = 0
    for p in range(10):
        mb = MB()
        for c in range(2 if p < 4 else 1):
            sz = R.uniform(0.012, 0.016)
            cc = (R.uniform(-0.03, 0.03), R.uniform(-0.03, 0.03), sz / 2 + (0.013 if c else 0))
            skin = R.randrange(6) if R.random() < 0.7 else -1
            uvA = sub_uv(1, k * 7); uvS = sub_uv(0, k * 7 + 1)
            jitter_box(mb, cc, (sz, sz * R.uniform(0.85, 1.1), sz * R.uniform(0.8, 1.0)), lambda fi, kk, cu: (uvS if fi == skin else uvA)(*cu), seed=100 + k)
            k += 1
        mb.obj("dice%d" % p, M, f2)
    export_food("potato_" + variant, [f0, f1, f2])
    return [f0, f1, f2]

def tomato():
    clear(); M = material("tomato", tex("tomato"), rough=0.3)
    f0, f1, f2 = empty("Form0"), empty("Form1"), empty("Form2")
    Rr, Hh, SEG, RING = 0.032, 0.05, 22, 12
    mb = MB()
    prof = []
    for i in range(RING + 1):
        th = i / RING * math.pi                       # 0 bottom .. pi top
        r = Rr * math.sin(th); z = Hh / 2 * (1 - math.cos(th))
        if i == RING: r = 0.0; z = Hh - 0.004          # the stem dimple
        if i == RING - 1: z -= 0.002
        prof.append((r, z))
    P = [[(r * (1 + 0.035 * math.cos(5 * j / SEG * 2 * math.pi) * math.sin(i / RING * math.pi)) * math.cos(j / SEG * 2 * math.pi),
           r * (1 + 0.035 * math.cos(5 * j / SEG * 2 * math.pi) * math.sin(i / RING * math.pi)) * math.sin(j / SEG * 2 * math.pi), z) for j in range(SEG)] for i, (r, z) in enumerate(prof)]
    mb.grid(P, lambda i, j: Q(0, j / SEG, 1 - i / RING), closed=True)
    # calyx: a flat green 5-point star and a short stem
    star = []
    for k in range(10):
        t = k / 10 * 2 * math.pi; rr = 0.013 if k % 2 == 0 else 0.004
        star.append((rr * math.cos(t), rr * math.sin(t), Hh - 0.0025 + (0.0015 if k % 2 else -0.0008)))
    mb.ngon(star, [Q(3, 0.5 + p[0] / 0.03, 0.5 + p[1] / 0.03) for p in star])
    lathe(mb, [(0.0018, Hh - 0.003), (0.0015, Hh + 0.006), (0.0, Hh + 0.0065)], 6, lambda i, j: Q(3, j, i / 2))
    o = mb.obj("whole", M, f0)
    # slices: 5 rounds across the fruit, 6 mm, the drawn slice face (wall, 4 locules with seeds, core), skin rim
    for i in range(5):
        zc = (i - 2) / 2.6; k = math.sqrt(1 - zc * zc)
        out = outline_ellipse(Rr * k, Rr * k, 24, wob=0.02, seed=i, lobes=5, lobe_amp=0.03)
        th = [math.atan2(y, x) for x, y in out]
        mb = MB(); rot = R.uniform(0, 6.28)
        prism(mb, out, 0, 0.006, lambda x, y, top, j: QD(1, 1.0, th[j] + rot), lambda s, i_: Q(0, s, 0.5 + 0.1 * i_))
        o = mb.obj("slice%d" % i, M, f1)
        o.rotation_euler = (0, math.radians(-12), 0); o.location = (-0.05 + i * 0.024, 0, 0.004 + 0.001 * i)
    # diced: 16 chunks, one outer face of skin each
    k = 0
    for p in range(10):
        mb = MB()
        for c in range(2 if p < 6 else 1):
            sz = R.uniform(0.011, 0.015)
            cc = (R.uniform(-0.03, 0.03), R.uniform(-0.03, 0.03), sz / 2 + (0.011 if c else 0))
            uvF = sub_uv(2, k * 5); uvS = sub_uv(0, k * 5 + 2)
            jitter_box(mb, cc, (sz, sz, sz * 0.75), lambda fi, kk, cu: (uvS if fi == 5 else uvF)(*cu), seed=200 + k, jit=0.18)
            k += 1
        mb.obj("dice%d" % p, M, f2)
    export_food("tomato", [f0, f1, f2])

# mushroom cross-section: x -1..1 across the cap, y 0..1.3 (stem 0..0.62, cap curve 0.55 + 0.75 * sqrt(1 - x^2))
def mush_outline(n_cap=14):
    pts = []
    for i in range(n_cap + 1):                        # cap top, right to left
        x = 1 - 2 * i / n_cap; x = math.copysign(abs(x) ** 0.8, x)
        pts.append((x, 0.55 + 0.75 * math.sqrt(max(0, 1 - x * x))))
    # left underside to the stem, stem down, stem bottom, up the right side
    pts += [(-0.98, 0.56), (-0.7, 0.6), (-0.32, 0.63), (-0.3, 0.3), (-0.34, 0.03), (-0.2, 0.0), (0.2, 0.0), (0.34, 0.03), (0.3, 0.3), (0.32, 0.63), (0.7, 0.6), (0.98, 0.56)]
    return pts

def mushroom():
    clear(); M = material("mushroom", tex("mushroom"))
    f0, f1, f2 = empty("Form0"), empty("Form1"), empty("Form2")
    w = import_scan(os.path.join(KIRI, "A79_Mushroom_mid.fbx"), "kiri_A79_Mushroom_mid", 0.06, 0.24, os.path.join(KIRI, "A79_Mushroom_mid_albedo.jpg"), os.path.join(KIRI, "A79_Mushroom_mid_normal.png"), rot=Matrix.Rotation(math.pi, 4, 'X'))
    w.parent = f0; w.name = "whole"
    capW = 0.058; s = capW / 2
    base = mush_outline()
    for i in range(5):
        k = [0.72, 0.92, 1.0, 0.94, 0.78][i]
        out = [(x * s * k, y * s * k) for x, y in base]   # counter-clockwise
        src = base
        mb = MB()
        prism(mb, out, 0, 0.003, lambda x, y, top, j: Q(1, (src[j][0] + 1) / 2, src[j][1] / 1.3, inset=False),
              lambda s_, i_: Q(0, s_, 0.3 + 0.4 * i_))
        o = mb.obj("slice%d" % i, M, f1)
        o.rotation_euler = (0, math.radians(-8), math.radians(-90)); o.location = (-0.045 + i * 0.024, 0, 0.004 + 0.0012 * i)
    k = 0
    for p in range(9):
        mb = MB()
        for c in range(2 if p < 5 else 1):
            sz = R.uniform(0.009, 0.013)
            cc = (R.uniform(-0.026, 0.026), R.uniform(-0.026, 0.026), sz / 2 + (0.01 if c else 0))
            skin = 5 if R.random() < 0.5 else -1
            uvF = sub_uv(2, k * 3); uvS = sub_uv(0, k * 3 + 1); uvG = sub_uv(3, k * 3 + 2)
            jitter_box(mb, cc, (sz, sz * 0.9, sz * 0.7), lambda fi, kk, cu: (uvS if fi == skin else (uvG if fi == 4 and skin >= 0 else uvF))(*cu), seed=300 + k)
            k += 1
        mb.obj("chop%d" % p, M, f2)
    export_food("mushroom", [f0, f1, f2])

def corn():
    clear(); M = material("corn", tex("corn"), tex("corn", "normal"), rough=0.45)
    f0, f1, f2 = empty("Form0"), empty("Form1"), empty("Form2")
    LEN, RAD, SEG, NL = 0.17, 0.022, 16, 14
    def radius(t): return RAD * (1 - 0.32 * t * t) * (math.sqrt(max(0, 1 - ((t - 0.93) / 0.07) ** 2)) if t > 0.93 else 1)
    def ring(t, x0=-LEN / 2):
        r = radius(t); return [(x0 + t * LEN, r * math.cos(j / SEG * 2 * math.pi), RAD + r * math.sin(j / SEG * 2 * math.pi)) for j in range(SEG)]
    ts = [i / NL for i in range(NL)] + [0.965, 1.0]
    mb = MB()
    mb.grid([ring(t) for t in ts], lambda i, j: (j / SEG, 0.5 + 0.49 * ts[i]), closed=True)
    # the snapped-off stem end: the cob face
    mb.ngon(list(reversed(ring(0))), [QD(2, 1.0, -j / SEG * 2 * math.pi) for j in reversed(range(SEG))])
    # a short pale shank
    sh = [[(-LEN / 2 - d, 0.008 * math.cos(j / 8 * 2 * math.pi), RAD + 0.008 * math.sin(j / 8 * 2 * math.pi)) for j in range(8)] for d in (0.0, 0.012)]
    mb.grid(sh, lambda i, j: Q(2, 0.5, 0.5), closed=True, flip=True)
    mb.obj("ear", M, f0)
    # rounds: 4 cobbettes, cob face both ends; two stand on end, two lie
    cuts = [0.04, 0.27, 0.5, 0.72, 0.92]
    for i in range(4):
        t0, t1 = cuts[i], cuts[i + 1]; mb = MB()
        tt = [t0, (t0 + t1) / 2, t1]
        mb.grid([ring(t, 0) for t in tt], lambda a_, j: (j / SEG, 0.5 + 0.49 * tt[a_]), closed=True)
        mb.ngon(list(reversed(ring(t0, 0))), [QD(2, 1.0, -j / SEG * 2 * math.pi) for j in reversed(range(SEG))])
        mb.ngon(ring(t1, 0), [QD(2, radius(t1) / radius(t0), j / SEG * 2 * math.pi) for j in range(SEG)])
        o = mb.obj("round%d" % i, M, f1)
        if i % 2 == 0: o.rotation_euler = (0, math.radians(90), 0); o.location = (-0.045 + i * 0.03, 0.0, (t1 - t0) * LEN / 2)
        else: o.rotation_euler = (0, 0, math.radians(R.uniform(-30, 30))); o.location = (-0.045 + i * 0.03, 0.02, radius(t0))
    # kernels cut off the cob: 36 small kernels in 9 clumps
    for p in range(9):
        mb = MB()
        for c in range(4):
            cc = (R.uniform(-0.008, 0.008), R.uniform(-0.008, 0.008), 0.003 + R.uniform(0, 0.003))
            jitter_box(mb, cc, (0.008, 0.007, 0.0045), lambda fi, kk, cu: Q(3, 0.2 + 0.6 * cu[0], (0.2 + 0.6 * cu[1]) if fi < 4 else 0.85), seed=400 + p * 4 + c, jit=0.12)
        o = mb.obj("kernels%d" % p, M, f2); o.location = (R.uniform(-0.03, 0.03), R.uniform(-0.03, 0.03), o.location.z)
    export_food("corn", [f0, f1, f2])

def leaf_mesh(mb, length, width, cup, seed, xform):
    r = random.Random(seed); NU, NV = 7, 9
    P = []
    for i in range(NV):
        v = i / (NV - 1); w = width * (math.sin(math.pi * (0.12 + 0.86 * v)) ** 0.7)
        row = []
        for j in range(NU):
            u = j / (NU - 1) * 2 - 1
            x = v * length; y = u * w / 2
            z = cup * u * u * (0.4 + v) + 0.003 * math.sin(9 * v + 3 * u + seed) * abs(u)
            row.append(tuple(xform @ Vector((x, y, z))))
        P.append(row)
    uv = lambda i, j: (0.5 * (0.02 + 0.96 * j / (NU - 1)), 0.02 + 0.96 * i / (NV - 1))
    mb.grid(P, uv, smooth=True, flip=True)
    P2 = [[tuple(Vector(p) - (xform.to_3x3() @ Vector((0, 0, 0.0006)))) for p in row] for row in P]
    mb.grid(P2, uv, smooth=True)

def lettuce():
    clear(); M = material("lettuce", tex("lettuce"))
    f0, f1, f2 = empty("Form0"), empty("Form1"), empty("Form2")
    w = import_scan(os.path.join(KIRI, "A96_Cabbage_mid.fbx"), "kiri_A96_Cabbage_mid", 0.19, 0.34, os.path.join(KIRI, "A96_Cabbage_mid_albedo.jpg"), os.path.join(KIRI, "A96_Cabbage_mid_normal.png"))
    w.parent = f0; w.name = "head"
    # leaves pulled off by hand: 5 cupped, wavy leaves in a loose pile
    for i in range(5):
        mb = MB()
        xf = Matrix.Translation((-0.06, 0, 0.004 + i * 0.004)) @ Matrix.Rotation(R.uniform(-0.6, 0.6), 4, 'Z')
        leaf_mesh(mb, R.uniform(0.11, 0.14), R.uniform(0.08, 0.1), 0.02, i, Matrix.Translation((R.uniform(-0.02, 0.02), R.uniform(-0.02, 0.02), 0)) @ xf)
        mb.obj("leaf%d" % i, M, f1)
    # shredded: 10 tangles of thin curled ribbons
    for p in range(10):
        mb = MB()
        for c in range(4):
            L = R.uniform(0.04, 0.065); wd = R.uniform(0.0035, 0.005); NS = 6; ph = R.uniform(0, 6.28); yaw = R.uniform(0, 6.28)
            rot = Matrix.Rotation(yaw, 3, 'Z'); off = Vector((R.uniform(-0.01, 0.01), R.uniform(-0.01, 0.01), 0.002 + c * 0.0015))
            P = [[tuple(off + rot @ Vector((s / NS * L - L / 2, e * wd + 0.006 * math.sin(s / NS * 3 + ph), 0.003 * math.sin(s / NS * 5 + ph) + 0.003))) for e in (-0.5, 0.5)] for s in range(NS + 1)]
            v0 = R.uniform(0, 0.6)
            uv = lambda i, j: (0.5 + 0.5 * (0.1 + 0.8 * j), v0 + 0.4 * i / NS)
            mb.grid(P, uv, flip=True); P2 = [[(x, y, z - 0.0005) for x, y, z in row] for row in P]; mb.grid(P2, uv)
        o = mb.obj("shred%d" % p, M, f2); o.location = (R.uniform(-0.035, 0.035), R.uniform(-0.035, 0.035), o.location.z)
    export_food("lettuce", [f0, f1, f2])

def chicken():
    clear(); M = material("chicken", tex("chicken"), tex("chicken", "normal"), rough=0.35, tint=(1.0, 0.8, 0.78))
    f0, f1, f2 = empty("Form0"), empty("Form1"), empty("Form2")
    L, W, T, SEG, RING = 0.075, 0.042, 0.03, 18, 9
    mb = MB(); P = []
    for i in range(RING + 1):
        ph = i / RING * math.pi
        row = []
        for j in range(SEG):
            th = j / SEG * 2 * math.pi
            x = L * math.cos(th) * math.sin(ph); y = W * math.sin(th) * math.sin(ph)
            y *= 1 - 0.45 * max(0, x / L)            # teardrop: narrow tenderloin end
            x += 0.006 * math.sin(th * 2) * math.sin(ph)
            z = T * math.cos(ph); z = z if z > 0 else z * 0.25
            row.append((x, y, z + T * 0.25))
        P.append(row)
    mb.grid(P, lambda i, j: Q(0, 0.5 + 0.5 * P[i][j % SEG][0] / L, 0.5 + 0.5 * P[i][j % SEG][1] / W), closed=True, flip=True)
    mb.obj("breast", M, f0)
    # strips: 5 long rounded sticks, fibre texture along them
    for i in range(5):
        mb = MB(); NS, NA = 6, 8; Ls = R.uniform(0.1, 0.13); wd, hh = R.uniform(0.011, 0.014), R.uniform(0.007, 0.009)
        P = [[(s / NS * Ls - Ls / 2, wd * math.cos(a_ / NA * 2 * math.pi) * (1 - 0.6 * (2 * s / NS - 1) ** 6), hh * math.sin(a_ / NA * 2 * math.pi) * (1 - 0.6 * (2 * s / NS - 1) ** 6)) for a_ in range(NA)] for s in range(NS + 1)]
        mb.grid(P, lambda ii, j: Q(1, j / NA, ii / NS), closed=True)
        for end in (0, NS):
            ring_ = P[end] if end else list(reversed(P[end])); mb.ngon(ring_, [Q(1, 0.5 + 0.3 * math.cos(k), 0.5 + 0.3 * math.sin(k)) for k in range(NA)])
        o = mb.obj("strip%d" % i, M, f1); o.location = (R.uniform(-0.01, 0.01), -0.04 + i * 0.02, hh + 0.002 + (0.008 if i == 2 else 0)); o.rotation_euler = (0, 0, math.radians(R.uniform(-8, 8)))
    k = 0
    for p in range(9):
        mb = MB()
        for c in range(2 if p < 5 else 1):
            sz = R.uniform(0.016, 0.021)
            cc = (R.uniform(-0.035, 0.035), R.uniform(-0.035, 0.035), sz * 0.4 + (0.014 if c else 0))
            uvR = sub_uv(0, k * 3); uvC = sub_uv(1, k * 3 + 1)
            jitter_box(mb, cc, (sz, sz * 0.9, sz * 0.75), lambda fi, kk, cu: (uvR if fi == 5 else uvC)(*cu), seed=500 + k, jit=0.15)
            k += 1
        mb.obj("cube%d" % p, M, f2)
    export_food("chicken", [f0, f1, f2])

def bread():
    clear(); M = material("bread", tex("bread"), tex("bread", "normal"))
    f0, f1 = empty("Form0"), empty("Form1")
    bdir = os.path.join(ASSETS, "Campsite", "Scans", "bread_loaf")
    w = import_scan(os.path.join(bdir, "bread_loaf.fbx"), "bread_scan", 0.26, 0.4, os.path.join(bdir, "3DBread001_SQ-2K-JPG_Color.jpg"), os.path.join(bdir, "3DBread001_SQ-2K-JPG_NormalGL.jpg"))
    w.parent = f0; w.name = "loaf"
    dims = Vector(w["dims"]); L = max(dims.x, dims.y); Wd = min(dims.x, dims.y); Hh = dims.z
    print("BREAD loaf dims", tuple(round(d, 3) for d in dims))
    # slices of the loaf's cross-section: flat bottom, domed top; crust band 4 mm round the crumb face
    def profile(k, n=20):
        pts = []
        for i in range(n):
            t = i / n * 2 * math.pi
            x = math.cos(t); y = math.sin(t)
            if y < 0: y = -0.12 * (1 - x ** 8) ** 0.5   # flat-ish bottom
            pts.append((x * Wd / 2 * k, (y * 0.88 + 0.12) * Hh * k))
        return pts
    for i in range(7):
        t = (i - 3) / 3.6; k = math.sqrt(max(0.3, 1 - t * t))
        out = profile(k); cx = sum(p[0] for p in out) / len(out); cy = sum(p[1] for p in out) / len(out)
        sc_ = 1 - 0.005 / (Wd / 2 * k)
        inner = [(cx + (x - cx) * sc_, cy + (y - cy) * sc_) for x, y in out]
        mb = MB(); n = len(out); th = 0.012
        uvc = lambda x, y: Q(1, 0.5 + x / Wd, 0.1 + 0.8 * y / Hh)
        for z, up in ((th, True), (0, False)):
            ring_o = [(x, y, z) for x, y in out]; ring_i = [(x, y, z) for x, y in inner]
            idx = range(n) if up else reversed(range(n))
            mb.ngon([ring_i[j] for j in idx], [uvc(*inner[j]) for j in (range(n) if up else reversed(range(n)))])
            for j in range(n):
                j1 = (j + 1) % n
                q = [ring_o[j], ring_o[j1], ring_i[j1], ring_i[j]] if up else [ring_o[j1], ring_o[j], ring_i[j], ring_i[j1]]
                mb.ngon(q, [Q(2, j / n, 0.2), Q(2, (j + 1) / n, 0.2), Q(2, (j + 1) / n, 0.3), Q(2, j / n, 0.3)])
        P = [[(x, y, 0) for x, y in out], [(x, y, th) for x, y in out]]
        mb.grid(P, lambda i_, j: Q(0, j / n, 0.3 + 0.4 * i_), closed=True)
        o = mb.obj("slice%d" % i, M, f1)
        # lying flat, shingled
        o.rotation_euler = (0, math.radians(-6), 0); o.location = (-0.11 + i * 0.038, 0, 0.008 + i * 0.0025)
    # slices are built in x/y with thickness on z: they already lie flat
    export_food("bread", [f0, f1])

def egg():
    clear(); M = material("egg", tex("egg"), rough=0.4)
    f0, f1 = empty("Form0"), empty("Form1")
    Hh, Rm, SEG, RING = 0.058, 0.0215, 14, 10
    prof = []
    for i in range(RING + 1):
        t = i / RING; z = Hh * (1 - math.cos(t * math.pi)) / 2
        r = Rm * math.sin(t * math.pi) * (1 - 0.18 * (z / Hh))
        prof.append((r, z))
    mb = MB(); lathe(mb, prof, SEG, lambda i, j: Q(0, j, i / RING)); mb.obj("egg", M, f0)
    # cracked into the pan: a lacy white and a domed yolk
    mb = MB(); out = outline_ellipse(0.046, 0.04, 22, wob=0.12, seed=3)
    prism(mb, out, 0, 0.003, lambda x, y, top, j: Q(1, 0.5 + x / 0.1, 0.5 + y / 0.1), lambda s, i_: Q(1, s, 0.5))
    mb.obj("white", M, f1)
    mb = MB(); yp = [(0.0145 * math.cos(a_), 0.0035 + 0.009 * math.sin(a_)) for a_ in [k / 5 * math.pi / 2 for k in range(6)]]
    lathe(mb, yp, 12, lambda i, j: Q(2, j, i / 5))
    y = mb.obj("yolk", M, f1); y.location = (0.006, -0.004, y.location.z)
    export_food("egg", [f0, f1])

def patty():
    clear(); M = material("mince", os.path.join(ASSETS, "Cooking", "Models", "beef", "mince_detail.jpg"), tint=(0.86, 0.27, 0.3))
    f0 = empty("Form0")
    out = outline_ellipse(0.054, 0.054, 22, wob=0.05, seed=9)
    mb = MB()
    # top as a fan with a slightly domed centre, rounded edge, flat bottom
    ring1 = [(x * 0.82, y * 0.82) for x, y in out]
    top = mb.v((0, 0, 0.0135)); T1 = [mb.v((x, y, 0.0125 + R.uniform(-0.0008, 0.0008))) for x, y in ring1]
    T0 = [mb.v((x, y, 0.009)) for x, y in out]; B0 = [mb.v((x * 0.97, y * 0.97, 0.0)) for x, y in out]
    uvp = lambda p: (0.5 + p.co.x / 0.12, 0.5 + p.co.y / 0.12)
    n = len(out)
    for j in range(n):
        j1 = (j + 1) % n
        mb.face([top, T1[j], T1[j1]], [uvp(top), uvp(T1[j]), uvp(T1[j1])], True)
        mb.face([T1[j], T0[j], T0[j1], T1[j1]], [uvp(T1[j]), uvp(T0[j]), uvp(T0[j1]), uvp(T1[j1])], True)
        mb.face([T0[j], B0[j], B0[j1], T0[j1]], [uvp(T0[j]), (j / n, 0.1), (j1 / n, 0.1), uvp(T0[j1])], True)
    mb.ngon([B0[j].co.copy() for j in reversed(range(n))], [uvp(B0[j]) for j in reversed(range(n))])
    mb.obj("patty", M, f0)
    export_food("patty", [f0])

# =================================================================================================== pantry
def C(cx, cy, u, v, inset=0.03):
    """pantry atlas cell (cx, cy) of 4x4, image rows from the top"""
    u = inset + (1 - 2 * inset) * min(max(u, 0), 1); v = inset + (1 - 2 * inset) * min(max(v, 0), 1)
    return ((cx + u) / 4, 1 - (cy + 1 - v) / 4)

def bottle(name, prof_body, prof_cap, body, cap, top_cell):
    clear(); M = material("pantry", tex("pantry"), rough=0.35); f0 = empty("Form0")
    mb = MB(); hb = prof_body[-1][1]
    def buv(i, j):
        if j <= 0.5: return C(*body, j * 2, prof_body[i][1] / hb, inset=0.0)
        return C(*body, 0.985, prof_body[i][1] / hb, inset=0.0)   # the label's plain edge colour round the back
    lathe(mb, prof_body, 18, buv)
    mb.ngon([(prof_body[0][0] * math.cos(-k / 18 * 6.283), prof_body[0][0] * math.sin(-k / 18 * 6.283), 0) for k in range(18)], [C(*top_cell, 0.5, 0.5)] * 18)
    lathe(mb, prof_cap, 12, lambda i, j: C(*cap, j, i / (len(prof_cap) - 1)))
    rt, zt = prof_cap[-1]
    if rt > 0: mb.ngon([(rt * math.cos(k / 12 * 6.283), rt * math.sin(k / 12 * 6.283), zt) for k in range(12)], [C(*cap, 0.5, 0.5)] * 12)
    mb.obj(name, M, f0)
    export_food("pantry_" + name, [f0])
    return f0

def pantry():
    out = {}
    # hot chili sauce squeeze bottle (the label wraps once round the body)
    out["chili"] = bottle("chili_sauce",
        [(0.026, 0.0), (0.028, 0.004), (0.028, 0.12), (0.025, 0.14), (0.016, 0.158), (0.012, 0.165)],
        [(0.0125, 0.163), (0.0125, 0.182), (0.008, 0.186), (0.004, 0.2), (0.0, 0.203)], (0, 0), (1, 0), (0, 3))
    out["bbq"] = bottle("bbq_sauce",
        [(0.032, 0.0), (0.035, 0.005), (0.035, 0.13), (0.03, 0.155), (0.018, 0.17), (0.016, 0.185)],
        [(0.0175, 0.182), (0.0175, 0.205), (0.0165, 0.208), (0.0, 0.209)], (2, 0), (3, 0), (1, 3))
    out["mayo"] = bottle("mayo",
        [(0.042, 0.0), (0.045, 0.004), (0.045, 0.1), (0.043, 0.108), (0.041, 0.112)],
        [(0.0455, 0.108), (0.0455, 0.128), (0.044, 0.131), (0.0, 0.132)], (0, 1), (1, 1), (3, 3))
    # ramen: three pillow packs with crimped ends, stacked
    clear(); M = material("pantry", tex("pantry")); f0 = empty("Form0")
    for k in range(3):
        mb = MB(); NX, NY = 8, 6; Lx, Ly, Hz = 0.13, 0.11, 0.028
        def pz(i, j, s):
            u = i / NX * 2 - 1; v = j / NY * 2 - 1
            bulge = (1 - u ** 4) * (1 - v ** 6)
            return s * Hz / 2 * (0.15 + 0.85 * bulge)
        for s in (1, -1):
            P = [[(i / NX * Lx - Lx / 2, j / NY * Ly - Ly / 2, Hz / 2 + pz(i, j, s)) for j in range(NY + 1)] for i in range(NX + 1)]
            cell = (2, 1) if s > 0 else (3, 1)
            mb.grid(P, lambda i, j: C(*cell, i / NX, j / NY), smooth=True, flip=(s > 0))
        o = mb.obj("ramen%d" % k, M, f0); o.location = (R.uniform(-0.004, 0.004), R.uniform(-0.004, 0.004), 0.016 + k * 0.03); o.rotation_euler = (0, 0, math.radians(R.uniform(-6, 6)))
    export_food("pantry_ramen", [f0]); out["ramen"] = f0
    # rice sack: a stuffed woven bag, printed front, sewn top
    clear(); M = material("pantry", tex("pantry")); f0 = empty("Form0"); mb = MB()
    Wx, Dy, Hz, NA, NZ = 0.22, 0.09, 0.32, 24, 8
    P = []
    for i in range(NZ + 1):
        z = i / NZ * Hz; t = i / NZ
        pinch = 1 - 0.55 * max(0, (t - 0.85) / 0.15) ** 1.5
        row = []
        for j in range(NA):
            a_ = j / NA * 2 * math.pi; c, s = math.cos(a_), math.sin(a_)
            sq = lambda x: math.copysign(abs(x) ** 0.45, x)
            row.append((Wx / 2 * sq(c) * (0.92 + 0.08 * math.sin(t * math.pi)), Dy / 2 * sq(s) * pinch * (0.75 + 0.25 * math.sin(t * math.pi)), z))
        P.append(row)
    def ruv(i, j):   # front half (y < 0) carries the 2-cell print, the back plain weave
        f = j / NA
        if 0.5 <= f <= 1.0: return ((f - 0.5) * 2 * 0.5 * 0.94 + 0.015, 1 - (2 + 1 - (0.05 + 0.9 * i / NZ)) / 4)
        return C(0, 2, 0.05 + 0.2 * f, i / NZ)
    mb.grid(P, ruv, closed=True)
    mb.ngon([P[0][j] for j in reversed(range(NA))], [C(0, 2, 0.1, 0.1)] * NA)
    top = P[-1]; mb.ngon(top, [C(0, 2, 0.1, 0.9)] * NA)
    mb.obj("rice_sack", M, f0); export_food("pantry_rice", [f0]); out["rice"] = f0
    # egg carton, half dozen: open moulded-pulp tray, 2 x 3 cups (cup centres x -0.05/0/0.05, y +-0.026)
    clear(); M = material("pantry", tex("pantry")); f0 = empty("Form0"); mb = MB()
    for cx in (-0.05, 0.0, 0.05):
        for cy in (-0.026, 0.026):
            prof = [(0.012, 0.0), (0.018, 0.006), (0.022, 0.018), (0.025, 0.03)]
            for fl in (False, True):
                V = lathe(mb, [(r - (0.0008 if fl else 0), z + (0.0008 if fl else 0)) for r, z in prof], 10, lambda i, j: C(2, 2, j, i / 3), flip=fl)
                for row in V:
                    for v in set(row): v.co.x += cx; v.co.y += cy
            mb.ngon([(cx + 0.0115 * math.cos(k / 10 * 6.283), cy + 0.0115 * math.sin(k / 10 * 6.283), 0.0008) for k in range(10)], [C(2, 2, 0.5, 0.5)] * 10)
    for (x0, y0, x1, y1) in [(-0.078, -0.054, 0.078, -0.048), (-0.078, 0.048, 0.078, 0.054), (-0.078, -0.048, -0.072, 0.048), (0.072, -0.048, 0.078, 0.048)]:
        prism(mb, [(x0, y0), (x1, y0), (x1, y1), (x0, y1)], 0.02, 0.031, lambda x, y, top, j: C(2, 2, 0.5, 0.5), lambda s, i_: C(2, 2, s, i_))
    mb.obj("carton", M, f0); export_food("pantry_carton", [f0]); out["carton"] = f0
    # chicken tray: white foam with a raised rim
    clear(); M = material("pantry", tex("pantry")); f0 = empty("Form0"); mb = MB()
    outer = [(-0.14, -0.1), (0.14, -0.1), (0.14, 0.1), (-0.14, 0.1)]
    prism(mb, outer, 0, 0.006, lambda x, y, top, j: C(3, 2, 0.5 + x / 0.3, 0.5 + y / 0.22), lambda s, i_: C(3, 2, s, i_))
    for (x0, y0, x1, y1) in [(-0.14, -0.1, 0.14, -0.088), (-0.14, 0.088, 0.14, 0.1), (-0.14, -0.088, -0.128, 0.088), (0.128, -0.088, 0.14, 0.088)]:
        prism(mb, [(x0, y0), (x1, y0), (x1, y1), (x0, y1)], 0.006, 0.018, lambda x, y, top, j: C(3, 2, 0.5, 0.5), lambda s, i_: C(3, 2, s, i_))
    mb.obj("tray", M, f0); export_food("pantry_tray", [f0]); out["tray"] = f0
    return out

# =================================================================================================== before (old primitives)
def before_render():
    """the old forms (CookingTestBuild potato Prim calls, CampsitePlaceholders spheres/capsules) for comparison"""
    def prim(kind, loc, scale, rot, mat):
        if kind == "cyl": bpy.ops.mesh.primitive_cylinder_add(vertices=24, radius=0.5, depth=2)
        elif kind == "cube": bpy.ops.mesh.primitive_cube_add(size=1)
        else: bpy.ops.mesh.primitive_uv_sphere_add(radius=0.5, segments=24, ring_count=12)
        o = bpy.context.object; o.location = loc; o.scale = scale; o.rotation_euler = rot; o.data.materials.append(mat); return o
    # potato forms (Unity y-up -> Blender z-up: swap)
    clear(); fl = material("pflesh", os.path.join(ASSETS, "Cooking", "Models", "potato", "potato_flesh.jpg"))
    w = import_scan(os.path.join(KIRI, "A110_Potato_mid.fbx"), "kiri_A110_Potato_mid", 0.09, 1.0, os.path.join(KIRI, "A110_Potato_mid_albedo.jpg")); w.location.x = -0.12
    for i in range(5): prim("cyl", (0.0 - 0.04 + i * 0.02, 0, 0.005 + i * 0.002), ((0.05 - abs(i - 2) * 0.006), (0.045 - abs(i - 2) * 0.005), 0.005), (0, math.radians(10), 0), fl)
    r = random.Random(7)
    for i in range(10): prim("cube", (0.13 + (r.random() - 0.5) * 0.07, (r.random() - 0.5) * 0.07, 0.009 + (i % 3) * 0.016), (0.018,) * 3, (0, 0, r.random() * 1.57), fl)
    render("potato", tag="before")
    clear()
    red = flat_material("tomato", (0.8, 0.12, 0.08), 0.4); corn_ = flat_material("corn", (0.95, 0.8, 0.25)); husk = flat_material("husk", (0.55, 0.65, 0.3))
    chick = flat_material("chicken", (0.95, 0.75, 0.68)); tray = flat_material("tray", (0.9, 0.9, 0.9)); pat = flat_material("patty", (0.55, 0.28, 0.22))
    egg = flat_material("egg", (0.93, 0.88, 0.78)); cart = flat_material("carton", (0.7, 0.68, 0.62))
    for k in range(3): prim("sph", (-0.05 + k * 0.05, (k % 2) * 0.03, 0.0275), (0.065, 0.065, 0.055), (0, 0, 0), red)
    for k in range(3):
        prim("sph", (0.2, -0.06 + k * 0.06, 0.025), (0.2, 0.05, 0.05), (0, 0, 0), corn_); prim("sph", (0.1, -0.06 + k * 0.06, 0.025), (0.1, 0.045, 0.045), (0, 0, 0), husk)
    prim("cube", (0.45, 0, 0.01), (0.28, 0.2, 0.02), (0, 0, 0), tray)
    prim("sph", (0.39, 0, 0.035), (0.12, 0.08, 0.035), (0, 0, 0), chick); prim("sph", (0.52, 0.01, 0.035), (0.12, 0.08, 0.035), (0, 0, 0), chick)
    for k in range(3): prim("cyl", (0.68 + k * 0.07, 0.0, 0.008), (0.05, 0.05, 0.008), (0, 0, 0), pat)
    prim("cube", (1.05, 0, 0.035), (0.3, 0.1, 0.07), (0, 0, 0), cart)
    for k in range(6): prim("sph", (1.05 - 0.11 + k * 0.044, 0, 0.085), (0.042, 0.042, 0.055), (0, 0, 0), egg)
    render("table_food", tag="before")
    clear(); fl2 = flat_material("x", (1, 1, 1))
    for name, rgb, h, r_, x in [("sriracha", (0.85, 0.12, 0.05), 0.16, 0.03, 0), ("bbq", (0.28, 0.08, 0.04), 0.2, 0.035, 0.1), ("mayo", (0.97, 0.96, 0.88), 0.12, 0.045, 0.21)]:
        prim("cyl", (x, 0, h / 2), (r_ * 2, r_ * 2, h / 2), (0, 0, 0), flat_material(name, rgb))
    for k in range(3): prim("cube", (0.36, 0, 0.016 + k * 0.032), (0.13, 0.11, 0.03), (0, 0, 0), flat_material("ramen", (0.95, 0.5, 0.1)))
    prim("cube", (0.6, 0, 0.17), (0.22, 0.09, 0.34), (0, 0, 0), flat_material("rice", (0.95, 0.94, 0.9)))
    render("pantry", tag="before")

# =================================================================================================== run
os.makedirs(RENDERS, exist_ok=True)
if "before" in a[3:]:
    before_render()
else:
    for fn, args in [(potato, ("a", "A110_Potato_mid")), (potato, ("b", "A144_Potato_mid")), (tomato, ()), (mushroom, ()), (corn, ()), (lettuce, ()), (chicken, ()), (bread, ()), (egg, ()), (patty, ())]:
        fn(*args)
        forms = sorted([o for o in bpy.data.objects if o.type == "EMPTY" and o.name.startswith("Form")], key=lambda o: o.name)
        render(fn.__name__ + ("_" + args[0] if args else ""), forms)
    ps = pantry()
    # one shot of all the pantry stand-ins together
    clear(); x = 0.0
    for n in ["chili_sauce", "bbq_sauce", "mayo", "ramen", "rice", "carton", "tray"]:
        before = set(bpy.data.objects)
        bpy.ops.import_scene.fbx(filepath=os.path.join(FOOD, "pantry", "pantry_" + n + ".fbx"))
        new = [o for o in bpy.data.objects if o not in before]
        for o in new:
            if o.type == "MESH":
                for s in o.material_slots: s.material = material("pantry", tex("pantry"), rough=0.35)
        roots = [o for o in new if o.parent is None]
        bpy.context.view_layer.update()
        ms = [o for o in new if o.type == "MESH"]
        lo = min((o.matrix_world @ Vector(b)).x for o in ms for b in o.bound_box); hi = max((o.matrix_world @ Vector(b)).x for o in ms for b in o.bound_box)
        for r_ in roots: r_.location.x += x - lo
        x += hi - lo + 0.04
    render("pantry")
    json.dump(MANIFEST, open(os.path.join(RENDERS, "manifest.json"), "w"), indent=1)
