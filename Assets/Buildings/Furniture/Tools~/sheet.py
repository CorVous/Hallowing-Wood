"""python sheet.py out_dir pier_thumb dest.png : contact sheet of the five new beds (Blender renders of the baked FBX
look) + the pier cabin's day bed (kept), with cabin, look and source under each."""
import sys, os
from PIL import Image, ImageDraw, ImageFont
out, pier, dest = sys.argv[1:4]
F = lambda s: ImageFont.truetype('C:/Windows/Fonts/segoeui.ttf', s)
FB = lambda s: ImageFont.truetype('C:/Windows/Fonts/segoeuib.ttf', s)
cells = [
 ('bed_iron', 'Maintenance shed: iron bedstead', 'Rusty iron frame, ticking mattress, grey herringbone army blanket', 'Frame: Poly Haven "Old Bed Frame" by Luca B (CC0). Bedding made here, CC0 textures'),
 ('bed_bunk', 'Ranger cabin: bunk bed', 'Stained pine, end ladder, red check and olive fleece blankets', 'Made here (Blender), Poly Haven + ambientCG CC0 textures'),
 ('bed_pallet', 'Old hut: mattress on a low plank frame', 'Weathered boards, hessian straw tick, crumpled brown tartan', 'Made here (Blender), Poly Haven CC0 textures'),
 ('bed_log', 'Trail cabin (caretaker): log bed', 'Peeled-log frame, teal plaid wool blanket, cream sheet', 'Made here (Blender), Poly Haven CC0 textures'),
 ('bed_cot', 'Moss hut: camp cot', 'Folding cot, olive canvas, folded green windowpane blanket', 'Made here (Blender), Poly Haven + ambientCG CC0 textures'),
 (None, 'Pier cabin: day bed (kept, unchanged)', 'Cor: keep the pier bed', 'Poly Haven "Vintage Day Bed" by Aron Łyczek (CC0)'),
]
W, H, CAP = 640, 480, 96
sheet = Image.new('RGB', (W * 3, (H + CAP) * 2 + 70), (246, 243, 238)); d = ImageDraw.Draw(sheet)
d.text((20, 18), 'Round 32: a different bed in five cabins', font=FB(30), fill=(40, 36, 30))
for i, (key, title, look, src) in enumerate(cells):
    x, y = (i % 3) * W, 70 + (i // 3) * (H + CAP)
    im = Image.open(os.path.join(out, key, key + '_thumb.png')) if key else Image.open(pier).convert('RGBA')
    if not key:
        bg = Image.new('RGB', (W, H), (214, 208, 200)); s = min(W / im.width, H / im.height) * 0.9
        im = im.resize((int(im.width * s), int(im.height * s))); bg.paste(im, ((W - im.width) // 2, (H - im.height) // 2), im); im = bg
    sheet.paste(im.convert('RGB').resize((W, H)), (x, y))
    d.text((x + 14, y + H + 8), title, font=FB(22), fill=(40, 36, 30))
    d.text((x + 14, y + H + 40), look, font=F(17), fill=(70, 64, 56))
    d.text((x + 14, y + H + 64), src, font=F(15), fill=(110, 100, 90))
sheet.save(dest); print(dest, sheet.size)
