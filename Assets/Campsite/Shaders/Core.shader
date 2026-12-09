// Inner crown core: dark, matte, instanced; hides the see-through gaps between cards.
Shader "Campsite/Core"
{
    Properties { _Color ("Color", Color) = (0.045, 0.07, 0.032, 1) }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #include "CampsiteLV.cginc"
        #pragma surface surf Lambert addshadow dithercrossfade noambient
        #pragma multi_compile_instancing
        #pragma instancing_options lodfade
        fixed4 _Color;
        struct Input { float3 worldPos; float3 worldNormal; };
        void surf (Input IN, inout SurfaceOutput o) { o.Albedo = _Color.rgb; o.Emission = o.Albedo * CampsiteAmbient(IN.worldPos, normalize(IN.worldNormal)); }
        ENDCG
    }
    Fallback "Diffuse"
}
