#ifndef CAMPSITE_POINT_LIGHTS
#define CAMPSITE_POINT_LIGHTS
// plain point lights only: no cookies, LUTs or shadow maps, so no extra texture samplers (the terrain shader is
// already near the 16-sampler limit; with them its holes+normal-map variant failed to compile)
#define VRCLV_DISABLE_POINT_COOKIES
#define VRCLV_DISABLE_SPOT_COOKIES
#define VRCLV_DISABLE_AREA_COOKIES
#define VRCLV_DISABLE_LIGHT_LUTS
#define VRCLV_DISABLE_SHADOWS
#include "Packages/red.sim.lightvolumes/Shaders/LightVolumes.cginc"
// Light from VRC Light Volumes point lights only (lanterns, street lamps), for surface shaders that already get their
// ambient from Unity (terrain, road): add the result to o.Emission. Diffuse uses the surface albedo, specular a
// dielectric f0 of 0.04 at the given smoothness (wet asphalt picks up the lamps). Nothing when the world has no lights.
float3 CampsitePointLights(float3 worldPos, float3 worldNormal, float3 albedo, float smoothness, float occlusion)
{
    float3 L0 = 0, L1r = 0, L1g = 0, L1b = 0, spec = 0;
    [branch] if (_UdonLightVolumeEnabled == 0 || _UdonLightVolumeVersion < VRCLV_MIN_SUPPORTED_VERSION || _UdonPointLightVolumeCount < 1) return 0;
    float3 viewDir = normalize(_WorldSpaceCameraPos - worldPos);
    LV_PointLightVolumeSHSpecular(worldPos, worldNormal, viewDir, smoothness, 0.04, 3, L0, L1r, L1g, L1b, spec);
    return max(0, LightVolumeEvaluate(worldNormal, L0, L1r, L1g, L1b)) * albedo * occlusion + spec * occlusion;
}
#endif
