# Round 13 pantry models (Cor's 12-03 VR notes #14 #15 #16), Blender 4.5, nothing AI-generated:
#   blender -b --factory-startup --python make_r13_models.py -- <Unity Assets> <out Assets root> <mirror dl dir> <renders dir>
# Run make_r13_textures.py first (the renders use its maps). Writes under <out>/Cooking/Models/ (metres, base on z = 0,
# FBX as make_cut_food.export_food: -Z forward, Y up):
#   food/pantry/pantry_<chili_sauce|bbq_sauce|mayo>_r13.fbx   the round 9 bottles (The Base Mesh sauce_bottle, bottle_02,
#       glass_jar_01) with new UVs: the whole way round onto their own 1024 map set (front label, back label, cap, bottom)
#   food/sardine/sardine_tin.fbx   tin_body (rounded tray, rolled rim, sauce on its floor) + lid_0..lid_7: the lid in 8
#       strips across the tin, each object's origin on its hinge edge (lid_0 at the far end, lid_7 at the ring end, the
#       ring pull on lid_7); the size and the label are the Poly Haven Long Life Food scan's sardine tin, x 0.8
#   food/sardine/sardine.fbx   one small sardine lying on its side (Form0 > fish), tail fin, cut end
#   cookware/pot_enamel/pot_enamel.fbx   Poly Haven Pot Enamel 01 without its lid
#   cookware/bowls/bowl_enamel.fbx, bowl_ceramic.fbx   The Base Mesh bowl_01 / bowl_02 with round UVs (outside / inside)
import bpy, bmesh, sys, os, math, json
from mathutils import Vector, Matrix

a = sys.argv[sys.argv.index("--") + 1:]
UA, OUT, DL, RENDERS = a[0], a[1], a[2], a[3]
M = os.path.join(OUT, "Cooking", "Models")
INFO = {}

def clear():
    for o in list(bpy.data.objects): bpy.data.objects.remove(o)
    for m in list(bpy.data.meshes): bpy.data.meshes.remove(m)

def empty(name, parent=None):
    e = bpy.data.objects.new(name, None); bpy.context.scene.collection.objects.link(e); e.parent = parent; return e

def mesh_obj(name, bm, mat=None, parent=None, smooth=True):
    me = bpy.data.meshes.new(name); bm.to_mesh(me); bm.free()
    for p in me.polygons: p.use_smooth = smooth
    o = bpy.data.objects.new(name, me); bpy.context.scene.collection.objects.link(o); o.parent = parent
    if mat: me.materials.append(mat)
    return o

def tris(o): return sum(len(p.vertices) - 2 for p in o.data.polygons)

def material(name, albedo, rough=0.5, metal=0.0):
    m = bpy.data.materials.get(name)
    if m: return m
    m = bpy.data.materials.new(name); m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]; b.inputs["Roughness"].default_value = rough; b.inputs["Metallic"].default_value = metal
    if albedo and os.path.exists(albedo):
        t = m.node_tree.nodes.new("ShaderNodeTexImage"); t.image = bpy.data.images.load(albedo); m.node_tree.links.new(t.outputs[0], b.inputs["Base Color"])
    return m

def export(path, objs=None):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    for o in (objs or bpy.data.objects): o.select_set(True)
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={"EMPTY", "MESH"}, apply_scale_options="FBX_SCALE_ALL",
                             axis_forward="-Z", axis_up="Y", mesh_smooth_type="OFF", path_mode="STRIP", use_mesh_modifiers=True, add_leaf_bones=False)
    ms = [o for o in (objs or bpy.data.objects) if o.type == "MESH"]
    lo = [min((o.matrix_world @ Vector(b))[i] for o in ms for b in o.bound_box) for i in range(3)]
    hi = [max((o.matrix_world @ Vector(b))[i] for o in ms for b in o.bound_box) for i in range(3)]
    INFO[os.path.basename(path)] = {"tris": sum(tris(o) for o in ms), "size": [round(hi[i] - lo[i], 4) for i in range(3)], "objects": [o.name for o in ms]}
    print("EXPORT", path, json.dumps(INFO[os.path.basename(path)]))

