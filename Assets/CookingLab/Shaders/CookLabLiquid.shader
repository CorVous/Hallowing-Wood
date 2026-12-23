// Water, broth or milk in a dish: a tinted surface with small moving ripples. Drawn with depth so food can stand in it.
Shader "CookingLab/Liquid"
{
    Properties { _Color ("Colour", Color) = (.8, .8, .7, 1) _Ripple ("Ripple", Range(0, .3)) = .06 }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-50" "IgnoreProjector" = "True" }
        CGPROGRAM
        #pragma surface surf Standard alpha:premul nolightmap nodynlightmap noambient
        #pragma target 3.0
        #pragma multi_compile_instancing
        #include "Assets/Campsite/Shaders/CampsiteLV.cginc"
        UNITY_INSTANCING_BUFFER_START(P) UNITY_DEFINE_INSTANCED_PROP(float4, _Color) UNITY_INSTANCING_BUFFER_END(P)
        float _Ripple; struct Input { float3 worldPos; float3 worldNormal; INTERNAL_DATA };
        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float4 c = UNITY_ACCESS_INSTANCED_PROP(P, _Color); float2 p = IN.worldPos.xz * 90; float t = _Time.y * 1.6;
            float2 n = float2(sin(p.x + t) + sin(p.x * .6 - p.y * 1.3 + t * 1.3), cos(p.y - t * .8) + sin(p.x * 1.1 + p.y * .7 - t)) * _Ripple;
            o.Albedo = c.rgb * .8; o.Normal = normalize(float3(n, 1)); o.Smoothness = .93; o.Alpha = lerp(.5, .93, saturate(1.5 - dot(c.rgb, .333) * 1.2 + step(.94, c.a) * .1));
            o.Emission = CampsiteLVStandard(IN.worldPos, normalize(WorldNormalVector(IN, o.Normal)), o.Albedo * o.Alpha, 0, o.Smoothness, 1);
        }
        ENDCG
    }
}
