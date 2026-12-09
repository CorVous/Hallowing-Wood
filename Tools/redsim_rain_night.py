# Patch RED_SIM GPU Rain in place (paid asset: its files stay out of every repo) so the rain's sky light follows the
# campsite's day / night.
#
# Problem (Cor 12-02 VR test #21, 11:57): "the raindrops, when it's pitch black, still are a bit bright". A drop is lit by
# its base light (VRC Light Volumes' regular + additive volumes; this world has none, so Unity's ambient probe), the
# Light Volumes point lights (lamps, lanterns) and the sun. The drops' highlight gains are large (Specular 50,
# Transmission 5, splashes 100 / 50), so the faint night sky and moon were still enough for visible streaks and splash
# glints, also deep under the trees where nothing is lit (the base light and the sun ignore the canopy).
# Fix, two halves:
# - this patch: the base light (sky / ambient, not the point lights) is scaled by the global _UdonCampRainSky, which
#   CampLights fades from 1 by day to its rainSkyNight at night with the rest of the sky (unset = 1: unchanged);
# - CampLights also raises the rain material's own "Light Threshold" (_SpecularLightThreshold, RED_SIM's high-pass on
#   each light before the highlights) at night, so the moon and far lamps no longer make glints while a lamp or lantern
#   near the drops still does.
# Run after every (re)import of GPU Rain. Idempotent (re-running replaces the patched block with this version).
# Never re-import the package to undo it: restore RainCommon.cginc from a copy, or delete the CAMPSITE_RAIN_NIGHT lines.
import sys, pathlib, re
proj = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else r"D:\VRChat Worlds\Campsite\Unity")
p = proj / "Assets/RED_SIM/GPU Rain/Shaders/RainCommon.cginc"
TAG = "CAMPSITE_RAIN_NIGHT"
s = p.read_text(encoding="utf-8")
orig = s
s = re.sub(r"[ \t]*// " + TAG + r" begin \w+\b[^\n]*\n.*?// " + TAG + r" end \w+\n", "", s, flags=re.S)

decl_anchor = "void RainSampleBaseLighting(float3 worldPosition, out float3 L0, out float3 L1r, out float3 L1g, out float3 L1b) {\n"
assert s.count(decl_anchor) == 1, "RainSampleBaseLighting not found once"
s = s.replace(decl_anchor, """// CAMPSITE_RAIN_NIGHT begin decl: see Campsite/Unity/Tools/redsim_rain_night.py
float _UdonCampRainSky;   // CampLights: 1 by day .. rainSkyNight at night; 0 (never set) = 1
// CAMPSITE_RAIN_NIGHT end decl
""" + decl_anchor)

# the end of RainSampleBaseLighting: its three-way branch closes with the plain unity_SHA* fallback
body_anchor = """    } else {
        L0 = float3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w);
        L1r = unity_SHAr.xyz;
        L1g = unity_SHAg.xyz;
        L1b = unity_SHAb.xyz;
    }
"""
i = s.index(decl_anchor)
j = s.find(body_anchor, i)
assert j > i and s.count(body_anchor) == 1, "RainSampleBaseLighting body anchor not found once"
k = j + len(body_anchor)
s = s[:k] + """    // CAMPSITE_RAIN_NIGHT begin scale: the sky's share of the rain light follows CampLights' day / night
    float campSky = _UdonCampRainSky > 0.0 ? _UdonCampRainSky : 1.0;
    L0 *= campSky;
    L1r *= campSky;
    L1g *= campSky;
    L1b *= campSky;
    // CAMPSITE_RAIN_NIGHT end scale
""" + s[k:]
# the closing brace right after must be the function's
assert s[k:].split("// CAMPSITE_RAIN_NIGHT end scale\n", 1)[1].startswith("}\n"), "unexpected code after the base-light branch"

if s == orig:
    print("already patched", p)
else:
    p.write_text(s, encoding="utf-8", newline="\n")
    print("rain night scale patched", p)
