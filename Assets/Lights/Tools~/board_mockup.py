# Preview pictures of the two flat UI boards (CampLightsSetup.Switch: the camp options board; CampCreditsBoard: the
# credits sign by the bus), drawn with Pillow from the same layout numbers (canvas mm, top-left origin) and the same
# Lato fonts, so Cor can see them without Unity. Unity's own text wrapping and line height differ a little.
# Run: python board_mockup.py <Lato dir> <out dir> [night 0/1] [rain 0/1]
import os, re, sys
from PIL import Image, ImageDraw, ImageFont
FD, OUT = sys.argv[1], sys.argv[2]
NIGHT = len(sys.argv) > 3 and sys.argv[3] == "1"
RAIN = not (len(sys.argv) > 4 and sys.argv[4] == "0")
H = lambda v: ((v >> 16) & 255, (v >> 8) & 255, v & 255)
BG, CARD, ROW, DIV, INK, MUTED, PILL_OFF, KNOB, NIGHTC, RAINC, GO = map(H, [0x12161A, 0x1E252C, 0x252D35, 0x2C353E, 0xF1F4F7, 0x94A1AE, 0x3A444E, 0xFFFFFF, 0x7381FF, 0x3FA2F7, 0x2F7CF6])
_fonts = {}
def font(size, bold, k):
    key = (size, bold, k)
    if key not in _fonts: _fonts[key] = ImageFont.truetype(os.path.join(FD, "Lato-Bold.ttf" if bold else "Lato-Regular.ttf"), int(round(size * k)))
    return _fonts[key]

class Board:
    def __init__(s, w, h, k):
        s.k = k; s.img = Image.new("RGB", (int(w * k), int(h * k)), (230, 232, 235)); s.d = ImageDraw.Draw(s.img)
    def rr(s, x, y, w, h, c, r):
        k = s.k; s.d.rounded_rectangle([x * k, y * k, (x + w) * k - 1, (y + h) * k - 1], radius=r * k, fill=c)
    def rect(s, x, y, w, h, c):
        k = s.k; s.d.rectangle([x * k, y * k, (x + w) * k - 1, (y + h) * k - 1], fill=c)
    def text(s, x, y, w, h, txt, size, c, bold, align="ml", spacing=1.0):
        # simple runs: [(text, bold, colour)], wrapped to w; align: ml middle-left, tl upper-left, bl lower-left, mc centre
        runs = txt if isinstance(txt, list) else [(txt, bold, c)]
        lines = s.wrap(runs, w, size)
        lh = size * 1.2 * spacing
        total = lh * len(lines)
        top = y + (h - total) / 2 if align in ("ml", "mc") else (y + h - total if align == "bl" else y)
        for i, ln in enumerate(lines):
            lw = sum(s.d.textlength(t, font=font(size, b, s.k)) for t, b, _ in ln) / s.k
            cx = x + (w - lw) / 2 if align == "mc" else x
            for t, b, col in ln:
                f = font(size, b, s.k)
                s.d.text((cx * s.k, (top + i * lh + lh * 0.5) * s.k), t, font=f, fill=col, anchor="lm")
                cx += s.d.textlength(t, font=f) / s.k
    def wrap(s, runs, w, size):
        lines, cur, curw = [], [], 0.0
        for t, b, col in runs:
            parts = t.split("\n")
            for pi, part in enumerate(parts):
                if pi > 0: lines.append(cur); cur, curw = [], 0.0
                for word in re.findall(r"\s*\S+\s*", part) if part else []:
                    ww = s.d.textlength(word.rstrip(), font=font(size, b, s.k)) / s.k
                    if curw + ww > w and cur: lines.append(cur); cur, curw = [], 0.0
                    cur.append((word, b, col)); curw += s.d.textlength(word, font=font(size, b, s.k)) / s.k
        lines.append(cur)
        return lines

def options():
    b = Board(1200, 900, 1.5)
    b.rr(0, 0, 1200, 900, BG, 40)
    b.rr(24, 24, 520, 852, CARD, 28); b.rr(568, 24, 608, 852, CARD, 28)
    def toggle(y, label, sub, on, col, hover=False):
        x0, y0 = 24 + 12, 24 + y
        if hover: b.rr(x0, y0, 496, 220, H(0x2F3943), 20)
        b.text(x0 + 32, y0 + 40, 280, 76, label, 60, INK, True)
        b.text(x0 + 32, y0 + 122, 280, 72, sub, 27, MUTED, False, "tl", 1.05)
        b.rr(x0 + 322, y0 + 66, 150, 88, col if on else PILL_OFF, 44)
        b.rr(x0 + 322 + (68 if on else 6), y0 + 72, 76, 76, KNOB, 38)
    toggle(12, "Night", "For everyone here, fades over a minute", NIGHT, NIGHTC)
    b.rect(24 + 32, 24 + 244, 456, 2, DIV)
    toggle(256, "Rain", "For everyone here, fades over a minute", RAIN, RAINC)
    b.text(24 + 32, 24 + 720, 456, 110, "Street lamps and lanterns stay lit day and night.", 27, MUTED, False, "bl", 1.05)
    for i, n in enumerate(["Bus stop", "Campfire", "Cooking table", "Cleanup spot", "Green-light dock", "Trail cabin", "River bridge"]):
        x0, y0 = 568 + 12, 24 + 12 + i * 118
        b.rr(x0, y0, 584, 110, H(0x2F3943) if i == 1 else ROW, 20)   # row 2 drawn hovered
        b.text(x0 + 28, y0, 360, 110, n, 44, INK, True)
        b.rr(x0 + 386, y0 + 23, 170, 64, GO, 32)
        b.text(x0 + 386, y0 + 23, 170, 64, "Teleport", 28, (255, 255, 255), True, "mc")
    return b.img

