// A thin stream of something poured, or a crumb of egg shell: vertex colour, lit simply.
Shader "CookingLab/Stream"
{
    Properties { _Tint ("Tint", Color) = (1,1,1,1) }
    SubShader
    {
        Tags { "RenderType" = "Opaque" } Cull Off
        CGPROGRAM
        #pragma surface surf Standard nolightmap nodynlightmap noshadow
        #pragma multi_compile_instancing
        fixed4 _Tint; struct Input { float4 color : COLOR; };
        void surf(Input IN, inout SurfaceOutputStandard o) { o.Albedo = IN.color.rgb * _Tint.rgb; o.Smoothness = .75; }
        ENDCG
    }
}
