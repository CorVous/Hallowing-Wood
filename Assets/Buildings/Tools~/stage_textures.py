"""out/<name>/manifest.json -> stage/<name>/: FBX + per-material Unity Standard maps (max 2048):
<mat>_albedo.(jpg|png, png when alpha), <mat>_normal.png (OpenGL), <mat>_ms.png (R metal, G occlusion=1, A smoothness), materials.json."""
import json, os, glob, shutil, sys
from PIL import Image, ImageChops, ImageOps
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..'))
MAX = 2048

def load(p, mode):
    im = Image.open(p); im = im.convert(mode)
    if max(im.size) > MAX: im = im.resize((min(MAX, im.width), min(MAX, im.height)), Image.LANCZOS)
    return im

def safe(n): return ''.join(c if c.isalnum() or c in '_-' else '_' for c in n)

for mf in sorted(glob.glob(os.path.join(ROOT, 'out', '*', 'manifest.json'))):
    m = json.load(open(mf)); name = m['name']; od = os.path.join(ROOT, 'stage', name)
    shutil.rmtree(od, ignore_errors=True); os.makedirs(od)
    shutil.copy(os.path.join(os.path.dirname(mf), name + '.fbx'), od)
    mats = {}
    for mn, v in m['materials'].items():
        s = safe(mn); e = dict(color=v.get('color'), transparent=v.get('blend') == 'BLEND', metal=v.get('metal_v', 0), smooth=1 - v.get('rough_v', 0.5))
        if v.get('base'):
            im = load(v['base'], 'RGBA'); has_a = im.getextrema()[3][0] < 250
            if has_a: im.save(os.path.join(od, f'{s}_albedo.png')); e['albedo'] = f'{s}_albedo.png'
            else: im.convert('RGB').save(os.path.join(od, f'{s}_albedo.jpg'), quality=92); e['albedo'] = f'{s}_albedo.jpg'
            e['alpha_tex'] = has_a
        if v.get('normal') and 'Grass' not in os.path.basename(v['normal']):
            load(v['normal'], 'RGB').save(os.path.join(od, f'{s}_normal.png')); e['normal'] = f'{s}_normal.png'
        r, mt = v.get('rough'), v.get('metal')
        if r or mt:
            if r and r == mt:  # glTF packed: G roughness, B metal
                im = load(r, 'RGB'); _, g, b = im.split(); metal, rough = b, g
            else:
                size = load(r or mt, 'L').size
                rough = load(r, 'L') if r else Image.new('L', size, int(v.get('rough_v', 0.8) * 255))
                metal = load(mt, 'L').resize(rough.size) if mt else Image.new('L', rough.size, 0)
            sm = ImageOps.invert(rough)
            Image.merge('RGBA', (metal, Image.new('L', metal.size, 255), Image.new('L', metal.size, 0), sm)).save(os.path.join(od, f'{s}_ms.png')); e['ms'] = f'{s}_ms.png'
        mats[mn] = e
    lic = os.path.join(ROOT, 'dl', name, 'license.txt')
    if os.path.exists(lic): shutil.copy(lic, od)
    json.dump(dict(name=name, tris=m['tris'], size=m['size'], materials=mats), open(os.path.join(od, 'materials.json'), 'w'), indent=1)
    mb = sum(os.path.getsize(os.path.join(od, f)) for f in os.listdir(od)) / 1e6
    print(name, len(mats), 'mats', f'{mb:.1f} MB')
