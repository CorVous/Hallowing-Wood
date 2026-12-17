import sys, numpy as np, cv2
from PIL import Image
import os
pre = sys.argv[1]; N = 8
GAIN = [float(x) for x in open(pre + "_gain.txt").read().split()] if os.path.exists(pre + "_gain.txt") else None      # 3 for needles, 3 for bark
def ld(k, m): return np.asarray(Image.open(f"{pre}_frames/{k}_{m}.png").convert("RGBA")).astype(np.float32) / 255
fr = [(ld(k, "albedo"), ld(k, "normal"), ld(k, "ao")) for k in range(N)]
h, w = fr[0][0].shape[:2]
C, Rr = 4, 2
A = np.zeros((h * Rr, w * C, 4), np.float32); Nm = np.zeros((h * Rr, w * C, 4), np.float32); Nm[..., :3] = (0.5, 0.5, 1); Nm[..., 3] = 1
for k, (a, n, o) in enumerate(fr):
    ys, xs = slice((k // C) * h, (k // C + 1) * h), slice((k % C) * w, (k % C + 1) * w)
    c = a[..., :3] * (0.5 + 0.5 * o[..., :1])
    if GAIN:      # gains (linear) that bring needles and bark to the near tree's measured colour
        G = GAIN; lin = np.where(c <= .04045, c / 12.92, ((c + .055) / 1.055) ** 2.4)
        bk = np.clip(((lin[..., 0] - lin[..., 1]) / (lin[..., 0] + lin[..., 1] + 1e-5) - .01) / .04, 0, 1)[..., None]
        lin = lin * (np.array(G[:3]) * (1 - bk) + np.array(G[3:]) * bk); c = np.where(lin <= .0031308, lin * 12.92, 1.055 * np.clip(lin, 0, 1) ** (1 / 2.4) - .055)
    A[ys, xs, :3] = c; A[ys, xs, 3] = a[..., 3]
    m = a[..., 3:4] > 0.02
    Nm[ys, xs, :3] = np.where(m, n[..., :3], Nm[ys, xs, :3])
# edge padding (per frame, so colours don't bleed across frames)
for k in range(N):
    sl = A[(k // C) * h:(k // C + 1) * h, (k % C) * w:(k % C + 1) * w]
    known = sl[..., 3] > 0.05; col = sl[..., :3].copy()
    for _ in range(16):
        acc = cv2.blur(col * known[..., None], (3, 3)); wt = cv2.blur(known.astype(np.float32), (3, 3))
        new = (wt > 1e-4) & ~known
        col[new] = acc[new] / wt[new][:, None]; known = known | new
    sl[..., :3] = col
Image.fromarray((np.clip(A, 0, 1) * 255).astype(np.uint8), "RGBA").save(pre + "_imp_albedo.png")
Image.fromarray((np.clip(Nm[..., :3], 0, 1) * 255).astype(np.uint8), "RGB").save(pre + "_imp_normal.png")
print("packed", A.shape)
