# Textures for the dig-box toys (R9Boxes). Python 3 + PIL:
#   python -I make_r17_toy_textures.py <elephant textures dir> <holiday_bits_texture.png> <outdir>
#   toy_elephant_albedo.png / toy_elephant_normal.png   Poly Haven 2k maps (diff, nor_gl) down to 512
#   toy_train_albedo.png      the KayKit Holiday Bits atlas at 512, its paint faded (an old painted wooden toy)
#   toy_rocket_albedo.png     4 x 4 swatch palette (128 px): faded tin-toy red, cream, navy, red
#   toy_peg_albedo.png        4 x 4 swatch palette (128 px): beech, blue, red, dark brown
import sys, os
from PIL import Image, ImageEnhance

eleDir, atlas, out = sys.argv[1:4]
os.makedirs(out, exist_ok=True)

Image.open(os.path.join(eleDir, "carved_wooden_elephant_diff_2k.jpg")).convert("RGB").resize((512, 512), Image.LANCZOS) \
    .save(os.path.join(out, "toy_elephant_albedo.png"))
Image.open(os.path.join(eleDir, "carved_wooden_elephant_nor_gl_2k.jpg")).convert("RGB").resize((512, 512), Image.LANCZOS) \
    .save(os.path.join(out, "toy_elephant_normal.png"))

a = Image.open(atlas).convert("RGB").resize((512, 512), Image.LANCZOS)
a = ImageEnhance.Color(a).enhance(0.72)              # faded paint
a = ImageEnhance.Brightness(a).enhance(0.9)
r, g, b = a.split()
a = Image.merge("RGB", (r.point(lambda v: min(255, int(v * 1.02))), g.point(lambda v: int(v * 0.97)), b.point(lambda v: int(v * 0.86))))
a.save(os.path.join(out, "toy_train_albedo.png"))

def palette(cols, name):
    im = Image.new("RGB", (128, 128), cols[0])
    for k, c in enumerate(cols):
        x, y = (k % 4) * 32, (k // 4) * 32
        im.paste(c, (x, y, x + 32, y + 32))
    im.save(os.path.join(out, name))

palette([(176, 38, 30), (229, 214, 176), (30, 42, 84), (160, 30, 24)], "toy_rocket_albedo.png")
palette([(214, 176, 128), (52, 86, 150), (170, 40, 32), (48, 34, 26)], "toy_peg_albedo.png")
print("ok")
