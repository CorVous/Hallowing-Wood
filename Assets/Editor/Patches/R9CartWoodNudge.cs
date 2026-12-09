using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// After R9CartWoodMessy: the two logs lay against the cart's front board, the half log over its edge. Slide both
// 0.35 m toward the back of the bed (once: marked by the half log's name).
public static class R9CartWoodNudge
{
    public static string Apply()
    {
        var wood = GameObject.Find("Woodcutting/Firewood/" + R9CartFleet.WoodHolder);
        var cc = Object.FindObjectsOfType<CampCart>(true).FirstOrDefault(c => c.cart != null && c.cart.name == "PH_wagon_3");
        var half = wood != null ? wood.transform.Find("CartHalf") : null;
        if (cc == null || half == null) return "[R9CartWoodNudge] nothing to do";
        var set = wood.transform.Cast<Transform>().Where(t => t.gameObject.activeSelf && t.name != "CartHalf").OrderBy(t => t.name).First();
        Vector3 fwd = cc.cart.forward; fwd.y = 0; fwd.Normalize();
        Vector3 d = -fwd * 0.35f;
        set.position += d; half.position += d;
        foreach (var rb in set.GetComponentsInChildren<Rigidbody>(true).Concat(half.GetComponentsInChildren<Rigidbody>(true))) { rb.position = rb.transform.position; EditorUtility.SetDirty(rb); }
        EditorUtility.SetDirty(set); EditorUtility.SetDirty(half);
        EditorSceneManager.MarkSceneDirty(wood.scene);
        return "[R9CartWoodNudge] both logs moved 0.35 m toward the back of the bed";
    }
}
