# Patch VRC Light Volumes' shader include in place (the package is not in git). Run after every (re)import of the package.
# 12-15 (VR GPU pass): every lit pixel works out a GGX highlight for each of the 12 point lights in range, and with a reach of
# about 190 m most of them are far lanterns whose highlight is far below one step of the screen's brightness. The peak of the
# highlight is bounded by the light's strength over the roughness squared: under 0.02 of that bound the highlight is skipped.
# The light itself (diffuse, reach, colour) is untouched. 0.2 to 0.3 ms less at the bus and camp, nothing by the lake.
#   python -I lightvolumes_far_specular.py [path to Unity project]
import sys, pathlib
proj = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else pathlib.Path(__file__).resolve().parents[1]
p = proj / "Packages/red.sim.lightvolumes/Shaders/LightVolumes.cginc"
s = p.read_bytes().decode("utf-8")
MARK = "CAMPSITE_FAR_SPECULAR"
if MARK in s:
    print("far specular already patched"); sys.exit(0)
nl = "\r\n" if "\r\n" in s else "\n"
old = "        specular += LV_SpecularBRDFDirection(f0,"
assert s.count(old) == 1, "anchor not found once"
s = s.replace(old, "        [branch] if (max(l0.r, max(l0.g, l0.b)) > 0.02 * specularRoughnessSq)   // " + MARK + ": see Tools/lightvolumes_far_specular.py" + nl + old)
p.write_bytes(s.encode("utf-8"))
print("far specular patched", p)
