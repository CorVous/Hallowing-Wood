using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// r33 #6 (Cor's VR test 12-04, 0:50 and 9:17): "it kind of looks transparent" (the bus map board) and "the UI kind of
// disappears in the fog".
public static class R9BoardFog
{
    public const string MatPath = "Assets/Lights/Generated/ui_board_nofog.mat";
    public const int Queue = 3120;
    // 12-10 (Cor: "lots not visible on the boards, stuff disappears when toggles, and anything you scroll to isn't
    // rendered"): the VRChat client swaps every Graphic's UI/Default material for its own "Supersampled UI" one at run
    // time. In a local client (BoardProbe log) what was drawn at load kept queue 3120, but whatever first drew later
    // (a scroll list's rows scrolled in, a card switched on, the counselor's controls) got the swap's own queue 3000. A
    // world-space canvas draws its batches in render-queue order, so every 3000 piece went under the board's 3120 wood
    // background (still clickable, not visible). The board material now uses VRChat's Supersampled UI shader itself
    // (same properties, clip rect and stencil as UI/Default, the look the client gives every UI anyway), so the client
    // has nothing to swap and the whole board keeps one queue.
    public const string Ssui = "VRChat/Mobile/Worlds/Supersampled UI";

    [MenuItem("Campsite/Patches/R9BoardFog (boards drawn over the fog, opaque)")]
    static void Menu() { Debug.Log(Apply()); }

    public static Material Mat()
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        var sh = Shader.Find(Ssui) ?? Shader.Find("UI/Default");
        if (m == null)
        {
            if (sh == null) return null;
            m = new Material(sh) { name = "ui_board_nofog" };
            System.IO.Directory.CreateDirectory("Assets/Lights/Generated");
            AssetDatabase.CreateAsset(m, MatPath);
        }
        if (sh != null && m.shader != sh) m.shader = sh;
        if (m.renderQueue != Queue) { m.renderQueue = Queue; EditorUtility.SetDirty(m); }
        return m;
    }

    public static string Apply()
    {
        var log = new List<string>();
        var mat = Mat();
        if (mat == null) return "[R9BoardFog] no UI/Default shader: nothing done";
        var def = Canvas.GetDefaultCanvasMaterial();
        var scene = EditorSceneManager.GetActiveScene();
        int boards = 0, graphics = 0;
        foreach (var cv in Object.FindObjectsOfType<Canvas>(true))
        {
            if (cv.renderMode != RenderMode.WorldSpace || cv.gameObject.scene != scene) continue;
            if (cv.transform.parent != null && cv.transform.parent.GetComponentInParent<Canvas>() != null) continue;   // nested: its root does it
            var gs = cv.GetComponentsInChildren<Graphic>(true);
            var other = gs.FirstOrDefault(g =>
            {
                var m = g.material;   // Graphic.material: its own, else the default UI material
                if (m == null || m == def || m == mat) return false;
                var tx = g as Text;
                if (tx != null && tx.font != null && m == tx.font.material) return false;
                return true;
            });
            if (other != null) { log.Add($"left alone {PathOf(cv.transform)}: {PathOf(other.transform)} has its own material {other.material.name}"); continue; }
            int n = 0;
            foreach (var g in gs)
            {
                if (g.material == mat) continue;
                g.material = mat; EditorUtility.SetDirty(g); n++;
            }
            boards++; graphics += n;
        }
        EditorSceneManager.MarkSceneDirty(scene);
        AssetDatabase.SaveAssets();
        string s = $"[R9BoardFog] {boards} world-space boards draw with {MatPath} ({mat.shader.name}, queue {Queue}, after the fog's {3100}); {graphics} graphics changed this run"
                   + (log.Count > 0 ? "\n  " + string.Join("\n  ", log) : "");
        Debug.Log(s);
        return s;
    }

    static string PathOf(Transform t) { var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }
}
