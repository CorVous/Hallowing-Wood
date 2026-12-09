# Texture atlas for the Campsite litter kit (made here, CC0): 1024 px, a 4 x 4 grid of 256 px cells.
# Labels and prints are drawn here; paper, cardboard, foil and bag plastic use ambientCG CC0 scans (src/).
# Writes out/litter_albedo.png, out/litter_normal.png, out/litter_mask.png (R metallic, A smoothness).
# Usage: python litter_textures.py
#
# Cells (column, row from the top):
#  0 can red      1 can green     2 can blue       3 aluminium
#  4 paper white  5 newsprint     6 cardboard      7 chip bag (orange foil)
#  8 candy wrapper 9 bottle label 10 bottle plastic 11 paper cup
# 12 red plastic  13 foam white  14 bag plastic    15 dark rubber
import numpy as np, os
from PIL import Image, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, "..", "src"); OUT = os.path.join(HERE, "..", "out"); os.makedirs(OUT, exist_ok=True)
N, C = 1024, 256
rng = np.random.default_rng(7)

def scan(name, kind, size=C):
    im = Image.open(os.path.join(SRC, f"{name}_{kind}.jpg")).convert("RGB")
    w, h = im.size; s = min(w, h) // 2
    return im.crop((0, 0, s, s)).resize((size, size), Image.LANCZOS)

