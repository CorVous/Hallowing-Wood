// GENERATED COPY of Campsite/Foliage with no depth-texture (ShadowCaster) pass: for ground-hugging cover (moss carpet, terrain
// plants) that sits centimetres above ground the depth texture already holds. 12-19: these were 254 draws at spawn in the
// depth pass (0.5 ms); fog and corner shading read the ground under them instead, measured no visible change.
// Do not edit: change the original and copy it again the same way (drop addshadow and the fallback).
// Needle cards: alpha-tested, two-sided, wrapped diffuse plus light through the needles.
// GPU instanced, LOD cross-fade by dithering.
// 12-07 (Cor: "add a breeze for the foliage back"): a gentle sway in the vertex stage, scaled by the global _UdonCampWind
// (12-08: CampGraphics sets it to 1 in every mode; vertex stage only). Height above the object's
// own origin drives it; a static-batched mesh (origin at the world origin) does not sway.
Shader "Campsite/Foliage No Depth"
{
    Properties
    {
        _MainTex ("Atlas (RGB, A = coverage)", 2D) = "white" {}
        _BumpMap ("Normal", 2D) = "bump" {}
        _Cutoff ("Alpha cutoff", Range(0,1)) = 0.4
        _Value ("Brightness", Range(0,2)) = 0.7
        _Saturation ("Saturation", Range(0,2)) = 1.15
        _Wrap ("Wrap lighting", Range(0,1)) = 0.35
        _Translucency ("Translucency", Range(0,2)) = 0.4
        [Toggle(_LV_PER_VERTEX)] _LVPerVertex ("Light volumes per vertex (trees)", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "IgnoreProjector"="True" }
        Cull Off
        CGPROGRAM
        #pragma surface surf Fir alphatest:_Cutoff dithercrossfade noambient vertex:vert
        #pragma multi_compile_instancing
        #pragma instancing_options lodfade
        #pragma target 3.5
        #pragma shader_feature_local _LV_PER_VERTEX
        #include "CampsiteLV.cginc"
        sampler2D _MainTex, _BumpMap;
        half _Value, _Saturation, _Wrap, _Translucency;
        float _UdonCampWind;

        struct Input { float2 uv_MainTex; fixed facing : VFACE; float3 worldPos; float3 worldNormal; INTERNAL_DATA
        #ifdef _LV_PER_VERTEX
            float4 lvA; float4 lvB; float4 lvC; fixed4 color : COLOR;   // trees: crown shading baked per vertex (tools/grow_fir2.py)
        #endif
        };

        // 12-07 (Cor: "get full to at least 45"): the fir trees' light volume lookup (the light volume point lights: a
        // cluster lookup and up to 12 lights per pixel) ran for every needle-card pixel, several cards deep; at camp the
        // full-detail trees cost about 2 ms in VR, most of it this. The trees (fir_foliage.mat, _LV_PER_VERTEX) take the
        // light volume SH at each vertex instead and evaluate it per pixel with the normal-mapped normal, as before. The
        // point lights are soft over a needle card, so the look holds. Ground cover keeps the per-pixel lookup: its dense
        // meshes have more vertices than pixels (measured 12-07: per-vertex was 2 ms slower there).
        void Sway (inout appdata_full v)
        {
            float3 o = float3(unity_ObjectToWorld._m03, unity_ObjectToWorld._m13, unity_ObjectToWorld._m23);
            if (_UdonCampWind <= 0 || dot(o, o) < 1e-4) return;
            float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
            float h = max(wp.y - o.y, 0);
            float hc = min(h, 1.5);
            float t = _Time.y;
            float gust = 0.65 + 0.35 * sin(t * 0.31 + wp.x * 0.021 + wp.z * 0.017);
            float2 sway = float2(sin(t * 1.15 + o.x * 0.37 + o.z * 0.23), 0.6 * sin(t * 0.9 + o.z * 0.31 - o.x * 0.19));
            float flutter = sin(t * 3.7 + wp.x * 2.1 + wp.y * 1.7 + wp.z * 2.3) * 0.25;
            float amp = (0.06 * hc * hc + 0.008 * h) * gust * _UdonCampWind;   // 12-08: 2x (Cor saw no wind): ~2 cm at 0.5 m, ~7 cm at 1 m, ~30 cm at a 20 m fir top
            float3 off = float3(sway.x + flutter, 0, sway.y + flutter * 0.5) * amp;
            v.vertex.xyz += mul((float3x3)unity_WorldToObject, off);
        }
        void vert (inout appdata_full v, out Input data)
        {
            UNITY_INITIALIZE_OUTPUT(Input, data);
            Sway(v);
        #ifdef _LV_PER_VERTEX
            float3 L0, L1r, L1g, L1b;
            LightVolumeSH(mul(unity_ObjectToWorld, v.vertex).xyz, L0, L1r, L1g, L1b);
            data.lvA = float4(L0, L1r.x); data.lvB = float4(L1r.yz, L1g.xy); data.lvC = float4(L1g.z, L1b);
        #endif
        }

        half4 LightingFir (SurfaceOutput s, half3 lightDir, half3 viewDir, half atten)
        {
            half ndl = dot(s.Normal, lightDir);
            half diff = saturate((ndl + _Wrap) / (1 + _Wrap));
            half back = pow(saturate(dot(viewDir, -lightDir)), 4) * _Translucency;
            half4 c;
            c.rgb = s.Albedo * _LightColor0.rgb * (diff + back) * atten;
            c.a = s.Alpha;
            return c;
        }

        void surf (Input IN, inout SurfaceOutput o)
        {
            fixed4 t = tex2D(_MainTex, IN.uv_MainTex);
            // empty card texels stop here, before the normal map and light volume lookups; 0.3 stays under every
            // _Cutoff we use (0.4-0.45), and the surface shader still clips at _Cutoff afterwards (_Cutoff is only
            // declared by the generated code, after this function)
            clip(t.a - 0.3);
            half l = dot(t.rgb, half3(0.299, 0.587, 0.114));
            o.Albedo = lerp(l.xxx, t.rgb, _Saturation) * _Value;
            o.Alpha = t.a;
            half3 n = UnpackNormal(tex2D(_BumpMap, IN.uv_MainTex));
        #ifdef _LV_PER_VERTEX
            o.Albedo *= IN.color.rgb;        // the trees' card normals already point out of the crown, on both sides
        #else
            n.z *= IN.facing > 0 ? 1 : -1;
        #endif
            o.Normal = n;
        #ifdef _LV_PER_VERTEX
            float3 L1r = float3(IN.lvA.w, IN.lvB.xy), L1g = float3(IN.lvB.zw, IN.lvC.x);
            o.Emission = o.Albedo * max(0, LightVolumeEvaluate(WorldNormalVector(IN, o.Normal), IN.lvA.xyz, L1r, L1g, IN.lvC.yzw));
        #else
            o.Emission = o.Albedo * CampsiteAmbient(IN.worldPos, WorldNormalVector(IN, o.Normal));
        #endif
        }
        ENDCG
    }
    Fallback Off
}
