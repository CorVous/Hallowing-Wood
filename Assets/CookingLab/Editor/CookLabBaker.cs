using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using P = CookLabShapes;

// Cuts a food's real model into a grid of closed pieces and paints their insides. Result: one mesh with every piece in it
// (the shader poses them), a whole mesh, one atlas and one material. All lengths in metres, long side along X, base down.
public static class CookLabBaker
{
    public const string Dir = "Assets/CookingLab/";
    struct V { public Vector3 p, n; public Vector2 uv; }
    class Poly { public V[] v; public int face; public float cut, tint = .5f; public int chart; }   // face -1 skin, 0..5 a cut plane of its cell, 6 a face cut before
    static V Mid(V a, V b, float t) => new V { p = Vector3.LerpUnclamped(a.p, b.p, t), n = Vector3.Lerp(a.n, b.n, t).normalized, uv = Vector2.LerpUnclamped(a.uv, b.uv, t) };
    static bool Before(Vector3 a, Vector3 b) => a.x != b.x ? a.x < b.x : a.y != b.y ? a.y < b.y : a.z < b.z;
    static Vector3Int Key(Vector3 p) => Vector3Int.RoundToInt(p * 40000);   // 0.025 mm
    public static int openRings;

    // keeps side * (p[ax] - at) <= 0 and closes the hole
    static List<Poly> Clip(List<Poly> src, int ax, float at, int side, int face)
    {
        var o = new List<Poly>(); var edges = new List<(Vector3 a, Vector3 b)>();
        foreach (var q in src)
        {
            var l = new List<V>(q.v.Length + 1); var e = new List<Vector3>();
            for (int i = 0; i < q.v.Length; i++)
            {
                V a = q.v[i], b = q.v[(i + 1) % q.v.Length]; float da = side * (a.p[ax] - at), db = side * (b.p[ax] - at);
                if (da <= 0) l.Add(a);
                if ((da < 0 && db > 0) || (da > 0 && db < 0))
                {
                    // always from the same end, so both neighbours get the very same point
                    V m; if (Before(a.p, b.p)) m = Mid(a, b, da / (da - db)); else m = Mid(b, a, db / (db - da));
                    m.p[ax] = at; l.Add(m); e.Add(m.p);
                }
            }
            if (l.Count > 2) o.Add(new Poly { v = l.ToArray(), face = q.face, cut = q.cut, tint = q.tint, chart = q.chart });
            if (e.Count == 2) edges.Add((e[0], e[1]));
        }
        if (edges.Count > 2) Cap(edges, ax, side, face, o);
        return o;
    }

    static float Area(List<Vector2> r) { float a = 0; for (int i = 0, j = r.Count - 1; i < r.Count; j = i++) a += r[j].x * r[i].y - r[i].x * r[j].y; return a * .5f; }
    static bool In(Vector2 q, List<Vector2> r) { bool c = false; for (int i = 0, j = r.Count - 1; i < r.Count; j = i++) { Vector2 a = r[i], b = r[j]; if ((a.y > q.y) != (b.y > q.y) && q.x < (b.x - a.x) * (q.y - a.y) / (b.y - a.y) + a.x) c = !c; } return c; }

    static void Cap(List<(Vector3 a, Vector3 b)> edges, int ax, int side, int face, List<Poly> o)
    {
        int u = (ax + 1) % 3, w = (ax + 2) % 3;
        var at = new Dictionary<Vector3Int, List<int>>(); void Put(Vector3 p, int i) { var k = Key(p); if (!at.TryGetValue(k, out var l)) at[k] = l = new List<int>(); l.Add(i); }
        for (int i = 0; i < edges.Count; i++) { if (Key(edges[i].a) == Key(edges[i].b)) continue; Put(edges[i].a, i); Put(edges[i].b, i); }
        var used = new bool[edges.Count]; var rings = new List<List<Vector3>>();
        for (int i = 0; i < edges.Count; i++)
        {
            if (used[i] || Key(edges[i].a) == Key(edges[i].b)) continue; used[i] = true; var ring = new List<Vector3> { edges[i].a }; var p = edges[i].b; bool closed = false;
            for (int guard = 0; guard < 20000; guard++)
            {
                var k = Key(p); if (k == Key(ring[0])) { closed = true; break; } ring.Add(p); int j = -1; foreach (var c in at[k]) if (!used[c]) { j = c; break; }
                if (j < 0)
                {   // a gap in the scan: hop to the nearest loose end if it is close
                    float best = 1e-5f; Vector3 bp = p; for (int c = 0; c < edges.Count; c++) if (!used[c]) foreach (var ep in new[] { edges[c].a, edges[c].b }) { float d = (ep - p).sqrMagnitude; if (d < best) { best = d; bp = ep; j = c; } }
                    if (j < 0 || (ring[0] - p).sqrMagnitude < best) break; p = bp; ring.Add(p); k = Key(p);
                }
                used[j] = true; p = Key(edges[j].a) == k ? edges[j].b : edges[j].a;
            }
            if (!closed && ring.Count > 2 && (ring[0] - ring[ring.Count - 1]).magnitude > .004f) openRings++;
            if (ring.Count > 2) rings.Add(ring);
        }
        var flat = rings.Select(r => (r, q: r.Select(p => new Vector2(p[u], p[w])).ToList())).Where(r => Mathf.Abs(Area(r.q)) > 1e-7f).OrderByDescending(r => Mathf.Abs(Area(r.q))).ToList();
        var solid = new List<(List<Vector2> r, List<List<Vector2>> holes)>();
        foreach (var r in flat) { int s = solid.FindIndex(x => In(r.q[0], x.r)); if (s >= 0 && !solid[s].holes.Any(h => In(r.q[0], h))) solid[s].holes.Add(r.q); else if (s < 0) solid.Add((r.q, new List<List<Vector2>>())); else solid.Add((r.q, new List<List<Vector2>>())); }
        Vector3 nn = Vector3.zero; nn[ax] = side;
        V Vt(Vector2 q) { var p = Vector3.zero; p[ax] = at_(edges, ax); p[u] = q.x; p[w] = q.y; return new V { p = p, n = nn }; }
        foreach (var (r, holes) in solid)
            foreach (var t in Ears(r, holes))
            {
                V a = Vt(t.a), b = Vt(t.b), c = Vt(t.c); if (Vector3.Dot(Vector3.Cross(b.p - a.p, c.p - a.p), nn) < 0) (b, c) = (c, b);
                o.Add(new Poly { v = new[] { a, b, c }, face = face, cut = 1 });
            }
    }
    static float at_(List<(Vector3 a, Vector3 b)> e, int ax) => e[0].a[ax];

