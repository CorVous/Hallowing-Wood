# A see-through pillow bag of marshmallows for the cooking test world: film (front, back, two fin seals, a back seam)
# and the marshmallows inside. Writes mallow_bag.obj (two materials: film, mallow) and mallow_bag_film.png (RGBA print).
# Origin: bottom middle. 0.15 wide, 0.20 tall with the seals, 0.07 deep. Run: python make_mallow_bag.py <out dir>
import math, random, sys, os
from PIL import Image, ImageDraw, ImageFont, ImageFilter
out = sys.argv[1] if len(sys.argv) > 1 else "."
rnd = random.Random(7)
W, H0, H1, D = .15, .013, .187, .035          # width, body from H0 to H1, half depth
FILL = .135                                    # marshmallows reach about this high; the film is slack above

def env(v):                                    # 0..1 up the body: how far the film stands off the middle
    v = min(1, max(0, v)); a = min(1, v / .13) ** .55; b = min(1, (1 - v) / .30) ** .9
    slack = 1 if v < .66 else 1 - .45 * min(1, (v - .66) / .25)
    return a * b * slack
def base(x, y):
    u = (x / (W / 2)); v = (y - H0) / (H1 - H0)
    if abs(u) >= 1 or v <= 0 or v >= 1: return 0
    return D * (1 - abs(u) ** 2.6) ** .6 * env(v)

# ---- the marshmallows: rounded cylinders packed inside ----
R, HH = .0155, .029
mal = []
for i in range(30000):
    x = rnd.uniform(-W / 2 + .02, W / 2 - .02); y = rnd.uniform(H0 + .018, FILL); b = base(x, y) - .011
    if b < .001: continue
    z = rnd.uniform(-b, b)
    y -= .0  # settle: prefer low ones first
    if all((x - m[0]) ** 2 + (y - m[1]) ** 2 + (z - m[2]) ** 2 > .031 ** 2 for m in mal): mal.append((x, y, z))
mal.sort(key=lambda m: m[1])
V, VT, VN, F = [], [], [], {"film": [], "mallow": []}
def add(p, t, n): V.append(p); VT.append(t); VN.append(n); return len(V)
def rot(ax, ang, p):
    x, y, z = p; c, s = math.cos(ang), math.sin(ang); ux, uy, uz = ax; d = ux * x + uy * y + uz * z
    return (ux * d * (1 - c) + x * c + (uy * z - uz * y) * s, uy * d * (1 - c) + y * c + (uz * x - ux * z) * s, uz * d * (1 - c) + z * c + (ux * y - uy * x) * s)
SEG = 12; prof = [(0, -HH / 2, 0, -1), (R - .005, -HH / 2, 0, -1), (R - .0015, -HH / 2 + .0015, .7, -.7), (R, -HH / 2 + .005, 1, 0), (R, HH / 2 - .005, 1, 0), (R - .0015, HH / 2 - .0015, .7, .7), (R - .005, HH / 2, 0, 1), (0, HH / 2, 0, 1)]
for (cx, cy, cz) in mal:
    ax = (rnd.uniform(-1, 1), rnd.uniform(-.4, .4), rnd.uniform(-1, 1)); l = math.sqrt(sum(a * a for a in ax)); ax = tuple(a / l for a in ax); ang = rnd.uniform(0, 3.14)
    idx = []
    for (r, y, nr, ny) in prof:
        row = []
        for s in range(SEG):
            a = 2 * math.pi * s / SEG; p = rot(ax, ang, (r * math.cos(a), y, r * math.sin(a))); n = rot(ax, ang, (nr * math.cos(a), ny, nr * math.sin(a)))
            l = math.sqrt(sum(q * q for q in n)) or 1
            row.append(add((p[0] + cx, p[1] + cy, p[2] + cz), (.5, .5), tuple(q / l for q in n)))
        idx.append(row)
    for j in range(len(prof) - 1):
        for s in range(SEG):
            a, b, c, d = idx[j][s], idx[j][(s + 1) % SEG], idx[j + 1][(s + 1) % SEG], idx[j + 1][s]
            if j == 0: F["mallow"].append((a, c, d))
            elif j == len(prof) - 2: F["mallow"].append((a, b, d))
            else: F["mallow"].append((a, b, c, d))

