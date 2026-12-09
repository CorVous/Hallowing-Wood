// Bark on the swept branch meshes (UV u wraps around the branch, v runs along it).
// Ambient from VRC Light Volumes when present, else light probes / ambient SH.
Shader "Campsite/Bark"
{
    Properties
    {
        _MainTex ("Bark", 2D) = "white" {}
        _BumpMap ("Bark normal", 2D) = "bump" {}
        _BumpScale ("Normal strength", Float) = 1
        _Value ("Brightness", Range(0,2)) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Lambert addshadow dithercrossfade noambient
        #pragma multi_compile_instancing
        #pragma instancing_options lodfade
        #pragma target 3.5
        #include "CampsiteLV.cginc"
        sampler2D _MainTex, _BumpMap; half _Value, _BumpScale;
        struct Input { float2 uv_MainTex; float3 worldPos; float3 worldNormal; INTERNAL_DATA };
        void surf (Input IN, inout SurfaceOutput o)
        {
            o.Albedo = tex2D(_MainTex, IN.uv_MainTex).rgb * _Value;
            half3 n = UnpackNormal(tex2D(_BumpMap, IN.uv_MainTex)); n.xy *= _BumpScale; o.Normal = normalize(n);
            o.Emission = o.Albedo * CampsiteAmbient(IN.worldPos, WorldNormalVector(IN, o.Normal));
        }
        ENDCG
    }
    Fallback "Diffuse"
}
