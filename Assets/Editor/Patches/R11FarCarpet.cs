using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// 12-07 laptop perf (Cor: "find where to keep optimizing for weaker hardware"; RTX 3060 Laptop, desktop 1080p, Full).
// Mechanism: the carpet patches' far level (LOD2, ~107-229 m) still drew 18-20k triangles per 8 m patch. A patch there
// is ~50 px wide, so most of those leaf triangles are smaller than a pixel: the GPU pays per triangle, not per pixel.
// Measured (profiler drill lodlevel:CarpetPatches:last): ~1.3-1.5 ms of GPU at bus seat, bus stop and camp, the same
// at 720p and 1080p.
// Change: LOD2 keeps one leaf card in four (moss mounds all kept, as before) and grows each kept card 2x about its own
// base, so the leaf area per square metre, and so the green coverage seen from far away, stays as it was. Only the
// eight shared carpet_*_LOD2 meshes change (same assets and GUIDs); LOD0/LOD1, the scene and the cells are untouched.
// Idempotent: a mesh already thinned (LOD2 under 30% of its LOD1) is left alone.
// Run: Unity -batchmode -quit -projectPath ... -executeMethod R11FarCarpet.Run
public static class R11FarCarpet
{
    const string Dir = "Assets/Campsite/Generated/";
    const int Keep = 4; const float Grow = 2f;   // area x4 for a quarter of the cards

    public static void Run() { Debug.Log("[R11FarCarpet] " + Apply()); }

    public static string Apply()
    {
        var log = new List<string>();
        foreach (var fam in new[] { "shade", "open" })
            for (int v = 0; v < 4; v++)
            {
                string n = "carpet_" + fam + "_" + v;
                var m2 = AssetDatabase.LoadAssetAtPath<Mesh>(Dir + n + "_LOD2.asset");
                var m1 = AssetDatabase.LoadAssetAtPath<Mesh>(Dir + n + "_LOD1.asset");
                var pf = AssetDatabase.LoadAssetAtPath<GameObject>(Dir + n + ".prefab");
                if (m2 == null || m1 == null || pf == null) { log.Add(n + ": missing"); continue; }
                long t1 = Tris(m1), t2 = Tris(m2);
                if (t2 < t1 * 0.3) { log.Add(n + ": already thinned (" + t2 + " tris)"); continue; }
                var lods = pf.GetComponent<LODGroup>().GetLODs();
                var mats = lods[2].renderers[0].sharedMaterials;
                Thin(m2, mats);
                log.Add(n + ": " + t2 + " -> " + Tris(m2) + " tris");
            }
        AssetDatabase.SaveAssets();
        return string.Join("; ", log);
    }

    static long Tris(Mesh m) { long t = 0; for (int s = 0; s < m.subMeshCount; s++) t += m.GetIndexCount(s) / 3; return t; }

    // keeps every Keep-th connected piece (leaf card) of each submesh, grown Grow x about its base; submeshes whose
    // material is a moss mound keep everything (R11FarFerns uses it too)
    public static void Thin(Mesh m, Material[] mats) { Thin(m, mats, Keep, Grow, Grow); }
    // growY: the vertical growth (R11FarFerns keeps the fronds' height, so their silhouette over a rise stays as it was)
    public static void Thin(Mesh m, Material[] mats, int keep, float grow, float growY)
    {
        var pos = m.vertices; var nrm = m.normals; var tan = m.tangents; var col = m.colors32;
        var uvs = new List<List<Vector4>>();
        for (int c = 0; c < 4; c++) { var l = new List<Vector4>(); m.GetUVs(c, l); uvs.Add(l); }
        var outPos = new List<Vector3>(); var outN = new List<Vector3>(); var outT = new List<Vector4>(); var outC = new List<Color32>();
        var outUv = Enumerable.Range(0, 4).Select(_ => new List<Vector4>()).ToList();
        var outIdx = new List<int[]>();
        for (int s = 0; s < m.subMeshCount; s++)
        {
            var idx = m.GetIndices(s);
            bool keepAll = s < mats.Length && mats[s] != null && mats[s].name.Contains("moss_mound");
            // connected components (each leaf card or plant piece) by union-find over the triangles
            var parent = new Dictionary<int, int>();
            int Find(int a) { while (parent[a] != a) { parent[a] = parent[parent[a]]; a = parent[a]; } return a; }
            foreach (int i in idx) if (!parent.ContainsKey(i)) parent[i] = i;
            for (int t = 0; t < idx.Length; t += 3) { int a = Find(idx[t]), b = Find(idx[t + 1]), c = Find(idx[t + 2]); parent[b] = a; parent[Find(c)] = a; }
            // components in the order they first appear (the combine order), every Keep-th kept
            var order = new List<int>(); var seen = new HashSet<int>();
            for (int t = 0; t < idx.Length; t += 3) { int r = Find(idx[t]); if (seen.Add(r)) order.Add(r); }
            var kept = new HashSet<int>(); for (int k = 0; k < order.Count; k++) if (keepAll || k % keep == 0) kept.Add(order[k]);
            // each kept component's pivot: its centre in x/z, its lowest point in y (the card stays on the ground)
            var lo = new Dictionary<int, Vector3>(); var hi = new Dictionary<int, Vector3>();
            foreach (int key in parent.Keys.ToArray())
            {
                int r = Find(key); if (!kept.Contains(r)) continue;
                var p = pos[key];
                lo[r] = lo.TryGetValue(r, out var a) ? Vector3.Min(a, p) : p; hi[r] = hi.TryGetValue(r, out var b) ? Vector3.Max(b, p) : p;
            }
            var remap = new Dictionary<int, int>(); var tris = new List<int>();
            for (int t = 0; t < idx.Length; t += 3)
            {
                int r = Find(idx[t]); if (!kept.Contains(r)) continue;
                for (int e = 0; e < 3; e++)
                {
                    int i = idx[t + e];
                    if (!remap.TryGetValue(i, out int j))
                    {
                        j = outPos.Count; remap[i] = j;
                        var pivot = new Vector3((lo[r].x + hi[r].x) * 0.5f, lo[r].y, (lo[r].z + hi[r].z) * 0.5f);
                        var dv = pos[i] - pivot;
                        outPos.Add(keepAll ? pos[i] : pivot + new Vector3(dv.x * grow, dv.y * growY, dv.z * grow));
                        if (nrm.Length > 0) outN.Add(nrm[i]); if (tan.Length > 0) outT.Add(tan[i]); if (col.Length > 0) outC.Add(col[i]);
                        for (int c = 0; c < 4; c++) if (uvs[c].Count > 0) outUv[c].Add(uvs[c][i]);
                    }
                    tris.Add(j);
                }
            }
            outIdx.Add(tris.ToArray());
        }
        string name = m.name;
        m.Clear(); m.name = name; m.indexFormat = IndexFormat.UInt32;
        m.SetVertices(outPos);
        if (outN.Count > 0) m.SetNormals(outN); if (outT.Count > 0) m.SetTangents(outT); if (outC.Count > 0) m.SetColors(outC);
        for (int c = 0; c < 4; c++) if (outUv[c].Count > 0) m.SetUVs(c, outUv[c]);
        m.subMeshCount = outIdx.Count;
        for (int s = 0; s < outIdx.Count; s++) m.SetTriangles(outIdx[s], s, false);
        m.RecalculateBounds();
        EditorUtility.SetDirty(m);
    }
}
