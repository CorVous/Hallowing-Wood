// Unity's built-in Standard terrain (first pass, up to 4 layers) plus the baked ground AO map (CampsiteGroundAO):
// the map darkens ambient light (occlusion) fully and the albedo a little, sampled with the terrain's own 0-1 UV.
// Also lit by VRC Light Volumes point lights (lanterns, street lamps; Assets/Lights), added as emission: the terrain
// include's Input is renamed so ours can carry worldPos and the world normal.
Shader "Campsite/Terrain AO"
{
    Properties
    {
        [HideInInspector] _MainTex ("BaseMap (RGB)", 2D) = "white" {}
        [HideInInspector] _Color ("Main Color", Color) = (1,1,1,1)
        [HideInInspector] _TerrainHolesTexture ("Holes Map (RGB)", 2D) = "white" {}
        _GroundAO ("Ground AO", 2D) = "white" {}
        _GroundAOAlbedo ("AO on albedo", Range(0, 1)) = 0.85
        _TrailRut ("Trail rut mask (R)", 2D) = "black" {}
        _TrailRutTint ("Rut tint", Color) = (0.68, 0.6, 0.52, 1)
        _TrailRutSmooth ("Rut smoothness", Range(0, 1)) = 0.42
    }

    SubShader
    {
        // 12-07 (Cor: "get full to at least 45"): drawn after the opaque scenery and the alpha-tested ground cover and
        // trees (was Geometry-100, first). The ground is mostly hidden under the carpets, ferns and trees, and drawn
        // first it was fully shaded (four layers, normal maps, the lantern lights) and then painted over; drawn after
        // them its hidden pixels fail the depth test before shading. The dig mask (Geometry-110) and the pit bowl (1880)
        // still come before it, so dug pits keep their hole.
        Tags { "Queue" = "AlphaTest+10" "RenderType" = "Opaque" "TerrainCompatible" = "True" }

        CGPROGRAM
        #pragma surface surf Standard vertex:Vert finalcolor:FinalColor finalgbuffer:FinalGBuffer addshadow fullforwardshadows
        #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap forwardadd
        #pragma multi_compile_fog
        #pragma target 3.0
        #include "UnityPBSLighting.cginc"

        #pragma multi_compile_local_fragment __ _ALPHATEST_ON
        #pragma multi_compile_local __ _NORMALMAP

        #define TERRAIN_STANDARD_SHADER
        #define TERRAIN_INSTANCED_PERPIXEL_NORMAL
        #define TERRAIN_SURFACE_OUTPUT SurfaceOutputStandard
        #define Input TerrainInput
        #include "TerrainSplatmapCommon.cginc"
        #undef Input
        #include "Assets/Lights/Shaders/CampsitePointLights.cginc"

        #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
            #define CAMPSITE_COPY_FOG(dst, src) dst.fogCoord = src.fogCoord
        #else
            #define CAMPSITE_COPY_FOG(dst, src)
        #endif
        struct Input
        {
            float4 tc;
            UNITY_FOG_COORDS(0)
            float3 worldPos;
            float3 worldNormal; INTERNAL_DATA
        };
        TerrainInput Base(Input IN) { TerrainInput b; UNITY_INITIALIZE_OUTPUT(TerrainInput, b); b.tc = IN.tc; CAMPSITE_COPY_FOG(b, IN); return b; }
        void Vert(inout appdata_full v, out Input data)
        {
            UNITY_INITIALIZE_OUTPUT(Input, data);
            TerrainInput b; SplatmapVert(v, b);
            data.tc = b.tc; CAMPSITE_COPY_FOG(data, b);
        }
        void FinalColor(Input IN, SurfaceOutputStandard o, inout fixed4 color) { SplatmapFinalColor(Base(IN), o, color); }
        void FinalGBuffer(Input IN, SurfaceOutputStandard o, inout half4 outGBuffer0, inout half4 outGBuffer1, inout half4 outGBuffer2, inout half4 emission) { SplatmapFinalGBuffer(Base(IN), o, outGBuffer0, outGBuffer1, outGBuffer2, emission); }

        half _Metallic0, _Metallic1, _Metallic2, _Metallic3;
        half _Smoothness0, _Smoothness1, _Smoothness2, _Smoothness3;
        // the rut mask (CampsiteTrailRut) borrows the AO map's sampler: this shader is at the 16-sampler limit
        UNITY_DECLARE_TEX2D(_GroundAO);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_TrailRut);
        half _GroundAOAlbedo, _TrailRutSmooth;
        half4 _TrailRutTint;

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            half4 splat_control;
            half weight;
            fixed4 mixedDiffuse;
            half4 defaultSmoothness = half4(_Smoothness0, _Smoothness1, _Smoothness2, _Smoothness3);
            SplatmapMix(Base(IN), defaultSmoothness, splat_control, weight, mixedDiffuse, o.Normal);
            half ao = UNITY_SAMPLE_TEX2D(_GroundAO, IN.tc.xy).r;
            // worn rut down the trail: packed darker dirt, flatter and a little wet (Cor 12-02 #20)
            half rut = UNITY_SAMPLE_TEX2D_SAMPLER(_TrailRut, _GroundAO, IN.tc.xy).r;
            mixedDiffuse.rgb *= lerp(half3(1, 1, 1), _TrailRutTint.rgb, rut);
            mixedDiffuse.a = lerp(mixedDiffuse.a, max(mixedDiffuse.a, _TrailRutSmooth), rut);
            o.Normal = normalize(lerp(o.Normal, half3(0, 0, 1), rut * 0.6));
            o.Albedo = mixedDiffuse.rgb * lerp(1, ao, _GroundAOAlbedo);
            o.Alpha = weight;
            o.Smoothness = mixedDiffuse.a * lerp(0.6, 1, ao);
            o.Metallic = dot(splat_control, half4(_Metallic0, _Metallic1, _Metallic2, _Metallic3));
            o.Occlusion = ao;
            o.Emission = CampsitePointLights(IN.worldPos, normalize(WorldNormalVector(IN, o.Normal)), o.Albedo, o.Smoothness, ao) * weight;
        }
        ENDCG

        UsePass "Hidden/Nature/Terrain/Utilities/PICKING"
        UsePass "Hidden/Nature/Terrain/Utilities/SELECTION"
    }

    Dependency "AddPassShader"    = "Hidden/TerrainEngine/Splatmap/Standard-AddPass"
    Dependency "BaseMapShader"    = "Hidden/TerrainEngine/Splatmap/Standard-Base"
    Dependency "BaseMapGenShader" = "Hidden/TerrainEngine/Splatmap/Standard-BaseGen"

    Fallback "Nature/Terrain/Diffuse"
}
