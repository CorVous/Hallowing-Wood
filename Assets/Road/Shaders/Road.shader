// Wet park-road asphalt with its paint drawn in the shader (no decal meshes). Road meshes from
// CampsiteRoadBuild carry uv = (metres across from the centre line, metres along) and vertex colour
// r = paint mode / 4 (0 none, 1 double yellow centre, 2 + white edge lines, 3 = solid white decal),
// g = half width / 8, b = road id / 8, a = 0 where a junction patch carries the pavement on past this edge (no dirt
// edge, no white edge line there). The asphalt is sampled in world space (x, z) so strips, junction patches and the
// turnaround (id 7, uv.x = half width - metres to the edge) join without a seam; meshes carry world +X tangents.
// Road 1 (the campground road) also gets a crosswalk where it crosses
// the trail (_CrossAlong) and a stop bar across the outbound lane at the park road (_StopAlong).
// Lit by VRC Light Volumes point lights too (street lamps, lanterns; Assets/Lights), added as emission.
Shader "Campsite/Road"
{
    Properties
    {
        _MainTex ("Asphalt albedo", 2D) = "white" {}
        _BumpMap ("Asphalt normal", 2D) = "bump" {}
        _Tile ("Metres per texture tile", Float) = 3.5
        _Tint ("Tint", Color) = (0.78, 0.78, 0.8, 1)
        _Smooth ("Smoothness (wet)", Range(0,1)) = 0.5
        _Dirt ("Edge dirt", Color) = (0.26, 0.21, 0.16, 1)
        _Yellow ("Yellow paint", Color) = (0.78, 0.6, 0.12, 1)
        _White ("White paint", Color) = (0.82, 0.82, 0.8, 1)
        _CrossAlong ("Crosswalk centre (m along road 1)", Float) = -100
        _StopAlong ("Stop bar (m along road 1)", Float) = -100
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows vertex:vert
        #pragma target 3.0
        sampler2D _MainTex, _BumpMap;
        float _Tile, _Smooth, _CrossAlong, _StopAlong;
        fixed4 _Tint, _Dirt, _Yellow, _White;
        #include "Assets/Lights/Shaders/CampsitePointLights.cginc"
        struct Input { float2 road; float4 color : COLOR; float3 worldPos; float3 worldNormal; INTERNAL_DATA };
        void vert(inout appdata_full v, out Input o) { UNITY_INITIALIZE_OUTPUT(Input, o); o.road = v.texcoord.xy; }

        // 1 between a and b, anti-aliased by the screen-space footprint
        float Band(float x, float a, float b)
        {
            float w = max(fwidth(x), 1e-4);
            return saturate((x - a) / w + 0.5) * saturate((b - x) / w + 0.5);
        }
        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float lat = IN.road.x, along = IN.road.y;
            float2 uv = IN.worldPos.xz / _Tile;
            fixed4 c = tex2D(_MainTex, uv) * _Tint;
            float3 n = UnpackNormal(tex2D(_BumpMap, uv));
            float hw = IN.color.g * 8, a = abs(lat);
            int mode = (int)round(IN.color.r * 4);
            // big soft patches (repairs, wear) so long stretches do not tile visibly
            float patch = tex2D(_MainTex, IN.worldPos.xz * 0.013).r;
            c.rgb *= lerp(0.85, 1.12, saturate(patch * 1.6));
            // crumbling edge: gravel and dirt washed over the last half metre
            float ragged = tex2D(_MainTex, float2(along * 0.37, 0.5 + sign(lat) * 0.25)).r;
            float edge = saturate((a - (hw - 0.55 - ragged * 0.35)) / 0.35) * IN.color.a;
            if (round(IN.color.b * 8) == 4 && lat < 0) edge = 0;   // the registration lane joins the road on its left
            // paint: worn by the asphalt grain
            float wear = saturate(c.g * 2.2 + 0.25);
            float yellow = (mode == 1 || mode == 2) ? Band(a, 0.06, 0.16) : 0;
            float white = (mode == 2) ? Band(a, hw - 0.5, hw - 0.35) * IN.color.a : 0;
            if (mode == 3) white = 1;
            if (round(IN.color.b * 8) == 1)
            {
                white = max(white, Band(frac((lat + hw) / 1.2), 0.25, 0.75) * Band(a, 0, hw - 0.4) * Band(along, _CrossAlong - 1.8, _CrossAlong + 1.8));
                white = max(white, Band(-lat, 0.2, hw - 0.4) * Band(along, _StopAlong, _StopAlong + 0.45));
            }
            float3 col = lerp(c.rgb, _Dirt.rgb * (0.8 + c.r), edge * 0.85);
            col = lerp(col, _Yellow.rgb, yellow * wear * (1 - edge));
            col = lerp(col, _White.rgb, white * wear * (1 - edge));
            o.Albedo = col;
            o.Normal = normalize(lerp(n, float3(0, 0, 1), (yellow + white) * 0.6));
            // standing water reads as smoother in the low spots of the grain
            o.Smoothness = lerp(_Smooth * (0.75 + 0.5 * (1 - c.r)), 0.2, edge);
            o.Metallic = 0;
            o.Emission = CampsitePointLights(IN.worldPos, normalize(WorldNormalVector(IN, o.Normal)), o.Albedo, o.Smoothness, 1);
        }
        ENDCG
    }
    FallBack "Standard"
}
