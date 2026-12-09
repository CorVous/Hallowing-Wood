# TRIED 12-08, NOT APPLIED: contrast 0.06 / 0.12 / 10 (no refinement) changed laptop GPU time by -0.1 to -0.3 ms.
# SamplesPerFroxel 1 saved 0.5-1.05 ms, so most subsample cost is the 1-in-8 refresh rows, which always take every sample.
# Patch the RED_SIM VRCLV Fog shaders in place (paid asset: the shaders stay out of every repo).
#
# 12-08 laptop perf, test. The froxel build refines a fog cell with up to SamplesPerFroxel light samples when the cell's
# light differs from the last build or from its depth neighbours by more than 3% (VRCLV_FOG_ADAPTIVE_CONTRAST). Lantern
# glows and the moving noise make many cells pass that test. A global _UdonFogAdaptive (> 0) replaces the 3% so its
# cost and look can be measured; 0 (the default) keeps 3%.
#  - Froxel/VRCLVFogFroxelBuildLight.cginc
#
# Run after every (re)import of VRCLV Fog, after the other redsim_fog_*.py patches.
#   python -I redsim_fog_adaptive.py [path to Unity project] [--check]
import sys, pathlib
args = [a for a in sys.argv[1:] if not a.startswith("--")]
check = "--check" in sys.argv
proj = pathlib.Path(args[0] if args else r"D:\VRChat Worlds\Campsite\Unity")
shaders = proj / "Assets/RED_SIM/VRCLV Fog/Shaders"
MARK = "CAMPSITE_FOG_ADAPTIVE"

edits = {
    "Froxel/VRCLVFogFroxelBuildLight.cginc": [
        ("#define VRCLV_FOG_ADAPTIVE_CONTRAST 0.03\n",
         f"// {MARK}: see Campsite/Unity/Tools/redsim_fog_adaptive.py. Global _UdonFogAdaptive > 0 replaces the 3%.\n"
         "float _UdonFogAdaptive;\n"
         "#define VRCLV_FOG_ADAPTIVE_CONTRAST (_UdonFogAdaptive > 0.0 ? _UdonFogAdaptive : 0.03)\n"),
    ],
}

ok = True
for name, subs in edits.items():
    p = shaders / name
    if not p.exists():
        print("MISSING", p); ok = False; continue
    s = p.read_text(encoding="utf-8")
    if MARK in s:
        print("fog adaptive already patched", name); continue
    bad = [old for old, _ in subs if s.count(old) != 1]
    if bad:
        print(f"UNEXPECTED {name}: anchor(s) not found once, not patched:", *[repr(b[:70]) for b in bad]); ok = False; continue
    if check:
        print(f"would patch {name}: {len(subs)} edits"); continue
    for old, new in subs:
        s = s.replace(old, new)
    p.write_text(s, encoding="utf-8", newline="\n")
    print(f"fog adaptive patched {name}: {len(subs)} edits")
sys.exit(0 if ok else 1)
