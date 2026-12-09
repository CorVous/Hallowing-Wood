# Round 6 cooking textures (Cor's 12-02 VR test notes #17 #22 #24 #33), plain Python 3 + PIL + numpy:
#   python -I make_r10_textures.py <Unity Assets dir> <out Assets dir> <fonts dir> <paper.jpg>
# Writes under <out>/Cooking/Models/food/:
#   <food>/<food>_cut_albedo.png   1024 px 2x2 atlases for the new cut pieces (tomato wedges, potato rounds and cubes,
#                                  mushroom slices, chicken strips, bare corn cob and kernels, lettuce leaves, bread v2)
#   cooked/<name>_cooked.png       a cooked look for every food texture (rgb = done colour, a = where browning and char
#                                  start), read by Campsite/Cook Food (Assets/Cooking/Shaders/CookFood.shader)
#   pantry/pantry_albedo.png       2048 px label atlas, same 4x4 cells as before, redrawn (#17) + the cup noodles (#16)
# Everything is drawn here from noise and shapes (no AI, no photos) except the paper grain: ambientCG Paper001 (CC0),
# multiplied into the labels. Fonts: Kenney Future / Future Narrow / Rocket (CC0, Kenney Fonts).
# Quadrants as make_cut_food.Q: q 0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right; inside one, uv v runs up.
import sys, os, math
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ASSETS, OUT, FONTS, PAPER = sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4]
FOOD_IN = os.path.join(ASSETS, "Cooking", "Models", "food")
FOOD = os.path.join(OUT, "Cooking", "Models", "food")
KIRI = os.path.join(ASSETS, "Campsite", "Kiri")
S = 1024; H = S // 2

def save(img, rel):
    p = os.path.join(FOOD, rel); os.makedirs(os.path.dirname(p), exist_ok=True); img.save(p); print("TEX", p, img.size, img.mode)

# ---- noise ---------------------------------------------------------------------------------------------------------
def value_noise(n, cells, seed, m=None):
    m = m or n
    r = np.random.default_rng(seed)
    g = r.random((cells + 1, cells + 1)); g[-1, :] = g[0, :]; g[:, -1] = g[:, 0]
    def axis(k):
        x = np.linspace(0, cells, k, endpoint=False); i = x.astype(int); f = x - i; return i, f * f * (3 - 2 * f)
    iy, fy = axis(n); ix, fx = axis(m)
    a = g[iy][:, ix]; b = g[iy][:, ix + 1]; c = g[iy + 1][:, ix]; d = g[iy + 1][:, ix + 1]
    fx = fx[None, :]; fy = fy[:, None]
    return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy

def fbm(n, seed, octaves=5, base=4, m=None):
    t = 0; amp = 1.0; tot = 0
    for o in range(octaves):
        t = t + amp * value_noise(n, base * 2 ** o, seed + o, m); tot += amp; amp *= 0.5
    return t / tot

def mix(c0, c1, h):
    c0 = np.array(c0, float); c1 = np.array(c1, float); h = np.asarray(h, float)
    return c0 * (1 - h[..., None]) + c1 * h[..., None]

def img(a, mode=None):
    a = np.clip(a, 0, 255).astype(np.uint8)
    return Image.fromarray(a) if mode is None else Image.fromarray(a).convert(mode)
