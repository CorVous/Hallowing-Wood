using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 12-07 laptop perf, second half of R11FarCarpet. Mechanism: a fern clump's far level (its LOD1, 15k triangles for
// ~20 ferns) stayed on from ~25-50 m out to the clump's cull distance; at the far end a 5 m clump is a few dozen
// pixels wide and most of its frond triangles are smaller than a pixel. Measured (drill lodlevel:ForestFloor:last):
// 1.0-1.7 ms of GPU on the laptop at 1080p, Full.
// Change: a third level for the fern clumps in the ForestFloor ground cells. LOD1 (as it is) now ends at 1.6x the
// distance where it starts; past that, LOD2 = the clump's LOD1 with every other frond card, each grown 1.41x across (not in
// height, so the clump's outline over a rise stays as it was) about its base: the same leaf area per square metre seen
// from above, so the same green from far away, out to the old cull distance. Near and
// mid distances are untouched. New meshes fern_clump_<v>_LOD2.asset; the cells' other plants stay in every level.
// Idempotent (skips cells that already have three levels). Saves the scene.
// Run: Unity -batchmode -quit -projectPath ... -executeMethod R11FarFerns.Run
public static class R11FarFerns
{
    const string Dir = "Assets/Campsite/Generated/";
    const float Reach = 1.6f;   // LOD1 ends at this multiple of the distance where it begins
    const int Keep = 2; const float Grow = 1.41421356f;   // half the fronds at sqrt 2: same leaf area (they are nearer than the carpet's far level)

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        string r = Apply();
        EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        Debug.Log("[R11FarFerns] " + r);
    }

    public static string Apply()
    {
        // the far meshes
        var far = new Dictionary<Mesh, Mesh>();
        for (int v = 0; v < 16; v++)
        {
            var m1 = AssetDatabase.LoadAssetAtPath<Mesh>(Dir + "fern_clump_" + v + "_LOD1.asset");
            if (m1 == null) continue;
            string p = Dir + "fern_clump_" + v + "_LOD2.asset";
            var m2 = AssetDatabase.LoadAssetAtPath<Mesh>(p);
            if (m2 == null) { m2 = Object.Instantiate(m1); m2.name = "fern_clump_" + v + "_LOD2"; R11FarCarpet.Thin(m2, new Material[0], Keep, Grow, 1f); AssetDatabase.CreateAsset(m2, p); }
            far[m1] = m2;
        }
        var root = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == "ForestFloor");
        if (root == null) return "no ForestFloor";
        int cells = 0, added = 0, skipped = 0;
        foreach (var g in root.GetComponentsInChildren<LODGroup>(true))
        {
            var lods = g.GetLODs();
            if (lods.Length != 2) continue;
            var ferns = lods[1].renderers.Where(r => r != null && r.GetComponent<MeshFilter>() != null && far.ContainsKey(r.GetComponent<MeshFilter>().sharedMesh)).ToList();
            if (ferns.Count == 0) continue;
            float h0 = lods[0].screenRelativeTransitionHeight, h1 = lods[1].screenRelativeTransitionHeight;
            float mid = h0 / Reach;
            if (mid <= h1 * 1.2f) { skipped++; continue; }
            var lod2 = new List<Renderer>(lods[1].renderers.Where(r => r != null && !ferns.Contains(r)));
            foreach (var r in ferns)
            {
                var go = new GameObject("LOD2"); go.transform.SetParent(r.transform.parent, false);
                go.transform.localPosition = r.transform.localPosition; go.transform.localRotation = r.transform.localRotation; go.transform.localScale = r.transform.localScale;
                go.layer = r.gameObject.layer;
                GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(r.gameObject));
                go.AddComponent<MeshFilter>().sharedMesh = far[r.GetComponent<MeshFilter>().sharedMesh];
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = r.sharedMaterials; mr.shadowCastingMode = r.shadowCastingMode; mr.receiveShadows = r.receiveShadows;
                mr.lightProbeUsage = r.lightProbeUsage; mr.reflectionProbeUsage = r.reflectionProbeUsage;
                mr.allowOcclusionWhenDynamic = r.allowOcclusionWhenDynamic; mr.renderingLayerMask = r.renderingLayerMask;
                lod2.Add(mr); added++;
            }
            g.SetLODs(new[] { lods[0], new LOD(mid, lods[1].renderers), new LOD(h1, lod2.ToArray()) });
            cells++;
        }
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        string tris = string.Join(", ", far.Select(kv => kv.Key.name.Replace("fern_clump_", "") + " " + kv.Key.triangles.Length / 3 + "->" + kv.Value.triangles.Length / 3));
        return $"{cells} cells got a far fern level ({added} renderers), {skipped} too short to split; tris {tris}";
    }
}
