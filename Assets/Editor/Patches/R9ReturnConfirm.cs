using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Cor 12-04 (20:12 video 5:21): "put everything back should also have a confirm". Wires the board's ReturnAll row
// (Supply/Board/UI/ReturnAll) for ShackButton's two-press confirm: its sub line and its pill text. R9OneBoard does the
// same when it rebuilds the board. Idempotent. Does not save.
public static class R9ReturnConfirm
{
    public static string Apply()
    {
        var row = GameObject.Find("BuildingsKit/Woodshed/Supply/Board/UI/ReturnAll"); if (row == null) return "[R9ReturnConfirm] no ReturnAll row";
        var b = row.GetComponent<ShackButton>(); if (b == null) return "[R9ReturnConfirm] no ShackButton on the row";
        b.sub = row.transform.Find("sub")?.GetComponent<Text>();
        b.pill = row.transform.Find("go/text")?.GetComponent<Text>();
        UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b);
        EditorSceneManager.MarkSceneDirty(row.scene);
        return $"[R9ReturnConfirm] sub {(b.sub != null)} pill {(b.pill != null)}";
    }
}
