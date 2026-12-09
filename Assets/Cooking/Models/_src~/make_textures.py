# 1k (or smaller) textures for the cooking test models. python -I make_textures.py <raw dir> <Models dir>
import sys, os, random
from PIL import Image, ImageOps, ImageStat, ImageFilter
RAW, OUT = sys.argv[1], sys.argv[2]
def save(im, path):
    os.makedirs(os.path.dirname(path), exist_ok=True); im.save(path, quality=92); print(path, im.size)
for d, n in [('bowl01', 'wooden_bowl_01'), ('bowl02', 'wooden_bowl_02'), ('plate', 'carved_wooden_plate')]:
    for k in ['diff', 'nor_gl']:
        im = Image.open(f'{RAW}/{d}/textures/{n}_{k}_2k.jpg').convert('RGB').resize((1024, 1024), Image.LANCZOS)
        save(im, f'{OUT}/{d}/{n}_{k}_1k.jpg')
for d, src, out in [('metal', 'Metal055A_2K-JPG', 'knife/blade'), ('wood', 'Wood049_2K-JPG', 'knife/handle')]:
    save(Image.open(f'{RAW}/{d}/{src}_Color.jpg').convert('RGB').resize((512, 512), Image.LANCZOS), f'{OUT}/{out}_color.jpg')
    save(Image.open(f'{RAW}/{d}/{src}_NormalGL.jpg').convert('RGB').resize((512, 512), Image.LANCZOS), f'{OUT}/{out}_normal.jpg')
# mince detail: the inside of the salami slice in ambientCG Cold Cuts Set 001, as brightness only (the cook colour tints it)
cc = Image.open(f'{RAW}/coldcuts/ColdCutsSet001_2K-JPG_Color.jpg').convert('RGB').crop((300, 300, 640, 640)).resize((512, 512), Image.LANCZOS)
g = ImageOps.grayscale(cc); m = ImageStat.Stat(g).mean[0]
g = g.point(lambda v: max(0, min(255, int(v / m * 200))))
save(Image.merge('RGB', (g, g, g)), f'{OUT}/beef/mince_detail.jpg')
# potato flesh: pale yellow with faint starch mottling (made here, no source)
random.seed(3); im = Image.new('RGB', (128, 128))
px = im.load()
for y in range(128):
    for x in range(128):
        n = random.random() * 14 - 7; px[x, y] = (int(236 + n), int(222 + n), int(168 + n * 1.2))
save(im.filter(ImageFilter.GaussianBlur(1.2)), f'{OUT}/potato/potato_flesh.jpg')
