// A hole in the terrain for a dug pit (R7Dig, the fairy ring). The terrain cannot be dug at runtime, so the pit is a
// bowl mesh under the ground drawn BEFORE the terrain (its material's render queue 1880; Campsite/Terrain AO is
// Geometry-100 = 1900), then this disc over the pit's mouth writes depth only (queue 1890, no colour): the terrain then
// fails the depth test over the mouth and the bowl stays visible. Unlit, casts nothing (no light to read, so no Light
// Volumes either). Single-pass instanced stereo safe.
Shader "Campsite/Dig Mask"
{
    SubShader
    {
        Tags { "Queue" = "Geometry-110" "RenderType" = "Opaque" "IgnoreProjector" = "True" }
        Pass
        {
            ColorMask 0
            ZWrite On
            ZTest LEqual
            Cull Back
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            struct appdata { float4 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }
            fixed4 frag (v2f i) : SV_Target { return 0; }
            ENDCG
        }
    }
    Fallback Off
}
