// Editor only: paints a food's colour atlas. Every vertex carries its place in the food (home space, 1 unit = 10 cm), so
// a cut face gets the colour the solid food has right there. RGB = colour (sRGB numbers), A = height for the normal map.
Shader "Hidden/CookLabBake"
{
    Properties { _Photo ("Photo", 2D) = "gray" {} _MainTex ("Scan", 2D) = "gray" {} }
    SubShader
    {
        Cull Off ZTest Always ZWrite Off
        Pass // 0: paint
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.0
            #include "UnityCG.cginc"
            sampler2D _Photo; float4 _Tint; int _Kind;
            struct A { float4 vertex : POSITION; float4 uv : TEXCOORD0; float3 home : TEXCOORD1; };
            struct V { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; float3 p : TEXCOORD1; };
            V vert(A i) { V o; o.pos = float4(i.uv.x * 2 - 1, (i.uv.y * 2 - 1) * _ProjectionParams.x, 0.5, 1); o.uv = i.uv; o.p = i.home; return o; }
            float h3(float3 p) { p = frac(p * .3183099 + .1); p *= 17.; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
            float noise(float3 x) { float3 i = floor(x), f = frac(x); f = f * f * (3. - 2. * f); return lerp(lerp(lerp(h3(i), h3(i + float3(1,0,0)), f.x), lerp(h3(i + float3(0,1,0)), h3(i + float3(1,1,0)), f.x), f.y), lerp(lerp(h3(i + float3(0,0,1)), h3(i + float3(1,0,1)), f.x), lerp(h3(i + float3(0,1,1)), h3(i + float3(1,1,1)), f.x), f.y), f.z); }
            float fbm(float3 p) { return .5 * noise(p) + .3 * noise(p * 2.1 + 3.) + .2 * noise(p * 4.3 + 7.); }
            float2 fold(float2 q) { return abs(frac(q * .5) * 2. - 1.); }
            // the photo laid over the solid; w picks the plane that faces us
            float3 photo3(float3 q, float3 w) { return LinearToGammaSpace(tex2Dgrad(_Photo, fold(q.zy), 0, 0).rgb * w.x + tex2Dgrad(_Photo, fold(q.xz), 0, 0).rgb * w.y + tex2Dgrad(_Photo, fold(q.xy), 0, 0).rgb * w.z); }

            float3 spudIn(float3 p) { float r = length(p.yz / float2(.24, .29)) + .06 * (fbm(p * 7.) - .5); float3 c = lerp(float3(.92, .86, .67), float3(.95, .91, .77), fbm(p * 9.)); c = lerp(c, float3(.86, .77, .48), smoothstep(.055, .0, abs(r - .8)) * .5); c -= .05 * smoothstep(.55, .9, noise(p * 60.)); return c * (.96 + .06 * noise(p * 120.)); }
            float3 tomatoIn(float3 p)
            {
                float a = atan2(p.z, p.y) + .25 * (noise(float3(p.yz * 6., 3.)) - .5), r = length(p.yz) * (1. + .1 * (noise(float3(p.yz * 5., 9.)) - .5));
                float d = abs(frac(a / 6.2832 * 6. + .2) - .5) * 2.; float m = smoothstep(.86, .66, d + .1 / max(r, .05) * .22) * smoothstep(.1, .13, r) * smoothstep(.275, .247, r) * smoothstep(.235, .19, abs(p.x));
                float3 wall = lerp(float3(.8, .47, .36), float3(.7, .27, .18), smoothstep(.1, .33, r)); wall = lerp(wall, float3(.95, .62, .45), smoothstep(.1, .02, r) * .8); wall *= .9 + .2 * fbm(float3(a * 7., r * 22., 1.));
                float3 gel = lerp(float3(.6, .25, .11), float3(.7, .42, .18), noise(float3(p.yz * 16., p.x * 9.))); float3 c = lerp(wall, gel, m);
                float s = 1.; float3 q = p * 24., i = floor(q);
                for (int x = -1; x < 2; x++) for (int y = -1; y < 2; y++) for (int z = -1; z < 2; z++) { float3 g = i + float3(x, y, z); float h = h3(g + 4.), k = h3(g + 8.); float3 o = g + .25 + .5 * float3(h, k, h3(g + 2.)) - q; float t = k * 6.28; o.yz = float2(o.y * cos(t) - o.z * sin(t), o.y * sin(t) + o.z * cos(t)); s = min(s, length(o * float3(.9, 1., 1.7)) + step(.42, h) * 2.); }
                return lerp(c, lerp(float3(.78, .5, .2), float3(.94, .8, .5), smoothstep(.45, .2, s)), smoothstep(.5, .4, s) * smoothstep(.5, .9, m));
            }
            float3 tomatoOut(float3 p) { float3 c = lerp(float3(.56, .13, .085), float3(.68, .26, .13), smoothstep(.25, .8, fbm(p * 3.))) * (.94 + .1 * noise(p * 90.)); return c + float3(.12, .09, .02) * smoothstep(.12, .34, p.x) * smoothstep(.2, .05, length(p.yz)); }
            float3 cobOut(float3 p)
            {
                float x = p.x, a = atan2(p.z, p.y) / 6.2832 + .5, row = floor(a * 12.);
                float ka = abs(sin(a * 12. * 3.14159)), kx = abs(sin((x / 1.3 + .5) * 17. * 3.14159 + .5 * 3.14159 * fmod(row, 2.)));
                float d = pow(ka, .5) * pow(kx, .45), k = h3(float3(row, floor((x / 1.3 + .5) * 17. + .5 * fmod(row, 2.)), 2.));
                float3 c = lerp(float3(.93, .66, .1), float3(.98, .82, .32), k); return lerp(float3(.7, .43, .08), c, smoothstep(.1, .62, d)) * (.95 + .08 * noise(p * 40.));
            }
            float3 cobIn(float3 p)
            {
                float r = length(p.yz), a = atan2(p.z, p.y); float3 pith = lerp(float3(.93, .89, .76), float3(.86, .78, .57), fbm(p * 30.)); float3 ring = lerp(float3(.8, .68, .42), float3(.93, .84, .58), noise(float3(a * 9., r * 50., 1.)));
                float g = abs(frac(a / 6.2832 * 12.) - .5) * 2.; float3 ker = lerp(float3(.97, .78, .24), float3(.98, .92, .7), smoothstep(.2, .135, r)); ker = lerp(ker, float3(.75, .5, .12), smoothstep(.78, 1., g)); return lerp(lerp(pith, ring, smoothstep(.07, .1, r)), ker, smoothstep(.125, .14, r));
            }
            float3 cobBare(float3 p, float2 uv) { float2 q = float2((uv.x - .54) / .44 * 14., uv.y * 5.); q.x += .5 * fmod(floor(abs(q.y)), 2.); float s = length(frac(q) - .5); return lerp(float3(.6, .43, .22), float3(.88, .78, .54), smoothstep(.14, .44, s + .15 * (noise(float3(uv * 60., 1.)) - .5))); }
            // long bundles of muscle along the breast, each made of finer threads
            float fibre(float3 p) { float3 d = p + .06 * float3(0, noise(p * 3.), noise(p * 3. + 7.)); float b = noise(float3(d.x * 7., d.yz * 62. + 2.6 * noise(d * 13.))), t = noise(float3(d.x * 24., d.yz * 150. + 3. * noise(d * 21.))); return smoothstep(.1, .9, b * .42 + t * .4 + .2 * noise(p * 26.)); }
            float3 fowl(float3 p, float3 w)
            {
                float3 m = photo3(p * float3(1.1, 2.1, 2.1) + .05 * fbm(p * 4.), w); float l = dot(m, float3(.3, .6, .1)) - .52, f = fibre(p); float3 c = lerp(float3(.89, .69, .61), float3(.94, .79, .71), saturate(.42 + .17 * f + l * .5 + .35 * (fbm(p * 7.) - .5)));
                return c * lerp(float3(.985, .97, .96), float3(1, 1, 1), smoothstep(.05, .3, f)) * (.93 + .12 * fbm(p * 5.));
            }
            // meat out of a mincer: patches of short strands, each patch lying its own way; 1 on a strand, 0 between two
            float strand(float3 p)
            {
                float3 q = p * 6.5 + .8 * float3(noise(p * 5.), noise(p * 5. + 9.), noise(p * 5. + 17.)), i = floor(q); float best = 9., id = 0.;
                for (int x = -1; x < 2; x++) for (int y = -1; y < 2; y++) for (int z = -1; z < 2; z++) { float3 g = i + float3(x, y, z), o = g + float3(h3(g + .5), h3(g + 7.5), h3(g + 13.5)) - q; float d = dot(o, o); if (d < best) { best = d; id = h3(g + 3.5); } }
                float a = id * 6.2832, b = frac(id * 7.7) * 3.1416; float3 dir = float3(cos(a) * sin(b), cos(b), sin(a) * sin(b)); float w = dot(p, dir) * 34. + 1.2 * noise(p * 9. + id * 20.); return smoothstep(.05, .75, abs(sin(w * 3.1416 * .5)));
            }
            float3 minced(float3 p, float3 w)
            {
                float3 m = photo3(p * 2.6 + .13 * fbm(p * 9.), w); float l = dot(m, float3(.3, .6, .1)); float s = noise(p * float3(17., 26., 17.));
                float t = strand(p); float fat = smoothstep(.62, .8, l * .75 + .5 * (noise(p * float3(19., 23., 21.) + 5.) - .25)); float3 c = lerp(float3(.56, .19, .17), float3(.75, .36, .31), saturate(l + .5 * (s - .5))); return lerp(c, float3(.9, .74, .68), fat * .7) * lerp(float3(.72, .6, .6), float3(1.05, 1.05, 1.05), t);
            }
            float3 headIn(float3 p)
            {
                float2 q = p.yz * .62 + float2(.04, 0.); float w = fbm(float3(q * 3.2, 2.)), r = length(q * float2(1.05, .95)) + .22 * (w - .5) + .05 * noise(float3(q * 9., 5.));
                float l = frac(r * 13.), e = smoothstep(.16, .0, min(l, 1. - l)); float3 leaf = lerp(float3(.95, .95, .8), float3(.8, .88, .52), smoothstep(.3, .72, r)); float3 c = lerp(leaf, float3(.62, .72, .3) * (.8 + .4 * w), e * (.35 + .5 * smoothstep(.1, .6, r)));
                float g = noise(float3(q * 5., floor(r * 13.) * 3.)); c = lerp(c, float3(.42, .47, .2), smoothstep(.66, .8, g) * e * .9); return lerp(c, float3(.95, .94, .82), smoothstep(.16, .07, length(q * float2(.6, 1.4) + float2(.1, 0.))) * .8);
            }
            float3 _Half;
            float3 shroomIn(float3 p)
            {   // pale flesh; the gills hang as a dark comb under the cap, round the stem
                float3 q = p / max(_Half, 1e-4); float r = length(q.xz), a = atan2(q.z, q.x), low = .02 - .22 * smoothstep(.55, 1., r) + .05 * noise(p * 12.), high = .34 - .42 * smoothstep(.45, .97, r);
                float3 c = lerp(float3(.96, .92, .84), float3(.88, .8, .69), fbm(p * 9.)) * (.95 + .08 * noise(p * 34.)); c = lerp(c, float3(.86, .76, .63), smoothstep(.16, .0, abs(r - .36)) * step(q.y, .1) * .5);
                float g = smoothstep(.4, .47, r) * smoothstep(high + .04, high - .02, q.y) * smoothstep(low - .3, low - .2, q.y), comb = smoothstep(.2, .8, abs(sin((q.x + q.z * .3) * 46. + 1.5 * noise(p * 20.))));
                return lerp(c, lerp(float3(.42, .27, .19), float3(.68, .51, .39), comb), g);
            }
            float3 crumb(float3 p)
            {
                float big = noise(p * 11.), mid = noise(p * 24. + 5.), fine = noise(p * 60.); float hole = saturate(smoothstep(.76, .86, noise(p * 17.)) * .9 + smoothstep(.72, .84, mid * .6 + .4 * noise(p * 47.)) + smoothstep(.7, .9, fine) * .35);
                float3 c = lerp(float3(.88, .8, .64), float3(.93, .87, .74), fbm(p * 5.)); c *= .93 + .12 * fine; return lerp(c, float3(.7, .57, .4), hole * .6);
            }
            float3 fishIn(float3 p, float3 q)   // q: -1..1 across the fish
            {
                float r = length(q.yz); float3 c = lerp(float3(.86, .66, .56), float3(.93, .8, .7), fbm(p * float3(8., 26., 26.))); c *= .92 + .12 * abs(sin(r * 14. + 2. * noise(p * 12.)));
                c = lerp(c, float3(.5, .2, .16), smoothstep(.55, .75, abs(q.z)) * smoothstep(.35, .1, abs(q.y)) * .7); c = lerp(c, float3(.95, .92, .86), smoothstep(.12, .07, length(q.yz - float2(.1, 0)))); return lerp(c, float3(.45, .35, .3), smoothstep(.3, .1, length((q.yz - float2(-.5, 0)) * float2(1.4, 1))) * .6);
            }
            float _Bare;
            float3 colour(float3 p, float2 uv, float mode, float3 w)
            {
                // mode 0 skin, 1 cut face, 2 loose bits (uv inside their chart)
                float3 q = p / max(_Half, 1e-4);
                if (_Kind == 1) return spudIn(p);
                if (_Kind == 2) return mode < .5 ? tomatoOut(p) : mode < 1.5 ? tomatoIn(p) : lerp(float3(.2, .34, .09), float3(.36, .5, .17), fbm(p * 14.));
                if (_Kind == 3) return shroomIn(p);
                if (_Kind == 4) return mode < .5 ? (_Bare > .5 ? lerp(cobBare(p, float2(.54 + .44 * uv.x * 12. / 14. * 1.5, p.x * 3.4 + 9.)), float3(.86, .76, .54), .35) : cobOut(p)) : mode < 1.5 ? cobIn(p) : uv.x < .5 ? lerp(float3(.98, .92, .72), lerp(float3(.93, .66, .1), float3(.99, .82, .3), noise(float3(uv * 6., 1.))), smoothstep(.1, .42, uv.y)) : cobBare(p, uv);
                if (_Kind == 5) return mode < 1.5 ? headIn(p) : lerp(float3(.93, .95, .78), lerp(float3(.5, .6, .27), float3(.7, .77, .45), fbm(float3(uv * float2(5., 14.), 3.))), smoothstep(.12, .8, uv.y + .35 * (fbm(float3(uv * 5., 1.)) - .5))) * (1. - .16 * smoothstep(.06, .0, abs(frac(uv.y * 5. + uv.x * 2. + .3 * noise(float3(uv * 6., 2.))) - .5)));
                if (_Kind == 6) return fowl(p, w);
                if (_Kind == 7) return minced(p, w);
                if (_Kind == 8) return mode < .5 ? lerp(float3(.8, .55, .28), float3(.6, .34, .13), smoothstep(.2, .8, fbm(p * 6.))) * (.9 + .2 * noise(p * 50.)) : crumb(p);
                if (_Kind == 9) return fishIn(p, q);
                if (_Kind == 14) return uv.x < .5 ? lerp(float3(.62, .27, .1), float3(.8, .43, .2), fbm(float3(uv * float2(9., 5.), 2.))) : lerp(float3(.5, .13, .035), float3(.6, .2, .06), fbm(float3(uv * 7., 4.)));   // baked beans, their sauce
                if (_Kind == 10) return lerp(float3(.93, .89, .78), float3(.985, .965, .9), uv.y) * (.96 + .05 * noise(float3(uv * 20., 1.)));                          // rice
                if (_Kind == 11) return lerp(float3(.88, .74, .47), float3(.95, .86, .63), smoothstep(.1, .9, noise(float3(uv * float2(30., 5.), 1.)))) * (.94 + .08 * noise(float3(uv * 80., 3.))); // noodles
                if (_Kind == 12) return mode < .5 ? lerp(float3(.8, .58, .42), float3(.86, .66, .5), fbm(p * 5.)) - .14 * smoothstep(.76, .88, noise(p * 44.))
                                     : uv.x < .5 ? lerp(float3(.91, .88, .8), float3(.95, .93, .87), fbm(float3(uv * 7., 1.))) : uv.x > .75 ? lerp(lerp(float3(.95, .82, .44), float3(.98, .91, .66), fbm(float3(uv * 9., 6.))), float3(.97, .95, .87), smoothstep(.62, .76, fbm(float3(uv * float2(16., 6.), 2.)))) : lerp(float3(.92, .62, .15), float3(.95, .76, .32), fbm(float3(uv * 6., 4.)));             // egg
                if (_Kind == 13) return lerp(float3(.93, .9, .86), float3(.985, .975, .96), fbm(p * 8.)) * (.97 + .04 * noise(p * 50.));                                // marshmallow
                return float3(1, 0, 1);
            }
            float4 frag(V i) : SV_Target
            {
                float3 n = normalize(cross(ddx(i.p), ddy(i.p)) + 1e-12); float3 w = pow(abs(n), 6.); w /= w.x + w.y + w.z + 1e-6;
                float3 c = colour(i.p, i.uv.zw, _Tint.a, w) * _Tint.rgb; float l = dot(c, float3(.3, .6, .1));
                float h = l * .6 + .4 * fbm(i.p * 15.); if (_Kind == 6) h = .34 + .26 * fibre(i.p) + .16 * noise(i.p * 17.); if (_Kind == 7) h = .6 * strand(i.p) + .3 * l; if (_Kind == 2) h = .5 + .16 * fbm(i.p * 9.) + .1 * noise(i.p * 40.); if (_Kind == 12) h = _Tint.a > 1.5 && i.uv.z > .75 ? .3 + .5 * fbm(float3(i.uv.zw * float2(60., 12.), 2.)) + .2 * noise(float3(i.uv.zw * float2(200., 40.), 5.)) : .5 + .1 * fbm(i.p * 6.); h = max(h, .01); return float4(saturate(c), saturate(h));
            }
            ENDCG
        }
        Pass // 1: copy a scan's own photo into its part of the atlas
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex; float4 _Tint; float _IsNormal;
            float4 frag(v2f_img i) : SV_Target
            {
                float4 c = tex2D(_MainTex, i.uv);
                if (_IsNormal > .5) { float3 n = UnpackNormal(c); return float4(n * .5 + .5, 1); }
                c.rgb = LinearToGammaSpace(c.rgb) * _Tint.rgb; return float4(c.rgb, dot(c.rgb, float3(.3, .6, .1)));
            }
            ENDCG
        }
    }
}
