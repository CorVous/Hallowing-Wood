using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-02 VR note #12: "make sure, especially near the lake, that the roots actually touch the ground".
// Each fir has six root flares (loose parts of the bark mesh, ~80 vertices each) that run from the trunk ~2 m up down
// to tips 0.33 m under the tree's origin and 3.5-5.3 m out (x the tree's 0.84-1.3 scale: up to 6.9 m). Trees were
// placed by the ground height at the trunk minus 0.15 m: on flat ground every tip is buried, but on a bank (the lake
// shore falls up to ~0.26 m per metre, more where the shore berm meets the basin) a downhill tip ends 1 m+ above the
// ground. Sink() lowers the tree until every root has at least one point at or under the ground (a root lying in the
// air is what reads as floating; the trunk going a little deeper on the uphill side does not show). Trees stay upright.
// Roots are found per tree mesh: the bark submesh of LOD0 split into connected parts (vertices welded by position);
// a root is a part with 30+ distinct points whose top is under 3 m (the trunk is one part 26-34 m tall, branches are
// 9-10-point parts). With no roots found, the bark under 0.5 m stands in (as one part).
// SinkOpenScene() (menu) does the same for the trees of an already built scene, against its terrain: run it on the
// final VRC scene so trees match the terrain as it ends up (buildings' carving included). Only lowers, so a second run
// changes nothing.
public static class CampsiteTreeSeat
{
    const float MaxDrop = 2.5f, Sink = 0.04f;
    static readonly Dictionary<Mesh, List<Vector3[]>> cache = new Dictionary<Mesh, List<Vector3[]>>();
    public static void ClearCache() => cache.Clear();

