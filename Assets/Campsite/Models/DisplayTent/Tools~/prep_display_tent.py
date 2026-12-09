# Display Tent prep (r21, Cor 12-03): "Display Tent" by Dimension Dazzle (Sketchfab, CC BY 4.0) -> a 4.5 x 3.0 m pop-up
# canopy, ~3.1 m peak, white fabric + metal frame, decimated, FBX for Unity (Campsite/Prop Fade materials made by R9DisplayTent).
# blender -b --factory-startup --python prep.py -- <display_tent.glb> <out dir (Assets/Campsite/Models/DisplayTent)> <preview dir>
import bpy, bmesh, sys, os, math, json
import numpy as np
from mathutils import Vector, Matrix

a = sys.argv[sys.argv.index('--') + 1:]
SRC, OUT, PREV = [os.path.abspath(x) for x in a[:3]]
os.makedirs(OUT, exist_ok=True); os.makedirs(PREV, exist_ok=True)
W = float(os.environ.get('TENT_W', 4.5)); D = float(os.environ.get('TENT_D', 3.0))   # footprint (m): X along the open side, Y depth
ZS, LIFT, LIFT_ABOVE = 2.8, 0.3, 0.45   # height scale; everything above 0.45 (source units) lifted 0.3 m (legs stretch)
TARGET = int(os.environ.get('TENT_TARGET', 8000))
FRAME_T = int(os.environ.get('TENT_FRAME', 2000))
PROTECT = os.environ.get('TENT_PROTECT', '0') == '1'
VAL_LO, VAL_HI = 1.95, 2.45
DISSOLVE = os.environ.get('TENT_DISSOLVE', '0') == '1'

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=SRC)
src = [o for o in bpy.data.objects if o.type == 'MESH'][0]
me = src.data
me.transform(src.matrix_world)
src.parent = None; src.matrix_world = Matrix.Identity(4)
for o in [o for o in bpy.data.objects if o.type != 'MESH']: bpy.data.objects.remove(o)

# ---- classify faces: frame (dark in the albedo) vs fabric --------------------------------------------------------------
img = bpy.data.images['Image_0']
w, h = img.size
px = np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4)[:, :, :3]
uvl = me.uv_layers.active.data
me.materials.clear()
fab = bpy.data.materials.new('DisplayTent_Fabric'); fab.diffuse_color = (0.92, 0.92, 0.9, 1)
met = bpy.data.materials.new('DisplayTent_Frame'); met.diffuse_color = (0.55, 0.56, 0.58, 1); met.metallic = 0.8
me.materials.append(fab); me.materials.append(met)
frame_faces = 0
for p in me.polygons:
    u = sum(uvl[i].uv.x for i in p.loop_indices) / p.loop_total; v = sum(uvl[i].uv.y for i in p.loop_indices) / p.loop_total
    c = px[min(h - 1, max(0, int((v % 1) * h))), min(w - 1, max(0, int((u % 1) * w)))]
    dark = (c.max() < 0.12) or (c[2] - c[0] < 0.05 and c.max() < 0.35)      # black / grey metal, the fabric is saturated blue
    p.material_index = 1 if dark else 0
    frame_faces += dark
lum0 = px @ np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)
bl0 = (px[:, :, 2] - px[:, :, 0]) > 0.08
m0 = np.median(lum0[bl0]); yy, xx = np.nonzero(bl0 & (np.abs(lum0 - m0) < 0.004))
k0 = len(yy) // 2; PLAIN_UV = ((xx[k0] + 0.5) / w, (yy[k0] + 0.5) / h)
print('plain uv', PLAIN_UV)
print('frame faces', frame_faces, 'of', len(me.polygons))

# ---- recentre, size, stretch legs -----------------------------------------------------------------------------------
vs = np.array([v.co[:] for v in me.vertices])
mn, mx = vs.min(0), vs.max(0)
cx, cy, z0 = (mn[0] + mx[0]) / 2, (mn[1] + mx[1]) / 2, mn[2]
sx, sy = W / (mx[0] - mn[0]), D / (mx[1] - mn[1])
for v in me.vertices:
    x, y, z = v.co.x - cx, v.co.y - cy, v.co.z - z0
    v.co = Vector((x * sx, y * sy, z * ZS + (LIFT if z > LIFT_ABOVE else 0.0)))
print('scale', sx, sy, ZS)

