# Patch the RED_SIM VRCLV Fog resolve shader in place (paid asset: the shader stays out of every repo).
#
# The world's edge (Cor 12-03: "The fog gets decently dense at the edge, but I can still see past it. Could you make it
# so thick that I can't see anything at all? Like, can't even see a foot ahead."). CampsiteWrapper only raises the
# fog's one global density as the player nears a wrap line, so from further in the edge stayed see-through. This adds a
# band of fog of its own along every wrap line, in world space:
#   extinction = S * u^2 per metre, u = (|x| - (line - ramp)) / ramp clamped to 0..1 (and likewise for z),
# i.e. nothing until `ramp` metres inside the line, rising to S at the line and staying S past it. Along a view ray each
# side's u is linear, so its optical depth has a closed form (antiderivative of saturate(u)^2: saturate(u)^3/3 +
# max(u-1,0)); the four sides are added (a corner counts twice: denser, which is fine there). The band is drawn in the
# fog's own colour at the eye's height (the medium's E / sigma of that layer, what a long ray of the authored fog
# converges to), behind the fog already computed for the ray:  rgb += T * (1 - Te) * colour,  T *= Te.
# Cost: a few dozen ALU and one more scene-depth read in the fog pass that runs anyway; rays that never reach a band
# leave after four compares. No extra pass, texture or keyword.
#
# Numbers come from shader globals set by CampsiteWrapper (Udon): _UdonCampEdgeFog = (line, ramp, S, on),
# _UdonCampEdgeFogColor (rgb: the colour when the fog has no medium, a: a brightness factor, 0 meaning 1). Unset globals are 0, so the band is off in the
# editor's scene view and wherever the wrapper does not run.
#
# Run AFTER redsim_fog_depthguard.py (and the other redsim_fog_* patches) after every (re)import of VRCLV Fog:
#   python -I redsim_fog_edgefog.py [path to Unity project]
# Idempotent. To undo: restore the file from a copy, or delete the CAMPSITE_EDGE_FOG block and call.
import sys, pathlib
proj = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else r"D:\VRChat Worlds\Campsite\Unity")
p = proj / "Assets/RED_SIM/VRCLV Fog/Shaders/Froxel/VRCLVFogFroxelResolve.shader"
s = p.read_text(encoding="utf-8")
if "CAMPSITE_EDGE_FOG" in s:
    print("edge fog already patched", p); sys.exit(0)
assert "CAMPSITE_DEPTH_GUARD" in s, "run redsim_fog_depthguard.py first (it rewrites FragFogBox, which this patch then edits)"

def sub(old, new):
    global s
    assert s.count(old) == 1, ("anchor not found once", old)
    s = s.replace(old, new)

func_anchor = "            // Opacity (VolumetricFogManager.Opacity) fades the whole fog: its light and how much it hides.\n"
sub(func_anchor, """            // CAMPSITE_EDGE_FOG: see Campsite/Unity/Tools/redsim_fog_edgefog.py
            // A white-out band along the wrap lines: extinction S * u^2, u from 0 at (line - ramp) to 1 at the line, per side.
            float4 _UdonCampEdgeFog;        // x: line (|x| or |z|), y: ramp (m), z: S, extinction per metre at the line, w: on (> 0.5)
            float4 _UdonCampEdgeFogColor;   // rgb: the band's colour when the fog has no medium, a: brightness (0 = 1)

            // integral of saturate(u)^2 for t in [a, b], u = c + k t (closed form, F(u) = saturate(u)^3 / 3 + max(u - 1, 0))
            float CampsEdgeSide(float c, float k, float a, float b) {
                float ua = c + k * a;
                float ub = c + k * b;
                [branch] if (max(ua, ub) <= 0.0)
                    return 0.0;                                   // the whole stretch is inside the band's start
                [branch] if (abs(ub - ua) < 1e-3) {
                    float m = saturate(0.5 * (ua + ub));
                    return m * m * (b - a);                       // level along this side: the value at the middle
                }
                float sa = saturate(ua);
                float sb = saturate(ub);
                float fa = sa * sa * sa * (1.0 / 3.0) + max(ua - 1.0, 0.0);
                float fb = sb * sb * sb * (1.0 / 3.0) + max(ub - 1.0, 0.0);
                return (fb - fa) * (b - a) / (ub - ua);
            }

            float CampsEdgeDepth(float3 origin, float3 dir, float a, float b) {
                float r = rcp(max(_UdonCampEdgeFog.y, 0.01));
                float c0 = (_UdonCampEdgeFog.y - _UdonCampEdgeFog.x) * r;   // u = x / ramp + c0 on the +x side
                float tau = CampsEdgeSide(c0 + origin.x * r, dir.x * r, a, b) + CampsEdgeSide(c0 - origin.x * r, -dir.x * r, a, b)
                          + CampsEdgeSide(c0 + origin.z * r, dir.z * r, a, b) + CampsEdgeSide(c0 - origin.z * r, -dir.z * r, a, b);
                return tau * _UdonCampEdgeFog.z;
            }

            // the band behind the fog already worked out for this ray, in the fog's own colour
            float4 CampsEdgeFog(float4 fog, FogSurface surface, fixed faceSign) {
                [branch] if (_UdonCampEdgeFog.w < 0.5)
                    return fog;
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(surface);
                bool mirrorPass;
                float3 origin;
                float3 dir;
                float a;
                float b;
                [branch] if (!VRCLVFogSetupFogRay(surface, faceSign, mirrorPass, origin, dir, a, b))
                    return fog;
                float te = exp(-CampsEdgeDepth(origin, dir, a, b));
                // the medium's own colour at the eye's height (bottom or top layer, or the Between mix; never the Top fade's clear air)
                float2 ramps = float2(VRCLVFogRamps(origin.y).x, 0.0);
                float sigma = VRCLVFogExtinction(ramps);
                float3 color = sigma > 1e-6 ? VRCLVFogEmission(ramps) / sigma : _UdonCampEdgeFogColor.rgb;
                color *= _UdonCampEdgeFogColor.a > 0.0 ? _UdonCampEdgeFogColor.a : 1.0;   // brightness, to match the lit fog in front
                fog.rgb += fog.a * (1.0 - te) * color;
                fog.a *= te;
                return fog;
            }

""" + func_anchor)

sub("                float4 fog = VRCLVFogResolveFog(surface, faceSign);\n",
    "                float4 fog = CampsEdgeFog(VRCLVFogResolveFog(surface, faceSign), surface, faceSign);   // CAMPSITE_EDGE_FOG\n")

p.write_text(s, encoding="utf-8", newline="\n")
print("edge fog patched", p)