def import_objs(path):
    before = set(bpy.data.objects)
    if path.endswith(".fbx"): bpy.ops.import_scene.fbx(filepath=path)
    else: bpy.ops.import_scene.gltf(filepath=path)
    new = [x for x in bpy.data.objects if x not in before]
    ms = [x for x in new if x.type == "MESH"]
    for x in ms:
        x.data.transform(x.matrix_world); x.parent = None; x.matrix_world = Matrix.Identity(4)
    for x in new:
        if x.type != "MESH": bpy.data.objects.remove(x)
    return ms

def wrap(ang, ref):
    while ang - ref > math.pi: ang -= 2 * math.pi
    while ref - ang > math.pi: ang += 2 * math.pi
    return ang

# ------------------------------------------------------------------------------------------------- #14 bottles
def bottle(name, body_top, cap_from):
    clear()
    ms = import_objs(os.path.join(UA, "Cooking", "Models", "food", "pantry", "pantry_" + name + ".fbx"))
    o = ms[0]; o.name = name; o.data.name = name
    o.data.materials.clear(); o.data.materials.append(material("bottle_" + name, os.path.join(M, "food", "pantry", "bottle_" + name + "_albedo.png"), 0.3))
    me = o.data
    zs = [v.co.z for v in me.vertices]; top = max(zs); R = max(math.hypot(v.co.x, v.co.y) for v in me.vertices)
    print("BOTTLE", name, "z", round(min(zs), 4), round(top, 4), "r", round(R, 4))
    while me.uv_layers: me.uv_layers.remove(me.uv_layers[0])
    uvl = me.uv_layers.new(name="UVMap")
    for p in me.polygons:
        c = p.center
        ac = math.atan2(c.y, c.x) % (2 * math.pi)
        bottom = p.normal.z < -0.9 and c.z < 0.01
        for li in p.loop_indices:
            v = me.vertices[me.loops[li].vertex_index].co
            if bottom:
                uvl.data[li].uv = (0.75 + 0.25 * (0.5 + v.x / (2.05 * R)), 0.25 * (0.5 + v.y / (2.05 * R))); continue
            ang = wrap(math.atan2(v.y, v.x) % (2 * math.pi), ac) if math.hypot(v.x, v.y) > 1e-5 else ac
            if c.z >= cap_from:
                uvl.data[li].uv = (0.75 * ang / (2 * math.pi), 0.25 * min(1.0, max(0.0, (v.z - cap_from) / max(1e-4, top - cap_from)))); continue
            vv = min(1.0, max(0.0, v.z / body_top)) if c.z < body_top else 0.995
            uvl.data[li].uv = (ang / (2 * math.pi), 0.25 + 0.75 * vv)
    f0 = empty("Form0"); o.parent = f0
    export(os.path.join(M, "food", "pantry", "pantry_" + name + "_r13.fbx"))
    return [f0, o]

# ------------------------------------------------------------------------------------------------- #15 sardine tin
L, W, H, CR = 0.105, 0.064, 0.021, 0.013
NSEG = 8

def outline(l, w, r, n=10):
    """rounded rectangle centred on 0, counter-clockwise, n points per corner"""
    pts = []
    for cx, cy, a0 in [(l / 2 - r, w / 2 - r, 0), (-l / 2 + r, w / 2 - r, 90), (-l / 2 + r, -w / 2 + r, 180), (l / 2 - r, -w / 2 + r, 270)]:
        for k in range(n):
            t = math.radians(a0 + 90 * k / (n - 1)); pts.append((cx + r * math.cos(t), cy + r * math.sin(t)))
    return pts

def offset(pts, d):
    """grow (d > 0) or shrink a convex outline by d along each point's average normal"""
    out = []
    n = len(pts)
    for i in range(n):
        p0, p1, p2 = Vector(pts[i - 1]), Vector(pts[i]), Vector(pts[(i + 1) % n])
        t = (p2 - p0).normalized(); nrm = Vector((t.y, -t.x))
        out.append(tuple(p1 + nrm * d))
    return out

def perim_u(pts):
    acc = [0.0]
    for i in range(1, len(pts)): acc.append(acc[-1] + (Vector(pts[i]) - Vector(pts[i - 1])).length)
    tot = acc[-1] + (Vector(pts[0]) - Vector(pts[-1])).length
    return [x / tot for x in acc]

