# Patch the RED_SIM VRCLV Fog froxel shaders in place (paid asset: the shaders stay out of every repo).
#
# Problem (Cor 12-02 round 3 #11, "the lights still get a weird cutoff when they're at the edge of your vision in VR"):
# in VR the fog manager passes no projection (VolumetricFogManager.UpdateMainCameraGlobals leaves projectionParams at
# zero when StereoEnabled), so every froxel pass falls back to unity_CameraProjection and takes only its focal lengths
# _m00/_m11. That builds a SYMMETRIC froxel frustum of the eye's total width around the eye's forward axis. A headset
# eye's frustum is off-centre (_m02/_m12 != 0: it reaches further to the outside than to the nose), so the outer
# strip of each eye lies outside the froxel grid. The resolve then clamps the lookup (saturate(froxelUV)) and those
# pixels read the edge froxel column: the lamp glow in the fog stops or smears in a band at the edge of vision, and
# moves with your head. Flat screens are symmetric, which is why it only shows in VR.
# Fix: wherever the fallback focal is used, divide it by (1 + |_m02|, 1 + |_m12|) plus a 4 % margin (for the frame
# the volume lags a fast head turn), so the symmetric grid encloses the whole off-centre eye frustum. Build, light
# mask, right-eye resample and resolve all use the same expression, so the grid mapping stays consistent; the grid has
# the same cell count, spread ~10-20 % wider. Desktop (projection given by the manager) is untouched.
#
# Run after every (re)import of VRCLV Fog, with the other redsim_fog_*.py patches. --check only reports.
import sys, pathlib
args = [a for a in sys.argv[1:] if not a.startswith("--")]
check = "--check" in sys.argv
proj = pathlib.Path(args[0] if args else r"D:\VRChat Worlds\Campsite\Unity")
froxel = proj / "Assets/RED_SIM/VRCLV Fog/Shaders/Froxel"
MARK = "CAMPSITE_VR_FROXEL"
F2 = "abs(float2(unity_CameraProjection._m00, unity_CameraProjection._m11))"
F2_NEW = ("(" + F2 + " / (1.04 + abs(float2(unity_CameraProjection._m02, unity_CameraProjection._m12)))) /* " + MARK
          + ": see Campsite/Unity/Tools/redsim_fog_vrfrustum.py */")
F1 = "abs(unity_CameraProjection._m00)"
F1_NEW = "(" + F1 + " / (1.04 + abs(unity_CameraProjection._m02))) /* " + MARK + " */"
# file: (float2 occurrences, float occurrences) expected
files = {"VRCLVFogFroxelBuild.shader": (2, 0), "VRCLVFogFroxelBuildLight.cginc": (1, 1), "VRCLVFogFroxelResolve.shader": (1, 0)}
ok = True
for name, (n2, n1) in files.items():
    p = froxel / name
    s = p.read_text(encoding="utf-8")
    if MARK in s:
        print("already patched", name); continue
    c2, c1 = s.count(F2), s.count(F1)
    if c2 != n2 or c1 != n1:
        print(f"UNEXPECTED {name}: {c2} float2 / {c1} float fallbacks (expected {n2} / {n1}): not patched"); ok = False; continue
    if check:
        print(f"would patch {name}: {c2} + {c1} fallbacks"); continue
    s = s.replace(F2, F2_NEW).replace(F1, F1_NEW)
    p.write_text(s, encoding="utf-8", newline="\n")
    print(f"patched {name}: {c2} + {c1} fallbacks")
# r31: the near-lights fog fade rides on the same chain (redsim_fog_nearlights.py reads the same arguments, --check too)
import runpy
try:
    runpy.run_path(str(pathlib.Path(__file__).with_name("redsim_fog_nearlights.py")), run_name="__main__")
except SystemExit as e:
    ok = ok and not e.code
sys.exit(0 if ok else 1)
