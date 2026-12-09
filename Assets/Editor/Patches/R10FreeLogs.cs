using System.Linq;
using UnityEditor;
using UnityEngine;

// Cor 12-06: "eliminate all the free sitting fire logs ... ones that aren't associated with a location". The generic
// firewood sets around camp (Woodcutting/Firewood/FirewoodSet_<n>, a round plus its split pieces) are switched off;
// the shack stack, the carts' wood and the cabins' piles stay (the sets beside chopping blocks go too). Switched off rather than deleted, so the fire kit's and
// the ground watchdog's lists keep valid references (an inactive set runs and syncs nothing). Idempotent.
public static class R10FreeLogs
{
    public static string Apply()
    {
        var fw = GameObject.Find("Woodcutting/Firewood");
        if (fw == null) return "no Woodcutting/Firewood";
        // Cor 12-06: "We don't need chopping block ones" either: every generic set goes
        var sets = fw.transform.Cast<Transform>().Where(t => System.Text.RegularExpressions.Regex.IsMatch(t.name, @"^FirewoodSet_\d+$")).ToArray();
        foreach (var t in sets) { t.gameObject.SetActive(false); EditorUtility.SetDirty(t.gameObject); }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(fw.scene);
        return "free firewood sets switched off: " + string.Join(", ", sets.Select(t => t.name));
    }
}