# ---- materials, split, decimate -------------------------------------------------------------------------------------
def rebuild_valances(o):
    # the valances are pairs of nearly coplanar shells 1 mm apart: any decimation makes the inner one poke through.
    # Replace them with one clean thin box per side (the union of that side's valance islands), mapped to plain fabric.
    bm = bmesh.new(); bm.from_mesh(o.data); bm.verts.ensure_lookup_table()
    seen = set(); kill = []; sides = {}
    for v in bm.verts:
        if v.index in seen: continue
        st = [v]; seen.add(v.index); comp = []
        while st:
            x = st.pop(); comp.append(x)
            for e in x.link_edges:
                y = e.other_vert(x)
                if y.index not in seen: seen.add(y.index); st.append(y)
        ps = np.array([x.co[:] for x in comp]); mn, mx = ps.min(0), ps.max(0)
        ext = mx - mn; c = (mn + mx) / 2
        thin = min(ext[0], ext[1]); edge = abs(c[0]) > W / 2 - 0.1 if ext[0] < ext[1] else abs(c[1]) > D / 2 - 0.1
        if mn[2] >= VAL_LO and mx[2] <= VAL_HI and ext[2] > 0.2 and thin < 0.08 and edge:
            key = ('x+' if c[0] > 0 else 'x-') if ext[0] < ext[1] else ('y+' if c[1] > 0 else 'y-')
            lo, hi = sides.get(key, (mn, mx)); sides[key] = (np.minimum(lo, mn), np.maximum(hi, mx)); kill += comp
    bmesh.ops.delete(bm, geom=list(set(kill)), context='VERTS')
    uv = bm.loops.layers.uv.active
    for key, (mn, mx) in sides.items():
        mn = mn.copy(); mx = mx.copy()
        ax = 0 if key[0] == 'x' else 1
        mid = (mn[ax] + mx[ax]) / 2; half = max(0.015, (mx[ax] - mn[ax]) / 2); mn[ax], mx[ax] = mid - half, mid + half
        r = bmesh.ops.create_cube(bm, size=1.0)
        for v in r['verts']:
            v.co = Vector([mn[i] + (v.co[i] + 0.5) * (mx[i] - mn[i]) for i in range(3)])
        for f in {f for v in r['verts'] for f in v.link_faces}:
            f.material_index = 0
            for l in f.loops: l[uv].uv = PLAIN_UV
    print('valances rebuilt', {k: (v[0].round(3).tolist(), v[1].round(3).tolist()) for k, v in sides.items()}, 'removed verts', len(set(kill)))
    bm.to_mesh(o.data); bm.free()
rebuild_valances(src)
bpy.context.view_layer.objects.active = src; src.select_set(True)
bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT')
bpy.ops.mesh.remove_doubles(threshold=0.0005)
bpy.ops.mesh.separate(type='MATERIAL'); bpy.ops.object.mode_set(mode='OBJECT')
objs = [o for o in bpy.data.objects if o.type == 'MESH']
def tris(o): return sum(len(p.vertices) - 2 for p in o.data.polygons)
for o in objs: print('part', o.name, o.data.materials[0].name if o.data.materials else '', tris(o))
fabric = [o for o in objs if o.data.polygons and o.data.polygons[0].material_index == 0 and o.data.materials[o.data.polygons[0].material_index].name.startswith('DisplayTent_Fabric')]
total0 = sum(tris(o) for o in objs)
for o in objs:
    bpy.context.view_layer.objects.active = o
    mat = o.data.materials[o.data.polygons[0].material_index].name if o.data.polygons else ''
    if mat.startswith('DisplayTent_Fabric') and DISSOLVE:
        m = o.modifiers.new('dis', 'DECIMATE'); m.decimate_type = 'DISSOLVE'; m.angle_limit = math.radians(1.5); m.delimit = {'UV'}
        bpy.ops.object.modifier_apply(modifier=m.name); print('dissolved', tris(o))
        m = o.modifiers.new('tri', 'TRIANGULATE'); bpy.ops.object.modifier_apply(modifier=m.name)
