# Parody labels (Cor 12-03: "we can use the branded ones, just spoof the name"). PIL + numpy.
#   python -I spoof_labels.py <img dir> <font dir> <out dir>
import sys, os, math
import numpy as np
from PIL import Image, ImageDraw, ImageFont, ImageFilter
IMG, FONTS, OUT = sys.argv[1:4]
os.makedirs(OUT, exist_ok=True)
def F(name, size): return ImageFont.truetype(os.path.join(FONTS, name), size)

def text_img(txt, font, fill, pad=8):
    d = ImageDraw.Draw(Image.new("L", (1, 1)))
    l, t, r, b = d.textbbox((0, 0), txt, font=font)
    im = Image.new("RGBA", (r - l + 2 * pad, b - t + 2 * pad), (0, 0, 0, 0))
    ImageDraw.Draw(im).text((pad - l, pad - t), txt, font=font, fill=fill)
    return im.crop(im.getbbox())

def fit_paste(dst, im, box):
    """stretch `im` into box (x0, y0, x1, y1)"""
    x0, y0, x1, y1 = box
    im = im.resize((x1 - x0, y1 - y0), Image.LANCZOS)
    dst.alpha_composite(im, (x0, y0))

def fill_mask(rgba, mask, color, grow=3):
    m = Image.fromarray((mask * 255).astype(np.uint8)).filter(ImageFilter.MaxFilter(2 * grow + 1))
    a = np.array(rgba); mm = np.array(m) > 0
    a[mm, :3] = color
    return Image.fromarray(a), mm

