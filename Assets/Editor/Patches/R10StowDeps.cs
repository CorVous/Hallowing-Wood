using System.Collections.Generic;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

// 12-05 perf (profiler census): every pooled item's hidden helpers (PoolDeps.deps: cut pieces, matches, sardines,
// sheets) were live at runtime although their item sat parked in its pool. ShackSpawner._StowIdleDeps switches the
// dormant ones off once the network has settled; this gives it the pairs (item, helper) and each helper's stowed
// position. Re-run after R9PoolDeps or any pool rebuild. Idempotent.
public static class R10StowDeps
{
    public static string Apply()
    {
        var spawner = GameObject.Find("BuildingsKit/Woodshed/Supply/Spawner")?.GetComponent<ShackSpawner>();
        if (spawner == null) return "no Supply/Spawner";
        var items = new List<GameObject>(); var deps = new List<GameObject>(); var home = new List<Vector3>();
        foreach (var pd in Object.FindObjectsOfType<PoolDeps>(true))
        {
            if (pd.deps == null) continue;
            foreach (var d in pd.deps)
            {
                if (d == null) continue;
                items.Add(pd.gameObject); deps.Add(d); home.Add(d.transform.position);
            }
        }
        spawner.depItems = items.ToArray(); spawner.depObjs = deps.ToArray(); spawner.depHome = home.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(spawner); EditorUtility.SetDirty(spawner);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(spawner.gameObject.scene);
        return $"stow pairs: {deps.Count} helpers of {new HashSet<GameObject>(items).Count} pooled items";
    }
}
