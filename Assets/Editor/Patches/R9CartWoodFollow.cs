using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// One-off after R9CartSpread (12-04): cart 3's firewood (Woodcutting/Firewood/CartWood) stayed where the cart stood
// before it moved (the sets' roots are not over the bed; their pieces are). Moves every set whose pieces lie within 3 m
// of the old pose by (new cart pose) * (old cart pose)^-1. Idempotent: nothing is near the old pose the second time.
public static class R9CartWoodFollow
{
    static readonly Vector3 OldPos = new Vector3(-93.924995f, 2.6171262f, 5.127533f);
    static readonly Quaternion OldRot = new Quaternion(-0.0027725997f, 0.99999607f, -0.0005146989f, 0.0000013833487f);

    public static string Apply()
    {
        var cc = Object.FindObjectsOfType<CampCart>(true).FirstOrDefault(c => c.cart != null && c.cart.name == "PH_wagon_3");
        var wood = GameObject.Find("Woodcutting/Firewood/" + R9CartFleet.WoodHolder);
        if (cc == null || wood == null) return "[R9CartWoodFollow] missing cart 3 or CartWood";
        var old = Matrix4x4.TRS(OldPos, OldRot.normalized, Vector3.one);
        var now = Matrix4x4.TRS(cc.cart.position, cc.cart.rotation, Vector3.one);
        var m = now * old.inverse; var mr = cc.cart.rotation * Quaternion.Inverse(OldRot.normalized);
        int moved = 0;
        foreach (Transform set in wood.transform)
        {
            var rs = set.GetComponentsInChildren<Renderer>(true); if (rs.Length == 0) continue;
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
            if (Vector3.Distance(b.center, OldPos) > 3f) continue;
            foreach (var t in set.GetComponentsInChildren<Rigidbody>(true).Select(r => r.transform).DefaultIfEmpty(set).Distinct().ToList())
            {
                t.SetPositionAndRotation(m.MultiplyPoint3x4(t.position), mr * t.rotation);
                var rb = t.GetComponent<Rigidbody>(); if (rb != null) { rb.position = t.position; rb.rotation = t.rotation; }
                EditorUtility.SetDirty(t);
            }
            moved++;
        }
        EditorSceneManager.MarkSceneDirty(wood.scene);
        return $"[R9CartWoodFollow] {moved} firewood sets moved onto cart 3 at {cc.cart.position:F1}";
    }
}
