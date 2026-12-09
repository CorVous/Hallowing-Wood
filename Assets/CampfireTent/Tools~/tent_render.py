# Preview renders, executed at the end of make_tent.py (shares its globals: O, P_, report, to_b, mat, ...).
import math, os
import numpy as np
import bpy
from mathutils import Vector


def srgb(c): return tuple(((x + 0.055) / 1.055) ** 2.4 if x > 0.04045 else x / 12.92 for x in c)


def img(name, noncolor=False):
    im = bpy.data.images.get(name) or bpy.data.images.load(os.path.join(TEX, name))
    if noncolor: im.colorspace_settings.name = "Non-Color"
    return im


def pbr(m, col=None, rough=0.5, metal=0.0, albedo=None, normal=None, ms=None, uv="UV0", nstr=1.0, tile=None):
    m.use_nodes = True
    nt = m.node_tree; nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial"); bs = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(bs.outputs[0], out.inputs[0])
    bs.inputs["Metallic"].default_value = metal; bs.inputs["Roughness"].default_value = rough
    uvn = nt.nodes.new("ShaderNodeUVMap"); uvn.uv_map = uv
    vec = uvn.outputs[0]
    if tile:
        mp = nt.nodes.new("ShaderNodeMapping"); mp.inputs["Scale"].default_value = (tile, tile, 1)
        nt.links.new(vec, mp.inputs[0]); vec = mp.outputs[0]
    base = None
    if albedo:
        t = nt.nodes.new("ShaderNodeTexImage"); t.image = img(albedo); nt.links.new(vec, t.inputs[0]); base = t.outputs[0]
    if col is not None:
        rgb = nt.nodes.new("ShaderNodeRGB"); rgb.outputs[0].default_value = srgb(col) + (1,)
        if base is None: base = rgb.outputs[0]
        else:
            mx = nt.nodes.new("ShaderNodeMix"); mx.data_type = "RGBA"; mx.blend_type = "MULTIPLY"; mx.inputs[0].default_value = 1
            nt.links.new(base, mx.inputs[6]); nt.links.new(rgb.outputs[0], mx.inputs[7]); base = mx.outputs[2]
    if ms:
        t = nt.nodes.new("ShaderNodeTexImage"); t.image = img(ms, True); nt.links.new(vec, t.inputs[0])
        inv = nt.nodes.new("ShaderNodeMath"); inv.operation = "SUBTRACT"; inv.inputs[0].default_value = 1
        nt.links.new(t.outputs["Alpha"], inv.inputs[1]); nt.links.new(inv.outputs[0], bs.inputs["Roughness"])
        sep = nt.nodes.new("ShaderNodeSeparateColor"); nt.links.new(t.outputs[0], sep.inputs[0])
        mx = nt.nodes.new("ShaderNodeMix"); mx.data_type = "RGBA"; mx.blend_type = "MULTIPLY"; mx.inputs[0].default_value = 1
        nt.links.new(base, mx.inputs[6]); nt.links.new(sep.outputs[1], mx.inputs[7]); base = mx.outputs[2]
    if base is not None: nt.links.new(base, bs.inputs["Base Color"])
    if normal:
        t = nt.nodes.new("ShaderNodeTexImage"); t.image = img(normal, True); nt.links.new(vec, t.inputs[0])
        nm = nt.nodes.new("ShaderNodeNormalMap"); nm.uv_map = uv; nm.inputs[0].default_value = nstr
        nt.links.new(t.outputs[0], nm.inputs[1]); nt.links.new(nm.outputs[0], bs.inputs["Normal"])
    return m


def materials():
    pbr(mat("tent_body"), (1, 1, 1), albedo="tent_body_albedo.jpg", normal="tent_body_normal.png", ms="tent_body_ms.png", nstr=1.5)
    pbr(mat("tent_fly"), (1, 1, 1), albedo="tent_fly_albedo.jpg", normal="tent_fly_normal.png", ms="tent_fly_ms.png", nstr=1.5)
    pbr(mat("tent_webbing"), (0.045, 0.045, 0.05), 0.6)
    pbr(mat("tent_pole"), (0.62, 0.58, 0.5), 0.35, 1.0)
    pbr(mat("tent_alu"), (0.82, 0.82, 0.84), 0.3, 1.0)
    pbr(mat("tent_plastic"), (0.07, 0.07, 0.075), 0.45)
    pbr(mat("tent_cord"), (0.72, 0.64, 0.32), 0.6)
    pbr(mat("tent_floor"), (0.13, 0.135, 0.145), normal="tent_fabric_normal.png", ms="tent_fabric_ms.png")
    pbr(mat("tent_fly_tile"), (0.31, 0.2, 0.14), normal="tent_fabric_normal.png", ms="tent_fabric_ms.png", tile=1.0)
    pbr(mat("tent_grip"), (0.85, 0.45, 0.08), 0.5)


