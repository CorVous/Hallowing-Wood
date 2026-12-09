# Patch RED_SIM GPU Rain in place (paid asset: its files stay out of every repo) so rain lands on the lake's surface.
#
# Problem (Cor 12-02 VR test #17, 8:30): "make it so that the rain collides with the water surface as well". GPU Rain
# finds where drops land from a top-down depth capture (a camera that renders the rain's Surface Layers into a depth
# texture, resolved into a height map by "Hidden/RED_SIM/GPU Rain Surface Depth Resolve"). The lake water is a
# transparent sheet that writes no depth, so the capture sees the lake bed: streaks fell through the water to the bed,
# and the ripples and splashes were drawn down there.
# Fix ("lake surface"): the resolve stops a capture ray at the lake's level when the ground it found is deeper, but only
# where the lake's water sheet is (a small mask texture, one texel per 4 m sheet cell), so dry hollows below the lake
# level elsewhere keep their ground. Those texels become a flat, up-facing ripple surface: drops end at the water and
# throw ripples and splashes there. Anything of the no-ripple capture (pickups) above the water still wins.
# The level, the mask and its placement are material values set by our editor code on every export
# (CampLightsSetup.RainLake, from CampsiteBuild.LakeLevel = what _lake_level.txt holds); without them (_CampRainLake.y
# = 0) the resolve is unchanged. The resolve had no world origin for a texel, so RainParticleManager.cs also hands the
# capture's near-plane origin to the resolve material (one SetVector, the value it already gives the rain material).
#
# Two files: Shaders/Rain Surface Capture.shader and Runtime/RainParticleManager.cs (U# recompiles it on import).
# Run after every (re)import of GPU Rain. Idempotent (re-running replaces the patched blocks with this version).
# Never re-import the package to undo it: restore the two files from a copy, or delete the CAMPSITE_RAIN_LAKE lines.
import sys, pathlib, re
proj = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else r"D:\VRChat Worlds\Campsite\Unity")
root = proj / "Assets/RED_SIM/GPU Rain"
TAG = "CAMPSITE_RAIN_LAKE"

def patch(path, steps):
    s = path.read_text(encoding="utf-8")
    orig = s
    for name, anchor, block, where in steps:
        # drop an earlier version of this block, then insert the current one at its anchor
        s = re.sub(r"[ \t]*// " + TAG + r" begin " + name + r"\b[^\n]*\n.*?// " + TAG + r" end " + name + r"\n", "", s, flags=re.S)
        assert s.count(anchor) == 1, f"{path.name}: anchor for {name} not found once"
        s = s.replace(anchor, block + anchor if where == "before" else anchor + block)
    if s == orig:
        print("already patched", path); return
    path.write_text(s, encoding="utf-8", newline="\n")
    print("patched", path)

def blk(name, indent, body):
    pad = " " * indent
    return f"{pad}// {TAG} begin {name}: see Campsite/Unity/Tools/redsim_rain_lake.py\n" + body + f"{pad}// {TAG} end {name}\n"

# ---- the resolve shader ---------------------------------------------------------------------------------------------
shader = root / "Shaders/Rain Surface Capture.shader"
props_anchor = '        [HideInInspector] _RainBaseSurfaceType ("Base Surface Type", Float) = 0.5\n'
props = blk("props", 8, """        [HideInInspector] _CampRainLakeMask ("Campsite lake sheet mask", 2D) = "black" {}
        [HideInInspector] _CampRainLakeRect ("Campsite lake mask: x0, z0, 1/width, 1/depth", Vector) = (0, 0, 0, 0)
        [HideInInspector] _CampRainLake ("Campsite lake: level, on", Vector) = (0, 0, 0, 0)
""")
decl_anchor = "            float4 _RainCaptureDirection;\n"
decl = blk("decl", 12, """            float4 _RainCaptureOrigin;          // the capture's near-plane origin (RainParticleManager, patched)
            sampler2D _CampRainLakeMask;
            float4 _CampRainLakeRect;
            float4 _CampRainLake;
""")
clamp_anchor = "                bool useNoRippleDepth = false;\n"
clamp = blk("clamp", 16, """                // the lake: a ray that finds ground (or nothing) below the lake level inside the water sheet ends at the water
                bool campWater = false;
                [branch] if (_RainBaseSurfaceType < 0.75 && _CampRainLake.y > 0.5 && _RainCaptureOrigin.w > 0.5 && _RainCaptureDirection.y < -1e-4) {
                    float3 campNear = _RainCaptureOrigin.xyz + _RainCaptureRight.xyz * ((uv.x - 0.5) * _RainCaptureRight.w) + _RainCaptureUp.xyz * ((uv.y - 0.5) * _RainCaptureUp.w);
                    float campWaterDepth = (_CampRainLake.x - campNear.y) / _RainCaptureDirection.y;
                    if (campWaterDepth > nearPlane && campWaterDepth < validityLimit && (centerValid < 0.5 || centerDepth > campWaterDepth)) {
                        float3 campPoint = campNear + _RainCaptureDirection.xyz * campWaterDepth;
                        float2 campUV = (campPoint.xz - _CampRainLakeRect.xy) * _CampRainLakeRect.zw;
                        if (all(campUV > 0.0) && all(campUV < 1.0) && tex2Dlod(_CampRainLakeMask, float4(campUV, 0.0, 0.0)).r > 0.5) {
                            centerDepth = campWaterDepth;
                            centerValid = 1.0;
                            campWater = true;
                        }
                    }
                }
""")
win_anchor = "                        useNoRippleDepth = true;\n"
win = blk("win", 24, "                        campWater = false;   // a pickup above the water is nearer: it wins\n")
flat_anchor = "                float4 neighbourRaw = RainSampleCaptureNeighbours(uv, texel, useNoRippleDepth);\n"
flat = blk("flat", 16, """                // the water: flat and up-facing, a ripple surface
                if (campWater)
                    return float4(RainOctEncode(float3(0.0, 1.0, 0.0)), surfaceType, centerDepth - farPlane * 0.5);
""")
patch(shader, [("props", props_anchor, props, "after"), ("decl", decl_anchor, decl, "after"),
               ("clamp", clamp_anchor, clamp, "after"), ("win", win_anchor, win, "after"), ("flat", flat_anchor, flat, "before")])

# ---- the manager: give the resolve the capture origin ----------------------------------------------------------------
cs = root / "Runtime/RainParticleManager.cs"
cs_anchor = "        resolveMaterial.SetVector(_rainCaptureDirectionId, captureDirection);\n"
cs_block = blk("origin", 8, "        resolveMaterial.SetVector(_rainCaptureOriginId, new Vector4(origin.x, origin.y, origin.z, 1.0f));\n")
patch(cs, [("origin", cs_anchor, cs_block, "after")])
