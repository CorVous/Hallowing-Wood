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
        [Toggle(_LV_PER_VERTEX)] _LVPerVertex ("Light volumes per vertex (trees)", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Lambert addshadow dithercrossfade noambient vertex:vert
        #pragma multi_compile_instancing
        #pragma instancing_options lodfade
        #pragma target 3.5
        #pragma shader_feature_local _LV_PER_VERTEX
        #include "CampsiteLV.cginc"
        sampler2D _MainTex, _BumpMap; half _Value, _BumpScale;
        struct Input { float2 uv_MainTex; fixed4 color : COLOR; float3 worldPos; float3 worldNormal; INTERNAL_DATA
        #ifdef _LV_PER_VERTEX
            float4 lvA; float4 lvB; float4 lvC;
        #endif
        };
        // 12-13: as the fir needles (Foliage.shader, 12-07): the light volume SH looked up per vertex (the point-light
        // cluster lookup per pixel was the cost), evaluated per pixel with the normal-mapped normal
        void vert (inout appdata_full v, out Input data)
        {
            UNITY_INITIALIZE_OUTPUT(Input, data);
        #ifdef _LV_PER_VERTEX
            float3 L0, L1r, L1g, L1b;
            LightVolumeSH(mul(unity_ObjectToWorld, v.vertex).xyz, L0, L1r, L1g, L1b);
            data.lvA = float4(L0, L1r.x); data.lvB = float4(L1r.yz, L1g.xy); data.lvC = float4(L1g.z, L1b);
        #endif
        }
        void surf (Input IN, inout SurfaceOutput o)
        {
            o.Albedo = tex2D(_MainTex, IN.uv_MainTex).rgb * _Value * IN.color.r;   // crown and ground shading baked per vertex
            half3 n = UnpackNormal(tex2D(_BumpMap, IN.uv_MainTex)); n.xy *= _BumpScale; o.Normal = normalize(n);
        #ifdef _LV_PER_VERTEX
            float3 L1r = float3(IN.lvA.w, IN.lvB.xy), L1g = float3(IN.lvB.zw, IN.lvC.x);
            o.Emission = o.Albedo * max(0, LightVolumeEvaluate(WorldNormalVector(IN, o.Normal), IN.lvA.xyz, L1r, L1g, IN.lvC.yzw));
        #else
            o.Emission = o.Albedo * CampsiteAmbient(IN.worldPos, WorldNormalVector(IN, o.Normal));
        #endif
        }
        ENDCG
    }
    Fallback "Diffuse"
}
