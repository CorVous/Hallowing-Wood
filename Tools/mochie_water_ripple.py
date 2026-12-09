# Patch Mochie's Water shader in place (Packages/com.mochie.shaders is an embedded package that git ignores) so the lake
# gets a little movement: rings travelling out from the lake's centre to its shore, in sets, plus a slow small wind
# ripple with gusts drifting across (Cor 12-04: "Can you give the lake a little bit of movement? It's a bit uncanny how
# it barely moves... maybe from the center it ripples toward the coast").
#
# Normals only (no vertex movement, nothing for the depth/rain/caustics passes to disagree with): the ripples add their
# slope to the surface's detail normal before the normal is built, so the reflections, the sun's highlight, the
# refraction bend and the foam all follow them. Pure ALU (~30 instructions, no texture fetch), and fwidth fades each
# ripple out where it would be finer than a pixel (far, grazing water), so there's no shimmer in VR.
#
# Off unless the material turns it on: _CampRipple.w > 0.5. Only water_lake.mat does that (R9LakeRipple sets the
# values), so the river, the buckets and Water Mobile are unchanged (a uniform branch skips the work).
#   _CampRipple  = (centre x, centre z, ring slope, on)
#   _CampRipple2 = (ring wavelength m, ring speed m/s, wind slope, wind wavelength m)
#
# Two files: Water Shader/Water.shader (the two properties) and Water Shader/WaterFrag.cginc (the function and one call).
# Run after every (re)import / update of Mochie's shaders. Idempotent (re-running replaces the patched blocks with this
# version). To undo: delete the CAMPSITE_LAKE_RIPPLE blocks, or run with --remove.
import sys, pathlib, re
args = [a for a in sys.argv[1:] if not a.startswith("--")]
remove = "--remove" in sys.argv
proj = pathlib.Path(args[0] if args else r"D:\VRChat Worlds\Campsite\Unity")
root = proj / "Packages/com.mochie.shaders/Water Shader"
TAG = "CAMPSITE_LAKE_RIPPLE"

def patch(path, steps):
    s = path.read_text(encoding="utf-8")
    orig = s
    for name, anchor, block, where in steps:
        # drop an earlier version of this block, then insert the current one at its anchor
        s = re.sub(r"[ \t]*// " + TAG + r" begin " + name + r"\b[^\n]*\n.*?// " + TAG + r" end " + name + r"\n", "", s, flags=re.S)
        if remove:
            continue
        assert s.count(anchor) == 1, f"{path.name}: anchor for {name} not found once"
        s = s.replace(anchor, block + anchor if where == "before" else anchor + block)
    if s == orig:
        print("unchanged", path); return
    path.write_text(s, encoding="utf-8", newline="\n")
    print("removed from" if remove else "patched", path)

def blk(name, indent, body):
    pad = " " * indent
    return f"{pad}// {TAG} begin {name}: see Campsite/Unity/Tools/mochie_water_ripple.py\n" + body + f"{pad}// {TAG} end {name}\n"

# ---- Water.shader: the two properties (hidden; R9LakeRipple sets them on water_lake.mat) -------------------------------
shader = root / "Water.shader"
props_anchor = '        [ToggleUI]_RainToggle("Rain", Int) = 0\n'
props = blk("props", 8, """        [HideInInspector] _CampRipple ("Campsite ripples: centre x, centre z, ring slope, on", Vector) = (0, 0, 0, 0)
        [HideInInspector] _CampRipple2 ("Campsite ripples: ring wavelength, ring speed, wind slope, wind wavelength", Vector) = (3, 0.7, 0.025, 0.8)
""")

# ---- WaterFrag.cginc: the ripples, and where they join the detail normal -------------------------------------------
frag = root / "WaterFrag.cginc"
func_anchor = "// What the surface is at a pixel: its shape, material, foam and roughness. Every lit pass starts from it\n"
func = blk("func", 0, """float4 _CampRipple;     // centre x, centre z, ring slope, on (> 0.5)
float4 _CampRipple2;    // ring wavelength (m), ring speed (m/s), wind slope, wind wavelength (m)

// The slope (dh/dx, dh/dz) the lake's ripples add at world xz. Phases use frac(time * frequency) so a long session (or
// VRChat's network time) doesn't lose precision. Every amplitude here is a slope, not a height.
float2 CampLakeRipple(float2 xz){
    float2 rel = xz - _CampRipple.xy;
    float d = length(rel);
    // a slow, fixed wobble so the rings aren't perfect circles (and the arms of the lake get bent ones)
    float dw = d + 1.6 * sin(xz.x * 0.045) * sin(xz.y * 0.038 + 1.3);
    float fwD = fwidth(dw);
    float fwW = fwidth(xz.x) + fwidth(xz.y);
    float2 slope = 0;
    [branch]
    if (_CampRipple.w > 0.5){
        float t = GetTime().y;
        const float TAU = 6.2831853;
        // rings out from the centre: phase speed c, in sets that travel at half of it (as real wave groups do)
        float lambda = max(_CampRipple2.x, 0.5), k = TAU / lambda, c = _CampRipple2.y;
        float ph = k * dw - TAU * frac(t * c / lambda);
        float g = 0.5 + 0.5 * sin(0.22 * k * dw - TAU * frac(t * c * 0.5 * 0.22 / lambda));
        float ring = _CampRipple.z * (0.3 + 0.7 * g * g)
                   * saturate(d * 0.25)                  // none at the very centre (no point there)
                   / (1 + d * 0.006)                    // a little weaker far out
                   * saturate(1.6 - fwD * k);           // gone where a ring is finer than a pixel
        slope = rel / max(d, 1e-3) * (ring * cos(ph));
        // the wind: two short crossing ripples drifting with a breeze, under gusts that wander across the lake
        float lw = max(_CampRipple2.w, 0.2), kw = TAU / lw;
        const float2 w1 = float2(0.8, 0.6), w2 = float2(-0.36, 0.933);
        float c1 = cos(kw * dot(xz, w1) - TAU * frac(t * 0.42 / lw));
        float c2 = cos(kw * 1.37 * dot(xz, w2) - TAU * frac(t * 0.5 * 1.37 / lw));
        float gust = 0.5 + 0.5 * sin(dot(xz, float2(0.031, 0.022)) - TAU * frac(t * 0.011));
        float wind = _CampRipple2.z * (0.25 + 0.75 * gust) * saturate(1.6 - fwW * kw * 1.37);
        slope += wind * (w1 * c1 + w2 * (c2 * 0.7));
    }
    return slope;
}

""")
call_anchor = "    p.normal = normalize(-p.detail.x * p.tangent - p.detail.y * p.binormal + p.detail.z * waveNormal);\n"
# p.normal = -detail.x * tangent - detail.y * binormal + detail.z * up, with tangent +x and binormal +z in world space:
# a height field's slope (hx, hz) is detail.xy += (hx, hz)
call = blk("call", 4, "    p.detail.xy += CampLakeRipple(rest);\n")

patch(shader, [("props", props_anchor, props, "after")])
patch(frag, [("func", func_anchor, func, "before"), ("call", call_anchor, call, "before")])
