using System;
using System.Collections.Generic;
using UnityEngine;

// The shapes that have no free scan (tomato, corn, chicken, mince, egg, rice, noodles). Home space: 1 unit = 10 cm, long side X.
public static class CookLabShapes
{
    public class Part { public List<Vector3> p = new List<Vector3>(), n = new List<Vector3>(); public List<Vector2> uv = new List<Vector2>(); public List<int> t = new List<int>(); public int chart; public float cut, tint = .5f; public float sheet; }
    // chart: 0 skin, 1 the loose-bits chart
    const float TAU = Mathf.PI * 2;
    public static float H3(float x, float y, float z) { double s = Math.Sin(x * 127.1 + y * 311.7 + z * 74.7) * 43758.5453; return (float)(s - Math.Floor(s)); }
    public static float N3(float x, float y, float z)
    {
        float i = Mathf.Floor(x), j = Mathf.Floor(y), k = Mathf.Floor(z), u = x - i, v = y - j, w = z - k; u = u * u * (3 - 2 * u); v = v * v * (3 - 2 * v); w = w * w * (3 - 2 * w);
        float L(float a, float b, float t) => a + (b - a) * t;
        return L(L(L(H3(i, j, k), H3(i + 1, j, k), u), L(H3(i, j + 1, k), H3(i + 1, j + 1, k), u), v), L(L(H3(i, j, k + 1), H3(i + 1, j, k + 1), u), L(H3(i, j + 1, k + 1), H3(i + 1, j + 1, k + 1), u), v), w);
    }
    static float Pw(float a, float b) => Mathf.Pow(Mathf.Max(0, a), b);
    static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

    public static Part Grid(Func<float, float, Vector3> f, int nu, int nv, bool sheet = false)
    {
        var g = new Part();
        for (int j = 0; j <= nv; j++) for (int i = 0; i <= nu; i++) { g.p.Add(f((float)i / nu, (float)j / nv)); g.uv.Add(new Vector2((float)i / nu, (float)j / nv)); g.n.Add(Vector3.zero); }
        for (int j = 0; j < nv; j++) for (int i = 0; i < nu; i++) { int a = j * (nu + 1) + i, b = a + 1, c = a + nu + 1, d = c + 1; g.t.AddRange(new[] { a, c, b, b, c, d }); }
        float vol = 0; for (int i = 0; i < g.t.Count; i += 3) vol += Vector3.Dot(g.p[g.t[i]], Vector3.Cross(g.p[g.t[i + 1]], g.p[g.t[i + 2]]));
        if (vol < 0) for (int i = 0; i < g.t.Count; i += 3) (g.t[i + 1], g.t[i + 2]) = (g.t[i + 2], g.t[i + 1]);
        Smooth(g); return g;
    }
    // normals shared by place, so seams and poles are smooth
    public static void Smooth(Part g)
    {
        var d = new Dictionary<Vector3Int, Vector3>(); Vector3Int K(Vector3 p) => Vector3Int.RoundToInt(p * 5000);
        for (int i = 0; i < g.t.Count; i += 3) { Vector3 a = g.p[g.t[i]], b = g.p[g.t[i + 1]], c = g.p[g.t[i + 2]], n = Vector3.Cross(b - a, c - a); foreach (var q in new[] { a, b, c }) { var k = K(q); d.TryGetValue(k, out var o); d[k] = o + n; } }
        for (int i = 0; i < g.p.Count; i++) g.n[i] = d.TryGetValue(K(g.p[i]), out var n) ? n.normalized : Vector3.up;
    }
    public static Part Move(Part g, Vector3 at, Quaternion q) { for (int i = 0; i < g.p.Count; i++) { g.p[i] = q * g.p[i] + at; g.n[i] = q * g.n[i]; } return g; }
    static Vector2 Spline(Vector2[] c, float t) { float x = t * (c.Length - 1); int i = Mathf.Min(c.Length - 2, (int)x); float u = x - i; Vector2 a = c[Mathf.Max(0, i - 1)], b = c[i], d = c[i + 1], e = c[Mathf.Min(c.Length - 1, i + 2)]; return .5f * (2 * b + (d - a) * u + (2 * a - 5 * b + 4 * d - e) * u * u + (3 * b - a - 3 * d + e) * u * u * u); }

