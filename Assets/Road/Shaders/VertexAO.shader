// Standard-lit surface that darkens by ambient occlusion baked into the mesh's vertex colour (red channel).
// Used on the shuttle bus (AO baked in Blender by Campsite/road/tools/bus_reduce.py -bakeao) so its panel
// seams and recesses read as one body, as in the Cycles render.
Shader "Campsite/Vertex AO"
{
    Properties
    {
        _Color ("Colour", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Glossiness ("Smoothness", Range(0,1)) = 0.5
        _Metallic ("Metallic", Range(0,1)) = 0
        [HDR] _EmissionColor ("Emission", Color) = (0,0,0,1)
        _EmissionMap ("Emission map", 2D) = "white" {}
        _AO ("AO strength", Range(0,1)) = 0.85
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows
        #pragma target 3.0
        sampler2D _MainTex, _EmissionMap;
        fixed4 _Color, _EmissionColor;
        half _Glossiness, _Metallic, _AO;
        struct Input { float2 uv_MainTex; float4 color : COLOR; };
        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            half ao = lerp(1, IN.color.r, _AO);
            o.Albedo = c.rgb * lerp(1, ao, 0.6);   // some into the colour so it shows under flat overcast light
            o.Occlusion = ao;
            o.Smoothness = _Glossiness * lerp(0.5, 1, ao);
            o.Metallic = _Metallic;
            o.Emission = tex2D(_EmissionMap, IN.uv_MainTex).rgb * _EmissionColor.rgb;
        }
        ENDCG
    }
    FallBack "Standard"
}
