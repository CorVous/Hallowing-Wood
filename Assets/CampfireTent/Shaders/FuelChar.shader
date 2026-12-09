// Fuel that chars and glows on the fire (Cor 12-02 round 6 #30: "when something's on fire, it progressively gets more
// charred, and red and glowing"). Campsite/Prop Fade's look (albedo, normal map, smoothness, VRC Light Volumes ambient
// through CampsiteLVStandard, LOD dither) plus two per-renderer numbers that FireManager sets with a MaterialPropertyBlock
// (no material copies, no per-frame Udon):
//   _Char  0 fresh .. 1 burnt black. Char spreads in blotches (char_cracks_ms.png G), then the whole piece is black
//          "alligator" char: dark blocks with deeper cracks between them (R) and a little grey ash on the tops late on.
//   _Ember 0 .. 1 while the piece burns: the cracks glow orange-red and breathe (a slow pulse per block, from _Time in
//          the shader), the block tops glow faintly.
// The char pattern is sampled triplanar in the object's own space, scaled to metres by the object's scale (so a sheet
// of paper towel made from a scaled cube gets the same size of block as a log), so it sticks to a piece as it moves.
Shader "Campsite/Fuel Char"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _BumpScale ("Normal Scale", Float) = 1
        [Normal] _BumpMap ("Normal", 2D) = "bump" {}
        _Glossiness ("Smoothness", Range(0,1)) = 0.12
        _CharTex ("Char (R cracks, G blotch, B block shade)", 2D) = "black" {}
        _CharScale ("Char blocks per metre (texture repeats)", Float) = 8
        _Char ("Char", Range(0,1)) = 0
        _Ember ("Ember", Range(0,1)) = 0
        [HDR] _EmberColor ("Ember Color", Color) = (3.2, 0.75, 0.12, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow dithercrossfade noambient vertex:vert
        #pragma target 3.5
        #pragma multi_compile_instancing
        #pragma instancing_options lodfade
        #pragma shader_feature_local _NORMALMAP
        #include "Assets/Campsite/Shaders/CampsiteLV.cginc"
        sampler2D _MainTex, _BumpMap, _CharTex;
        fixed4 _Color;
        half4 _EmberColor;
        half _Glossiness, _BumpScale, _CharScale, _Char, _Ember;
        struct Input
        {
            float2 uv_MainTex;
            float3 worldPos;
            float3 worldNormal;
            float3 oPos;      // object space, in metres
            float3 oNrm;
            INTERNAL_DATA
        };
        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            float3 s = float3(length(unity_ObjectToWorld._m00_m10_m20), length(unity_ObjectToWorld._m01_m11_m21), length(unity_ObjectToWorld._m02_m12_m22));
            o.oPos = v.vertex.xyz * s;
            o.oNrm = normalize(v.normal / max(s, 1e-4));
        }
        // triplanar sample of the char mask in object space
        half3 CharMask(float3 p, float3 n)
        {
            float3 w = pow(abs(n), 4); w /= (w.x + w.y + w.z + 1e-4);
            p *= _CharScale;
            half3 a = tex2D(_CharTex, p.zy).rgb, b = tex2D(_CharTex, p.xz).rgb, c = tex2D(_CharTex, p.xy).rgb;
            return a * w.x + b * w.y + c * w.z;
        }
        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 t = tex2D(_MainTex, IN.uv_MainTex);
            half3 alb = t.rgb * _Color.rgb;
            o.Normal = float3(0, 0, 1);
        #ifdef _NORMALMAP
            o.Normal = UnpackScaleNormal(tex2D(_BumpMap, IN.uv_MainTex), _BumpScale);
        #endif
            half smooth = _Glossiness;
            half3 em = 0;
            if (_Char > 0.001)
            {
                half3 m = CharMask(IN.oPos, IN.oNrm);
                half crack = m.r, blot = m.g, shade = m.b;
                // where it has charred: blotches first (low G), all of it by _Char = 1
                half k = saturate((_Char * 1.6 - 0.3 - blot * 0.7) / 0.2);
                // scorched edge round a charred patch: browned, not yet black
                half scorch = saturate((_Char * 1.6 - blot * 0.7) / 0.35) * (1 - k);
                half3 charCol = lerp(0.045, 0.085, shade) * (1 - 0.75 * crack);
                charCol += 0.10 * saturate(_Char * 3 - 2) * (1 - crack) * shade;      // grey ash on the block tops late on
                alb = lerp(alb * lerp(half3(1, 1, 1), half3(0.5, 0.36, 0.24), scorch), charCol, k);
                smooth = lerp(smooth, 0.32 * (1 - crack), k);                          // char has a dull sheen, the cracks none
                o.Normal = normalize(lerp(o.Normal, float3(0, 0, 1), k * 0.6));         // charred: the wood's grain bump fades
                // embers: the cracks of the charred part glow and breathe, block by block
                half pulse = 0.55 + 0.45 * sin(_Time.y * (1.7 + shade) + shade * 31.0 + blot * 9.0);
                half glow = (pow(crack, 1.5) * pulse + 0.08 * (1 - crack)) * k;
                em = _EmberColor.rgb * (_Ember * glow);
            }
            o.Albedo = alb;
            o.Alpha = 1;
            o.Metallic = 0;
            o.Smoothness = smooth;
            o.Occlusion = 1;
            o.Emission = CampsiteLVStandard(IN.worldPos, normalize(WorldNormalVector(IN, o.Normal)), o.Albedo, o.Metallic, o.Smoothness, o.Occlusion) + em;
        }
        ENDCG
    }
    FallBack "Standard"
}