def isfab(o): return o.data.materials[o.data.polygons[0].material_index].name.startswith('DisplayTent_Fabric')
for it in range(4):
    for o in objs:
        tgt = TARGET - FRAME_T if isfab(o) else FRAME_T
        if tris(o) <= tgt * 1.02: continue
        bpy.context.view_layer.objects.active = o
        m = o.modifiers.new('col', 'DECIMATE'); m.decimate_type = 'COLLAPSE'; m.ratio = tgt / tris(o); m.use_collapse_triangulate = True
        if isfab(o) and PROTECT:
            # the valances are two nearly coplanar shells 1 mm apart: collapsing them makes the inner one poke through,
            # so the valance band keeps its vertices (weight 0 = left alone)
            vg = o.vertex_groups.get('dec') or o.vertex_groups.new(name='dec')
            for v in o.data.vertices: vg.add([v.index], 0.0 if VAL_LO < v.co.z < VAL_HI else 1.0, 'REPLACE')
            m.vertex_group = 'dec'; m.vertex_group_factor = 1.0
        bpy.ops.object.modifier_apply(modifier=m.name)
for o in objs: print('decimated', o.name, tris(o))
for o in objs: o.select_set(True)
bpy.context.view_layer.objects.active = objs[0]
bpy.ops.object.join()
tent = bpy.context.view_layer.objects.active; tent.name = 'display_tent'; tent.data.name = 'display_tent'
# slot order: 0 fabric, 1 frame
names = [m.name for m in tent.data.materials]
print('slots', names)
fi = [i for i, n in enumerate(names) if n.startswith('DisplayTent_Fabric')][0]
ri = [i for i, n in enumerate(names) if n.startswith('DisplayTent_Frame')][0]
for p in tent.data.polygons: p.material_index = 0 if p.material_index == fi else 1
tent.data.materials[0] = fab; tent.data.materials[1] = met
bpy.ops.object.select_all(action='DESELECT'); tent.select_set(True); bpy.context.view_layer.objects.active = tent
bpy.ops.object.shade_smooth_by_angle(angle=math.radians(40))
bm = bmesh.new(); bm.from_mesh(tent.data)
total = sum(len(f.verts) - 2 for f in bm.faces); bm.free()
fab_t = sum(len(p.vertices) - 2 for p in tent.data.polygons if p.material_index == 0)
print('TOTAL tris', total, 'fabric', fab_t, 'frame', total - fab_t, 'from', total0)

# legs: frame verts below 0.5 m, clustered
vs = np.array([tent.data.vertices[i].co[:] for p in tent.data.polygons if p.material_index == 1 for i in p.vertices])
low = vs[vs[:, 2] < 0.5]
legs = []
for v in low:
    for L in legs:
        if abs(L[0] - v[0]) < 0.3 and abs(L[1] - v[1]) < 0.3: L[2].append(v); break
    else: legs.append([v[0], v[1], [v]])
legs = [np.array(L[2]).mean(0) for L in legs if len(L[2]) > 4]
allv = np.array([v.co[:] for v in tent.data.vertices])
fv = np.array([tent.data.vertices[i].co[:] for p in tent.data.polygons if p.material_index == 0 for i in p.vertices])
walls = fv[fv[:, 2] < 1.2]
# the low side covers: fabric islands under 1.3 m, one box each (for the patch's colliders)
bm = bmesh.new(); bm.from_mesh(tent.data); bm.faces.ensure_lookup_table()
low_f = {f.index for f in bm.faces if f.material_index == 0 and max(v.co.z for v in f.verts) < 1.3}
seenf = set(); walls_bb = []
for f0 in bm.faces:
    if f0.index not in low_f or f0.index in seenf: continue
    st = [f0]; seenf.add(f0.index); vs_ = []
    while st:
        f = st.pop(); vs_ += [v.co[:] for v in f.verts]
        for e in f.edges:
            for g in e.link_faces:
                if g.index in low_f and g.index not in seenf: seenf.add(g.index); st.append(g)
    a_ = np.array(vs_); walls_bb.append([a_.min(0).round(3).tolist(), a_.max(0).round(3).tolist()])
bm.free()
walls_bb.sort(key=lambda b: -(b[1][0] - b[0][0] + b[1][1] - b[0][1]))
print('WALLS', walls_bb)
info = dict(walls=walls_bb, tris=int(total), fabric=int(fab_t), frame=int(total - fab_t), min=allv.min(0).round(3).tolist(), max=allv.max(0).round(3).tolist(),
            legs=[[round(float(l[0]), 3), round(float(l[1]), 3)] for l in legs], wall_top=round(float(walls[:, 2].max()), 3),
            wall_y_mean=round(float(walls[:, 1].mean()), 3),
            valance_bottom=round(float(fv[fv[:, 2] > 1.2][:, 2].min()), 3), peak=round(float(allv[:, 2].max()), 3))
print('INFO', json.dumps(info))