BUILDINGS = ['"Superstar Outhouse" by Invisiprim', '"Worn Shed PBR Game-Ready" by donnichols', '"Old Wooden Shed" by donnichols',
             '"Scandinavian Log Cabin" by rivetech', '"Abandoned Hut" by Rafael Rodrigues', '"State Forest Information Kiosk" by Edward Gonzalez-Tennant',
             '"Old forest hut" by PT34', '"Caretaker shack" by Yury Misiyuk', '"Log Cabin" by Ciolan-T. Sebastian']
BOULDERS = ['"Boulder" by Terrie Simmons-Ehrhardt', '"Mossy Beach Boulder Photoscan" by EFX', '"Large Forest Boulder" by fifthepoch',
            '"White mossy stone formation" by Qzmaj', '"Mossy Rock" by Moshe Caine', '"Forest Boulder" by Gaby4545',
            '"Mossy Forest Rock - Photogrammetry Scan (Retopo)" by AirSickLowLander', '"190821_cedar_forest_rock_01" by clementvalla1', '"Mossy Rock" by Awen Couellan']
def entries(lines, where):
    runs = []
    for i, l in enumerate(lines):
        m = re.match(r'^"(.+)" by (.+)$', l); t, a = m.group(1), m.group(2)
        if where and "(" not in a: a += " (" + where + ")"
        if i: runs.append(("\n\n", False, MUTED))
        runs += [("“" + t + "”", True, INK), (" by " + a, False, MUTED)]
    return runs

def credits():
    b = Board(1800, 1250, 1.2)
    b.rr(0, 0, 1800, 1250, BG, 40)
    b.text(48, 34, 900, 80, "Credits", 64, INK, True)
    b.text(48, 108, 1700, 40, "Thank you to everyone who shared the work this campsite is built from.", 28, MUTED, False)
    free = []
    for i, (hd, body) in enumerate([("CC0 models, textures and scans", "Poly Haven, ambientCG, KIRI Engine, Quaternius, KayKit, Kenney, The Base Mesh"),
                                    ("CC0 sounds from Freesound", "TRP, Sotiris_Laskaris, Bini_trns, robotjay, CVLTIV8R, AlanCat, nfrae, Raveler1, adharca, zachrau, selsel, foranjeff, hoshisato, Andy_Gardner, danielmcadams, Bansemer, applauseav, Nox_Sound, kyles, craigsmith"),
                                    ("Footsteps", "Forest Floor Foley Vol. 1 by Benjamin Kirk"),
                                    ("Shaders and effects", "Mochie shaders (MIT), RED_SIM GPU Rain and VRCLV Fog, VRC Light Volumes"),
                                    ("Font", "Lato (SIL Open Font License)")]):
        if i: free.append(("\n\n", False, MUTED))
        free += [(hd + "\n", True, INK), (body, False, MUTED)]
    cards = [(24, "Models, CC BY 4.0 (Sketchfab)", entries(['"Transit Bus | One Service Door" by KurtisC (Blend Swap)'] + BUILDINGS + ['"Sleeping bag" by Tactical_Gamer'], None), None),
             (616, "Boulder scans, CC BY 4.0 (Sketchfab)", entries(BOULDERS, None), "CC BY 4.0: creativecommons.org/licenses/by/4.0. Changed for this world: cut down, decimated, retextured or recoloured."),
             (1208, "Free assets, sounds and tools", free, None)]
    for x, head, body, foot in cards:
        b.rr(x, 150, 568, 1076, CARD, 28)
        b.text(x + 32, 150 + 26, 504, 48, head, 30, INK, True)
        b.rect(x + 32, 150 + 86, 504, 2, DIV)
        b.text(x + 32, 150 + 108, 504, 760 if foot else 940, body, 25, MUTED, False, "tl", 1.05)
        if foot: b.text(x + 32, 150 + 900, 504, 150, foot, 22, MUTED, False, "bl", 1.05)
    return b.img

os.makedirs(OUT, exist_ok=True)
o, c = options(), credits()
o.save(os.path.join(OUT, "options_board.png")); c.save(os.path.join(OUT, "credits_board.png"))
# both on one sheet for a phone: options on top, credits below, same scale (1 px = 1 mm x 0.75)
s = 0.75
o2 = o.resize((int(1200 * s), int(900 * s)), Image.LANCZOS); c2 = c.resize((int(1800 * s), int(1250 * s)), Image.LANCZOS)
sheet = Image.new("RGB", (c2.width + 60, o2.height + c2.height + 90), (230, 232, 235))
sheet.paste(o2, (30, 30)); sheet.paste(c2, (30, o2.height + 60))
sheet.save(os.path.join(OUT, "boards_sheet.png"))
print("wrote", OUT)
