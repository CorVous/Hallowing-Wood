"""Source 4K maps -> Unity: albedo 1K, normal 1K (glTF/OpenGL green, as Unity wants), and one 512 mask for Prop Fade:
R metallic (glTF B), G occlusion (glTF R), A smoothness (1 - glTF G roughness). Run: python -I prep_tex.py <draft dir>"""
import sys, os
from PIL import Image, ImageOps
R = sys.argv[1]; S = os.path.join(R, 'src'); O = os.path.join(R, 'stage', 'Textures')
alb = Image.open(os.path.join(S, 'img0.jpg')).convert('RGB').resize((1024, 1024), Image.LANCZOS); alb.save(os.path.join(O, 'cooler_albedo.png'))
nrm = Image.open(os.path.join(S, 'img2.png')).convert('RGB').resize((1024, 1024), Image.LANCZOS); nrm.save(os.path.join(O, 'cooler_normal.png'))
orm = Image.open(os.path.join(S, 'img1.png')).convert('RGB').resize((512, 512), Image.LANCZOS)
ao, rough, metal = orm.split()
for n, c in (('ao', ao), ('rough', rough), ('metal', metal)): print(n, 'min/max', c.getextrema(), 'mean', sum(c.getdata()) / (512 * 512))
Image.merge('RGBA', (metal, ao, Image.new('L', (512, 512), 0), ImageOps.invert(rough))).save(os.path.join(O, 'cooler_ms.png'))