    // roots of a tree instance, each a few low points, in the tree root's space without its scale
    static List<Vector3[]> Roots(Transform tree)
    {
        var lg = tree.GetComponent<LODGroup>();
        var rs = lg != null && lg.lodCount > 0 ? lg.GetLODs()[0].renderers : tree.GetComponentsInChildren<Renderer>();
        foreach (var r in rs)
        {
            var mf = r != null ? r.GetComponent<MeshFilter>() : null; if (mf == null || mf.sharedMesh == null) continue;
            var mesh = mf.sharedMesh;
            if (cache.TryGetValue(mesh, out var got)) return got;
            var res = new List<Vector3[]>();
            // mesh space -> tree space, unscaled (the cache is shared by every instance and scale)
            var m = Matrix4x4.Scale(tree.localScale) * tree.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            var vs = mesh.vertices;
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var mat = s < r.sharedMaterials.Length ? r.sharedMaterials[s] : null;
                if (!(r.name.Contains("bark") || (mat != null && mat.name.Contains("bark")))) continue;
                var tri = mesh.GetTriangles(s);
                // weld by position (1 mm), then union the welded points along the triangles
                var id = new Dictionary<Vector3Int, int>(); var pos = new List<Vector3>(); var vid = new Dictionary<int, int>();
                int W(int i)
                {
                    if (vid.TryGetValue(i, out int w)) return w;
                    var p = m.MultiplyPoint3x4(vs[i]); var k = Vector3Int.RoundToInt(p * 1000f);
                    if (!id.TryGetValue(k, out w)) { w = pos.Count; id[k] = w; pos.Add(p); }
                    vid[i] = w; return w;
                }
                for (int i = 0; i < tri.Length; i++) W(tri[i]);
                var par = Enumerable.Range(0, pos.Count).ToArray();
                int F(int a) { while (par[a] != a) { par[a] = par[par[a]]; a = par[a]; } return a; }
                for (int i = 0; i < tri.Length; i += 3)
                {
                    int a = F(vid[tri[i]]), b = F(vid[tri[i + 1]]), c = F(vid[tri[i + 2]]);
                    par[b] = a; par[F(c)] = a;
                }
                foreach (var part in Enumerable.Range(0, pos.Count).GroupBy(F))
                {
                    var ps = part.Select(i => pos[i]).ToList();
                    float lo = ps.Min(p => p.y), hi = ps.Max(p => p.y);
                    if (ps.Count < 30 || hi > 3f || lo > 0.3f) continue;
                    // the low end of the root (within 0.6 m of its tip), at most 16 points spread along it
                    var low = ps.Where(p => p.y < lo + 0.6f).OrderBy(p => new Vector2(p.x, p.z).sqrMagnitude).ToList();
                    if (low.Count > 16) { float st = low.Count / 16f; low = Enumerable.Range(0, 16).Select(i => low[(int)(i * st)]).ToList(); }
                    res.Add(low.ToArray());
                }
                if (res.Count == 0 && pos.Count > 0)   // no separate roots: the bark near the ground
                {
                    float lo = pos.Min(p => p.y);
                    var low = pos.Where(p => p.y < Mathf.Max(lo + 0.3f, 0.5f)).ToList();
                    if (low.Count > 48) { float st = low.Count / 48f; low = Enumerable.Range(0, 48).Select(i => low[(int)(i * st)]).ToList(); }
                    res.Add(low.ToArray());
                }
            }
            cache[mesh] = res;
            return res;
        }
        return new List<Vector3[]>();
    }

    // lowers the tree so every root touches the ground; returns how far it went down
    public static float SinkTree(Transform tree, System.Func<float, float, float> ground)
    {
        var roots = Roots(tree); if (roots.Count == 0) return 0;
        var m = Matrix4x4.TRS(tree.position, tree.rotation, tree.lossyScale);
        float need = float.MinValue;
        foreach (var root in roots)
        {
            float best = float.MaxValue;   // the root's lowest point over the ground (negative: under)
            foreach (var p in root) { var w = m.MultiplyPoint3x4(p); best = Mathf.Min(best, w.y - ground(w.x, w.z)); }
            need = Mathf.Max(need, best);
        }
        float drop = Mathf.Clamp(need + Sink, 0f, MaxDrop);
        if (drop > 0) tree.position -= Vector3.up * drop;
        return drop;
    }

    // menu / final scene: every tree under Forest (not the big tree, which seats itself, nor the LOD line-up) on the terrain
    [MenuItem("Campsite/Sink tree roots onto the terrain (open scene)")]
    public static void SinkOpenScene()
    {
        var forest = GameObject.Find("Forest");
        var terrain = Terrain.activeTerrain != null ? Terrain.activeTerrain : Object.FindObjectOfType<Terrain>();
        if (forest == null || terrain == null) { Debug.LogWarning("[Campsite] tree roots: no Forest or no terrain in the open scene"); return; }
        float G(float x, float z) => terrain.SampleHeight(new Vector3(x, 0, z)) + terrain.transform.position.y;
        ClearCache();
        int n = 0, moved = 0, lake = 0; float worst = 0;
        foreach (Transform t in forest.transform)
        {
            if (t.name == "BigTree" || t.position.x > 1000 || t.GetComponent<LODGroup>() == null) continue;
            n++;
            float d = SinkTree(t, G);
            if (d > 0.01f)
            {
                moved++; worst = Mathf.Max(worst, d);
                if (CampsiteLayout.LakeE(t.position.x, t.position.z) < 1.5f) lake++;
                if (PrefabUtility.IsPartOfPrefabInstance(t)) PrefabUtility.RecordPrefabInstancePropertyModifications(t);
                EditorUtility.SetDirty(t);
            }
        }
        if (moved > 0) EditorSceneManager.MarkSceneDirty(forest.scene);
        Debug.Log($"[Campsite] tree roots: {moved} of {n} trees lowered (deepest {worst:F2} m, {lake} by the lake) so every root touches the terrain");
    }

    // the same, measured only: how many trees still have a root in the air (for checks; changes nothing)
    public static string Audit(System.Func<float, float, float> ground)
    {
        var forest = GameObject.Find("Forest"); if (forest == null) return "no Forest";
        int n = 0, floating = 0; float worst = 0; var at = Vector3.zero;
        foreach (Transform t in forest.transform)
        {
            if (t.name == "BigTree" || t.position.x > 1000 || t.GetComponent<LODGroup>() == null) continue;
            n++;
            var m = Matrix4x4.TRS(t.position, t.rotation, t.lossyScale); float need = float.MinValue;
            foreach (var root in Roots(t)) { float best = float.MaxValue; foreach (var p in root) { var w = m.MultiplyPoint3x4(p); best = Mathf.Min(best, w.y - ground(w.x, w.z)); } need = Mathf.Max(need, best); }
            if (need > 0.03f) { floating++; if (need > worst) { worst = need; at = t.position; } }
        }
        return $"{floating} of {n} trees with a root over the ground (worst {worst:F2} m at {at})";
    }
}
