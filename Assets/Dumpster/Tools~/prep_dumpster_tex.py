# Textures: system python (Blender has no PIL): python prep_dumpster_tex.py
import os
from PIL import Image, ImageChops
here = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'src'); out = os.path.join(here, '..', 'stage')
S = 1024
def L(n): return Image.open(os.path.join(here, 'Dumpster_Material_' + n + '.png'))
base = L('BaseColor').convert('RGB')
# stickers (in the 2048 map): patch each with the paint just beside it
for (x0, y0, x1, y1, dx, dy) in [(1806, 806, 1892, 920, 0, -130), (1866, 1880, 1942, 1996, 0, -130)]:
    base.paste(base.crop((x0 + dx, y0 + dy, x1 + dx, y1 + dy)), (x0, y0))
ao = L('AO').convert('L')
alb = ImageChops.multiply(base, Image.merge('RGB', (ao, ao, ao))).resize((S, S), Image.LANCZOS)
alb.save(os.path.join(out, 'Textures', 'dumpster_albedo.png'))
L('Normal').convert('RGB').resize((S, S), Image.LANCZOS).save(os.path.join(out, 'Textures', 'dumpster_normal.png'))
rough = L('Roughness').convert('L').resize((S // 2, S // 2), Image.LANCZOS)
aos = ao.resize((S // 2, S // 2), Image.LANCZOS)
Image.merge('RGBA', (Image.new('L', (S // 2, S // 2), 0), aos, Image.new('L', (S // 2, S // 2), 0), rough.point(lambda v: 255 - v))).save(os.path.join(out, 'Textures', 'dumpster_ms.png'))
print('done')