    public static Part Blob(float rx, float ry, float rz, float lump, float seed, int nu, int nv) => Grid((u, v) =>
    {
        float a = u * TAU, b = v * Mathf.PI; var d = V(-Mathf.Cos(b), Mathf.Sin(b) * Mathf.Cos(a), Mathf.Sin(b) * Mathf.Sin(a));
        float k = 1 + lump * 2.4f * (N3(d.x * 1.6f + seed, d.y * 1.6f + 5, d.z * 1.6f + 9) - .5f) + lump * .9f * (N3(d.x * 4.5f + seed, d.y * 4.5f, d.z * 4.5f + 3) - .5f);
        return V(d.x * rx * k, d.y * ry * k, d.z * rz * k);
    }, nu, nv);

    public static List<Part> Tomato()
    {
        var c = new[] { new Vector2(0, -.262f), new Vector2(.13f, -.272f), new Vector2(.27f, -.2f), new Vector2(.35f, -.04f), new Vector2(.338f, .11f), new Vector2(.235f, .225f), new Vector2(.115f, .24f), new Vector2(.04f, .2f), new Vector2(0, .19f) };
        var o = new List<Part> { Grid((u, v) => { var p = Spline(c, v); p.x = Mathf.Max(0, p.x); float a = u * TAU, k = 1 + .035f * Mathf.Cos(a * 5) * Mathf.Min(1, p.x * 3) * (p.y > 0 ? 1 : .4f) + .05f * (N3(Mathf.Cos(a) * 1.5f + 4, p.y * 4, Mathf.Sin(a) * 1.5f) - .5f); return V(p.y, p.x * Mathf.Cos(a) * k, p.x * Mathf.Sin(a) * k); }, 34, 20) };
        for (int i = 0; i < 5; i++)
        {
            float a0 = i / 5f * TAU + .3f, L = .2f + .05f * N3(i * 3, 1, 1), tw = .5f - N3(i * 2, 4, 1);
            var g = Grid((u, v) => { float w = .036f * Mathf.Sin(Mathf.PI * Mathf.Min(1, .25f + v * .75f)) * (1 - v * .55f), s = Mathf.Cos(u * TAU) * w, t = Mathf.Sin(u * TAU) * .006f, r = .015f + v * L, y = .213f + .034f * Mathf.Sin(Mathf.Min(1, v * 1.5f) * 2) + .06f * v * v * (1 + tw) + t; return V(y, Mathf.Cos(a0) * r - Mathf.Sin(a0) * s, Mathf.Sin(a0) * r + Mathf.Cos(a0) * s); }, 6, 7); g.chart = 1; o.Add(g);
        }
        var st = Grid((u, v) => { float a = u * TAU, r = v > .98f ? 0 : .02f - .006f * v; return V(.2f + v * .13f, r * Mathf.Cos(a) + v * v * .03f, r * Mathf.Sin(a)); }, 8, 5); st.chart = 1; o.Add(st);
        return o;
    }
    // an ear of corn: twelve rows of plump kernels, each row set half a kernel on from the next
    public static Part Cob() => Grid((u, v) =>
    {
        float x = (v - .5f) * 1.7f, a = u * TAU, e = Mathf.Sqrt(Mathf.Max(0, 1 - Mathf.Pow(Mathf.Abs(x) / .855f, 7))), row = Mathf.Floor(u * 11.999f);
        float k = Pw(Mathf.Abs(Mathf.Sin(a * 6)), .5f) * Pw(Mathf.Abs(Mathf.Sin((v * 1.7f / 1.3f * 17 + .5f * (row % 2)) * Mathf.PI)), .45f), r = (.185f + .034f * k) * e * (1 - .16f * v); return V(x, r * Mathf.Cos(a), r * Mathf.Sin(a));
    }, 60, 88);
    public static Part CobBare(float x0, float x1) => Grid((u, v) => { float x = Mathf.Lerp(x0, x1, v), a = u * TAU, e = v < .04f || v > .96f ? 0 : 1, r = (.128f + .008f * Mathf.Sin(a * 14) * Mathf.Sin(x * 60)) * e; return V(Mathf.Clamp(x, x0 + .004f, x1 - .004f), r * Mathf.Cos(a), r * Mathf.Sin(a)); }, 24, 10);
    // the whole cob with its kernels gone: blunt ends, slightly thinner at the tip
    public static Part BareCob() => Grid((u, v) => { v = .5f - .5f * Mathf.Cos(v * Mathf.PI); float x = (v - .5f) * 1.6f, a = u * TAU, e = Mathf.Pow(Mathf.Max(0, 1 - Mathf.Pow(Mathf.Abs(v * 2 - 1), 16)), .5f), r = (.132f - .03f * v * v + .006f * Mathf.Abs(Mathf.Sin(a * 6))) * e; return V(x, r * Mathf.Cos(a), r * Mathf.Sin(a)); }, 36, 40);
    public static Part Kernel(float s, float seed)
    {
        // a wedge: broad and dimpled on top, narrow and pale at the root
        var g = Blob(.036f * s, .06f * s, .05f * s, .12f, seed, 7, 6);
        for (int i = 0; i < g.p.Count; i++) { var p = g.p[i]; float t = Mathf.InverseLerp(-.06f * s, .06f * s, p.y), k = Mathf.Lerp(.5f, 1.12f, Mathf.Sqrt(t)); p.x *= k; p.z *= k; if (t > .8f) p.y -= (t - .8f) * .07f * s; g.p[i] = p; g.uv[i] = new Vector2(.05f + .4f * g.uv[i].x, t); }
        Smooth(g); g.chart = 1; g.tint = H3(seed, 2, 1); return g;
    }
    public static Part Breast() => Grid((u, v) =>
    {
        v = .5f - .5f * Mathf.Cos(v * Mathf.PI); float a = u * TAU, x = (v - .5f) * 1.5f, e = Pw(1 - Mathf.Pow(Mathf.Abs(v * 2 - 1), 2.6f), .5f), w = (.42f - .2f * v * v) * e, h = (.24f - .1f * v) * e, k = 1 + .22f * (N3(x * 2.6f + 2, Mathf.Cos(a) * 1.5f, Mathf.Sin(a) * 1.5f) - .5f), c = Mathf.Cos(a);
        return V(x + .05f * N3(Mathf.Sin(a) * 2, v * 2, 3), (c > 0 ? c * h * (1 + .25f * Mathf.Sin(a * 2 + 1)) : c * h * .5f) * k, (Mathf.Sin(a) * w + .1f * Mathf.Sin(v * 2.6f)) * k);
    }, 40, 32);
    public static Part Patty() { var c = new[] { new Vector2(0, -.075f), new Vector2(.4f, -.075f), new Vector2(.525f, -.055f), new Vector2(.555f, 0), new Vector2(.525f, .05f), new Vector2(.4f, .075f), new Vector2(0, .07f) }; return Grid((u, v) => { var p = Spline(c, v); float a = u * TAU, r = Mathf.Max(0, p.x), k = 1 + .1f * (N3(Mathf.Cos(a) * 3 + 5, 1, Mathf.Sin(a) * 3) - .5f) + .06f * (N3(Mathf.Cos(a) * 9, 4, Mathf.Sin(a) * 9) - .5f), b = .03f * (N3(Mathf.Cos(a) * r * 18, p.y > 0 ? 3 : 8, Mathf.Sin(a) * r * 18) - .5f); return V(r * Mathf.Cos(a) * k, p.y + (Mathf.Abs(p.y) > .06f ? b : 0), r * Mathf.Sin(a) * k); }, 48, 26); }
    public static Part MinceLump() => Blob(.62f, .3f, .42f, .26f, 3, 48, 34);
    public static Part Crumb(float r, float seed) { var g = Blob(r * 1.25f, r * .85f, r, .42f, seed, 9, 7); g.chart = 1; g.tint = H3(seed, 1, 5); return g; }
    // one bent strand out of the mincer
    public static Part Strand(float len, float r, float seed) { var g = Grid((u, v) => { float a = u * TAU, x = (v - .5f) * len, e = Mathf.Sqrt(Mathf.Max(0, 1 - Mathf.Pow(Mathf.Abs(v * 2 - 1), 5))) * r * (.85f + .3f * N3(v * 4, seed, 2)); return V(x, e * Mathf.Cos(a) + .05f * (N3(v * 1.8f, seed, 7) - .5f), e * Mathf.Sin(a) + .11f * (N3(v * 1.8f, seed, 3) - .5f)); }, 6, 6); g.chart = 1; g.tint = H3(seed, 1, 5); return g; }
    // a soft fold of scrambled egg
    public static Part Curd(float r, float seed)
    {
        // a thick soft sheet pushed into folds, not a lump
        var g = Blob(r * 1.5f, r * .42f, r * 1.1f, .2f, seed, 26, 16); float a = H3(seed, 3, 1) * 6.28f, ca = Mathf.Cos(a), sa = Mathf.Sin(a), f = 1.6f + 1.2f * H3(seed, 5, 1);
        for (int i = 0; i < g.p.Count; i++) { var p = g.p[i]; float u = (p.x * ca + p.z * sa) / r; p.y += r * (.24f * Mathf.Sin(u * f + seed) + .2f * (N3(p.x / r * 1.7f + seed, 2, p.z / r * 1.7f) - .5f) + .13f * (N3(p.x / r * 3.4f + seed, 7 + p.y / r * 3, p.z / r * 3.4f) - .5f)); p.x += r * .16f * (N3(p.z / r * 3 + seed, p.y / r * 3, 4) - .5f); p.z += r * .16f * (N3(p.x / r * 3 + seed, 9, p.y / r * 3) - .5f); g.p[i] = p; }
        Smooth(g); g.chart = 1; g.tint = H3(seed, 1, 5); return g; }
    // a ribbon of cabbage, bent the way it lay in the head
    public static Part Ribbon(float len, float wide, float bend, float seed) => Loose(Grid((u, v) =>
    {
        float c = u * TAU, e = Mathf.Min(1, Mathf.Min(v, 1 - v) * 9 + .15f), a = (v - .5f) * bend, R = len / Mathf.Max(.2f, bend); float wv = .03f * (N3(v * 5, seed, 1) - .5f);
        return V(Mathf.Sin(a) * R + .02f * (N3(v * 4, seed, 9) - .5f), Mathf.Cos(a) * R - R * Mathf.Cos(bend * .25f) + Mathf.Sin(c) * .004f + wv, Mathf.Cos(c) * wide * e + .09f * (N3(v * 3.3f, seed, 7) - .5f));
    }, 4, 10), seed);
    static Part Loose(Part g, float seed) { g.chart = 1; g.tint = H3(seed, 7, 2); return g; }
    public static Part Leaf(float s, float cup, float seed) => Loose(Sheet((u, v) =>
    {
        float a = u * TAU, r = v * s * (1 + .07f * Mathf.Sin(a * 3 + seed) + .03f * Mathf.Sin(a * 13 + seed * 2)), f = v * v, e = f * f * f;   // flat in the middle, frilled at the rim
        return V(r * Mathf.Cos(a), f * cup + .012f * Mathf.Sin(r * 14 + a * 2 + seed) * v + e * (.03f * Mathf.Sin(a * 8 + seed) + .024f * Mathf.Sin(a * 19 + seed * 3)), -r * Mathf.Sin(a) * .95f);
    }, 84, 9, .006f), seed);
    // a sheet with two sides and a little thickness
    static Part Sheet(Func<float, float, Vector3> f, int nu, int nv, float thick) => Grid((u, v) => v < .5f ? f(u, v * 2) + V(0, thick * .5f * (1 - Mathf.Pow(v * 2, 6)), 0) : f(u, 2 - v * 2) - V(0, thick * .5f * (1 - Mathf.Pow(2 - v * 2, 6)), 0), nu, nv * 2);
    public static List<Part> FriedEgg()
    {
        float R(float a) => .46f * (1 + .13f * Mathf.Sin(a * 3 + 1) + .06f * Mathf.Sin(a * 7));
        var w = Grid((u, v) => { float a = u * TAU, t = v < .5f ? v * 2 : 2 - v * 2, r = R(a) * t; return V(r * Mathf.Cos(a), v < .5f ? -.02f : -.02f + .07f * Mathf.Pow(Mathf.Max(0, 1 - t * t), .5f) * (.75f + .5f * N3(Mathf.Cos(a) * r * 7, 1, Mathf.Sin(a) * r * 7)), -r * Mathf.Sin(a)); }, 40, 18); w.chart = 1;
        for (int i = 0; i < w.uv.Count; i++) w.uv[i] = new Vector2(.03f + .43f * w.uv[i].x, w.uv[i].y);
        var y = Blob(.16f, .1f, .16f, 0, 1, 20, 12); Move(y, V(.04f, .045f, .02f), Quaternion.identity); y.chart = 1; y.cut = 1; for (int i = 0; i < y.uv.Count; i++) y.uv[i] = new Vector2(.54f + .17f * y.uv[i].x, y.uv[i].y);
        return new List<Part> { w, y };
    }
    public static Part Shell(bool big)
    {
        // a jagged half shell, outside and inside
        float J(float a) => (big ? .06f : -.04f) + .022f * Mathf.Sin(a * 5) + .018f * Mathf.Sin(a * 11 + 1);
        Vector3 At(float a, float t, float k) { float th = t * Mathf.Acos(Mathf.Clamp(J(a) / .285f * -1, -1, 1)); return V(-Mathf.Cos(th) * .285f * k, Mathf.Sin(th) * Mathf.Cos(a) * .21f * k, Mathf.Sin(th) * Mathf.Sin(a) * .21f * k); }
        var g = Grid((u, v) => v < .5f ? At(u * TAU, v * 2, 1) : At(u * TAU, 2 - v * 2, .955f), 22, 16);
        if (!big) for (int i = 0; i < g.p.Count; i++) { g.p[i] = V(-g.p[i].x, g.p[i].y, -g.p[i].z); }
        Smooth(g); return g;
    }
    static readonly System.Random rnd = new System.Random(5);
    static float Q() => (float)rnd.NextDouble();
    // a spoonful of rice: a core with whole grains stuck to it at every angle
    public static List<Part> RiceClump(float seed)
    {
        var o = new List<Part>(); var core = Blob(.05f, .011f, .046f, .35f, seed, 10, 6); core.chart = 1; core.tint = .42f; for (int i = 0; i < core.uv.Count; i++) core.uv[i] = new Vector2(core.uv[i].x, .25f); o.Add(core);
        for (int j = 0; j < 52; j++)
        {
            float y = 1 - 2 * (j + .5f) / 52, a = j * 2.4f + Q(), s = Mathf.Sqrt(1 - y * y), k = .82f + .42f * Q(); var t = V(s * Mathf.Cos(a), y, s * Mathf.Sin(a));
            var g = Blob(.03f + Q() * .006f, .0115f, .0122f, 0, 1, 4, 3); var d = (Vector3.Cross(V(Q() - .5f, Q() - .5f, Q() - .5f), t).normalized + t * (Q() - .5f) * .7f).normalized;
            Move(g, V(t.x * .108f * k, t.y * .046f * k, t.z * .1f * k), Quaternion.FromToRotation(Vector3.right, d)); g.chart = 1; g.tint = .35f + .5f * Q(); for (int i = 0; i < g.uv.Count; i++) g.uv[i] = new Vector2(g.uv[i].x, .55f + .4f * g.uv[i].y); o.Add(g);
        }
        return o;
    }
    // two or three baked beans in a little of their sauce
    public static List<Part> BeanClump(float seed)
    {
        var o = new List<Part>(); int n = 3; for (int j = 0; j < n; j++) { float bend = .16f + .1f * Q(); var g = Blob(.078f + .012f * Q(), .046f, .05f, .05f, seed * 3 + j, 12, 9); for (int i = 0; i < g.p.Count; i++) { var p = g.p[i]; p.z += p.x * p.x * bend * 28 - .02f; g.p[i] = p; } Smooth(g); float a = j * 2.1f + Q(); Move(g, V(Mathf.Cos(a) * .07f, .018f * (j % 2) + .01f * Q(), Mathf.Sin(a) * .07f), Quaternion.Euler(60 * (Q() - .5f), 360 * Q(), 60 * (Q() - .5f))); g.chart = 1; g.tint = .35f + .5f * Q(); for (int i = 0; i < g.uv.Count; i++) g.uv[i] = new Vector2(.03f + .44f * g.uv[i].x, g.uv[i].y); o.Add(g); }
        var s = Blob(.12f, .022f, .115f, .5f, seed + 9, 14, 7); Move(s, V(0, -.014f, 0), Quaternion.identity); s.chart = 1; s.tint = .5f; for (int i = 0; i < s.uv.Count; i++) s.uv[i] = new Vector2(.54f + .42f * s.uv[i].x, s.uv[i].y); o.Add(s); return o;
    }
    public static List<Part> NoodleTangle(float seed)
    {
        var o = new List<Part>();
        for (int s = 0; s < 3; s++)
        {
            float ph = Q() * 6, r0 = .09f + .13f * Q(), f1 = Q() * 9, f2 = Q() * 9, tilt = (Q() - .5f) * .5f;
            Vector3 C(float t) { float a = t * TAU * .95f + ph + 2.2f * (N3(t * 3, f2, 8) - .5f), r = r0 * (1 + 1.3f * (N3(t * 4, f1, 1) - .5f)); return V(Mathf.Cos(a) * r + .16f * (N3(t * 3, f2, 3) - .5f), .11f * (N3(t * 5, f1, f2) - .5f) + tilt * Mathf.Cos(a) * r, Mathf.Sin(a) * r + .16f * (N3(t * 3, f2, 5) - .5f)); }
            var g = Grid((u, v) => { Vector3 p = C(v), d = (C(v + .01f) - C(v - .01f)).normalized, x = Vector3.Cross(d, Vector3.up).normalized, y = Vector3.Cross(x, d); float e = v < .01f || v > .99f ? .2f : 1, a = u * TAU; return p + (x * Mathf.Cos(a) + y * Mathf.Sin(a)) * .0145f * e; }, 5, 34); g.chart = 1; g.tint = .35f + .4f * Q(); o.Add(g);
        }
        return o;
    }
    // a slice of sandwich bread before its flat faces are cut: a short length of loaf standing along Y
    public static Part Loaf()
    {
        return Grid((u, v) =>
        {
            float a = u * TAU, c = Mathf.Cos(a), s = Mathf.Sin(a), n = 5f, r = 1 / Mathf.Pow(Mathf.Pow(Mathf.Abs(c), n) + Mathf.Pow(Mathf.Abs(s), n), 1 / n); float x = c * r * .5f, z = s * r * .47f;
            if (z > .1f) { float k = Mathf.InverseLerp(.1f, .47f, z); x *= 1 + .12f * Mathf.Sin(k * 3.0f); z += .07f * Mathf.Cos(x * 3.1f) * k; } if (z < 0) x *= .97f; return V(v == 0 || v == 1 ? x * .01f : x, (v - .5f) * .6f, v == 0 || v == 1 ? z * .01f : z);
        }, 56, 6);
    }
    public static Part Mallow() { var c = new[] { new Vector2(0, -.15f), new Vector2(.1f, -.152f), new Vector2(.15f, -.135f), new Vector2(.166f, -.06f), new Vector2(.166f, .06f), new Vector2(.15f, .135f), new Vector2(.1f, .152f), new Vector2(0, .15f) }; return Grid((u, v) => { var p = Spline(c, v); float a = u * TAU, r = Mathf.Max(0, p.x) * (1 + .03f * (N3(Mathf.Cos(a) * 2, p.y * 6, Mathf.Sin(a) * 2) - .5f)); return V(p.y, r * Mathf.Cos(a), r * Mathf.Sin(a)); }, 24, 16); }
}
