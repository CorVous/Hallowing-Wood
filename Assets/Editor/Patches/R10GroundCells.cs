using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Cor 12-05: "make the ground cover cheaper" (keep all of it). The profiler put ground cover at ~1 ms of CPU, spread
// over ~6,200 LOD groups that are culled and LOD-picked one by one every frame. This merges them per 24 m cell and per
// root (CarpetPatches, GroundCoverTall, ForestFloor's single plants): one LOD group per cell whose levels are the plants'
// own renderers (shared, GPU-instanced meshes, no new geometry in the build). Switch distances are each cell's median of
// its plants' own distances (so the look at every distance stays as it was). Colliders and everything else on the
// plants stay. ForestFloor's existing FloorCells are left alone. Idempotent (runs only on plants that still have their
// own LOD group).
public static class R10GroundCells
{
    const float C = 24f;
    const string Dir = "Assets/Campsite/Generated/GroundCells/";

    public static string Apply()
    {
        float k2 = 2f * Mathf.Tan(30f * Mathf.Deg2Rad);
        var log = new List<string>();
        long verts = 0; int cellsTotal = 0, groupsTotal = 0;
        foreach (var rootName in new[] { "CarpetPatches", "GroundCoverTall", "ForestFloor" })
        {
            var root = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == rootName);
            if (root == null) { log.Add(rootName + ": missing"); continue; }
            var groups = root.GetComponentsInChildren<LODGroup>(true)
                .Where(g => !g.name.StartsWith("floor_cell") && !g.name.StartsWith("gcell_") && g.GetComponentInParent<Transform>() != null
                            && !HasCellParent(g.transform) && g.lodCount >= 2)
                .ToArray();
            if (groups.Length == 0) { log.Add(rootName + ": nothing left to merge"); continue; }
            var cellRoot = new GameObject(rootName + "_Cells").transform; cellRoot.SetParent(root.transform, false);
            int cells = 0;
            foreach (var cell in groups.GroupBy(g => (Mathf.FloorToInt(g.transform.position.x / C), Mathf.FloorToInt(g.transform.position.z / C), g.lodCount)))
            {
                var arr = cell.ToArray();
                // each plant's own switch distances: d = size / (k2 * h)
                int levels = cell.Key.Item3;
                var dist = new float[levels];
                for (int li = 0; li < levels; li++)
                    dist[li] = Median(arr.Select(g => Size(g) / (k2 * Mathf.Max(0.0005f, g.GetLODs()[li].screenRelativeTransitionHeight))));
                var ctr = arr.Aggregate(Vector3.zero, (acc, g) => acc + g.transform.position) / arr.Length;
                var go = new GameObject($"gcell_{rootName}_{cell.Key.Item1}_{cell.Key.Item2}_{levels}");
                go.transform.SetParent(cellRoot, false); go.transform.position = ctr;
                go.layer = arr[0].gameObject.layer; go.isStatic = arr[0].gameObject.isStatic;
                var b = new Bounds(ctr, Vector3.zero); foreach (var g in arr) foreach (var r in g.GetComponentsInChildren<Renderer>()) b.Encapsulate(r.bounds);
                float size = Mathf.Max(b.size.x, b.size.y, b.size.z);
                var h = new float[levels];
                for (int li = 0; li < levels; li++) h[li] = Mathf.Clamp(size / (k2 * dist[li]), 0.0005f, 0.95f);
                for (int li = 1; li < levels; li++) if (h[li] >= h[li - 1]) h[li] = h[li - 1] * 0.8f;
                verts += Merge(arr, go.transform, go.name, h);
                cells++;
            }
            cellsTotal += cells; groupsTotal += groups.Length;
            log.Add($"{rootName}: {groups.Length} plants -> {cells} cells");
        }
        AssetDatabase.SaveAssets();
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        return string.Join("; ", log) + $"; total {groupsTotal} LOD groups -> {cellsTotal}; merged lower-LOD vertices {verts:N0}";
    }

    static bool HasCellParent(Transform t) { for (var p = t.parent; p != null; p = p.parent) if (p.name == "FloorCells" || p.name.EndsWith("_Cells")) return true; return false; }
    static float Size(LODGroup g) { var s = g.transform.lossyScale; return g.size * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z)); }
    static float Median(IEnumerable<float> v) { var a = v.OrderBy(x => x).ToArray(); return a.Length == 0 ? 1f : a[a.Length / 2]; }

    // r10b (the first try merged the lower levels into new meshes: 135 M vertices, 5 GB; thrown out): regroup only. The
    // cell's LOD level i is every plant's own level-i renderers (shared meshes, still GPU-instanced, no new geometry);
    // the plants' own LOD groups go. Returns 0 (no new vertices).
    static long Merge(LODGroup[] groups, Transform parent, string name, float[] h)
    {
        var lods = new List<LOD>();
        for (int li = 0; li < h.Length; li++)
        {
            var rs = new List<Renderer>();
            foreach (var g in groups)
            {
                if (PrefabUtility.IsPartOfPrefabInstance(g.gameObject)) PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(g.gameObject), PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                var ls = g.GetLODs(); if (ls.Length > li) rs.AddRange(ls[li].renderers.Where(r => r != null));
            }
            lods.Add(new LOD(h[li], rs.ToArray()));
        }
        foreach (var g in groups) Object.DestroyImmediate(g);
        var lg = parent.gameObject.AddComponent<LODGroup>(); lg.SetLODs(lods.ToArray()); lg.fadeMode = LODFadeMode.CrossFade; lg.animateCrossFading = true; lg.RecalculateBounds();
        return 0;
    }
}
