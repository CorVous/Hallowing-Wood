// 12-08 (FOR_LATER 12-03: "the river has no rain clamp, only the lake"): a surface only the rain's top-down capture sees.
// GPU Rain finds where drops land from an orthographic depth capture of its Surface Layers; the river water is a
// transparent sheet that writes no depth, so drops fell through it to the bed. The lake is clamped to one flat level
// (Tools/redsim_rain_lake.py), but the river runs downhill, so it gets this instead: a copy of the river ribbon a couple of
// centimetres under the water, depth only. Every perspective camera (players, VR eyes, mirrors, photo cameras) collapses it
// to nothing in the vertex stage, so nobody sees it and it hides nothing; only orthographic cameras (the rain capture)
// draw it. No shadow caster, so it is in no depth texture or shadow map either.
Shader "Campsite/Rain Surface Only"
{
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "IgnoreProjector"="True" }
        Pass
        {
            ColorMask 0
            ZWrite On
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 vert (float4 v : POSITION) : SV_POSITION
            {
                if (unity_OrthoParams.w < 0.5) return float4(0, 0, -2, 1);   // perspective: outside the clip volume
                return UnityObjectToClipPos(v);
            }
            fixed4 frag () : SV_Target { return 0; }
            ENDCG
        }
    }
    Fallback Off
}
