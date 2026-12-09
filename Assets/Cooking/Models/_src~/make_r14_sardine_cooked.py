# Cooked sardine texture from the baked raw albedo (plain Python 3 + PIL + numpy, as Cooking/Models/_src~/make_r13_textures.py):
#   python -I make_r14_sardine_cooked.py <sardine_albedo.png> <sardine_cooked.png>
# Grilled-sardine look: the silver skin goes bronze-gold, seared patches with firm edges and Maillard speckle, deep brown
# where they are strongest; alpha = the browning mask the Cook Food shader chars by.
import sys
import numpy as np
from PIL import Image
src, dst = sys.argv[1], sys.argv[2]
R = np.random.default_rng(1404)
raw = np.asarray(Image.open(src).convert("RGB"), dtype=np.float32)
n = raw.shape[0]
def fbm(n, octaves, base):
    acc = np.zeros((n, n), np.float32); amp, tot = 1.0, 0.0
    for o in range(octaves):
        k = base * 2 ** o
        g = Image.fromarray((R.random((k, k)) * 255).astype(np.uint8)).resize((n, n), Image.BICUBIC)
        acc += amp * np.asarray(g, np.float32) / 255; tot += amp; amp *= 0.5
    return acc / tot
def smooth(a, b, x): t = np.clip((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t)
lum = raw.mean(-1, keepdims=True); rel = lum / max(1.0, float(lum[lum > 8].mean()))
# cooked base: bronze-gold skin keeping the scan's own light/dark (the dark back stays darker)
skin = np.array((176, 142, 100), np.float32) * (0.5 + 0.5 * np.clip(rel, 0, 1.6))
base = raw * 0.5 + skin * 0.5
# seared patches + speckle
f = fbm(n, 5, 6)
patch = smooth(0.54, 0.64, f) * (0.75 + 0.25 * smooth(0.6, 0.8, f))
speck = smooth(0.62, 0.74, fbm(n, 3, 96)) * 0.45
m = np.clip(np.maximum(patch, speck) + 0.15 * (fbm(n, 4, 24) - 0.5), 0, 1)
gold = np.array((168, 108, 52), np.float32) * (0.85 + 0.15 * rel); deep = np.array((72, 40, 20), np.float32) * (0.85 + 0.15 * rel)
t = smooth(0.6, 1.0, m)[..., None]; col = gold * (1 - t) + deep * t
w = 0.9 * smooth(0.05, 0.6, m)[..., None]
out = base * (1 - w) + col * w
empty = (raw.sum(-1) < 3)[..., None]          # outside the UV islands: leave black
out = np.where(empty, 0, out)
a = np.where(empty[..., 0], 0, m)
img = np.concatenate([np.clip(out, 0, 255), (a * 255)[..., None]], -1).astype(np.uint8)
Image.fromarray(img, "RGBA").save(dst)
print("cooked", dst, img.shape)
