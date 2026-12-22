# Paints the tent body's textures in the plan layout of tent_geo.py, all procedural, no source images:
#   tent_body_albedo/normal/ms 1024  roof cap and door in full colour, walls a shade darker, charcoal tub, mesh windows
# The other tent textures (ripstop, tiling fabric) are unchanged since 12-02 and are not made here.
# The median of the cap colour must stay (0.596, 0.584, 0.525): the 20 colour materials are tinted against it (R9Tents).
# Usage: python make_tent_tex.py <out dir>
import sys, os
import numpy as np
from PIL import Image
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from tent_geo import *
OUT = sys.argv[1]; N = 1024; SS = 2; M = N * SS


def save(a, name):
    a = np.clip(a[::-1], 0, 1); im = Image.fromarray((a * 255 + .5).astype(np.uint8))
    im = im.resize((N, N), Image.BOX)
    p = os.path.join(OUT, name); im.convert("RGB").save(p, quality=95) if name.endswith("jpg") else im.save(p); print(name)


def inside(sd, soft=0.002): return np.clip(0.5 - sd / soft, 0, 1)          # 1 where sd < 0, antialiased (metres)
def ridge(d, wd): return np.exp(-(d / wd) ** 2)


t = (np.arange(M) + .5) / M * 2 - 1
A, B = np.meshgrid(t, t); U, V = w(A), w(B)
P = np.where(np.abs(V) >= np.abs(U), np.where(V > 0, 0, 2), np.where(U > 0, 1, 3))
S = np.maximum(np.abs(U), np.abs(V)); Q = np.choose(P, [U, -V, -U, V]) / np.maximum(S, 1e-6)
X, Y, Z = pt(P, S, Q)
xl = H * S * Q                                         # across the panel, metres
dr = H * S * (1 - np.abs(Q))                           # to the pole line
rs = np.random.RandomState(4)


def blur(px, amp):
    n = max(2, M // (px * SS)); s = rs.rand(n, n)
    return (np.asarray(Image.fromarray((s * 255).astype(np.uint8)).resize((M, M), Image.BICUBIC), float) / 255 - .5) * 2 * amp


front = P == 0
dsd = np.where(front, door_sd(X, Y), 9.0); dw = np.where(front, door_win_sd(X, Y), 9.0)
y0, y1, qm = WIN
wsd = np.where(front, 9.0, np.maximum(np.maximum(y0 - Y, Y - y1), np.abs(xl) - qm * H * S))
ce = (S - cap_edge(P, Q)) * 1.6                        # metres-ish below the cap's edge
main = np.array([0.596, 0.584, 0.525])
k = 0.78 + 0.22 * inside(ce) + 0.22 * inside(dsd) * (1 - inside(ce))
k = k * (1 + blur(24, .02) + blur(120, .02))
col = main * k[..., None]
sm = np.full((M, M), .32); ao = np.ones((M, M)); h = np.zeros((M, M))


def lay(mask, c, rough=None):
    global col, sm
    col = col * (1 - mask[..., None]) + np.asarray(c)[None, None] * mask[..., None]
    if rough is not None: sm = sm * (1 - mask) + rough * mask


# shade the wall right under the cap
ao *= 1 - .45 * np.exp(-np.maximum(ce, 0) / .05) * (ce > 0)
col *= (1 - .22 * np.exp(-np.maximum(ce, 0) / .07) * (ce > 0))[..., None]
# seams: lower wall, cap ribs, pole lines, door hem
seam = ridge(Y - .30, .004) * (ce > .03) * (dsd > .02) * 1.0
h += .0014 * seam; col *= (1 - .18 * seam)[..., None]
hem = ridge(dsd + .035, .003) * inside(ce * -1); h += .0012 * hem; col *= (1 - .15 * hem)[..., None]
capseam = ridge(ce + .045, .004); h += .0014 * capseam; col *= (1 - .2 * capseam)[..., None]
lay(inside(dr - .020), (.16, .16, .16), .35)
h += .0014 * ridge(dr - .020, .004)
# mesh windows: a fine dark net
net = (.5 + .5 * np.sin(np.arange(M) * np.pi / SS / 1.5))[None, :] * (.5 + .5 * np.sin(np.arange(M) * np.pi / SS / 1.5))[:, None]
for sd in (wsd, dw):
    m = inside(sd); fog = .10 + .05 * net + .05 * np.clip((Y - .4) / .4, 0, 1)
    col = col * (1 - m[..., None]) + (fog[..., None] * np.array([.95, 1, 1.02])) * m[..., None]; sm = sm * (1 - m) + .12 * m
    h += .0003 * net * m; ao *= 1 - .25 * ridge(sd, .02) * (sd < 0)
# tub and its taped seam
m = inside(Y - TUB); lay(m, (.115, .12, .13), .5); h += .002 * ridge(Y - TUB, .004)
col *= (1 - .25 * ridge(Y - .004, .02))[..., None]
# corner reinforcements
rr = np.sqrt((np.abs(X) - H) ** 2 + (np.abs(Z) - H) ** 2 + Y ** 2)
lay(inside(rr - .20), (.09, .092, .1), .4); h += .0013 * ridge(rr - .20, .004)
# tension: soft pulls from the corners and off the poles, loose waves elsewhere
soft = (1 - inside(wsd)) * (1 - inside(dw))
ang = np.arctan2(Y, dr + 1e-6)
h += .0016 * np.sin(ang * 34 + 2 * np.sin(rr * 7)) * np.exp(-rr / .32) * np.clip((rr - .2) / .08, 0, 1) * soft
h += .0012 * np.sin(Y * 38 + 1.5 * np.sin(xl * 5)) * np.exp(-dr / .07) * soft
h += (blur(70, .0045) + blur(28, .0010)) * soft + blur(10, .00012)
pp = np.array([X, Y, Z])
du = np.maximum(np.linalg.norm(np.gradient(pp, axis=2), axis=0), 3e-4); dv = np.maximum(np.linalg.norm(np.gradient(pp, axis=1), axis=0), 3e-4)
n = np.stack([-np.gradient(h, axis=1) / du, -np.gradient(h, axis=0) / dv, np.ones_like(h)], -1); n /= np.linalg.norm(n, axis=-1, keepdims=True)
save(col, "tent_body_albedo.jpg"); save(n * .5 + .5, "tent_body_normal.png")
save(np.stack([0 * ao, ao, 0 * ao, sm], -1), "tent_body_ms.png")
