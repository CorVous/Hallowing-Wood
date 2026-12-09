"""Paint the credits and the campground notice onto the info kiosk's two board panels.
The kiosk's texture is mirrored left-right on the model, so each panel is drawn upright and then flipped
(the credits side left-right, the notice side top-bottom).
in:  stage/30_info_kiosk/ParkSign01_albedo.jpg   out: <Unity>/Assets/Buildings/Models/30_info_kiosk/ParkSign01_albedo.jpg"""
import os
from PIL import Image, ImageDraw, ImageFont, ImageOps
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..'))
SRC = os.path.join(ROOT, 'stage', '30_info_kiosk', 'ParkSign01_albedo.jpg')
import sys
DST = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, '..', 'Unity', 'Assets', 'Buildings', 'Models', '30_info_kiosk', 'ParkSign01_albedo.jpg')
COLLAGE = (35, 1475, 577, 2015)   # faces the shuttle stop
MAP = (598, 1585, 1090, 2040)     # the other side
F = lambda n, s: ImageFont.truetype('C:/Windows/Fonts/' + n, s)
PAPER, INK, GREEN, BROWN = (236, 228, 206), (40, 34, 26), (46, 74, 50), (98, 64, 36)

def panel(box, lines, flip=ImageOps.mirror, margin=22, k=1.0):
    w, h = box[2] - box[0], box[3] - box[1]
    im = Image.new('RGB', (w, h), PAPER); d = ImageDraw.Draw(im)
    d.rectangle([4, 4, w - 5, h - 5], outline=GREEN, width=5)
    y = 16
    for kind, text in lines:
        font = {'title': F('georgiab.ttf', int(34 * k)), 'head': F('arialbd.ttf', int(21 * k)), 'body': F('arial.ttf', int(19 * k)), 'small': F('arial.ttf', int(16 * k)), 'gap': None}[kind]
        if font is None: y += int(10 * k); continue
        col = GREEN if kind in ('title', 'head') else INK
        for part in wrap(d, text, font, w - 2 * margin - 4):
            tw = d.textlength(part, font=font)
            x = (w - tw) / 2 if kind == 'title' else margin
            d.text((x, y), part, font=font, fill=col); y += font.size + 6
        if kind == 'title': d.line([(30, y + 2), (w - 30, y + 2)], fill=BROWN, width=3); y += 14
    assert y < h, f'panel overflow {y} > {h}'
    return flip(im)

def wrap(d, text, font, maxw):
    out, cur = [], ''
    for wd in text.split():
        t = (cur + ' ' + wd).strip()
        if d.textlength(t, font=font) <= maxw or not cur: cur = t
        else: out.append(cur); cur = wd
    return out + [cur]

credits = [('title', 'Credits & Thanks'),
    ('head', '3D models, CC BY 4.0'),
    ('body', 'Shuttle bus: "Transit Bus | One Service Door" by KurtisC (Blend Swap)'),
    ('body', 'Ranger cabin: "Scandinavian Log Cabin" by rivetech'),
    ('body', 'Sheds: "Worn Shed PBR Game-Ready" and "Old Wooden Shed" by donnichols'),
    ('body', 'Old hut: "Abandoned Hut" by Rafael Rodrigues'),
    ('body', 'Outhouse: "Superstar Outhouse" by Invisiprim'),
    ('body', 'This kiosk: "State Forest Information Kiosk" by Edward Gonzalez-Tennant'),
    ('body', 'Trail huts: "Wooden Cabin" + "Wooden Log Cabin" by donnichols, "Old forest hut" by PT34, "Forest Hut GameReady" by Gerhald, "Wooden Shelter" by adam127, "Caretaker shack" by Yury Misiyuk, "Old Shack" by Myjato, "Log Cabin" by Ciolan-T. Sebastian'),
    ('body', 'Sleeping bags: "Sleeping bag" by Tactical_Gamer'),
    ('small', '(all on Sketchfab unless noted)'),
    ('gap', ''),
    ('head', 'CC0 assets'),
    ('body', 'Poly Haven, ambientCG, KIRI Engine, Quaternius, KayKit, Kenney, The Base Mesh'),
    ('gap', ''),
    ('head', 'Shaders and effects'),
    ('body', 'Mochie shaders, RED_SIM GPU Rain and VRCLV Fog, VRC Light Volumes')]
notice = [('title', 'Fir Hollow Campground'),
    ('head', 'Welcome, campers!'),
    ('body', 'Campfires in fire rings only. Never leave a fire unattended.'),
    ('body', 'Store all food in the bear lockers.'),
    ('body', 'Pack it in, pack it out: litter bags at the camp.'),
    ('body', 'Quiet hours 10 pm to 6 am.'),
    ('body', 'Walk-in sites: follow the footpath from the trailhead parking.'),
    ('gap', ''),
    ('head', 'Register at the kiosk up the road.')]

img = Image.open(SRC).convert('RGB')
img.paste(panel(COLLAGE, credits, k=0.8), COLLAGE[:2])
img.paste(panel(MAP, notice, ImageOps.flip, 40), MAP[:2])   # this face is mapped upside down instead
img.save(DST, quality=92)
img.crop((0, 1400, 1200, 2048)).save(os.path.join(ROOT, 'kiosk_board_check.jpg'))
print('ok', DST)
