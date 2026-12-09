using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-04 19:22Z "that's too much wood for cart 3": keep Keep of the CartWood firewood sets (the first by name), switch
// the rest off (not deleted: the fire manager's and watch lists keep their entries). Idempotent. Does not save.
public static class R9CartWoodTrim
{
    public static int Keep = 4;
    public static string Apply()
    {
        var wood = GameObject.Find("Woodcutting/Firewood/" + R9CartFleet.WoodHolder);
        if (wood == null) return "[R9CartWoodTrim] no CartWood";
        var sets = wood.transform.Cast<Transform>().OrderBy(t => t.name).ToList();
        int off = 0;
        for (int i = 0; i < sets.Count; i++)
        {
            bool on = i < Keep;
            if (sets[i].gameObject.activeSelf != on) { sets[i].gameObject.SetActive(on); off++; }
        }
        EditorSceneManager.MarkSceneDirty(wood.scene);
        return $"[R9CartWoodTrim] {sets.Count} sets, {Mathf.Min(Keep, sets.Count)} kept on, {off} changed";
    }
}
