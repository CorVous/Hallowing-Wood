// Cooking food (Cor 12-02 round 6 #22 "cooked food should look cooked ... not just darken"): Campsite/Prop Fade's
// Light Volumes lighting (CampsiteLVStandard: volumes + point lights with their specular) over an albedo that blends
// from the raw texture to a cooked texture as the food cooks, then browns and chars where the cooked texture's alpha
// (the browning mask: crusts, edges, seared patches) says it does first.
// _Cook comes per renderer from CookFood (MaterialPropertyBlock), the same number the food syncs: 0 raw, 1 done,
// 1.5 browned, 2.3 burnt. _RawTint multiplies the raw texture only (chicken pink, mince red, egg whites grey).
// Round 9 (Cor 12-03 #22 "make cooked food look realistic"): the edges sear first. Faces that stand up from the pan
// (the sides of a slice, a breast's flanks, the rim of a potato round) brown from half-done on, as a pan-fried edge
// or a toast crust does, so a cooked piece reads as seared from any angle, and a browned one glistens a little
// (_SearGloss) where the mask says.
Shader "Campsite/Cook Food"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Raw albedo", 2D) = "white" {}
        _RawTint ("Raw tint", Color) = (1,1,1,1)
        _CookTex ("Cooked albedo (A browning mask)", 2D) = "white" {}
        _Cook ("Cook (0 raw, 1 done, 1.5 browned, 2.3 burnt)", Range(0, 2.4)) = 0
        _BrownTint ("Browned multiply", Color) = (0.62, 0.42, 0.26, 1)
        _CharColor ("Charred", Color) = (0.07, 0.055, 0.05, 1)
        _BumpScale ("Normal Scale", Float) = 1
        [Normal] _BumpMap ("Normal", 2D) = "bump" {}
        _Glossiness ("Smoothness raw", Range(0,1)) = 0.3
        _CookGloss ("Smoothness cooked", Range(0,1)) = 0.3
        _OcclusionStrength ("Occlusion Strength", Range(0,1)) = 1
        _OcclusionMap ("Occlusion (G)", 2D) = "white" {}
        _EdgeSear ("Edge sear", Range(0,1)) = 0.55
        _SearGloss ("Seared smoothness bonus", Range(0,0.5)) = 0.12
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow noambient
        #pragma target 3.5
        #pragma multi_compile_instancing
        #pragma shader_feature_local _NORMALMAP
        #pragma shader_feature_local _PROPFADE_OCCLUSION
        #include "Assets/Campsite/Shaders/CampsiteLV.cginc"
        sampler2D _BumpMap, _OcclusionMap;
        UNITY_DECLARE_TEX2D(_MainTex);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_CookTex);   // the raw texture's sampler (same UVs)
        fixed4 _Color, _RawTint, _BrownTint, _CharColor;
        half _Glossiness, _CookGloss, _BumpScale, _OcclusionStrength, _EdgeSear, _SearGloss;
        UNITY_INSTANCING_BUFFER_START(Props)
            UNITY_DEFINE_INSTANCED_PROP(half, _Cook)
        UNITY_INSTANCING_BUFFER_END(Props)
        struct Input
        {
            float2 uv_MainTex;
            float3 worldPos;
            float3 worldNormal;
            INTERNAL_DATA
        };
        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float2 uv = IN.uv_MainTex;
            half c = UNITY_ACCESS_INSTANCED_PROP(Props, _Cook);
            fixed3 raw = UNITY_SAMPLE_TEX2D(_MainTex, uv).rgb * _RawTint.rgb;
            fixed4 ck = UNITY_SAMPLE_TEX2D_SAMPLER(_CookTex, _MainTex, uv);
            half done = smoothstep(0, 1, saturate(c));
            fixed3 alb = lerp(raw, ck.rgb, done);
            // browning: the mask first, all of it by 1.5
            half brown = saturate((c - 1) * 2) * saturate(0.35 + ck.a * 1.3);
            alb *= lerp(fixed3(1, 1, 1), _BrownTint.rgb, brown);
            // edge sear: faces standing up from the pan (the vertex normal, world space) brown from half-done on
            float3 wn = normalize(WorldNormalVector(IN, float3(0, 0, 1)));
            half side = saturate(1 - abs(wn.y) * 1.15);
            half edge = _EdgeSear * side * smoothstep(0.5, 1.4, c) * (0.55 + 0.45 * ck.a);
            alb *= lerp(fixed3(1, 1, 1), _BrownTint.rgb, edge);
            // char: the mask (and the edges) burn from 1.5, the rest catches up by 2.3
            half charred = saturate((c - 1.5) / 0.8 * (0.5 + ck.a + side * 0.3));
            alb = lerp(alb, _CharColor.rgb, charred);
            o.Albedo = alb * _Color.rgb;
            o.Alpha = 1;
            o.Normal = float3(0, 0, 1);
        #ifdef _NORMALMAP
            o.Normal = UnpackScaleNormal(tex2D(_BumpMap, uv), _BumpScale);
        #endif
            o.Metallic = 0;
            o.Smoothness = lerp(saturate(lerp(_Glossiness, _CookGloss, done) + _SearGloss * brown * ck.a), 0.08, charred);
            o.Occlusion = 1;
        #ifdef _PROPFADE_OCCLUSION
            o.Occlusion = lerp(1, tex2D(_OcclusionMap, uv).g, _OcclusionStrength);
        #endif
            o.Emission = CampsiteLVStandard(IN.worldPos, normalize(WorldNormalVector(IN, o.Normal)), o.Albedo, o.Metallic, o.Smoothness, o.Occlusion);
        }
        ENDCG
    }
    FallBack "Diffuse"
}
