using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

// Cor 12-04 (VR playtest): "The great tree needs colliders ... give the tree roots and tree (minus the branches) mesh
// colliders." The big tree (Forest/BigTree, fir_big at x2, CampsiteBigTree) only had the trunk capsule of
// CampsiteTreeColliders, so players walked through its six buttress roots and the capsule stood off the bark between
// them. Its LOD0 mesh is merged (fir_big_LOD0_merged: submeshes bark, foliage, core), and the bark submesh holds the
// trunk, the roots and ~200 branches together. Measured in fir_big.fbx: the bark is 211 separate pieces: the trunk
// (one piece from the ground to the top), six roots (from 1.5 m under the origin) and the branches (15 vertices each,
// none starting lower than ~11 m). So: the bark's vertices are welded by position (the import splits them at UV seams),
// split into connected pieces, and the pieces that start below KeepBelow metres (tree-local, before the x2) are kept:
// trunk and roots. That becomes a collider-only mesh, Assets/Campsite/Generated/fir_big_bark_collider.asset (deleted and
// made again each run), on a child "bark_collider" (Environment layer 11, non-convex MeshCollider) of the LOD0 renderer,
// so it sits exactly on the drawn bark. The trunk capsule (trunk_collider) is switched off on this tree: the mesh is
// the real shape, the capsule stuck out of the bark between the roots. Every tree drawn with a fir_big mesh gets it.
// Idempotent (the child is made again). Does not save.
public static class R9BigTreeBark
{
    const string MeshPath = "Assets/Campsite/Generated/fir_big_bark_collider.asset";
    const string ChildName = "bark_collider";
    const float KeepBelow = 2f;        // tree-local metres: trunk from 0, roots from -1.5, branches from ~11 m

    public static string Apply()
    {
        R9Place.Begin();
        var log = R9Place.log;
        var forest = GameObject.Find("Forest");
        if (forest == null) { log.Add("no Forest in the open scene: nothing done"); return R9Place.End("R9BigTreeBark"); }
        var trees = new List<(Transform tree, MeshRenderer r)>();
        foreach (var lg in forest.GetComponentsInChildren<LODGroup>(true))
        {
            var lods = lg.GetLODs(); if (lods.Length == 0) continue;
            MeshRenderer r = null;
            foreach (var x in lods[0].renderers)
            {
                var mr = x as MeshRenderer; if (mr == null) continue;
                var mf = mr.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null && mf.sharedMesh.name.StartsWith("fir_big")) { r = mr; break; }
            }
            if (r != null || lg.name == "BigTree") trees.Add((lg.transform, r));
        }
        if (trees.Count == 0) { log.Add("no big tree (a fir_big LOD0 mesh) under Forest: nothing done"); return R9Place.End("R9BigTreeBark"); }

