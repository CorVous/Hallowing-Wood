// A line of sauce: 64 short ropes in one mesh (unit length along X), each placed, turned, stretched and coloured by arrays.
Shader "CookingLab/Sauce"
{
    Properties { _Smooth ("Smoothness", Range(0, 1)) = .86  _Thick ("Half width (m)", Float) = .0034 }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow vertex:vert nolightmap nodynlightmap noambient
        #pragma target 4.0
        #pragma multi_compile_instancing
        #include "Assets/Campsite/Shaders/CampsiteLV.cginc"
        float _Smooth, _Thick; float4 _PB[64], _RB[64], _BC[64];
        struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float4 tangent : TANGENT; float4 texcoord : TEXCOORD0; float4 texcoord1 : TEXCOORD1; float4 texcoord2 : TEXCOORD2; UNITY_VERTEX_INPUT_INSTANCE_ID };
        struct Input { float3 col; float3 worldPos; float3 worldNormal; };
        float3 turn(float4 q, float3 v) { return v + 2 * cross(q.xyz, cross(q.xyz, v) + q.w * v); }
        void vert(inout appdata v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            #ifndef SHADER_TARGET_SURFACE_ANALYSIS
            uint c = (uint)(v.texcoord1.x + .5); float4 p = _PB[c]; float on = step(.0001, p.w), w = _Thick * (1 + .12 * sin(c * .45)) * on;
            // x of the mesh: -1..1 is the rope, the round ends reach past it
            float along = sign(v.vertex.x) * min(abs(v.vertex.x), 1), cap = v.vertex.x - along; float3 l = float3(along * p.w * .5 + cap * w, v.vertex.y * w * .62, v.vertex.z * w);
            v.vertex.xyz = turn(_RB[c], l) + p.xyz; v.normal = turn(_RB[c], v.normal); o.col = _BC[c].rgb;
            #endif
        }
        void surf(Input IN, inout SurfaceOutputStandard o) { o.Albedo = IN.col; o.Smoothness = _Smooth; o.Emission = CampsiteLVStandard(IN.worldPos, normalize(IN.worldNormal), o.Albedo, 0, _Smooth, 1); }
        ENDCG
    }
    FallBack "Diffuse"
}
