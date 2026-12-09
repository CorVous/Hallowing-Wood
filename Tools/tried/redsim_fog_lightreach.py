# TRIED 12-08, NOT APPLIED: reach 0.5 / 0.35 / 0.25 of the range changed laptop GPU time by 0 to -0.35 ms (within noise),
# while PointLights off saved 0.5-1.6 ms. The per-light loop is not where the fog point lights cost (see redsim_fog_adaptive.py).
# Patch the RED_SIM VRCLV Fog shaders in place (paid asset: the shaders stay out of every repo).
#
# 12-08 laptop perf. The froxel build evaluates, for every light sample of every fog cell, each Light Volumes point light
# whose range covers the sample (up to the manager's overdraw cap, 12). The range comes from the manager's brightness
# cutoff, which is set for lighting surfaces (Full 0.05: a lamp reaches ~200 m), so cells far from any lantern still
# loop over many lanterns whose glow in the fog there is a few percent at most. Measured: fog point lights cost
# 0.4-1.3 ms of GPU on the laptop (most at the bus stop, among the lanterns).
# Change ("fog light reach"): a global _UdonFogLightReach (fraction of each light's range, 0 = off, the default) limits
# how far a light lights the fog; past 70% of that reach its fog fades out smoothly (no visible sphere edge), past it the
# light is skipped and takes no overdraw slot. Surfaces are lit as before; only the fog changes.
#  - VRCLVFogLightVolumes.cginc, VRCLVFogPointLightVolumeL0 (the froxel build's LV point lights).
#
# Run after every (re)import of VRCLV Fog, after the other redsim_fog_*.py patches.
#   python -I redsim_fog_lightreach.py [path to Unity project] [--check]
import sys, pathlib
args = [a for a in sys.argv[1:] if not a.startswith("--")]
check = "--check" in sys.argv
proj = pathlib.Path(args[0] if args else r"D:\VRChat Worlds\Campsite\Unity")
shaders = proj / "Assets/RED_SIM/VRCLV Fog/Shaders"
MARK = "CAMPSITE_FOG_REACH"

edits = {
    "VRCLVFogLightVolumes.cginc": [
        ("void VRCLVFogPointLightVolumeL0(float3 worldPos, float analyticMode, inout float3 L0) {\n",
         f"// {MARK}: see Campsite/Unity/Tools/redsim_fog_lightreach.py. Fraction of each light's range that lights the fog (0: all of it).\n"
         "float _UdonFogLightReach;\n"
         "void VRCLVFogPointLightVolumeL0(float3 worldPos, float analyticMode, inout float3 L0) {\n"),
        ("        [branch] if (VRCLVFogLightIsAnalytic(pid, analyticMode)) continue;\n\n"
         "        float3 l0;\n"
         "        float shadow;\n"
         "        if (VRCLVFogPointLightContributionL0(pid, worldPos, l0, shadow)) {\n"
         "            L0 += l0 * shadow;\n",
         "        [branch] if (VRCLVFogLightIsAnalytic(pid, analyticMode)) continue;\n\n"
         f"        // {MARK}: the fog's own reach; fades out over its last 30%\n"
         "        float reachWeight = 1.0;\n"
         "        [branch] if (_UdonFogLightReach > 0.0) {\n"
         "            float3 reachDelta = _UdonPointLightVolumePosition[pid].xyz - worldPos;\n"
         "            float reachSq = _UdonPointLightVolumeCustomID[pid].z * (_UdonFogLightReach * _UdonFogLightReach);\n"
         "            float reachDistSq = dot(reachDelta, reachDelta);\n"
         "            if (reachDistSq >= reachSq) continue;\n"
         "            reachWeight = 1.0 - smoothstep(0.49 * reachSq, reachSq, reachDistSq);\n"
         "        }\n\n"
         "        float3 l0;\n"
         "        float shadow;\n"
         "        if (VRCLVFogPointLightContributionL0(pid, worldPos, l0, shadow)) {\n"
         "            L0 += l0 * (shadow * reachWeight);\n"),
    ],
}

ok = True
for name, subs in edits.items():
    p = shaders / name
    if not p.exists():
        print("MISSING", p); ok = False; continue
    s = p.read_text(encoding="utf-8")
    if MARK in s:
        print("fog light reach already patched", name); continue
    bad = [old for old, _ in subs if s.count(old) != 1]
    if bad:
        print(f"UNEXPECTED {name}: anchor(s) not found once, not patched:", *[repr(b[:70]) for b in bad]); ok = False; continue
    if check:
        print(f"would patch {name}: {len(subs)} edits"); continue
    for old, new in subs:
        s = s.replace(old, new)
    p.write_text(s, encoding="utf-8", newline="\n")
    print(f"fog light reach patched {name}: {len(subs)} edits")
sys.exit(0 if ok else 1)
