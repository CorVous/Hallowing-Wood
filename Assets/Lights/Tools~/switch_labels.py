# The camp switch board's face: white-ish text on transparent, 1024x768 for a 1.2 x 0.9 m face.
# Layout (metres from the face's top-left) must match CampLightsSetup.Board*: rows at v = 0.10 + 0.10 i,
# left column buttons at u 0.07 (labels from 0.12), right column buttons at u 0.58 (labels from 0.63).
# Font: Lato Bold from the VRChat SDK package (SIL OFL; the rendered picture is not the font software).
# Run: python switch_labels.py <Lato-Bold.ttf> <out.png>
import sys
from PIL import Image, ImageDraw, ImageFont
font_path, out = sys.argv[1], sys.argv[2]
W, H, MW, MH = 1024, 768, 1.2, 0.9
px = lambda u, v: (u * W / MW, v * H / MH)
img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
d = ImageDraw.Draw(img)
big = ImageFont.truetype(font_path, 50); title = ImageFont.truetype(font_path, 46); small = ImageFont.truetype(font_path, 30)
cream, amber, grey = (240, 230, 205, 255), (255, 196, 110, 255), (190, 185, 170, 255)
def text(u, v, s, f, c):
    x, y = px(u, v)
    d.text((x, y), s, font=f, fill=c, anchor="lm")
row = lambda i: 0.10 + 0.10 * i
text(0.04, row(0), "CAMP", title, amber)
for i, s in enumerate(["Day / night", "Lights", "Rain"], 1): text(0.12, row(i), s, big, cream)
text(0.04, row(4) + 0.01, "for everyone here;", small, grey)
text(0.04, row(4) + 0.055, "day/night and rain", small, grey)
text(0.04, row(4) + 0.10, "fade over a minute", small, grey)
x = px(0.505, 0)[0]; d.line([(x, px(0, 0.05)[1]), (x, px(0, 0.85)[1])], fill=(200, 190, 170, 150), width=3)
text(0.55, row(0), "TELEPORT", title, amber)
for i, s in enumerate(["Bus stop", "Campfire", "Cooking table", "Cleanup spot", "Green-light dock", "Trail cabin", "River bridge"], 1):
    text(0.63, row(i), s, big, cream)
img.save(out)
print("wrote", out)
