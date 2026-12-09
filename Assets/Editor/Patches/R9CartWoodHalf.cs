using System.Linq;
using UdonSharp;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;

// Cor 12-04 20:07Z "reduce the wood on the cart to one and a half": cart 3 keeps one whole firewood set (R9CartWoodTrim,
// Keep 1) and gets one loose half log beside it (a copy of a forest half log made like R9FirewoodPool's: live, not split,
// not choppable, on the fire manager's lists), standing on end on the planks. Idempotent. Does not save.
public static class R9CartWoodHalf
{
    public static string Apply()
    {
        R9CartWoodTrim.Keep = 1;
        var trim = R9CartWoodTrim.Apply();
        var wood = GameObject.Find("Woodcutting/Firewood/" + R9CartFleet.WoodHolder);
        var cc = Object.FindObjectsOfType<CampCart>(true).FirstOrDefault(c => c.cart != null && c.cart.name == "PH_wagon_3");
        if (wood == null || cc == null) return trim + "\n[R9CartWoodHalf] missing CartWood or cart 3";
        if (wood.transform.Find("CartHalf") != null) return trim + "\n[R9CartWoodHalf] the half log is there already";
        var kept = wood.transform.Cast<Transform>().Where(t => t.gameObject.activeSelf && t.name != "CartHalf").OrderBy(t => t.name).FirstOrDefault();
        if (kept == null) return trim + "\n[R9CartWoodHalf] no set left on the cart";
        var round = kept.GetComponentsInChildren<WoodPiece>(true).FirstOrDefault(w => w.name.StartsWith("log_round"));
        var half = kept.GetComponentsInChildren<WoodPiece>(true).FirstOrDefault(w => w.name.StartsWith("log_half"));
        if (round == null || half == null) return trim + "\n[R9CartWoodHalf] the kept set has no round / half";
        R9Place.Begin();
        var fm = Object.FindObjectOfType<FireManager>(true);
        var g = R9Place.CloneOne(half.gameObject, wood.transform, "CartHalf");
        g.SetActive(true);
        foreach (Transform c in g.transform) c.gameObject.SetActive(true);
        foreach (var col in g.GetComponents<Collider>()) { col.enabled = true; EditorUtility.SetDirty(col); }
        var rr = round.GetComponentsInChildren<Renderer>(true); var rb0 = rr[0].bounds; foreach (var r in rr) rb0.Encapsulate(r.bounds);
        g.transform.rotation = round.transform.rotation;
        var hr = g.GetComponentsInChildren<Renderer>(true); var hb = hr[0].bounds; foreach (var r in hr) hb.Encapsulate(r.bounds);
        Vector3 side = cc.cart.right; side.y = 0; side.Normalize();
        Vector3 at = new Vector3(rb0.center.x, 0, rb0.center.z) + side * (rb0.extents.x + hb.extents.x + 0.04f);
        float lift = rb0.min.y - hb.min.y + 0.01f;
        g.transform.position = new Vector3(at.x, g.transform.position.y + lift, at.z) + (g.transform.position - hb.center) * 0f;
        // put the bounds centre over `at`
        var hb2 = g.GetComponentsInChildren<Renderer>(true).Select(r => r.bounds).Aggregate((a, b) => { a.Encapsulate(b); return a; });
        g.transform.position += new Vector3(at.x - hb2.center.x, 0, at.z - hb2.center.z);
        var rb = g.GetComponent<Rigidbody>(); if (rb != null) { rb.isKinematic = false; rb.position = g.transform.position; rb.rotation = g.transform.rotation; EditorUtility.SetDirty(rb); }
        var pk = g.GetComponent<VRCPickup>(); if (pk != null) { pk.pickupable = true; EditorUtility.SetDirty(pk); }
        var wp = g.GetComponent<WoodPiece>();
        R9Place.Pull(wp);
        wp.isLive = true; wp.isSplit = false; wp.choppable = false; wp.pooled = false;
        wp.splitInto = new WoodPiece[0]; wp.restOffset = new Vector3[0]; wp.restRotation = new Quaternion[0]; wp.kindling = new WoodPiece[0];
        if (fm != null) wp.fire = fm;
        R9Place.Push(wp);
        R9Place.Register();
        EditorSceneManager.MarkSceneDirty(wood.scene);
        return trim + "\n" + R9Place.End("R9CartWoodHalf") + $"\n  half log beside {kept.name}'s round at {g.transform.position:F2}";
    }
}
