# Patch the RED_SIM VRCLV Fog resolve shader in place (paid asset: the shader stays out of every repo).
#
# Swimming (Cor 12-02, Assets/Swim): with the camera under the lake, the air fog should not draw; the underwater look
# (Mochie Underwater Visuals: tint, depth fog, caustics) takes over. SwimPlayer sets the global _UdonCampUnderwater to 1
# while the local player's head is under the water and back to 0 when it comes up, so the fog is off only then (land
# below the lake level on the east side keeps its fog). Mirror passes are left alone.
#
# Run after every (re)import of VRCLV Fog, like redsim_fog_depthguard.py and redsim_fog_waterclamp.py. Idempotent.
# Never re-import the fog package to undo this: restore the file from a copy, or delete the CAMPSITE_UNDERWATER lines.
import sys, pathlib
proj = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else r"D:\VRChat Worlds\Campsite\Unity")
p = proj / "Assets/RED_SIM/VRCLV Fog/Shaders/Froxel/VRCLVFogFroxelResolve.shader"
s = p.read_text(encoding="utf-8")
if "CAMPSITE_UNDERWATER" in s:
    print("underwater switch already patched", p); sys.exit(0)

decl_anchor = "            float4 VRCLVFogResolveFog(FogSurface surface, fixed faceSign) {\n"
assert s.count(decl_anchor) == 1, "function anchor not found once"
s = s.replace(decl_anchor, """            // CAMPSITE_UNDERWATER: see Campsite/Unity/Tools/redsim_fog_underwater.py
            float _UdonCampUnderwater;
""" + decl_anchor)

ray_anchor = """                if (!VRCLVFogSetupFogRay(surface, faceSign, mirrorPass, renderCameraPosition, rayDirection, volumeStart, volumeEnd))
                    return result;
"""
assert s.count(ray_anchor) == 1, "ray anchor not found once"
s = s.replace(ray_anchor, ray_anchor + """                // CAMPSITE_UNDERWATER: the local head is under the lake: no air fog (the underwater look draws its own)
                [branch] if (!mirrorPass && _UdonCampUnderwater > 0.5)
                    return result;
""")
p.write_text(s, encoding="utf-8", newline="\n")
print("underwater switch patched", p)
