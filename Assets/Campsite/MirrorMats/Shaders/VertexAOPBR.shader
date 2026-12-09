// Campsite/Vertex AO with PBR maps (2026-12-02, mirror materials): the shuttle bus's AO baked into vertex colour (red,
// from road/tools/bus_reduce.py -bakeao) times a tiling CC0 material: albedo, OpenGL normal map, metallic-smoothness
// (R = metal, A = smoothness, as Unity Standard) and texture AO. Every map defaults to neutral, so a material with no maps
// renders exactly like Campsite/Vertex AO. _Metallic and _Glossiness scale the map's R and A.
// The bus mesh has box-projected UVs (1 UV unit = 1 m), so _MainTex tiling = repeats per metre.
// CampsiteMaterials.Apply switches the bus materials to this shader at export; CampsiteRoadProps still makes them on Vertex AO.
// 12-02 "every object compatible with VRC light volumes": ambient from VRC Light Volumes (CampsiteLVStandard: volumes and
// the point lights, with their specular) instead of Unity's light probes. CampsiteLvMaterials.Apply also moves the bus's
// remaining Campsite/Vertex AO materials (lights, sign, plate) here: with no maps this renders as Vertex AO did.
Shader "Campsite/Vertex AO PBR"
{
    Properties
    {
        _Color ("Colour", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        [Normal] _BumpMap ("Normal map (GL)", 2D) = "bump" {}
        _BumpScale ("Normal strength", Float) = 1
        _MetallicGlossMap ("Metallic (R) smoothness (A)", 2D) = "white" {}
        _Glossiness ("Smoothness (scales map A)", Range(0,2)) = 0.5
        _Metallic ("Metallic (scales map R)", Range(0,1)) = 0
        _OcclusionMap ("Texture AO (G)", 2D) = "white" {}
        _OcclusionStrength ("Texture AO strength", Range(0,1)) = 1
        [HDR] _EmissionColor ("Emission", Color) = (0,0,0,1)
        _EmissionMap ("Emission map", 2D) = "white" {}
        _AO ("Vertex AO strength", Range(0,1)) = 0.85
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows noambient
        #pragma target 3.5
        #include "Assets/Campsite/Shaders/CampsiteLV.cginc"
        sampler2D _MainTex, _BumpMap, _MetallicGlossMap, _OcclusionMap, _EmissionMap;
        fixed4 _Color, _EmissionColor;
        half _Glossiness, _Metallic, _AO, _BumpScale, _OcclusionStrength;
        struct Input { float2 uv_MainTex; float4 color : COLOR; float3 worldPos; float3 worldNormal; INTERNAL_DATA };
        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            half4 ms = tex2D(_MetallicGlossMap, IN.uv_MainTex);
            half tao = lerp(1, tex2D(_OcclusionMap, IN.uv_MainTex).g, _OcclusionStrength);
            half ao = lerp(1, IN.color.r, _AO);
            o.Albedo = c.rgb * lerp(1, ao, 0.6);   // some into the colour so it shows under flat overcast light
            o.Normal = UnpackScaleNormal(tex2D(_BumpMap, IN.uv_MainTex), _BumpScale);
            o.Occlusion = ao * tao;
            o.Smoothness = saturate(_Glossiness * ms.a) * lerp(0.5, 1, ao);
            o.Metallic = _Metallic * ms.r;
            o.Emission = tex2D(_EmissionMap, IN.uv_MainTex).rgb * _EmissionColor.rgb
                       + CampsiteLVStandard(IN.worldPos, normalize(WorldNormalVector(IN, o.Normal)), o.Albedo, o.Metallic, o.Smoothness, o.Occlusion);
        }
        ENDCG
    }
    FallBack "Standard"
}
