# Cassette songs to one loudness (Cor 12-03 VR playtest 14:41: "make sure the volumes are all kind of normalized").
# Every Assets/Cassettes/Audio/tape_*.ogg goes to -16 LUFS integrated (EBU R128): a plain gain, then a look-ahead peak
# limiter at -2.5 dBFS (the old shellac recordings' loudest moments are mostly clicks, so the limiter only shaves those;
# ffmpeg's loudnorm fell back to its pumping dynamic mode on these and missed two songs by 4 dB). The gain is measured,
# applied, measured again and corrected once. Mono 44.1 kHz Vorbis q3, same file names. The Unity importer's "normalize"
# (peak normalise) must be off for these, or it rescales each file by its own peak again (the staged .meta files do it).
#   python -I tapes_loudnorm.py <in dir> <out dir>   (run once 12-03 from the original files; results in tapes_loudnorm.txt.
#   Do not run it on its own output again: each run re-limits the peaks.)
import os, re, subprocess, sys, glob
src, dst = sys.argv[1], sys.argv[2]
TARGET, LIMIT = -16.0, 0.75
os.makedirs(dst, exist_ok=True)

def run(args): return subprocess.run(args, capture_output=True, text=True, encoding="utf-8", errors="replace")

def loudness(path):
    v = run(["ffmpeg", "-hide_banner", "-nostats", "-i", path, "-ac", "1", "-af", "ebur128=peak=true", "-f", "null", "-"]).stderr
    return float(re.findall(r"I:\s+(-?[\d.]+) LUFS", v)[-1]), float(re.findall(r"Peak:\s+(-?[\d.]+) dBFS", v)[-1])

def encode(f, out, gain):
    run(["ffmpeg", "-hide_banner", "-nostats", "-y", "-i", f, "-ac", "1", "-ar", "44100",
         "-af", f"volume={gain:.2f}dB,alimiter=limit={LIMIT}:attack=2:release=60:level=false:latency=true",
         "-c:a", "libvorbis", "-q:a", "3", out])

rows = []
for f in sorted(glob.glob(os.path.join(src, "tape_*.ogg"))):
    name = os.path.basename(f); out = os.path.join(dst, name)
    i0, p0 = loudness(f)
    gain = TARGET - i0
    encode(f, out, gain)
    i1, _ = loudness(out)
    gain += TARGET - i1                     # the limiter took some loudness: correct once
    encode(f, out, gain)
    i2, p2 = loudness(out)
    rows.append(f"{name}\tin {i0:.1f} LUFS, peak {p0:.1f} dBTP\tgain {gain:+.1f} dB\tout {i2:.1f} LUFS, peak {p2:.1f} dBTP")
    print(rows[-1], flush=True)
open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "tapes_loudnorm.txt"), "w").write("\n".join(rows) + "\n")
