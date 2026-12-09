using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-04: "Cart is still tilted 90 degrees down, look at it, can only see 2 wheels". The wagon model under
// Placeholders/PH_wagon stood on its nose: its long axis (the bed and shafts, 2.5 m) pointed down the cart's -Y, not
// along +Z toward the handle (the FBX came in Z-up). The model turns -90 degrees about the cart's X axis, round the
// axle (the cart's origin, where the wheels are), so the bed lies along +Z with the shafts toward the handle. Only the
// model moves; the wheels are its children and stay on the axle. Idempotent: it turns only while the model's long
// axis is vertical. Does not save.
public static class R9CartUpright
{
    public static string Apply()
    {
        var cart = GameObject.Find("Placeholders/PH_wagon"); if (cart == null) return "[R9CartUpright] no PH_wagon";
        var m = cart.transform.Find("wagon_model"); if (m == null) return "[R9CartUpright] no wagon_model";
        Bounds Local()
        {
            var rs = m.GetComponentsInChildren<MeshRenderer>(true);
            var b = new Bounds(cart.transform.InverseTransformPoint(rs[0].bounds.center), Vector3.zero);
            foreach (var r in rs) { var w = r.bounds; for (int i = 0; i < 8; i++) b.Encapsulate(cart.transform.InverseTransformPoint(new Vector3((i & 1) == 0 ? w.min.x : w.max.x, (i & 2) == 0 ? w.min.y : w.max.y, (i & 4) == 0 ? w.min.z : w.max.z))); }
            return b;
        }
        var before = Local();
        if (before.size.y <= before.size.z) return $"[R9CartUpright] already lying along Z (cart-space size {before.size:F2})";
        var rx = Quaternion.Euler(-90f, 0f, 0f);
        m.localRotation = rx * m.localRotation;
        m.localPosition = rx * m.localPosition;
        EditorUtility.SetDirty(m);
        var after = Local();
        // the shafts must point toward the handle (+Z): if the bed went the other way, turn it round
        if (after.center.z < 0f) { var ry = Quaternion.Euler(0f, 180f, 0f); m.localRotation = ry * m.localRotation; m.localPosition = ry * m.localPosition; after = Local(); }
        EditorSceneManager.MarkSceneDirty(cart.scene);
        return $"[R9CartUpright] model turned upright: cart-space bounds {before.center:F2} {before.size:F2} -> {after.center:F2} {after.size:F2}";
    }
}