# ---- the film: pushed out where a marshmallow presses on it, wrinkled where it is slack ----
def depth(x, y, side):
    b = base(x, y); z = b * .80
    for (cx, cy, cz) in mal:
        dx, dy = x - cx, y - cy; q = .0205 ** 2 - dx * dx - dy * dy * .8
        if q > 0: z = max(z, side * cz + math.sqrt(q) * .93 + .0012)
    z = min(z, b + .006) if b > 0 else 0
    v = (y - H0) / (H1 - H0); edge = max(0, min(1, min(v, 1 - v) / .10, (1 - abs(x) / (W / 2)) / .12))
    wr = .0011 * math.sin(x * 190 + 3 * math.sin(y * 70) + side) * max(0, 1 - min(v, 1 - v) / .22)        # pulled creases toward the seals
    wr += .0009 * math.sin(y * 260 + x * 60 + side * 2) * max(0, (v - .62) / .3) * (1 if v < .97 else 0)   # the slack top
    return max(.0006, z * min(1, edge * 1.6) ** .5 + wr * min(1, edge * 3))
NX, NY = 28, 40
def uvf(x, y, side): u = (x / W + .5); u = .02 + .46 * u if side > 0 else .98 - .46 * u; return (u, .02 + .96 * y / .20)
for side in (1, -1):
    g = []
    for j in range(NY + 1):
        y = H0 + (H1 - H0) * j / NY; row = []
        for i in range(NX + 1):
            x = -W / 2 + W * i / NX; x2 = x * (1 - .05 * env((y - H0) / (H1 - H0)))
            row.append([x2, y, side * depth(x, y, side) if 0 < i < NX and 0 < j < NY else 0.0])
        g.append(row)
    ids = [[None] * (NX + 1) for _ in range(NY + 1)]
    for j in range(NY + 1):
        for i in range(NX + 1):
            p = g[j][i]; a = g[j][max(0, i - 1)]; b = g[j][min(NX, i + 1)]; c = g[max(0, j - 1)][i]; d = g[min(NY, j + 1)][i]
            tx = (b[0] - a[0], b[1] - a[1], b[2] - a[2]); ty = (d[0] - c[0], d[1] - c[1], d[2] - c[2])
            n = (tx[1] * ty[2] - tx[2] * ty[1], tx[2] * ty[0] - tx[0] * ty[2], tx[0] * ty[1] - tx[1] * ty[0]); l = math.sqrt(sum(q * q for q in n)) or 1
            n = tuple(q / l for q in n) if side > 0 else tuple(-q / l for q in n)
            if n[2] * side < 0: n = tuple(-q for q in n)
            ids[j][i] = add(tuple(p), uvf(p[0], p[1], side), n)
    for j in range(NY):
        for i in range(NX):
            q = (ids[j][i], ids[j][i + 1], ids[j + 1][i + 1], ids[j + 1][i])
            F["film"].append(q if side > 0 else q[::-1])
# fin seals top and bottom: flat, ridged, a pinked outer edge; both faces
def fin(y0, y1, teeth=26):
    for side in (1, -1):
        rows = []
        for k in range(5):
            y = y0 + (y1 - y0) * k / 4; row = []
            for i in range(teeth * 2 + 1):
                x = -W / 2 + W * i / (teeth * 2); yy = y
                if k == 4: yy = y - (y1 - y0) * .22 * (i % 2)
                z = .0007 * (1 if k % 2 else -1) * (0 if k in (0,) else 1) + side * .0003
                row.append(add((x, yy, z), uvf(x, yy, side), (0, 0, side)))
            rows.append(row)
        for k in range(4):
            for i in range(teeth * 2):
                q = (rows[k][i], rows[k][i + 1], rows[k + 1][i + 1], rows[k + 1][i])
                up = (y1 > y0)
                F["film"].append(q if (side > 0) == up else q[::-1])
