# Ash bed texture for the campfire (Cor 12-02 #5), made from the kit's own scorch texture (Poly Haven Burned Ground 01,
# CC0): its luminance detail and ragged round alpha, recoloured from soot black to pale wood-ash grey, paler toward the
# middle where the fire sat. No AI, no new third-party source.
import sys
import numpy as np
from PIL import Image, ImageFilter
src, dst = sys.argv[1], sys.argv[2]
im = Image.open(src).convert('RGBA')
a = np.asarray(im).astype(np.float32) / 255.0
rgb, alpha = a[..., :3], a[..., 3]
lum = rgb @ np.array([0.299, 0.587, 0.114], np.float32)
lo, hi = np.percentile(lum[alpha > 0.5], [3, 97])
l = np.clip((lum - lo) / (hi - lo), 0, 1)
lb = np.asarray(Image.fromarray((l * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(9))).astype(np.float32) / 255.0
n = a.shape[0]
yy, xx = np.mgrid[0:n, 0:n].astype(np.float32)
r = np.hypot(xx - n / 2, yy - n / 2) / (n / 2)
rng = np.random.default_rng(12)
def blob(scale):
    s = max(4, n // scale)
    z = rng.random((s, s)).astype(np.float32)
    return np.asarray(Image.fromarray((z * 255).astype(np.uint8)).resize((n, n), Image.BICUBIC)).astype(np.float32) / 255.0
noise = 0.55 * blob(64) + 0.3 * blob(16) + 0.15 * blob(6)
# how ashy (pale) a texel is: middle and bright detail are ash, rim and dark detail are soot
ashy = np.clip(1.15 - r * 0.9 + (lb - 0.5) * 1.2 + (noise - 0.5) * 0.8, 0, 1)
ashy = ashy * ashy * (3 - 2 * ashy)
soot = np.array([0.10, 0.095, 0.09], np.float32)
grey = np.array([0.66, 0.645, 0.62], np.float32)
col = soot[None, None, :] * (1 - ashy[..., None]) + grey[None, None, :] * ashy[..., None]
col *= (0.9 + 0.2 * l)[..., None]                       # keep the scan's grain
# a few tiny ember-dark flecks
fleck = (blob(200) > 0.93) & (r < 0.7)
col[fleck] *= 0.35
col = np.clip(col, 0, 1)
out = np.dstack([col, alpha])
img = Image.fromarray((out * 255 + 0.5).astype(np.uint8), 'RGBA')
img.save(dst, optimize=True)
prev = Image.new('RGBA', img.size, (70, 60, 45, 255)); prev.alpha_composite(img); prev.convert('RGB').resize((512, 512)).save(dst.replace('.png', '_preview.jpg'))
print(img.size)

