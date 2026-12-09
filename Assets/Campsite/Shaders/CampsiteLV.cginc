#ifndef CAMPSITE_LV
#define CAMPSITE_LV
#include "Packages/red.sim.lightvolumes/Shaders/LightVolumes.cginc"
// ambient from VRC Light Volumes; LightVolumeSH falls back to Unity's light probes / ambient SH when the
// world has no volumes, so the shaders look the same either way
float3 CampsiteAmbient(float3 worldPos, float3 worldNormal)
{
    float3 L0, L1r, L1g, L1b;
    LightVolumeSH(worldPos, L0, L1r, L1g, L1b);
    return max(0, LightVolumeEvaluate(worldNormal, L0, L1r, L1g, L1b));
}

// For Standard-lit surface shaders compiled with "noambient" (Prop Fade, Mossy Prop, Vertex AO PBR; 12-02 "every object
// compatible with VRC light volumes"): the indirect diffuse Unity would have added from light probes, taken from VRC Light
// Volumes instead (regular + additive volumes, and the point lights with their normal shading), plus the point lights'
// specular highlights. Add the result to o.Emission. As in RED_SIM's own "Light Volume PBR" shader: diffuse = SH x albedo
// x (1 - metallic) (Standard's 0.96 dielectric), times occlusion. Reflection probes still give Standard's indirect
// specular (noambient only drops the SH), so the volumes' own SH specular is left out here (no doubled sky sheen).
// No light volumes in the world: Unity's light probe SH, i.e. what Standard would have shown (minus its L2 band).
// Meta pass: nothing, so a lightmap or volume bake never sees this as emission.
float3 CampsiteLVStandard(float3 worldPos, float3 worldNormal, float3 albedo, float metallic, float smoothness, float occlusion)
{
#ifdef UNITY_PASS_META
    return 0;
#elif defined(SHADER_TARGET_SURFACE_ANALYSIS)
    // 12-08: the surface shader analysis compiles surf() once per keyword combination (Prop Fade: 128) only to learn
    // which Input fields it reads. With the light-volume loops in, that took 14.7 min on the laptop, past Unity's
    // 10-min compiler limit: the import failed and every Prop Fade material went pink. The analysis only needs the
    // inputs kept alive, so it gets this stand-in; the real passes compile the full code below.
    return frac(worldPos + worldNormal) * albedo * (metallic + smoothness + occlusion);
#else
    float3 L0 = 0, L1r = 0, L1g = 0, L1b = 0, spec = 0;
    [branch] if (_UdonLightVolumeEnabled == 0 || _UdonLightVolumeVersion < VRCLV_MIN_SUPPORTED_VERSION)
    {
        LV_SampleLightProbe(L0, L1r, L1g, L1b);
    }
    else
    {
        LV_LightVolumeRegularSH(worldPos, L0, L1r, L1g, L1b);
        LV_LightVolumeAdditiveSH(worldPos, L0, L1r, L1g, L1b);
        float3 viewDir = normalize(_WorldSpaceCameraPos - worldPos);
        LV_PointLightVolumeSHSpecular(worldPos, worldNormal, viewDir, smoothness, lerp(0.04, albedo, metallic), 3, L0, L1r, L1g, L1b, spec);
    }
    float3 diffuse = max(0, LightVolumeEvaluate(worldNormal, L0, L1r, L1g, L1b)) * albedo * (0.96 - 0.96 * metallic);
    return (diffuse + spec) * occlusion;
#endif
}
#endif