fin(H1, .20); fin(H0, 0.0)
# the back seam: a narrow lap folded flat down the middle of the back
rows = []
for j in range(NY + 1):
    y = H0 + (H1 - H0) * j / NY; z = -depth(0, y, -1) if 0 < j < NY else 0
    rows.append((add((-.001, y, z - .0006), uvf(-.001, y, -1), (0, 0, -1)), add((.011, y, -depth(.011, y, -1) - .0012 if 0 < j < NY else 0), uvf(.011, y, -1), (0, 0, -1))))
for j in range(NY): F["film"].append((rows[j][0], rows[j + 1][0], rows[j + 1][1], rows[j][1]))

with open(os.path.join(out, "mallow_bag.obj"), "w") as f:
    f.write("# marshmallow bag, see make_mallow_bag.py\n")
    for p in V: f.write("v %.5f %.5f %.5f\n" % p)
    for t in VT: f.write("vt %.4f %.4f\n" % t)
    for n in VN: f.write("vn %.4f %.4f %.4f\n" % n)
    for m in ("mallow", "film"):
        f.write("g %s\nusemtl %s\n" % (m, m))
        for q in F[m]: f.write("f " + " ".join("%d/%d/%d" % (i, i, i) for i in q) + "\n")
tris = sum(len(q) - 2 for m in F for q in F[m])
print("marshmallows", len(mal), "verts", len(V), "tris", tris)

# ---- the print: left half front, right half back. Alpha: clear film is thin, ink is nearly solid ----
S = 1024; img = Image.new("RGBA", (S, S), (236, 242, 248, 46)); d = ImageDraw.Draw(img)
def font(n, s): return ImageFont.truetype("C:/Windows/Fonts/" + n, s)
def Y(v): return int(S * (1 - (.02 + .96 * v)))      # v: 0 bottom of the bag, 1 top (image y runs down)
NAVY, CREAM, PINK, INK = (46, 70, 128, 245), (252, 246, 232, 245), (238, 120, 142, 245), (40, 44, 60, 235)
fx0, fx1 = int(S * .02), int(S * .48)
# front: a navy top with the name, a cream wave under it, clear window, a navy foot
d.rectangle([fx0, Y(1), fx1, Y(.60)], fill=NAVY)
pts = [(fx0, Y(.60))] + [(fx0 + (fx1 - fx0) * k / 40, Y(.60) + int(16 * math.sin(k / 40 * math.pi * 3)) + 14) for k in range(41)] + [(fx1, Y(.60))]
d.polygon(pts, fill=NAVY)
cx = (fx0 + fx1) // 2
def star(x, y, r, col):
    p = []
    for k in range(10): a = -math.pi / 2 + k * math.pi / 5; rr = r if k % 2 == 0 else r * .45; p.append((x + rr * math.cos(a), y + rr * math.sin(a)))
    d.polygon(p, fill=col)
