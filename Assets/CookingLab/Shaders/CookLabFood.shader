// Cooking Lab food. One mesh holds every piece a food can be cut into (its cells); the pose of each cell comes from a
// per-renderer array, so a cut potato or a whole pile of dice is one draw call. The script sets the poses once and the
// vertex stage glides, hops and tosses the pieces by itself: a resting or moving pile costs no script time per frame.
//   uv1 = the cell's centre in the food, w = cell index     uv2.x = which cut planes the vertex lies on (+x 1, -x 2, +y 4,
//   -y 8, +z 16, -z 32) and 64 when it also lies on the skin     colour: r cut face, g sheet, b shade of the bit
Shader "CookingLab/Food"
{
    Properties
    {
        _MainTex ("Colour", 2D) = "white" {}
        [Normal] _BumpMap ("Normal", 2D) = "bump" {}
        _BumpScale ("Normal strength", Range(0, 2)) = 1
        _Mottle ("Browning noise", 3D) = "gray" {}
        _Smooth ("Smoothness skin", Range(0, 1)) = .3
        _SmoothCut ("Smoothness cut face", Range(0, 1)) = .5
        _CookSkin ("Cooked tint, skin", Color) = (.95, .86, .7, 1)
        _CookCut ("Cooked tint, inside", Color) = (1, .95, .78, 1)
        _RampA ("Cooked meat, dark", Color) = (.4, .25, .15, 0)
        _RampB ("Cooked meat, light", Color) = (.9, .8, .65, 1)
        _RampR ("Raw meat, dark to light", Vector) = (.12, .55, 0, 0)
        _Brown ("How readily it browns", Range(0, 2)) = 1
        _Clear ("Raw egg white look", Range(0, 1)) = 0
        _Glow ("Light soaking through", Range(0, .4)) = .08
        _Round ("Rounding of cut edges (m)", Float) = .0011
        _Soft ("Roundness of dice", Range(0, 1)) = .8
        _Slump ("Slumps as it cooks", Range(0, .6)) = 0
        _SmoothDone ("Smoothness once cooked (-1: no change)", Float) = -1
        _Sear ("Browning on edges and pan sides, amount", Color) = (.72, .47, .25, 0)
        [PerRendererData] _Cook ("Cook", Float) = 0
        [PerRendererData] _Coat ("Sauce colour, amount", Vector) = (0, 0, 0, 0)
        [PerRendererData] _Juice ("Juice colour, amount", Vector) = (0, 0, 0, 0)
        [PerRendererData] _Posed ("Uses poses", Float) = 0
        [PerRendererData] _Move ("Start, seconds, hop", Vector) = (0, 1, 0, 0)
        [PerRendererData] _Toss ("Start, up speed, spin", Vector) = (-100, 0, 0, 0)
        [PerRendererData] _Push ("Spoon, radius", Vector) = (0, -100, 0, .03)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow vertex:vert nolightmap nodynlightmap noambient
        #pragma target 4.0
        #pragma multi_compile_instancing
        #include "Assets/Campsite/Shaders/CampsiteLV.cginc"
        #define CELLS 64
        sampler2D _MainTex, _BumpMap; sampler3D _Mottle;
        half _BumpScale, _Smooth, _SmoothCut, _Brown, _Clear, _Glow, _SmoothDone; half4 _Sear, _RampR; float _Round, _Soft, _Slump;
        half4 _CookSkin, _CookCut, _RampA, _RampB;
        half _Cook; float4 _Coat, _Juice, _Move, _Toss, _Push; float _Posed;
        float4 _PA[CELLS], _RA[CELLS], _PB[CELLS], _RB[CELLS], _CD[CELLS];   // place + size, turn, from A to B; _CD: open faces, delay, cook added, shade

        struct appdata
        {
            float4 vertex : POSITION; float3 normal : NORMAL; float4 tangent : TANGENT; fixed4 color : COLOR;
            float4 texcoord : TEXCOORD0; float4 texcoord1 : TEXCOORD1; float4 texcoord2 : TEXCOORD2;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Input { float2 uv_MainTex; float3 home; float4 k; float sear; float3 worldPos; float3 worldNormal; INTERNAL_DATA };   // k: cut face, shade under other food, cook added, bit tint

        float3 turn(float4 q, float3 v) { return v + 2 * cross(q.xyz, cross(q.xyz, v) + q.w * v); }
        float hash(float n) { return frac(sin(n * 12.9898) * 43758.5453); }

        void vert(inout appdata v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.home = v.vertex.xyz * 10; o.k = float4(v.color.r, 0, 0, v.color.b);
            #ifndef SHADER_TARGET_SURFACE_ANALYSIS
            if (_Posed > .5)
            {
                uint c = (uint)(v.texcoord1.w + .5); float4 cd = _CD[c]; float3 mid = v.texcoord1.xyz;
                // a cut edge is never razor sharp: pull it in a little where the plane it lies on has been cut
                uint m = (uint)(v.texcoord2.x + .5), a = m & (uint)(cd.x + .5);
                float3 s = float3((a & 1) ? 1 : (a & 2) ? -1 : 0, (a & 4) ? 1 : (a & 8) ? -1 : 0, (a & 16) ? 1 : (a & 32) ? -1 : 0);
                float n = dot(abs(s), 1); float3 rel = v.vertex.xyz - mid, ex = v.texcoord2.yzw; bool dice = ((uint)(cd.x + .5) & 48) != 0 && ex.x > 0;
                if (dice)
                {   // no two dice alike: each is sheared, stretched and rounded its own way, as cut by hand
                    float3 g = float3(hash(c + 3.1), hash(c + 5.7), hash(c + 7.3)) - .5, k = float3(hash(c + 11.9), hash(c + 13.3), hash(c + 17.7)), f3 = rel / ex, u3 = min(abs(f3), 1), s2 = u3 * u3;
                    float big = max(u3.x, max(u3.y, u3.z)), low3 = min(u3.x, min(u3.y, u3.z)), mid3 = u3.x + u3.y + u3.z - big - low3, l4 = sqrt(sqrt(dot(s2, s2)));
                    float3 soft = rel * lerp(1, big / max(l4, .01), _Soft); v.normal = normalize(lerp(v.normal, normalize(sign(f3) * s2 * u3 / ex + 1e-5), _Soft * .8 * smoothstep(.35, .8, mid3)));
                    o.sear = saturate(.75 * smoothstep(.55, 1, mid3) + .85 * smoothstep(.25, .8, dot(f3, normalize(g + .001))));
                    rel = soft * (.84 + .24 * k); rel.x += rel.y * g.x * .55 + rel.z * g.y * .6; rel.z += rel.y * g.z * .55; v.vertex.xyz = mid + rel;
                }
                else if (n > 1.5 || ((m & 64) && n > .5)) { v.vertex.xyz -= s * _Round; v.normal = normalize(v.normal + s * .8); }
                float t = saturate((_Time.y - _Move.x - cd.y) / max(_Move.y, .001)); float e = t * t * (3 - 2 * t);
                float4 pa = _PA[c], pb = _PB[c], ra = _RA[c], rb = _RB[c]; if (dot(ra, rb) < 0) ra = -ra;
                float4 q = normalize(lerp(ra, rb, e)); float3 p = lerp(pa.xyz, pb.xyz, e); float size = lerp(pa.w, pb.w, saturate(e * 1.4));
                p.y += _Move.z * 4 * t * (1 - t);
                // a flick of the pan: up, over, and back where it was
                float h1 = hash(c + 1.7), h2 = hash(c + 9.1), tt = _Time.y - _Toss.x - h1 * .05, vy = _Toss.y * (.65 + .5 * h2), T = vy * .204;
                if (tt > 0 && tt < T)
                {
                    p.y += vy * tt - 4.905 * tt * tt; float u = tt / T; float2 sp = float2(h1 - .5, h2 - .5) * .09 * _Toss.y * .4; p.xz += sp * sin(u * 3.14159);
                    float an = 3.14159 * _Toss.z * u * (h1 > .5 ? 1 : -1) * 2; float3 ax = normalize(float3(h1 - .5, .15, h2 - .5)); q = float4(ax * sin(an * .5) * 1, cos(an * .5)) ; q = normalize(float4(q.w * rb.xyz + rb.w * q.xyz + cross(q.xyz, rb.xyz), q.w * rb.w - dot(q.xyz, rb.xyz)));
                }
                // the spoon shoves food aside and a little up
                float3 away = p - _Push.xyz; float d = length(away.xz), r = _Push.w; float f = saturate(1 - d / r) * saturate(1.6 - abs(away.y) / r);
                p.xz += (away.xz / max(d, .002)) * f * r * .75; p.y += f * r * .22;
                float4 qt = normalize(float4(away.z, 0, -away.x, 0) * f * 9 + float4(0, 0, 0, 1)); q = normalize(float4(qt.w * q.xyz + q.w * qt.xyz + cross(qt.xyz, q.xyz), qt.w * q.w - dot(qt.xyz, q.xyz)));
                rel = turn(q, (v.vertex.xyz - mid) * size);
                float sl = _Slump * smoothstep(.3, 1.1, _Cook) * (ex.x > 0); p.y -= sl * size * (abs(turn(q, float3(ex.x, 0, 0)).y) + abs(turn(q, float3(0, ex.y, 0)).y) + abs(turn(q, float3(0, 0, ex.z)).y)) * .9; rel *= float3(1 + sl * .3, 1 - sl, 1 + sl * .3);
                v.vertex.xyz = rel + p; v.normal = turn(q, v.normal); v.tangent.xyz = turn(q, v.tangent.xyz);
                o.k.y = cd.w; o.k.z = cd.z;
            }
            #endif
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 tex = tex2D(_MainTex, IN.uv_MainTex); half cut = step(.5, IN.k.x);
            half3 raw = tex.rgb * (.86 + .28 * IN.k.w); half4 m = tex3D(_Mottle, IN.home * .55), m2 = tex3D(_Mottle, IN.home * 2.3 + .37);
            half cook = max(0, _Cook + IN.k.z), lum = dot(raw, half3(.3, .6, .1));
            half done = smoothstep(0, 1, saturate(cook * 1.25 - .25 * m.r));
            half3 ck = raw * lerp(_CookSkin.rgb, _CookCut.rgb, cut); ck = lerp(ck, lerp(_RampA.rgb, _RampB.rgb, smoothstep(_RampR.x, _RampR.y, lum + .1 * (m2.g - .5))), _RampB.a * step(.001, _RampA.a));
            half3 col = lerp(raw, ck, done);
            // the edges and the sides that lay on the pan colour first
            half se = _Sear.a * IN.sear * smoothstep(.35, .9, cook) * smoothstep(.15, .7, m.r * .6 + m2.r * .55 + IN.sear * .25); col = lerp(col, col * _Sear.rgb * (1.12 - .3 * m2.g), se); col = lerp(col, col * half3(.55, .4, .3), _Sear.a * smoothstep(.62, .95, IN.sear * .6 + m2.b * .55) * smoothstep(.75, 1.2, cook) * .7);
            // browning in patches, then a crust, then black
            half b = saturate(((cook - .95) * 1.15 * _Brown - m.r * .8 - m2.r * .35 + .36) * 1.5) * step(.9, cook + .1);
            half3 gold = col * lerp(half3(1, 1, 1), half3(.93, .62, .24), min(1, b * 1.6)), crust = half3(.15, .046, .01) * (.35 + 1.9 * lum) * (.6 + .8 * m2.g);
            col = lerp(gold, crust, smoothstep(.4, 1, b + .35 * (m2.b - .5)) * .8);
            half ch = smoothstep(0, .5, cook - 1.75 - m.g * .35); col = lerp(col, half3(.006, .005, .004), ch);
            // what it was cooked in, soaking up from below; then sauce lying on top
            half low = _Juice.a * smoothstep(.05, .8, IN.k.y + .5 * (m.b - .3)), wet = saturate(_Juice.a * (.25 + .9 * smoothstep(.3, .62, m.g * .6 + m2.a * .45)) + low * .5);
            half3 jt = _Juice.rgb / max(.25, dot(_Juice.rgb, half3(.35, .5, .15))); col *= lerp(half3(1, 1, 1), jt * .9, wet * .42);
            half cn = smoothstep(.12, .42, m.a * .7 + m2.a * .3 + _Coat.a - .62) * saturate(_Coat.a * 2); col = lerp(col, _Coat.rgb, cn * .88);
            half shade = 1 - .72 * IN.k.y;
            o.Albedo = col * lerp(half3(.82, .74, .7), half3(1, 1, 1), shade);
            o.Occlusion = shade;
            o.Normal = UnpackScaleNormal(tex2D(_BumpMap, IN.uv_MainTex), _BumpScale * (1 - .6 * cn));
            half s = lerp(_Smooth, _SmoothCut, cut); s = lerp(s, _SmoothDone < 0 ? s : _SmoothDone, done); s = lerp(s, max(s, .42), saturate(b * .8)); s = lerp(s, .74, max(cn, wet * .75)); s += _Clear * (1 - done) * .35;
            o.Smoothness = lerp(saturate(s - .12 * m2.r), .08, ch);
            // raw egg white is see-through: it takes the colour of what it lies on
            o.Albedo = lerp(o.Albedo, o.Albedo * half3(.42, .4, .3), _Clear * (1 - done) * (1 - cut));
            o.Emission = o.Albedo * _Glow * (1 - b * .7) * (1 - ch) * unity_AmbientSky.rgb * 2
                + CampsiteLVStandard(IN.worldPos, normalize(WorldNormalVector(IN, o.Normal)), o.Albedo, 0, o.Smoothness, o.Occlusion);
        }
        ENDCG
    }
    FallBack "Diffuse"
}
