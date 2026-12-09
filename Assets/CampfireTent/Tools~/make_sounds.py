# Builds the kit's sounds. Crackle loops are synthesised here (noise bed + random pops, seamless loop); the
# one-shots are Kenney CC0 clips, trimmed and mixed. Usage: python -I make_sounds.py <kenney wav dir> <out dir>
# Needs ffmpeg on PATH (wav -> ogg).
import sys, os, wave, subprocess
import numpy as np
SRC, OUT = sys.argv[1], sys.argv[2]
os.makedirs(OUT, exist_ok=True)
SR = 44100
rng = np.random.default_rng(11)

def load(name):
    w = wave.open(os.path.join(SRC, name + ".wav")); assert w.getframerate() == SR
    return np.frombuffer(w.readframes(w.getnframes()), np.int16).astype(np.float32) / 32768.0

def onepole_lp(x, fc):
    a = np.exp(-2 * np.pi * fc / SR); y = np.empty_like(x); s = 0.0
    for i in range(len(x)): s = (1 - a) * x[i] + a * s; y[i] = s
    return y

def lp_fft(x, fc, hp=0.0, circular=True):
    X = np.fft.rfft(x); f = np.fft.rfftfreq(len(x), 1 / SR)
    g = 1 / np.sqrt(1 + (f / fc) ** 4)
    if hp > 0: g *= 1 / np.sqrt(1 + (hp / np.maximum(f, 1e-3)) ** 4)
    return np.fft.irfft(X * g, len(x))

def write(name, x, peak=0.9):
    x = x / (np.max(np.abs(x)) + 1e-9) * peak
    tmp = os.path.join(OUT, name + ".wav")
    w = wave.open(tmp, "wb"); w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR)
    w.writeframes((x * 32767).astype(np.int16).tobytes()); w.close()
    subprocess.run(["ffmpeg", "-loglevel", "error", "-y", "-i", tmp, "-c:a", "libvorbis", "-q:a", "5", os.path.join(OUT, name + ".ogg")], check=True)
    os.remove(tmp)
    print(name, round(len(x) / SR, 2), "s")

def pop(n, fc, decay):
    t = np.arange(n) / SR
    b = rng.standard_normal(n) * np.exp(-t / decay)
    return lp_fft(b, fc, hp=fc * 0.25, circular=False)

def crackle(seconds, bed_level, rate_small, rate_big, roar_fc):
    n = int(seconds * SR)
    # bed: soft flame roar, slowly breathing; circular FFT filtering keeps it seamless
    bed = lp_fft(rng.standard_normal(n), roar_fc, hp=60)
    breath = lp_fft(rng.standard_normal(n), 0.6)
    breath = 0.65 + 0.35 * breath / (np.max(np.abs(breath)) + 1e-9)
    x = bed / np.std(bed) * bed_level * breath
    # pops: many tiny ticks, fewer bright snaps; wrapped around the end so the loop has no seam
    for rate, amp, fcs, dec in ((rate_small, (0.05, 0.25), (2500, 7000), (0.0015, 0.006)), (rate_big, (0.3, 1.0), (1500, 5000), (0.004, 0.02))):
        k = rng.poisson(rate * seconds)
        for _ in range(k):
            at = rng.integers(0, n); d = rng.uniform(*dec); m = int(d * SR * 6)
            p = pop(m, rng.uniform(*fcs), d) * rng.uniform(*amp) / 0.3
            idx = (at + np.arange(m)) % n
            np.add.at(x, idx, p)
            if rng.random() < 0.35:   # snaps come in little bursts
                for j in range(rng.integers(1, 4)):
                    at2 = (at + rng.integers(200, 4000)) % n; idx = (at2 + np.arange(m)) % n
                    np.add.at(x, idx, p * rng.uniform(0.2, 0.6))
    return x

def tame(x, pct):   # soft-limit the loudest snaps so the loop is not one pop and silence
    k = np.percentile(np.abs(x), pct); return np.tanh(x / k)
write("fire_crackle_small", tame(crackle(14, 0.08, 9, 0.9, 900), 99.7), 0.8)
write("fire_crackle_big", tame(crackle(14, 0.22, 22, 2.5, 1400), 99.5), 0.9)

def env(n, a, d):
    t = np.arange(n) / SR
    return np.minimum(1, t / max(a, 1e-4)) * np.exp(-np.maximum(0, t - a) / d)

def whoosh(seconds, fc, a, d):
    n = int(seconds * SR)
    return lp_fft(rng.standard_normal(n), fc, hp=80) * env(n, a, d)

def mix(n, *parts):
    y = np.zeros(n, np.float32)
    for x, off, g in parts:
        o = int(off * SR); m = min(len(x), n - o); y[o:o + m] += x[:m] * g
    return y

def norm(x): return x / (np.max(np.abs(x)) + 1e-9)

# ignite: a soft rising whoosh
write("fire_ignite", whoosh(1.4, 900, 0.25, 0.35) , 0.7)
# match: Kenney knife slice (scrape) then a small flare
m = norm(load("kenney-rpg-audio__knifeSlice2"))
write("match_strike", mix(int(1.2 * SR), (m, 0, 0.8), (norm(whoosh(1.0, 1500, 0.06, 0.25)), 0.12, 0.45)), 0.85)
# lighter: Kenney metal latch (lid), a short flint-wheel scrape, a small flare
lat = norm(load("kenney-rpg-audio__metalLatch")); scr = norm(load("kenney-rpg-audio__drawKnife1"))[: int(0.18 * SR)]
scr = scr * env(len(scr), 0.005, 0.06)
write("lighter_click", mix(int(0.9 * SR), (lat, 0, 0.7), (scr, 0.18, 0.6), (norm(whoosh(0.6, 1200, 0.03, 0.15)), 0.22, 0.35)), 0.85)
# flint: Kenney draw knife 3 (steel scrape), trimmed
f = norm(load("kenney-rpg-audio__drawKnife3"))
write("flint_strike", f * env(len(f), 0.002, 0.25), 0.85)
# hiss: Kenney thruster noise, high-passed, fast attack, long tail, plus sizzle ticks
h = load("kenney-sci-fi-sounds__thrusterFire_000")[: int(2.4 * SR)]
h = lp_fft(h, 9000, hp=1800) * env(int(2.4 * SR), 0.03, 0.7)
siz = crackle(2.4, 0.0, 30, 0.0, 1000) * env(int(2.4 * SR), 0.02, 0.6)
write("water_hiss", norm(h) + 0.35 * norm(siz), 0.85)
# dig: Kenney snow footstep (gritty crunch), pitched down a little by resampling
d = load("kenney-impact-sounds__footstep_snow_001")
d2 = np.interp(np.arange(0, len(d), 0.85), np.arange(len(d)), d)
write("shovel_dig", d2, 0.85)
# stake hits: Kenney wood impacts (as is)
for i in range(3):
    write("stake_hit_%d" % i, load("kenney-impact-sounds__impactWood_medium_00%d" % i), 0.85)
# paper tear: Kenney page flip (a quick paper rip)
write("paper_tear", load("kenney-rpg-audio__bookFlip2"), 0.85)
