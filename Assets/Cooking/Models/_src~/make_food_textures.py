# Texture atlases for the cookable picnic-table food and the packaged stand-ins (Campsite cooking, Cor 12-02 #9/#10).
# Run with plain Python 3 (PIL + numpy):  python -I make_food_textures.py <Unity Assets dir> <out food dir> <font.ttf>
# Every atlas is 512 px (pantry labels 1024), split into 2x2 quadrants; make_cut_food.py maps faces into the same
# quadrants (REGIONS below is repeated there). Scan crops: patches cut from the KIRI Engine scan albedos (CC0) and the
# ambientCG bread scan; everything else is drawn here from noise (no AI, no photos).
import sys, os, math
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ASSETS, OUT, FONT = sys.argv[1], sys.argv[2], sys.argv[3]
S = 512; H = S // 2
rng = np.random.default_rng(12)

def save(img, food, kind):
    d = os.path.join(OUT, food); os.makedirs(d, exist_ok=True)
    p = os.path.join(d, food + "_" + kind + ".png")
    img.save(p); print("TEX", p, img.size)

# ---- noise ---------------------------------------------------------------------------------------------------------
def value_noise(n, cells, seed):
    r = np.random.default_rng(seed)
    g = r.random((cells + 1, cells + 1)); g[-1, :] = g[0, :]; g[:, -1] = g[:, 0]   # tileable
    x = np.linspace(0, cells, n, endpoint=False)
    i = x.astype(int); f = x - i; f = f * f * (3 - 2 * f)
    a = g[i][:, i]; b = g[i][:, i + 1]; c = g[i + 1][:, i]; d = g[i + 1][:, i + 1]
    fx = f[None, :]; fy = f[:, None]
    return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy

def fbm(n, seed, octaves=5, base=4):
    t = np.zeros((n, n)); amp = 1.0; tot = 0
    for o in range(octaves):
        t += amp * value_noise(n, base * 2 ** o, seed + o); tot += amp; amp *= 0.5
    return t / tot

def colorize(h, c0, c1):
    c0 = np.array(c0, float); c1 = np.array(c1, float)
    return (c0[None, None, :] * (1 - h[..., None]) + c1[None, None, :] * h[..., None])

def to_img(a): return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8), "RGB")

def normal_from_height(h, strength):
    dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * strength
    dy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * strength
    n = np.stack([-dx, dy, np.ones_like(h)], -1)   # OpenGL (+Y up): image rows run down, so +dy flips
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    return to_img((n * 0.5 + 0.5) * 255)

def crop_scan(path, size, tries=4000, seed=1, flat=0.3):
    """a size x size patch of a scan albedo with no background (black) in it, near the median brightness"""
    im = np.asarray(Image.open(path).convert("RGB")).astype(float)
    lum = im.mean(-1); med = np.median(lum[lum > 30]); r = np.random.default_rng(seed); best = None; bs = 1e9
    for _ in range(tries):
        y = r.integers(0, im.shape[0] - size); x = r.integers(0, im.shape[1] - size)
        w = lum[y:y + size, x:x + size]
        if (w < 30).any(): continue
        s = abs(w.mean() - med) + w.std() * flat
        if s < bs: bs = s; best = (y, x)
    if best is None: raise SystemExit("no clean patch in " + path)
    y, x = best
    return Image.fromarray(im[y:y + size, x:x + size].astype(np.uint8))

def mirror_tile(patch, n):
    """fill n x n with a patch mirrored so edges meet"""
    p = np.asarray(patch); p2 = np.concatenate([p, p[:, ::-1]], 1); p4 = np.concatenate([p2, p2[::-1]], 0)
    reps = n // p4.shape[0] + 1
    return Image.fromarray(np.tile(p4, (reps, reps, 1))[:n, :n])

