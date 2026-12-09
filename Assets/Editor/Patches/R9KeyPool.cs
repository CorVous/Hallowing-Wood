using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Round 33 (Cor 12-04 thread): "make the key spawnable as well". A pool CabinKeys on the shack's spawner
// (BuildingsKit/Woodshed/Supply/CampKit/CabinKeys): one working copy of the fairy ring's key (run R9KeyDig first: the
// copy takes its fitted collider, bit and material), parked at y -50; R9PoolCounts makes it 20. Each copy is wired to
// the padlock (LoreKey.cabinLock = BuildingsKit/PierCabin/R7Lock's CabinLock, kept by R9PoolCounts' copies). The copy
// has no DigLoot (it is not lying in a pit) and a free rigidbody. A pooled copy that is not out is inactive: nothing
// syncs (VRCObjectSync off with it, LoreKey and HeldGhost sync nothing) and nothing runs. It joins the ground watch list.
// Its spot: on the shack's counter, one step past the mugs (Supply/Spots/spot_3) along the line of the counter spots,
// found by a ray down onto the counter; the key comes out lying flat along the counter, four places 4.5 cm apart.
// Board row: R9OneBoard's "Cabin key / On the counter" (group 0), R9TentPicker's group "Camp gear" (both r33 versions).
// Run order: R9KeyDig, this, R9PoolCounts, R9PoolDeps, R9OneBoard, R9TentPicker, R9BoardTheme. Idempotent. Does not save.
public static class R9KeyPool
{
    const string PoolName = "CabinKeys";