def flat_normal(size=C, bumps=0.0, seed=0):
    if bumps <= 0: return Image.new("RGB", (size, size), (128, 128, 255))
    r = np.random.default_rng(seed)
    h = np.array(Image.fromarray((r.random((size // 8, size // 8)) * 255).astype(np.uint8)).resize((size, size), Image.BICUBIC), float) / 255
    gy, gx = np.gradient(h * bumps)
    n = np.dstack([-gx, gy, np.ones_like(h)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    return Image.fromarray(((n * 0.5 + 0.5) * 255).astype(np.uint8))

def noise_tint(im, amt, seed):
    a = np.array(im, float)
    r = np.random.default_rng(seed)
    n = np.array(Image.fromarray((r.random((C // 4, C // 4)) * 255).astype(np.uint8)).resize((C, C), Image.BICUBIC), float) / 255
    a *= (1 - amt / 2 + n[..., None] * amt)
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8))

def grime(im, seed, amt=0.25):
    # weathering: dirt blotches and fading, litter has been lying in the forest
    a = np.array(im, float); r = np.random.default_rng(seed)
    n = np.array(Image.fromarray((r.random((C // 16, C // 16)) * 255).astype(np.uint8)).resize((C, C), Image.BICUBIC), float) / 255
    dirt = np.clip((n - 0.7) * 4, 0, 1)[..., None] * amt
    a = a * (1 - dirt) + np.array([70, 58, 40]) * dirt
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8))

def fake_text(d, x0, y0, x1, y1, col, line_h=6, seed=0):
    r = np.random.default_rng(seed); y = y0
    while y + line_h <= y1:
        x = x0
        while x < x1 - 6:
            w = int(r.integers(4, 18))
            if x + w > x1: break
            d.rectangle([x, y, x + w, y + line_h - 3], fill=col)
            x += w + int(r.integers(2, 5))
        y += line_h + 1

def can_label(base, accent, seed):
    im = Image.new("RGB", (C, C), base); d = ImageDraw.Draw(im)
    # u runs around the can, v along it: a wave band, a disc logo, small print
    for x in range(C):
        y = 110 + 22 * np.sin(x / C * 2 * np.pi * 2 + seed)
        d.line([(x, y), (x, y + 26)], fill=accent)
        d.line([(x, y + 30), (x, y + 34)], fill=(235, 235, 235))
    for cx in (64, 192):
        d.ellipse([cx - 26, 40, cx + 26, 92], fill=(240, 240, 240)); d.ellipse([cx - 18, 48, cx + 18, 84], fill=accent)
    fake_text(d, 20, 190, 236, 236, (240, 240, 240), 5, seed)
    d.rectangle([0, 0, C, 10], fill=(200, 200, 205)); d.rectangle([0, C - 10, C, C], fill=(200, 200, 205))   # bare metal rims
    return grime(noise_tint(im, 0.12, seed), seed, 0.2)

def cell_xy(i): return (i % 4) * C, (i // 4) * C

albedo = Image.new("RGB", (N, N)); normal = Image.new("RGB", (N, N), (128, 128, 255)); mask = Image.new("RGBA", (N, N))
def put(i, a, n, metal, smooth, rough_img=None):
    x, y = cell_xy(i)
    albedo.paste(a, (x, y)); normal.paste(n, (x, y))
    sm = np.full((C, C), smooth * 255.0)
    if rough_img is not None:
        rr = np.array(rough_img.convert("L"), float) / 255
        sm = np.clip((1 - rr) * 255 * smooth / max(1e-3, 1 - rr.mean()), 0, 255)
    m = np.zeros((C, C, 4)); m[..., 0] = metal * 255; m[..., 3] = sm
    mask.paste(Image.fromarray(m.astype(np.uint8), "RGBA"), (x, y))

put(0, can_label((175, 22, 28), (120, 10, 15), 1), flat_normal(bumps=0.6, seed=1), 0.75, 0.6)
put(1, can_label((40, 140, 60), (235, 215, 40), 2), flat_normal(bumps=0.6, seed=2), 0.75, 0.6)
put(2, can_label((25, 60, 150), (180, 190, 200), 3), flat_normal(bumps=0.6, seed=3), 0.75, 0.6)
foil = scan("Foil001", "Color")
put(3, noise_tint(Image.blend(foil, Image.new("RGB", (C, C), (190, 192, 196)), 0.6), 0.1, 4), flat_normal(bumps=0.4, seed=4), 0.9, 0.55)

paper = scan("Paper003", "Color"); paper_n = scan("Paper003", "NormalGL")
put(4, grime(paper, 5, 0.15), paper_n, 0, 0.15, scan("Paper003", "Roughness"))
news = Image.blend(paper, Image.new("RGB", (C, C), (205, 200, 185)), 0.5); d = ImageDraw.Draw(news)
for col in range(3):
    fake_text(d, 10 + col * 82, 50 if col == 0 else 12, 10 + col * 82 + 74, 246, (70, 70, 72), 6, 10 + col)
d.rectangle([10, 10, 84, 44], fill=(60, 60, 62)); d.rectangle([92, 120, 166, 170], fill=(120, 118, 112))
put(5, grime(news, 6, 0.2), paper_n, 0, 0.12)
put(6, grime(scan("Cardboard001", "Color"), 7, 0.25), scan("Cardboard001", "NormalGL"), 0, 0.15, scan("Cardboard001", "Roughness"))

def foil_print(base, accent, seed, stripes):
    f = np.array(scan("Foil001", "Color"), float) / 255
    a = np.array(Image.new("RGB", (C, C), base), float) * (0.55 + 0.45 * f)
    im = Image.fromarray(np.clip(a, 0, 255).astype(np.uint8)); d = ImageDraw.Draw(im)
    if stripes:
        for k in range(0, C, 64): d.rectangle([0, k + 20, C, k + 34], fill=accent)
    d.ellipse([70, 70, 186, 186], fill=accent); d.ellipse([92, 92, 164, 164], fill=(250, 240, 200))
    fake_text(d, 30, 200, 226, 240, (250, 250, 250), 5, seed)
    return grime(im, seed, 0.2)
foil_n = scan("Foil001", "NormalGL")
put(7, foil_print((230, 120, 20), (200, 30, 20), 8, False), foil_n, 0.5, 0.5)
put(8, foil_print((110, 40, 140), (200, 200, 210), 9, True), foil_n, 0.6, 0.55)

lab = Image.new("RGB", (C, C), (240, 244, 248)); d = ImageDraw.Draw(lab)
for x in range(C):
    y = 120 + 30 * np.sin(x / C * 2 * np.pi * 2)
    d.line([(x, y), (x, C)], fill=(40, 120, 200))
d.ellipse([90, 30, 166, 106], fill=(40, 120, 200)); fake_text(d, 30, 200, 226, 240, (250, 250, 250), 5, 11)
put(9, grime(lab, 12, 0.15), flat_normal(), 0, 0.5)
put(10, noise_tint(Image.new("RGB", (C, C), (178, 205, 214)), 0.15, 13), flat_normal(bumps=0.8, seed=13), 0, 0.85)

cup = Image.new("RGB", (C, C), (238, 236, 230)); d = ImageDraw.Draw(cup)
d.rectangle([0, 90, C, 166], fill=(120, 80, 50)); d.ellipse([100, 98, 156, 158], fill=(238, 236, 230)); d.ellipse([112, 110, 144, 146], fill=(60, 120, 70))
put(11, grime(cup, 14, 0.25), flat_normal(bumps=0.3, seed=14), 0, 0.25)
put(12, noise_tint(Image.new("RGB", (C, C), (190, 30, 25)), 0.1, 15), flat_normal(bumps=0.3, seed=15), 0, 0.55)
put(13, grime(noise_tint(Image.new("RGB", (C, C), (236, 236, 228)), 0.12, 16), 16, 0.3), flat_normal(bumps=1.5, seed=16), 0, 0.1)
bagc = np.array(scan("Plastic006", "Color"), float) * 0.6 + np.array([12, 16, 14]) * 0.4
put(14, Image.fromarray(np.clip(bagc, 0, 255).astype(np.uint8)), scan("Plastic006", "NormalGL"), 0, 0.7)
put(15, noise_tint(Image.new("RGB", (C, C), (38, 38, 40)), 0.15, 17), flat_normal(bumps=0.6, seed=17), 0, 0.3)

albedo.save(os.path.join(OUT, "litter_albedo.png")); normal.save(os.path.join(OUT, "litter_normal.png")); mask.save(os.path.join(OUT, "litter_mask.png"))
albedo.resize((512, 512)).save(os.path.join(OUT, "atlas_preview.png"))
print("ok")
