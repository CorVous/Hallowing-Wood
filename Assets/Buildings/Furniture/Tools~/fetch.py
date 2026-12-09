"""python fetch.py index_dir dl_dir : downloads the chosen CC0 items from cc0.cor.home (each into its own folder)."""
import json, os, sys, urllib.request, urllib.parse
IDX, DL = sys.argv[1], sys.argv[2]
PH_MODELS = ['old_bed_frame']
PH_TEX = ['poly_wool_herringbone', 'fabric_pattern_07', 'knitted_fleece', 'wool_boucle', 'hessian_230', 'curly_teddy_checkered',
          'fabric_pattern_05', 'rough_linen', 'cotton_jersey', 'terlenka', 'stained_pine', 'japanese_sycamore', 'rough_wood', 'oak_veneer_01']
ACG = ['Fabric005', 'Fabric006']
def get(path, dest):
    os.makedirs(os.path.dirname(dest), exist_ok=True)
    if os.path.exists(dest): return
    url = 'http://cc0.cor.home/' + '/'.join(urllib.parse.quote(s) for s in path.split('/'))
    urllib.request.urlretrieve(url, dest)
def items(f):
    d = json.load(open(os.path.join(IDX, f), encoding='utf-8')); return d['items'] if isinstance(d, dict) else d
rec = {}
for it in items('ph_models.json') + items('ph_tex.json'):
    rec[it['id'].split('/')[-1]] = it
for it in items('acg.json'):
    rec[it['id'].split('/')[-1]] = it
for key in PH_MODELS + PH_TEX + ACG:
    it = rec.get(key)
    if it is None: print('MISSING', key); continue
    fmt = it['formats'].get('gltf') or it['formats'].get('mtlx')
    files = [fmt['file']] + fmt.get('deps', [])
    if key in PH_TEX or key in ACG:   # only the maps we use (+ the gltf/mtlx for reference)
        files = [f for f in files if any(s in f.lower() for s in ('_diff_', '_col_', '_nor_gl_', '_rough_', '_arm_', '_color', '_normalgl', '_roughness', '.gltf', '.mtlx', '_ambientocclusion'))]
    for f in files:
        get(f, os.path.join(DL, key, os.path.basename(f)))
    json.dump({k: it.get(k) for k in ('id', 'name', 'url', 'authors', 'size', 'resolution')}, open(os.path.join(DL, key, 'record.json'), 'w'), indent=1)
    print(key, len(files), 'files')
