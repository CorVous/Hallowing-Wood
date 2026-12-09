using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-03: the pier cabin's model came with its own metal wall lamps; hang the camp's Poly Haven wooden lantern there
// instead. Hides the model's lamp parts (Cylinder119_*, Cylinder120_*) and puts a wooden_lantern_01 where each hung.
// In place, idempotent, does not save.
public static class R7CabinLanterns
{
    [MenuItem("Campsite/Patches/R7CabinLanterns")]
    public static string Apply()
    {
        var cab = GameObject.Find("BuildingsKit/PierCabin"); if (cab == null) return "[R7CabinLanterns] no PierCabin";
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Campsite/Generated/wooden_lantern_01.prefab");
        if (prefab == null) return "[R7CabinLanterns] no wooden_lantern_01 prefab";
        var root = cab.transform.Find("R7Lanterns"); if (root == null) { root = new GameObject("R7Lanterns").transform; root.SetParent(cab.transform, false); }
        var log = new List<string>();
        foreach (var key in new[] { "Cylinder119_", "Cylinder120_" })
        {
            var parts = cab.GetComponentsInChildren<Renderer>(true).Where(r => r.name.StartsWith(key)).ToList();
            if (parts.Count == 0) continue;
            var b = parts[0].bounds; foreach (var r in parts) b.Encapsulate(r.bounds);
            foreach (var r in parts) r.gameObject.SetActive(false);
            string name = "wooden_lantern_" + key.TrimEnd('_');
            var old = root.Find(name); if (old != null) Object.DestroyImmediate(old.gameObject);
            var g = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root); g.name = name;
            g.transform.rotation = Quaternion.Euler(0, cab.transform.eulerAngles.y, 0);
            // same height as the old lamp, bottom where its bottom was, centred where it hung
            var gr = g.GetComponentsInChildren<Renderer>(true); var gb = gr[0].bounds; foreach (var r in gr) gb.Encapsulate(r.bounds);
            float s = b.size.y / Mathf.Max(0.01f, gb.size.y);
            g.transform.localScale = g.transform.localScale * s;
            gr = g.GetComponentsInChildren<Renderer>(true); gb = gr[0].bounds; foreach (var r in gr) gb.Encapsulate(r.bounds);
            g.transform.position += new Vector3(b.center.x - gb.center.x, b.min.y - gb.min.y, b.center.z - gb.center.z);
            foreach (var lg in g.GetComponentsInChildren<LODGroup>(true)) { lg.fadeMode = LODFadeMode.None; lg.animateCrossFading = false; }
            GameObjectUtility.SetStaticEditorFlags(g, StaticEditorFlags.BatchingStatic);
            log.Add($"{key}: {parts.Count} lamp parts hidden, wooden lantern x{s:F2} at {b.center}");
        }
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        return "[R7CabinLanterns] " + string.Join("; ", log);
    }
}