    // ear clipping; holes are joined to the outline by a bridge
    static List<(Vector2 a, Vector2 b, Vector2 c)> Ears(List<Vector2> outer, List<List<Vector2>> holes)
    {
        var r = new List<Vector2>(outer); if (Area(r) < 0) r.Reverse();
        foreach (var h0 in holes.OrderByDescending(h => h.Max(q => q.x)))
        {
            var h = new List<Vector2>(h0); if (Area(h) > 0) h.Reverse(); int hi = 0; for (int i = 1; i < h.Count; i++) if (h[i].x > h[hi].x) hi = i;
            int bi = 0; float best = float.MaxValue; for (int i = 0; i < r.Count; i++) { float d = (r[i] - h[hi]).sqrMagnitude; if (d < best && !Crosses(r, h, r[i], h[hi])) { best = d; bi = i; } }
            var ins = new List<Vector2>(); for (int i = 0; i <= h.Count; i++) ins.Add(h[(hi + i) % h.Count]); ins.Add(r[bi]); r.InsertRange(bi + 1, ins);
        }
        var o = new List<(Vector2, Vector2, Vector2)>(); var ix = Enumerable.Range(0, r.Count).ToList();
        float C(Vector2 a, Vector2 b, Vector2 c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
        int fail = 0, k = 0;
        while (ix.Count > 3 && fail < ix.Count * 2)
        {
            int n = ix.Count; k %= n; Vector2 a = r[ix[(k + n - 1) % n]], b = r[ix[k]], c = r[ix[(k + 1) % n]]; float ar = C(a, b, c); bool ear = ar > 0 || (fail > n && ar > -1e-12f);
            if (ear && ar > 1e-13f) for (int i = 0; i < n; i++) { var q = r[ix[i]]; if (q == a || q == b || q == c) continue; if (C(a, b, q) >= 0 && C(b, c, q) >= 0 && C(c, a, q) >= 0) { ear = false; break; } }
            if (ear) { if (ar > 1e-13f) o.Add((a, b, c)); ix.RemoveAt(k); fail = 0; k++; } else { k++; fail++; }
        }
        if (ix.Count == 3) o.Add((r[ix[0]], r[ix[1]], r[ix[2]]));
        return o;
    }
    static bool Crosses(List<Vector2> r, List<Vector2> h, Vector2 a, Vector2 b)
    {
        bool X(Vector2 c, Vector2 d) { if (c == a || c == b || d == a || d == b) return false; float S(Vector2 p, Vector2 q, Vector2 s) => (q.x - p.x) * (s.y - p.y) - (q.y - p.y) * (s.x - p.x); return S(a, b, c) * S(a, b, d) < 0 && S(c, d, a) * S(c, d, b) < 0; }
        for (int i = 0; i < r.Count; i++) if (X(r[i], r[(i + 1) % r.Count])) return true; for (int i = 0; i < h.Count; i++) if (X(h[i], h[(i + 1) % h.Count])) return true; return false;
    }

    // ---- the source ------------------------------------------------------------------------------------------------------
    static List<Poly> Model(CookLabCard c)
    {
        var l = new List<Poly>(); var fs = c.model.GetComponentsInChildren<MeshFilter>(true).Where(f => f.sharedMesh != null && (c.meshName == "" || f.sharedMesh.name == c.meshName)).ToArray();
        var q = Quaternion.Euler(c.turn);
        foreach (var f in fs)
        {
            var m = f.sharedMesh; var M = f.transform.localToWorldMatrix; var p = m.vertices.Select(x => q * M.MultiplyPoint3x4(x)).ToArray(); var n = m.normals.Select(x => (q * M.MultiplyVector(x)).normalized).ToArray(); var uv = m.uv; var t = m.triangles; bool flip = M.determinant < 0;
            for (int i = 0; i < t.Length; i += 3) { int a = t[i], b = t[i + (flip ? 2 : 1)], d = t[i + (flip ? 1 : 2)]; l.Add(new Poly { v = new[] { new V { p = p[a], n = n[a], uv = uv[a] }, new V { p = p[b], n = n[b], uv = uv[b] }, new V { p = p[d], n = n[d], uv = uv[d] } }, face = -1 }); }
        }
        if (c.island >= 0) l = Island(l, c.island);
        return l;
    }
    // one loose part of a model as a mesh of its own, standing on its base
    public static Mesh Part(CookLabCard c)
    {
        var l = Model(c); var b = Box(l); var o = new Out(); var off = new Vector3(b.center.x, b.min.y, b.center.z);
        foreach (var q in l) foreach (var v in q.v) o.t.Add(o.Add(v.p - off, v.n, v.uv, Vector4.zero, 0, 0, 0)); return o.Mesh("part", false);
    }
    public static int islands;
    static List<Poly> Island(List<Poly> l, int want)
    {
        var id = new Dictionary<Vector3Int, int>(); var par = new List<int>(); int Find(int a) { while (par[a] != a) a = par[a] = par[par[a]]; return a; } float s = 0; foreach (var q in l) foreach (var v in q.v) s = Mathf.Max(s, v.p.magnitude);
        int Id(Vector3 p) { var k = Vector3Int.RoundToInt(p / s * 20000); if (!id.TryGetValue(k, out int i)) { i = par.Count; par.Add(i); id[k] = i; } return i; }
        foreach (var q in l) { int a = Find(Id(q.v[0].p)); for (int i = 1; i < 3; i++) { int b = Find(Id(q.v[i].p)); if (b != a) par[b] = a; } }
        var g = l.GroupBy(q => Find(Id(q.v[0].p))).Select(x => x.ToList()).ToList();
        // parts of one object can be separate shells: join groups whose x ranges overlap
        var r = g.Select(x => (l: x, lo: x.Min(q => q.v.Min(v => v.p.x)), hi: x.Max(q => q.v.Max(v => v.p.x)))).OrderBy(x => x.lo).ToList(); var o = new List<(List<Poly> l, float hi)>();
        foreach (var x in r) { if (o.Count > 0 && x.lo < o[o.Count - 1].hi) { o[o.Count - 1].l.AddRange(x.l); o[o.Count - 1] = (o[o.Count - 1].l, Mathf.Max(o[o.Count - 1].hi, x.hi)); } else o.Add((x.l, x.hi)); }
        islands = o.Count; return o[Mathf.Min(want, o.Count - 1)].l;
    }
    static List<Poly> From(P.Part g, float k = .1f)
    {
        var l = new List<Poly>(); for (int i = 0; i < g.t.Count; i += 3) { V G(int j) => new V { p = g.p[g.t[j]] * k, n = g.n[g.t[j]], uv = g.uv[g.t[j]] }; if ((g.p[g.t[i]] - g.p[g.t[i + 1]]).sqrMagnitude < 1e-10f || (g.p[g.t[i + 2]] - g.p[g.t[i + 1]]).sqrMagnitude < 1e-10f || (g.p[g.t[i]] - g.p[g.t[i + 2]]).sqrMagnitude < 1e-10f) continue; l.Add(new Poly { v = new[] { G(i), G(i + 1), G(i + 2) }, face = -1, cut = g.cut, tint = g.tint, chart = g.chart }); }
        return l;
    }
    static Bounds Box(IEnumerable<Poly> l) { Vector3 a = Vector3.one * 9, b = -a; foreach (var q in l) foreach (var v in q.v) { a = Vector3.Min(a, v.p); b = Vector3.Max(b, v.p); } var x = new Bounds(); x.SetMinMax(a, b); return x; }

    // ---- output -------------------------------------------------------------------------------------------------------------
    class Out
    {
        public List<Vector3> p = new List<Vector3>(), n = new List<Vector3>(), home = new List<Vector3>(); public List<Vector2> uv = new List<Vector2>(); public List<Vector4> u1 = new List<Vector4>(), u2 = new List<Vector4>(); public List<Color> c = new List<Color>(); public List<int> t = new List<int>(); public Vector3 ex;   // ex: half size of the cell being written
        readonly Dictionary<(Vector3Int, Vector3Int, Vector2Int, int, int), int> at = new Dictionary<(Vector3Int, Vector3Int, Vector2Int, int, int), int>();
        public int Add(Vector3 pp, Vector3 nn, Vector2 u, Vector4 a, int mask, float cut, float tint)
        {
            var k = (Vector3Int.RoundToInt(pp * 100000), Vector3Int.RoundToInt(nn * 200), Vector2Int.RoundToInt(u * 8192), (int)a.w, mask); if (at.TryGetValue(k, out int i)) return i;
            i = p.Count; at[k] = i; p.Add(pp); n.Add(nn); uv.Add(u); u1.Add(a); u2.Add(new Vector4(mask, ex.x, ex.y, ex.z)); c.Add(new Color(cut, 0, tint, 1)); return i;
        }
        public Mesh Mesh(string name, bool poses)
        {
            var m = new Mesh { name = name }; if (p.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; m.SetVertices(p); m.SetNormals(n); m.SetUVs(0, uv); m.SetUVs(1, u1); m.SetUVs(2, u2); m.SetColors(c); m.SetTriangles(t, 0); m.RecalculateBounds(); m.RecalculateTangents(); if (poses) { var b = m.bounds; b.Expand(.16f); m.bounds = b; } return m;
        }
    }
    // the atlas: left half skin, right half 4 x 4 charts; one chart per cut plane, the last one for loose bits
    static Vector2 Skin(Vector2 u) => new Vector2(Mathf.Lerp(Pad, .5f - Pad, Mathf.Repeat(u.x, 1.00001f)), Mathf.Lerp(Pad * 2, 1 - Pad * 2, Mathf.Repeat(u.y, 1.00001f)));
    static Vector2 Chart(int i, Vector2 u) => new Vector2(.5f + (i % 4 + .02f + .96f * u.x) * .125f, (i / 4 + .02f + .96f * u.y) * .25f);
    const float Pad = .0078125f;   // 16 texels of spare rim, so seams never pick up the background
    static Bounds body, cutBox; static float span;
    static Vector2 PlaneUV(int chart, int ax, Vector3 p) { int u = ax == 0 ? 2 : 0, w = ax == 1 ? 2 : 1; return Chart(chart, new Vector2((p[u] - body.center[u]) / span + .5f, (p[w] - body.center[w]) / span + .5f)); }

    static void Emit(Out o, List<Poly> cell, Vector3 mid, int index, float[] lim, System.Func<int, int> chartOf, float edge)
    {
        var c4 = new Vector4(mid.x, mid.y, mid.z, index); var skinN = new Dictionary<Vector3Int, Vector3>();
        foreach (var q in cell) if (q.face < 0) foreach (var v in q.v) skinN[Key(v.p)] = v.n;
        int Planes(Vector3 p) { int m = 0; for (int k = 0; k < 6; k++) if (lim != null && !float.IsInfinity(lim[k]) && Mathf.Abs(p[k / 2] - lim[k]) < 2e-6f) m |= 1 << k; return m; }
        foreach (var q in cell)
        {
            if (q.face >= 0) continue;
            for (int i = 1; i < q.v.Length - 1; i++) foreach (var v in new[] { q.v[0], q.v[i], q.v[i + 1] })
                { o.t.Add(o.Add(v.p, v.n, q.chart == 0 ? Skin(v.uv) : Chart(15, v.uv), c4, Planes(v.p) | 64, q.cut, q.tint)); }
        }
        foreach (var g in cell.Where(q => q.face >= 0).GroupBy(q => q.face))
        {
            int face = g.Key, ax = face == 6 ? 1 : face / 2; var tris = new List<(Vector3 a, Vector3 b, Vector3 c)>(); Vector3 nn = g.First().v[0].n;
            foreach (var q in g) for (int i = 1; i < q.v.Length - 1; i++) tris.Add((q.v[0].p, q.v[i].p, q.v[i + 1].p));
            var mask = new Dictionary<Vector3Int, int>(); int MaskOf(Vector3 p) { var k = Key(p); if (!mask.TryGetValue(k, out int m)) { m = Planes(p) | (skinN.ContainsKey(k) ? 64 : 0); mask[k] = m; } return m; }
            foreach (var t in tris) { MaskOf(t.a); MaskOf(t.b); MaskOf(t.c); }
            int self = face == 6 ? 0 : 1 << face;
            for (int pass = 0; pass < 6; pass++)
            {
                var cnt = new Dictionary<(Vector3Int, Vector3Int), int>(); (Vector3Int, Vector3Int) E(Vector3 a, Vector3 b) { var x = Key(a); var y = Key(b); return (x.x, x.y, x.z).CompareTo((y.x, y.y, y.z)) < 0 ? (x, y) : (y, x); }
                foreach (var t in tris) foreach (var e in new[] { E(t.a, t.b), E(t.b, t.c), E(t.c, t.a) }) { cnt.TryGetValue(e, out int k); cnt[e] = k + 1; }
                bool any = false; var next = new List<(Vector3, Vector3, Vector3)>();
                Vector3 Md(Vector3 a, Vector3 b) { var m = Before(a, b) ? (a + b) * .5f : (b + a) * .5f; var k = Key(m); if (!mask.ContainsKey(k)) { bool rim = cnt[E(a, b)] == 1; mask[k] = rim ? MaskOf(a) & MaskOf(b) : self; if (rim && (mask[k] & 64) != 0) skinN[k] = (skinN[Key(a)] + skinN[Key(b)]).normalized; } return m; }
                foreach (var (a, b, c) in tris)
                {
                    bool x = (a - b).magnitude > edge, y = (b - c).magnitude > edge, z = (c - a).magnitude > edge; int n = (x ? 1 : 0) + (y ? 1 : 0) + (z ? 1 : 0); if (n == 0) { next.Add((a, b, c)); continue; } any = true;
                    if (n == 3) { Vector3 p = Md(a, b), q = Md(b, c), r = Md(c, a); next.Add((a, p, r)); next.Add((p, b, q)); next.Add((r, q, c)); next.Add((p, q, r)); continue; }
                    Vector3 A = a, B = b, C = c; bool one = n == 1; // turn it so the odd edge is A-B
                    bool odd0 = one ? x : !x, odd1 = one ? y : !y; if (!odd0) { if (odd1) { A = b; B = c; C = a; } else { A = c; B = a; C = b; } }
                    if (one) { var m = Md(A, B); next.Add((A, m, C)); next.Add((m, B, C)); } else { Vector3 m = Md(B, C), k = Md(C, A); next.Add((A, B, m)); next.Add((A, m, k)); next.Add((k, m, C)); }
                }
                tris = next; if (!any || tris.Count > 4000) break;
            }
            int chart = chartOf(face);
            foreach (var t in tris) foreach (var p in new[] { t.a, t.b, t.c })
                { var k = Key(p); int m = MaskOf(p); var nv = (m & 64) != 0 && skinN.TryGetValue(k, out var sn) ? (face == 6 ? (nn * 2 + sn) : nn + sn * .9f).normalized : nn; o.t.Add(o.Add(p, nv, PlaneUV(chart, ax, p), c4, m, 1, .5f)); }
        }
    }

    class Bit { public List<Poly> l; public int kind, ix; public Vector3 at; }

    public static string Bake(CookLabCard c)
    {
        openRings = 0; string id = c.name; Random.InitState(7);
        var src = new List<Poly>(); bool flatSlice = false;
        switch (c.shape)
        {
            case CookLabCard.Shape.Model: src = Model(c); break;
            case CookLabCard.Shape.Tomato: foreach (var g in P.Tomato()) src.AddRange(From(g)); break;
            case CookLabCard.Shape.Cob: src = From(P.Cob()); break;
            case CookLabCard.Shape.BareCob: src = From(P.BareCob()); break;
            case CookLabCard.Shape.Breast: src = From(P.Breast()); break;
            case CookLabCard.Shape.Patty: src = From(P.Patty()); break;
            case CookLabCard.Shape.Mince: src = From(P.MinceLump()); break;
            case CookLabCard.Shape.Marshmallow: src = From(P.Mallow()); break;
            case CookLabCard.Shape.Egg: src = From(P.Blob(.29f, .215f, .215f, 0, 1, 26, 20)); foreach (var q in src) for (int i = 0; i < 3; i++) { float t = q.v[i].p.x / .029f; q.v[i].p.y *= 1 - .1f * t; q.v[i].p.z *= 1 - .1f * t; } break;
            case CookLabCard.Shape.BreadSlice: src = Clip(Clip(From(P.Loaf()), 1, .0065f, 1, 6), 1, -.0065f, -1, 6); flatSlice = true; break;
        }
        bool noSolid = src.Count == 0;
        if (!noSolid)
        {
            var b = Box(src); float k = c.size / Mathf.Max(b.size.x, b.size.y, b.size.z);
            foreach (var q in src) for (int i = 0; i < q.v.Length; i++) q.v[i].p = Vector3.Scale((q.v[i].p - b.center) * k, c.stretch);
        }
        float kk = noSolid ? 1 : c.shape == CookLabCard.Shape.Model ? 1 : 1;   // shapes are already in metres; scaled above with the body
        body = noSolid ? new Bounds(Vector3.zero, Vector3.one * .06f) : Box(src); span = Mathf.Max(body.size.x, body.size.y, body.size.z) * 1.03f;
        cutBox = noSolid ? body : Box(src.Where(q => q.chart == 0));   // stalks and leaves do not count when spacing the cuts
        int nx = noSolid ? 0 : Mathf.Max(1, c.slices), nz = Mathf.Max(1, c.strips), ny = Mathf.Max(1, c.layers);
        // hand cuts are never evenly spaced
        float[] Cuts(int ax, int n) { var r = new float[n + 1]; for (int i = 0; i <= n; i++) r[i] = i == 0 ? float.NegativeInfinity : i == n ? float.PositiveInfinity : cutBox.min[ax] + cutBox.size[ax] * ((ax == 0 ? Mathf.Lerp(.5f / n + .02f, 1 - .5f / n - .02f, n == 2 ? .5f : (i - 1f) / Mathf.Max(1, n - 2)) * .4f + (float)i / n * .6f : (float)i / n) + (Random.value - .5f) * (ny > 1 || nz > 2 ? .26f : .07f) / n) + 3.1e-6f; return r; }
        var cx = Cuts(0, Mathf.Max(1, nx)); var cz = Cuts(2, nz); var cy = Cuts(1, ny);
        var o = new Out(); var centre = new List<Vector3>(); var half = new List<Vector3>(); var ix = new List<int>(); var iz = new List<int>(); var iy = new List<int>(); var kind = new List<int>();
        float dice = Mathf.Min(cutBox.size.x / Mathf.Max(1, nx), Mathf.Min(cutBox.size.y / ny, cutBox.size.z / nz)), Edge = c.split == CookLabCard.Split.None && nz > 1 ? Mathf.Clamp(dice * .42f, .0045f, .009f) : Mathf.Max(.008f, c.size * .09f); int slabStart = 0; var whole = new Out(); var parts = new List<(int ax, float at, int chart)>();
        for (int i = 1; i < nx; i++) parts.Add((0, cx[i], i - 1)); for (int i = 1; i < nz; i++) parts.Add((2, cz[i], nx - 1 + i - 1)); for (int i = 1; i < ny; i++) parts.Add((1, cy[i], Mathf.Max(0, nx - 1) + nz - 1 + i - 1));
        if (parts.Count > 13) throw new System.Exception(id + ": too many cuts for the atlas");
        int preChart = 14; if (flatSlice) { parts.Add((1, .0065f, 13)); parts.Add((1, -.0065f, 14)); }
        if (!noSolid)
        {
            int ChartPre(int f) => f == 6 ? preChart : 0;
            Emit(whole, src, Vector3.zero, 0, null, ChartPre, Edge * 1.6f);
            for (int x = 0; x < nx; x++)
            {
                var sx = src; if (x > 0) sx = Clip(sx, 0, cx[x], -1, 1); if (x < nx - 1) sx = Clip(sx, 0, cx[x + 1], 1, 0);
                for (int z = 0; z < nz; z++)
                {
                    var sz = sx; if (z > 0) sz = Clip(sz, 2, cz[z], -1, 5); if (z < nz - 1) sz = Clip(sz, 2, cz[z + 1], 1, 4);
                    for (int y = 0; y < ny; y++)
                    {
                        var sy = sz; if (y > 0) sy = Clip(sy, 1, cy[y], -1, 3); if (y < ny - 1) sy = Clip(sy, 1, cy[y + 1], 1, 2);
                        if (sy.Count < 4) continue; var b = Box(sy); if (b.size.x * b.size.y * b.size.z < 1e-9f) continue;
                        int xx = x, zz = z, yy = y; int ChartOf(int f) => f == 6 ? preChart : f == 0 ? xx : f == 1 ? xx - 1 : f == 4 ? nx - 1 + zz : f == 5 ? nx - 1 + zz - 1 : f == 2 ? nx - 1 + nz - 1 + yy : nx - 1 + nz - 1 + yy - 1;
                        o.ex = b.extents; Emit(o, sy, b.center, centre.Count, new[] { cx[x + 1], cx[x], cy[y + 1], cy[y], cz[z + 1], cz[z] }, ChartOf, Edge);
                        centre.Add(b.center); half.Add(b.extents); ix.Add(x); iz.Add(z); iy.Add(y); kind.Add(0);
                    }
                }
                // slivers too small to be a piece show only while the slice is whole
                float most = 0; for (int i = slabStart; i < half.Count; i++) most = Mathf.Max(most, half[i].x * half[i].y * half[i].z); for (int i = slabStart; i < half.Count; i++) if (half[i].x * half[i].y * half[i].z < most * .035f) kind[i] = 4; slabStart = half.Count;
            }
        }
        // what a slice falls apart into
        var bits = new List<Bit>(); float unit = c.shape == CookLabCard.Shape.Rice ? .145f : .1f; float H(int s) => CookLabShapes.H3(s, 3, 1);
        void AddBit(List<P.Part> g, int k, int slab, Vector3 at) => bits.Add(new Bit { l = g.SelectMany(q => From(q, unit)).ToList(), kind = k, ix = slab, at = at });
        float X(int s) => (Mathf.Max(cx[s], body.min.x) + Mathf.Min(cx[s + 1], body.max.x)) * .5f; float W(int s) => Mathf.Min(cx[s + 1], body.max.x) - Mathf.Max(cx[s], body.min.x);
        if (c.split == CookLabCard.Split.Kernels) for (int s = 0; s < nx; s++)
            {
                AddBit(new List<P.Part> { Paint(P.CobBare((X(s) - W(s) * .5f) / .1f - X(s) / .1f, (X(s) + W(s) * .5f) / .1f - X(s) / .1f), .54f, .44f, 1) }, 5, s, new Vector3(X(s), 0, 0));
                for (int j = 0; j < 8; j++) { var g = new List<P.Part>(); float a = (j + .3f * H(s * 9 + j)) / 8 * Mathf.PI * 2; for (int m = 0; m < 4; m++) { float ka = m * 1.571f + H(s * 5 + j) * 6, kr = .045f + .07f * H(m * 3 + j * 7 + s); g.Add(P.Move(P.Kernel(.85f + .3f * H(m + j * 4), s * 40 + j * 5 + m), new Vector3(Mathf.Cos(ka) * kr, .022f * H(m * 7 + j), Mathf.Sin(ka) * kr), Quaternion.Euler(150 * (H(j + m) - .5f), 360 * H(m + s * 3 + j), 150 * (H(j * 5 + m) - .5f)))); } AddBit(g, 1, s, new Vector3(X(s), Mathf.Cos(a) * .017f, Mathf.Sin(a) * .017f)); }
            }
        if (c.split == CookLabCard.Split.Crumbs) for (int s = 0; s < nx; s++) for (int j = 0; j < 9; j++) { var g = new List<P.Part>(); int n = 2 + j % 2; for (int m = 0; m < n + 2; m++) g.Add(P.Move(P.Strand(.13f + .12f * H(s * 9 + j * 3 + m), .024f + .007f * H(m + j), s * 50 + j * 7 + m), new Vector3((H(j * 4 + m) - .5f) * .07f, (m - 1.5f) * .026f, (m % 2 - .5f) * .045f + (H(j * 6 + m * 2 + 1) - .5f) * .03f), Quaternion.Euler((H(m + j * 3) - .5f) * 40, H(j) * 360 + (H(m * 5 + j) - .5f) * 80, (H(m * 3 + s) - .5f) * 40))); float a = H(j + s * 11) * 6.28f, r = Mathf.Sqrt(H(j * 13 + s)); AddBit(g, 1, s, new Vector3(X(s), body.extents.y * .5f * (H(j + 40) - .5f), Mathf.Cos(a) * r * body.extents.z * .75f)); }
        if (c.split == CookLabCard.Split.Shreds)
        {
            for (int s = 0; s < nx; s++) for (int j = 0; j < 8; j++) { var g = new List<P.Part>(); for (int m = 0; m < 4; m++) { float sd = s * 60 + j * 9 + m; g.Add(P.Move(P.Ribbon(.45f + .4f * H((int)sd), .018f + .014f * H((int)sd + 5), .6f + 2.2f * H((int)sd + 9), sd), new Vector3(.08f * (H((int)sd + 2) - .5f), .03f * m - .04f, .11f * (H((int)sd + 3) - .5f)), Quaternion.Euler(24 * (H((int)sd + 7) - .5f), 90 * (H((int)sd + 8) - .5f), 16 * (H((int)sd + 11) - .5f)))); } float a = H(j + s * 17) * 6.28f, r = Mathf.Sqrt((j + .5f) / 8); AddBit(g, 1, s, new Vector3(X(s), Mathf.Cos(a) * r * body.extents.y * .7f, Mathf.Sin(a) * r * body.extents.z * .7f)); }
            for (int j = 0; j < 3; j++) AddBit(new List<P.Part> { P.Leaf(.6f - .03f * j, .02f + .012f * j, j * 3 + 1) }, 2, j, new Vector3(0, body.extents.y * .6f, 0));
        }
        if (c.shape == CookLabCard.Shape.Egg)
        {
            AddBit(P.FriedEgg(), 1, 0, Vector3.zero); AddBit(new List<P.Part> { P.Shell(true) }, 2, 0, Vector3.zero); AddBit(new List<P.Part> { P.Shell(false) }, 2, 0, Vector3.zero);
            for (int j = 0; j < 26; j++) { var g = P.Curd(.075f + .07f * H(j), j * 4 + 2); for (int i = 0; i < g.uv.Count; i++) g.uv[i] = new Vector2(.8f + .16f * g.uv[i].x, g.uv[i].y); g.cut = 1; AddBit(new List<P.Part> { g }, 3, 0, Vector3.zero); }
        }
        if (c.shape == CookLabCard.Shape.Rice) for (int j = 0; j < 22; j++) AddBit(P.RiceClump(j), 1, j * 6 / 22, Vector3.zero);
        if (c.shape == CookLabCard.Shape.Beans) for (int j = 0; j < 20; j++) AddBit(P.BeanClump(j), 1, j * 6 / 20, Vector3.zero);
        if (c.shape == CookLabCard.Shape.Noodles) for (int j = 0; j < 16; j++) AddBit(P.NoodleTangle(j * 3 + 1), 1, j * 6 / 16, Vector3.zero);
        foreach (var bt in bits)
        {
            var b = Box(bt.l); foreach (var q in bt.l) for (int i = 0; i < q.v.Length; i++) q.v[i].p += bt.at - b.center;
            o.ex = Vector3.zero; Emit(o, bt.l, bt.at, centre.Count, null, f => 15, Edge); centre.Add(bt.at); half.Add(b.extents); ix.Add(bt.ix); iz.Add(0); iy.Add(0); kind.Add(bt.kind);
        }
        if (centre.Count > 64) throw new System.Exception(id + " has " + centre.Count + " pieces, 64 at most");

        string outDir = Dir + "Baked/"; Directory.CreateDirectory(outDir);
        c.cells = Save(o.Mesh(id + "_cells", true), outDir + id + "_cells.asset"); c.whole = noSolid ? null : Save(whole.Mesh(id + "_whole", false), outDir + id + "_whole.asset");
        c.centre = centre.ToArray(); c.half = half.ToArray(); c.ix = ix.ToArray(); c.iz = iz.ToArray(); c.iy = iy.ToArray(); c.kind = kind.ToArray(); c.bodyHalf = body.extents;
        c.planeX = Enumerable.Range(1, Mathf.Max(0, nx - 1)).Select(i => cx[i]).ToArray(); c.planeZ = Enumerable.Range(1, nz - 1).Select(i => cz[i]).ToArray();
        Paint(c, src, parts, outDir + id);
        EditorUtility.SetDirty(c);
        return $"{id}: whole {(noSolid ? 0 : whole.t.Count / 3)} tris, pieces {o.t.Count / 3} tris in {centre.Count} cells, size {body.size * 100:F1} cm, open rings {openRings}";
    }
    static P.Part Paint(P.Part g, float u0, float du, float cut) { for (int i = 0; i < g.uv.Count; i++) g.uv[i] = new Vector2(u0 + du * g.uv[i].x, g.uv[i].y); g.chart = 1; return g; }
    static Mesh Save(Mesh m, string path) { var old = AssetDatabase.LoadAssetAtPath<Mesh>(path); if (old != null) { old.Clear(); EditorUtility.CopySerialized(m, old); old.name = m.name; EditorUtility.SetDirty(old); return old; } AssetDatabase.CreateAsset(m, path); return m; }

    // ---- the atlas -----------------------------------------------------------------------------------------------------------
    static void Paint(CookLabCard c, List<Poly> src, List<(int ax, float at, int chart)> planes, string path)
    {
        const int Wd = 2048, Ht = 1024; var mat = new Material(Shader.Find("Hidden/CookLabBake")); mat.SetInt("_Kind", (int)c.inside); mat.SetFloat("_Bare", c.shape == CookLabCard.Shape.BareCob ? 1 : 0); mat.SetTexture("_Photo", c.insidePhoto); mat.SetVector("_Half", body.extents * 10);
        var rt = RenderTexture.GetTemporary(Wd, Ht, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear); var was = RenderTexture.active; RenderTexture.active = rt; GL.Clear(true, true, new Color(.5f, .5f, .5f, 0));
        void Draw(List<Vector2> uv, List<Vector2> loc, List<Vector3> home, List<int> t, Color tint, float mode)
        {
            var m = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 }; m.SetVertices(home); var u = new List<Vector4>(); for (int i = 0; i < uv.Count; i++) u.Add(new Vector4(uv[i].x, uv[i].y, loc[i].x, loc[i].y)); m.SetUVs(0, u); m.SetUVs(1, home.Select(p => p * 10).ToList()); m.SetTriangles(t, 0);
            mat.SetVector("_Tint", new Vector4(tint.r, tint.g, tint.b, mode)); mat.SetPass(0); Graphics.DrawMeshNow(m, Matrix4x4.identity); Object.DestroyImmediate(m);
        }
        bool scan = c.skin != null;
        if (!scan && src.Count > 0) { var uv = new List<Vector2>(); var h = new List<Vector3>(); var t = new List<int>(); foreach (var q in src) if (q.face < 0 && q.chart == 0) for (int i = 1; i < q.v.Length - 1; i++) foreach (var v in new[] { q.v[0], q.v[i], q.v[i + 1] }) { t.Add(uv.Count); uv.Add(Skin(v.uv)); h.Add(v.p); } Draw(uv, uv, h, t, c.skinTint, 0); }
        foreach (var (ax, at, chart) in planes)
        {
            int u = ax == 0 ? 2 : 0, w = ax == 1 ? 2 : 1; var h = new List<Vector3>(); var uv = new List<Vector2>(); foreach (var q in new[] { new Vector2(-.02f, -.02f), new Vector2(1.02f, -.02f), new Vector2(1.02f, 1.02f), new Vector2(-.02f, 1.02f) }) { var p = Vector3.zero; p[ax] = at; p[u] = body.center[u] + (q.x - .5f) * span; p[w] = body.center[w] + (q.y - .5f) * span; h.Add(p); uv.Add(Chart(chart, q)); }
            Draw(uv, uv, h, new List<int> { 0, 1, 2, 0, 2, 3 }, c.insideTint, 1);
        }
        { var l = new List<Vector2> { new Vector2(-.02f, -.02f), new Vector2(1.02f, -.02f), new Vector2(1.02f, 1.02f), new Vector2(-.02f, 1.02f) }; Draw(l.Select(q => Chart(15, q)).ToList(), l, l.Select(q => new Vector3(q.x * .06f, q.y * .06f, .013f)).ToList(), new List<int> { 0, 1, 2, 0, 2, 3 }, c.insideTint, 2); }
        var col = new Texture2D(Wd, Ht, TextureFormat.RGBA32, false, true); col.ReadPixels(new Rect(0, 0, Wd, Ht), 0, 0); var px = col.GetPixels32();
        // the scan's own photo and normals go in as they are
        Color32[] Copy(Texture2D tx, bool normal, Color tint) { var r2 = RenderTexture.GetTemporary(1024, 1024, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear); mat.SetFloat("_IsNormal", normal ? 1 : 0); mat.SetVector("_Tint", tint); Graphics.Blit(tx, r2, mat, 1); RenderTexture.active = r2; var t2 = new Texture2D(1024, 1024, TextureFormat.RGBA32, false, true); t2.ReadPixels(new Rect(0, 0, 1024, 1024), 0, 0); var p2 = t2.GetPixels32(); Object.DestroyImmediate(t2); RenderTexture.active = rt; RenderTexture.ReleaseTemporary(r2); return p2; }
        void Into(Color32[] to, Color32[] from) { for (int y = 0; y < Ht; y++) for (int x = 0; x < Wd / 2; x++) { float u = Mathf.InverseLerp(Pad, .5f - Pad, (x + .5f) / Wd), v = Mathf.InverseLerp(Pad * 2, 1 - Pad * 2, (y + .5f) / Ht); to[y * Wd + x] = from[Mathf.Clamp((int)(v * 1024), 0, 1023) * 1024 + Mathf.Clamp((int)(u * 1024), 0, 1023)]; } }
        if (scan) Into(px, Copy(c.skin, false, c.skinTint));
        else { int a = (int)(Pad * Wd) + 1, b2 = Wd / 2 - a - 1, d = (int)(Pad * 2 * Ht) + 1, e = Ht - d - 1; for (int x = 0; x < Wd / 2; x++) for (int s = -1; s < 2; s += 2) { var last = px[Ht / 2 * Wd + x]; for (int y = Ht / 2; y >= 0 && y < Ht; y += s) if (px[y * Wd + x].a == 0) px[y * Wd + x] = last; else last = px[y * Wd + x]; } var q = (Color32[])px.Clone(); for (int y = 0; y < Ht; y++) for (int x = 0; x < Wd / 2; x++) if (x < a || x > b2 || y < d || y > e) px[y * Wd + x] = q[Mathf.Clamp(y, d, e) * Wd + Mathf.Clamp(x, a, b2)]; }
        // height to normals
        var nm = new Color32[px.Length]; float str = 2.2f * c.bump;
        int Side(int x) => x < Wd / 2 ? 0 : 1;
        for (int y = 0; y < Ht; y++) for (int x = 0; x < Wd; x++)
            {
                int xl = x > 0 && Side(x - 1) == Side(x) ? x - 1 : x, xr = x < Wd - 1 && Side(x + 1) == Side(x) ? x + 1 : x, yd = Mathf.Max(0, y - 1), yu = Mathf.Min(Ht - 1, y + 1);
                float dx = (px[y * Wd + xl].a - px[y * Wd + xr].a) / 255f * str, dy = (px[yd * Wd + x].a - px[yu * Wd + x].a) / 255f * str; var n = new Vector3(dx, dy, 1).normalized; nm[y * Wd + x] = new Color32((byte)(n.x * 127 + 128), (byte)(n.y * 127 + 128), (byte)(n.z * 127 + 128), 255);
            }
        if (scan && c.skinNormal != null) Into(nm, Copy(c.skinNormal, true, Color.white));
        for (int i = 0; i < px.Length; i++) px[i].a = 255; col.SetPixels32(px); File.WriteAllBytes(path + "_colour.png", col.EncodeToPNG()); col.SetPixels32(nm); File.WriteAllBytes(path + "_normal.png", col.EncodeToPNG());
        RenderTexture.active = was; RenderTexture.ReleaseTemporary(rt); Object.DestroyImmediate(col); Object.DestroyImmediate(mat);
        AssetDatabase.ImportAsset(path + "_colour.png"); AssetDatabase.ImportAsset(path + "_normal.png");
        var ti = (TextureImporter)AssetImporter.GetAtPath(path + "_normal.png"); if (ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.anisoLevel = 4; ti.SaveAndReimport(); }
        ti = (TextureImporter)AssetImporter.GetAtPath(path + "_colour.png"); if (ti.anisoLevel != 4 || ti.alphaSource != TextureImporterAlphaSource.None) { ti.anisoLevel = 4; ti.alphaSource = TextureImporterAlphaSource.None; ti.SaveAndReimport(); }
        var mt = AssetDatabase.LoadAssetAtPath<Material>(path + ".mat"); if (mt == null) { mt = new Material(Shader.Find("CookingLab/Food")); AssetDatabase.CreateAsset(mt, path + ".mat"); }
        mt.shader = Shader.Find("CookingLab/Food"); mt.enableInstancing = true; mt.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(path + "_colour.png")); mt.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(path + "_normal.png")); mt.SetTexture("_Mottle", Mottle());
        mt.SetFloat("_Smooth", c.smooth); mt.SetFloat("_SmoothCut", c.smoothCut); mt.SetColor("_CookSkin", c.cookedSkin); mt.SetColor("_CookCut", c.cookedInside); mt.SetColor("_RampA", c.cookedDark); mt.SetColor("_RampB", c.cookedLight); mt.SetFloat("_Brown", c.brown); mt.SetFloat("_Glow", c.glow); mt.SetFloat("_Soft", c.soft); mt.SetVector("_RampR", c.rampRange); mt.SetFloat("_Slump", c.slump); mt.SetFloat("_SmoothDone", c.smoothDone); mt.SetColor("_Sear", c.sear);
        mt.SetFloat("_Clear", c.shape == CookLabCard.Shape.Egg ? 1 : 0); EditorUtility.SetDirty(mt); c.material = mt;
    }

    // tiling 3D noise for browning: four different ones in r g b a
    public static Texture3D Mottle()
    {
        string path = Dir + "Baked/mottle.asset"; var t = AssetDatabase.LoadAssetAtPath<Texture3D>(path); if (t != null) return t;
        const int N = 32; t = new Texture3D(N, N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, name = "mottle" }; var px = new Color[N * N * N]; var r = new System.Random(3); var g = new float[4][];
        for (int c = 0; c < 4; c++) { g[c] = new float[N * N * N]; float amp = .5f; for (int f = 4; f <= 16; f *= 2, amp *= .6f) { var l = new float[f * f * f]; for (int i = 0; i < l.Length; i++) l[i] = (float)r.NextDouble(); float L(int x, int y, int z) => l[(z % f) * f * f + (y % f) * f + x % f]; for (int z = 0; z < N; z++) for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) { float X = x * (float)f / N, Y = y * (float)f / N, Z = z * (float)f / N; int a = (int)X, b = (int)Y, d = (int)Z; float u = X - a, v = Y - b, w = Z - d; u = u * u * (3 - 2 * u); v = v * v * (3 - 2 * v); w = w * w * (3 - 2 * w); g[c][(z * N + y) * N + x] += amp * Mathf.Lerp(Mathf.Lerp(Mathf.Lerp(L(a, b, d), L(a + 1, b, d), u), Mathf.Lerp(L(a, b + 1, d), L(a + 1, b + 1, d), u), v), Mathf.Lerp(Mathf.Lerp(L(a, b, d + 1), L(a + 1, b, d + 1), u), Mathf.Lerp(L(a, b + 1, d + 1), L(a + 1, b + 1, d + 1), u), v), w); } } float lo = g[c].Min(), hi = g[c].Max(); for (int i = 0; i < g[c].Length; i++) g[c][i] = (g[c][i] - lo) / (hi - lo); }
        for (int i = 0; i < px.Length; i++) px[i] = new Color(g[0][i], g[1][i], g[2][i], g[3][i]); t.SetPixels(px); t.Apply(true); AssetDatabase.CreateAsset(t, path); return t;
    }
}

[CustomEditor(typeof(CookLabCard)), CanEditMultipleObjects]
public class CookLabCardEditor : Editor
{
    public override void OnInspectorGUI() { DrawDefaultInspector(); if (GUILayout.Button("Bake")) { foreach (CookLabCard c in targets) Debug.Log("[CookingLab] " + CookLabBaker.Bake(c)); AssetDatabase.SaveAssets(); } }
}
