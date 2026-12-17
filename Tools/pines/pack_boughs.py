# Packs the baked boughs into fir2_albedo/normal (2048) and cuts them into card meshes that can bend:
# 'full' is the outline split along the stem (top cards) and across it, 'lite' a coarser outline, 'min' the hull.
import sys, json, os, numpy as np, cv2, shapely
from PIL import Image
from shapely.geometry import Polygon, box
raw, prefix, ATL = sys.argv[1], sys.argv[2], 2048
meta = json.load(open(os.path.join(raw, "cards_meta.json")))
ld = lambda n, m: np.asarray(Image.open(os.path.join(raw, f"{n}_{m}.png")).convert("RGBA")).astype(np.float32) / 255
def contrast(c, ao, al):
    """deep needles darker, upper ones a little yellower and lighter; keeps the needles readable at mid distance"""
    m = al[..., None] > .3; k = np.clip((ao - np.percentile(ao[m], 8)) / (np.percentile(ao[m], 92) - np.percentile(ao[m], 8)), 0, 1)
    big = cv2.GaussianBlur(np.where(m, k, .5).astype(np.float32)[..., 0], (0, 0), 28)[..., None]; k = np.clip(.5 * k + .5 * np.clip((big - .35) / .4, 0, 1), 0, 1)
    return np.clip(c * (.42 + .78 * k) * (1 + (k - .4) * np.array([.16, .07, -.10])), 0, 1)
C = {}
for n in meta:
    a, nm, ao = ld(n, "albedo"), ld(n, "normal"), ld(n, "ao")
    al = a[..., 3]; ys, xs = np.nonzero(al > .05); y0, y1, x0, x1 = ys.min(), ys.max() + 1, xs.min(), xs.max() + 1
    H, W = al.shape; m = meta[n]
    C[n] = dict(col=(contrast(a[..., :3], ao[..., :1], al))[y0:y1, x0:x1], al=al[y0:y1, x0:x1], n=nm[y0:y1, x0:x1, :3],
                ox=m["min"][0] + x0 * m["w"] / W, oy=m["max"][1] - y0 * m["h"] / H, pm=m["w"] / W)
