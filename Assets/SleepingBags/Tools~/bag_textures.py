"""Textures for the sleeping bag (one set shared by every colour, to keep VRAM and download small):
- bag_albedo.png: the original base colour with the quilted shell turned neutral grey (its shading kept), so a
  material _Color tints it; the plaid lining is unchanged. The model's shell faces are a separate submesh
  (prep_bag.py, from shell_mask.png), so the tint only reaches the shell.
- bag_ms.png: Unity Standard metallic-smoothness (R metal, A = 1 - roughness), 512 px.
- bag_normal.png: the original normal map.
- ../shell_mask.png: where the shell is in UV space (for prep_bag.py).
- ../tints.txt: the shell colours as Unity _Color values (sRGB) for CampBagsSetup.Variants.
Usage: python -I bag_textures.py <src textures dir> <out dir>"""
import sys, os, numpy as np
from PIL import Image, ImageFilter
from scipy import ndimage
src, out = sys.argv[1], sys.argv[2]
ROOT = os.path.join(out, '..', '..')
base = np.asarray(Image.open(os.path.join(src, 'DefaultMaterial_baseColor.jpeg')).convert('RGB')).astype(np.float32) / 255
mx, mn = base.max(2), base.min(2); sat = (mx - mn) / np.maximum(mx, 1e-4)
r, g, b = base[..., 0], base[..., 1], base[..., 2]
greenish = np.clip((g - np.maximum(r, b)) / np.maximum(mx, 1e-4) * 4, 0, 1) * np.clip((sat - 0.12) * 6, 0, 1)
# decide by region, not by pixel: the plaid's own green stripes and the shell's dark seams average out over ~40 px
coarse = np.asarray(Image.fromarray((greenish * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(20))).astype(np.float32) / 255
shell = coarse > 0.3
lab, n = ndimage.label(~shell); sizes = ndimage.sum(np.ones_like(lab), lab, range(1, n + 1))
for i, sz in enumerate(sizes, 1):
    if sz < 20000: shell[lab == i] = True          # quilt ties and seam blobs inside the shell
Image.fromarray((shell * 255).astype(np.uint8)).save(os.path.join(ROOT, 'shell_mask.png'))
mask = np.asarray(Image.fromarray((shell * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(3))).astype(np.float32)[..., None] / 255
lum = (0.2126 * r + 0.7152 * g + 0.0722 * b)[..., None]
ref = float(np.median(lum[shell]))
K = 0.8                                             # the shell's typical grey in the texture
grey = np.clip(lum / ref * K, 0, 1).repeat(3, 2)
alb = base * (1 - mask) + grey * mask
Image.fromarray((alb * 255).astype(np.uint8)).save(os.path.join(out, 'bag_albedo.png'))
# tints: the target shell colour at the green shell's brightness (a touch lighter; green = the original)
shell_rgb = np.median(base[shell], axis=0)
colours = {'green': tuple(shell_rgb), 'navy': (0.12, 0.17, 0.30), 'red': (0.42, 0.10, 0.08), 'mustard': (0.62, 0.44, 0.10), 'brown': (0.32, 0.20, 0.11), 'grey': (0.30, 0.31, 0.32)}
with open(os.path.join(ROOT, 'tints.txt'), 'w') as f:
    for name, c in colours.items():
        c = np.array(c, np.float32); cl = 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2]
        boost = 1.0 if name == 'green' else ref * 1.6 / cl
        t = np.clip(c * boost / K, 0, 1)            # texture grey K x tint = c x boost at the shell's typical brightness
        f.write(f'{name} {t[0]:.3f} {t[1]:.3f} {t[2]:.3f}\n')
mr = np.asarray(Image.open(os.path.join(src, 'DefaultMaterial_metallicRoughness.png')).convert('RGB')).astype(np.float32) / 255
ms = np.zeros(mr.shape[:2] + (4,), np.float32); ms[..., 0] = mr[..., 2]; ms[..., 1] = 1; ms[..., 3] = 1 - mr[..., 1]
Image.fromarray((ms * 255).astype(np.uint8), 'RGBA').resize((512, 512), Image.LANCZOS).save(os.path.join(out, 'bag_ms.png'))
Image.open(os.path.join(src, 'DefaultMaterial_normal.png')).convert('RGB').save(os.path.join(out, 'bag_normal.png'))
print('ok ref', ref, 'shell', shell.mean())