def tin_body(mat):
    base = outline(L, W, CR)
    us = perim_u(base)
    # (outline offset, z, v): outer wall up over the rolled rim, then the inner wall down to the floor
    rings = [(-0.002, 0.0, 0.5), (0.0, 0.002, 0.53), (0.0, H - 0.002, 0.7), (0.0012, H - 0.001, 0.73), (0.0006, H, 0.75),
             (-0.0012, H - 0.0006, 0.77), (-0.0012, 0.003, 1.0)]
    bm = bmesh.new(); uv = bm.loops.layers.uv.new("UVMap")
    rv = [[bm.verts.new((x, y, z)) for (x, y) in offset(base, d)] for (d, z, _) in rings]
    n = len(base)
    for r in range(len(rings) - 1):
        for i in range(n):
            j = (i + 1) % n
            f = bm.faces.new((rv[r][i], rv[r][j], rv[r + 1][j], rv[r + 1][i]))
            uj = us[j] if j else 1.0
            for l, (uu, vv) in zip(f.loops, [(us[i], rings[r][2]), (uj, rings[r][2]), (uj, rings[r + 1][2]), (us[i], rings[r + 1][2])]):
                l[uv].uv = (uu, vv)
    body = mesh_obj("tin_body", bm, mat, smooth=True)
    # floor (sauce) and bottom: their own vertices, flat shaded
    bm = bmesh.new(); uv = bm.loops.layers.uv.new("UVMap")
    fl = offset(base, -0.0012)
    f = bm.faces.new([bm.verts.new((x, y, 0.003)) for (x, y) in fl])
    for l in f.loops: l[uv].uv = (0.5 + 0.5 * (0.5 + l.vert.co.x / L), 0.5 * (0.5 + l.vert.co.y / W))
    bt = offset(base, -0.002)
    f = bm.faces.new([bm.verts.new((x, y, 0.0)) for (x, y) in reversed(bt)])
    for l in f.loops: l[uv].uv = (0.5 * (0.5 + l.vert.co.x / L), 0.5 * (0.5 + l.vert.co.y / W))
    flat = mesh_obj("tin_floor", bm, mat, smooth=False)
    # one object: join
    with bpy.context.temp_override(active_object=body, selected_editable_objects=[body, flat], object=body):
        bpy.ops.object.join()
    return body

def clip_slab(poly, x0, x1):
    """convex polygon clipped to x0 <= x <= x1"""
    def clip(p, keep, xc):
        out = []
        for i in range(len(p)):
            a_, b_ = p[i - 1], p[i]
            ia, ib = keep(a_[0]), keep(b_[0])
            if ib:
                if not ia: t = (xc - a_[0]) / (b_[0] - a_[0]); out.append((xc, a_[1] + t * (b_[1] - a_[1])))
                out.append(b_)
            elif ia: t = (xc - a_[0]) / (b_[0] - a_[0]); out.append((xc, a_[1] + t * (b_[1] - a_[1])))
        return out
    p = clip(poly, lambda x: x >= x0, x0)
    return clip(p, lambda x: x <= x1, x1)

