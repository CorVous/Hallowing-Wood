// Performance mode's fog over the sky (12-11, Cor: "the fog on performance needs to get ... super duper thick" at the
// edges). Unity's exponential fog never touches the skybox, so near a wrap line the ground and trees went fog-grey but
// the sky stayed bright behind black tree silhouettes. This is one big inside-out sphere, centred on the camera in the
// vertex shader (any eye, VR or desktop; its own transform only sets the culling bounds: keep it huge at the origin),
// drawn after the opaques and the skybox in the fog's own colour (unity_FogColor, what Unity's fog blends to):
//   alpha = 1 - exp(-sigma * L),  L = metres of a fog layer `_Height` thick along the view ray (capped at _MaxLength)
// so the horizon fills first and the zenith last, as a ray through a real layer would. sigma is the global
// _UdonCampSkyFog (CampsiteWrapper, Performance only: the edge's share of the density; 0 well inside the map, where
// the renderer is off anyway). Geometry nearer than the sphere keeps its own (Unity-fogged) colour.
Shader "Campsite/Sky Fog Dome"
{
    Properties
    {
        _Height ("Fog layer height (m)", Float) = 40
        _MaxLength ("Longest path (m)", Float) = 260
    }
    SubShader
    {
        Tags { "Queue" = "Transparent-10" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Sphere" }
        Cull Front
        ZWrite Off
        ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float _Height, _MaxLength;
            float _UdonCampSkyFog;
            // 12-20 Cor: trees stop at 45 m, so bright sky showed through gaps low in the tree line. A band in the fog's
            // colour, solid at the horizon and gone by about 27 degrees up, in every mode (CampsiteWrapper sets it to 1).
            float _UdonCampSkyHorizon;

            struct appdata { float4 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 dir = normalize(v.vertex.xyz);
                float3 world = _WorldSpaceCameraPos + dir * (_ProjectionParams.z * 0.9);
                o.pos = UnityWorldToClipPos(world);
                o.dir = dir;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float len = d.y > 0.0 ? min(_MaxLength, _Height / max(d.y, 1e-3)) : _MaxLength;
                float a = 1.0 - exp(-max(_UdonCampSkyFog, 0.0) * len);
                float h = saturate(1.0 - max(d.y, 0.0) / 0.45);
                a = max(a, saturate(_UdonCampSkyHorizon) * h * h * (3.0 - 2.0 * h));
                return fixed4(unity_FogColor.rgb, a);
            }
            ENDCG
        }
    }
}
