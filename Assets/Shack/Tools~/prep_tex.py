"""python prep_tex.py dl_dir props_dir out_root : textures for each prepped prop at 1024 px:
<key>_albedo.jpg, <key>_normal.jpg (OpenGL, as Unity wants), <key>_ms.png (R metallic, G occlusion, A smoothness:
Prop Fade reads _MetallicGlossMap R/A and _OcclusionMap G, so one map serves both)."""
import sys, os, json
from PIL import Image
dl, props, root = sys.argv[1:4]
dest = {'flashlight': 'Assets/Shack/Models', 'mug': 'Assets/Shack/Models'}
for key in os.listdir(props):
    j = json.load(open(os.path.join(props, key, key + '.json')))
    od = os.path.join(root, dest.get(key, 'Assets/Buildings/Furniture'), key); os.makedirs(od, exist_ok=True)
    src = os.path.join(dl, j['source'], 'textures')
    m = next(iter(j['materials'].values()), {})
    S = 1024 if key not in ('flashlight', 'mug') else 512
    if m.get('diff'):
        Image.open(os.path.join(src, m['diff'])).convert('RGB').resize((S, S), Image.LANCZOS).save(os.path.join(od, key + '_albedo.jpg'), quality=90)
        Image.open(os.path.join(src, m['nor'])).convert('RGB').resize((S, S), Image.LANCZOS).save(os.path.join(od, key + '_normal.jpg'), quality=92)
        arm = Image.open(os.path.join(src, m['arm'])).convert('RGB').resize((S, S), Image.LANCZOS)
        ao, rough, metal = arm.split()
        smooth = rough.point(lambda v: 255 - v)
        Image.merge('RGBA', (metal, ao, Image.new('L', (S, S), 0), smooth)).save(os.path.join(od, key + '_ms.png'))
    import shutil
    shutil.copy(os.path.join(props, key, key + '.fbx'), od)
    print(key, '->', od, os.listdir(od))