    [MenuItem("Campsite/Patches/R9KeyPool (cabin key on the shack board)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        var log = new List<string>();
        var shed = GameObject.Find("BuildingsKit/Woodshed"); if (shed == null) return "[R9KeyPool] no BuildingsKit/Woodshed";
        var supply = shed.transform.Find("Supply");
        var kit = supply != null ? supply.Find("CampKit") : null;
        var sp = supply != null ? supply.Find("Spawner")?.GetComponent<ShackSpawner>() : null;
        var ringKey = GameObject.Find("LoreKit/FairyRing")?.transform.Find("CabinKey");
        if (kit == null || sp == null) return "[R9KeyPool] missing Supply/CampKit or Supply/Spawner";
        if (ringKey == null) return "[R9KeyPool] no LoreKit/FairyRing/CabinKey to copy";
        UdonSharpEditorUtility.CopyUdonToProxy(sp);
        var lockC = Object.FindObjectsOfType<CabinLock>(true).FirstOrDefault();
        if (lockC == null) log.Add("WARNING no CabinLock in the scene: the keys open nothing");

        // ---- the pool and its first item
        var pt = kit.Find(PoolName); if (pt == null) { pt = new GameObject(PoolName).transform; pt.SetParent(kit, false); log.Add("made CampKit/" + PoolName); }
        var pool = pt.GetComponent<VRCObjectPool>(); if (pool == null) pool = pt.gameObject.AddComponent<VRCObjectPool>();
        if (pool.Pool == null || pool.Pool.Length == 0 || pool.Pool[0] == null)
        {
            var g = Object.Instantiate(ringKey.gameObject, pt); g.name = "CabinKey";
            g.SetActive(true);
            var at = new Vector3(pt.position.x + 52f, -50f, pt.position.z);
            g.transform.SetPositionAndRotation(at, Quaternion.identity);
            var loot = g.GetComponent<DigLoot>(); if (loot != null) UdonSharpEditorUtility.DestroyImmediate(loot);
            var rb = g.GetComponent<Rigidbody>(); if (rb != null) { rb.isKinematic = false; rb.useGravity = true; rb.position = at; rb.rotation = Quaternion.identity; }
            foreach (var u in g.GetComponentsInChildren<UdonSharpBehaviour>(true)) { UdonSharpEditorUtility.CopyProxyToUdon(u); EditorUtility.SetDirty(u); }
            pool.Pool = new[] { g }; EditorUtility.SetDirty(pool);
            log.Add("pooled a copy of the fairy ring's key (no DigLoot, rigidbody free)");
        }
        // every copy already in the pool (also after R9PoolCounts): lock, reach, rigidbody, watch list
        var watch = GameObject.Find(CampsiteInteract.WatchName)?.GetComponent<HeldGhost>();
        var wl = watch != null ? (watch.all ?? new HeldGhost[0]).Where(h => h != null).ToList() : null;
        int wired = 0, watched = 0;
        foreach (var g in pool.Pool)
        {
            if (g == null) continue;
            var lk = g.GetComponent<LoreKey>();
            if (lk != null)
            {
                UdonSharpEditorUtility.CopyUdonToProxy(lk);
                if (lockC != null) lk.cabinLock = lockC;
                if (lk.tip == null) lk.tip = g.transform.Find("tip");
                lk.reach = 0.14f; lk.useReach = 0.6f; lk.desktopReach = 1.6f;
                UdonSharpEditorUtility.CopyProxyToUdon(lk); EditorUtility.SetDirty(lk); wired++;
            }
            var pk = g.GetComponent<VRCPickup>(); if (pk != null) { pk.pickupable = true; pk.InteractionText = "Key"; pk.UseText = "Unlock"; EditorUtility.SetDirty(pk); }
            var hg = g.GetComponent<HeldGhost>();
            if (wl != null && hg != null && !wl.Contains(hg)) { wl.Add(hg); watched++; }
        }
        if (watch != null && watched > 0) { watch.all = wl.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch); EditorUtility.SetDirty(watch); }
        log.Add($"{pool.Pool.Length} key(s) in the pool, {wired} wired to {(lockC != null ? PathOf(lockC.transform) : "NOTHING")}, {watched} added to the ground watch");

        // ---- the spot on the counter
        var spots = supply.Find("Spots");
        var s0 = spots != null ? spots.Find("spot_0") : null; var s3 = spots != null ? spots.Find("spot_3") : null;
        var ksRoot = kit.Find("KeySpots"); if (ksRoot == null) { ksRoot = new GameObject("KeySpots").transform; ksRoot.SetParent(kit, false); }
        var spot = ksRoot.Find("spot_" + PoolName); if (spot == null) { spot = new GameObject("spot_" + PoolName).transform; spot.SetParent(ksRoot, false); }
        if (s0 != null && s3 != null)
        {
            var along = s3.position - s0.position; along.y = 0f;
            float stepLen = along.magnitude / 3f; along.Normalize();
            float counterY = Down(s3.position, out var cy) ? cy : float.NaN;
            Vector3 chosen = Vector3.zero; bool ok = false; string how = "";
            // one step past the mugs, then one step before the lanterns, then between the mugs and the flashlights
            var tries = new[] { (s3.position + along * stepLen, "past the mugs"), (s0.position - along * stepLen, "before the lanterns"), (s3.position - along * stepLen * 0.5f, "between the flashlights and the mugs") };
            foreach (var (p, what) in tries)
            {
                if (!Down(p, out float y)) continue;
                if (!float.IsNaN(counterY) && Mathf.Abs(y - counterY) > 0.06f) continue;   // off the counter's end (the floor, a shelf)
                chosen = new Vector3(p.x, y, p.z); ok = true; how = what; break;
            }
            if (!ok) { chosen = s3.position + along * stepLen * 0.5f; how = "WARNING no counter found by rays: half a step past the mugs at the mugs' spot height (check it in Play)"; }
            else chosen += Vector3.up * 0.03f;
            spot.SetPositionAndRotation(chosen, Quaternion.LookRotation(along, Vector3.up));
            log.Add($"spot {chosen:F2} on the counter, {how}" + (float.IsNaN(counterY) ? " (no surface found under the mugs' spot to compare)" : $" (counter top under the mugs {counterY:F2})"));
        }
        else log.Add("WARNING no Supply/Spots/spot_0 or spot_3: the key spot is at CampKit/KeySpots (move it onto the counter)");

        // ---- on the spawner
        var P = sp.pools.ToList(); var S = sp.spots.ToList(); var D = (sp.spread ?? new Vector3[0]).ToList(); var C = (sp.counts ?? new Text[0]).ToList();
        while (D.Count < P.Count) D.Add(Vector3.zero); while (C.Count < P.Count) C.Add(null);
        int i = P.IndexOf(pool);
        var spread = new Vector3(0.045f, 0f, 0f);   // across the counter (the spot's x), four keys side by side
        if (i < 0) { P.Add(pool); S.Add(spot); D.Add(spread); C.Add(null); log.Add($"spawner: pool {P.Count - 1} = {PoolName}"); }
        else { S[i] = spot; D[i] = spread; log.Add($"spawner: pool {i} = {PoolName} (kept)"); }
        sp.pools = P.ToArray(); sp.spots = S.ToArray(); sp.spread = D.ToArray(); sp.counts = C.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(sp); EditorUtility.SetDirty(sp);
        EditorSceneManager.MarkSceneDirty(shed.scene);
        return "[R9KeyPool] " + string.Join("\n  ", log);
    }

    // the first solid surface under p (not a pickup, not a trigger), from 0.4 m above it, at most 1.2 m down
    static bool Down(Vector3 p, out float y)
    {
        y = 0f; float best = 1e9f; bool hit = false;
        foreach (var h in Physics.RaycastAll(p + Vector3.up * 0.4f, Vector3.down, 1.2f, ~(1 << 13), QueryTriggerInteraction.Ignore))
        {
            if (h.collider.attachedRigidbody != null && !h.collider.attachedRigidbody.isKinematic) continue;
            if (h.distance < best) { best = h.distance; y = h.point.y; hit = true; }
        }
        return hit;
    }

    static string PathOf(Transform t) { var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }
}