def lid_strips(mat):
    lo = offset(outline(L, W, CR), -0.0016)
    xs = [p[0] for p in lo]; ys = [p[1] for p in lo]
    xmin, xmax, ymin, ymax = min(xs), max(xs), min(ys), max(ys)
    z = H - 0.0009; th = 0.00035
    dx = (xmax - xmin) / NSEG
    objs = []
    for i in range(NSEG):
        hx = xmax - i * dx                               # the hinge edge (toward the far end, +x)
        poly = clip_slab(lo, hx - dx, hx)
        bm = bmesh.new(); uv = bm.loops.layers.uv.new("UVMap")
        top = bm.faces.new([bm.verts.new((x - hx, y, th)) for (x, y) in poly])
        for l in top.loops:
            X = l.vert.co.x + hx; Y = l.vert.co.y
            l[uv].uv = ((xmax - X) / (xmax - xmin), 0.375 + 0.625 * (Y - ymin) / (ymax - ymin))
        bot = bm.faces.new([bm.verts.new((x - hx, y, -th)) for (x, y) in reversed(poly)])
        for l in bot.loops:
            X = l.vert.co.x + hx; Y = l.vert.co.y
            l[uv].uv = ((xmax - X) / (xmax - xmin), 0.02 + 0.33 * (Y - ymin) / (ymax - ymin))
        if i == NSEG - 1:
            # the ring pull lying on the lid at the ring end, and its rivet tab
            cx = xmin + 0.013; R0, R1, nn = 0.0085, 0.0058, 24
            for zz, up in [(th + 0.0009, True), (th + 0.0005, False)]:
                ring = []
                for k in range(nn):
                    t = 2 * math.pi * k / nn
                    ring.append((bm.verts.new((cx - hx + R0 * math.cos(t), R0 * math.sin(t), zz)), bm.verts.new((cx - hx + R1 * math.cos(t), R1 * math.sin(t), zz))))
                for k in range(nn):
                    a0, b0 = ring[k]; a1, b1 = ring[(k + 1) % nn]
                    f = bm.faces.new((a0, a1, b1, b0) if up else (b0, b1, a1, a0))
                    for l in f.loops: l[uv].uv = (0.5 + 0.4 * (l.vert.co.x + hx - xmin) / (xmax - xmin), 0.1 + 0.2 * (0.5 + l.vert.co.y / W))
            tab = [bm.verts.new((cx - hx + x, y, th + 0.0004)) for (x, y) in [(0.006, -0.004), (0.014, -0.004), (0.014, 0.004), (0.006, 0.004)]]
            f = bm.faces.new(tab)
            for l in f.loops: l[uv].uv = (0.6, 0.2)
        o = mesh_obj("lid_%d" % i, bm, mat, smooth=False)
        o.location = (hx, 0, z)
        objs.append(o)
    print("LID strips", NSEG, "dx", round(dx, 4), "x", round(xmin, 4), round(xmax, 4), "z", round(z, 4))
    return objs

def sardine_tin():
    clear()
    mb = material("sardine_tin", os.path.join(M, "food", "sardine", "sardine_tin_albedo.png"), 0.35, 0.8)
    ml = material("sardine_lid", os.path.join(M, "food", "sardine", "sardine_lid_albedo.png"), 0.4, 0.4)
    b = tin_body(mb); lids = lid_strips(ml)
    export(os.path.join(M, "food", "sardine", "sardine_tin.fbx"))
    INFO["sardine_tin_dims"] = {"L": L, "W": W, "H": H, "floor": 0.003, "lid_z": H - 0.0009, "nseg": NSEG}
    return [b] + lids

def sardine_fish():
    clear()
    mat = material("sardine", os.path.join(M, "food", "sardine", "sardine_albedo.png"), 0.35)
    f0 = empty("Form0")
    FL, NR, NS = 0.068, 18, 16
    bm = bmesh.new(); uv = bm.loops.layers.uv.new("UVMap")
    def prof(t):   # half "height" (horizontal, back to belly) and half thickness (vertical: the fish lies on its side)
        s = min(1.0, t / 0.45) ** 0.7 * (1 - 0.22 * max(0.0, (t - 0.6) / 0.4))
        return 0.0020 + 0.0070 * s, 0.0014 + 0.0042 * s
    rings = []
    for r in range(NR):
        t = r / (NR - 1); x = -FL / 2 + FL * t; hh, tt = prof(t)
        rings.append([bm.verts.new((x, hh * math.cos(2 * math.pi * k / NS), tt * math.sin(2 * math.pi * k / NS))) for k in range(NS)])
    for r in range(NR - 1):
        for k in range(NS):
            k2 = (k + 1) % NS
            f = bm.faces.new((rings[r][k], rings[r][k2], rings[r + 1][k2], rings[r + 1][k]))
            for l, (ri, ki) in zip(f.loops, [(r, k), (r, k2 if k2 else NS), (r + 1, k2 if k2 else NS), (r + 1, k)]):
                l[uv].uv = (0.06 + 0.9 * ri / (NR - 1), (ki / NS + 0.5) % 1.0001 if ki != NS else 1.5 % 1.0001)
    # fix the v seam: per face keep v continuous (belly at v 0 / 1)
    for f in bm.faces:
        vs = [l[uv].uv.y for l in f.loops]
        if max(vs) - min(vs) > 0.5:
            for l in f.loops:
                if l[uv].uv.y < 0.5: l[uv].uv.y += 1.0
    # the cut end (head side) capped, the tail end pinched
    cap = bm.faces.new(rings[-1])
    for l in cap.loops: l[uv].uv = (0.98, 0.5 + l.vert.co.y * 20)
    tail = bm.faces.new(list(reversed(rings[0])))
    for l in tail.loops: l[uv].uv = (0.02, 0.5)
    # forked tail fin, flat (horizontal) and two-sided
    x0 = -FL / 2
    fin = [(x0 + 0.002, 0.0), (x0 - 0.011, 0.0075), (x0 - 0.007, 0.0), (x0 - 0.011, -0.0075)]
    for zz, rev in [(0.0003, False), (-0.0003, True)]:
        vs = [bm.verts.new((x, y, zz)) for (x, y) in fin]
        f = bm.faces.new(list(reversed(vs)) if rev else vs)
        for l in f.loops: l[uv].uv = (0.02, 0.5 + l.vert.co.y * 10)
    o = mesh_obj("fish", bm, mat, f0, smooth=True)
    zmin = min(v.co.z for v in o.data.vertices); o.location.z = -zmin
    export(os.path.join(M, "food", "sardine", "sardine.fbx"))
    return [f0, o]

