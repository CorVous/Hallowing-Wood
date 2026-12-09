using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// r33 #15 (Cor's VR test 12-04, 3:05): "you should also add logs to the supply shack UI". A Firewood row on the shack
// board, 20 logs in a pool, like every other item. Edits the open scene in place; idempotent; does not save.
//  Logs   20 full working copies (R9Place.Clone + Register: FireManager's fuel arrays together, the ground watch) of a
//         forest half log (FireManager fuel kind 5: burns about 15 minutes, catches from a fire that is going), under
//         BuildingsKit/Woodshed/Supply/CampKit/Firewood, a VRCObjectPool. Each is a plain log: live, not split, not
//         choppable (no halves or quarters of its own to split into, so it can come and go through the pool), kinematic
//         and parked at y -50 until taken. (The sweep may log a WARNING that a forest round's splitInto holds the copied
//         half with unproven parallel siblings and was not extended: that is what we want.)
//  Spot   on top of the shack's firewood stack (Woodcutting/Firewood/ShackStack), lying along it, four places across it;
//         without the stack, on the floor by the Axe row's spot.
//  Row    "Firewood", "On the woodpile", n left, Take (ShackButton), added to Supply/Spawner and to the board's list;
//         then R9TentPicker lays the list out again (the staged R9TentPicker puts Firewood in the Fire group).
//  Spawn  WoodPiece syncs itself (no VRCObjectSync): the staged ShackSpawner makes a WoodPiece it hands out live, unsplit
//         and sends its pose (WoodPiece.Pushed). A burnt-up log (not live) still counts as out until "Put everything
//         back" returns it; it comes out fresh next time.
// Needs the staged ShackSpawner.cs compiled. Run R9BoardTheme and R9BoardFog after it.
public static class R9FirewoodPool
{
    const string PoolName = "Firewood";
    const int Count = 20;

