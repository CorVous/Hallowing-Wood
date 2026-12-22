# The campground's built things (food lockers, bear bin, vault toilet, bollards, tent-pad timbers, sign posts, board
# frames, supply counter, tape shelf, marshmallow bag, green-light post, wagon cushion, cabin hasp), modelled here to
# replace the plain cubes they were blocked out with. Same outer sizes and the same materials as the cubes had.
#   blender -b --factory-startup --python make_camp_built.py -- <out dir> [render dir]
# writes camp_built.fbx and Tools~/camp_built.txt ("mesh|materials|triangles" in submesh order) for CampBuiltSwap.cs.
# Coordinates in here are Unity's (metres, Y up, Z forward). "group" meshes sit at the prop's root. "part" meshes take
# the place of one scaled cube, so they are divided by that cube's scale (normals too) and the object keeps its scale
# and its box collider.
import bpy, bmesh, sys, os, math, random
from mathutils import Vector, Matrix
argv = sys.argv[sys.argv.index("--") + 1:]
OUT = argv[0]; os.makedirs(OUT, exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
V = Vector
rnd = random.Random(12)
# metres one texture tile covers, and the material's own tiling (divided out so the metres hold)
MAT = {"wood": (1.6, 1, 1), "wall": (1.6, .6, .6), "metal": (.8, 1, 2), "locker": (1.3, 1, 1), "trim": (1.3, 1, 1),
       "door": (1.3, 1, 2), "roof": (1.5, 3, 1.5), "concrete": (2, 1, 1), "bag": (1, 1, 1), "band": (1, 1, 1),
       "cushion": (.5, 1, 1), "iron": (.4, 1, 1)}
PATH = {k: "Assets/Road/Generated/road_%s.mat" % {"trim": "locker_trim"}.get(k, k) for k in ("wood", "wall", "metal", "locker", "trim", "door", "roof", "concrete")}
PATH.update(bag="Assets/Cooking/Models/mallow/MallowBag.mat", band="Assets/Cooking/Models/mallow/MallowBagBand.mat",
            cushion="Assets/Campsite/Props/Wagon/cart_cushion.mat", iron="Assets/Lore/Generated/lore_iron_dark.mat")
# the planks in dark_wooden_planks, as (bottom, top) in v, so one board shows one plank
ROWS = [(1 - b / 400, 1 - a / 400) for a, b in ((24, 63), (67, 106), (110, 150), (154, 197), (201, 242), (246, 288), (292, 330), (334, 375))]


class M:
    def __init__(s): s.f = []          # (points, uvs, material, smoothing group)
    g = 0
    def face(s, pts, uvs, mat): s.f.append(([V(p) for p in pts], uvs, mat, M.g))

    def bm(s, bm, mat, R=None, at=(0, 0, 0), grain=None, row=None, flat=None):
        """take a bmesh in its own axes: box-mapped in metres, grain = the axis (0,1,2) the wood runs along"""
        M.g += 1
        t, su, sv = MAT[mat]; off = (rnd.random(), rnd.random())
        r = ROWS[(row if row is not None else rnd.randrange(8)) % 8]
        lo = [min(v.co[i] for v in bm.verts) for i in range(3)]; hi = [max(v.co[i] for v in bm.verts) for i in range(3)]
        bm.normal_update()
        R = R or Matrix.Identity(3); at = V(at)
        for f in bm.faces:
            n = f.normal; a = max(range(3), key=lambda i: abs(n[i])); uv = []
            ax = [i for i in range(3) if i != a]
            if grain is not None and a != grain: ax = [grain] + [i for i in ax if i != grain]
            elif grain is None and a == 0: ax = [2, 1]
            for l in f.loops:
                c = l.vert.co; u, w = c[ax[0]] / t + off[0], c[ax[1]] / t + off[1]
                if grain is not None and mat in ("wood", "wall"):
                    k = max(hi[ax[1]] - lo[ax[1]], 1e-6)
                    if k < .26:
                        q = (c[ax[1]] - lo[ax[1]]) / k; span = min(r[1] - r[0], k / t * 1.0)
                        w = (r[0] + r[1]) / 2 + (q - .5) * span
                    if a == grain: u = c[ax[0]] / t * .3 + off[0]   # end grain: a short bit of plank
                uv.append((u / su, w / sv))
            s.face([R @ l.vert.co + at for l in f.loops], uv, mat)
        bm.free()

    def box(s, c, d, mat, bev=.004, seg=1, R=None, grain=None, row=None, wob=0, cuts=0, taper=None):
        bm = bmesh.new(); bmesh.ops.create_cube(bm, size=1)
        for v in bm.verts:
            v.co = V((v.co.x * d[0], v.co.y * d[1], v.co.z * d[2]))
            if taper and v.co[taper[0]] * taper[1] > 0:
                for i in range(3):
                    if i != taper[0]: v.co[i] *= taper[2]
        if cuts:
            g = grain if grain is not None else max(range(3), key=lambda i: d[i])
            bmesh.ops.subdivide_edges(bm, edges=[e for e in bm.edges if abs((e.verts[0].co - e.verts[1].co)[g]) > d[g] * .9], cuts=cuts)
            if wob:
                o = [i for i in range(3) if i != g]
                for v in bm.verts:
                    if abs(v.co[g]) < d[g] * .499:
                        for i in o: v.co[i] -= math.copysign(rnd.random() * wob, v.co[i])
        if bev:
            es = [e for e in bm.edges if len(e.link_faces) == 2 and e.calc_face_angle() > .6]
            bmesh.ops.bevel(bm, geom=es, offset=min(bev, min(d) * .45), segments=seg, profile=.5, affect='EDGES', clamp_overlap=True)
        s.bm(bm, mat, R, c, grain, row)

    def lathe(s, prof, mat, at=(0, 0, 0), R=None, n=12, u=1):
        """profile (radius, height) turned about Y"""
        M.g += 1; R = R or Matrix.Identity(3); at = V(at); t, su, sv = MAT[mat]
        rmax = max(p[0] for p in prof)
        k = max(1, round(2 * math.pi * rmax / t)) if 2 * math.pi * rmax > t * .5 else 2 * math.pi * rmax / t
        P = lambda r, y, i: R @ V((r * math.cos(2 * math.pi * i / n), y, r * math.sin(2 * math.pi * i / n))) + at
        L = 0
        for (r0, y0), (r1, y1) in zip(prof, prof[1:]):
            dl = math.hypot(r1 - r0, y1 - y0); v0, v1 = L / t / sv, (L + dl) / t / sv; L += dl
            for i in range(n):
                u0, u1 = i / n * k / su, (i + 1) / n * k / su
                q = [(P(r0, y0, i), (u0, v0)), (P(r1, y1, i), (u0, v1)), (P(r1, y1, i + 1), (u1, v1)), (P(r0, y0, i + 1), (u1, v0))]
                if r0 < 1e-6: q.pop(3)
                elif r1 < 1e-6: q.pop(2)
                s.face([a for a, b in q], [b for a, b in q], mat)

    def tube(s, path, r, mat, n=8, cap=True):
        M.g += 1; path = [V(p) for p in path]; t, su, sv = MAT[mat]; rings = []; up = None
        for i, p in enumerate(path):
            d = (path[min(i + 1, len(path) - 1)] - path[max(i - 1, 0)]).normalized()
            if up is None: up = d.orthogonal().normalized()
            up = (up - d * up.dot(d)).normalized(); b = d.cross(up)
            rings.append([p + (up * math.cos(2 * math.pi * k / n) + b * math.sin(2 * math.pi * k / n)) * r for k in range(n)])
        L = 0
        for i in range(len(rings) - 1):
            dl = (path[i + 1] - path[i]).length; v0, v1 = L / t / sv, (L + dl) / t / sv; L += dl
            for k in range(n):
                a, b = k, (k + 1) % n; u0, u1 = k / n * r * 6 / t / su, (k + 1) / n * r * 6 / t / su
                s.face([rings[i][a], rings[i][b], rings[i + 1][b], rings[i + 1][a]], [(u0, v0), (u1, v0), (u1, v1), (u0, v1)], mat)
        if cap:
            M.g += 1
            s.face(rings[0][::-1], [(.1 * math.cos(k), .1 * math.sin(k)) for k in range(n)], mat)
            s.face(rings[-1], [(.1 * math.cos(k), .1 * math.sin(k)) for k in range(n)], mat)

    def prism(s, pts, a, b, mat, axis=0, bev=0, grain=None, row=None, at=(0, 0, 0), R=None):
        """an outline of the two other axes (in order) pushed along `axis` from a to b"""
        bm = bmesh.new(); o = [i for i in range(3) if i != axis]
        def mk(p, d): c = [0, 0, 0]; c[axis] = d; c[o[0]], c[o[1]] = p; return bm.verts.new(c)
        A = [mk(p, a) for p in pts]; B = [mk(p, b) for p in pts]
        bm.faces.new(A); bm.faces.new(B[::-1])
        for i in range(len(pts)):
            j = (i + 1) % len(pts); bm.faces.new((A[i], B[i], B[j], A[j]))
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        if bev: bmesh.ops.bevel(bm, geom=[e for e in bm.edges if e.calc_face_angle() > .5], offset=bev, segments=1, profile=.5, affect='EDGES', clamp_overlap=True)
        s.bm(bm, mat, R, at, grain, row)

    def bolt(s, p, n, r=.012, mat="metal", h=.006, k=6):
        """a hex or round bolt head on a face whose outward direction is n"""
        q = V((0, 1, 0)).rotation_difference(V(n)).to_matrix()
        s.lathe([(r, -.002), (r, h * .7), (r * .75, h), (0, h)], mat, p, q, k)


def rx(a): return Matrix.Rotation(math.radians(a), 3, 'X')
def rz(a): return Matrix.Rotation(math.radians(a), 3, 'Z')
def ry(a): return Matrix.Rotation(math.radians(a), 3, 'Y')


groups, parts = {}, {}
def group(name): m = groups[name] = M(); return m
def part(name, scale): m = M(); parts[name] = (m, V(scale)); return m


# ---------------------------------------------------------------- food locker (opens to +Z; the lid stays at 1.0375)
def locker():
    m = group("food_locker"); W, D = 1.2, .75; F = D / 2
    y0, y1 = .125, 1.005
    for x in (-.45, .45):                                   # skids, deep enough to reach the ground on a slope
        m.box((x, -.05, 0), (.10, .36, .74), "trim", .006)
    m.box((0, (y0 + y1) / 2, -.01), (W, y1 - y0, D - .04), "locker", .012, 2)
    # front frame, standing proud of the doors
    fz = F - .004; fw = .055
    for x in (-W / 2 + fw / 2, W / 2 - fw / 2): m.box((x, (y0 + y1) / 2 + .004, fz - .012), (fw, y1 - y0 + .012, .05), "locker", .007)
    m.box((0, y1 - .024, fz - .012), (W - .1, .072, .049), "locker", .006)
    m.box((0, y0 + .035, fz - .012), (W - .1, .07, .049), "locker", .006)
    m.box((0, .565, F - .03), (W - .1, y1 - y0 - .1, .012), "trim", 0)        # the dark gap round the doors
    dw = (W - 2 * fw) / 2 - .010; dh = y1 - y0 - .13 - .014; cy = (y0 + .07 + y1 - .06) / 2
    for s in (-1, 1):
        cx = s * (dw / 2 + .004)
        m.box((cx, cy, F - .016), (dw, dh, .024), "locker", .005)
        # pressed stiffening panel: a raised rim round a flat centre
        for yy, hh in ((cy + dh * .5 - .06, .016), (cy - dh * .5 + .06, .016)): m.box((cx, yy, F - .003), (dw - .10, hh, .014), "locker", .006)
        for xx in (cx - dw / 2 + .056, cx + dw / 2 - .056): m.box((xx, cy, F - .003), (.016, dh - .12, .0138), "locker", .006)
        hx = s * (W / 2 - fw - .004)                        # hinges: three barrels a door
        for yy in (cy - dh * .36, cy, cy + dh * .36):
            m.lathe([(0, -.045), (.010, -.045), (.010, .045), (0, .045)], "metal", (hx, yy, F + .002), None, 8)
        for k in range(3): m.box((s * (W / 2 + .001), .80 - k * .035, -.06), (.012, .014, .26), "trim", .005)   # side louvres
    # the bear-proof latch: a hooded pocket with a paddle in it
    m.box((.062, cy + .06, F + .004), (.105, .15, .016), "trim", .005)
    m.box((.062, cy + .125, F + .022), (.115, .022, .05), "locker", .006)
    for x in (.010, .114): m.box((x, cy + .06, F + .018), (.012, .14, .042), "locker", .004)
    m.box((.062, cy + .055, F + .017), (.075, .085, .012), "metal", .004, 1, rx(-9))
    m.lathe([(0, -.045), (.007, -.045), (.007, .045), (0, .045)], "metal", (.062, cy + .100, F + .018), rz(90), 8)
    m.box((-.07, cy + .06, F + .001), (.05, .05, .010), "metal", .003); m.bolt((-.07, cy + .06, F + .006), (0, 0, 1), .010)
    # lid: a folded sheet with a rolled front, one flat top so things can stand on it
    m.box((0, 1.02, 0), (1.23, .035, .78), "locker", .010, 2)
    m.box((0, .992, F + .009), (1.21, .03, .012), "locker", .004)
    for x in (-.55, .55):                                   # lifting eyes at the back corners, below the top
        m.tube([(x - .025, .93, -F - .012), (x - .025, .965, -F - .022), (x + .025, .965, -F - .022), (x + .025, .93, -F - .012)], .006, "metal", 6)


# ---------------------------------------------------------------- bear-proof bin (chute to -Z)
def bin_():
    m = group("bear_bin"); W, D = .9, .8; F = -D / 2
    for x in (-.36, .36):
        m.box((x, -.05, 0), (.10, .36, .74), "trim", .006)
    # body with a sloped top: outline in Y,Z pushed along X
    m.prism([(.12, F), (.86, F), (1.13, F + .22), (1.13, D / 2 - .02), (1.09, D / 2), (.12, D / 2)], -W / 2, W / 2, "locker", 0, .012)
    for x in (-W / 2 - .001, W / 2 + .001):                 # side pressings
        m.box((x, .56, .0), (.014, .60, .015), "locker", .006); m.box((x, .87, .0), (.0138, .015, .60), "locker", .006); m.box((x, .25, .0), (.0138, .015, .60), "locker", .006)
    # service door
    m.box((0, .455, F - .001), (.80, .60, .010), "trim", 0)
    m.box((0, .455, F - .010), (.775, .575, .022), "locker", .005)
    for yy in (.455 - .22, .455 + .22): m.box((0, yy, F - .021), (.66, .016, .012), "locker", .005)
    for xx in (-.32, .32): m.box((xx, .455, F - .021), (.016, .43, .0118), "locker", .005)
    for yy in (.27, .64): m.lathe([(0, -.05), (.011, -.05), (.011, .05), (0, .05)], "metal", (-.402, yy, F - .012), None, 8)
    m.box((.33 + .02, .50, F - .024), (.045, .11, .012), "metal", .003); m.lathe([(.013, 0), (.013, .012), (.009, .016), (0, .016)], "trim", (.35, .50, F - .029), rx(-90), 10)
    # chute door on the slope, with a hooded handle
    a = math.degrees(math.atan2(.22, .27)); R = rx(a); c = V((0, .995, F + .11)); n = R @ V((0, 0, -1)); up = R @ V((0, 1, 0))
    m.box(c + n * .001, (.72, .285, .010), "trim", 0, 1, R)
    m.box(c + n * .012, (.69, .262, .024), "locker", .006, 1, R)
    m.box(c + n * .033 + up * .055, (.30, .020, .055), "locker", .006, 1, R)
    for x in (-.145, .145): m.box(c + n * .031 + V((x, 0, 0)) + up * .015, (.012, .085, .048), "locker", .004, 1, R)
    m.box(c + n * .028 + up * .012, (.20, .055, .010), "metal", .003, 1, R @ rx(12))
    m.lathe([(0, -.33), (.012, -.33), (.012, .33), (0, .33)], "metal", c + n * .010 - up * .137, rz(90), 8)
    m.box((0, 1.128, .10), (.96, .034, .64), "locker", .010, 2)     # top cap


# ---------------------------------------------------------------- vault toilet (doors to -Z)
def toilet():
    m = group("vault_toilet")
    x0, x1, z0, z1 = -1.4, 1.4, -1.0, 1.4; base = .15
    s = math.tan(math.radians(8)); top = lambda z: 2.62 - .055 - (z - .2) * s      # under the roof deck
    # concrete curb the walls stand on
    m.box((0, base + .05, .2), (2.83, .12, 2.43), "concrete", .012)
    # shell behind the boards
    m.prism([(base, z0 + .02), (top(z0), z0 + .02), (top(z1), z1 - .02), (base, z1 - .02)], x0 + .02, x1 - .02, "wall", 0, 0, 2)
    # board and batten: battens hide where one board meets the next
    y0 = base + .10; nb = 14; bw = (x1 - x0) / nb
    door = lambda x: any(abs(x - d) < .425 + .06 for d in (-.7, .7))
    for i in range(nb):
        x = x0 + (i + .5) * bw
        for z, out in ((z0, -1), (z1, 1)):
            lo = 2.12 if out < 0 and door(x) else y0
            m.box((x, (lo + top(z) - .01) / 2, z - out * .008), (bw - .006, top(z) - .01 - lo, .022), "wall", .003, 1, None, 1)
    nz = 12; bz = (z1 - z0) / nz
    for i in range(nz):
        z = z0 + (i + .5) * bz
        for x, out in ((x0, -1), (x1, 1)):
            t = top(z + bz / 2) - .005
            m.box((x - out * .008, (y0 + t) / 2, z), (.022, t - y0, bz - .006), "wall", .003, 1, None, 1)
    for i in range(1, nb):
        x = x0 + i * bw
        m.box((x, (y0 + top(z1) - .02) / 2, z1 + .008), (.045, top(z1) - .02 - y0, .018), "wall", .004, 1, None, 1)
        if not door(x) and abs(x) > .3: m.box((x, (y0 + top(z0) - .02) / 2, z0 - .008), (.045, top(z0) - .02 - y0, .018), "wall", .004, 1, None, 1)
    for i in range(1, nz):
        z = z0 + i * bz
        for x, out in ((x0, -1), (x1, 1)): m.box((x + out * .008, (y0 + top(z) - .02) / 2, z), (.018, top(z) - .02 - y0, .045), "wall", .004, 1, None, 1)
    for x in (x0, x1):                                      # corner posts
        for z in (z0, z1): m.box((x, (y0 + top(z) - .02) / 2, z), (.10, top(z) - .02 - y0, .10), "wood", .008, 1, None, 1)
    # screened vents high on both sides
    for x, out in ((x0, -1), (x1, 1)):
        m.box((x + out * .012, 2.02, .2), (.03, .30, .80), "trim", .004)
        for yy in (1.855, 2.185): m.box((x + out * .02, yy, .2), (.05, .05, .90), "wood", .005, 1, None, 2)
        for zz in (-.225, .625): m.box((x + out * .02, 2.02, zz), (.05, .28, .05), "wood", .005, 1, None, 1)
        for k in range(5): m.box((x + out * .028, 1.90 + k * .06, .2), (.035, .008, .79), "wood", 0, 1, rz(out * -35), 2)
    # doors: steel leaf in a timber frame
    for d, hinge in ((-.7, -1), (.7, 1)):
        for xx in (d - .455, d + .455): m.box((xx, 1.09, z0 - .012), (.065, 2.09, .06), "wood", .006, 1, None, 1)
        m.box((d, 2.10, z0 - .012), (.975, .07, .064), "wood", .006, 1, None, 0)
        m.box((d, 1.09, z0 + .004), (.85, 2.0, .02), "trim", 0)
        m.box((d, 1.09, z0 - .012), (.83, 1.97, .036), "door", .005)
        m.box((d, .28, z0 - .031), (.74, .26, .006), "metal", .002)                       # kick plate
        for xx in (d - .34, d + .34):
            for yy in (.18, .38): m.bolt((xx, yy, z0 - .034), (0, 0, -1), .006, "metal", .003, 6)
        for k in range(6): m.box((d, .56 + k * .04, z0 - .033), (.42, .030, .008), "door", 0, 1, rx(28))   # louvre
        for yy in (.54, .78): m.box((d, yy, z0 - .032), (.48, .022, .014), "door", .004)
        for xx in (d - .23, d + .23): m.box((xx, .66, z0 - .032), (.022, .25, .0138), "door", .004)
        hx = d - hinge * -.36 * -1                          # the handle side is the one away from the hinge
        m.box((hx, 1.05, z0 - .033), (.055, .22, .008), "metal", .003)
        m.lathe([(.017, 0), (.017, .02), (.010, .03), (.010, .05), (0, .05)], "metal", (hx, 1.09, z0 - .034), rx(-90), 10)
        m.tube([(hx, 1.09, z0 - .078), (hx + hinge * .05, 1.09, z0 - .082), (hx + hinge * .12, 1.085, z0 - .076)], .009, "metal", 8)
        m.lathe([(.012, 0), (.012, .006), (0, .006)], "trim", (hx, 1.00, z0 - .036), rx(-90), 8)
        for yy in (.30, 1.09, 1.88): m.lathe([(0, -.05), (.009, -.05), (.009, .05), (0, .05)], "metal", (d + hinge * .42, yy, z0 - .034), None, 8)
    # roof: rafters, deck, fascia, ribbed steel
    R = rx(8); c = V((0, 2.62, .2)); up = R @ V((0, 1, 0)); fw = R @ V((0, 0, 1))
    for x in (-1.62, -1.08, -.54, 0, .54, 1.08, 1.62): m.box(c - up * .075 + V((x, 0, 0)), (.05, .09, 2.94), "wood", .005, 1, R, 2)
    m.box(c - up * .022, (3.36, .02, 2.96), "wood", 0, 1, R, 2)
    for e in (-1, 1):
        m.box(c - up * .05 + fw * e * 1.485, (3.40, .13, .03), "wood", .005, 1, R, 0)
        m.box(c - up * .05 + V((e * 1.70, 0, 0)), (.03, .13, 2.99), "wood", .005, 1, R, 2)
    bm = bmesh.new(); n = 17; pitch = 3.46 / n; pr = []
    for i in range(n):
        a = -1.73 + i * pitch
        pr += [(a, 0), (a + pitch * .62, 0), (a + pitch * .72, .028), (a + pitch * .90, .028)]
    pr.append((1.73, 0)); L = [bm.verts.new((x, y, -1.54)) for x, y in pr]; Rr = [bm.verts.new((x, y, 1.54)) for x, y in pr]
    for i in range(len(pr) - 1): bm.faces.new((L[i], Rr[i], Rr[i + 1], L[i + 1]))
    m.bm(bm, "roof", R, c - up * .008)
    m.box(c - fw * 1.535 - up * .012, (3.47, .04, .012), "roof", .003, 1, R)
    m.box(c + fw * 1.535 - up * .012, (3.47, .04, .012), "roof", .003, 1, R)
    # vent stack with a flashing boot and a rain cap
    p = (1.0, 0, 1.0)
    m.lathe([(.20, 2.50), (.19, 2.53), (.15, 2.58), (.135, 2.62)], "trim", p, None, 18)
    m.lathe([(.125, 2.4), (.125, 3.42), (.118, 3.42), (.118, 3.30), (0, 3.30)], "locker", p, None, 18)
    for yy in (2.95,): m.lathe([(.126, yy - .02), (.131, yy - .015), (.131, yy + .015), (.126, yy + .02)], "metal", p, None, 18)
    m.lathe([(0, 3.468), (.17, 3.462), (.175, 3.47), (.10, 3.515), (0, 3.53)], "locker", p, None, 18)
    for k in range(3):
        a = k * 2.094 + .4; q = V((1.0 + .12 * math.cos(a), 0, 1.0 + .12 * math.sin(a)))
        m.box(q + V((0, 3.43, 0)), (.02, .085, .006), "metal", 0, 1, ry(-math.degrees(a) + 90))
    m2 = part("toilet_slab", (3.4, .2, 3.6)); m2.box((0, 0, 0), (3.4, .2, 3.6), "concrete", .018, 2)


# ---------------------------------------------------------------- single wooden parts
def post(m, h, w, chamfer, mat="wood", groove=None, row=None):
    """a squared post with eased edges and a weathered, sloped top; fills w x h x w"""
    y1 = h / 2; b = .10 * w; t = chamfer
    pf = lambda k: [(-w / 2 * k + b, -w / 2 * k), (w / 2 * k - b, -w / 2 * k), (w / 2 * k, -w / 2 * k + b), (w / 2 * k, w / 2 * k - b),
                    (w / 2 * k - b, w / 2 * k), (-w / 2 * k + b, w / 2 * k), (-w / 2 * k, w / 2 * k - b), (-w / 2 * k, -w / 2 * k + b)]
    lv = [(-y1, 1)]
    if groove:
        for g in groove: lv += [(y1 - g - .016, 1), (y1 - g - .010, .90), (y1 - g + .010, .90), (y1 - g + .016, 1)]
    lv += [(y1 - t, 1), (y1 - t * .12, .42 if t > w * .15 else 1 - 2 * t / w)]
    bm = bmesh.new(); rings = [[bm.verts.new((x, y, z)) for x, z in pf(k)] for y, k in lv]
    for a, c in zip(rings, rings[1:]):
        for i in range(8): j = (i + 1) % 8; bm.faces.new((a[i], c[i], c[j], a[j]))
    ap = bm.verts.new((0, y1, 0))
    for i in range(8): bm.faces.new((rings[-1][i], ap, rings[-1][(i + 1) % 8]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    if sum(f.normal.y for f in bm.faces if ap in f.verts) < 0: bmesh.ops.reverse_faces(bm, faces=bm.faces)
    m.bm(bm, mat, None, (0, 0, 0), 1, row)


def singles():
    for k in range(3):
        m = part("bollard_%d" % k, (.2, .75, .2)); post(m, .75, .2, .045, groove=(.13,), row=(1, 4, 6)[k])
    for k in range(2):
        for n, d, g in (("x", (3.8, .16, .16), 0), ("z", (.16, .16, 3.4), 2)):
            m = part("timber_%s%d" % (n, k), d); m.box((0, 0, 0), d, "wood", .014, 2, None, g, (0, 3, 5, 2)[k * 2 + (g > 0)], .006, 5)
            for e in (-.40, .02, .41):                      # the spikes that pin it down
                p = [0, .0795, 0]; p[g] = d[g] * e; m.lathe([(.016, -.004), (.016, .0005), (0, .0005)], "wood", p, None, 8)
    for h in (2.27, 1.85, 1.72, 1.57):
        w = .2 if h == 2.27 else .1
        m = part("post_wood_%d" % round(h * 100), (w, h, w)); post(m, h, w, .05 if w > .15 else .022, row=int(h * 10))
    m = part("bucket_post", (.1, 3.0, .1)); post(m, 3.0, .1, .03, row=2)      # holds the hung bucket at the old hut
    for h in (2.65, 2.2, 2.66, 2.6):                        # steel U-channel, web to the sign (-Z)
        m = part("post_metal_%d" % round(h * 100), (.05, h, .05)); o, t = .025, .004
        pr = [(-.013, -o), (.013, -o), (.017, o - .010), (o, o - .010), (o, o - .006), (.0135, o - .006), (.0095, -o + t), (-.0095, -o + t), (-.0135, o - .006), (-o, o - .006), (-o, o - .010), (-.017, o - .010)]
        m.prism(pr, -h / 2, h / 2, "metal", 1)
        for k in range(int(h * 20) - 2): m.lathe([(.0045, 0), (0, .0002)], "metal", (0, h / 2 - .05 - k * .05, -o - .0001), rx(-90), 6)
    m = part("shuttle_pad", (1.6, .08, 6)); L = 6 / 4
    for k in range(4): m.box((0, 0, -3 + L * (k + .5)), (1.6, .08, L - .006), "concrete", .010, 2)
    # wagon cushion: soft, buttoned, with a welt round the middle
    d = (.744, .1612, .3844); m = part("wagon_cushion", d); M.g += 1; nx, nz = 30, 18
    btn = [(x, z) for x in (-.186, 0, .186) for z in (-.09, .09)]
    def sp(i, j, sg):
        x, z = i / nx * 2 - 1, j / nz * 2 - 1
        ex = lambda a: math.copysign(1 - (1 - abs(a)) ** 1.7, a); x, z = ex(x), ex(z)
        px, pz = x * d[0] / 2, z * d[2] / 2; r = .05
        qx, qz = max(abs(px) - d[0] / 2 + r, 0), max(abs(pz) - d[2] / 2 + r, 0); l = math.hypot(qx, qz)
        if l > r: px = math.copysign(d[0] / 2 - r + qx / l * r, px); pz = math.copysign(d[2] / 2 - r + qz / l * r, pz)
        e = min(d[0] / 2 - abs(px), d[2] / 2 - abs(pz), r - l if qx and qz else 9); e = max(0, min(1, e / .075))
        h = d[1] / 2 * (.16 + .84 * math.sqrt(1 - (1 - e) ** 2))
        if sg > 0: h -= sum(.024 * math.exp(-((px - bx) ** 2 + (pz - bz) ** 2) / .0022) for bx, bz in btn)
        return V((px, sg * h, pz))
    for sg in (1, -1):
        for i in range(nx):
            for j in range(nz):
                q = [sp(i, j, sg), sp(i, j + 1, sg), sp(i + 1, j + 1, sg), sp(i + 1, j, sg)]
                if sg < 0: q.reverse()
                m.face(q, [(p.x / .5, p.z / .5) for p in q], "cushion")
    for j in range(2 * (nx + nz)):
        P = lambda k: (k, 0) if k <= nx else (nx, k - nx) if k <= nx + nz else (2 * nx + nz - k, nz) if k <= 2 * nx + nz else (0, 2 * (nx + nz) - k)
        a, b = P(j), P(j + 1); q = [sp(*a, -1), sp(*a, 1), sp(*b, 1), sp(*b, -1)]
        m.face(q, [(j * .07, p.y / .5) for p in q], "cushion")
    rim = [sp(*P(j), 1) * 1 for j in range(2 * (nx + nz))]; rim = [V((p.x * .996, 0, p.z * .996)) for p in rim]
    m.tube(rim + rim[:2], .007, "cushion", 6, False)
    for bx, bz in btn: m.lathe([(.011, 0), (.009, .005), (0, .006)], "cushion", (bx, d[1] / 2 - .023, bz), None, 8)


# ---------------------------------------------------------------- notice boards (read from -Z; the UI starts at z -0.0225)
def board(name, w, h, cy, px, ph, roofw):
    m = group(name); n = max(3, round(h / .2)); bh = h / n; top = ph
    for k in range(n): m.box((0, cy - h / 2 + (k + .5) * bh, .0), (w, bh, .04), "wood", .003, 1, None, 0, k + 2)
    for s in (-1, 1):
        a = V((s * px, 0, .03)); hh = ph + (.20 if name == "credits_board" else 0); lo = ph - hh
        m.box((s * px, (lo + ph - .02) / 2, .03), (.09, hh - .02, .09), "wood", .008, 1, None, 1, 3 + s)
        for yy in (cy - h * .32, cy + h * .32): m.bolt((s * px, yy, -.015), (0, 0, -1), .011)
        m.prism([(ph - .20, .075), (ph - .02, .075), (ph - .02, .15)], s * px - .02, s * px + .02, "wood", 0, .003, 1)
        m.prism([(ph - .14, -.015), (ph - .02, -.015), (ph - .02, -.10)], s * px - .02, s * px + .02, "wood", 0, .003, 1)
    e = .040
    for s in (-1, 1): m.box((0, cy + s * (h / 2 - .016), -.028), (w - .02, .028, .022), "wood", .004, 1, None, 0)
    # little gable roof of lapped boards
    for s in (-1, 1):
        R = rx(-s * 24)
        for k in range(2):
            c = V((0, top + .055 - k * .040 - .004 + k * .010, .03 + s * (.050 + k * .088)))
            m.box(c, (roofw, .016, .112), "wood", .003, 1, R, 0)
    m.box((0, top + .080, .03), (roofw + .01, .018, .07), "wood", .005, 1, None, 0)
    m.box((0, top - .003, .025), (2 * px, .118, .036), "wood", .004, 1, None, 0)


# ---------------------------------------------------------------- shed counter and tape shelf
def shed():
    m = group("kit_counter")
    for k in range(4): m.box((0, 0, -.25 + .125 * (k + .5)), (2.0, .03, .122), "wood", .004, 1, None, 0, k + 1)
    m.box((0, .012, .243), (2.0, .046, .018), "wood", .005, 1, None, 0, 6)
    for x in (-.94, .94):
        for z in (-.19, .19): m.box((x, -.4255, z), (.06, .82, .06), "wood", .006, 1, None, 1)
        m.box((x, -.055, 0), (.03, .08, .33), "wood", .004, 1, None, 2)
        m.box((x, -.66, 0), (.03, .06, .33), "wood", .004, 1, None, 2)
        for z in (-.19, .19): m.bolt((x + math.copysign(.03, x), -.055, z), (math.copysign(1, x), 0, 0), .008)
    for z in (-.19, .19): m.box((0, -.055, z), (1.83, .08, .025), "wood", .004, 1, None, 0)
    m.box((0, -.66, -.19), (1.83, .06, .025), "wood", .004, 1, None, 0)
    m = group("tape_shelf")
    m.box((0, 0, 0), (1.04, .025, .14), "wood", .004, 2, None, 0, 4)
    m.box((0, .018, -.062), (1.04, .019, .016), "wood", .004, 2, None, 0, 1)
    for x in (-.4, .4):
        c = [(-.11 + .085 * math.sin(t), .052 - .068 * (1 - math.cos(t))) for t in [i / 6 * math.pi / 2 for i in range(7)]]
        m.prism([(-.0125, .065), (-.11, .065)] + c + [(-.0125, -.022)], x - .014, x + .014, "wood", 0, .002, 1)
        m.box((x, -.075, .061), (.05, .13, .010), "wood", .003, 1, None, 1)


# ---------------------------------------------------------------- marshmallow bag: a filled pillow bag, 0.15 x 0.2 x 0.07
def mallow():
    def ring(y, k=0.0):          # y from the bottom of the bag, 0..0.2; returns half width and half depth
        t = y / .2; f = (max(0, 1 - abs(2 * t - 1) ** 3.2)) ** .5
        return .075 - .006 * f, .0015 + .0335 * f * (1 - .12 * t)
    N = 28
    def pt(y, i, grow=0.0):
        a = 2 * math.pi * i / N; w, d = ring(y); c, s = math.cos(a), math.sin(a)
        x = math.copysign(abs(c) ** .75, c) * (w + grow); z = math.copysign(abs(s) ** .8, s) * (d + grow)
        bump = .0022 * math.sin(x * 210 + y * 60) * math.sin(y * 230 + (1 if s > 0 else 2)) * min(1, d / .02)      # marshmallows pressing on the film
        crease = .0016 * math.sin(x * 420) * max(0, 1 - min(y, .2 - y) / .035) * min(1, d / .006)
        return V((x, y, z + math.copysign(bump + crease, s) * (abs(s) > .1)))
    def skin(m, ys, mat, grow, base):
        M.g += 1
        for a, b in zip(ys, ys[1:]):
            for i in range(N):
                q = [pt(a, i, grow), pt(b, i, grow), pt(b, i + 1, grow), pt(a, i + 1, grow)]
                m.face([p - V((0, base, 0)) for p in q], [(p.x, p.y) for p in q], mat)
    m = part("mallow_bag", (.15, .2, .07)); ys = [.2 * (1 - math.cos(math.pi * k / 18)) / 2 for k in range(19)]; skin(m, ys, "bag", 0, .1)
    m = part("mallow_band", (.152, .065, .072)); skin(m, [.0575 + .065 * k / 6 for k in range(7)], "band", .0022, .09)
    m = part("mallow_crimp", (.155, .012, .03))              # the pressed seam with a pinked edge
    n = 31
    for s in (1, -1):
        M.g += 1
        for k in range(n):
            x0, x1 = -.0775 + .155 * k / n, -.0775 + .155 * (k + 1) / n; z = lambda x: s * .0006 + .0012 * math.sin(x * 160)
            q = [(x0, -.012, z(x0)), (x0, .004, z(x0)), ((x0 + x1) / 2, .008, z(x0)), (x1, .004, z(x1)), (x1, -.012, z(x1))]
            if s > 0: q = q[::-1]
            m.face(q, [(p[0], p[1]) for p in q], "bag")
    for y in (-.009, -.005, -.001): m.box((0, y, 0), (.15, .0012, .0044), "bag", 0)


# ---------------------------------------------------------------- green-light post on the dock
def green():
    m = part("gl_post", (.1, 2.4, .1)); post(m, 2.4, .1, .03, row=4)
    m = part("gl_arm", (.55, .07, .07)); m.box((0, 0, 0), (.55, .07, .07), "wood", .007, 2, None, 0, 1)
    m = part("gl_brace", (.05, .5664, .05)); m.box((0, 0, 0), (.05, .5664, .05), "wood", .006, 1, None, 1, 6)
    m = part("gl_hook", (.012, .08, .012))                   # screw eye above, open hook below
    m.lathe([(0, .036), (.012, .036), (.012, .040), (0, .040)], "metal", (0, 0, 0), None, 10)
    m.tube([(0, .04, 0), (0, .012, 0)] + [(.012 * math.sin(t), -.014 + .026 * math.cos(t) * .8 + .004, 0) for t in [i / 10 * 4.6 for i in range(1, 11)]], .0028, "metal", 7)
    for n, d in (("gl_strap", (.36, .05, .27)), ("gl_strap_hi", (.12, .04, .12))):
        m = part(n, d); m.box((0, 0, 0), d, "metal", .010, 2)
        for s in (-1, 1):
            for z in ((-.07, .07) if d[0] > .2 else (0,)):
                m.bolt((s * d[0] / 2, 0, z), (s, 0, 0), .011, "metal", .007)
                m.bolt((z * 1.2, 0, s * d[2] / 2), (0, 0, s), .011, "metal", .007)


# ---------------------------------------------------------------- pier cabin hasp and staple (3-5 mm iron)
def hasp():
    d = (.185, .05, .004); m = part("hasp_strap", d); r = .025
    out = [(-.0925, -.02), (-.0925, .02), (-.088, .025)] + [(.0675 + r * math.sin(t), r * math.cos(t)) for t in [i / 8 * math.pi for i in range(9)]] + [(-.088, -.025)]
    m.prism(out, -.002, .002, "iron", 2, .0008)
    for x, y in ((-.075, .013), (-.075, -.013), (-.045, 0)): m.lathe([(.0055, 0), (.004, .0018), (0, .0022)], "iron", (x, y, .0019), rx(90), 8)
    m.lathe([(0, -.025), (.005, -.025), (.005, .025), (0, .025)], "iron", (-.024, 0, .001), None, 8)
    m = part("staple_bar", (.007, .054, .006)); m.tube([(0, -.0225, -.003), (0, -.0255, .000), (0, -.0225, .0015), (0, .0225, .0015), (0, .0255, .000), (0, .0225, -.003)], .0032, "iron", 8)
    m = part("staple_leg", (.007, .006, .03)); m.tube([(0, 0, -.015), (0, 0, .015)], .0032, "iron", 8)
    m.lathe([(.009, 0), (.009, .001), (.0032, .002)], "iron", (0, 0, -.015), rx(90), 10)


locker(); bin_(); toilet(); singles()
board("credits_board", 1.8, 1.33, 1.45, .92, 2.175, 2.0); board("volume_board", 1.1, .88, 1.3, .57, 1.8, 1.3); board("graphics_board", 1.1, .64, 1.3, .57, 1.68, 1.3)
shed(); mallow(); green(); hasp()

# ---------------------------------------------------------------- meshes
C = Matrix(((1, 0, 0), (0, 0, 1), (0, 1, 0)))          # Unity -> Blender (mirrors, so faces are turned over)
LIMIT = math.cos(math.radians(50)); lines = []; objs = []
def build(name, m, scale):
    mats = []; [mats.append(f[2]) for f in m.f if f[2] not in mats]; mats.sort(key=list(MAT).index)
    m.f.sort(key=lambda f: mats.index(f[2]))      # Unity numbers the submeshes by first use
    S = V(scale) if scale else V((1, 1, 1)); near = {}; fn = []
    for i, (p, uv, mt, g) in enumerate(m.f):
        n = V((0, 0, 0))
        for a, b in zip(p, p[1:] + p[:1]): n += a.cross(b)
        fn.append(n)
        for q in p: near.setdefault((g, round(q.x, 5), round(q.y, 5), round(q.z, 5)), []).append(i)
    vs, fs, ns, us, mi, idx = [], [], [], [], [], {}
    for i, (p, uv, mt, g) in enumerate(m.f):
        if fn[i].length < 1e-12: continue
        me = fn[i].normalized(); f = []
        for q, t in zip(p, uv):
            n = V((0, 0, 0))
            for j in near[(g, round(q.x, 5), round(q.y, 5), round(q.z, 5))]:
                if fn[j].length > 1e-12 and fn[j].normalized().dot(me) > LIMIT: n += fn[j]
            n = n.normalized() if n.length > 0 else me
            c = C @ V((q.x / S.x, q.y / S.y, q.z / S.z)); k = tuple(round(x, 6) for x in c)
            if k not in idx: idx[k] = len(vs); vs.append(c)
            f.append((idx[k], (C @ V((n.x * S.x, n.y * S.y, n.z * S.z))).normalized(), t))
        if len({a for a, b, c in f}) < 3: continue
        f.reverse()
        fs.append([a for a, b, c in f]); ns += [b for a, b, c in f]; us += [c for a, b, c in f]; mi.append(mats.index(mt))
    me = bpy.data.meshes.new(name); me.from_pydata(vs, [], fs)
    assert len(me.loops) == len(ns), name
    ul = me.uv_layers.new(name="UVMap")
    for i, t in enumerate(us): ul.data[i].uv = t
    for i, p in enumerate(me.polygons): p.material_index = mi[i]; p.use_smooth = True
    for a in mats: me.materials.append(bpy.data.materials.new(name + "__" + a))
    me.normals_split_custom_set(ns)
    o = bpy.data.objects.new(name, me); bpy.context.scene.collection.objects.link(o); objs.append(o)
    pts = [q for f in m.f for q in f[0]]
    b = ["%.3f..%.3f" % (min(q[i] for q in pts), max(q[i] for q in pts)) for i in range(3)]
    print("MESH %-16s %5d tris  %s  %s" % (name, sum(len(f) - 2 for f in fs), " ".join(b), ",".join(mats)))
    tris = [sum(len(f) - 2 for f, k in zip(fs, mi) if k == i) for i in range(len(mats))]
    lines.append(name + "|" + ",".join(PATH[a] for a in mats) + "|" + ",".join(map(str, tris)))
for n, m in groups.items(): build(n, m, None)
for n, (m, s) in parts.items(): build(n, m, s)
for o in objs: o.select_set(True)
bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, "camp_built.fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
                         mesh_smooth_type="OFF", add_leaf_bones=False, bake_anim=False, path_mode="STRIP", object_types={"MESH"}, bake_space_transform=True)
open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "camp_built.txt"), "w", newline="\n").write("\n".join(lines) + "\n")

if len(argv) > 1:
    exec(open(argv[1], encoding="utf8").read())