# ------------------------------------------------------------------------------------------------- #16 pot, bowls
def ray(o, origin, d):
    dg = bpy.context.evaluated_depsgraph_get()
    hit, loc, n, idx, ob, mx = bpy.context.scene.ray_cast(dg, Vector(origin), Vector(d))
    return loc if hit else None

def pot():
    clear()
    ms = import_objs(os.path.join(DL, "polyhaven", "models", "pot_enamel_01", "pot_enamel_01_2k.gltf"))
    base = [o for o in ms if "lid" not in o.name.lower()][0]
    for o in ms:
        if o is not base: bpy.data.objects.remove(o)
    base.name = "pot_enamel"; base.data.name = "pot_enamel"
    base.data.materials.clear(); base.data.materials.append(material("pot_enamel", os.path.join(M, "cookware", "pot_enamel", "pot_enamel_diff_1k.jpg"), 0.3))
    bpy.context.view_layer.update()
    fl = ray(base, (0, 0, 0.3), (0, 0, -1)); floor = fl.z if fl else 0.01
    rim = max(v.co.z for v in base.data.vertices)
    ins = ray(base, (0, 0, floor + 0.04), (1, 0, 0)); ins2 = ray(base, (0, 0, floor + 0.04), (0, 1, 0))
    INFO["pot"] = {"floor": round(floor, 4), "rim": round(rim, 4), "inner_r": round(min(ins.x if ins else 0.08, ins2.y if ins2 else 0.08), 4)}
    print("POT", INFO["pot"])
    export(os.path.join(M, "cookware", "pot_enamel", "pot_enamel.fbx"))
    return [base]

def bowl(src, name):
    clear()
    ms = import_objs(os.path.join(DL, "packs", "thebasemesh", src))
    o = ms[0]
    if len(ms) > 1:
        with bpy.context.temp_override(active_object=o, selected_editable_objects=ms, object=o): bpy.ops.object.join()
    o.name = name; o.data.name = name
    o.data.materials.clear(); o.data.materials.append(material(name, os.path.join(M, "cookware", "bowls", name + "_albedo.png"), 0.2))
    me = o.data
    zs = [v.co.z for v in me.vertices]; Hb = max(zs) - min(zs); z0 = min(zs)
    Rr = max(math.hypot(v.co.x, v.co.y) for v in me.vertices)
    while me.uv_layers: me.uv_layers.remove(me.uv_layers[0])
    uvl = me.uv_layers.new(name="UVMap")
    for p in me.polygons:
        c = p.center; rc = math.hypot(c.x, c.y); ac = math.atan2(c.y, c.x) % (2 * math.pi)
        radial = Vector((c.x, c.y, 0)).normalized() if rc > 1e-5 else Vector((0, 0, 0))
        rimtop = p.normal.z > 0.5 and c.z > z0 + Hb - 0.004
        outside = (p.normal.dot(radial) > 0.05 or p.normal.z < -0.5) and not rimtop
        for li in p.loop_indices:
            v = me.vertices[me.loops[li].vertex_index].co
            r = math.hypot(v.x, v.y)
            ang = wrap(math.atan2(v.y, v.x) % (2 * math.pi), ac) if r > 1e-4 else ac
            u = ang / (2 * math.pi)
            if rimtop: vv = 0.985
            elif outside: vv = 0.5 * (v.z - z0) / Hb if p.normal.z > -0.5 else 0.01
            else: vv = 0.5 + 0.47 * min(1.0, (r + (v.z - z0)) / (Rr + Hb))
            uvl.data[li].uv = (u, vv)
    for p in me.polygons: p.use_smooth = True
    bpy.context.view_layer.update()
    fl = ray(o, (0, 0, 0.3), (0, 0, -1)); floor = fl.z if fl else 0.005
    INFO[name] = {"floor": round(floor - z0, 4), "rim": round(Hb, 4), "radius": round(Rr, 4)}
    o.location.z = -z0
    print("BOWL", name, INFO[name])
    export(os.path.join(M, "cookware", "bowls", name + ".fbx"))
    return [o]

