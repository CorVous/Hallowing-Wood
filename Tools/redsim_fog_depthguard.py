# Patch the RED_SIM VRCLV Fog resolve shader in place (the shader itself stays out of every repo: paid asset).
#
# Problem: the fog ends each view ray at _CameraDepthTexture. Anything that is drawn but missing from that texture
# (avatar materials without a ShadowCaster pass, some VRChat avatar shaders, cutout parts) gets the fog of whatever
# lies behind it, so it looks veiled as if far away.
# Fix ("depth guard"): the fog pass writes the depth texture's own depth (nudged 1 % + 2 cm toward the camera) as
# SV_Depth and tests it against the real z-buffer (ZTest LEqual). Where the z-buffer holds something nearer than the
# depth texture knows about, the fog fails the test and that pixel keeps its own color. World surfaces are in both
# buffers and fog exactly as before. Mirror passes skip the guard (their depth texture is optional).
# Global _UdonFogNoDepthGuard = 1 (settable from Udon) turns the guard off, for A/B tests.
#
# Run after every (re)import of VRCLV Fog:  python -I redsim_fog_depthguard.py [path to Unity project]
import sys, pathlib
proj = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else r"D:\VRChat Worlds\Campsite\Unity")
p = proj / "Assets/RED_SIM/VRCLV Fog/Shaders/Froxel/VRCLVFogFroxelResolve.shader"
s = p.read_text(encoding="utf-8")
if "CAMPSITE_DEPTH_GUARD" in s:
    print("already patched", p)
    import runpy; runpy.run_path(str(pathlib.Path(__file__).with_name("redsim_fog_farclamp.py")), run_name="__main__"); sys.exit(0)

def sub(old, new):
    global s
    assert s.count(old) == 1, ("anchor not found once", old)
    s = s.replace(old, new)

sub("        ZTest Off\n", "        ZTest LEqual   // CAMPSITE_DEPTH_GUARD (was Off)\n")
sub("""            float4 FragFogBox(FogSurface surface, fixed faceSign : VFACE) : SV_Target {
                float4 fog = VRCLVFogResolveFog(surface, faceSign);
                return float4(fog.rgb * _VRCLVFogOpacity, lerp(1.0, fog.a, _VRCLVFogOpacity));
            }""",
"""            // CAMPSITE_DEPTH_GUARD: see Campsite/Unity/Tools/redsim_fog_depthguard.py
            float _UdonFogNoDepthGuard;
            float VRCLVFogGuardDepth(FogSurface surface) {
                #if defined(UNITY_REVERSED_Z)
                const float nearRaw = 1.0;
                #else
                const float nearRaw = 0.0;
                #endif
                [branch] if (_UdonFogNoDepthGuard > 0.5 || VRCLVFogIsMirrorPass())
                    return nearRaw;
                float raw = VRCLVFogSampleSceneRawDepth(surface.depthUV);
                #if defined(UNITY_REVERSED_Z)
                [branch] if (raw <= 0.0) return 0.0;   // sky: the far plane, any z-buffer value passes LEqual
                #else
                [branch] if (raw >= 1.0) return 1.0;
                #endif
                float eye = LinearEyeDepth(raw);
                eye = max(eye * 0.99 - 0.02, _ProjectionParams.y);
                return saturate((rcp(eye) - _ZBufferParams.w) / _ZBufferParams.z);
            }

            float4 FragFogBox(FogSurface surface, fixed faceSign : VFACE, out float depth : SV_Depth) : SV_Target {
                float4 fog = VRCLVFogResolveFog(surface, faceSign);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(surface);
                depth = VRCLVFogGuardDepth(surface);
                return float4(fog.rgb * _VRCLVFogOpacity, lerp(1.0, fog.a, _VRCLVFogOpacity));
            }""")
p.write_text(s, encoding="utf-8", newline="\n")
print("patched", p)
import runpy; runpy.run_path(str(pathlib.Path(__file__).with_name("redsim_fog_farclamp.py")), run_name="__main__")
