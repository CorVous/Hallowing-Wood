# Round 9 cooking textures (Cor's 12-03 VR notes #17 #18 #20 #22), plain Python 3 + PIL + numpy:
#   python -I make_r13_textures.py <Unity Assets dir> <out Assets dir> <fonts dir> <paper.jpg>
# Uses make_r10_textures.py's helpers (its code up to the cut atlases runs first). Writes under <out>/Cooking/Models/food/:
#   tomato/tomato_cut_albedo.png   q1 redrawn as a round slice face (#18: tomatoes cut into slices, not wedges): the
#                                  skin ring, the firm wall, 3-4 locules of seeds in gel, the pale core and septa
#   ramen/ramen_albedo.png         512 px: q0 noodles (wavy strands), q1 broth (amber, oil beads, scallion), q2 the
#                                  bowl's broth, q3 egg-yellow noodle ends (#17)
#   ricecooker/ricecooker_albedo.png  q3 control panel redrawn: a big red Cook switch, Warm and Cook lights with marks (#20)
#   cooked/<name>_cooked.png       the cooked looks pushed further (#22): seared patches with sharp edges and Maillard
#                                  speckle instead of soft clouds, crisp brown rims on potato and tomato slices, toasted
#                                  bread, wilted dark greens, blistered tomato skin, charred corn kernels
import sys, os, math
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

_src = os.path.join(sys.argv[1], "Cooking", "Models", "_src~", "make_r10_textures.py")
_txt = open(_src, encoding="utf8").read()
exec(compile(_txt[:_txt.index("# =================================================================================================== cut atlases")], _src, "exec"))
R = np.random.default_rng(1309)

def load(rel):
    p = os.path.join(FOOD, rel) if os.path.exists(os.path.join(FOOD, rel)) else os.path.join(FOOD_IN, rel)
    return Image.open(p)

# =================================================================================================== #18 tomato slice face
def tomato_slice_face():
    a = load("tomato/tomato_cut_albedo.png").convert("RGB").resize((S, S), Image.LANCZOS)
    u, v = grid(H); x = u * 2 - 1; y = v * 2 - 1
    r = np.hypot(x, y) / 0.97; th = np.arctan2(y, x)
    g = fbm(H, 1801, 5, 6)
    wall = mix((192, 28, 16), (222, 54, 30), g)
    gel = mix((226, 104, 58), (246, 150, 92), fbm(H, 1802, 4, 8))
    core = mix((236, 156, 124), (248, 188, 156), g)
    face = wall.copy()
    # four locules: lobes between the core and the outer wall, split by thin septa that run out from the core
    n = 4; ph = 0.35
    sec = ((th - ph) % (2 * math.pi / n)) / (2 * math.pi / n)                 # 0..1 across one locule
    wob = 0.04 * np.sin(th * 7 + 1.3) + 0.03 * (fbm(H, 1803, 3, 4) - 0.5)
    inner, outer = 0.3 + wob, 0.74 + wob
    lobe = smooth(inner, inner + 0.05, r) * smooth(outer, outer - 0.06, r) * smooth(0.0, 0.09, sec) * smooth(1.0, 0.91, sec)
    face = face * (1 - lobe[..., None]) + gel * lobe[..., None]
    # the pale core and its soft rays along the septa
    cm = smooth(0.3, 0.2, r + 0.03 * np.sin(th * 5))
    ray = smooth(0.06, 0.0, np.minimum(sec, 1 - sec)) * smooth(0.8, 0.3, r) * 0.55
    face = face * (1 - np.maximum(cm, ray)[..., None]) + core * np.maximum(cm, ray)[..., None]
    # skin: a thin glossy dark-red ring, the flesh a touch darker just inside it
    face *= (1 - 0.18 * smooth(0.84, 0.95, r))[..., None]
    skin = smooth(0.95, 0.975, r)[..., None]
    face = face * (1 - skin) + np.array((150, 14, 8.)) * skin
    face[r > 1.0] = (150, 14, 8)
    im = img(face); d = ImageDraw.Draw(im)
    # seeds in the gel, in an arc along each locule
    pts = []
    for k in range(n):
        for s in range(7):
            t = (k + 0.18 + 0.64 * s / 6) / n * 2 * math.pi + ph
            rr = 0.5 + R.uniform(-0.07, 0.07)
            pts.append(((0.5 + 0.5 * rr * math.cos(t) * 0.97) * H, (0.5 - 0.5 * rr * math.sin(t) * 0.97) * H, t + R.uniform(-0.4, 0.4)))
    seeds(d, pts, H * 0.02)
    im = im.filter(ImageFilter.GaussianBlur(0.7))
    quad(a, im, 1)
    save(a, "tomato/tomato_cut_albedo.png")

