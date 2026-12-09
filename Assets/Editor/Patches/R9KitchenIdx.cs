using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// r31 (Cor 12-04: lag once food or a pot is out): every CookFood / CookVessel gets its index in CookKitchen.foods /
// vessels (`kitchenIdx`), so the kitchen's list of foods and dishes that are out can be kept without a search per
// item at load. Run after anything that changes the kitchen's arrays (R9PoolCounts, R9Stage...). Idempotent.
// Does not save.
public static class R9KitchenIdx
{
    public static string Apply()
    {
        int nf = 0, nv = 0, stray = 0;
        foreach (var k in Object.FindObjectsOfType<CookKitchen>(true))
        {
            if (k.foods != null) for (int i = 0; i < k.foods.Length; i++) { var f = k.foods[i]; if (f == null) continue; if (f.kitchen != k) stray++; if (f.kitchenIdx != i) { f.kitchenIdx = i; UdonSharpEditorUtility.CopyProxyToUdon(f); EditorUtility.SetDirty(f); nf++; } }
            if (k.vessels != null) for (int i = 0; i < k.vessels.Length; i++) { var v = k.vessels[i]; if (v == null) continue; if (v.kitchen != k) stray++; if (v.kitchenIdx != i) { v.kitchenIdx = i; UdonSharpEditorUtility.CopyProxyToUdon(v); EditorUtility.SetDirty(v); nv++; } }
        }
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        return $"[R9KitchenIdx] {nf} foods and {nv} dishes given their kitchen index; {stray} point at another kitchen";
    }
}
