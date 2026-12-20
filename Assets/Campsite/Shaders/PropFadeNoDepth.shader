// GENERATED COPY of Campsite/Prop Fade with no depth-texture (ShadowCaster) pass: for ground-hugging cover (moss carpet, terrain
// plants) that sits centimetres above ground the depth texture already holds. 12-19: these were 254 draws at spawn in the
// depth pass (0.5 ms); fog and corner shading read the ground under them instead, measured no visible change.
// Do not edit: change the original and copy it again the same way (drop addshadow and the fallback).
// Standard-lit opaque prop (albedo, normal, smoothness, metallic) that dithers through LOD cross-fades. Unity's built-in
// Standard shader has the LOD_FADE_CROSSFADE variant commented out, so Standard props popped at every LOD switch and at
// the cull (Cor 12-02 walkthrough #26). CampsiteLodFade.ApplyAll() moves the opaque Standard materials of every LOD group
// onto this. 12-02 VR note #11: it now also reads the Standard maps the kits use, with the same keywords and property
// names as Standard (so a material switched over keeps its look): _METALLICGLOSSMAP (R metallic, A smoothness, or albedo A
// with _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A), _NORMALMAP with _BumpScale, _EMISSION, and the occlusion map (G) behind
// _PROPFADE_OCCLUSION (Standard has no keyword for it; CampsiteLodFade sets it when the map is there).
// Only the props mid-fade (half a second each) run the crossfade variant; every other frame is the plain variant.
// 12-02 "every object compatible with VRC light volumes": the ambient comes from VRC Light Volumes (CampsiteLVStandard:
// volumes + point lights, with the lights' specular), not Unity's light probes, so the lanterns and street lamps light
// these props. It is also the Standard stand-in for every other opaque / cutout Standard material of the upload scene
// (CampsiteLvMaterials.Apply), so it reads two more Standard features with Standard's own keywords and names: cutout
// (_ALPHATEST_ON, _Cutoff, albedo alpha x colour alpha) and the multiply-x2 detail maps (_DETAIL_MULX2: _DetailAlbedoMap,
// _DetailNormalMap with _DetailNormalMapScale, _DetailMask A, on UV0 or UV1 by _UVSec; the tent fabric's ripstop).
Shader "Campsite/Prop Fade No Depth"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Cutoff ("Alpha Cutoff", Range(0,1)) = 0.5
        _BumpScale ("Normal Scale", Float) = 1
        [Normal] _BumpMap ("Normal", 2D) = "bump" {}
        _Glossiness ("Smoothness", Range(0,1)) = 0.12
        _GlossMapScale ("Smoothness Scale", Range(0,1)) = 1
        [Enum(Metallic Alpha,0,Albedo Alpha,1)] _SmoothnessTextureChannel ("Smoothness Source", Float) = 0
        [Gamma] _Metallic ("Metallic", Range(0,1)) = 0
        _MetallicGlossMap ("Metallic (R) Smoothness (A)", 2D) = "white" {}
        _OcclusionStrength ("Occlusion Strength", Range(0,1)) = 1
        _OcclusionMap ("Occlusion (G)", 2D) = "white" {}
        [HDR] _EmissionColor ("Emission Color", Color) = (0,0,0,1)
        _EmissionMap ("Emission", 2D) = "white" {}
        _DetailMask ("Detail Mask (A)", 2D) = "white" {}
        _DetailAlbedoMap ("Detail Albedo x2", 2D) = "grey" {}
        _DetailNormalMapScale ("Detail Normal Scale", Float) = 1
        [Normal] _DetailNormalMap ("Detail Normal", 2D) = "bump" {}
        [Enum(UV0,0,UV1,1)] _UVSec ("Detail UV Set", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        CGPROGRAM
        #pragma surface surf Standard dithercrossfade noambient
        #pragma target 3.5
        #pragma multi_compile_instancing
        #pragma instancing_options lodfade
        #pragma shader_feature_local _NORMALMAP
        #pragma shader_feature_local _METALLICGLOSSMAP
        #pragma shader_feature_local _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
        #pragma shader_feature_local _PROPFADE_OCCLUSION
        #pragma shader_feature_local _ALPHATEST_ON
        #pragma shader_feature_local _DETAIL_MULX2
        #pragma shader_feature _EMISSION
        #include "CampsiteLV.cginc"
        sampler2D _BumpMap, _MetallicGlossMap, _OcclusionMap, _EmissionMap;
        // the detail maps borrow the albedo's sampler: with Light Volumes' 3, shadows, reflections, dither and the
        // lightmap variants, three more samplers would pass D3D11's 16
        UNITY_DECLARE_TEX2D(_MainTex);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_DetailMask);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_DetailAlbedoMap);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_DetailNormalMap);
        fixed4 _Color;
        half4 _EmissionColor;
        half _Glossiness, _GlossMapScale, _Metallic, _BumpScale, _OcclusionStrength, _Cutoff, _DetailNormalMapScale, _UVSec;
        struct Input
        {
            float2 uv_MainTex;
            float2 uv_DetailAlbedoMap;    // detail UVs: read only in the _DETAIL_MULX2 variant
            float2 uv2_DetailAlbedoMap;
            float3 worldPos;
            float3 worldNormal;
            INTERNAL_DATA
        };
        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float2 uv = IN.uv_MainTex;
            fixed4 t = UNITY_SAMPLE_TEX2D(_MainTex, uv);
            o.Albedo = t.rgb * _Color.rgb;
            o.Alpha = 1;
        #ifdef _ALPHATEST_ON
            clip(t.a * _Color.a - _Cutoff);   // the shadow caster runs this too (addshadow), so cut-out holes cast no shadow
        #endif
            o.Normal = float3(0, 0, 1);
        #ifdef _NORMALMAP
            o.Normal = UnpackScaleNormal(tex2D(_BumpMap, uv), _BumpScale);
        #endif
        #ifdef _DETAIL_MULX2
            float2 duv = _UVSec < 0.5 ? IN.uv_DetailAlbedoMap : IN.uv2_DetailAlbedoMap;
            half mask = UNITY_SAMPLE_TEX2D_SAMPLER(_DetailMask, _MainTex, uv).a;
            o.Albedo *= LerpWhiteTo(UNITY_SAMPLE_TEX2D_SAMPLER(_DetailAlbedoMap, _MainTex, duv).rgb * unity_ColorSpaceDouble.rgb, mask);
            half3 dn = UnpackScaleNormal(UNITY_SAMPLE_TEX2D_SAMPLER(_DetailNormalMap, _MainTex, duv), _DetailNormalMapScale);
            o.Normal = normalize(lerp(o.Normal, BlendNormals(o.Normal, dn), mask));
        #endif
        #ifdef _METALLICGLOSSMAP
            half4 mg = tex2D(_MetallicGlossMap, uv);
            o.Metallic = mg.r;
            #ifdef _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
            o.Smoothness = t.a * _GlossMapScale;
            #else
            o.Smoothness = mg.a * _GlossMapScale;
            #endif
        #else
            o.Metallic = _Metallic;
            #ifdef _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
            o.Smoothness = t.a * _GlossMapScale;
            #else
            o.Smoothness = _Glossiness;
            #endif
        #endif
            o.Occlusion = 1;
        #ifdef _PROPFADE_OCCLUSION
            o.Occlusion = lerp(1, tex2D(_OcclusionMap, uv).g, _OcclusionStrength);
        #endif
            o.Emission = CampsiteLVStandard(IN.worldPos, normalize(WorldNormalVector(IN, o.Normal)), o.Albedo, o.Metallic, o.Smoothness, o.Occlusion);
        #ifdef _EMISSION
            o.Emission += tex2D(_EmissionMap, uv).rgb * _EmissionColor.rgb;
        #endif
        }
        ENDCG
    }
    Fallback Off
}
