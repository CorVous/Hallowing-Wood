# Bucket soil textures (R6Cart, 12-03): Poly Haven farm_soil (CC0, 2k diff + nor_gl from cc0.cor.home) -> 1k albedo/normal in
# Textures/, and Generated/soil_crumbs.png, a 2x2 sheet of soil crumbs (blob alpha, colour cut from the albedo) for the
# pour/dig particles. Usage: python soil_textures.py <dir with farm_soil_diff_2k.jpg, farm_soil_nor_gl_2k.jpg> <Unity folder>
import sys, math, random
from PIL import Image, ImageFilter
src, out = sys.argv[1], sys.argv[2]
tex = out + "/Assets/CampfireTent/Textures/"; gen = out + "/Assets/CampfireTent/Generated/"
import os; os.makedirs(tex, exist_ok=True); os.makedirs(gen, exist_ok=True)
d = Image.open(src + "/farm_soil_diff_2k.jpg").convert("RGB")
d.resize((1024,1024), Image.LANCZOS).save(tex + "farm_soil_albedo.jpg", quality=92)
Image.open(src + "/farm_soil_nor_gl_2k.jpg").convert("RGB").resize((1024,1024), Image.LANCZOS).save(tex + "farm_soil_normal.jpg", quality=95)
# particle sheet: 2x2 soil crumbs (irregular blobs with soil colour), alpha cut-out with a soft edge, 256 px
random.seed(7)
S = 256; C = S // 2
img = Image.new("RGBA", (S, S), (0,0,0,0))
small = d.resize((512,512), Image.LANCZOS)
for cell in range(4):
    ox, oy = (cell % 2) * C, (cell // 2) * C
    harm = [(random.uniform(0.05,0.14), random.uniform(0,6.28), k) for k in (2,3,4)]
    sx, sy = random.randint(0, 512-C), random.randint(0, 512-C)
    for y in range(C):
        for x in range(C):
            dx, dy = (x - C/2) / (C*0.42), (y - C/2) / (C*0.42)
            r = math.hypot(dx, dy); a = math.atan2(dy, dx)
            edge = 1.0 + sum(amp*math.sin(k*a+ph) for amp,ph,k in harm) * 0.6
            v = (edge - r) / 0.08
            al = max(0.0, min(1.0, v))
            if al <= 0: continue
            rr, gg, bb = small.getpixel((sx + x, sy + y))
            shade = 0.75 + 0.35 * max(0.0, min(1.0, (dx*-0.6 + dy*-0.8) * 0.5 + 0.5))   # lit from the top left
            img.putpixel((ox+x, oy+y), (min(255,int(rr*shade)), min(255,int(gg*shade)), min(255,int(bb*shade)), int(al*255)))
img.save(gen + "soil_crumbs.png")
print("ok")
