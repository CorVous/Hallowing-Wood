using System.Collections.Generic;
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// r32: the old hut's new low pallet bed covers the spot where R15 had tucked a matchbox (with its matches) and a
// sardine tin (with its fish); R9Beds found no free floor for them. They go on top of the bed instead, each group
// moved as one (relative poses kept) so its lowest point rests on the mattress (raycast to the bed's colliders), the
// matchbox toward the head, the tin toward the foot; DigLoot homes follow. Idempotent. Does not save.
public static class R9OldHutBedItems
{
    public static string Apply()
    {
        var hut = GameObject.Find("BuildingsKit/OldHut"); if (hut == null) return "[R9OldHutBedItems] no OldHut";
        var bed = hut.transform.Find("R6Furnishings/bed"); if (bed == null) return "[R9OldHutBedItems] no bed";
        var cols = bed.GetComponentsInChildren<Collider>(true);
        var rs = bed.GetComponentsInChildren<Renderer>(true); var bb = rs[0].bounds; foreach (var r in rs) bb.Encapsulate(r.bounds);
        var log = new List<string>();
        var all = hut.GetComponentsInChildren<Transform>(true);
        int k = 0;
        foreach (var head in new[] { "R15 matchbox", "R15 sardine tin 2" })
        {
            var group = all.Where(t => t.name.StartsWith(head) || (head == "R15 matchbox" && t.name.StartsWith("R15 match "))).Select(t => t.gameObject).Distinct().ToList();
            group = group.Where(g => !group.Any(o => o != g && g.transform.IsChildOf(o.transform))).ToList();
            if (group.Count == 0) { log.Add("no " + head); continue; }
            var gb = new Bounds(group[0].transform.position, Vector3.zero);
            foreach (var g in group) foreach (var r in g.GetComponentsInChildren<Renderer>(true)) gb.Encapsulate(r.bounds);
            // a spot on the mattress: along the bed's long axis, a third of the way from each end
            var along = bb.size.x > bb.size.z ? Vector3.right : Vector3.forward;
            var spot = bb.center + along * (k == 0 ? -0.3f : 0.3f) * Mathf.Max(bb.size.x, bb.size.z);
            float top = bb.max.y;
            foreach (var c in cols) if (c.Raycast(new Ray(new Vector3(spot.x, bb.max.y + 0.5f, spot.z), Vector3.down), out var h, 2f)) { top = h.point.y; break; }
            var delta = new Vector3(spot.x - gb.center.x, top + 0.005f - gb.min.y, spot.z - gb.center.z);
            foreach (var g in group)
            {
                g.transform.position += delta;
                var rb = g.GetComponent<Rigidbody>(); if (rb != null) rb.position = g.transform.position;
                var loot = g.GetComponent<DigLoot>(); if (loot != null) { loot.home = g.transform.position; UdonSharpEditorUtility.CopyProxyToUdon(loot); EditorUtility.SetDirty(loot); }
                EditorUtility.SetDirty(g.transform);
            }
            log.Add($"{head}: {group.Count} objects moved onto the bed by {delta:F2}");
            k++;
        }
        EditorSceneManager.MarkSceneDirty(hut.scene);
        return "[R9OldHutBedItems] " + string.Join("; ", log);
    }
}
