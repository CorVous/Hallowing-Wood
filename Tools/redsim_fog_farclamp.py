# Patch the RED_SIM VRCLV Fog resolve shader in place (paid asset: the shader stays out of every repo).
#
# Problem (Cor 12-01, "squared off effect"): the fog box covers the whole 640 m map, but the world camera's far clip
# is 260 m. Seen from inside, the box's far faces lie beyond the far plane and get clipped, so in a screen rectangle
# where every face is past 260 m no fog pixel is drawn at all: a sharp-edged, darker, fogless block.
# Fix ("far clamp"): clamp each box vertex's clip-space depth to just inside the far plane. The fragment shader works
# from the interpolated object-space position and eye ray (unchanged), and writes its own SV_Depth (depth guard), so
# only the rasterizer's clipping changes.
#
# Run after every (re)import of VRCLV Fog (redsim_fog_depthguard.py runs it too).
import sys, pathlib
proj = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else r"D:\VRChat Worlds\Campsite\Unity")
p = proj / "Assets/RED_SIM/VRCLV Fog/Shaders/Froxel/VRCLVFogFroxelResolve.shader"
s = p.read_text(encoding="utf-8")
if "CAMPSITE_FAR_CLAMP" in s:
    print("far clamp already patched", p)
    import runpy; runpy.run_path(str(pathlib.Path(__file__).with_name("redsim_fog_waterclamp.py")), run_name="__main__"); sys.exit(0)
old = """                surface.positionCS = UnityObjectToClipPos(input.vertex);
                surface.depthUV = ComputeScreenPos(surface.positionCS);"""
assert s.count(old) == 1, "anchor not found once"
s = s.replace(old, """                surface.positionCS = UnityObjectToClipPos(input.vertex);
                // CAMPSITE_FAR_CLAMP: see Campsite/Unity/Tools/redsim_fog_farclamp.py
                [branch] if (surface.positionCS.w > 0.0) {
                    #if defined(UNITY_REVERSED_Z)
                    surface.positionCS.z = max(surface.positionCS.z, surface.positionCS.w * 1e-6);
                    #else
                    surface.positionCS.z = min(surface.positionCS.z, surface.positionCS.w * (1.0 - 1e-6));
                    #endif
                }
                surface.depthUV = ComputeScreenPos(surface.positionCS);""")
p.write_text(s, encoding="utf-8", newline="\n")
print("far clamp patched", p)
import runpy; runpy.run_path(str(pathlib.Path(__file__).with_name("redsim_fog_waterclamp.py")), run_name="__main__")
