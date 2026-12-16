using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// 12-15 VR GPU pass: the ground cover's cost in VR is its vertices (clipping every plant pixel saved nothing, not drawing
// the plants saved 1.6 to 4.6 ms). Thin() makes a far level with a share of the leaves, each
// grown to keep the same covered area: the carpet LOD1 meshes were thinned to half in place (0.1 to 0.4 ms). Don't run it on
// them again. 12-16: the far ground plants (35 to 240 m) were still full of vertices, so the LOD1 and LOD2 meshes were remade in place:
// carpets Thin 0.25, ferns Simplify 0.3, leafy and salal Thin 0.4 (maxSize 0.3) then Simplify 0.5, saplings and nettles Thin 0.2 (maxSize 0.3).
// 387k -> 120k vertices over 38 meshes, 0.3 to 1.0 ms a frame in VR. Don't run those again either. Smaller vertices (24 bytes in place of 48 to 60) were tried too and saved nothing.
public static class CampsiteMeshPack
{
    /// Keep about `keep` of the loose pieces (leaves) of each submesh with more than minPieces, grown by 1/sqrt(keep) around their middle.
    /// Pieces longer than maxSize (stems, fronds) all stay as they are: grown, they would change the plant's outline.
    public static Mesh Thin(Mesh m, float keep, int minPieces = 200, float maxSize = 1e9f)
    {
        var p = m.vertices; var rnd = new System.Random(m.name.GetHashCode());
        var par = Enumerable.Range(0, p.Length).ToArray();
        int F(int x) { while (par[x] != x) { par[x] = par[par[x]]; x = par[x]; } return x; }
        var tris = Enumerable.Range(0, m.subMeshCount).Select(s => m.GetTriangles(s)).ToArray();
        foreach (var ids in tris) for (int k = 0; k < ids.Length; k += 3) { par[F(ids[k])] = F(ids[k + 1]); par[F(ids[k + 1])] = F(ids[k + 2]); }
        float grow = 1f / Mathf.Sqrt(keep);
        for (int s = 0; s < tris.Length; s++)
        {
            var ids = tris[s]; var pieces = ids.Select(F).Distinct().ToArray();
            if (pieces.Length < minPieces) continue;
            var box = new Dictionary<int, Bounds>(); foreach (var i in ids) { int f = F(i); if (box.TryGetValue(f, out var b)) b.Encapsulate(p[i]); else b = new Bounds(p[i], Vector3.zero); box[f] = b; }
            var large = new HashSet<int>(pieces.Where(c => box[c].size.magnitude > maxSize));
            var kept = new HashSet<int>(large); foreach (var c in pieces) if (rnd.NextDouble() < keep) kept.Add(c);
            var verts = ids.Distinct().Where(i => kept.Contains(F(i))).ToArray();
            foreach (var g in verts.GroupBy(F).Where(g => !large.Contains(g.Key))) { var c = Vector3.zero; foreach (var i in g) c += p[i]; c /= g.Count(); foreach (var i in g) p[i] = c + (p[i] - c) * grow; }
            var o = new List<int>(); for (int k = 0; k < ids.Length; k += 3) if (kept.Contains(F(ids[k]))) { o.Add(ids[k]); o.Add(ids[k + 1]); o.Add(ids[k + 2]); }
            tris[s] = o.ToArray();
        }
        return Pack(m, p, tris);
    }

