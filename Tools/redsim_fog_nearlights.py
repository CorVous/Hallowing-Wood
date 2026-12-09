# Patch the RED_SIM VRCLV Fog shaders in place (paid asset: the shaders stay out of every repo).
#
# Problem (Cor 12-03 VR playtest, 21:01 / 23:22): a lantern or the flashlight in your hand lights the fog right in front
# of your eyes, so close up the lights "blur your vision too much". Light Volumes has no per-light fog setting: every
# local light (LV point / spot / area lights, and Unity point / spot lights when the fog takes them) scatters in the fog
# along the whole view ray, starting at the eye.
# Fix ("near lights"): local lights light no fog within ~1.5 m of the camera and full fog from ~3.5 m on (smoothstep on
# the distance from the camera to the fog sample). Surfaces are lit exactly as before (this is only the fog), and a beam
# or a lantern's glow further away still shows in the fog. The baked light volumes and the sun keep lighting the fog
# all the way to the eye, so the fog itself does not thin out around you.
#  - froxel build (VRCLVFogFroxelBuildLight.cginc): each light sample's local-light term is faded by its distance from
#    the froxel camera; the Unity directional light (the sun, if the fog takes it) is kept out of the fade.
#  - resolve, analytical lights (VRCLVFogAnalyticLights.cginc): every quadrature bin is faded by its distance along the
#    ray, and the ray segment starts at the fade start (no bins spent where the fade is zero).
# Global _UdonFogLightNear (Vector4, x = fade start m, y = full at m) overrides the defaults from Udon or the editor;
# y < 0 turns the fade off (A/B: VRCShader.SetGlobalVector(VRCShader.PropertyToID("_UdonFogLightNear"), new Vector4(0, -1, 0, 0))).
#
# Run after every (re)import of VRCLV Fog (redsim_fog_vrfrustum.py runs it, and the depth guard chain runs that).
#   python -I redsim_fog_nearlights.py [path to Unity project] [--check]
import sys, pathlib
args = [a for a in sys.argv[1:] if not a.startswith("--")]
check = "--check" in sys.argv
proj = pathlib.Path(args[0] if args else r"D:\VRChat Worlds\Campsite\Unity")
shaders = proj / "Assets/RED_SIM/VRCLV Fog/Shaders"
MARK = "CAMPSITE_NEAR_LIGHTS"
NEAR0, NEAR1 = 1.5, 3.5   # metres from the camera: no local-light fog before NEAR0, all of it from NEAR1

edits = {
    "VRCLVFogLightVolumes.cginc": [
        ("#define VRCLV_FOG_SCATTER_SCALE 0.1\n",
         "#define VRCLV_FOG_SCATTER_SCALE 0.1\n"
         "\n"
         f"// {MARK}: see Campsite/Unity/Tools/redsim_fog_nearlights.py. Local lights light no fog right at the eye: their fog\n"
         "// fades in from x to y metres from the camera. Global _UdonFogLightNear (x start, y full) overrides the defaults; y < 0 is off.\n"
         "float4 _UdonFogLightNear;\n"
         f"#define CAMPSITE_FOG_LIGHT_NEAR0 {NEAR0}\n"
         f"#define CAMPSITE_FOG_LIGHT_NEAR1 {NEAR1}\n"
         "float2 CampsiteFogLightNearRange() {\n"
         "    return _UdonFogLightNear.y > 0.0 ? _UdonFogLightNear.xy : float2(CAMPSITE_FOG_LIGHT_NEAR0, CAMPSITE_FOG_LIGHT_NEAR1);\n"
         "}\n"
         "// 0 at the eye .. 1 from the full distance on (1 everywhere when switched off)\n"
         "float CampsiteFogLightNear(float distance) {\n"
         "    float2 r = CampsiteFogLightNearRange();\n"
         "    return _UdonFogLightNear.y < 0.0 ? 1.0 : smoothstep(r.x, max(r.y, r.x + 1e-3), distance);\n"
         "}\n"
         "// where the fade starts: no local light reaches the fog nearer than this\n"
         "float CampsiteFogLightNearStart() {\n"
         "    return _UdonFogLightNear.y < 0.0 ? 0.0 : max(CampsiteFogLightNearRange().x, 0.0);\n"
         "}\n"),
    ],
    "Froxel/VRCLVFogFroxelBuildLight.cginc": [
        ("        setup.analyticFarL0 += _VRCLVFogUnityDirectional.rgb;\n",
         f"        // {MARK}: the sun is added per sample in VRCLVFogAddFroxelSample, outside the near fade (was added here)\n"),
        ("        float3 pointLight = VRCLVFogApplyContributionControls(localLight, _VRCLVFogLightParams.x, _VRCLVFogLightParams.z);\n",
         f"        // {MARK}: local lights fade out toward the camera; the sun (Unity directional) does not\n"
         "        localLight *= CampsiteFogLightNear(sampleDistance);\n"
         "        #if defined(VRCLV_VERSION) && VRCLV_VERSION >= 3\n"
         "        [branch] if (_VRCLVFogLightParams.w > 0.5)\n"
         "            localLight += _VRCLVFogUnityDirectional.rgb;\n"
         "        #endif\n"
         "        float3 pointLight = VRCLVFogApplyContributionControls(localLight, _VRCLVFogLightParams.x, _VRCLVFogLightParams.z);\n"),
    ],
    "VRCLVFogAnalyticLights.cginc": [
        ("            float3 binLight = lightColor * (falloff * cone * fogShading) * share;\n",
         f"            float3 binLight = lightColor * (falloff * cone * fogShading) * (share * CampsiteFogLightNear(tc + u));   // {MARK}\n"),
        ("            float3 binLight = value * share * ((aSq + u * u) * invA);\n",
         f"            float3 binLight = value * (share * CampsiteFogLightNear(t)) * ((aSq + u * u) * invA);   // {MARK}\n"),
        ("    float t0 = max(tStart, tc - halfChord);\n",
         f"    float t0 = max(max(tStart, CampsiteFogLightNearStart()), tc - halfChord);   // {MARK}: no fog light before the near fade starts\n"),
    ],
}

ok = True
for name, subs in edits.items():
    p = shaders / name
    if not p.exists():
        print("MISSING", p); ok = False; continue
    s = p.read_text(encoding="utf-8")
    if MARK in s:
        print("near lights already patched", name); continue
    bad = [old for old, _ in subs if s.count(old) != 1]
    if bad:
        print(f"UNEXPECTED {name}: anchor(s) not found once, not patched:", *[repr(b[:70]) for b in bad]); ok = False; continue
    if check:
        print(f"would patch {name}: {len(subs)} edits"); continue
    for old, new in subs:
        s = s.replace(old, new)
    p.write_text(s, encoding="utf-8", newline="\n")
    print(f"near lights patched {name}: {len(subs)} edits")
sys.exit(0 if ok else 1)