def pack(s):
    P = 6; x = y = sh = 0; pos = {}
    for n in sorted(C, key=lambda k: -C[k]["al"].shape[0]):
        h, w = C[n]["al"].shape; w, h = int(w * s) + P, int(h * s) + P
        if x + w > ATL: x, y, sh = 0, y + sh, 0
        if y + h > ATL: return None
        pos[n] = (x + P // 2, y + P // 2, w - P, h - P); x += w; sh = max(sh, h)
    return pos
s = 1.0
while (pos := pack(s)) is None: s *= .985
print("scale", round(s, 3), pos)
A = np.zeros((ATL, ATL, 4), np.float32); N = np.zeros((ATL, ATL, 3), np.float32); N[...] = (.5, .5, 1); out = {}
for n, (x, y, w, h) in pos.items():
    c = C[n]; R = lambda i: cv2.resize(i, (w, h), interpolation=cv2.INTER_AREA if s < 1 else cv2.INTER_CUBIC)
    a0 = np.clip(R(c["al"]), 0, 1); al = np.clip(a0 + 1.7 * (a0 - cv2.GaussianBlur(a0, (0, 0), 1.6)) - .04, 0, 1)   # opens the gaps between needles at the cutoff
    pre = c["col"] * c["al"][..., None]; col = R(pre) / np.maximum(R(c["al"])[..., None], .05)
    col = np.clip(col, 0, 1); col = col + .6 * (col - cv2.GaussianBlur(col, (0, 0), 1.4))
    A[y:y+h, x:x+w, :3] = np.clip(col, 0, 1); A[y:y+h, x:x+w, 3] = al
    N[y:y+h, x:x+w] = np.where(al[..., None] > .05, R(c["n"]), (.5, .5, 1))
    mask = (al > .1).astype(np.uint8); k = int(.05 * w) | 1; E = lambda q: cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (q, q))
    blob = cv2.copyMakeBorder(cv2.morphologyEx(mask, cv2.MORPH_CLOSE, E(k * 3)), 4, 4, 4, 4, cv2.BORDER_CONSTANT, 0)
    cnt = max(cv2.findContours(blob, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)[0], key=cv2.contourArea)[:, 0] - 4
    base = Polygon(cnt).buffer(0); pyx = np.argwhere(mask); mpp = c["pm"] / (w / c["al"].shape[1])
    def outline(target, cover):
        best = None
        for tol in np.linspace(.35, .008, 60) * w:
            g0 = base.simplify(tol)
            for gr in np.arange(0, .12, .01) * w:
                g = g0.buffer(gr, join_style="mitre", mitre_limit=1.6).simplify(.02 * w).intersection(box(0, 0, w, h))
                if g.geom_type != "Polygon" or len(g.exterior.coords) - 1 > target: continue
                if shapely.contains_xy(g, pyx[:, 1] + .5, pyx[:, 0] + .5).mean() >= cover and (best is None or g.area < best.area): best = g
        return best
    res = {}
    stem_x = (0 - c["ox"]) / mpp
    for lod, (tg, cov, ny) in {"full": (9, .985, 3), "lite": (6, .95, 2), "min": (4, .9, 1)}.items():
        g = next(q for e in range(8) for q in [outline(tg + e, cov)] if q is not None)
        xs = [0, np.clip(stem_x, .1 * w, .9 * w), w] if n.startswith(("top", "leader")) and lod != "min" else [0, w]
        ye = [h * i / ny for i in range(ny + 1)]
        V, T = [], []
        def vid(p):
            for i, q in enumerate(V):
                if abs(q[0] - p[0]) < .6 and abs(q[1] - p[1]) < .6: return i
            V.append((float(p[0]), float(p[1]))); return len(V) - 1
        for i in range(len(xs) - 1):
            for j in range(ny):
                q = g.intersection(box(xs[i], ye[j], xs[i+1], ye[j+1]))
                for pc in getattr(q, "geoms", [q]):
                    if pc.geom_type != "Polygon" or pc.area < 30: continue
                    for t in shapely.constrained_delaunay_triangles(pc).geoms:
                        t = shapely.geometry.polygon.orient(t, -1)      # image y is down: cw here = ccw in metres
                        ids = [vid(p) for p in list(t.exterior.coords)[:3]]
                        if len(set(ids)) == 3: T.append(ids)
        res[lod] = dict(v=[[c["ox"] + p[0] * mpp, c["oy"] - p[1] * mpp] for p in V], uv=[[(x + p[0]) / ATL, 1 - (y + p[1]) / ATL] for p in V], t=T)
        print(n, lod, "tris", len(T), "fill", round(mask.sum() / g.area, 2))
    out[n] = dict(L=float(c["oy"]), W=float(w * mpp), lods=res)
col = A[..., :3].copy(); known = A[..., 3] > .08
acc = np.where(known[..., None], col, 0); wt = known.astype(np.float32)
lvl = [(acc, wt)]
while min(lvl[-1][1].shape) > 1: a, q = lvl[-1]; lvl.append((cv2.resize(a, None, fx=.5, fy=.5, interpolation=cv2.INTER_AREA), cv2.resize(q, None, fx=.5, fy=.5, interpolation=cv2.INTER_AREA)))
f = lvl[-1][0] / max(float(np.max(lvl[-1][1])), 1e-6); f = f.reshape(1, 1, 3)
for a, q in reversed(lvl[:-1]):
    up = cv2.resize(f, (q.shape[1], q.shape[0]), interpolation=cv2.INTER_LINEAR).reshape(q.shape + (3,)); k = np.clip(q * 4, 0, 1)[..., None]
    f = up * (1 - k) + a / np.maximum(q, 1e-5)[..., None] * k
A[..., :3] = np.where(known[..., None], col, f)
Image.fromarray((A.clip(0, 1) * 255).astype(np.uint8), "RGBA").save(prefix + "_albedo.png"); Image.fromarray((N.clip(0, 1) * 255).astype(np.uint8)).save(prefix + "_normal.png")
json.dump(out, open(prefix + "_cards.json", "w"))
d = (A[..., :3] * 255).clip(0, 255).astype(np.uint8); d[A[..., 3] < .1] = (150, 165, 180); d = d.copy()
for n in out:
    q = out[n]["lods"]["full"]
    for t in q["t"]: cv2.polylines(d, [np.array([[q["uv"][i][0] * ATL, (1 - q["uv"][i][1]) * ATL] for i in t], np.int32)], True, (255, 220, 0), 2)
Image.fromarray(d).resize((1024, 1024)).save("renders/pines/boughs_atlas.jpg", quality=92)
