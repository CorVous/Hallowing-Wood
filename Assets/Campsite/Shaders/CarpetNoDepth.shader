// GENERATED COPY of Campsite/Carpet with no depth-texture (ShadowCaster) pass: for ground-hugging cover (moss carpet, terrain
// plants) that sits centimetres above ground the depth texture already holds. 12-19: these were 254 draws at spawn in the
// depth pass (0.5 ms); fog and corner shading read the ground under them instead, measured no visible change.
// Do not edit: change the original and copy it again the same way (drop addshadow and the fallback).
// One draw for a mesh that used to carry several plant materials (12-19, the 5 ms goal: a moss carpet patch went out as
// four draws, twice a frame). Each triangle keeps its own material: the mesh stores the old submesh number in uv0.z and
// this shader reads that slot's own textures and numbers, then runs the same code the old material ran: slot kind 0 is
// Campsite/Foliage (wrap light, sway, two-sided), kind 1 is Campsite/Prop Fade with a normal map (Standard light,
// back faces dropped). The textures are the old materials' own, untouched; they share one sampler, so they must share
// filter, wrap and aniso settings (CampPerfMerge checks). Built by Assets/Editor/Perf/CampPerfMerge.cs.
Shader "Campsite/Carpet No Depth"
{
    Properties
    {
        _Tex0 ("Albedo 0", 2D) = "white" {}
        [Normal] _Nrm0 ("Normal 0", 2D) = "bump" {}
        _Tex1 ("Albedo 1", 2D) = "white" {}
        [Normal] _Nrm1 ("Normal 1", 2D) = "bump" {}
        _Tex2 ("Albedo 2", 2D) = "white" {}
        [Normal] _Nrm2 ("Normal 2", 2D) = "bump" {}
        _Tex3 ("Albedo 3", 2D) = "white" {}
        [Normal] _Nrm3 ("Normal 3", 2D) = "bump" {}
        // A: kind (0 Foliage, 1 Prop Fade), cutoff, Foliage value | PF smoothness, Foliage saturation | PF metallic
        // B: Foliage wrap, Foliage translucency, PF normal scale, unused
        _A0 ("Slot 0 A", Vector) = (0,0.5,1,1)
        _B0 ("Slot 0 B", Vector) = (0.35,0.4,1,0)
        _C0 ("Slot 0 colour (PF)", Color) = (1,1,1,1)
        _A1 ("Slot 1 A", Vector) = (0,0.5,1,1)
        _B1 ("Slot 1 B", Vector) = (0.35,0.4,1,0)
        _C1 ("Slot 1 colour (PF)", Color) = (1,1,1,1)
        _A2 ("Slot 2 A", Vector) = (0,0.5,1,1)
        _B2 ("Slot 2 B", Vector) = (0.35,0.4,1,0)
        _C2 ("Slot 2 colour (PF)", Color) = (1,1,1,1)
        _A3 ("Slot 3 A", Vector) = (0,0.5,1,1)
        _B3 ("Slot 3 B", Vector) = (0.35,0.4,1,0)
        _C3 ("Slot 3 colour (PF)", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "IgnoreProjector"="True" }
        Cull Off
        CGPROGRAM
        #pragma surface surf Carpet dithercrossfade noambient vertex:vert
        #pragma multi_compile_instancing
        #pragma instancing_options lodfade
        #pragma target 4.0
        #include "UnityPBSLighting.cginc"
        #include "CampsiteLV.cginc"
        UNITY_DECLARE_TEX2D(_Tex0);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_Nrm0);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_Tex1);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_Nrm1);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_Tex2);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_Nrm2);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_Tex3);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_Nrm3);
        half4 _A0, _B0, _A1, _B1, _A2, _B2, _A3, _B3;
        fixed4 _C0, _C1, _C2, _C3;
        float _UdonCampWind;

        struct Input { float2 tuv; float slot; fixed facing : VFACE; float3 worldPos; float3 worldNormal; INTERNAL_DATA };

        struct SurfaceOutputCarpet
        {
            fixed3 Albedo; float3 Normal; half3 Emission; half Metallic; half Smoothness; half Occlusion; fixed Alpha;
            half Kind; half Wrap; half Transl;
        };

        // Campsite/Foliage's sway, unchanged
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
            float amp = (0.06 * hc * hc + 0.008 * h) * gust * _UdonCampWind;
            float3 off = float3(sway.x + flutter, 0, sway.y + flutter * 0.5) * amp;
            v.vertex.xyz += mul((float3x3)unity_WorldToObject, off);
        }
        void vert (inout appdata_full v, out Input data)
        {
            UNITY_INITIALIZE_OUTPUT(Input, data);
            data.tuv = v.texcoord.xy;
            data.slot = v.texcoord.z;
            int k = (int)(v.texcoord.z + 0.5);
            half kind = k == 0 ? _A0.x : (k == 1 ? _A1.x : (k == 2 ? _A2.x : _A3.x));
            if (kind < 0.5) Sway(v);
        }

        SurfaceOutputStandard Std (SurfaceOutputCarpet s)
        {
            SurfaceOutputStandard o;
            o.Albedo = s.Albedo; o.Normal = s.Normal; o.Emission = s.Emission; o.Metallic = s.Metallic;
            o.Smoothness = s.Smoothness; o.Occlusion = s.Occlusion; o.Alpha = s.Alpha;
            return o;
        }
        inline half4 LightingCarpet (SurfaceOutputCarpet s, half3 viewDir, UnityGI gi)
        {
            if (s.Kind > 0.5) return LightingStandard(Std(s), viewDir, gi);
            // Foliage's LightingFir: gi.light.color already carries the attenuation
            half ndl = dot(s.Normal, gi.light.dir);
            half diff = saturate((ndl + s.Wrap) / (1 + s.Wrap));
            half back = pow(saturate(dot(viewDir, -gi.light.dir)), 4) * s.Transl;
            half4 c;
            c.rgb = s.Albedo * gi.light.color * (diff + back);
            c.a = s.Alpha;
            return c;
        }
        inline void LightingCarpet_GI (SurfaceOutputCarpet s, UnityGIInput data, inout UnityGI gi)
        {
            if (s.Kind > 0.5) { LightingStandard_GI(Std(s), data, gi); return; }
            gi.light = data.light;
            gi.light.color *= data.atten;
            gi.indirect.diffuse = 0;
            gi.indirect.specular = 0;
        }

        #ifdef SHADER_TARGET_SURFACE_ANALYSIS
            #define SLOT_SAMPLE(i) t = UNITY_SAMPLE_TEX2D_SAMPLER(_Tex##i, _Tex0, uv); nt = UNITY_SAMPLE_TEX2D_SAMPLER(_Nrm##i, _Tex0, uv); A = _A##i; B = _B##i; C = _C##i;
        #else
            #define SLOT_SAMPLE(i) t = _Tex##i.SampleGrad(sampler_Tex0, uv, dx, dy); nt = _Nrm##i.SampleGrad(sampler_Tex0, uv, dx, dy); A = _A##i; B = _B##i; C = _C##i;
        #endif

        void surf (Input IN, inout SurfaceOutputCarpet o)
        {
            float2 uv = IN.tuv;
            float2 dx = ddx(uv), dy = ddy(uv);
            int k = (int)(IN.slot + 0.5);
            fixed4 t, nt, C; half4 A, B;
            [branch] if (k == 0) { SLOT_SAMPLE(0) }
            else [branch] if (k == 1) { SLOT_SAMPLE(1) }
            else [branch] if (k == 2) { SLOT_SAMPLE(2) }
            else { SLOT_SAMPLE(3) }
            o.Kind = A.x; o.Wrap = B.x; o.Transl = B.y;
            o.Metallic = 0; o.Smoothness = 0; o.Occlusion = 1;
            if (A.x < 0.5)
            {
                // Campsite/Foliage
                clip(t.a - A.y);
                half l = dot(t.rgb, half3(0.299, 0.587, 0.114));
                o.Albedo = lerp(l.xxx, t.rgb, A.w) * A.z;
                o.Alpha = t.a;
                half3 n = UnpackNormal(nt);
                n.z *= IN.facing > 0 ? 1 : -1;
                o.Normal = n;
                o.Emission = o.Albedo * CampsiteAmbient(IN.worldPos, WorldNormalVector(IN, o.Normal));
            }
            else
            {
                // Campsite/Prop Fade with _NORMALMAP (opaque, back faces culled)
                clip(IN.facing > 0 ? 1 : -1);
                o.Albedo = t.rgb * C.rgb;
                o.Alpha = 1;
                o.Normal = UnpackScaleNormal(nt, B.z);
                o.Metallic = A.w;
                o.Smoothness = A.z;
                o.Emission = CampsiteLVStandard(IN.worldPos, normalize(WorldNormalVector(IN, o.Normal)), o.Albedo, o.Metallic, o.Smoothness, o.Occlusion);
            }
        }
        ENDCG
    }
    Fallback Off
}
