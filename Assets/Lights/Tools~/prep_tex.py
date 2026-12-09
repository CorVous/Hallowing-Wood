# Resizes the Poly Haven maps for Assets/Lights/Textures and packs Unity Standard metal/smooth maps
# ("arm" R ao, G rough, B metal -> "_ms.png" R metal, G ao, B 0, A smoothness). Usage: python -I prep_tex.py <dl> <out>
import sys, os
from PIL import Image
DL, OUT = sys.argv[1], sys.argv[2]
os.makedirs(OUT, exist_ok=True)
for key, src, size in (("hurricane_lantern", "Lantern_01/textures/Lantern_01_brass", 1024), ("street_lamp", "street_lamp_01/textures/street_lamp_01", 1024)):
    base = os.path.join(DL, "polyhaven", "models", src)
    Image.open(base + "_diff_2k.jpg").convert("RGB").resize((size, size), Image.LANCZOS).save(os.path.join(OUT, key + "_albedo.jpg"), quality=92)
    Image.open(base + "_nor_gl_2k.jpg").convert("RGB").resize((size, size), Image.LANCZOS).save(os.path.join(OUT, key + "_normal.jpg"), quality=95)
    ao, rough, metal = Image.open(base + "_arm_2k.jpg").convert("RGB").resize((size, size), Image.LANCZOS).split()
    Image.merge("RGBA", (metal, ao, Image.new("L", (size, size), 0), rough.point(lambda v: 255 - v))).save(os.path.join(OUT, key + "_ms.png"))
    print(key)