# ------------------------------------------------------------------------------------------------- previews
def render(name, objs):
    sc = bpy.context.scene
    sc.render.engine = "BLENDER_EEVEE_NEXT" if "BLENDER_EEVEE_NEXT" in [e.identifier for e in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items] else "BLENDER_EEVEE"
    sc.render.resolution_x, sc.render.resolution_y = 900, 600
    ms = [o for o in objs if o.type == "MESH"]
    lo = Vector([min((o.matrix_world @ Vector(b))[i] for o in ms for b in o.bound_box) for i in range(3)])
    hi = Vector([max((o.matrix_world @ Vector(b))[i] for o in ms for b in o.bound_box) for i in range(3)])
    c = (lo + hi) / 2; s = max((hi - lo).x, (hi - lo).y, (hi - lo).z)
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam")); sc.collection.objects.link(cam); sc.camera = cam
    cam.location = c + Vector((s * 0.9, -s * 1.6, s * 1.1)); cam.rotation_euler = (c - cam.location).to_track_quat("-Z", "Y").to_euler()
    cam.data.lens = 50
    for k, (loc, e) in enumerate([((2, -2, 3), 3.0), ((-2, 1, 2), 1.2)]):
        l = bpy.data.objects.new("l%d" % k, bpy.data.lights.new("l%d" % k, "SUN")); sc.collection.objects.link(l)
        l.data.energy = e; l.rotation_euler = (Vector((0, 0, 0)) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
    if sc.world is None: sc.world = bpy.data.worlds.new("w")
    sc.world.use_nodes = True; sc.world.node_tree.nodes["Background"].inputs[0].default_value = (0.55, 0.58, 0.62, 1); sc.world.node_tree.nodes["Background"].inputs[1].default_value = 0.8
    os.makedirs(RENDERS, exist_ok=True)
    sc.render.filepath = os.path.join(RENDERS, name + ".png"); bpy.ops.render.render(write_still=True)
    for x in [cam] + [o for o in bpy.data.objects if o.name.startswith("l") and o.type == "LIGHT"]: bpy.data.objects.remove(x)

for n, bt, cf in [("chili_sauce", 0.14, 0.145), ("bbq_sauce", 0.145, 0.168), ("mayo", 0.097, 0.0985)]:
    objs = bottle(n, bt, cf)
    for k, ang in enumerate([0, 180]):
        for o in objs:
            if o.type == "EMPTY": o.rotation_euler = (0, 0, math.radians(90 + ang))
        render("bottle_" + n + ("_front" if k == 0 else "_back"), objs)
objs = sardine_tin()
render("sardine_tin_closed", objs)
for o in objs:
    if o.name.startswith("lid_"):
        i = int(o.name[4:]); o.rotation_euler = (0, math.radians(30 if i > 0 else 20), 0)
        if i > 0: o.parent = bpy.data.objects["lid_%d" % (i - 1)]; o.location = (-(0.105 - 0.0032) / NSEG, 0, 0)
render("sardine_tin_open", objs)
render("sardine", sardine_fish())
render("pot_enamel", pot())
render("bowl_enamel", bowl("bowl-01/bowl_01.glb", "bowl_enamel"))
render("bowl_ceramic", bowl("bowl-02/bowl_02.glb", "bowl_ceramic"))
json.dump(INFO, open(os.path.join(RENDERS, "r13_models.json"), "w"), indent=1)
print("INFO", json.dumps(INFO))