star(cx, Y(.865), 34, (250, 208, 92, 250))
f1 = font("seguibl.ttf", 86); w = d.textlength("HOSHI'S", font=f1); d.text((cx - w / 2, Y(.83)), "HOSHI'S", font=f1, fill=CREAM)
f2 = font("ariblk.ttf", 42); w = d.textlength("MARSHMALLOWS", font=f2); d.text((cx - w / 2, Y(.705)), "MARSHMALLOWS", font=f2, fill=PINK)
f3 = font("bahnschrift.ttf", 24); t = "soft campfire puffs"; w = d.textlength(t, font=f3); d.text((cx - w / 2, Y(.655)), t, font=f3, fill=CREAM)
d.rectangle([fx0, Y(.115), fx1, Y(0)], fill=NAVY)
pts = [(fx0, Y(.115))] + [(fx0 + (fx1 - fx0) * k / 40, Y(.115) - int(10 * math.sin(k / 40 * math.pi * 4)) - 10) for k in range(41)] + [(fx1, Y(.115))]
d.polygon(pts, fill=NAVY)
t = "NET WT 10 OZ (283 g)"; w = d.textlength(t, font=f3); d.text((cx - w / 2, Y(.095)), t, font=f3, fill=CREAM)
d.ellipse([fx1 - 150, Y(.30) - 60, fx1 - 30, Y(.30) + 60], fill=PINK); f4 = font("ariblk.ttf", 26)
for k, t in enumerate(("GREAT", "FOR", "ROASTING")): w = d.textlength(t, font=f4 if k < 2 else font("ariblk.ttf", 19)); d.text((fx1 - 90 - w / 2, Y(.30) - 44 + 28 * k), t, font=f4 if k < 2 else font("ariblk.ttf", 19), fill=CREAM)
# back: a facts panel, an ingredients block, a barcode; the seam runs down the middle (u about .74)
bx0, bx1 = int(S * .52), int(S * .98)
d.rectangle([bx0, Y(1), bx1, Y(.90)], fill=NAVY); d.rectangle([bx0, Y(.08), bx1, Y(0)], fill=NAVY)
px0, px1 = bx0 + 28, bx0 + 215
d.rectangle([px0, Y(.84), px1, Y(.40)], fill=CREAM, outline=INK, width=3)
f5 = font("ariblk.ttf", 17); d.text((px0 + 8, Y(.835)), "Nutrition Facts", font=f5, fill=INK); d.line([px0 + 6, Y(.79), px1 - 6, Y(.79)], fill=INK, width=6)
f6 = font("bahnschrift.ttf", 15)
for k, (a, b) in enumerate((("Serving size", "4 pieces"), ("Calories", "100"), ("Total Fat", "0 g"), ("Sodium", "20 mg"), ("Total Carb.", "24 g"), ("  Sugars", "17 g"), ("Protein", "<1 g"))):
    yy = Y(.775) + k * 30; d.text((px0 + 8, yy), a, font=f6, fill=INK); w = d.textlength(b, font=f6); d.text((px1 - 8 - w, yy), b, font=f6, fill=INK); d.line([px0 + 6, yy + 24, px1 - 6, yy + 24], fill=INK, width=1)
tx = bx0 + 250
for k, t in enumerate(("INGREDIENTS: corn syrup,", "sugar, water, gelatin,", "vanilla, a little starch", "so they don't stick.", "", "Toast over embers, not", "flame. Blow it out if it", "catches. Share.")):
    d.text((tx, Y(.84) + k * 22), t, font=f6, fill=INK)
x = tx; rnd2 = random.Random(3); d.rectangle([tx - 8, Y(.36), tx + 170, Y(.20)], fill=CREAM)
while x < tx + 155: w = rnd2.choice((2, 2, 3, 5)); d.rectangle([x, Y(.35), x + w, Y(.235)], fill=INK); x += w + rnd2.choice((2, 3, 4))
d.text((tx + 20, Y(.232)), "0 12345 67890 5", font=f6, fill=INK)
t = "Packed for Hoshi's camp store"; w = d.textlength(t, font=f6); d.text(((bx0 + bx1) / 2 - w / 2, Y(.055)), t, font=f6, fill=CREAM)
# seals: frosted where the film is pressed together
for (a, b) in ((0, .013 / .2), (.187 / .2, 1)):
    for (x0, x1) in ((fx0, fx1), (bx0, bx1)):
        ov = Image.new("RGBA", (S, S), (0, 0, 0, 0)); ImageDraw.Draw(ov).rectangle([x0, Y(b), x1, Y(a)], fill=(46, 70, 128, 245)); img = Image.alpha_composite(img, ov)
img.save(os.path.join(out, "mallow_bag_film.png"))
print("texture written")
