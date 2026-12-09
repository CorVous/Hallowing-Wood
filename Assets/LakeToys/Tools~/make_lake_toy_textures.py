# Lake toy textures (PIL), after make_lake_toys.py:
#   python make_lake_toy_textures.py <dl dir> <out dir>
# lake_duck_albedo.png 512 and lake_duck_normal.png 256 (OpenGL) from Poly Haven's rubber_duck_toy 2k maps;
# lake_sailboat_albedo.png 256 from Kenney's Watercraft Kit colormap; lake_ball_albedo.png 64: a 4 x 4 palette of the
# KayKit ball's four material colours (read from laketoys_report.json, linear -> sRGB), 16 px swatches.
import sys, os, json
from PIL import Image
DL, OUT = sys.argv[1:3]
Image.open(os.path.join(DL, "ph/rubber_duck_toy/textures/rubber_duck_toy_diff_2k.jpg")).convert("RGB").resize((512, 512), Image.LANCZOS).save(os.path.join(OUT, "lake_duck_albedo.png"))
Image.open(os.path.join(DL, "ph/rubber_duck_toy/textures/rubber_duck_toy_nor_gl_2k.jpg")).convert("RGB").resize((256, 256), Image.LANCZOS).save(os.path.join(OUT, "lake_duck_normal.png"))
Image.open(os.path.join(DL, "kenney-watercraft-kit/Models/GLB format/Textures/colormap.png")).convert("RGB").resize((256, 256), Image.NEAREST).save(os.path.join(OUT, "lake_sailboat_albedo.png"))
cols = json.load(open(os.path.join(OUT, "laketoys_report.json")))["lake_ball"]["palette_srgb_linear"]
def srgb(c): return int(round(255 * (12.92 * c if c <= 0.0031308 else 1.055 * c ** (1 / 2.4) - 0.055)))
im = Image.new("RGB", (64, 64), (255, 255, 255))
for k in range(16):
    c = cols[k] if k < len(cols) else (1, 1, 1)
    col = tuple(srgb(max(0.0, min(1.0, x))) for x in c[:3])
    x0, y0 = (k % 4) * 16, (k // 4) * 16
    for y in range(y0, y0 + 16):
        for x in range(x0, x0 + 16): im.putpixel((x, y), col)
im.save(os.path.join(OUT, "lake_ball_albedo.png"))
print("textures done")