# =================================================================================================== #17 ramen
def ramen():
    N = 512; h = N // 2; A = Image.new("RGB", (N, N))
    yy, xx = np.mgrid[0:h, 0:h] / (h - 1)
    # q0 noodles: tangled wavy strands, pale wheat yellow, darker in the gaps
    base = np.zeros((h, h)); rr = np.random.default_rng(171)
    for k in range(70):
        y0 = rr.uniform(0, 1); amp = rr.uniform(0.01, 0.03); fq = rr.uniform(14, 30); phs = rr.uniform(0, 6.28); w = rr.uniform(0.006, 0.01)
        d = np.abs(yy - (y0 + amp * np.sin(xx * fq + phs)))
        d = np.minimum(d, 1 - d)
        base = np.maximum(base, smooth(w, w * 0.3, d) * rr.uniform(0.75, 1.0))
    nood = mix((150, 112, 44), (246, 218, 140), base * (0.85 + 0.15 * fbm(h, 172, 3, 6)))
    A.paste(img(nood), (0, 0))
    # q1 broth seen from above: amber soy broth, oil beads, a few green scallion rings, darker at the edge
    g = fbm(h, 173, 4, 3)
    br = mix((150, 84, 30), (196, 124, 52), g)
    r = np.hypot(xx - 0.5, yy - 0.5) * 2
    br *= (1 - 0.25 * smooth(0.7, 1.0, r))[..., None]
    im = img(br); d = ImageDraw.Draw(im, "RGBA")
    for _ in range(60):
        cx, cy = rr.uniform(0, h, 2); s = rr.uniform(1.5, 5)
        d.ellipse([cx - s, cy - s, cx + s, cy + s], fill=(236, 186, 96, 120), outline=(255, 226, 150, 150))
    for _ in range(9):
        cx, cy = rr.uniform(h * 0.15, h * 0.85, 2); s = rr.uniform(4, 7)
        d.ellipse([cx - s, cy - s, cx + s, cy + s], outline=(80, 150, 50, 255), width=3)
    A.paste(im.filter(ImageFilter.GaussianBlur(0.5)), (h, 0))
    # q2 the bowl's broth (lighter, the noodles seen through it), q3 noodle ends
    A.paste(img(br * 0.6 + nood * 0.4), (0, h))
    A.paste(img(mix((210, 170, 80), (250, 226, 150), fbm(h, 174, 3, 8))), (h, h))
    save(A, "ramen/ramen_albedo.png")

