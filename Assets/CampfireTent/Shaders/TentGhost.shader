// Unlit, see-through colour with a brighter rim: the tent's ghost stakes (where a held stake goes) and the soft glow
// shell on its grab handles when a hand is near. Not lit, so it needs no Light Volumes (the "Unlit/" prefix also keeps
// CampsiteLvMaterials away from it). Single-pass instanced stereo safe. Made here (Cor's tent, round 9).
Shader "Unlit/Tent Ghost"
{
    Properties
    {
        _Color ("Colour", Color) = (0.75, 0.95, 1, 0.3)
        _Rim ("Rim", Range(0, 4)) = 1.5
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _Color;
            float _Rim;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 n : TEXCOORD0;
                float3 v : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata i)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(i.vertex);
                o.n = UnityObjectToWorldNormal(i.normal);
                o.v = WorldSpaceViewDir(i.vertex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float f = 1 - saturate(abs(dot(normalize(i.n), normalize(i.v))));
                fixed4 c = _Color;
                c.a = saturate(c.a * (1 + _Rim * f * f));
                c.rgb *= 1 + _Rim * f;
                return c;
            }
            ENDCG
        }
    }
}
