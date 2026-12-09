using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

// 12-06 (Cor: one item sync script): firewood, sticks and pine cones move onto ItemSync like every other item. Each
// WoodPiece gets an ItemSync (wired to WoodPiece.sync); its ItemTickLate (the old remote hand-follow) goes, and so do
// the WoodChunks (Woodcutting/WoodChunks): R10ItemSync then puts the pieces into ItemChunks with the rest. Idempotent.
// Run R10ItemSync and R33Query.Nid after.
public static class R10WoodItemSync
{
    public static string Apply()
    {
        int added = 0, ticks = 0, n = 0;
        var wc = GameObject.Find("Woodcutting");
        var old = wc != null ? wc.transform.Find("WoodChunks") : null;
        if (old != null) Object.DestroyImmediate(old.gameObject);
        foreach (var w in Object.FindObjectsOfType<WoodPiece>(true))
        {
            var s = w.GetComponent<ItemSync>();
            if (s == null) { s = w.gameObject.AddUdonSharpComponent<ItemSync>(); added++; }
            w.sync = s;
            UdonSharpEditorUtility.CopyProxyToUdon(w); EditorUtility.SetDirty(w);
            foreach (var t in w.GetComponents<ItemTickLate>())
            {
                if (t.target != w) continue;
                var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(t);
                if (ub != null) Object.DestroyImmediate(ub, true);
                if (t != null) Object.DestroyImmediate(t, true);
                ticks++;
            }
            n++;
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        return $"wood on ItemSync: {n} pieces, {added} ItemSync added, {ticks} ItemTickLate removed, WoodChunks {(old != null ? "removed" : "absent")}";
    }
}
