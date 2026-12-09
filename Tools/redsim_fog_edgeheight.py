# Patch the RED_SIM VRCLV Fog resolve shader in place (paid asset). Run AFTER redsim_fog_edgefog.py, after every
# (re)import of VRCLV Fog.
#
# Cor 12-04 (09:28 video, 12:12): the white-out band at the wrap lines towers above all the trees from an open area;
# "maybe half as high and fade out". The band was uniform in height. Now its extinction is weighted by height above the
# eye: full up to CAMPS_EDGE_TOP metres over the eye, fading to nothing over CAMPS_EDGE_FADE metres above that (and
# full everywhere below, so you still can't see through it on foot). The ray's band depth is summed over 8 stretches,
# each with the closed form and its own height weight (at the stretch's middle).
#   python -I redsim_fog_edgeheight.py [path to Unity project]
import sys, pathlib
proj = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else r"D:\VRChat Worlds\Campsite\Unity")
p = proj / "Assets/RED_SIM/VRCLV Fog/Shaders/Froxel/VRCLVFogFroxelResolve.shader"
s = p.read_text(encoding="utf-8")
MARK = "CAMPSITE_EDGE_HEIGHT"
if MARK in s:
    print("edge height already patched", p); sys.exit(0)
assert "CAMPSITE_EDGE_FOG" in s, "run redsim_fog_edgefog.py first"
old = "                float te = exp(-CampsEdgeDepth(origin, dir, a, b));\n"
new = """                // CAMPSITE_EDGE_HEIGHT: see Campsite/Unity/Tools/redsim_fog_edgeheight.py
                float tau = 0.0;
                [unroll] for (int seg = 0; seg < 8; seg++) {
                    float s0 = lerp(a, b, seg / 8.0);
                    float s1 = lerp(a, b, (seg + 1) / 8.0);
                    float hy = (origin.y + dir.y * 0.5 * (s0 + s1)) - origin.y;   // height over the eye, mid-stretch
                    float w = 1.0 - saturate((hy - CAMPS_EDGE_TOP) / CAMPS_EDGE_FADE);
                    [branch] if (w > 0.0)
                        tau += w * CampsEdgeDepth(origin, dir, s0, s1);
                }
                float te = exp(-tau);
"""
assert s.count(old) == 1, "anchor not found once"
s = s.replace(old, new)
anchor = "            float4 _UdonCampEdgeFogColor;"
assert s.count(anchor) == 1
s = s.replace(anchor, "            #define CAMPS_EDGE_TOP 14.0    // " + MARK + ": full band up to this far over the eye (m)\n"
                      "            #define CAMPS_EDGE_FADE 16.0   // then fading to none over this (m)\n" + anchor)
p.write_text(s, encoding="utf-8", newline="\n")
print("edge height patched", p)
