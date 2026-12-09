using System.Collections.Generic;
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// r33 #12 (Cor's VR test 12-04, 1:05-1:49), in place on the open scene; idempotent; does not save.
//  Volume   VolumeKit/VolumeBoard: the "Just for you, kept for your next visit" line goes; every row's slider starts in
//           the middle (0.5) and reads "50%": with the r33 CampVolume the middle is the sounds exactly as mixed, the
//           left half quieter, the right half up to twice as loud. (CampVolume sets the sliders again at Start from its
//           own levels; this only makes the scene agree, so nothing flashes "100%" on join.)
//  Credits  CreditsBoard: the "Thank you to everyone who shared the work this campsite is built from." line goes (its
//           text is emptied and the object switched off, so a later R9Counsel rebuild, which copies the scene's text,
//           keeps it gone); the cards' view and the scroll bar move up into its room (60 mm taller).
// Needs the r33 CampVolume.cs (CampVolume.Default) compiled.
public static class R9VolumeMid
{
    const float OldTop = 166f, NewTop = 106f;

    [MenuItem("Campsite/Patches/R9VolumeMid (volume sliders in the middle, no hint / thanks lines)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        var log = new List<string>();
        var scene = EditorSceneManager.GetActiveScene();
        var roots = scene.GetRootGameObjects();

        // ---- volume board
        var kit = roots.FirstOrDefault(g => g.name == "VolumeKit");
        var ui = kit != null ? kit.transform.Find("VolumeBoard/UI") : null;
        if (ui == null) log.Add("WARNING no VolumeKit/VolumeBoard/UI: volume board not touched");
        else
        {
            var hint = ui.Find("hint");
            if (hint != null) { Object.DestroyImmediate(hint.gameObject); log.Add("volume: hint line removed"); }
            else log.Add("volume: no hint line (removed before)");
            int n = 0;
            foreach (var row in ui.GetComponentsInChildren<CampVolumeRow>(true))
            {
                UdonSharpEditorUtility.CopyUdonToProxy(row);
                if (row.slider != null && Mathf.Abs(row.slider.value - CampVolume.Default) > 1e-4f)
                {
                    var so = new SerializedObject(row.slider);
                    so.FindProperty("m_Value").floatValue = CampVolume.Default;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    n++;
                }
                if (row.percent != null && row.percent.text != "50%") { row.percent.text = "50%"; EditorUtility.SetDirty(row.percent); }
            }
            log.Add($"volume: {n} slider(s) set to the middle ({CampVolume.Default}), percents 50%");
        }

        // ---- credits board
        var cr = roots.FirstOrDefault(g => g.name == CampCreditsBoard.Name);
        var cui = cr != null ? cr.transform.Find("UI") : null;
        if (cui == null) log.Add("WARNING no " + CampCreditsBoard.Name + "/UI: credits not touched");
        else
        {
            var th = cui.Find("thanks");
            if (th != null)
            {
                var t = th.GetComponent<Text>();
                if (t != null && t.text != "") { t.text = ""; EditorUtility.SetDirty(t); }
                if (th.gameObject.activeSelf) { th.gameObject.SetActive(false); log.Add("credits: thanks line emptied and switched off"); }
            }
            int moved = 0;
            foreach (var name in new[] { "view", "scrollbar" })
            {
                var rt = cui.Find(name) as RectTransform; if (rt == null) continue;
                if (Mathf.Abs(rt.anchoredPosition.y + OldTop) < 0.5f)
                {
                    rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, -NewTop);
                    rt.sizeDelta = new Vector2(rt.sizeDelta.x, rt.sizeDelta.y + (OldTop - NewTop));
                    EditorUtility.SetDirty(rt); moved++;
                }
            }
            log.Add(moved > 0 ? $"credits: {moved} (view, scroll bar) moved up {OldTop - NewTop} mm into the thanks line's room" : "credits: view already moved up");
        }

        EditorSceneManager.MarkSceneDirty(scene);
        string s = "[R9VolumeMid] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }
}
