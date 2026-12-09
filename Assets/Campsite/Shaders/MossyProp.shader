// Standard-lit scan with moss growing on its upward faces (rocks, stumps, logs on the forest floor).
// Moss amount comes from how much a surface faces up, broken up by a world-space noise so it grows in patches.
// 12-02 "every object compatible with VRC light volumes": ambient from VRC Light Volumes (CampsiteLVStandard: volumes and
// the lantern / street lamp point lights, with their specular) instead of Unity's light probes.
Shader "Campsite/Mossy Prop"
{
    Properties
    {
        _MainTex ("Albedo", 2D) = "white" {}
        _BumpMap ("Normal", 2D) = "bump" {}
        _Glossiness ("Smoothness", Range(0,1)) = 0.12
        _MossTex ("Moss (RGB, smoothness A)", 2D) = "white" {}
        _MossNormal ("Moss normal", 2D) = "bump" {}
        _MossAmount ("Moss amount", Range(0,1)) = 0.7
        _MossTile ("Moss tiling (per metre)", Float) = 0.8
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows dithercrossfade noambient
        #pragma target 3.5
        #pragma multi_compile_instancing
        #include "CampsiteLV.cginc"
        sampler2D _MainTex, _BumpMap, _MossTex, _MossNormal;
        half _Glossiness, _MossAmount, _MossTile;
        struct Input { float2 uv_MainTex; float3 worldPos; float3 worldNormal; INTERNAL_DATA };
        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex);
            float3 n = UnpackNormal(tex2D(_BumpMap, IN.uv_MainTex));
            float up = WorldNormalVector(IN, float3(0, 0, 1)).y;
            float2 muv = IN.worldPos.xz * _MossTile;
            fixed4 m = tex2D(_MossTex, muv);
            float patch = tex2D(_MossTex, IN.worldPos.xz * 0.07).g * 3.0;       // big soft patches from the moss texture itself
            float k = saturate((up - 0.25) * 2.5) * saturate(_MossAmount * (0.6 + patch));
            k = smoothstep(0.15, 0.6, k);
            o.Albedo = lerp(c.rgb, m.rgb, k);
            o.Normal = normalize(lerp(n, UnpackNormal(tex2D(_MossNormal, muv)), k));
            o.Smoothness = lerp(_Glossiness, m.a, k);
            o.Metallic = 0;
            o.Emission = CampsiteLVStandard(IN.worldPos, normalize(WorldNormalVector(IN, o.Normal)), o.Albedo, 0, o.Smoothness, 1);
        }
        ENDCG
    }
    FallBack "Standard"
}
