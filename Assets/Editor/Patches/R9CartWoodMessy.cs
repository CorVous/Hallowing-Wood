using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-04 20:58Z "lay the logs down messily on the cart": cart 3's round (its whole FirewoodSet turned with it, so
// the split pieces stay in step) and the loose half log are tipped over onto their sides on the planks, at untidy
// angles, the half leaning across the round's end. Idempotent: a log already lying down is left. Does not save.
public static class R9CartWoodMessy
{
    public static string Apply()
    {
        var wood = GameObject.Find("Woodcutting/Firewood/" + R9CartFleet.WoodHolder);
        var cc = Object.FindObjectsOfType<CampCart>(true).FirstOrDefault(c => c.cart != null && c.cart.name == "PH_wagon_3");
        if (wood == null || cc == null) return "[R9CartWoodMessy] missing CartWood or cart 3";
        var set = wood.transform.Cast<Transform>().Where(t => t.gameObject.activeSelf && t.name != "CartHalf").OrderBy(t => t.name).FirstOrDefault();
        var half = wood.transform.Find("CartHalf");
        if (set == null || half == null) return "[R9CartWoodMessy] no set or no CartHalf";
        var round = set.GetComponentsInChildren<WoodPiece>(true).First(w => w.name.StartsWith("log_round")).transform;
        Bounds B(Transform t) { var rs = t.GetComponentsInChildren<Renderer>(false); var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); return b; }
        Vector3 fwd = cc.cart.forward; fwd.y = 0; fwd.Normalize(); Vector3 right = new Vector3(fwd.z, 0, -fwd.x);
        var rb = B(round);
        if (rb.size.y < Mathf.Max(rb.size.x, rb.size.z)) return "[R9CartWoodMessy] the logs are lying down already";
        float bed = rb.min.y;   // the round stands on the planks
        Vector3 bedMid = new Vector3(rb.center.x, bed, rb.center.z);

        // the round: tipped over toward the cart's back, its length across the bed at ~25 deg
        Vector3 c0 = rb.center;
        Quaternion tip = Quaternion.AngleAxis(25f, Vector3.up) * Quaternion.AngleAxis(88f, right);
        Undo.RecordObject(set, "messy");
        set.SetPositionAndRotation(c0 + tip * (set.position - c0), tip * set.rotation);
        rb = B(round);
        Vector3 roundAt = bedMid - fwd * 0.12f;
        set.position += new Vector3(roundAt.x - rb.center.x, bed + 0.005f - rb.min.y, roundAt.z - rb.center.z);
        rb = B(round);

        // the half: on its flat side, angled the other way, one end resting on the round
        var hb = B(half); Vector3 h0 = hb.center;
        Quaternion tipH = Quaternion.AngleAxis(-35f, Vector3.up) * Quaternion.AngleAxis(-86f, right) * Quaternion.AngleAxis(12f, fwd);
        half.SetPositionAndRotation(h0 + tipH * (half.position - h0), tipH * half.rotation);
        hb = B(half);
        Vector3 halfAt = bedMid + fwd * 0.22f + right * 0.1f;
        half.position += new Vector3(halfAt.x - hb.center.x, bed + 0.005f - hb.min.y, halfAt.z - hb.center.z);
        // lift the half's end that overlaps the round onto it (a few cm), so the pile looks thrown in, not placed
        hb = B(half);
        if (hb.Intersects(rb)) half.position += Vector3.up * Mathf.Max(0f, rb.max.y - hb.min.y) * 0.5f;
        foreach (var t in new[] { round, half })
        {
            var body = t.GetComponent<Rigidbody>(); if (body != null) { body.position = t.position; body.rotation = t.rotation; EditorUtility.SetDirty(body); }
            EditorUtility.SetDirty(t);
        }
        EditorUtility.SetDirty(set);
        EditorSceneManager.MarkSceneDirty(wood.scene);
        return $"[R9CartWoodMessy] round lying across the bed at {round.position:F2}, half log on its side at {half.position:F2} (bed {bed:F2})";
    }
}
