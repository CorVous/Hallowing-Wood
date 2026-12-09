"""python pack_beds.py out_dir assets_root : the baked maps of each bed -> Assets/Buildings/Furniture/<key>/:
<key>_albedo.jpg, <key>_normal.jpg (OpenGL, as Unity wants), <key>_ms.png (R metallic, G occlusion, A smoothness:
Campsite/Prop Fade reads _MetallicGlossMap R/A and _OcclusionMap G), <key>.fbx. 1024 px."""
import sys, os, shutil
from PIL import Image
out, root = sys.argv[1:3]
for key in ['bed_iron', 'bed_bunk', 'bed_pallet', 'bed_log', 'bed_cot']:
    s = os.path.join(out, key); d = os.path.join(root, 'Assets/Buildings/Furniture', key); os.makedirs(d, exist_ok=True)
    Image.open(os.path.join(s, key + '_albedo.png')).convert('RGB').save(os.path.join(d, key + '_albedo.jpg'), quality=90)
    Image.open(os.path.join(s, key + '_normal.png')).convert('RGB').save(os.path.join(d, key + '_normal.jpg'), quality=92)
    rough = Image.open(os.path.join(s, key + '_rough.png')).convert('L')
    ao = Image.open(os.path.join(s, key + '_ao.png')).convert('L')
    metal = Image.open(os.path.join(s, key + '_metal.png')).convert('L')
    smooth = rough.point(lambda v: 255 - v)
    ao = ao.point(lambda v: int(64 + v * 191 / 255))          # soften the baked AO a little (Prop Fade multiplies it in)
    Image.merge('RGBA', (metal, ao, Image.new('L', rough.size, 0), smooth)).save(os.path.join(d, key + '_ms.png'))
    shutil.copy(os.path.join(s, key + '.fbx'), d)
    print(key, sorted(os.listdir(d)), rough.size)