def arr(im): return np.asarray(im.convert("RGB")).astype(float)
def quad(atlas, im, q): atlas.paste(im.resize((H, H), Image.LANCZOS), ((q % 2) * H, (q // 2) * H))
def grid(n):
    y, x = np.mgrid[0:n, 0:n]; return x / (n - 1), 1 - y / (n - 1)   # u right, v up
def smooth(e0, e1, x): t = np.clip((x - e0) / (e1 - e0), 0, 1); return t * t * (3 - 2 * t)
def blur(a, r):
    b = np.asarray(img(a).filter(ImageFilter.GaussianBlur(r))).astype(float)
    return b

def scan_patch(path, size, seed=1):
    """a clean size x size patch of a scan albedo (no black background), mirrored into H x H"""
    im = np.asarray(Image.open(path).convert("RGB")).astype(float)
    lum = im.mean(-1); med = np.median(lum[lum > 30]); r = np.random.default_rng(seed); best = None; bs = 1e9
    for _ in range(3000):
        y = r.integers(0, im.shape[0] - size); x = r.integers(0, im.shape[1] - size)
        w = lum[y:y + size, x:x + size]
        if (w < 30).any(): continue
        s = abs(w.mean() - med) + w.std() * 0.3
        if s < bs: bs = s; best = (y, x)
    y, x = best; p = im[y:y + size, x:x + size]
    p2 = np.concatenate([p, p[:, ::-1]], 1); p4 = np.concatenate([p2, p2[::-1]], 0)
    return img(p4).resize((H, H), Image.LANCZOS)

def seeds(d, centres, size, fill=(236, 214, 152), edge=(196, 158, 92)):
    for cx, cy, ang in centres:
        w, h = size * 0.62, size
        pts = [(cx + math.cos(ang) * h * math.cos(t) - math.sin(ang) * w * math.sin(t), cy + math.sin(ang) * h * math.cos(t) + math.cos(ang) * w * math.sin(t)) for t in np.linspace(0, 2 * math.pi, 14)]
        d.polygon(pts, fill=fill, outline=edge)

R = np.random.default_rng(10)

# =================================================================================================== cut atlases (#33 #24)
def tomato_cut():
    a = Image.new("RGB", (S, S))
    u, v = grid(H)
    # q0 skin: deep glossy red, faint mottling and lighter flecks, a little darker at the shoulders
    h = fbm(H, 31, 5, 3); sk = mix((168, 20, 12), (214, 44, 24), h)
    fl = (R.random((H, H)) > 0.996)[..., None] * np.array((40, 40, 30.)); sk = sk + blur(fl, 1.2)
    quad(a, img(sk), 0)
    # q1 wedge face, a lengthwise cut through the fruit: u = distance from the core (0) to the skin (1), v = bottom..top.
    # core (columella) pale, two locules of glossy gel with seeds in rows, the outer wall firm red, skin edge
    g = fbm(H, 33, 4, 6)
    wall = mix((196, 30, 18), (222, 58, 34), g); gel = mix((230, 96, 56), (244, 136, 84), g); core = mix((236, 150, 118), (246, 178, 146), g)
    face = wall.copy()
    loc = np.zeros((H, H))
    for vc in (0.31, 0.69):   # two locules stacked along the cut
        e = ((u - 0.52) / 0.26) ** 2 + ((v - vc) / 0.2) ** 2
        loc = np.maximum(loc, smooth(1.0, 0.75, e))
    face = face * (1 - loc[..., None]) + gel * loc[..., None]
    cm = smooth(0.2, 0.12, u + 0.04 * np.sin(v * 9)) * smooth(0.02, 0.1, v) * smooth(0.98, 0.9, v)
    face = face * (1 - cm[..., None]) + core * cm[..., None]
    face *= (1 - 0.35 * smooth(0.9, 1.0, u))[..., None]          # skin edge
    face[u > 0.975] = (150, 16, 10)
    im = img(face); d = ImageDraw.Draw(im)
    pts = []
    for vc in (0.31, 0.69):
        for k in range(9):
            t = k / 8; vv = vc - 0.15 + 0.3 * t; uu = 0.3 + R.uniform(-0.03, 0.03) + 0.05 * math.sin(t * 3)
            pts.append((uu * H, (1 - vv) * H, R.uniform(-0.4, 0.4) + 1.2))
    seeds(d, pts, H * 0.022)
    im = im.filter(ImageFilter.GaussianBlur(0.6))
    quad(a, im, 1)
    # q2 dice faces: wall red with gel streaks and seeds
    g2 = fbm(H, 41, 4, 5); fl2 = mix((200, 34, 20), (238, 112, 66), np.clip((g2 - 0.45) / 0.2, 0, 1) * 0.75 + g2 * 0.25)
    im2 = img(fl2); d2 = ImageDraw.Draw(im2)
    seeds(d2, [(R.uniform(0, H), R.uniform(0, H), R.uniform(0, 6)) for _ in range(45)], H * 0.02)
    quad(a, im2.filter(ImageFilter.GaussianBlur(0.6)), 2)
    # q3 stem scar / calyx green
    c = fbm(H, 51, 4, 6); quad(a, img(mix((54, 92, 34), (96, 140, 56), c)), 3)
    save(a, "tomato/tomato_cut_albedo.png")

def potato_cut():
    a = Image.new("RGB", (S, S))
    quad(a, scan_patch(os.path.join(KIRI, "A110_Potato_mid_albedo.jpg"), 110), 0)
    u, v = grid(H)
    # q1 round slice face: waxy cream flesh, the vascular ring 4 mm in, a moist darker centre, the skin rim
    g = fbm(H, 3, 5, 6); sp = blur((R.random((H, H)) > 0.992) * 30.0, 1.0)
    flesh = mix((228, 206, 150), (246, 232, 186), g * 0.8) - sp[..., None] * 0.3
    r = np.hypot(u - 0.5, v - 0.5) * 2
    ring = np.exp(-((r - 0.8) / 0.03) ** 2) * 0.12
    pith = np.exp(-(r / 0.45) ** 2) * 0.05
    face = flesh * (1 - ring - pith)[..., None]
    skin = arr(scan_patch(os.path.join(KIRI, "A110_Potato_mid_albedo.jpg"), 60, 3))
    rim = smooth(0.93, 0.97, r)[..., None]
    face = face * (1 - rim) + skin * rim
    quad(a, img(face), 1)
    # q2 cube faces: plain flesh with starch sheen streaks
    st = fbm(H, 7, 4, 3, H) * 0.5 + value_noise(H, 40, 8) * 0.5
    quad(a, img(mix((226, 204, 150), (248, 236, 192), st)), 2)
    quad(a, img(flesh), 3)
    save(a, "potato/potato_cut_albedo.png")

def mushroom_cut():
    a = Image.new("RGB", (S, S))
    quad(a, scan_patch(os.path.join(KIRI, "A79_Mushroom_mid_albedo.jpg"), 90), 0)
    u, v = grid(H)
    x = u * 2 - 1; y = v * 1.3   # the cross-section frame of make_cut_food.mush_outline
    g = fbm(H, 61, 4, 6)
    flesh = mix((226, 214, 192), (242, 234, 216), g)
    # stem fibres (vertical streaks) inside |x| < 0.34, y < 0.63
    fib = value_noise(H, 60, 62, H)[:, :] * 0.6 + fbm(H, 63, 3, 4) * 0.4
    stem = (np.abs(x) < 0.33) & (y < 0.64)
    f2 = flesh * (0.93 + 0.08 * np.repeat(value_noise(1, 80, 64, H), H, 0)[..., None])
    flesh = np.where(stem[..., None], f2, flesh)
    # gills: a dark band under the cap outside the stem, fine lamellae
    capb = 0.55 + 0.75 * np.sqrt(np.clip(1 - x * x, 0, 1))
    gill = (y > 0.5) & (y < 0.6 + 0.03 * (1 - np.abs(x))) & (np.abs(x) > 0.3)
    lam = 0.5 + 0.5 * np.sin(x * 140)
    gc = mix((120, 92, 70), (168, 136, 108), lam)
    face = np.where(gill[..., None], gc, flesh)
    # cap skin: a thin brown line along the top curve, a soft darker flesh under it
    dtop = capb - y
    skinl = smooth(0.06, 0.0, dtop) * (dtop > -0.02)
    face = face * (1 - 0.18 * smooth(0.25, 0.0, dtop) * (dtop > 0))[..., None]
    face = face * (1 - skinl[..., None]) + np.array((150, 110, 78.)) * skinl[..., None]
    quad(a, img(face).filter(ImageFilter.GaussianBlur(0.8)), 1)
    quad(a, img(mix((224, 212, 190), (240, 232, 214), fbm(H, 65, 4, 8))), 2)
    quad(a, img(mix((120, 92, 70), (170, 138, 110), 0.5 + 0.5 * np.sin(u * 220))), 3)
    save(a, "mushroom/mushroom_cut_albedo.png")

def chicken_cut():
    a = Image.new("RGB", (S, S))
    u, v = grid(H)
    # q0 outer surface: smooth pale flesh with a faint membrane sheen and fat streaks
    g = fbm(H, 71, 5, 4); fat = smooth(0.62, 0.7, fbm(H, 72, 4, 3)) * 0.4
    quad(a, img(mix((236, 206, 196), (250, 226, 214), g) * (1 - fat[..., None] * 0.1) + fat[..., None] * 20), 0)
    # q1 cut faces: muscle fibres running along u
    fibres = value_noise(H, 90, 73, H) * 0.55 + fbm(H, 74, 3, 3) * 0.45
    fibres = np.repeat(fibres[:, :1], H, 1) * 0.6 + fibres * 0.4
    quad(a, img(mix((222, 182, 170), (246, 214, 200), fibres)), 1)
    quad(a, img(mix((228, 190, 178), (248, 220, 206), fbm(H, 75, 4, 6))), 2)
    quad(a, img(mix((236, 206, 196), (250, 226, 214), g)), 3)
    save(a, "chicken/chicken_cut_albedo.png")

def corn_cut():
    a = Image.new("RGB", (S, S))
    u, v = grid(H)
    # q0 bare cob: pale straw with the empty kernel sockets in rows (16 round, 28 along)
    cu = (u * 16) % 1; cv = (v * 28 + 0.5 * (np.floor(u * 16) % 2)) % 1
    sock = smooth(0.42, 0.3, np.hypot((cu - 0.5) * 1.1, (cv - 0.5))) * 0.5
    stub = smooth(0.22, 0.12, np.hypot((cu - 0.5) * 1.1, (cv - 0.5)))
    base = mix((214, 186, 128), (236, 214, 160), fbm(H, 81, 4, 5))
    cob = base * (1 - sock[..., None] * 0.35) + np.array((246, 214, 110.)) * stub[..., None] * 0.6
    quad(a, img(cob), 0)
    # q1 kernel: golden, a pale crown, a darker tip
    k = mix((236, 178, 40), (250, 214, 92), smooth(0.0, 1.0, v) * 0.7 + fbm(H, 82, 3, 4) * 0.3)
    k = k * (1 - 0.25 * smooth(0.25, 0.0, v))[..., None]
    quad(a, img(k), 1)
    # q2 cob end: pith rings
    r = np.hypot(u - 0.5, v - 0.5) * 2
    quad(a, img(mix((232, 222, 186), (196, 170, 118), smooth(0.4, 0.9, r)) * (0.94 + 0.06 * np.sin(r * 40))[..., None]), 2)
    quad(a, img(k), 3)
    save(a, "corn/corn_cut_albedo.png")

def lettuce_cut():
    a = Image.new("RGB", (S, S))
    # left half (u 0..0.5): one leaf, its pale midrib up the middle (u 0.25), veins out to frilly darker edges;
    # right half: shred ribbons (stripes of rib and leaf)
    n = S; y, x = np.mgrid[0:n, 0:n // 2]; uu = x / (n // 2 - 1); vv = 1 - y / (n - 1)
    g = fbm(n, 91, 5, 5)[:, :n // 2]
    leaf = mix((86, 150, 50), (150, 196, 86), g)
    edge = smooth(0.25, 0.5, np.abs(uu - 0.5))
    leaf = leaf * (1 - 0.3 * edge[..., None])
    rib = smooth(0.05, 0.015, np.abs(uu - 0.5)) * smooth(1.0, 0.75, vv)
    veins = np.zeros_like(uu)
    for k in range(12):
        vv0 = 0.06 + k * 0.08
        dist = np.abs((vv - vv0) - 0.6 * np.abs(uu - 0.5))
        veins = np.maximum(veins, smooth(0.012, 0.0, dist) * smooth(0.48, 0.1, np.abs(uu - 0.5)))
    leaf = leaf * (1 - 0.6 * rib[..., None]) + np.array((224, 236, 186.)) * (0.6 * rib)[..., None]
    leaf = leaf * (1 - 0.35 * veins[..., None]) + np.array((190, 218, 140.)) * (0.35 * veins)[..., None]
    left = img(leaf)
    st = 0.5 + 0.5 * np.sin(np.linspace(0, 14 * math.pi, n // 2))[None, :]
    right = img(mix((96, 160, 58), (210, 230, 170), smooth(0.7, 0.95, st) * np.ones((n, 1))) * (0.9 + 0.1 * fbm(n, 92, 3, 6)[:, :n // 2, None]))
    a.paste(left, (0, 0)); a.paste(right, (n // 2, 0))
    save(a, "lettuce/lettuce_cut_albedo.png")

def bread_v2():
    """#24: q0 crust (golden brown, darker ridges, a little flour), q1 crumb face (open crumb: pores of every size with
    lit rims, the crumb a touch darker near the crust), q2 the crust band seen on the face (dark outside, lighter in),
    q3 crumb without the edge darkening (cut edges, halves)"""
    a = Image.new("RGB", (S, S))
    u, v = grid(H)
    g = fbm(H, 101, 5, 4)
    crust = mix((150, 86, 38), (196, 128, 64), g)
    ridge = smooth(0.55, 0.7, fbm(H, 102, 4, 3)); crust = crust * (1 - 0.2 * ridge[..., None])
    flour = blur((R.random((H, H)) > 0.985) * 120.0, 1.5); crust = crust + flour[..., None] * 0.35
    quad(a, img(crust), 0)
    def crumb(edge_dark):
        base = mix((232, 212, 170), (246, 232, 200), fbm(H, 103, 5, 8))
        im = img(base); d = ImageDraw.Draw(im, "RGBA"); rr = np.random.default_rng(104)
        for _ in range(7000):
            cx, cy = rr.uniform(0, H, 2); s = rr.uniform(0.8, 2.8) * (1 + 2.5 * (rr.random() > 0.97))
            e = rr.uniform(0.5, 1.0); ang = rr.uniform(0, math.pi)
            w, h = s, s * e
            pts = [(cx + math.cos(ang) * w * math.cos(t) - math.sin(ang) * h * math.sin(t), cy + math.sin(ang) * w * math.cos(t) + math.cos(ang) * h * math.sin(t)) for t in np.linspace(0, 2 * math.pi, 10)]
            d.polygon(pts, fill=(176, 150, 108, 150))
            d.line(pts[5:9], fill=(252, 244, 222, 160), width=1)    # lit lower rim of the pore
        b = arr(im.filter(ImageFilter.GaussianBlur(0.7)))
        if edge_dark:
            ed = smooth(0.38, 0.5, np.maximum(np.abs(u - 0.5), np.abs(v - 0.5)))
            b = b * (1 - 0.12 * ed[..., None])
        return img(b)
    quad(a, crumb(True), 1)
    band = mix((112, 60, 24), (206, 150, 90), smooth(0.0, 1.0, v)) * (0.92 + 0.08 * fbm(H, 105, 4, 6)[..., None])
    quad(a, img(band), 2)
    quad(a, crumb(False), 3)
    save(a, "bread/bread_cut_albedo.png")

# =================================================================================================== cooked looks (#22)
def mask_noise(n, seed, scale=12, edge=None):
    m = smooth(0.3, 0.8, fbm(n, seed, 5, scale))
    if edge is not None: m = np.clip(m * 0.7 + edge * 0.6, 0, 1)
    return m

def cooked(src, rel, fn, size=1024, seed=1):
    """rgb: fn(raw rgb 0..255, mask, luminance) -> done colour; a: browning mask"""
    im = Image.open(src).convert("RGB").resize((size, size), Image.LANCZOS)
    raw = arr(im); lum = raw.mean(-1, keepdims=True) / 255
    m = mask_noise(size, seed)
    out = np.clip(fn(raw, m[..., None], lum), 0, 255)
    rgba = np.concatenate([out, (m * 255)[..., None]], -1)
    save(img(rgba, "RGBA"), "cooked/" + rel + "_cooked.png")

def golden(raw, m, lum, tint, brown, k=0.55):
    """the raw texture's detail, re-tinted to a done colour, browned in the mask"""
    t = np.array(tint, float); b = np.array(brown, float)
    base = (0.45 + 0.75 * lum) * t
    return base * (1 - k * m) + (0.5 + 0.6 * lum) * b * (k * m)

def all_cooked():
    K = lambda s: os.path.join(KIRI, s)
    F = lambda s: os.path.join(FOOD, s) if os.path.exists(os.path.join(FOOD, s)) else os.path.join(FOOD_IN, s)
    # potato: golden fried, crisp brown patches
    for scan in ("A110_Potato_mid", "A144_Potato_mid"):
        cooked(K(scan + "_albedo.jpg"), "kiri_" + scan, lambda r, m, l: r * (1 - 0.5 * m) * np.array((0.86, 0.72, 0.52)) + golden(r, m, l, (150, 96, 50), (96, 52, 22)) * 0.5 * m, seed=2)
    cooked(F("potato/potato_cut_albedo.png"), "potato_cut", lambda r, m, l: golden(r, m, l, (244, 200, 112), (176, 104, 40), 0.65), seed=3)
    # tomato: blistered, softer and darker, the skin split and dark in spots
    tom = lambda r, m, l: r * np.array((0.82, 0.62, 0.52)) * (1 - 0.3 * smooth(0.75, 0.9, m)) + 4
    cooked(F("tomato/tomato_albedo.png"), "tomato", tom, 512, 4)
    cooked(F("tomato/tomato_cut_albedo.png"), "tomato_cut", lambda r, m, l: r * np.array((0.8, 0.58, 0.46)) * (1 - 0.3 * m) + 6, seed=5)
    # mushroom: darker, browner, glossy
    mush = lambda r, m, l: r * np.array((0.62, 0.48, 0.36)) * (1 - 0.25 * m)
    cooked(K("A79_Mushroom_mid_albedo.jpg"), "kiri_A79_Mushroom_mid", mush, seed=6)
    cooked(F("mushroom/mushroom_cut_albedo.png"), "mushroom_cut", lambda r, m, l: golden(r, m, l, (172, 128, 86), (96, 62, 34), 0.6), seed=7)
    # lettuce / cabbage: wilted olive, darker
    wilt = lambda r, m, l: (r * np.array((0.72, 0.76, 0.42)) + np.array((18., 10, 0))) * (1 - 0.2 * m)
    cooked(K("A96_Cabbage_mid_albedo.jpg"), "kiri_A96_Cabbage_mid", wilt, seed=8)
    cooked(F("lettuce/lettuce_cut_albedo.png"), "lettuce_cut", wilt, seed=9)
    # chicken: opaque white-tan, golden seared patches
    ch = lambda r, m, l: golden(r, m, l, (236, 214, 178), (186, 120, 58), 0.7)
    cooked(F("chicken/chicken_albedo.png"), "chicken", ch, 512, 10)
    cooked(F("chicken/chicken_cut_albedo.png"), "chicken_cut", lambda r, m, l: golden(r, m, l, (240, 222, 190), (190, 126, 64), 0.45), seed=11)
    # corn: deeper gold, toasted kernels
    cooked(F("corn/corn_albedo.png"), "corn", lambda r, m, l: r * np.array((1.0, 0.86, 0.62)) * (1 - 0.12 * m), 512, 12)
    cooked(F("corn/corn_cut_albedo.png"), "corn_cut", lambda r, m, l: r * np.array((1.0, 0.84, 0.58)) * (1 - 0.12 * m), seed=13)
    # patty: grey-brown inside colour, a dark seared crust
    cooked(os.path.join(ASSETS, "Cooking", "Models", "beef", "mince_detail.jpg"), "mince", lambda r, m, l: golden(r, m, l, (138, 98, 72), (66, 38, 22), 0.7), seed=14)
    # bread: toasted, the crumb golden in patches, the crust deeper
    cooked(F("bread/bread_cut_albedo.png"), "bread_cut", lambda r, m, l: r * np.array((0.92, 0.76, 0.52)) * (1 - 0.3 * m), seed=15)
    # egg: whites set opaque, yolk paler, lacy brown edges (the mask)
    def egg(r, m, l):
        o = np.maximum(r, 200) * np.array((1.0, 0.99, 0.95))
        yolk = (r[..., 0:1] > 180) & (r[..., 2:3] < 120)
        o = np.where(yolk, r * np.array((1.0, 0.92, 0.8)) + 10, o)
        return o
    cooked(F("egg/egg_albedo.png"), "egg", egg, 512, 16)

# =================================================================================================== pantry labels (#16 #17)
def pantry():
    N = 2048; C = N // 4
    paper = Image.open(PAPER).convert("L").resize((C, C), Image.LANCZOS)
    pa = np.asarray(paper).astype(float); pa = pa / pa.mean()
    old = Image.open(os.path.join(FOOD_IN, "pantry", "pantry_albedo.png")).convert("RGB").resize((N, N), Image.LANCZOS)
    A = old.copy(); d = ImageDraw.Draw(A)
    fut = os.path.join(FONTS, "Kenney Future.ttf"); nar = os.path.join(FONTS, "Kenney Future Narrow.ttf"); rock = os.path.join(FONTS, "Kenney Rocket.ttf")
    def font(p, sz): return ImageFont.truetype(p, sz)
    def box(cx, cy): return (cx * C, cy * C, cx * C + C, cy * C + C)
    def text(dr, cx, cy, s, f, fill, x=0.5, y=0.5, anchor="mm"):
        dr.text((cx * C + C * x, cy * C + C * y), s, font=f, fill=fill, anchor=anchor)
    def fine_print(dr, cx, cy, x0, x1, y0, y1, col, rows=5):
        rr = np.random.default_rng(cx * 7 + cy)
        for k in range(rows):
            yy = cy * C + C * (y0 + (y1 - y0) * k / max(1, rows - 1)); xx = cx * C + C * x0
            while xx < cx * C + C * x1:
                w = rr.uniform(6, 26); dr.rectangle([xx, yy, min(xx + w, cx * C + C * x1), yy + 3], fill=col); xx += w + rr.uniform(4, 8)
    def barcode(dr, cx, cy, x, y, w, h):
        rr = np.random.default_rng(cx + 10 * cy); xx = cx * C + C * x
        dr.rectangle([xx - 6, cy * C + C * y - 6, xx + C * w + 6, cy * C + C * (y + h) + 14], fill=(250, 250, 246))
        while xx < cx * C + C * (x + w):
            bw = rr.choice([2, 2, 3, 5]); dr.rectangle([xx, cy * C + C * y, xx + bw - 1, cy * C + C * (y + h)], fill=(20, 20, 20)); xx += bw + rr.choice([2, 3, 4])
    def gradient(cx, cy, top, bottom, gloss=True):
        y = np.linspace(0, 1, C)[:, None, None]; g = np.array(top, float) * (1 - y) + np.array(bottom, float) * y
        g = np.repeat(g, C, 1)
        if gloss:   # a soft vertical highlight a quarter of the way round (the label wraps the front half)
            x = np.linspace(0, 1, C)[None, :, None]; g = g + 38 * np.exp(-((x - 0.3) / 0.06) ** 2)
        A.paste(img(g), (cx * C, cy * C))
    def papered(cx, cy, k=0.7):
        b = box(cx, cy); p = arr(A.crop(b)) * (1 - k + k * pa[..., None]); A.paste(img(p), b[:2])
    def chili(dr, x, y, s, rot=-0.5):
        """a red chili pepper with a green stem, centre (x, y) px, length s"""
        pts = []
        for t in np.linspace(0, 1, 24):
            w = s * 0.13 * math.sin(math.pi * min(1, t * 1.25)) ** 0.8
            px = -s / 2 + t * s; py = s * 0.18 * math.sin(t * math.pi * 0.9)
            pts.append((px, py - w))
        for t in np.linspace(1, 0, 24):
            w = s * 0.13 * math.sin(math.pi * min(1, t * 1.25)) ** 0.8
            px = -s / 2 + t * s; py = s * 0.18 * math.sin(t * math.pi * 0.9)
            pts.append((px, py + w))
        c, sn = math.cos(rot), math.sin(rot)
        P = [(x + px * c - py * sn, y + px * sn + py * c) for px, py in pts]
        dr.polygon(P, fill=(204, 28, 20), outline=(120, 10, 8))
        hx, hy = x + (s * 0.1) * c - (-s * 0.05) * sn, y + (s * 0.1) * sn + (-s * 0.05) * c
        dr.line([(x - s * 0.15 * c, y - s * 0.15 * sn - s * 0.04), (x + s * 0.25 * c, y + s * 0.25 * sn - s * 0.06)], fill=(255, 140, 120), width=max(2, int(s * 0.03)))
        sx, sy = P[0]; dr.line([(sx, sy), (sx - s * 0.12, sy - s * 0.1)], fill=(52, 120, 40), width=max(3, int(s * 0.06)))
    # -- (0,0) hot chili sauce: red squeeze bottle, cream label with a chili, flames of orange
    gradient(0, 0, (196, 26, 16), (150, 14, 10))
    dr = ImageDraw.Draw(A)
    x0, y0, x1, y1 = 0, int(C * 0.22), C, int(C * 0.78)
    dr.rectangle([x0, y0, x1, y1], fill=(246, 238, 220))
    dr.rectangle([x0, y0, x1, y0 + 10], fill=(40, 120, 52)); dr.rectangle([x0, y1 - 10, x1, y1], fill=(40, 120, 52))
    chili(dr, C * 0.2, C * 0.52, C * 0.26)
    text(dr, 0, 0, "HOT CHILI", font(fut, 40), (40, 110, 48), 0.67, 0.38)
    text(dr, 0, 0, "SAUCE", font(rock, 58), (200, 26, 18), 0.67, 0.52)
    text(dr, 0, 0, "garlic and red pepper", font(nar, 22), (90, 70, 60), 0.67, 0.63)
    fine_print(dr, 0, 0, 0.5, 0.96, 0.68, 0.74, (120, 100, 90), 3)
    papered(0, 0, 0.5)
    # -- (1,0) chili cap: green plastic, a white nozzle band
    gradient(1, 0, (52, 140, 64), (30, 96, 40))
    # -- (2,0) smoky bbq: dark brown glass, kraft label, smoke curls, flames
    gradient(2, 0, (70, 30, 16), (40, 16, 8))
    x0, y0, x1, y1 = 2 * C, int(C * 0.2), 3 * C, int(C * 0.8)
    dr.rectangle([x0, y0, x1, y1], fill=(226, 196, 146))
    dr.rectangle([x0, y0, x1, y0 + 34], fill=(120, 30, 20)); dr.rectangle([x0, y1 - 34, x1, y1], fill=(120, 30, 20))
    for k in range(5):   # flames
        fx = x0 + C * (0.12 + 0.19 * k); fy = y1 - 40
        dr.polygon([(fx - 26, fy), (fx, fy - 70 - 20 * (k % 2)), (fx + 26, fy)], fill=(232, 120, 30))
        dr.polygon([(fx - 13, fy), (fx, fy - 38), (fx + 13, fy)], fill=(250, 200, 70))
    text(dr, 2, 0, "HONEY", font(fut, 44), (110, 40, 22), 0.5, 0.34)
    text(dr, 2, 0, "BBQ", font(rock, 96), (60, 24, 14), 0.5, 0.48)
    text(dr, 2, 0, "sweet barbecue sauce", font(nar, 22), (90, 50, 30), 0.5, 0.6)
    papered(2, 0, 0.6)
    gradient(3, 0, (28, 26, 26), (12, 12, 12))
    # -- (0,1) mayonnaise: white jar, blue band label, an egg drawing
    gradient(0, 1, (248, 246, 236), (232, 230, 216))
    y0, y1 = int(C * 1.2), int(C * 1.8)
    dr.rectangle([0, y0, C, y1], fill=(250, 248, 240))
    dr.rectangle([0, y0 + int(C * 0.16), C, y0 + int(C * 0.34)], fill=(36, 74, 160))
    text(dr, 0, 1, "MAYONNAISE", font(fut, 50), (250, 250, 250), 0.5, 0.45)
    ex, ey = C * 0.24, C * 1.68; dr.ellipse([ex - 42, ey - 54, ex + 42, ey + 50], fill=(246, 238, 218), outline=(196, 180, 150), width=3)
    dr.ellipse([ex + 50, ey - 30, ex + 120, ey + 40], fill=(250, 250, 250), outline=(200, 200, 200), width=3); dr.ellipse([ex + 70, ey - 12, ex + 102, ey + 20], fill=(250, 196, 40))
    text(dr, 0, 1, "made with real egg", font(nar, 28), (36, 74, 160), 0.66, 0.66)
    fine_print(dr, 0, 1, 0.5, 0.95, 0.72, 0.78, (120, 130, 160), 3)
    barcode(dr, 0, 1, 0.06, 0.82, 0.22, 0.05)
    papered(0, 1, 0.45)
    gradient(1, 1, (44, 84, 176), (28, 56, 130))
    # -- (2,1) cup noodles side wrap (#16): white paper cup, a red band, a bowl of noodles, generic name
    A.paste(img(np.full((C, C, 3), 246.0)), (2 * C, C))
    dr.rectangle([2 * C, C + int(C * 0.1), 3 * C, C + int(C * 0.36)], fill=(206, 28, 24))
    dr.rectangle([2 * C, C + int(C * 0.86), 3 * C, C + int(C * 0.94)], fill=(206, 28, 24))
    text(dr, 2, 1, "INSTANT", font(fut, 34), (255, 236, 200), 0.5, 0.17)
    text(dr, 2, 1, "NOODLES", font(rock, 50), (255, 255, 255), 0.5, 0.28)
    bx, by = 2 * C + C * 0.5, C + C * 0.6
    dr.pieslice([bx - 110, by - 70, bx + 110, by + 90], 0, 180, fill=(236, 120, 40), outline=(160, 70, 20), width=3)
    for k in range(7):   # noodle waves over the bowl
        yy = by - 6 - k * 7
        dr.line([(bx - 100 + 6 * math.sin(t) + t * 30, yy + 10 * math.sin(t * 2.2 + k)) for t in np.linspace(0, 6.6, 30)], fill=(250, 214, 120), width=4)
    dr.ellipse([bx + 40, by - 40, bx + 66, by - 14], fill=(110, 170, 70)); dr.ellipse([bx - 70, by - 36, bx - 40, by - 10], fill=(220, 90, 60))
    text(dr, 2, 1, "beef flavour", font(nar, 30), (160, 30, 24), 0.5, 0.8)
    papered(2, 1, 0.5)
    # -- (3,1) cup noodles lid: foil-white paper with the same red, a pull tab
    A.paste(img(np.full((C, C, 3), 236.0)), (3 * C, C))
    cx_, cy_ = 3 * C + C / 2, C + C / 2
    dr.ellipse([cx_ - C * 0.47, cy_ - C * 0.47, cx_ + C * 0.47, cy_ + C * 0.47], fill=(244, 244, 240), outline=(200, 200, 196), width=4)
    dr.ellipse([cx_ - C * 0.33, cy_ - C * 0.33, cx_ + C * 0.33, cy_ + C * 0.33], fill=(206, 28, 24))
    text(dr, 3, 1, "NOODLES", font(rock, 40), (255, 255, 255), 0.5, 0.5)
    text(dr, 3, 1, "peel here", font(nar, 26), (120, 120, 120), 0.5, 0.9)
    papered(3, 1, 0.4)
    # -- (2,2) egg carton pulp, (3,2) foam tray: keep the old fibres, add grain
    papered(2, 2, 0.35); papered(3, 2, 0.15)
    # -- bottoms
    gradient(0, 3, (170, 20, 14), (150, 14, 10), False); gradient(1, 3, (52, 22, 12), (40, 16, 8), False); gradient(3, 3, (238, 236, 226), (228, 226, 214), False)
    os.makedirs(os.path.join(FOOD, "pantry"), exist_ok=True)
    save(A, "pantry/pantry_albedo.png")

tomato_cut(); potato_cut(); mushroom_cut(); chicken_cut(); corn_cut(); lettuce_cut(); bread_v2()
all_cooked()
pantry()