# ---- the white fabric albedo: the source's shading kept as a gentle grey variation on off-white ------------------------
lum = px @ np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)
blue = (px[:, :, 2] - px[:, :, 0]) > 0.08
med = float(np.median(lum[blue])) if blue.any() else 0.1
var = np.clip(lum / max(med, 1e-3), 0.55, 1.35)
base = np.array([0.93, 0.93, 0.91], dtype=np.float32)
out = np.clip(base[None, None, :] * (0.82 + 0.18 * var[:, :, None]), 0, 1)
out = np.where(blue[:, :, None], out, base[None, None, :])
ti = bpy.data.images.new('display_tent_fabric', w, h, alpha=False)
ti.pixels[:] = np.concatenate([out, np.ones((h, w, 1), np.float32)], 2).ravel()
ti.scale(1024, 1024); print('saving tex', OUT)
ti.filepath_raw = os.path.join(OUT, 'display_tent_fabric.png'); ti.file_format = 'PNG'; ti.save()

# marker: the open side (front), for the patch to check which way the import faces
mk = bpy.data.objects.new('open_side', None); bpy.context.scene.collection.objects.link(mk); mk.location = (0, -D / 2, 1.0)
for o in bpy.data.objects: o.select_set(o in (tent, mk))
bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, 'display_tent.fbx'), use_selection=True, object_types={'MESH', 'EMPTY'},
                         bake_space_transform=True, apply_scale_options='FBX_SCALE_UNITS', axis_forward='-Z', axis_up='Y',
                         mesh_smooth_type='FACE', add_leaf_bones=False, bake_anim=False, path_mode='STRIP')
json.dump(info, open(os.path.join(PREV, 'info.json'), 'w'), indent=1)

# ---- previews ---------------------------------------------------------------------------------------------------------
fab.use_nodes = True; b = fab.node_tree.nodes['Principled BSDF']
t = fab.node_tree.nodes.new('ShaderNodeTexImage'); t.image = ti; fab.node_tree.links.new(t.outputs[0], b.inputs['Base Color']); b.inputs['Roughness'].default_value = 0.85
met.use_nodes = True; b2 = met.node_tree.nodes['Principled BSDF']; b2.inputs['Base Color'].default_value = (0.55, 0.56, 0.58, 1); b2.inputs['Metallic'].default_value = 0.8; b2.inputs['Roughness'].default_value = 0.4
sc = bpy.context.scene
bpy.ops.mesh.primitive_plane_add(size=14); g = bpy.context.active_object
gm = bpy.data.materials.new('g'); gm.use_nodes = True; gm.node_tree.nodes['Principled BSDF'].inputs['Base Color'].default_value = (0.25, 0.3, 0.2, 1); g.data.materials.append(gm)
# a 1.8 m person-size post and a 0.75 m table for scale
bpy.ops.mesh.primitive_cylinder_add(radius=0.2, depth=1.8, location=(1.2, 0.2, 0.9))
bpy.ops.mesh.primitive_cube_add(size=1, location=(0, 0, 0.375)); tb = bpy.context.active_object; tb.scale = (1.8, 0.75, 0.75)
cam = bpy.data.cameras.new('c'); co = bpy.data.objects.new('c', cam); sc.collection.objects.link(co); sc.camera = co; cam.lens = 28
l = bpy.data.lights.new('s', 'SUN'); l.energy = 3.5; lo = bpy.data.objects.new('s', l); sc.collection.objects.link(lo); lo.rotation_euler = (0.7, 0.2, 0.9)
wd = bpy.data.worlds.new('w'); sc.world = wd; wd.use_nodes = True; wd.node_tree.nodes['Background'].inputs[1].default_value = 0.8
sc.render.engine = 'BLENDER_EEVEE_NEXT' if bpy.app.version < (5, 0, 0) else 'BLENDER_EEVEE'
sc.render.resolution_x = 1000; sc.render.resolution_y = 700
for name, loc, at in [('front', (4.5, -8.0, 2.2), (0, 0, 1.3)), ('back', (-5.0, 7.5, 3.0), (0, 0, 1.2)), ('inside', (0.6, -3.4, 1.6), (-0.4, 1.5, 1.0)), ('valance', (1.0, -4.2, 2.3), (0, -1.5, 2.25))]:
    co.location = loc; d = Vector(at) - Vector(loc); co.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()
    sc.render.filepath = os.path.join(PREV, name + '.png'); print('render', sc.render.filepath); bpy.ops.render.render(write_still=True)
