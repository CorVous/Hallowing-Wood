using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

// 12-05 perf: every root world-space Canvas gets a CanvasNear (on only within 20 m of the local player). Idempotent.
public static class R10CanvasNear
{
    public static string Apply()
    {
        int n = 0, made = 0;
        foreach (var c in Object.FindObjectsOfType<Canvas>(true))
        {
            if (!c.isRootCanvas || c.renderMode != RenderMode.WorldSpace) continue;
            var cn = c.GetComponent<CanvasNear>();
            if (cn == null) { cn = c.gameObject.AddUdonSharpComponent<CanvasNear>(); made++; }
            cn.canvas = c; cn.near = 20f;
            // r10b: its direct children too, but only on boards with a scroll mask (RectMask2D keeps clipping otherwise)
            bool masked = c.GetComponentsInChildren<UnityEngine.UI.RectMask2D>(true).Length > 0;
            // 12-06: only the children that hold a scroll mask (the headings and buttons stay up between 7 and 20 m)
            cn.parts = masked ? c.transform.Cast<Transform>().Where(t => t.GetComponentsInChildren<UnityEngine.UI.RectMask2D>(true).Length > 0).Select(t => t.gameObject).ToArray() : new GameObject[0];
            cn.partsNear = masked ? 7f : 20f;   // 12-06: a scroll list's clipping only while you stand at the board
            // 12-10: the board material (R9BoardFog), put back on every Graphic after the client's load-time swap; only
            // on boards drawn with it (all of their Graphics are, R9BoardFog does whole boards)
            var bm = AssetDatabase.LoadAssetAtPath<Material>(R9BoardFog.MatPath);
            cn.boardMat = c.GetComponentsInChildren<UnityEngine.UI.Graphic>(true).Any(g => g.material == bm) ? bm : null;
            UdonSharpEditorUtility.CopyProxyToUdon(cn); EditorUtility.SetDirty(cn); n++;
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        return $"CanvasNear on {n} world-space boards ({made} new); children switched on masked boards";
    }
}