# ------------------------------------------------------------------------------------------------- the diamond label
def tobasko():
    src = Image.open(os.path.join(IMG, "TabascoSauce_Efralo__Tabasco_Logo.png")).convert("RGBA")
    a = np.array(src).astype(int); r, g, b, al = a[..., 0], a[..., 1], a[..., 2], a[..., 3]
    H, W = al.shape; cx = cy = 1055
    yy, xx = np.mgrid[0:H, 0:W]; rad = np.hypot(xx - cx, yy - cy)
    green = (g - r > 40) & (g > b - 10) & (al > 0)
    gcol = tuple(int(v) for v in np.median(a[(g - r > 80) & (al > 200)][:, :3], 0))
    rcol = tuple(int(v) for v in np.median(a[(r - g > 120) & (al > 200)][:, :3], 0))
    m_green = green & (yy < 1182)
    m_red = (r - g > 40) & (rad < 366) & (yy < 872) & (yy > 690)
    im, _ = fill_mask(src, m_green | m_red, (255, 255, 255))
    # keep the label's own alpha (fill only recoloured)
    out = np.array(im); out[..., 3] = al; im = Image.fromarray(out.astype(np.uint8))
    # the wordmark
    wm = text_img("TOBASKO", F("Lato-Bold.ttf", 400), gcol + (255,))
    fit_paste(im, wm, (395, 925, 1720, 1168))
    # the arc: "McHOSHI & CO." over the inner ring
    f = F("Lato-Bold.ttf", 150); txt = "McHOSHI & CO."
    widths = [ImageDraw.Draw(Image.new("L", (1, 1))).textlength(ch, font=f) for ch in txt]
    R = 398.0; total = sum(widths); span = math.radians(140); k = span / (total / R)   # letter-space to fill the span
    ang = math.pi / 2 + span / 2
    for ch, w in zip(txt, widths):
        da = (w / R) * k
        mid = ang - da / 2
        if ch != " ":
            gi = Image.new("RGBA", (260, 260), (0, 0, 0, 0))
            ImageDraw.Draw(gi).text((130, 130), ch, font=f, fill=gcol + (255,), anchor="ms")
            gi = gi.rotate(math.degrees(mid - math.pi / 2), resample=Image.BICUBIC, center=(130, 130))
            px, py = cx + R * math.cos(mid), cy - R * math.sin(mid)
            im.alpha_composite(gi, (int(round(px - 130)), int(round(py - 130))))
        ang -= da
    # the place line under it
    d = ImageDraw.Draw(im)
    d.text((cx, 770), "BEAR LAKE", font=F("Lato-Bold.ttf", 62), fill=rcol + (255,), anchor="mm")
    d.text((cx, 838), "CAMP", font=F("Lato-Bold.ttf", 62), fill=rcol + (255,), anchor="mm")
    im.save(os.path.join(OUT, "tobasko_label.png"))
    # the neck tag: dark green with the repeated name, as the original
    tag = Image.open(os.path.join(IMG, "TabascoSauce_Efralo__Tag_01-02.jpg")).convert("RGB")
    ta = np.array(tag).astype(int)
    base = tuple(int(v) for v in np.median(ta.reshape(-1, 3), 0))
    ink = tuple(int(v) for v in np.percentile(ta.reshape(-1, 3), 0.5, axis=0))
    t2 = Image.new("RGBA", tag.size, base + (255,))
    for k2 in range(6):
        blk = Image.new("RGBA", (900, 300), (0, 0, 0, 0)); dd = ImageDraw.Draw(blk)
        dd.text((450, 120), "TOBASKO", font=F("RobotoSlab-Bold.ttf", 150), fill=ink + (255,), anchor="mm")
        dd.text((470, 215), "PEPPER SAUCE", font=F("Lato-Bold.ttf", 58), fill=ink + (255,), anchor="mm")
        blk = blk.rotate(33, resample=Image.BICUBIC, expand=True)
        cxk, cyk = 383 + 383 * k2, 833
        t2.alpha_composite(blk, (cxk - blk.width // 2, cyk - blk.height // 2))
    t2.convert("RGB").save(os.path.join(OUT, "tobasko_tag.png"))

# ------------------------------------------------------------------------------------------------- the mustard photo label
def flinchs():
    src = Image.open([os.path.join(IMG, f) for f in os.listdir(IMG) if f.startswith("mustard__")][0]).convert("RGBA")
    src = src.resize((1024, 1024), Image.LANCZOS)
    s = 1024 / 450
    a = np.array(src).astype(int); r, g, b = a[..., 0], a[..., 1], a[..., 2]
    yy, xx = np.mgrid[0:1024, 0:1024]
    box = (xx > 158 * s) & (xx < 300 * s) & (yy > 158 * s) & (yy < 243 * s)
    red = (r > 150) & (g < 110) & (b < 90) & (r - g > 90)
    flag = box & red
    fcol = tuple(int(v) for v in np.median(a[flag][:, :3], 0))
    # the flag's own outline: red closed over its lettering (dilate, then erode as much), never past the box
    rm = Image.fromarray((flag * 255).astype(np.uint8))
    hull = np.array(rm.filter(ImageFilter.MaxFilter(41)).filter(ImageFilter.MinFilter(41))) > 0
    hull &= box
    # refill it with the flag's own shading: a normalized blur of the red pixels only
    from PIL import ImageFilter as IF
    num = np.zeros_like(a[..., :3], dtype=np.float64)
    for c in range(3):
        ch = Image.fromarray(np.where(flag, a[..., c], 0).astype(np.uint8)).filter(IF.GaussianBlur(14))
        num[..., c] = np.array(ch, dtype=np.float64)
    den = np.array(Image.fromarray((flag * 255).astype(np.uint8)).filter(IF.GaussianBlur(14)), dtype=np.float64) / 255
    shade = np.where(den[..., None] > 0.05, num / np.maximum(den[..., None], 1e-3), np.array(fcol))
    ia = np.array(src)
    soft = np.array(Image.fromarray((hull * 255).astype(np.uint8)).filter(IF.GaussianBlur(1.2)), dtype=np.float64)[..., None] / 255
    ia[..., :3] = (ia[..., :3] * (1 - soft) + np.clip(shade, 0, 255) * soft).astype(np.uint8)
    im = Image.fromarray(ia)
    shadow = (110, 20, 20, 255)
    w = text_img("Flinch's", F("RobotoSlab-Bold.ttf", 200), (255, 255, 255, 255))
    w = w.transform(w.size, Image.AFFINE, (1, 0.22, -0.11 * w.height, 0, 1, 0), resample=Image.BICUBIC)
    sh = text_img("Flinch's", F("RobotoSlab-Bold.ttf", 200), shadow)
    sh = sh.transform(sh.size, Image.AFFINE, (1, 0.22, -0.11 * sh.height, 0, 1, 0), resample=Image.BICUBIC)
    bx = (int(166 * s), int(180 * s), int(276 * s), int(211 * s))
    fit_paste(im, sh, (bx[0] + 5, bx[1] + 5, bx[2] + 5, bx[3] + 5)); fit_paste(im, w, bx)
    sm = text_img("Since 1994", F("Lato-Bold.ttf", 60), (255, 255, 255, 255))
    fit_paste(im, sm, (int(228 * s), int(214 * s), int(268 * s), int(223 * s)))
    im.convert("RGB").save(os.path.join(OUT, "flinchs_label.png"))

# ------------------------------------------------------------------------------------------------- the glass ketchup
def heinous():
    src = Image.open(os.path.join(IMG, "ketchup__center.png")).convert("RGBA")
    a = np.array(src).astype(int); r, g, b = a[..., 0], a[..., 1], a[..., 2]
    W, H = src.size; s = W / 800
    yy, xx = np.mgrid[0:H, 0:W]
    box = (xx > 225 * s) & (xx < 560 * s) & (yy > 72 * s) & (yy < 122 * s)
    dark = box & (r < 120)
    bg = tuple(int(v) for v in np.median(a[box & ~dark][:, :3], 0))
    im, _ = fill_mask(src, dark, bg, grow=2)
    t = text_img("Heinous Tomato Ketchup", F("Lato-Bold.ttf", 120), (0, 0, 0, 255))
    hh = int(38 * s); ww = int(t.width * hh / t.height)
    x0 = (W - ww) // 2; y0 = int(80 * s)
    fit_paste(im, t, (x0, y0, x0 + ww, y0 + hh))
    im.convert("RGB").save(os.path.join(OUT, "heinous_center.png"))
    Image.open(os.path.join(IMG, "ketchup__top.png")).convert("RGB").save(os.path.join(OUT, "heinous_top.png"))

tobasko(); flinchs(); heinous()
print("done")