    /// A mesh with m's attributes at positions p and these triangles, without the vertices nobody uses.
    static Mesh Pack(Mesh m, Vector3[] p, int[][] tris)
    {
        var map = new Dictionary<int, int>(); var src = new List<int>();
        foreach (var ids in tris) for (int k = 0; k < ids.Length; k++) { if (!map.TryGetValue(ids[k], out int j)) { map[ids[k]] = j = src.Count; src.Add(ids[k]); } ids[k] = j; }
        var n = m.normals; var t = m.tangents; var uv = m.uv;
        var r = new Mesh { name = m.name, indexFormat = src.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        r.vertices = src.Select(i => p[i]).ToArray(); r.normals = src.Select(i => n[i]).ToArray(); r.tangents = src.Select(i => t[i]).ToArray(); r.uv = src.Select(i => uv[i]).ToArray();
        r.subMeshCount = tris.Length; for (int s = 0; s < tris.Length; s++) r.SetTriangles(tris[s], s, false);
        r.bounds = m.bounds;
        return r;
    }

    /// Fewer vertices on the same leaves: folds away the vertex whose removal moves the surface and its outline least, until `keep` of them are left.
    /// Vertices only ever merge into an existing neighbour, so positions, normals and texture coordinates stay ones the mesh had.
    /// Only for meshes of many-vertex leaves: where most leaves are a triangle or two (the near carpets), reaching `keep` ruins the few large pieces.
    public static Mesh Simplify(Mesh m, float keep)
    {
        var p = m.vertices; var tris = Enumerable.Range(0, m.subMeshCount).Select(s => m.GetTriangles(s)).ToArray();
        var all = new List<int[]>(); var sub = new List<int>(); var of = Enumerable.Range(0, p.Length).Select(_ => new HashSet<int>()).ToArray();
        for (int s = 0; s < tris.Length; s++) for (int k = 0; k < tris[s].Length; k += 3) { var t = new[] { tris[s][k], tris[s][k + 1], tris[s][k + 2] }; foreach (int i in t) of[i].Add(all.Count); all.Add(t); sub.Add(s); }
        var q = new Matrix4x4[p.Length];
        void Plane(int i, Vector3 n, Vector3 at, float w)
        {
            var v = new Vector4(n.x, n.y, n.z, -Vector3.Dot(n, at));
            for (int r = 0; r < 4; r++) for (int c = 0; c < 4; c++) q[i][r, c] += w * v[r] * v[c];
        }
        var edges = new Dictionary<(int, int), int>();
        foreach (var t in all) for (int k = 0; k < 3; k++) { int a = t[k], b = t[(k + 1) % 3]; var e = a < b ? (a, b) : (b, a); edges[e] = edges.TryGetValue(e, out int c) ? c + 1 : 1; }
        foreach (var t in all)
        {
            var n = Vector3.Cross(p[t[1]] - p[t[0]], p[t[2]] - p[t[0]]); float area = n.magnitude; if (area < 1e-12f) continue; n /= area;
            foreach (int i in t) Plane(i, n, p[i], area);
            for (int k = 0; k < 3; k++)
            {
                int a = t[k], b = t[(k + 1) % 3]; if (edges[a < b ? (a, b) : (b, a)] != 1) continue;   // the leaf's outline: a wall along it
                var d = p[b] - p[a]; var w = Vector3.Cross(d, n).normalized; Plane(a, w, p[a], d.sqrMagnitude); Plane(b, w, p[a], d.sqrMagnitude);
            }
        }
        float Cost(int from, int to) { Vector4 v = p[to]; v.w = 1; var u = q[from] * v; return Vector4.Dot(v, u); }
        bool Flips(int from, int to)
        {
            foreach (int f in of[from])
            {
                var t = all[f]; if (t.Contains(to)) continue;
                Vector3 A(int i) => p[i]; Vector3 B(int i) => p[i == from ? to : i];
                var n0 = Vector3.Cross(A(t[1]) - A(t[0]), A(t[2]) - A(t[0])); var n1 = Vector3.Cross(B(t[1]) - B(t[0]), B(t[2]) - B(t[0]));
                if (Vector3.Dot(n0.normalized, n1.normalized) < 0.3f) return true;
            }
            return false;
        }
        var heap = new SortedSet<(float, int, int)>(); var best = new Dictionary<int, (float, int, int)>();
        void Push(int i)
        {
            if (best.TryGetValue(i, out var old)) { heap.Remove(old); best.Remove(i); }
            var res = (float.MaxValue, i, -1);
            if (of[i].Count == 1 && all[of[i].First()].All(j => of[j].Count == 1)) return;   // a leaf's last triangle stays
            foreach (int j in of[i].SelectMany(f => all[f]).Distinct()) if (j != i) { float c = Cost(i, j); if (c < res.Item1 && !Flips(i, j)) res = (c, i, j); }
            if (res.Item3 >= 0) { heap.Add(res); best[i] = res; }
        }
        int live = of.Count(x => x.Count > 0), goal = Mathf.RoundToInt(live * keep);
        for (int i = 0; i < p.Length; i++) if (of[i].Count > 0) Push(i);
        while (live > goal && heap.Count > 0)
        {
            var (_, from, to) = heap.Min; heap.Remove(heap.Min); best.Remove(from);
            foreach (int f in of[from].ToArray())
            {
                var t = all[f];
                if (t.Contains(to)) { foreach (int i in t) of[i].Remove(f); all[f] = null; }
                else { t[System.Array.IndexOf(t, from)] = to; of[to].Add(f); }
            }
            of[from].Clear(); live--;
            for (int r = 0; r < 4; r++) for (int c = 0; c < 4; c++) q[to][r, c] += q[from][r, c];
            foreach (int i in of[to].SelectMany(f => all[f]).Append(to).Distinct().ToArray()) if (of[i].Count > 0) Push(i);
        }
        return Pack(m, p, Enumerable.Range(0, tris.Length).Select(s => Enumerable.Range(0, all.Count).Where(f => all[f] != null && sub[f] == s).SelectMany(f => all[f]).ToArray()).ToArray());
    }

    /// Test copies for the profile build's "alt:" drill, in Assets/_PerfAlt/<tag> (not committed).
    public static string MakeAlt(string tag, string root, System.Func<Mesh, int, Mesh> make)
    {
        string dir = "Assets/_PerfAlt/" + tag; Directory.CreateDirectory(dir);
        var r = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().First(g => g.name == root);
        var done = new HashSet<Mesh>(); long a = 0, b = 0; int same = 0;
        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var mf in r.GetComponentsInChildren<MeshFilter>(true))
            {
                var m = mf.sharedMesh; if (m == null || !m.isReadable || !done.Add(m)) continue;
                int lod = m.name.Contains("_LOD") ? m.name[m.name.IndexOf("_LOD") + 4] - '0' : -1;
                var o = make(m, lod); if (o == null) { same++; continue; }
                a += m.vertexCount; b += o.vertexCount; o.UploadMeshData(false);
                AssetDatabase.CreateAsset(o, dir + "/" + AltName(m) + ".asset");
            }
        }
        finally { AssetDatabase.StopAssetEditing(); }
        return $"{tag}: {done.Count - same} meshes made, {same} left, vertices {a} -> {b}";
    }
    public static string AltName(Mesh m) { AssetDatabase.TryGetGUIDAndLocalFileIdentifier(m, out string guid, out long id); return m.name.Replace('/', '_') + "_" + guid.Substring(0, 8) + "_" + (id & 0xffffff); }
}
