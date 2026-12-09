// The water in the fire kit's bucket (Cor 12-03 "make the bucket water ... look better"). A see-through surface on a
// flat disc: a tint that deepens toward the middle-of-view, the sky / reflection probe on top by a Schlick fresnel (water
// F0 0.02), the sun's highlight, and small rings and wavelets moving over it (procedural normals, no texture). Ambient and
// the lanterns' / street lamps' light come from VRC Light Volumes (CampsiteLVStandard: volumes, point lights and their
// specular), so it darkens at night like everything else.
// FireBucket keeps the disc level in the world and hands over the bucket's inside each frame (material property block):
// _BucketBase.xyz the floor's middle, .w its radius; _BucketAxis.xyz the bucket's up, .w the radius at the rim;
// _BucketLen floor to rim. Pixels outside that tapered cylinder (the disc is wider than the bucket, so it still fills it
// when the bucket tilts) are clipped. _BucketLen 0: no clipping.
Shader "Campsite/Bucket Water"
{
    Properties
    {
        _Color ("Shallow tint", Color) = (0.36, 0.46, 0.44, 1)
        _DeepColor ("Deep tint", Color) = (0.07, 0.12, 0.13, 1)
        _Alpha ("Opacity (looking down)", Range(0,1)) = 0.55
        _Ripple ("Ripple strength", Range(0,1)) = 0.35
        _RippleScale ("Ripple size (waves per metre)", Float) = 38
        _RippleSpeed ("Ripple speed", Float) = 1.2
        _Smoothness ("Smoothness", Range(0,1)) = 0.95
        _BucketBase ("Bucket floor (xyz) and its radius (w)", Vector) = (0,0,0,0)
        _BucketAxis ("Bucket up (xyz) and rim radius (w)", Vector) = (0,1,0,0)
        _BucketLen ("Bucket floor to rim", Float) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Tags { "LightMode" = "ForwardBase" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "Assets/Campsite/Shaders/CampsiteLV.cginc"

            fixed4 _Color, _DeepColor;
            half _Alpha, _Ripple, _RippleScale, _RippleSpeed, _Smoothness;
            float4 _BucketBase, _BucketAxis;
            float _BucketLen;

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 wpos : TEXCOORD0;
                float3 up : TEXCOORD1;        // the disc's normal, world
                float3 tx : TEXCOORD2;        // its x axis, world
                UNITY_FOG_COORDS(3)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.up = normalize(mul((float3x3)unity_ObjectToWorld, float3(0, 1, 0)));
                o.tx = normalize(mul((float3x3)unity_ObjectToWorld, float3(1, 0, 0)));
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            // height-field slope (d/dx, d/dz) of a few travelling wavelets and two slow rings from the middle
            float2 Slope(float2 p, float t)
            {
                float2 s = 0;
                float2 d0 = float2(0.8, 0.6), d1 = float2(-0.45, 0.9), d2 = float2(-0.95, -0.3);
                s += d0 * cos(dot(p, d0) * _RippleScale + t * 3.1) * 0.5;
                s += d1 * cos(dot(p, d1) * _RippleScale * 1.37 + t * 2.3) * 0.35;
                s += d2 * cos(dot(p, d2) * _RippleScale * 0.71 + t * 1.7) * 0.4;
                float r = length(p) + 1e-4;
                s += (p / r) * cos(r * _RippleScale * 1.6 - t * 4.0) * 0.3 * saturate(1.0 - r * 4.0);
                return s;
            }

            fixed4 frag (v2f i, fixed facing : VFACE) : SV_Target
            {
                // only inside the bucket
                [branch] if (_BucketLen > 0)
                {
                    float3 rel = i.wpos - _BucketBase.xyz;
                    float h = dot(rel, _BucketAxis.xyz);
                    float rad = lerp(_BucketBase.w, _BucketAxis.w, saturate(h / _BucketLen));
                    clip(rad - length(rel - _BucketAxis.xyz * h));
                    clip(_BucketLen - h);
                }
                float3 up = normalize(i.up);
                float3 tx = normalize(i.tx - up * dot(i.tx, up));
                float3 tz = cross(tx, up);
                float2 local = float2(dot(i.wpos - _BucketBase.xyz, tx), dot(i.wpos - _BucketBase.xyz, tz));
                float2 sl = Slope(local, _Time.y * _RippleSpeed) * (_Ripple * 0.12);
                float3 n = normalize(up - tx * sl.x - tz * sl.y);
                float3 v = normalize(_WorldSpaceCameraPos - i.wpos);
                if (facing < 0) n = -n;   // seen from under (a tipped bucket)
                float nv = saturate(dot(n, v));
                float fres = 0.02 + 0.98 * pow(1.0 - nv, 5.0);

                // body colour: deeper looking down into it, lit by the light volumes (ambient, lanterns) and the sun
                float3 tint = lerp(_Color.rgb, _DeepColor.rgb, nv * 0.6);
                float3 ambient = CampsiteLVStandard(i.wpos, n, tint, 0, _Smoothness, 1);
                float3 l = normalize(_WorldSpaceLightPos0.xyz);
                float3 sun = _LightColor0.rgb * saturate(dot(n, l)) * tint * 0.6;
                // reflection: the probe (sky, trees), the sun's glint
                float3 r = reflect(-v, n);
                half4 probe = UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, r, (1 - _Smoothness) * 6);
                float3 refl = DecodeHDR(probe, unity_SpecCube0_HDR);
                float3 hv = normalize(l + v);
                float glint = pow(saturate(dot(n, hv)), 900 * _Smoothness) * 6;
                float3 col = (ambient + sun) * (1 - fres) + refl * fres + _LightColor0.rgb * glint;
                float a = saturate(lerp(_Alpha, 1, fres) + glint);
                fixed4 c = fixed4(col, a);
                UNITY_APPLY_FOG(i.fogCoord, c);
                return c;
            }
            ENDCG
        }
    }
    FallBack Off
}