        Mesh col = null;
        foreach (var (tree, r) in trees)
        {
            if (r == null) { log.Add($"WARNING {tree.name}: no fir_big LOD0 renderer, skipped"); continue; }
            if (col == null)
            {
                col = Build(r, out string info);
                log.Add(info);
                if (col == null) break;
            }
            var old = r.transform.Find(ChildName); if (old != null) Object.DestroyImmediate(old.gameObject);
            var g = new GameObject(ChildName) { layer = R9Place.Environment };
            g.transform.SetParent(r.transform, false);
            var mc = g.AddComponent<MeshCollider>(); mc.sharedMesh = col; mc.convex = false;
            int caps = 0;
            foreach (Transform c in tree)
                if (c.name == CampsiteTreeColliders.ChildName) foreach (var cc in c.GetComponents<CapsuleCollider>()) { if (cc.enabled) { cc.enabled = false; EditorUtility.SetDirty(cc); } caps++; }
            var b = mc.bounds;
            log.Add($"{R9Place.PathOf(tree)}: {ChildName} on {r.name} (layer {g.layer}), world bounds {b.min:F1} .. {b.max:F1}; trunk capsule off ({caps})");
        }
        return R9Place.End("R9BigTreeBark");
    }

    // the trunk and roots of the bark submesh(es) as one welded mesh in the renderer's own space
    static Mesh Build(MeshRenderer r, out string info)
    {
        var src = r.GetComponent<MeshFilter>().sharedMesh;
        var vs = src.vertices;
        var tris = new List<int>();
        var mats = r.sharedMaterials;
        for (int i = 0; i < src.subMeshCount; i++)
        {
            var m = i < mats.Length ? mats[i] : null;
            if (m != null && m.name.Contains("bark")) tris.AddRange(src.GetTriangles(i));
        }
        if (tris.Count == 0) { info = $"WARNING {src.name}: no submesh with a bark material ({string.Join(", ", mats.Select(m => m != null ? m.name : "null"))}): no collider"; return null; }

        // weld by position (1 mm)
        var key = new Dictionary<Vector3Int, int>(); var weld = new int[vs.Length]; var pos = new List<Vector3>();
        for (int i = 0; i < vs.Length; i++)
        {
            var k = new Vector3Int(Mathf.RoundToInt(vs[i].x * 1000f), Mathf.RoundToInt(vs[i].y * 1000f), Mathf.RoundToInt(vs[i].z * 1000f));
            if (!key.TryGetValue(k, out int w)) { w = pos.Count; key[k] = w; pos.Add(vs[i]); }
            weld[i] = w;
        }
        // connected pieces (union-find over the bark triangles)
        var parent = Enumerable.Range(0, pos.Count).ToArray();
        int Find(int a) { while (parent[a] != a) { parent[a] = parent[parent[a]]; a = parent[a]; } return a; }
        void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[a] = b; }
        for (int t = 0; t < tris.Count; t += 3) { Union(weld[tris[t]], weld[tris[t + 1]]); Union(weld[tris[t]], weld[tris[t + 2]]); }
        var low = new Dictionary<int, float>(); var cnt = new Dictionary<int, int>();
        for (int t = 0; t < tris.Count; t++)
        {
            int w = weld[tris[t]], c = Find(w);
            low[c] = low.TryGetValue(c, out float y) ? Mathf.Min(y, pos[w].y) : pos[w].y;
        }
        var keep = new HashSet<int>(low.Where(kv => kv.Value < KeepBelow).Select(kv => kv.Key));

        var remap = new Dictionary<int, int>(); var outV = new List<Vector3>(); var outT = new List<int>();
        int dropped = 0;
        for (int t = 0; t < tris.Count; t += 3)
        {
            int a = weld[tris[t]], b = weld[tris[t + 1]], c = weld[tris[t + 2]];
            if (!keep.Contains(Find(a))) continue;
            if (a == b || b == c || a == c || Vector3.Cross(pos[b] - pos[a], pos[c] - pos[a]).sqrMagnitude < 1e-10f) { dropped++; continue; }
            foreach (int w in new[] { a, b, c })
            {
                if (!remap.TryGetValue(w, out int n)) { n = outV.Count; remap[w] = n; outV.Add(pos[w]); }
                outT.Add(n);
            }
        }
        if (outT.Count == 0) { info = $"WARNING {src.name}: no bark piece starts below {KeepBelow} m: no collider"; return null; }
        var mesh = new Mesh { name = "fir_big_bark_collider" };
        if (outV.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(outV); mesh.SetTriangles(outT, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
        if (AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath) != null) AssetDatabase.DeleteAsset(MeshPath);   // never written over (a stale copy stayed on the GPU / in the physics cache)
        AssetDatabase.CreateAsset(mesh, MeshPath);
        AssetDatabase.SaveAssets();
        var mb = mesh.bounds;
        info = $"{src.name}: bark {tris.Count / 3} tris in {low.Count} pieces; kept {keep.Count} starting below {KeepBelow} m (trunk + roots): {outT.Count / 3} tris, {outV.Count} verts"
             + $" ({dropped} degenerate dropped), local y {mb.min.y:F1} .. {mb.max.y:F1}, reach {Mathf.Max(mb.extents.x, mb.extents.z):F1} m -> {MeshPath}";
        return mesh;
    }
}
