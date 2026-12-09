# Cassette labels (Campsite cassette tapes, 12-03): 512 x 192 PNG per tape, Caveat 600 (SIL OFL, Tools~/OFL.txt) in navy
# ink on cream paper, title on top, "Performer Year" below, a colour band near the bottom, a small "A" bottom right.
# Run: python -I make_labels.py   (reads tapes.csv beside it, writes ../Labels/tape_label_NN.png and tape_strip_NN.png)
import csv, os, random
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "..", "Labels")
FONT = os.path.join(HERE, "caveat-latin-600-normal.woff")
W, H = 512, 192
PAPER, INK = (0xEF, 0xE6, 0xCF), (0x1D, 0x2A, 0x52)

def hexc(s): s = s.lstrip("#"); return tuple(int(s[i:i + 2], 16) for i in (0, 2, 4))

def fit(draw, text, size, maxw):
    while size > 20:
        f = ImageFont.truetype(FONT, size)
        if draw.textlength(text, font=f) <= maxw: return f
        size -= 2
    return ImageFont.truetype(FONT, size)

def label(row):
    S = 2   # draw at 2x, scale down for smooth ink
    im = Image.new("RGB", (W * S, H * S), PAPER)
    d = ImageDraw.Draw(im)
    rnd = random.Random(int(row["n"]))
    # faint ruled lines like a real J-card label, and a slight paper mottle
    for y in (78, 128):
        d.line([(18 * S, y * S), ((W - 18) * S, y * S)], fill=(0xDC, 0xD2, 0xBA), width=S)
    for _ in range(900):
        x, y = rnd.randrange(W * S), rnd.randrange(H * S)
        c = rnd.randrange(-6, 4); d.point((x, y), fill=tuple(max(0, min(255, v + c)) for v in PAPER))
    tf = fit(d, row["title"], 64 * S, (W - 44) * S)
    d.text((22 * S, 72 * S), row["title"], font=tf, fill=INK, anchor="ls")
    pf = fit(d, row["performer_short"] + "  " + row["year"], 44 * S, (W - 120) * S)
    d.text((26 * S, 122 * S), row["performer_short"] + "  " + row["year"], font=pf, fill=INK, anchor="ls")
    d.rectangle([0, 146 * S, W * S, 168 * S], fill=hexc(row["band"]))
    af = ImageFont.truetype(FONT, 40 * S)
    d.text(((W - 22) * S, 140 * S), "A", font=af, fill=INK, anchor="rs")
    return im.resize((W, H), Image.LANCZOS)

# the strip for the cassette model's writing box (12-03, Poly Haven cassette: 79.6 x 11.4 mm, 7:1): "A" at the left, the
# title, "Performer Year" under it, the colour band along the bottom
SW, SH = 896, 128
def strip(row):
    S = 2
    im = Image.new("RGB", (SW * S, SH * S), PAPER)
    d = ImageDraw.Draw(im)
    rnd = random.Random(100 + int(row["n"]))
    for _ in range(1200):
        x, y = rnd.randrange(SW * S), rnd.randrange(SH * S)
        c = rnd.randrange(-6, 4); d.point((x, y), fill=tuple(max(0, min(255, v + c)) for v in PAPER))
    af = ImageFont.truetype(FONT, 76 * S)
    d.text((26 * S, 86 * S), "A", font=af, fill=INK, anchor="ls")
    d.line([(78 * S, 10 * S), (78 * S, 108 * S)], fill=(0xDC, 0xD2, 0xBA), width=2 * S)
    tf = fit(d, row["title"], 56 * S, (SW - 110) * S)
    d.text((96 * S, 54 * S), row["title"], font=tf, fill=INK, anchor="ls")
    pf = fit(d, row["performer_short"] + "  " + row["year"], 38 * S, (SW - 120) * S)
    d.text((100 * S, 98 * S), row["performer_short"] + "  " + row["year"], font=pf, fill=INK, anchor="ls")
    d.rectangle([0, 112 * S, SW * S, 124 * S], fill=hexc(row["band"]))
    return im.resize((SW, SH), Image.LANCZOS)

os.makedirs(OUT, exist_ok=True)
with open(os.path.join(HERE, "tapes.csv"), encoding="utf-8") as f:
    for row in csv.DictReader(f):
        p = os.path.join(OUT, "tape_label_%s.png" % row["n"])
        label(row).save(p, optimize=True)
        strip(row).save(os.path.join(OUT, "tape_strip_%s.png" % row["n"]), optimize=True)
        print(p)
