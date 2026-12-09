using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

// 12-06 perf: every CampFloat gets an ItemFixedTick (switched off in the scene) that runs its water physics only while
// it is near the lake. Idempotent. Run after the first compile of ItemFixedTick (mkprog), then R33Query.Nid.
public static class R10FloatTick
{
    public static string Apply()
    {
        int n = 0, made = 0;
        foreach (var f in Object.FindObjectsOfType<CampFloat>(true))
        {
            var t = f.GetComponent<ItemFixedTick>();
            if (t == null) { t = f.gameObject.AddUdonSharpComponent<ItemFixedTick>(); made++; }
            t.target = f; UdonSharpEditorUtility.CopyProxyToUdon(t);
            UdonSharpEditorUtility.GetBackingUdonBehaviour(t).enabled = false; t.enabled = false;
            f.fixedTick = t; UdonSharpEditorUtility.CopyProxyToUdon(f);
            EditorUtility.SetDirty(f); EditorUtility.SetDirty(t); n++;
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        return $"float ticks: {n} floats, {made} new";
    }
}
