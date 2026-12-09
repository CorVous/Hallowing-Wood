using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-04 18:26Z "place 3 carts around the map": R9CartFleet stood carts 2 and 3 beside the first (by the camp).
// Cart 2 goes to the bus stop, cart 3 (the firewood cart, its CartWood rounds riding with it) to the river bridge:
// the nearest flat open spot (R9CartFleet.Stand / Clear) within 25 m of each teleport spot, heading kept. The handle
// is re-placed at the grip. Idempotent: a cart already within 30 m of its target stays. Does not save.
public static class R9CartSpread
{
    static readonly (string cart, string handle, string near)[] Moves = {
        ("PH_wagon_2", "PH_wagon_handle_2", "LightsKit/TeleportSpots/Bus stop"),
        ("PH_wagon_3", "PH_wagon_handle_3", "LightsKit/TeleportSpots/River bridge") };

    public static string Apply()
    {
        var log = new List<string>();
        foreach (var m in Moves)
        {
            var spot = GameObject.Find(m.near);
            var cc = Object.FindObjectsOfType<CampCart>(true).FirstOrDefault(c => c.cart != null && c.cart.name == m.cart);
            if (spot == null || cc == null) { log.Add($"WARNING {m.cart}: missing cart or {m.near}"); continue; }
            var root = cc.cart; var handle = cc.transform;
            Vector3 tgt = spot.transform.position;
            if (new Vector2(root.position.x - tgt.x, root.position.z - tgt.z).magnitude < 30f) { log.Add($"{m.cart}: already near {spot.name}"); continue; }
            var own = root.GetComponentsInChildren<Collider>(true).Concat(handle.GetComponentsInChildren<Collider>(true)).ToArray();
            // cargo riding along: firewood whose middle sits over the bed
            var cargo = new List<Transform>();
            var wood = GameObject.Find("Woodcutting/Firewood/" + R9CartFleet.WoodHolder);
            if (wood != null) foreach (Transform t in wood.transform) { var l = root.InverseTransformPoint(t.position); if (Mathf.Abs(l.x) < 0.8f && l.z > -1.2f && l.z < 1.6f && l.y > -0.6f && l.y < 1.2f) cargo.Add(t); }
            var cargoL = cargo.Select(t => (t, root.InverseTransformPoint(t.position), Quaternion.Inverse(root.rotation) * t.rotation)).ToList();
            var cargoCols = cargo.SelectMany(t => t.GetComponentsInChildren<Collider>(true)).ToArray();
            var ownAll = own.Concat(cargoCols).ToArray();
            Vector3 fwd = root.forward; fwd.y = 0; fwd.Normalize();
            Vector3 oldPos = root.position; Quaternion oldRot = root.rotation;
            var tries = new List<Vector3>();
            for (float r = 4f; r <= 25f; r += 1.5f) for (int a = 0; a < 24; a++) { float th = a * Mathf.PI * 2f / 24f; tries.Add(tgt + new Vector3(Mathf.Cos(th), 0, Mathf.Sin(th)) * r); }
            var others = Object.FindObjectsOfType<CampCart>(true).Where(c => c != cc && c.cart != null).Select(c => c.cart.position).ToList();
            bool done = false; string why = "";
            foreach (var p in tries)
            {
                if (R9Place.InWater(p.x, p.z)) continue;
                if (others.Any(q => new Vector2(q.x - p.x, q.z - p.z).magnitude < 3f)) continue;
                // the cargo moves with the cart while testing (so it never blocks its own cart)
                if (!R9CartFleet.Stand(root, cc, p, fwd, ownAll, out why)) continue;
                foreach (var (t, lp, lr) in cargoL) t.SetPositionAndRotation(root.TransformPoint(lp), root.rotation * lr);
                Physics.SyncTransforms();
                if (!R9CartFleet.Clear(root, ownAll, out why)) continue;
                done = true; break;
            }
            if (!done)
            {
                root.SetPositionAndRotation(oldPos, oldRot);
                foreach (var (t, lp, lr) in cargoL) t.SetPositionAndRotation(root.TransformPoint(lp), root.rotation * lr);
                log.Add($"WARNING {m.cart}: no flat open spot within 25 m of {spot.name} (last: {why}): left where it was");
                continue;
            }
            foreach (var (t, lp, lr) in cargoL) { var rb = t.GetComponent<Rigidbody>(); if (rb != null) { rb.position = t.position; rb.rotation = t.rotation; } EditorUtility.SetDirty(t); }
            handle.SetPositionAndRotation(root.TransformPoint(cc.gripLocal), root.rotation);
            EditorUtility.SetDirty(root); EditorUtility.SetDirty(handle);
            log.Add($"{m.cart}: moved to ({root.position.x:F1}, {root.position.y:F2}, {root.position.z:F1}), {Vector3.Distance(new Vector3(root.position.x, 0, root.position.z), new Vector3(tgt.x, 0, tgt.z)):F1} m from {spot.name}; {cargo.Count} firewood sets rode along");
        }
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        return "[R9CartSpread] " + string.Join("\n  ", log);
    }
}
