using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// 12-15 VR GPU pass: the ground cover's cost in VR is its vertices (clipping every plant pixel saved nothing, not drawing
// the plants saved 1.6 to 4.6 ms). Thin() makes a far level with a share of the leaves, each
// grown to keep the same covered area: the carpet LOD1 meshes were thinned to half in place (0.1 to 0.4 ms). Don't run it on
// them again. Smaller vertices (24 bytes in place of 48 to 60) were tried too and saved nothing.
public static class CampsiteMeshPack
{
    /// Keep about `keep` of the loose pieces (leaves) of each submesh with more than minPieces, grown by 1/sqrt(keep) around their middle.
    public static Mesh Thin(Mesh m, float keep, int minPieces = 200)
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
            var kept = new HashSet<int>(); foreach (var c in pieces) if (rnd.NextDouble() < keep) kept.Add(c);
            var verts = ids.Distinct().Where(i => kept.Contains(F(i))).ToArray();
            foreach (var g in verts.GroupBy(F)) { var c = Vector3.zero; foreach (var i in g) c += p[i]; c /= g.Count(); foreach (var i in g) p[i] = c + (p[i] - c) * grow; }
            var o = new List<int>(); for (int k = 0; k < ids.Length; k += 3) if (kept.Contains(F(ids[k]))) { o.Add(ids[k]); o.Add(ids[k + 1]); o.Add(ids[k + 2]); }
            tris[s] = o.ToArray();
        }
        // drop the vertices nobody uses
        var map = new Dictionary<int, int>(); var src = new List<int>();
        foreach (var ids in tris) for (int k = 0; k < ids.Length; k++) { if (!map.TryGetValue(ids[k], out int j)) { map[ids[k]] = j = src.Count; src.Add(ids[k]); } ids[k] = j; }
        var n = m.normals; var t = m.tangents; var uv = m.uv;
        var r = new Mesh { name = m.name, indexFormat = src.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        r.vertices = src.Select(i => p[i]).ToArray(); r.normals = src.Select(i => n[i]).ToArray(); r.tangents = src.Select(i => t[i]).ToArray(); r.uv = src.Select(i => uv[i]).ToArray();
        r.subMeshCount = tris.Length; for (int s = 0; s < tris.Length; s++) r.SetTriangles(tris[s], s, false);
        r.bounds = m.bounds;
        return r;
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
