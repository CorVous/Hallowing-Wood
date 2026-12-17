# Bakes an 8-view horizontal impostor of a tree's LOD0: albedo*AO with alpha, and view-space normals.
# Frame k is seen from azimuth k*45 deg (Blender: camera at (cos a, sin a) * d, looking at the trunk).
# Usage: blender -b <tree.blend> --python bake_impostor.py -- <out_prefix> [frame_px_w]
import bpy, sys, os, math, json
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:]
PRE = argv[0]; FW = int(argv[1]) if len(argv) > 1 else 256
FH = FW * 2; N = 8
sc = bpy.context.scene
for o in bpy.data.objects:
    if "_LOD" in o.name and not o.name.endswith("LOD0"):
        bpy.data.objects.remove(o)
sc.render.engine = "CYCLES"
prefs = bpy.context.preferences.addons["cycles"].preferences
prefs.compute_device_type = "OPTIX"; prefs.get_devices()
for d in prefs.devices: d.use = True
sc.cycles.device = "GPU"; sc.cycles.samples = 64; sc.cycles.use_denoising = False
sc.cycles.max_bounces = 4; sc.cycles.transparent_max_bounces = 64
sc.render.film_transparent = True; sc.render.filter_size = 1.0
sc.render.image_settings.file_format = "PNG"; sc.render.image_settings.color_mode = "RGBA"
sc.world = bpy.data.worlds.new("w"); sc.world.color = (0, 0, 0)

def src(sock):
    return sock.links[0].from_socket if sock.is_linked else None
prepared = {}
def prepare(mat):
    nt = mat.node_tree; Nn = nt.nodes.new; L = nt.links.new
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL" and n.is_active_output)
    color = src(bsdf.inputs["Base Color"]); alpha = src(bsdf.inputs["Alpha"]); nrm = src(bsdf.inputs["Normal"])
    geo = Nn("ShaderNodeNewGeometry")
    if nrm is None: nrm = geo.outputs["Normal"]
    flip = Nn("ShaderNodeMath"); flip.operation = "MULTIPLY_ADD"
    L(geo.outputs["Backfacing"], flip.inputs[0]); flip.inputs[1].default_value = -2; flip.inputs[2].default_value = 1
    nmul = Nn("ShaderNodeVectorMath"); nmul.operation = "SCALE"; L(nrm, nmul.inputs[0]); L(flip.outputs[0], nmul.inputs["Scale"])
    vt = Nn("ShaderNodeVectorTransform"); vt.vector_type = "NORMAL"; vt.convert_from = "WORLD"; vt.convert_to = "CAMERA"
    L(nmul.outputs[0], vt.inputs[0])
    # Blender camera space looks down -Z; flip z so +z points at the viewer like a tangent-space normal
    fz = Nn("ShaderNodeVectorMath"); fz.operation = "MULTIPLY"; fz.inputs[1].default_value = (1, 1, -1); L(vt.outputs[0], fz.inputs[0])
    enc = Nn("ShaderNodeVectorMath"); enc.operation = "MULTIPLY_ADD"; L(fz.outputs[0], enc.inputs[0])
    enc.inputs[1].default_value = (0.5, 0.5, 0.5); enc.inputs[2].default_value = (0.5, 0.5, 0.5)
    ao = Nn("ShaderNodeAmbientOcclusion"); ao.samples = 16; ao.inputs["Distance"].default_value = 1.5
    emis = {}
    for mode, sock in (("albedo", color), ("normal", enc.outputs[0]), ("ao", ao.outputs["AO"])):
        e = Nn("ShaderNodeEmission")
        if sock is not None: L(sock, e.inputs["Color"])
        else: e.inputs["Color"].default_value = bsdf.inputs["Base Color"].default_value
        t = Nn("ShaderNodeBsdfTransparent"); m = Nn("ShaderNodeMixShader")
        if alpha is not None: L(alpha, m.inputs[0])
        else: m.inputs[0].default_value = 1.0
        L(t.outputs[0], m.inputs[1]); L(e.outputs[0], m.inputs[2]); emis[mode] = m.name
    prepared[mat.name] = (out.name, emis)
for m in list(bpy.data.materials):
    if m.users and m.node_tree and any(n.type == "BSDF_PRINCIPLED" for n in m.node_tree.nodes):
        prepare(m)
def set_mode(mode):
    for mname, (oname, emis) in prepared.items():
        nt = bpy.data.materials[mname].node_tree; out = nt.nodes[oname]
        for l in list(out.inputs["Surface"].links): nt.links.remove(l)
        nt.links.new(nt.nodes[emis[mode]].outputs[0], out.inputs["Surface"]); nt.update_tag()
        bpy.data.materials[mname].update_tag()
    sc.view_settings.view_transform = "Standard" if mode == "albedo" else "Raw"

obs = [o for o in bpy.data.objects if o.type == "MESH"]
pts = [o.matrix_world @ Vector(c) for o in obs for c in o.bound_box]
H = max(p.z for p in pts)
R = max(math.hypot(p.x, p.y) for o in obs for p in [o.matrix_world @ v.co for v in o.data.vertices])
ortho = max(H * 1.02, 2 * R * 1.04 * 2)
cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam")); sc.collection.objects.link(cam); sc.camera = cam
cam.data.type = "ORTHO"; cam.data.ortho_scale = ortho; cam.data.clip_end = 500
sc.render.resolution_x, sc.render.resolution_y = FW, FH
out_dir = os.path.dirname(PRE); tmp = PRE + "_frames"; os.makedirs(tmp, exist_ok=True)
for k in range(N):
    a = 2 * math.pi * k / N
    d = 100
    cam.location = (math.cos(a) * d, math.sin(a) * d, ortho / 2)
    cam.rotation_euler = (Vector((0, 0, ortho / 2)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    for mode in ("albedo", "normal", "ao"):
        set_mode(mode)
        sc.render.filepath = os.path.join(tmp, f"{k}_{mode}.png")
        bpy.ops.render.render(write_still=True)
json.dump({"frames": N, "frame_px": [FW, FH], "cols": 4, "rows": 2, "width_m": ortho / 2, "height_m": ortho, "tree_height": H, "radius": R},
          open(PRE + "_impostor.json", "w"), indent=1)
print("IMPOSTOR", ortho, H, R)