# =================================================================================================== #20 rice cooker panel
def ricecooker_panel():
    a = load("ricecooker/ricecooker_albedo.png").convert("RGB").resize((S, S), Image.LANCZOS)
    q = Image.new("RGB", (H, H), (234, 228, 212)); d = ImageDraw.Draw(q)
    # no words: a dark window with the Warm light (amber, a wavy "keep warm" mark) and the Cook light (green, a flame
    # mark), and under it the big red Cook switch in a grey rocker (the panel is drawn upright: v up = the cooker's up)
    d.rounded_rectangle([40, 40, H - 40, 220], 26, fill=(42, 42, 44))
    d.ellipse([100, 70, 160, 130], fill=(250, 150, 40))
    for k in range(3): d.arc([96 + k * 22, 150, 118 + k * 22, 180], 180, 360, fill=(236, 236, 230), width=4)
    d.ellipse([H - 160, 70, H - 100, 130], fill=(120, 220, 90))
    fx = H - 130; d.polygon([(fx - 14, 190), (fx, 148), (fx + 14, 190)], fill=(236, 236, 230)); d.ellipse([fx - 14, 176, fx + 14, 200], fill=(236, 236, 230))
    d.rounded_rectangle([H // 2 - 50, 70, H // 2 + 50, 190], 12, fill=(28, 28, 30), outline=(70, 70, 74), width=3)
    d.rounded_rectangle([H // 2 - 90, 270, H // 2 + 90, 450], 30, fill=(70, 70, 76), outline=(40, 40, 44), width=6)
    d.rounded_rectangle([H // 2 - 70, 290, H // 2 + 70, 380], 20, fill=(214, 70, 52))
    d.polygon([(H // 2 - 20, 410), (H // 2 + 20, 410), (H // 2, 436)], fill=(150, 150, 156))
    quad(a, q.filter(ImageFilter.GaussianBlur(0.5)), 3)
    save(a, "ricecooker/ricecooker_albedo.png")

# =================================================================================================== #22 cooked looks
def sear_mask(n, seed, patch=0.55, speck=0.5, scale=5):
    """seared patches (where it touched the pan: a firm edge that fades inward) + fine Maillard speckle; 0..1"""
    f = fbm(n, seed, 5, scale)
    p = smooth(patch - 0.1, patch + 0.14, f) * (0.75 + 0.25 * smooth(patch + 0.05, patch + 0.25, f))
    s = smooth(0.6, 0.72, fbm(n, seed + 7, 3, 64)) * speck * 0.8
    return np.clip(np.maximum(p, s) + 0.18 * (fbm(n, seed + 11, 4, 16) - 0.5), 0, 1)

def quad_mask(n, fn):
    """per quadrant multiplier: fn(q) -> float or array of the quadrant's size"""
    m = np.zeros((n, n)); h = n // 2
    for q in range(4):
        ys, xs = (q // 2) * h, (q % 2) * h
        m[ys:ys + h, xs:xs + h] = fn(q, h)
    return m

def disc_r(h):
    yy, xx = np.mgrid[0:h, 0:h] / (h - 1); return np.hypot(xx - 0.5, yy - 0.5) * 2

def write(rel, rgb, m):
    rgba = np.concatenate([np.clip(rgb, 0, 255), (np.clip(m, 0, 1) * 255)[..., None]], -1)
    save(img(rgba, "RGBA"), "cooked/" + rel + "_cooked.png")

def detail(raw, n=1024):
    """the raw texture's own light/dark detail around 1"""
    l = raw.mean(-1, keepdims=True); return l / max(1.0, float(l.mean()))

def sear(base, m, c1=(196, 132, 64), c2=(120, 66, 26), k=0.9):
    """golden through most of the mask, deep brown only where it is strongest; the base's own detail kept"""
    m = m[..., None]
    lum = base.mean(-1, keepdims=True); lum = lum / max(1.0, float(lum.mean()))
    gold = np.array(c1, float) * (0.85 + 0.15 * lum); deep = np.array(c2, float) * (0.85 + 0.15 * lum)
    t = smooth(0.6, 1.0, m)
    col = gold * (1 - t) + deep * t
    w = k * smooth(0.05, 0.6, m)
    return base * (1 - w) + col * w

def raw_rgb(rel, n):
    return arr(load(rel).convert("RGB").resize((n, n), Image.LANCZOS))

def all_cooked():
    n = 1024
    # ---- chicken: opaque cooked white meat, golden-brown seared patches, Maillard speckle; cut faces stay paler
    for rel, out, sz, seed in (("chicken/chicken_albedo.png", "chicken", 512, 1901), ("chicken/chicken_cut_albedo.png", "chicken_cut", n, 1902)):
        r = raw_rgb(rel, sz); dt = detail(r)
        meat = np.array((236, 216, 182.)) * (0.84 + 0.16 * dt)
        m = sear_mask(sz, seed, 0.47, 0.6, 4)
        if out == "chicken_cut": m = m * quad_mask(sz, lambda q, h: (1.0, 0.55, 0.7, 1.0)[q])
        write(out, sear(meat, m, (206, 146, 74), (132, 76, 30), 0.95), m)
    # ---- potato: golden, the round faces crisp brown at the rim, cubes with browned faces and corners
    r = raw_rgb("potato/potato_cut_albedo.png", n); dt = detail(r)
    gold = np.array((240, 204, 120.)) * (0.86 + 0.14 * dt)
    m = sear_mask(n, 1903, 0.6, 0.45, 5)
    rim = quad_mask(n, lambda q, h: smooth(0.62, 0.9, disc_r(h)) if q == 1 else 0.0)
    m = np.clip(np.maximum(m * 0.8, rim), 0, 1)
    skin = quad_mask(n, lambda q, h: 1.0 if q == 0 else 0.0)[..., None]
    base = gold * (1 - skin) + r * np.array((0.72, 0.56, 0.4)) * skin
    write("potato_cut", sear(base, m, (206, 140, 58), (128, 70, 24), 0.9), m)
    for scan in ("A110_Potato_mid", "A144_Potato_mid"):
        r = arr(Image.open(os.path.join(KIRI, scan + "_albedo.jpg")).convert("RGB").resize((n, n), Image.LANCZOS))
        m = sear_mask(n, 1904, 0.58, 0.5, 5)
        roast = r * np.array((0.8, 0.62, 0.44)) + np.array((10., 4, 0))
        write("kiri_" + scan, sear(roast, m, (150, 92, 44), (82, 44, 18), 0.75), m)
    # ---- tomato: flesh softer and darker, skin blistered (dark puckered spots with pale split edges)
    for rel, out, sz, seed in (("tomato/tomato_albedo.png", "tomato", 512, 1905), ("tomato/tomato_cut_albedo.png", "tomato_cut", n, 1906)):
        r = arr(load(rel).convert("RGB").resize((sz, sz), Image.LANCZOS))
        soft = r * np.array((0.84, 0.62, 0.52)) + np.array((14., 6, 2))
        bl = smooth(0.66, 0.72, fbm(sz, seed, 4, 10))
        ring = smooth(0.6, 0.66, fbm(sz, seed, 4, 10)) - bl
        skinq = quad_mask(sz, lambda q, h: 1.0 if q == 0 else 0.25)
        soft = soft * (1 - (0.5 * bl * skinq)[..., None]) + np.array((236, 170, 140.)) * (0.35 * ring * skinq)[..., None]
        m = np.clip(bl * skinq + 0.4 * sear_mask(sz, seed + 1, 0.62, 0.3, 6), 0, 1)
        if out == "tomato_cut": m = np.maximum(m, quad_mask(sz, lambda q, h: smooth(0.8, 0.98, disc_r(h)) * 0.8 if q == 1 else 0.0))
        write(out, soft, m)
    # ---- mushroom: deep golden brown, darker edges, glossy (gloss is the material's)
    r = arr(Image.open(os.path.join(KIRI, "A79_Mushroom_mid_albedo.jpg")).convert("RGB").resize((n, n), Image.LANCZOS))
    m = sear_mask(n, 1907, 0.55, 0.5, 6)
    write("kiri_A79_Mushroom_mid", sear(r * np.array((0.66, 0.5, 0.36)), m, (150, 98, 54), (84, 50, 24), 0.7), m)
    r = raw_rgb("mushroom/mushroom_cut_albedo.png", n); dt = detail(r)
    m = sear_mask(n, 1908, 0.55, 0.5, 6)
    write("mushroom_cut", sear(np.array((184, 140, 96.)) * (0.8 + 0.2 * dt), m, (156, 100, 52), (92, 54, 24), 0.85), m)
    # ---- greens: wilted, dark olive, the bright veins gone dull, edges a little browned
    for src, out, seed in ((os.path.join(KIRI, "A96_Cabbage_mid_albedo.jpg"), "kiri_A96_Cabbage_mid", 1909), (None, "lettuce_cut", 1910)):
        r = arr(Image.open(src).convert("RGB").resize((n, n), Image.LANCZOS)) if src else raw_rgb("lettuce/lettuce_cut_albedo.png", n)
        lum = r.mean(-1, keepdims=True) / 255
        wil = np.array((70., 92, 30)) * (0.7 + 0.6 * lum) + np.array((10., 8, 0))
        m = sear_mask(n, seed, 0.66, 0.35, 7) * 0.7
        write(out, sear(wil, m, (110, 96, 36), (70, 52, 20), 0.6), m)
    # ---- corn: deeper gold, charred kernel speckles
    for rel, out, sz, seed in (("corn/corn_albedo.png", "corn", 512, 1911), ("corn/corn_cut_albedo.png", "corn_cut", n, 1912)):
        r = arr(load(rel).convert("RGB").resize((sz, sz), Image.LANCZOS))
        m = sear_mask(sz, seed, 0.62, 0.8, 8)
        write(out, sear(r * np.array((1.0, 0.84, 0.56)), m, (196, 128, 40), (70, 40, 16), 0.8), m)
    # ---- patty: grey-brown cooked mince, a dark seared crust, a few crisp edges
    r = arr(Image.open(os.path.join(ASSETS, "Cooking", "Models", "beef", "mince_detail.jpg")).convert("RGB").resize((n, n), Image.LANCZOS))
    m = sear_mask(n, 1913, 0.45, 0.6, 5)
    write("mince", sear(r * np.array((0.62, 0.48, 0.4)) + np.array((26., 18, 12)), m, (110, 64, 34), (52, 30, 16), 0.9), m)
    # ---- bread: toasted, the crumb golden with darker toasted patches and edges, the crust deeper
    r = raw_rgb("bread/bread_cut_albedo.png", n)
    m = sear_mask(n, 1914, 0.6, 0.4, 5)
    edge = quad_mask(n, lambda q, h: smooth(0.32, 0.5, np.maximum(np.abs(np.mgrid[0:h, 0:h][1] / (h - 1) - 0.5), np.abs(np.mgrid[0:h, 0:h][0] / (h - 1) - 0.5))) if q in (1, 3) else (0.8 if q == 0 else 0.6))
    m = np.clip(np.maximum(m * 0.85, edge), 0, 1)
    toast = r * np.array((0.96, 0.8, 0.56))
    write("bread_cut", sear(toast, m, (204, 146, 70), (128, 76, 30), 0.85), m)
    # ---- egg: whites opaque, yolk set paler, lacy brown edges (the old look kept, the mask sharper)
    r = arr(load("egg/egg_albedo.png").convert("RGB").resize((512, 512), Image.LANCZOS))
    o = np.maximum(r, 205) * np.array((1.0, 0.99, 0.95))
    yolk = (r[..., 0:1] > 180) & (r[..., 2:3] < 120)
    o = np.where(yolk, r * np.array((1.0, 0.9, 0.76)) + 10, o)
    m = sear_mask(512, 1915, 0.7, 0.3, 6) * (1 - yolk[..., 0])
    write("egg", sear(o, m, (214, 166, 96), (150, 96, 44), 0.7), m)

tomato_slice_face()
ramen()
ricecooker_panel()
all_cooked()