def ground_and_light():
    bpy.ops.mesh.primitive_plane_add(size=40); g = bpy.context.active_object; g.name = "ground"
    m = mat("ground"); m.use_nodes = True; nt = m.node_tree; nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial"); bs = nt.nodes.new("ShaderNodeBsdfPrincipled"); nt.links.new(bs.outputs[0], out.inputs[0])
    nz = nt.nodes.new("ShaderNodeTexNoise"); nz.inputs["Scale"].default_value = 3.0; nz.inputs["Detail"].default_value = 8
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].color = srgb((0.20, 0.16, 0.10)) + (1,); ramp.color_ramp.elements[1].color = srgb((0.24, 0.27, 0.13)) + (1,)
    nt.links.new(nz.outputs[0], ramp.inputs[0]); nt.links.new(ramp.outputs[0], bs.inputs["Base Color"])
    bs.inputs["Roughness"].default_value = 0.95
    bp = nt.nodes.new("ShaderNodeBump"); nz2 = nt.nodes.new("ShaderNodeTexNoise"); nz2.inputs["Scale"].default_value = 40
    nt.links.new(nz2.outputs[0], bp.inputs["Height"]); bp.inputs["Strength"].default_value = 0.3; nt.links.new(bp.outputs[0], bs.inputs["Normal"])
    g.data.materials.append(m)
    wo = bpy.data.worlds.new("w"); bpy.context.scene.world = wo; wo.use_nodes = True
    nt = wo.node_tree; bg = nt.nodes["Background"]; sky = nt.nodes.new("ShaderNodeTexSky")
    sky.sky_type = "NISHITA"; sky.sun_elevation = math.radians(38); sky.sun_rotation = math.radians(200); sky.sun_size = math.radians(2)
    nt.links.new(sky.outputs[0], bg.inputs[0]); bg.inputs[1].default_value = 0.35
    bpy.ops.object.light_add(type="SUN"); sun = bpy.context.active_object; sun.data.energy = 3.2; sun.data.angle = math.radians(3)
    sun.rotation_euler = (math.radians(50), 0, math.radians(200))
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"; sc.cycles.device = "CPU"; sc.cycles.samples = 48; sc.cycles.use_denoising = True
    sc.render.resolution_x, sc.render.resolution_y = 1280, 720
    sc.view_settings.view_transform = "AgX"; sc.view_settings.look = "AgX - Medium High Contrast"; sc.view_settings.exposure = -1.3


def place(src, name, loc_u, yaw_out=None):
    o = bpy.data.objects.new(name, src.data); bpy.context.scene.collection.objects.link(o)
    o.location = tuple(to_b([loc_u])[0])
    if yaw_out is not None:
        ob = to_b([yaw_out])[0]
        o.rotation_euler = (0, 0, math.atan2(ob[1], ob[0]) + math.pi / 2)
    return o


def corner_u(c): return np.array([H if c in (1, 2) else -H, 0.0, H if c in (0, 1) else -H])


def strap(name, a, b, wdt=0.022):
    a = to_b([a])[0]; b = to_b([b])[0]
    bpy.ops.mesh.primitive_cube_add(size=1); o = bpy.context.active_object; o.name = name
    d = b - a; L = float(np.linalg.norm(d))
    o.location = tuple((a + b) / 2); o.scale = (wdt, 0.002, L)
    o.rotation_mode = "QUATERNION"; o.rotation_quaternion = Vector((0, 0, 1)).rotation_difference(Vector(tuple(d / L)))
    o.data.materials.append(mat("tent_webbing"))
    return o


def set_rise(objs, r):
    mid = (1 - r) / 0.5 if r >= 0.5 else r / 0.5
    down = 0.0 if r >= 0.5 else 1 - r / 0.5
    for o in objs:
        if o.data.shape_keys:
            o.data.shape_keys.key_blocks["mid"].value = mid; o.data.shape_keys.key_blocks["down"].value = down


def lift_at(lp, r):
    a = [np.array(p) for p in lp]   # raise 1, 0.5, 0
    if r >= 0.5: return a[0] + (a[1] - a[0]) * (1 - r) / 0.5
    return a[1] + (a[2] - a[1]) * (0.5 - r) / 0.5