    [MenuItem("Campsite/Patches/R9FirewoodPool (firewood on the supply board)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        R9Place.Begin();
        var log = R9Place.log;
        var supply = R9Place.Find("BuildingsKit/Woodshed/Supply");
        var kit = supply != null ? supply.Find("CampKit") : null;
        var sp = supply != null ? supply.Find("Spawner")?.GetComponent<ShackSpawner>() : null;
        var board = supply != null ? supply.Find("Board") : null;
        if (kit == null || sp == null || board == null) return "[R9FirewoodPool] missing Supply/CampKit, Supply/Spawner or Supply/Board: nothing done";
        var fm = Object.FindObjectsOfType<FireManager>(true).FirstOrDefault();
        if (fm == null) return "[R9FirewoodPool] no FireManager: nothing done";
        R9Place.Pull(fm);

        // ---- the pool and its logs
        var pt = kit.Find(PoolName); if (pt == null) { pt = new GameObject(PoolName).transform; pt.SetParent(kit, false); }
        var pool = pt.GetComponent<VRCObjectPool>(); if (pool == null) pool = pt.gameObject.AddComponent<VRCObjectPool>();
        var have = (pool.Pool ?? new GameObject[0]).Where(g => g != null).ToList();
        if (have.Count >= Count) log.Add($"pool {PoolName}: has {have.Count} logs already, left as it is");
        else
        {
            // the source: a forest half log (fuel kind 5), not in a pool
            WoodPiece src = null;
            for (int i = 0; i < (fm.fuel?.Length ?? 0) && src == null; i++)
            {
                if (fm.fuelKind == null || i >= fm.fuelKind.Length || fm.fuelKind[i] != 5) continue;
                var w = fm.fuelWood != null && i < fm.fuelWood.Length ? fm.fuelWood[i] : null;
                if (w == null || !w.name.StartsWith("log_half") || w.transform.parent == null || !w.transform.parent.name.StartsWith("FirewoodSet_")) continue;
                if (R9Place.Pooled(w.gameObject)) continue;
                src = w;
            }
            if (src == null) return R9Place.End("R9FirewoodPool") + "\n  WARNING no half log (fuel kind 5) to copy: nothing done";
            log.Add($"source: {R9Place.PathOf(src.transform)}");
            int lane = 0;
            for (int k = have.Count; k < Count; k++)
            {
                var g = R9Place.CloneOne(src.gameObject, pt, $"Firewood_{k + 1:00}");
                var at = new Vector3(pt.position.x + 52f + (lane++) * 0.5f, -50f, pt.position.z);
                g.transform.position = at;
                g.SetActive(true);
                foreach (Transform c in g.transform) c.gameObject.SetActive(true);
                foreach (var col in g.GetComponents<Collider>()) { col.enabled = true; EditorUtility.SetDirty(col); }
                var rb = g.GetComponent<Rigidbody>(); if (rb != null) { rb.isKinematic = true; rb.position = at; EditorUtility.SetDirty(rb); }
                var pk = g.GetComponent<VRCPickup>(); if (pk != null) { pk.pickupable = true; EditorUtility.SetDirty(pk); }
                var wp = g.GetComponent<WoodPiece>();
                R9Place.Pull(wp);
                wp.isLive = true; wp.isSplit = false; wp.choppable = false; wp.pooled = false;
                wp.splitInto = new WoodPiece[0]; wp.restOffset = new Vector3[0]; wp.restRotation = new Quaternion[0]; wp.kindling = new WoodPiece[0];
                wp.fire = fm;
                R9Place.Push(wp);
                have.Add(g);
            }
            R9Place.Register();
            pool.Pool = have.ToArray(); EditorUtility.SetDirty(pool);
            log.Add($"pool {PoolName}: {have.Count} logs");
        }

        // ---- the spot: on the shack's woodpile, the logs lying along it
        var spotsRoot = kit.Find("FirewoodSpots"); if (spotsRoot == null) { spotsRoot = new GameObject("FirewoodSpots").transform; spotsRoot.SetParent(kit, false); }
        var spot = spotsRoot.Find("spot_Firewood");
        Vector3 spread = Vector3.zero;
        if (spot == null)
        {
            spot = new GameObject("spot_Firewood").transform; spot.SetParent(spotsRoot, false);
            var stack = R9Place.Find("Woodcutting/Firewood/ShackStack");
            var rs = stack != null ? stack.GetComponentsInChildren<Renderer>(false).Where(r => r.enabled && !(r is ParticleSystemRenderer)).ToArray() : new Renderer[0];
            var w0 = have.Count > 0 ? have[0].GetComponent<WoodPiece>() : null;
            Vector3 lenLocal = w0 != null ? w0.lengthAxis : Vector3.forward;
            if (rs.Length > 0)
            {
                var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                // lying along the stack's long side, across its top
                var along = b.size.x >= b.size.z ? Vector3.right : Vector3.forward;
                var across = Vector3.Cross(Vector3.up, along);
                var rot = Quaternion.FromToRotation(lenLocal, along);
                spot.SetPositionAndRotation(new Vector3(b.center.x, b.max.y + 0.14f, b.center.z), rot);
                spread = Quaternion.Inverse(rot) * across * Mathf.Clamp(Mathf.Min(b.size.x, b.size.z) / 4.5f, 0.08f, 0.16f);
                log.Add($"spot: on the shack's woodpile at {spot.position:F2} (stack {b.size.x:F2} x {b.size.z:F2} m, top {b.max.y:F2})");
            }
            else
            {
                int ai = System.Array.FindIndex(sp.pools, p => p != null && p.name == "Axe");
                var axeSpot = ai >= 0 && sp.spots != null && ai < sp.spots.Length ? sp.spots[ai] : sp.transform;
                spot.SetPositionAndRotation(axeSpot.position + axeSpot.right * 0.6f + Vector3.up * 0.15f, Quaternion.FromToRotation(lenLocal, axeSpot.right));
                spread = Quaternion.Inverse(spot.rotation) * axeSpot.forward * 0.14f;
                log.Add("spot: WARNING no Woodcutting/Firewood/ShackStack: on the floor beside the Axe row's spot, check it");
            }
        }
        else log.Add($"spot: kept at {spot.position:F2}");

        // ---- the spawner's lists
        R9Place.Pull(sp);
        var P = sp.pools.ToList(); var S = sp.spots.ToList(); var D = (sp.spread ?? new Vector3[0]).ToList(); var C = (sp.counts ?? new Text[0]).ToList();
        while (D.Count < P.Count) D.Add(Vector3.zero); while (C.Count < P.Count) C.Add(null);
        int idx = P.IndexOf(pool);
        if (idx < 0) { P.Add(pool); S.Add(spot); D.Add(spread); C.Add(null); idx = P.Count - 1; }
        else { S[idx] = spot; if (spread != Vector3.zero) D[idx] = spread; }

        // ---- the row (as R9OneBoard makes one), then R9TentPicker lays the list out
        var content = board.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(t => t.name == "content");
        var model = content != null ? content.Cast<Transform>().Select(t => t as RectTransform).FirstOrDefault(t => t != null && t.name == "Item_Axe")
                                      ?? content.Cast<Transform>().Select(t => t as RectTransform).FirstOrDefault(t => t != null && t.name.StartsWith("Item_")) : null;
        if (content == null || model == null) log.Add("row: WARNING no list on the supply board: no row (the pool works; run R9OneBoard + R9TentPicker to get it)");
        else
        {
            var old = content.Find("Item_" + PoolName); if (old != null) Object.DestroyImmediate(old.gameObject);
            float colW = model.sizeDelta.x, rowH = model.sizeDelta.y;
            var b = CampUI.RowButton(content, "Item_" + PoolName, 0, 0, colW, rowH, CampUI.Row, CampUI.RowHover, CampUI.RowPress, 14);
            float lx = 20, textW = colW - lx - 236;
            var l = CampUI.Label(b.transform, "label", lx, 6, textW, 38, "Firewood", 25, CampUI.Ink, true);
            l.verticalOverflow = VerticalWrapMode.Truncate; l.resizeTextForBestFit = true; l.resizeTextMinSize = 15; l.resizeTextMaxSize = 25;
            var s = CampUI.Label(b.transform, "sub", lx, 44, textW, 28, "On the woodpile", 17, CampUI.Muted, false);
            s.verticalOverflow = VerticalWrapMode.Truncate; s.resizeTextForBestFit = true; s.resizeTextMinSize = 12; s.resizeTextMaxSize = 17;
            var count = CampUI.Label(b.transform, "count", colW - 224, 0, 112, rowH, Count + " left", 18, CampUI.Muted, false, TextAnchor.MiddleRight);
            var go = CampUI.Rounded(b.transform, "go", colW - 100, (rowH - 44) / 2, 88, 44, CampUI.Go, 22).transform;
            CampUI.Label(go, "text", 0, 0, 88, 44, "Take", 20, Color.white, true, TextAnchor.MiddleCenter);
            var sb = b.gameObject.AddUdonSharpComponent<ShackButton>();
            sb.spawner = sp; sb.index = idx;
            UdonSharpEditorUtility.CopyProxyToUdon(sb);
            UnityEventTools.AddStringPersistentListener(b.onClick, UdonSharpEditorUtility.GetBackingUdonBehaviour(sb).SendCustomEvent, "_Click");
            foreach (var rr in b.GetComponentsInChildren<Renderer>(true)) rr.shadowCastingMode = ShadowCastingMode.Off;
            C[idx] = count;
            log.Add($"row: Firewood (pool index {idx}) on the supply board");
        }
        sp.pools = P.ToArray(); sp.spots = S.ToArray(); sp.spread = D.ToArray(); sp.counts = C.ToArray();
        R9Place.Push(sp);
        if (content != null) log.Add(R9TentPicker.Apply());
        return R9Place.End("R9FirewoodPool");
    }
}
