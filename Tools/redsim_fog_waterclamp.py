# Patch the RED_SIM VRCLV Fog resolve shader in place (paid asset: the shader stays out of every repo).
#
# Problem (Cor 12-01 VR test, 10:52): over the lake the fog doesn't fade cleanly into the water; at some angles it
# "clips into the ground". The water is transparent and not in _CameraDepthTexture, so every fog ray over the lake ran
# on through the water down to the lake bed: deep water got far more fog than the shallows, and the fog's edge traced
# the shape of the bed instead of the water surface.
# Fix ("water clamp"): a ray that goes down through the lake's surface level ends there. The level is baked in as a
# constant (no runtime cost beyond one divide). Mirror passes are left alone.
#
# The level comes from Campsite/_lake_level.txt (written on every export by CampsiteInteract), else the default below.
# Run after every (re)import of VRCLV Fog, and after the lake level changes (redsim_fog_farclamp.py runs it too).
import sys, pathlib, re
proj = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else r"D:\VRChat Worlds\Campsite\Unity")
p = proj / "Assets/RED_SIM/VRCLV Fog/Shaders/Froxel/VRCLVFogFroxelResolve.shader"
lvl_file = proj.parent / "_lake_level.txt"
level = float(lvl_file.read_text().strip()) if lvl_file.exists() else -10.89
s = p.read_text(encoding="utf-8")
block = """                // CAMPSITE_WATER_CLAMP level={lv}: see Campsite/Unity/Tools/redsim_fog_waterclamp.py
                [branch] if (!mirrorPass && renderCameraPosition.y > {lv} && rayDirection.y < -1e-4) {{
                    float waterDistance = ({lv} - renderCameraPosition.y) / rayDirection.y;
                    volumeEnd = min(volumeEnd, max(waterDistance, volumeStart));
                }}
""".format(lv=repr(round(level, 3)) )
if "CAMPSITE_WATER_CLAMP" in s:
    s2 = re.sub(r"                // CAMPSITE_WATER_CLAMP.*?\n                \}\n", lambda m: block, s, count=1, flags=re.S)
    if s2 == s:
        print("water clamp already patched at this level", p)
        import runpy; runpy.run_path(str(pathlib.Path(__file__).with_name("redsim_fog_vrfrustum.py")), run_name="__main__"); sys.exit(0)
    s = s2
else:
    old = """                if (!VRCLVFogSetupFogRay(surface, faceSign, mirrorPass, renderCameraPosition, rayDirection, volumeStart, volumeEnd))
                    return result;
"""
    assert s.count(old) == 1, "anchor not found once"
    s = s.replace(old, old + block)
p.write_text(s, encoding="utf-8", newline="\n")
print("water clamp patched at", round(level, 3), p)
import runpy; runpy.run_path(str(pathlib.Path(__file__).with_name("redsim_fog_vrfrustum.py")), run_name="__main__")
