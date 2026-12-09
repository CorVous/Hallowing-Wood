# Resizes the kit's textures and packs Unity Standard maps.
# Poly Haven "arm" (R ao, G rough, B metal) -> "_ms.png" (R metal, G ao, B 0, A smoothness), used for both the
# Metallic and the Occlusion slot. Scorch gets a ragged round alpha (cutout). Usage: python -I prep_tex.py <dl> <out>
import sys, os, math, random
from PIL import Image, ImageFilter, ImageChops
DL, OUT = sys.argv[1], sys.argv[2]
os.makedirs(OUT, exist_ok=True)
PHM = os.path.join(DL, "polyhaven", "models"); PHT = os.path.join(DL, "polyhaven", "textures"); AC = os.path.join(DL, "packs", "ambientcg-materials")

def save(im, name, size):
    im = im.resize((size, size), Image.LANCZOS)
    p = os.path.join(OUT, name)
    if name.endswith(".jpg"): im.convert("RGB").save(p, quality=92)
    else: im.save(p)
    print(name, size)

def ms_from_arm(arm, name, size):
    a = Image.open(arm).convert("RGB").resize((size, size), Image.LANCZOS)
    ao, rough, metal = a.split()
    smooth = rough.point(lambda v: 255 - v)
    zero = Image.new("L", a.size, 0)
    Image.merge("RGBA", (metal, ao, zero, smooth)).save(os.path.join(OUT, name)); print(name, size)

# models: albedo, normal, metal/smooth
for key, size in (("rusted_spade_01", 1024), ("wooden_bucket_01", 1024), ("wooden_lantern_01", 1024), ("vintage_lighter", 512),
                  ("wine_barrel_01", 1024), ("stone_fire_pit", 1024)):
    t = os.path.join(PHM, key, "textures")
    save(Image.open(os.path.join(t, key + "_diff_2k.jpg")), key + "_albedo.jpg", size)
    save(Image.open(os.path.join(t, key + "_nor_gl_2k.jpg")), key + "_normal.jpg", size)
    ms_from_arm(os.path.join(t, key + "_arm_2k.jpg"), key + "_ms.png", size)

# tiled surfaces
save(Image.open(os.path.join(PHT, "fine_grained_wood", "textures", "fine_grained_wood_col_2k.jpg")), "fine_grained_wood_albedo.jpg", 1024)
save(Image.open(os.path.join(PHT, "fine_grained_wood", "textures", "fine_grained_wood_nor_gl_2k.jpg")), "fine_grained_wood_normal.jpg", 1024)
save(Image.open(os.path.join(PHT, "pine_bark", "textures", "pine_bark_diff_2k.jpg")), "pine_bark_albedo.jpg", 1024)
save(Image.open(os.path.join(PHT, "pine_bark", "textures", "pine_bark_nor_gl_2k.jpg")), "pine_bark_normal.jpg", 1024)
save(Image.open(os.path.join(PHT, "oriented_strand_board", "textures", "oriented_strand_board_diff_2k.jpg")), "oriented_strand_board_albedo.jpg", 512)
save(Image.open(os.path.join(AC, "Paper001", "Paper001_2K-JPG_Color.jpg")), "paper001_albedo.jpg", 512)
save(Image.open(os.path.join(AC, "Fabric023", "Fabric023_2K-JPG_Color.jpg")), "fabric023_albedo.jpg", 1024)
save(Image.open(os.path.join(AC, "Fabric023", "Fabric023_2K-JPG_NormalGL.jpg")), "fabric023_normal.jpg", 1024)
save(Image.open(os.path.join(AC, "Lava002", "Lava002_2K-JPG_Color.jpg")), "lava002_albedo.jpg", 1024)
save(Image.open(os.path.join(AC, "Lava002", "Lava002_2K-JPG_Emission.jpg")), "lava002_emission.jpg", 1024)
save(Image.open(os.path.join(AC, "Lava002", "Lava002_2K-JPG_NormalGL.jpg")), "lava002_normal.jpg", 1024)

# scorch: burned ground with a ragged round alpha, darker toward the middle
S = 1024
g = Image.open(os.path.join(PHT, "burned_ground_01", "textures", "burned_ground_01_diff_2k.jpg")).convert("RGB").resize((S, S), Image.LANCZOS)
random.seed(3)
noise = Image.effect_noise((S // 16, S // 16), 60).resize((S, S), Image.BICUBIC).filter(ImageFilter.GaussianBlur(6))
nz = noise.load()
alpha = Image.new("L", (S, S)); al = alpha.load()
dark = Image.new("L", (S, S)); dk = dark.load()
for y in range(S):
    for x in range(S):
        dx, dy = (x - S / 2) / (S / 2), (y - S / 2) / (S / 2)
        r = math.hypot(dx, dy) + (nz[x, y] - 128) / 128 * 0.18
        al[x, y] = 255 if r < 0.86 else (0 if r > 0.98 else int(255 * (0.98 - r) / 0.12))
        dk[x, y] = int(255 * max(0.35, min(1, 0.35 + r * 0.8)))
g = ImageChops.multiply(g, Image.merge("RGB", (dark, dark, dark)))
g.putalpha(alpha); g.save(os.path.join(OUT, "scorch_albedo.png")); print("scorch_albedo.png", S)
save(Image.open(os.path.join(PHT, "burned_ground_01", "textures", "burned_ground_01_nor_gl_2k.jpg")), "scorch_normal.jpg", 1024)

# ambientCG surfaces for the retextured low-poly shapes: colour, normal, and metal/smooth from Metalness + Roughness
def acg(key, out, size, metal_default=0):
    d = os.path.join(AC, key)
    f = lambda s: os.path.join(d, key + "_2K-JPG_" + s + ".jpg")
    save(Image.open(f("Color")), out + "_albedo.jpg", size)
    save(Image.open(f("NormalGL")), out + "_normal.jpg", size)
    rough = Image.open(f("Roughness")).convert("L").resize((size, size), Image.LANCZOS)
    metal = Image.open(f("Metalness")).convert("L").resize((size, size), Image.LANCZOS) if os.path.exists(f("Metalness")) else Image.new("L", (size, size), metal_default)
    Image.merge("RGBA", (metal, Image.new("L", (size, size), 255), Image.new("L", (size, size), 0), rough.point(lambda v: 255 - v))).save(os.path.join(OUT, out + "_ms.png"))
    print(out, size)
acg("Metal009", "metal009", 512)
acg("Metal046A", "metal046a", 512)
acg("Cardboard004", "cardboard004", 512)
acg("Rock035", "rock035", 512)

# light pine for match sticks: the fine-grained wood, brightened and warmed
from PIL import ImageEnhance
w = Image.open(os.path.join(PHT, "fine_grained_wood", "textures", "fine_grained_wood_col_2k.jpg")).convert("RGB").resize((512, 512), Image.LANCZOS)
w = w.point(lambda v: int(255 * (v / 255) ** 0.45)); w = ImageEnhance.Color(w).enhance(0.6)
w.save(os.path.join(OUT, "wood_light_albedo.jpg"), quality=92); print("wood_light_albedo.jpg")
