using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Round 33 cabin notes (Cor's VR test 12-04 09:28), edited in place on the open scene. Idempotent; does not save.
// Things that go are switched off (not deleted), so every list that holds them stays as it is.
//  3:05   "get rid of all the logs in the camp counselor little cabin": the Woodshed's log stack (R6Furnishings/logs).
//  16:02  "don't put any axes by the boarded up cabins" (the pier's stays): TrailCaretaker_1 / OldHut R31Axe off.
//  16:12  "less wood stored in these cabins": in each boarded cabin the decor log stack goes, and one of the two
//         firewood sets (Woodcutting/Firewood/FirewoodSet_R31_<hut>_1) is switched off.
//  17:04  "the tables in these cabins only have one chair": the second chair in each boarded cabin goes.
//  14:47  "this post by this cabin to not be there and have the bucket just hang off the side of it": the old hut's
//         bucket post goes; its hung bucket (LoreKit/DigSites/Dig_CabinBucket_OldHut) moves onto the hut's wall
//         (a ray from the post to the hut, the bucket's back on the wall), DigLoot homes moved with it.
//  23:24  "all the furniture in these shacks minus the shelf not collidable": every R6Furnishings piece but the
//         bookshelf goes to the Walkthrough layer (players walk through it; dropped things still land on it).
public static class R9CabinTidy
{
    const int Walkthrough = 17;
    static readonly string[] Boarded = { "TrailCaretaker_1", "OldHut" };
    static List<string> log;

    [MenuItem("Campsite/Patches/R9CabinTidy (r33: axes, wood, chairs, logs, bucket post, walk-through furniture)")]
    static void Menu() { Debug.Log(Apply()); }

    static void Off(Transform t, string why)
    {
        if (t == null) return;
        if (!t.gameObject.activeSelf) { log.Add($"{why}: {R9Place.PathOf(t)} already off"); return; }
        Undo.RecordObject(t.gameObject, "off"); t.gameObject.SetActive(false);
        log.Add($"{why}: {R9Place.PathOf(t)} off");
    }

    public static string Apply()
    {
        log = new List<string>();
        var kit = GameObject.Find("BuildingsKit");
        if (kit == null) return "[R9CabinTidy] no BuildingsKit";

        Off(kit.transform.Find("Woodshed/R6Furnishings/logs"), "counselor shed logs");

        foreach (var hn in Boarded)
        {
            var hut = kit.transform.Find(hn); if (hut == null) { log.Add(hn + ": missing"); continue; }
            Off(hut.Find("R31Axe"), hn + " axe");
            Off(hut.Find("R6Furnishings/logs"), hn + " log stack");
            var chairs = hut.Find("R6Furnishings")?.Cast<Transform>().Where(c => c.name == "chair").ToList() ?? new List<Transform>();
            if (chairs.Count > 1)
            {
                // keep the chair nearest the table
                var table = hut.Find("R6Furnishings/table");
                var keep = table != null ? chairs.OrderBy(c => Vector3.Distance(c.position, table.position)).First() : chairs[0];
                foreach (var c in chairs) if (c != keep) Off(c, hn + " second chair");
            }
            var fw = R9Place.Find("Woodcutting/Firewood/" + hn + "Wood");
            if (fw != null)
            {
                var sets = fw.Cast<Transform>().OrderBy(t => t.name).ToList();
                for (int i = 1; i < sets.Count; i++) Off(sets[i], hn + " firewood set");
                log.Add($"{hn}: {sets.Count} firewood sets, keeping {(sets.Count > 0 ? sets[0].name : "none")}");
            }
            else log.Add("WARNING no Woodcutting/Firewood/" + hn + "Wood");
        }

        // furniture: walk through everything but the shelves
        int moved = 0;
        foreach (var f in kit.GetComponentsInChildren<Transform>(true).Where(t => t.name == "R6Furnishings"))
            foreach (Transform piece in f)
            {
                if (piece.name.ToLowerInvariant().Contains("shelf")) continue;
                foreach (var c in piece.GetComponentsInChildren<Collider>(true))
                    if (c.gameObject.layer != Walkthrough) { Undo.RecordObject(c.gameObject, "layer"); c.gameObject.layer = Walkthrough; moved++; }
            }
        log.Add($"furniture: {moved} collider objects to Walkthrough (shelves stay solid)");

        Bucket(kit.transform.Find("OldHut"));

        EditorSceneManager.MarkSceneDirty(kit.scene);
        var s = "[R9CabinTidy] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static void Bucket(Transform hut)
    {
        var post = GameObject.Find("LoreKit/CabinBuckets/Post_OldHut");
        var dig = GameObject.Find("LoreKit/DigSites/Dig_CabinBucket_OldHut");
        if (hut == null || dig == null) { log.Add("bucket: WARNING no OldHut or Dig_CabinBucket_OldHut"); return; }
        if (post == null || !post.activeSelf) { log.Add("bucket: the post is already gone: left as it is"); return; }
        var rends = dig.GetComponentsInChildren<Renderer>(true).Where(r => r.enabled).ToArray();
        if (rends.Length == 0) { log.Add("bucket: WARNING no renderers"); return; }
        var b = rends[0].bounds; foreach (var r in rends) b.Encapsulate(r.bounds);
        var shell = hut.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger && c.enabled && c.gameObject.activeInHierarchy && c.GetComponentInParent<UdonSharpBehaviour>() == null).ToList();
        Physics.SyncTransforms();
        bool back = Physics.queriesHitBackfaces; Physics.queriesHitBackfaces = true;
        try
        {
            Vector3 from = new Vector3(b.center.x, b.max.y - 0.05f, b.center.z);
            Vector3 to = hut.position; to.y = from.y;
            Vector3 dir = (to - from).normalized;
            float best = float.MaxValue; RaycastHit bh = default;
            foreach (var c in shell) if (c.Raycast(new Ray(from - dir * 0.5f, dir), out var h, 8f) && h.distance < best) { best = h.distance; bh = h; }
            if (best == float.MaxValue) { log.Add("bucket: WARNING no wall found from the post toward the hut: left on its post"); return; }
            Vector3 n = -dir;   // out of the wall, back toward where the post was
            float r = Mathf.Max(b.extents.x, b.extents.z);
            Vector3 target = bh.point + n * (r + 0.02f);
            Vector3 delta = new Vector3(target.x - b.center.x, 0f, target.z - b.center.z);
            Undo.RecordObject(dig.transform, "bucket"); dig.transform.position += delta;
            foreach (var loot in dig.GetComponentsInChildren<DigLoot>(true)) { UdonSharpEditorUtility.CopyUdonToProxy(loot); loot.home += delta; R9Place.Push(loot); }
            // any other dig loot whose home sat in the bucket (copies parented elsewhere)
            post.SetActive(false);
            log.Add($"bucket: post off; bucket moved {delta.magnitude:F2} m onto the old hut's wall ({bh.collider.name}), {dig.GetComponentsInChildren<DigLoot>(true).Length} loot homes moved with it");
        }
        finally { Physics.queriesHitBackfaces = back; }
    }
}
