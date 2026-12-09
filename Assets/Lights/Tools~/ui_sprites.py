# The camp boards' UI sprites (CampUI), all script-drawn with Pillow + numpy (no AI images):
#   ui_round.png   128 px white rounded square, corner radius 56 px: flat shapes (dots, rings, tracks, the board's edge)
#   ui_plank.png   the same shape with a light top edge and a shaded bottom edge: a raised cedar plank (rows)
#   ui_recess.png  the same shape shaded under its top edge: a routed-out field (cards)
#   ui_plate.png   the same shape with a darker rim and a highlight inside it: an enamelled metal plate (buttons, switches, knobs)
#   ui_ring.png    only the outline, 12 px: the routed border line of a sign
#   ui_tree.png    a fir, white on clear: the mark beside a board's title
#   ui_wood.png    512 px tile of Poly Haven's dark_wooden_planks (CC0, the park signs' own wood), toned to stained cedar
# The five 128 px shapes share one silhouette and one 9-slice border (60 px), so CampUI swaps them freely:
# Image.pixelsPerUnitMultiplier = 56 / wanted radius. Grey levels multiply the Image's colour (1 = the colour itself).
# Run: python ui_sprites.py <out dir> [<dark_wooden_planks_diff_2k.jpg>]
import os, sys
import numpy as np
from PIL import Image, ImageDraw

out = sys.argv[1]
S, R, K = 128, 56, 4

def dist_inside():
    """Distance (px) from each pixel centre to the rounded square's edge, positive inside; at K x supersampling."""
    n = S * K; r = R * K
    y, x = np.mgrid[0:n, 0:n].astype(np.float32) + 0.5
    cx = np.clip(x, r, n - r); cy = np.clip(y, r, n - r)
    d = r - np.hypot(x - cx, y - cy)
    return d / K, y / K

def save(name, grey, alpha):
    g = np.clip(grey, 0, 1); a = np.clip(alpha, 0, 1)
    rgba = np.dstack([g, g, g, a]).astype(np.float32)
    img = Image.fromarray((rgba * 255 + 0.5).astype(np.uint8), "RGBA").resize((S, S), Image.LANCZOS)
    # keep the colour of clear pixels equal to their neighbours' (no dark fringe when filtered)
    px = np.array(img); px[..., :3][px[..., 3] == 0] = 255
    Image.fromarray(px, "RGBA").save(os.path.join(out, name)); print("wrote", name)

def lerp(a, b, t): return a + (b - a) * np.clip(t, 0, 1)

d, y = dist_inside()
mask = np.clip(d * K + 0.5, 0, 1)            # anti-aliased silhouette
one = np.ones_like(d)

if not os.path.exists(os.path.join(out, "ui_round.png")): save("ui_round.png", one, mask)   # the project's own file is kept as it is

# plank: light along the top edge, shade along the bottom edge (both inside the 60 px border, so they scale with the corner)
g = 0.93 * one
g = lerp(1.0, g, (y - 2) / 12)               # top 14 px: light
g = np.where(y > S - 22, lerp(g, 0.66, (y - (S - 22)) / 20), g)
save("ui_plank.png", g, mask)

# recess: shade under the top edge and a little down the sides, a light lip at the bottom
g = 0.96 * one
g = np.minimum(g, lerp(0.58, 0.96, (y - 1) / 24))
g = np.minimum(g, lerp(0.80, 0.96, d / 10))
g = np.where(y > S - 9, lerp(g, 1.0, (y - (S - 9)) / 6), g)
save("ui_recess.png", g, mask)

# plate: a 16 px darker rim, a highlight just inside it at the top
g = 0.95 * one
hl = np.clip(1 - np.abs(d - 21) / 4, 0, 1) * np.clip((S * 0.5 - y) / 20, 0, 1)
g = g + 0.05 * hl
g = np.where(d < 16, lerp(0.95, 0.64, (16 - d) / 2.0), g)
save("ui_plate.png", g, mask)

# ring: the outline only
save("ui_ring.png", one, mask * np.clip((12 - d) * K + 0.5, 0, 1))

# the fir: three tiers and a trunk
n = S * K
big = Image.new("L", (n, n), 0); dr = ImageDraw.Draw(big)
def tri(top, base, half): dr.polygon([(n / 2, top * K), (n / 2 - half * K, base * K), (n / 2 + half * K, base * K)], fill=255)
tri(6, 52, 26); tri(26, 80, 36); tri(50, 108, 46)
dr.rectangle([n / 2 - 7 * K, 106 * K, n / 2 + 7 * K, 124 * K], fill=255)
a = np.array(big.resize((S, S), Image.LANCZOS))
px = np.full((S, S, 4), 255, np.uint8); px[..., 3] = a
Image.fromarray(px, "RGBA").save(os.path.join(out, "ui_tree.png")); print("wrote ui_tree.png")

# the wood: the planks' luminance, evened out, on a stained-cedar ramp (dark seam .. mid .. light grain)
if len(sys.argv) > 2:
    w = Image.open(sys.argv[2]).convert("L").resize((512, 512), Image.LANCZOS)
    l = np.asarray(w).astype(np.float32) / 255
    lo, hi = np.percentile(l, 1), np.percentile(l, 99)
    t = np.clip((l - lo) / (hi - lo), 0, 1)
    t = 0.5 + (t - np.median(t)) * 0.85            # centre on the median, a little flatter
    stops = np.array([[0x24, 0x18, 0x0F], [0x47, 0x31, 0x1F], [0x66, 0x48, 0x2E]], np.float32)   # seam, CampUI.Bg, light grain
    tt = np.clip(t, 0, 1)[..., None]
    rgb = np.where(tt < 0.5, stops[0] + (stops[1] - stops[0]) * (tt / 0.5), stops[1] + (stops[2] - stops[1]) * ((tt - 0.5) / 0.5))
    Image.fromarray((rgb + 0.5).astype(np.uint8), "RGB").save(os.path.join(out, "ui_wood.png")); print("wrote ui_wood.png, mean", rgb.reshape(-1, 3).mean(0).round(1))
