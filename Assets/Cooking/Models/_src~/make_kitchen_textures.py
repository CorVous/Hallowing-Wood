# Textures for the picnic-table kitchen bits of Cor's 12-02 VR notes #13 (rice cooker, rice paddle, cooked rice).
# Run with plain Python 3 (PIL + numpy):  python -I make_kitchen_textures.py <out food dir>
#   food/rice/rice_albedo.png              512 px cooked rice: packed grains drawn from noise (tiles)
#   food/ricecooker/ricecooker_albedo.png  512 px, 2x2 quadrants (same layout as make_food_textures.py):
#     0 top-left cream plastic shell, 1 top-right dark grey plastic, 2 bottom-left brushed steel (inner pot),
#     3 bottom-right front panel (cream, dark window, two lamps, a round button; no lettering)
# Everything is drawn here (no photos, no AI).
import sys, os, math
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

OUT = sys.argv[1]
S = 512; H = S // 2
rng = np.random.default_rng(31)

def save(img, food, kind="albedo"):
    d = os.path.join(OUT, food); os.makedirs(d, exist_ok=True)
    p = os.path.join(d, food + "_" + kind + ".png"); img.save(p); print("TEX", p, img.size)

def value_noise(n, cells, seed):
    r = np.random.default_rng(seed)
    g = r.random((cells + 1, cells + 1)); g[-1, :] = g[0, :]; g[:, -1] = g[:, 0]
    x = np.linspace(0, cells, n, endpoint=False)
    i = x.astype(int); f = x - i; f = f * f * (3 - 2 * f)
    a = g[i][:, i]; b = g[i][:, i + 1]; c = g[i + 1][:, i]; d = g[i + 1][:, i + 1]
    fx = f[None, :]; fy = f[:, None]
    return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy

def fbm(n, seed, octaves=4, base=4):
    t = np.zeros((n, n)); amp = 1.0; tot = 0
    for o in range(octaves):
        t += amp * value_noise(n, base * 2 ** o, seed + o); tot += amp; amp *= 0.5
    return t / tot

def to_img(a): return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8), "RGB")

# ---- cooked rice: overlapping glossy grains, each a shaded ellipse, drawn three times over so it tiles ----------------
def rice():
    base = np.ones((S, S, 3)) * np.array([214, 209, 194])
    img = to_img(base * (0.85 + 0.15 * fbm(S, 3)[..., None]))
    r = np.random.default_rng(7)
    for layer in range(3):
        for _ in range(1500):
            cx, cy = r.uniform(0, S), r.uniform(0, S)
            L, W, a = r.uniform(20, 28), r.uniform(8.5, 11), r.uniform(0, math.pi)
            shade = r.uniform(0.9, 1.04)
            g = Image.new("L", (40, 40), 0); dg = ImageDraw.Draw(g)
            # the grain: an ellipse, lighter toward its upper-left (a soft highlight), a darker rim
            dg.ellipse((20 - L / 2, 20 - W / 2, 20 + L / 2, 20 + W / 2), fill=255)
            g = g.rotate(math.degrees(a), resample=Image.BICUBIC)
            hl = Image.new("L", (40, 40), 0); dh = ImageDraw.Draw(hl)
            dh.ellipse((20 - L / 2.6, 20 - W / 3.2 - 1, 20 + L / 2.6, 20 + W / 3.2 - 1), fill=255)
            hl = hl.rotate(math.degrees(a), resample=Image.BICUBIC).filter(ImageFilter.GaussianBlur(2))
            col = np.array([238, 234, 222]) * shade
            for ox in (-S, 0, S):
                for oy in (-S, 0, S):
                    x0, y0 = int(cx - 20 + ox), int(cy - 20 + oy)
                    if x0 > S or y0 > S or x0 < -40 or y0 < -40: continue
                    rim = Image.new("RGB", (40, 40), tuple(int(c * 0.9) for c in col))
                    img.paste(rim, (x0, y0), g.filter(ImageFilter.MaxFilter(3)) if layer == 2 else g)
                    body = Image.new("RGB", (40, 40), tuple(int(c) for c in col))
                    img.paste(body, (x0, y0), g.filter(ImageFilter.MinFilter(3)))
                    img.paste(Image.new("RGB", (40, 40), (252, 250, 244)), (x0, y0), hl.point(lambda v: v * 0.55))
    save(img.filter(ImageFilter.SMOOTH), "rice")

# ---- rice cooker atlas -------------------------------------------------------------------------------------------------
def cooker():
    img = Image.new("RGB", (S, S)); d = ImageDraw.Draw(img)
    n = fbm(H, 11)[..., None]
    q0 = to_img(np.array([236, 230, 214]) * (0.96 + 0.05 * n))            # cream shell
    q1 = to_img(np.array([58, 58, 60]) * (0.92 + 0.12 * n))                 # dark grey plastic
    streak = np.tile(value_noise(H, 64, 5)[:1, :], (H, 1)) * 0.6 + 0.4 * fbm(H, 9, base=8)
    q2 = to_img(np.array([178, 180, 182]) * (0.85 + 0.2 * streak[..., None]))   # brushed steel
    img.paste(q0, (0, 0)); img.paste(q1, (H, 0)); img.paste(q2, (0, H))
    # front panel: cream, a dark rounded window with two lamps, a big round button under it
    img.paste(q0, (H, H))
    d.rounded_rectangle((H + 40, H + 30, S - 40, H + 120), radius=18, fill=(46, 48, 52))
    d.ellipse((H + 70, H + 62, H + 96, H + 88), fill=(240, 150, 40))     # cook lamp
    d.ellipse((S - 96, H + 62, S - 70, H + 88), fill=(110, 200, 90))     # warm lamp
    d.ellipse((H + 88, H + 140, S - 88, S - 36), fill=(64, 64, 68))
    d.ellipse((H + 98, H + 150, S - 98, S - 46), fill=(92, 92, 98))
    save(img, "ricecooker")

os.makedirs(OUT, exist_ok=True)
rice(); cooker()
