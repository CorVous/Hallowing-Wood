// A soft camera-facing glow for a far light (the green dock light, Cor 12-03 #3, #18): drawn on a Unity Quad, additive,
// no depth write. The card is turned to face the camera in the vertex shader (view-space offsets, so it works per eye
// in single-pass stereo) and sized in metres (_Size), growing with distance so it never shrinks below _MinAngle
// radians or _MinPixels pixels across (the pixel floor keeps the core a few pixels wide however far off, so it never
// goes sub-pixel and flickers). It fades in with the camera's distance from _FadeNear to _FadeFar metres, so up close
// you see just the lamp, and brightens by _Boost from _BoostNear to _BoostFar metres, so it reads from across the lake
// (#18: "boost the brightness of it significantly from far away"). _Haze (per metre, 0 = off) dims it with distance.
// It is queued after the RED_SIM volumetric fog (Transparent+100), which would otherwise draw over it with the fog of
// the scenery behind it (185 m of lake fog left well under 1 % of it). The radial falloff is computed here (no texture).
// No per-frame Udon. The object's own scale and rotation are ignored; keep it out of static batching (DisableBatching).
Shader "Campsite/Glow Card"
{
    Properties
    {
        [HDR] _Color ("Glow colour (HDR)", Color) = (0.3, 2.0, 0.7, 1)
        _Size ("Size at near range (m)", Float) = 0.6
        _MinAngle ("Smallest size (radians across)", Float) = 0.005
        _MinPixels ("Smallest size (pixels across)", Float) = 6
        _FadeNear ("Fully hidden closer than (m)", Float) = 15
        _FadeFar ("Fully shown from (m)", Float) = 60
        _Boost ("Far brightness (x)", Float) = 2.5
        _BoostNear ("Brightening starts at (m)", Float) = 60
        _BoostFar ("Full brightness from (m)", Float) = 160
        _Haze ("Dimming per metre (0 = none)", Float) = 0
        _Falloff ("Falloff sharpness", Float) = 3
        _PullIn ("Pull toward the camera (m)", Float) = 0.3
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+150" "RenderType" = "Transparent" "IgnoreProjector" = "True" "DisableBatching" = "True" "PreviewType" = "Plane" }
        Blend One One
        ZWrite Off
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            half4 _Color;
            float _Size, _MinAngle, _MinPixels, _FadeNear, _FadeFar, _Boost, _BoostNear, _BoostFar, _Haze, _Falloff, _PullIn;

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half fade : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 centre = mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).xyz;
                float dist = distance(centre, _WorldSpaceCameraPos);
                // one pixel's angle at the view centre: the projection's vertical scale over the target's height (per eye in VR)
                float pixelAngle = 2.0 / max(abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y, 1.0);
                float size = max(_Size, dist * max(_MinAngle, _MinPixels * pixelAngle));
                float3 vc = mul(UNITY_MATRIX_V, float4(centre, 1)).xyz;
                vc.z += min(_PullIn, dist * 0.5);                    // view space looks down -z: +z is toward the camera
                vc.xy += v.vertex.xy * size;                         // the Quad's corners are at +-0.5
                o.pos = mul(UNITY_MATRIX_P, float4(vc, 1));
                o.uv = v.uv * 2 - 1;
                float boost = lerp(1.0, _Boost, smoothstep(_BoostNear, _BoostFar, dist));
                o.fade = smoothstep(_FadeNear, _FadeFar, dist) * boost * exp(-_Haze * dist);
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float r2 = dot(i.uv, i.uv);
                half a = exp2(-_Falloff * 4 * r2) * saturate(1 - r2);   // soft round, zero at the card's edge
                return half4(_Color.rgb * (a * i.fade), 0);
            }
            ENDCG
        }
    }
    Fallback Off
}