def cam(loc_u, look_u, lens=35):
    sc = bpy.context.scene
    c = sc.camera
    if c is None:
        bpy.ops.object.camera_add(); c = bpy.context.active_object; sc.camera = c
    c.location = tuple(to_b([loc_u])[0]); d = Vector(tuple(to_b([look_u])[0])) - c.location
    c.rotation_euler = d.to_track_quat("-Z", "Y").to_euler(); c.data.lens = lens


def shot(name):
    bpy.context.scene.render.filepath = os.path.join(REN, name + ".png")
    bpy.ops.render.render(write_still=True); print("RENDER", name, flush=True)


def old_tent():
    """the current prototype tent, rebuilt from the primitives TentSetup places, for the before pictures"""
    objs = []
    def colm(n, c, rough=0.7):
        m = mat("old_" + n); pbr(m, c, rough); return m
    body_m, fly_m, floor_m = colm("body", (0.16, 0.47, 0.52), 0.8), colm("fly", (0.27, 0.34, 0.22), 0.65), colm("floor", (0.2, 0.22, 0.24), 0.8)
    pole_m, grip_m, dark_m = colm("pole", (0.72, 0.72, 0.75), 0.3), colm("grip", (1, 0.55, 0.05), 0.7), colm("dark", (0.04, 0.05, 0.05), 0.9)
    def add(prim, loc_u, scale_u, m, quat=None, smooth=True):
        if prim == "sphere": bpy.ops.mesh.primitive_uv_sphere_add(segments=24, ring_count=16, radius=0.5)
        elif prim == "cyl": bpy.ops.mesh.primitive_cylinder_add(vertices=20, radius=0.5, depth=2)
        else: bpy.ops.mesh.primitive_cube_add(size=1)
        o = bpy.context.active_object; o.location = tuple(to_b([loc_u])[0])
        o.scale = (scale_u[0], scale_u[2], scale_u[1])
        if quat is not None: o.rotation_mode = "QUATERNION"; o.rotation_quaternion = quat
        o.data.materials.append(m)
        if prim != "cube": bpy.ops.object.shade_smooth()
        objs.append(o); return o
    add("cube", (0, 0.02, 0), (2.6, 0.01, 2.6), floor_m)
    add("sphere", (0, 0, 0), (2.6, 2.6, 2.6), body_m)
    fly_o = add("sphere", (0, 0, 0), (2.84, 2.84, 2.84), fly_m)
    for d in range(2):
        A = corner_u(d); B_ = corner_u(d + 2); prev = A
        for s in range(1, 11):
            t = s / 10; q = A + (B_ - A) * t + np.array([0, 1.32 * math.sin(math.pi * t), 0]); m_ = q - prev
            add("cyl", (prev + q) / 2, (0.03, float(np.linalg.norm(m_)) / 2, 0.03), pole_m, Vector((0, 0, 1)).rotation_difference(Vector(tuple(to_b([m_])[0]))))
            prev = q
    for c in range(4):
        add("cube", corner_u(c) * 0.97 + np.array([0, 0.04, 0]), (0.07, 0.05, 0.07), dark_m)
        add("cube", corner_u(c) * 1.12 + np.array([0, 0.02, 0]), (0.06, 0.02, 0.06), grip_m)
    flap = add("cube", (0, 0.88 - 0.43 * math.cos(math.radians(20)), H * 0.93 + 0.03 - 0.43 * math.sin(math.radians(20)) + 0.12), (0.84, 0.86, 0.03), body_m)
    flap.rotation_mode = "XYZ"; flap.rotation_euler = (math.radians(-20), 0, 0)
    return objs, fly_o


materials()
ground_and_light()
for o in list(O.values()) + list(P_.values()): o.hide_render = True
ONLY = os.environ.get("TENT_SHOTS", "")
def want(n): return not ONLY or n in ONLY.split(",")

# ---- before ---------------------------------------------------------------------------------------------------
old, old_fly = old_tent()
cam((3.4, 1.8, 4.4), (0, 0.6, 0), 32)
old_fly.hide_render = True
if want("before_pitched"): shot("before_pitched")
old_fly.hide_render = False
if want("before_pitched_fly"): shot("before_pitched_fly")
for o in old: o.hide_render = True

# ---- after ----------------------------------------------------------------------------------------------------
rise_objs = [O["tent_body"], O["tent_door"], O["tent_pole_0"], O["tent_pole_1"]]
for o in rise_objs + [O["tent_floor"]]: o.hide_render = False
O["tent_floor"].scale = (2 * H, 2 * H, 0.01); O["tent_floor"].location = (0, 0, -0.004)
stakes, tabs = [], []
for c in range(4):
    cu = corner_u(c); outd = cu / np.linalg.norm(cu)
    place(O["tent_corner"], "corner_%d" % c, cu, outd)
    stakes.append(place(P_["tent_stake"], "stake_%d" % c, cu * 1.12 + np.array([0, -0.08, 0])))
