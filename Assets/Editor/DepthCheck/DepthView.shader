// Test only: shows _CameraDepthTexture as grey (near dark, far white) on a quad in front of the camera
Shader "Hidden/CampsiteDepthView"
{
    SubShader
    {
        Tags { "Queue"="Overlay" }
        ZTest Always ZWrite Off Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            struct v2f { float4 pos : SV_POSITION; float4 sp : TEXCOORD0; };
            v2f vert(float4 v : POSITION) { v2f o; o.pos = UnityObjectToClipPos(v); o.sp = ComputeScreenPos(o.pos); return o; }
            float4 frag(v2f i) : SV_Target
            {
                float d = Linear01Depth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.sp.xy / i.sp.w));
                return float4(pow(d, 0.25).xxx, 1);
            }
            ENDCG
        }
    }
}
