// 8-view horizontal impostor. The quad turns about the tree's up axis to face the camera and shows the
// two baked views nearest the camera's direction, blended. Frames: 4 x 2 atlas, frame k baked from
// Blender azimuth k*45 deg. Two triangles per tree, GPU instanced.
Shader "Campsite/Impostor"
{
    Properties
    {
        _MainTex ("Frames (RGB, A = coverage)", 2D) = "white" {}
        _BumpMap ("Frame normals (view space)", 2D) = "bump" {}
        _Cutoff ("Alpha cutoff", Range(0,1)) = 0.4
        _Value ("Brightness", Range(0,3)) = 1.3
        _Wrap ("Wrap lighting", Range(0,1)) = 0.35
        _Translucency ("Translucency", Range(0,2)) = 0.3
        _AzimuthSign ("Azimuth sign", Float) = 1
        _AzimuthOffset ("Azimuth offset (deg)", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "IgnoreProjector"="True" "DisableBatching"="True" }
        Cull Off
        CGPROGRAM
        #pragma surface surf Fir vertex:vert alphatest:_Cutoff addshadow dithercrossfade noambient   // addshadow: in the camera depth texture, so the RED_SIM fog (and its depth guard) sees impostors
        #pragma multi_compile_instancing
        #pragma instancing_options lodfade
        #pragma target 3.5
        #include "CampsiteLV.cginc"
        sampler2D _MainTex, _BumpMap;
        half _Wrap, _Translucency, _Value; float _AzimuthSign, _AzimuthOffset;
        struct Input { float4 fA; float4 fB; float3 worldPos; float3 worldNormal; INTERNAL_DATA };

        half4 LightingFir (SurfaceOutput s, half3 lightDir, half3 viewDir, half atten)
        {
            half ndl = dot(s.Normal, lightDir);
            half diff = saturate((ndl + _Wrap) / (1 + _Wrap));
            half back = pow(saturate(dot(viewDir, -lightDir)), 4) * _Translucency;
            half4 c; c.rgb = s.Albedo * _LightColor0.rgb * (diff + back) * atten; c.a = s.Alpha; return c;
        }

        float2 FrameUV (float k, float2 uv)
        {
            float col = fmod(k, 4); float row = floor(k / 4);
            return float2((col + uv.x) / 4, 1 - (row + 1) / 2 + uv.y / 2);
        }

        void vert (inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            float3 cam = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos, 1)).xyz;
            float2 d = cam.xz; float len = length(d); d = len > 1e-4 ? d / len : float2(0, 1);
            float3 toCam = float3(d.x, 0, d.y);
            float3 right = float3(-toCam.z, 0, toCam.x);
            // quad vertices: x = signed width (m), y = height (m)
            float2 q = v.vertex.xy;
            v.vertex.xyz = right * q.x + float3(0, q.y, 0);
            v.normal = toCam;
            v.tangent = float4(right, -1);
            // which baked views: Blender azimuth of the camera direction
            float az = atan2(-d.y, -d.x) * _AzimuthSign + radians(_AzimuthOffset);
            float f = frac(az / 6.2831853) * 8;
            float k0 = floor(f); float t = f - k0; float k1 = fmod(k0 + 1, 8);
            o.fA = float4(FrameUV(k0, v.texcoord.xy), 0, 0);
            o.fB = float4(FrameUV(k1, v.texcoord.xy), t, 0);
        }

        void surf (Input IN, inout SurfaceOutput o)
        {
            float t = IN.fB.z;
            fixed4 a = tex2D(_MainTex, IN.fA.xy); fixed4 b = tex2D(_MainTex, IN.fB.xy);
            fixed4 c = lerp(a, b, t);
            // 12-07 (Cor: "get full to at least 45"): empty texels stop here, before the normal maps and the light volume
            // lookups. A far tree is one big quad and the forest edge stacks dozens of them per pixel, every one of which
            // ran the full lighting before the alpha test threw it away (Forest at camp ~3 ms in VR). 0.3 stays under
            // every _Cutoff we use (0.4); the surface shader still clips at _Cutoff after this function.
            clip(c.a - 0.3);
            o.Albedo = c.rgb * _Value; o.Alpha = c.a;
            half3 na = UnpackNormal(tex2D(_BumpMap, IN.fA.xy)); half3 nb = UnpackNormal(tex2D(_BumpMap, IN.fB.xy));
            o.Normal = normalize(lerp(na, nb, t));
            o.Emission = o.Albedo * CampsiteAmbient(IN.worldPos, WorldNormalVector(IN, o.Normal));
        }
        ENDCG
    }
    Fallback Off
}
