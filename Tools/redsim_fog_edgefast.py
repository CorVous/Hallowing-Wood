# Patch the RED_SIM VRCLV Fog resolve shader in place (paid asset). Run AFTER redsim_fog_edgefog.py, redsim_fog_edgeheight.py
# and redsim_fog_depthguard.py, after every (re)import of VRCLV Fog.
#
# 12-15 (VR GPU pass): the white-out band at the wrap lines cost 0.8 to 1.1 ms in VR at every spot, also where no band is in
# view: each screen pixel set up its view ray a second time and summed 8 stretches times 4 sides. The band only exists where
# |x| or |z| is past (line - ramp), and along a straight ray both peak at one of its two ends, so a ray whose ends are both
# inside that line has a band depth of exactly 0 and can stop there. Same picture, 0.57 to 0.96 ms less
# (old and new in one build, five spots, CorDesk, Full, SteamVR's GPU times).
#   python -I redsim_fog_edgefast.py [path to Unity project]
import sys, pathlib
proj = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else pathlib.Path(__file__).resolve().parents[1]
p = proj / "Assets/RED_SIM/VRCLV Fog/Shaders/Froxel/VRCLVFogFroxelResolve.shader"
s = p.read_text(encoding="utf-8")
MARK = "CAMPSITE_EDGE_FAST"
if MARK in s:
    print("edge fast already patched", p); sys.exit(0)
assert "CAMPSITE_EDGE_HEIGHT" in s, "run redsim_fog_edgeheight.py first"
old1 = "                [unroll] for (int seg = 0; seg < 8; seg++) {\n                    float s0 = lerp(a, b, seg / 8.0);\n"
old2 = "                        tau += w * CampsEdgeDepth(origin, dir, s0, s1);\n                }\n"
assert s.count(old1) == 1 and s.count(old2) == 1, "anchors not found once"
s = s.replace(old1, """                // CAMPSITE_EDGE_FAST: see Tools/redsim_fog_edgefast.py. |x| and |z| peak at an end of the ray: no end in the band, no band.
                float2 endA = abs(origin.xz + dir.xz * a);
                float2 endB = abs(origin.xz + dir.xz * b);
                [branch] if (max(max(endA.x, endA.y), max(endB.x, endB.y)) > _UdonCampEdgeFog.x - _UdonCampEdgeFog.y) {
""" + old1)
s = s.replace(old2, old2 + "                }\n")
p.write_text(s, encoding="utf-8", newline="\n")
print("edge fast patched", p)
