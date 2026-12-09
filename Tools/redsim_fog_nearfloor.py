# Patch the RED_SIM VRCLV Fog shaders in place (paid asset: the shaders stay out of every repo). Run AFTER
# redsim_fog_nearlights.py, after every (re)import of VRCLV Fog.
#
# Cor 12-04 (09:28 video, 31:58-35:39): holding the flashlight, its beam still lights the fog too much close by and it
# "stacks up" into haze; the lantern is perfect. ShackFlashlight sets _UdonFogLightNear while the local player holds a
# lit flashlight (x start, y = the beam's reach, z = a floor); this adds the floor: the local lights' fog is never cut to
# zero near the eye, it fades from z (very faint) at x up to full at y. z = 0 (the default, the lantern case) is the
# old behaviour exactly.
#   python -I redsim_fog_nearfloor.py [path to Unity project]
import sys, pathlib
proj = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else r"D:\VRChat Worlds\Campsite\Unity")
p = proj / "Assets/RED_SIM/VRCLV Fog/Shaders/VRCLVFogLightVolumes.cginc"
s = p.read_text(encoding="utf-8")
MARK = "CAMPSITE_NEAR_FLOOR"
if MARK in s:
    print("near floor already patched", p); sys.exit(0)
assert "CAMPSITE_NEAR_LIGHTS" in s, "run redsim_fog_nearlights.py first"
subs = [
    ("    return _UdonFogLightNear.y < 0.0 ? 1.0 : smoothstep(r.x, max(r.y, r.x + 1e-3), distance);\n",
     "    // " + MARK + ": z = a floor (0..1): the fog is never cut below it near the eye\n"
     "    return _UdonFogLightNear.y < 0.0 ? 1.0 : lerp(saturate(_UdonFogLightNear.z), 1.0, smoothstep(r.x, max(r.y, r.x + 1e-3), distance));\n"),
    ("    return _UdonFogLightNear.y < 0.0 ? 0.0 : max(CampsiteFogLightNearRange().x, 0.0);\n",
     "    return (_UdonFogLightNear.y < 0.0 || _UdonFogLightNear.z > 0.0) ? 0.0 : max(CampsiteFogLightNearRange().x, 0.0);   // " + MARK + "\n"),
]
for old, new in subs:
    assert s.count(old) == 1, ("anchor not found once", old)
    s = s.replace(old, new)
p.write_text(s, encoding="utf-8", newline="\n")
print("near floor patched", p)