for i, lp in enumerate(report["lift"]): tabs.append(place(P_["tent_lift_tab"], "tab_%d" % i, lp[0]))
z0 = report["zip_path"][0]
zo = place(P_["tent_zip"], "zip", z0)
hook = place(P_["tent_hook"], "hook", (0, APEX - 0.15, 0))
fly_objs = [O["tent_fly_back"], O["tent_fly_front"]]
straps = []
for c in range(4):
    fc = np.array(report["fly_corner"][c]); cl = corner_u(c) * 1.06 + np.array([0, 0.012, 0])
    straps.append(strap("strap_%d" % c, fc, cl))
for o in straps: o.hide_render = True
set_rise(rise_objs, 1.0)
cam((3.4, 1.8, 4.4), (0, 0.6, 0), 32)
if want("after_body"): shot("after_body")
for o in fly_objs + straps: o.hide_render = False
if want("after_pitched_fly"): shot("after_pitched_fly")
cam((-3.6, 2.2, -4.0), (0, 0.6, 0), 32)
if want("after_pitched_fly_back"): shot("after_pitched_fly_back")
O["tent_fly_front"].hide_render = True; O["tent_door"].hide_render = True; O["tent_door_roll"].hide_render = False; O["tent_fly_roll"].hide_render = False
zo.location = tuple(to_b([report["zip_path"][-1]])[0])
cam((0.9, 1.3, 4.6), (0, 0.55, 0.5), 35)
if want("after_door_open"): shot("after_door_open")
O["tent_fly_front"].hide_render = False; O["tent_door"].hide_render = False; O["tent_door_roll"].hide_render = True; O["tent_fly_roll"].hide_render = True
zo.location = tuple(to_b([z0])[0])
for o in fly_objs + straps: o.hide_render = True
for r, nm in ((0.0, "after_raise_0"), (0.45, "after_raise_45_one_pusher"), (1.0, "after_raise_100")):
    set_rise(rise_objs, r)
    for i, lp in enumerate(report["lift"]): tabs[i].location = tuple(to_b([lift_at(lp, r)])[0])
    hook.hide_render = r < 1; zo.hide_render = r < 1
    cam((3.6, 2.0, 3.6), (0, 0.4, 0), 32)
    if want(nm): shot(nm)
hook.hide_render = False; zo.hide_render = False
set_rise(rise_objs, 1.0)
for i, lp in enumerate(report["lift"]): tabs[i].location = tuple(to_b([lp[0]])[0])
cam((0.35, 0.75, 2.2), (0.0, 0.55, 1.15), 45)
if want("after_close_door"): shot("after_close_door")
cam((-1.75, 0.45, 2.0), (-1.32, 0.05, 1.42), 40)
if want("after_close_corner"): shot("after_close_corner")
cam((1.9, 1.15, 0.55), (1.1, 0.8, 0.0), 40)
if want("after_close_lift_loop"): shot("after_close_lift_loop")
cam((0.55, 1.75, 0.65), (0.0, 1.3, 0.0), 40)
if want("after_close_apex_poles"): shot("after_close_apex_poles")
for o in fly_objs + straps: o.hide_render = False
bpy.ops.object.light_add(type="POINT", location=tuple(to_b([(0, APEX - 0.3, 0)])[0])); lamp = bpy.context.active_object
lamp.data.energy = 25; lamp.data.color = (1.0, 0.78, 0.5); lamp.data.shadow_soft_size = 0.05
cam((-0.6, 0.45, -0.75), (0.2, 0.55, 1.0), 16)
if want("after_inside"): shot("after_inside")
for o in list(bpy.data.objects):
    if o.type == "MESH" and o.name != "ground": o.hide_render = True
place(P_["tent_sack"], "sack", (0, 0.1, 0))
pf = place(P_["tent_pole_folded"], "pole_f", (0.3, 0.02, 0.2)); pf.rotation_euler = (0, math.pi / 2, 0.2)
ps = place(P_["tent_pole_straight"], "pole_s", (0.0, 0.01, 0.45)); ps.rotation_euler = (0, math.pi / 2, math.pi / 2)
for s in range(4):
    st = place(P_["tent_stake"], "st%d" % s, (-0.35 + 0.07 * s, 0.01, -0.25)); st.rotation_euler = (math.pi / 2, 0, 0.1 * s)
place(P_["tent_fly_folded"], "ff", (-0.45, 0.04, 0.15))
cam((0.9, 0.9, 1.3), (0.0, 0.05, 0.1), 35)
if want("after_parts"): shot("after_parts")
