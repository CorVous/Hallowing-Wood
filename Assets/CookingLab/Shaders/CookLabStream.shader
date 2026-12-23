// A thin stream of something poured, or a crumb of egg shell: vertex colour, lit simply.
Shader "CookingLab/Stream"
{
    Properties { _Tint ("Tint", Color) = (1,1,1,1) }
    SubShader
    {
        Tags { "RenderType" = "Opaque" } Cull Off
        CGPROGRAM
        #pragma surface surf Standard nolightmap nodynlightmap noshadow noambient
        #pragma multi_compile_instancing
        #include "Assets/Campsite/Shaders/CampsiteLV.cginc"
        fixed4 _Tint; struct Input { float4 color : COLOR; float3 worldPos; float3 worldNormal; };
        void surf(Input IN, inout SurfaceOutputStandard o) { o.Albedo = IN.color.rgb * _Tint.rgb; o.Smoothness = .75; o.Emission = CampsiteLVStandard(IN.worldPos, normalize(IN.worldNormal), o.Albedo, 0, .75, 1); }
        ENDCG
    }
}
