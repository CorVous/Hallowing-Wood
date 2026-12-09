// Soft fog bank: a quad that turns about the vertical to face the camera, with a round soft falloff,
// faded where it meets geometry (scene depth) and when the camera walks into it.
Shader "Campsite/FogSheet"
{
    Properties
    {
        _Color ("Color", Color) = (0.74, 0.78, 0.8, 1)
        _Alpha ("Opacity", Range(0, 1)) = 0.3
        _Soft ("Soft edge against geometry (m)", Float) = 6
        _Near ("Fade near the camera (m)", Float) = 14
    }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "IgnoreProjector"="True" "DisableBatching"="True" }
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            fixed4 _Color; float _Alpha, _Soft, _Near;
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float4 sp : TEXCOORD1; float eyeZ : TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert (appdata v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                v2f o; UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 c = mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).xyz;
                float sx = length(unity_ObjectToWorld._m00_m10_m20), sy = length(unity_ObjectToWorld._m01_m11_m21);
                float3 toCam = _WorldSpaceCameraPos - c; toCam.y = 0; toCam = normalize(toCam + float3(1e-4, 0, 0));
                float3 right = float3(-toCam.z, 0, toCam.x);
                float3 wp = c + right * v.vertex.x * sx + float3(0, 1, 0) * v.vertex.y * sy;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1));
                o.uv = v.uv; o.sp = ComputeScreenPos(o.pos);
                o.eyeZ = -mul(UNITY_MATRIX_V, float4(wp, 1)).z;
                return o;
            }
            fixed4 frag (v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 d = (i.uv * 2 - 1) * float2(1, 1.25);
                float r = saturate(1 - dot(d, d)); r *= r;
                float scene = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture, UNITY_PROJ_COORD(i.sp)));
                float soft = saturate((scene - i.eyeZ) / _Soft);
                float nearF = saturate((i.eyeZ - 2) / _Near);
                return fixed4(_Color.rgb, r * _Alpha * soft * nearF);
            }
            ENDCG
        }
    }
    Fallback Off
}