def quad(atlas, img, q):
    """paste a H x H image into quadrant q: 0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right (v up: top = v 0.5..1)"""
    atlas.paste(img.resize((H, H), Image.LANCZOS), ((q % 2) * H, (q // 2) * H))

def disc_mask(n, r=0.47):
    y, x = np.mgrid[0:n, 0:n]; c = (n - 1) / 2
    return np.hypot(x - c, y - c) / n, np.arctan2(y - c, x - c)

KIRI = os.path.join(ASSETS, "Campsite", "Kiri")

# ---- potato ---------------------------------------------------------------------------------------------------------
def potato():
    a = Image.new("RGB", (S, S))
    skin = mirror_tile(crop_scan(os.path.join(KIRI, "A110_Potato_mid_albedo.jpg"), 96), H)
    quad(a, skin, 0)
    h = fbm(H, 3, 5, 6); sp = (rng.random((H, H)) > 0.985) * 0.25
    flesh = to_img(colorize(np.clip(h * 0.7 + sp, 0, 1), (226, 204, 150), (246, 232, 186)))
    quad(a, flesh, 1)
    # slice face: flesh with the faint vascular ring a few mm in from the skin
    r, _ = disc_mask(H); fa = np.asarray(flesh).astype(float)
    ring = np.exp(-((r - 0.40) / 0.012) ** 2) * 0.10
    fa *= (1 - ring)[..., None]
    rim = (r > 0.465)[..., None]
    fa = np.where(rim, np.asarray(skin).astype(float), fa)
    quad(a, to_img(fa), 2)
    quad(a, flesh, 3)
    save(a, "potato", "albedo")
    nh = fbm(S, 9, 4, 16)
    save(normal_from_height(nh, 2.0), "potato", "normal")

# ---- tomato ---------------------------------------------------------------------------------------------------------
def tomato_slice(n, seeds=True):
    r, th = disc_mask(n); img = np.zeros((n, n, 3))
    wall = np.array((205, 38, 22.)); gel = np.array((236, 104, 60.)); core = np.array((240, 150, 120.)); skin = np.array((170, 20, 12.))
    img[:] = wall
    # 4 locules between radial septa, gel and seeds inside
    L = 4; ang = (th + math.pi) % (2 * math.pi / L) / (2 * math.pi / L)   # 0..1 inside each locule
    loc = (r > 0.11) & (r < 0.36) & (np.abs(ang - 0.5) < 0.38 - 0.25 * np.clip((0.15 - r) / 0.05, 0, 1))
    img[loc] = gel
    img[r < 0.11] = core
    nz = fbm(n, 21, 4, 8)[..., None]; img *= 0.9 + 0.2 * nz
    if seeds:
        d = ImageDraw.Draw(im := to_img(img)); rr = np.random.default_rng(4)
        for k in range(L):
            for s in range(7):
                a0 = (k + 0.5) / L * 2 * math.pi - math.pi + rr.uniform(-0.35, 0.35); rad = rr.uniform(0.17, 0.31) * n
                cx = (n - 1) / 2 + math.cos(a0) * rad; cy = (n - 1) / 2 + math.sin(a0) * rad
                w = n * 0.016; hh = n * 0.026; rot = a0
                pts = [(cx + math.cos(rot) * hh * math.cos(t) - math.sin(rot) * w * math.sin(t), cy + math.sin(rot) * hh * math.cos(t) + math.cos(rot) * w * math.sin(t)) for t in np.linspace(0, 2 * math.pi, 10)]
                d.polygon(pts, fill=(238, 214, 150), outline=(200, 160, 90))
        img = np.asarray(im).astype(float)
    img[r > 0.47] = skin
    return to_img(img)

def tomato():
    a = Image.new("RGB", (S, S))
    h = fbm(H, 31, 5, 3); sk = colorize(h, (178, 22, 14), (222, 48, 26))
    y = np.linspace(0, 1, H)[:, None, None]
    sk = sk * (1 - 0.25 * np.clip(0.15 - y, 0, 1) / 0.15)   # a touch darker near the stem (v top)
    quad(a, to_img(sk), 0)
    quad(a, tomato_slice(H), 1)
    # dice flesh: wall red with gel streaks and a few seeds
    g = fbm(H, 41, 4, 5); fl = colorize(np.clip((g - 0.45) / 0.2, 0, 1) * 0.7 + g * 0.3, (200, 36, 22), (236, 110, 64))
    im = to_img(fl); d = ImageDraw.Draw(im); rr = np.random.default_rng(5)
    for s in range(30):
        cx, cy = rr.uniform(0, H, 2); d.ellipse([cx - 4, cy - 2.5, cx + 4, cy + 2.5], fill=(236, 210, 150))
    quad(a, im, 2)
    cal = fbm(H, 51, 4, 6); quad(a, to_img(colorize(cal, (54, 92, 34), (96, 140, 56))), 3)
    save(a, "tomato", "albedo")

# ---- mushroom -------------------------------------------------------------------------------------------------------
# cross-section frame (same numbers as make_cut_food.py MUSH_*): x across -1..1, y 0..1.3 maps the quadrant
def mushroom():
    a = Image.new("RGB", (S, S))
    cap = mirror_tile(crop_scan(os.path.join(KIRI, "A79_Mushroom_mid_albedo.jpg"), 72, seed=3), H)
    quad(a, cap, 0)
    n = H; img = np.zeros((n, n, 3)); fl = fbm(n, 61, 4, 6)
    img[:] = colorize(fl, (222, 206, 176), (240, 230, 208))
    yy, xx = np.mgrid[0:n, 0:n]; X = (xx / (n - 1)) * 2 - 1; Y = (1 - yy / (n - 1)) * 1.3
    capsurf = 0.55 + 0.75 * np.sqrt(np.clip(1 - X ** 2, 0, 1))          # outer cap curve
    under = 0.55 + 0.12 * np.sqrt(np.clip(1 - (X / 0.98) ** 2, 0, 1))  # gill line
    # brown skin line along the cap top, dark gill band below the cap flesh
    skin = (Y > capsurf - 0.085) & (Y <= capsurf + 0.02)
    gills = (Y > 0.50) & (Y < under) & (np.abs(X) > 0.3)
    stripes = (np.sin(X * 90) > 0.2)
    img[gills] = np.where(stripes[gills][:, None], (118, 92, 72), (160, 130, 104))
    img[skin] = np.asarray(cap.resize((n, n))).astype(float)[skin] * 0.9
    # stem: slightly fibrous, lighter
    stem = (np.abs(X) < 0.3) & (Y < 0.62)
    img[stem] = img[stem] * (0.95 + 0.06 * np.sin(X[stem] * 120)[:, None])
    quad(a, to_img(img), 1)
    quad(a, to_img(colorize(fl, (214, 196, 164), (236, 224, 200))), 2)
    gl = np.sin(np.linspace(0, 80, H))[None, :] * np.ones((H, 1))
    quad(a, to_img(colorize((gl > 0) * 0.6 + fbm(H, 71, 3, 6) * 0.4, (110, 84, 66), (164, 134, 108))), 3)
    save(a, "mushroom", "albedo")

# ---- corn -----------------------------------------------------------------------------------------------------------
# top half: kernels, 16 rows around (u) by 40 along (v); bottom-left: cob cut face; bottom-right: one kernel
ROWS, ALONG = 16, 40
def corn():
    W, Hh = S, H
    yy, xx = np.mgrid[0:Hh, 0:W].astype(float)
    u = xx / W * ROWS; v = yy / Hh * ALONG
    v = v + (np.floor(u) % 2) * 0.5                         # staggered rows
    fu = u % 1 - 0.5; fv = v % 1 - 0.5
    d = np.sqrt((fu / 0.5) ** 2 + (fv / 0.5) ** 2)
    hgt = np.clip(1 - d ** 2.2, 0, 1)                         # dome per kernel
    seam = np.clip(1 - np.minimum(0.5 - abs(fu), 0.5 - abs(fv)) / 0.08, 0, 1)
    rng2 = np.random.default_rng(81); kv = rng2.random((ROWS + 1, ALONG + 2))
    tint = kv[np.floor(u).astype(int) % ROWS, np.floor(v).astype(int) % (ALONG + 1)]
    base = colorize(tint * 0.5 + hgt * 0.5, (226, 168, 40), (252, 214, 92))
    base = base * (1 - 0.45 * seam[..., None]) + np.array((190, 160, 110.)) * 0.45 * seam[..., None]
    alb = Image.new("RGB", (S, S)); alb.paste(to_img(base), (0, 0))
    nrm_h = np.zeros((S, S)); nrm_h[:Hh] = hgt
    # cob face: kernel ring (outer 40%) radially striped, pale chaff, pith centre
    r, th = disc_mask(H); f = np.zeros((H, H, 3)); f[:] = (236, 224, 180)
    ring = r > 0.30; spoke = (np.sin(th * ROWS) > -0.6)
    f[ring] = np.where(spoke[ring][:, None], (250, 206, 80), (216, 170, 60))
    f[(r > 0.2) & (r <= 0.30)] = (214, 190, 150)
    alb.paste(to_img(f), (0, H))
    k = fbm(H, 91, 3, 4); kk = colorize(k, (232, 170, 42), (255, 214, 96))
    yk = np.linspace(0, 1, H)[:, None, None]; kk = kk * (0.75 + 0.25 * (1 - yk)) + np.array((240, 228, 190.)) * 0.25 * yk
    alb.paste(to_img(kk), (H, H))
    save(alb, "corn", "albedo")
    save(normal_from_height(nrm_h, 6.0), "corn", "normal")

# ---- lettuce --------------------------------------------------------------------------------------------------------
# left half (u 0..0.5, all v): one leaf, midrib down u=0.25, veins; right half: shredded strips texture
def lettuce():
    a = Image.new("RGB", (S, S))
    patch = mirror_tile(crop_scan(os.path.join(KIRI, "A96_Cabbage_mid_albedo.jpg"), 80, seed=5), S)
    base = np.asarray(patch).astype(float)
    yy, xx = np.mgrid[0:S, 0:H].astype(float)
    U = (xx / (H - 1)) * 2 - 1; V = 1 - yy / (S - 1)
    leaf = base[:, :H].copy()
    leaf *= (0.88 + 0.22 * np.abs(U))[..., None]               # paler at the rib, greener out to the edge
    rib = np.abs(U) < 0.06 + 0.06 * (1 - V)
    leaf[rib] = leaf[rib] * 0.35 + np.array((236, 240, 206.)) * 0.65
    for k in range(-6, 7):
        if k == 0: continue
        vein = np.abs(np.abs(U) - (V - (k * 0.13 % 1)) * 1.1) < 0.012
        vein &= np.abs(U) > 0.08
        leaf[vein] = leaf[vein] * 0.6 + np.array((232, 236, 200.)) * 0.4
    a.paste(to_img(leaf), (0, 0))
    yy2, xx2 = np.mgrid[0:S, 0:H].astype(float)
    st = (np.sin(xx2 / H * 2 * math.pi * 6) * 0.5 + 0.5)
    sh = base[:, H:] * (0.8 + 0.25 * st[..., None]) + np.array((230, 236, 200.)) * 0.15 * (st > 0.85)[..., None]
    a.paste(to_img(sh), (H, 0))
    save(a, "lettuce", "albedo")

# ---- chicken --------------------------------------------------------------------------------------------------------
def chicken():
    a = Image.new("RGB", (S, S))
    yy, xx = np.mgrid[0:H, 0:H].astype(float)
    fib = (np.sin((xx * 0.9 + yy * 0.25) / H * 2 * math.pi * 40 + fbm(H, 101, 3, 4) * 9) * 0.5 + 0.5) * (0.4 + 0.6 * fbm(H, 102, 3, 8))
    n = fbm(H, 111, 5, 4)
    raw = colorize(np.clip(n * 0.75 + fib * 0.12, 0, 1), (232, 206, 194), (250, 232, 220))
    fat = (fbm(H, 121, 4, 5) > 0.68)
    raw[fat] = raw[fat] * 0.4 + np.array((246, 232, 214.)) * 0.6
    quad(a, to_img(raw), 0)
    cut = colorize(np.clip(n * 0.6 + fib * 0.3, 0, 1), (226, 196, 184), (246, 222, 210))
    quad(a, to_img(cut), 1); quad(a, to_img(raw), 2); quad(a, to_img(cut), 3)
    save(a, "chicken", "albedo")
    hh = np.zeros((S, S)); hh[:H, :H] = n * 0.5 + fib * 0.1; hh[:H, H:] = fib * 0.3 + n * 0.3; hh[H:] = hh[:H]
    save(normal_from_height(hh, 1.5), "chicken", "normal")

# ---- bread ----------------------------------------------------------------------------------------------------------
def bread():
    a = Image.new("RGB", (S, S))
    crust = mirror_tile(crop_scan(os.path.join(ASSETS, "Campsite", "Scans", "bread_loaf", "3DBread001_SQ-2K-JPG_Color.jpg"), 160, seed=7, flat=-0.6), H)
    quad(a, crust, 0)
    # crumb: open pores (cells) in an off-white matrix
    n = fbm(H, 131, 5, 8); cell = fbm(H, 141, 3, 40)
    pores = np.clip((cell - 0.6) / 0.08, 0, 1)
    cr = colorize(n, (230, 206, 162), (246, 230, 196)) * (1 - 0.2 * pores[..., None]) - np.array((10, 20, 30.)) * pores[..., None]
    quad(a, to_img(cr), 1); quad(a, to_img(cr), 3)
    # bread crust band (darker) for slice rims
    quad(a, to_img(np.asarray(crust).astype(float) * 0.85), 2)
    save(a, "bread", "albedo")
    hh = np.zeros((S, S)); hh[:H, H:] = 1 - pores; hh[H:, H:] = 1 - pores; hh[:H, :H] = fbm(H, 151, 4, 8)
    save(normal_from_height(hh, 3.0), "bread", "normal")

# ---- egg --------------------------------------------------------------------------------------------------------------
def egg():
    a = Image.new("RGB", (S, S))
    n = fbm(H, 161, 5, 6); sp = (np.random.default_rng(17).random((H, H)) > 0.993)
    shell = colorize(n, (206, 160, 118), (226, 184, 140)); shell[sp] *= 0.8
    quad(a, to_img(shell), 0)
    w = fbm(H, 171, 4, 5); quad(a, to_img(colorize(w, (238, 238, 232), (252, 252, 248))), 1)
    y = fbm(H, 181, 3, 4); quad(a, to_img(colorize(y, (240, 150, 20), (252, 186, 40))), 2)
    quad(a, to_img(colorize(w, (250, 250, 246), (255, 255, 252))), 3)
    save(a, "egg", "albedo")

# ---- patty: no new texture (the kit's mince_detail.jpg, greyscale, tinted by the cook colour)

# ---- pantry (packaged stand-ins): one 1024 atlas, 4x4 cells of 256 px ---------------------------------------------
def pantry():
    N = 1024; C = 256; a = Image.new("RGB", (N, N), (200, 200, 200)); d = ImageDraw.Draw(a)
    def font(sz): return ImageFont.truetype(FONT, sz)
    def cell(cx, cy): return (cx * C, cy * C, cx * C + C, cy * C + C)
    def text(cx, cy, s, sz, fill, y=0.5, x=0.5):
        f = font(sz); b = d.textbbox((0, 0), s, font=f); w, h = b[2] - b[0], b[3] - b[1]
        d.text((cx * C + C * x - w / 2 - b[0], cy * C + C * y - h / 2 - b[1]), s, font=f, fill=fill)
    # (0,0) chili sauce bottle body: red, white label band with green text and a chili
    d.rectangle(cell(0, 0), fill=(200, 28, 18)); d.rectangle((0, 70, C, 190), fill=(244, 238, 226))
    text(0, 0, "HOT CHILI", 30, (30, 120, 50), 0.38); text(0, 0, "SAUCE", 34, (200, 30, 20), 0.58)
    d.polygon([(90, 166), (170, 150), (182, 158), (100, 178)], fill=(210, 30, 20)); d.rectangle((176, 146, 190, 156), fill=(40, 130, 50))
    # (1,0) green cap
    d.rectangle(cell(1, 0), fill=(36, 132, 60))
    # (2,0) bbq sauce body: dark brown with a cream label
    d.rectangle(cell(2, 0), fill=(70, 26, 12)); d.rectangle((2 * C, 64, 3 * C, 196), fill=(236, 214, 170))
    text(2, 0, "SMOKY", 30, (110, 40, 20), 0.36); text(2, 0, "BBQ", 52, (60, 20, 10), 0.56); text(2, 0, "SAUCE", 22, (110, 40, 20), 0.72)
    # (3,0) black cap
    d.rectangle(cell(3, 0), fill=(24, 22, 22))
    # (0,1) mayo jar label: white with blue band
    d.rectangle(cell(0, 1), fill=(248, 246, 236)); d.rectangle((0, C + 60, C, C + 120), fill=(40, 80, 170))
    text(0, 1, "MAYONNAISE", 22, (255, 255, 255), 0.35); text(0, 1, "REAL EGG", 18, (40, 80, 170), 0.62)
    # (1,1) blue lid
    d.rectangle(cell(1, 1), fill=(40, 84, 180))
    # (2,1) ramen pack front: orange, white panel
    d.rectangle(cell(2, 1), fill=(236, 120, 24)); d.rounded_rectangle((2 * C + 30, C + 60, 3 * C - 30, 2 * C - 60), 18, fill=(250, 244, 228))
    text(2, 1, "RAMEN", 40, (200, 40, 20), 0.42); text(2, 1, "NOODLES", 22, (90, 60, 30), 0.6)
    for k in range(5): d.arc((2 * C + 60 + k * 26, 2 * C - 54, 2 * C + 96 + k * 26, 2 * C - 30), 0, 180, fill=(220, 170, 60), width=4)
    # (3,1) ramen pack back / crimp: plain orange with stripes
    d.rectangle(cell(3, 1), fill=(230, 112, 22))
    for k in range(0, C, 8): d.line((3 * C + k, C, 3 * C + k, 2 * C), fill=(214, 100, 18), width=3)
    # (0,2)+(1,2) rice sack: woven white with a red/green print
    rs = Image.fromarray(np.uint8(np.clip(colorize(fbm(C * 2, 191, 3, 16) * 0.6 + (np.sin(np.arange(C * 2) / 1.5)[None, :] * np.sin(np.arange(C * 2) / 1.5)[:, None] > 0) * 0.4, (226, 222, 210), (246, 244, 236)), 0, 255)))
    a.paste(rs.crop((0, 0, 2 * C, C)), (0, 2 * C))
    d.rectangle((30, 2 * C + 40, 2 * C - 30, 2 * C + 52), fill=(30, 130, 60)); d.rectangle((30, 3 * C - 52, 2 * C - 30, 3 * C - 40), fill=(30, 130, 60))
    text(0, 2, "LONG GRAIN", 32, (200, 30, 30), 0.38, 1.0); text(0, 2, "RICE", 72, (30, 110, 50), 0.66, 1.0)
    # (2,2) moulded pulp (egg carton) grey
    pulp = colorize(fbm(C, 201, 5, 12), (168, 164, 152), (196, 192, 180)); a.paste(to_img(pulp), (2 * C, 2 * C))
    # (3,2) foam tray white
    a.paste(to_img(colorize(fbm(C, 211, 4, 16), (232, 232, 228), (250, 250, 248))), (3 * C, 2 * C))
    # (0,3) bottle plastic: plain red (sauce visible), (1,3) dark brown, (2,3) clear film (light grey), (3,3) cream
    d.rectangle(cell(0, 3), fill=(190, 26, 16)); d.rectangle(cell(1, 3), fill=(62, 24, 10)); d.rectangle(cell(2, 3), fill=(226, 230, 232)); d.rectangle(cell(3, 3), fill=(246, 242, 226))
    a.save(os.path.join(OUT, "pantry", "pantry_albedo.png") if os.makedirs(os.path.join(OUT, "pantry"), exist_ok=True) is None else None)
    print("TEX pantry", a.size)

for f in (potato, tomato, mushroom, corn, lettuce, chicken, bread, egg, pantry): f()
