using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// r31: the second cabin Cor means is the old hut by the trail cabin (34 m away), not the moss hut 430 m off (the cabin
// helper's reading of the 20:12 video). Tape 26 ("My Wild Irish Rose"), which R9MoreTapes put in TrailMossHut_1, moves
// to OldHut: the whole R31Tape holder is reparented and the cassette set on the middle of the hut's table top, and its
// DigLoot home moves with it. Same object, so its hub id and watch-list entry stay. Idempotent. Does not save.
public static class R9TapeToOldHut
{
    public static string Apply()
    {
        var old = GameObject.Find("BuildingsKit/OldHut"); if (old == null) return "[R9TapeToOldHut] no OldHut";
        var holder = old.transform.Find("R31Tape");
        if (holder == null)
        {
            var moss = GameObject.Find("BuildingsKit/TrailMossHut_1/R31Tape"); if (moss == null) return "[R9TapeToOldHut] no tape in the moss hut";
            moss.transform.SetParent(old.transform, true); holder = moss.transform;
        }
        var g = holder.Find("Cassette"); if (g == null) return "[R9TapeToOldHut] no Cassette";
        var table = old.transform.Find("R6Furnishings/table"); var tr = table != null ? table.GetComponent<Renderer>() : null;
        if (tr == null) return "[R9TapeToOldHut] no table in the old hut";
        var b = tr.bounds; var from = new Vector3(b.center.x + 0.12f, b.max.y + 0.3f, b.center.z);
        var p = new Vector3(from.x, b.max.y, from.z);
        var col = table.GetComponent<Collider>();
        if (col != null && col.Raycast(new Ray(from, Vector3.down), out var h, 1f)) p = h.point;
        g.SetPositionAndRotation(p + Vector3.up * 0.006f, Quaternion.Euler(0f, old.transform.eulerAngles.y + 20f, 0f));
        var rb = g.GetComponent<Rigidbody>(); if (rb != null) { rb.position = g.position; rb.rotation = g.rotation; }
        var loot = g.GetComponent<DigLoot>(); if (loot != null) { loot.home = g.position; UdonSharpEditorUtility.CopyProxyToUdon(loot); EditorUtility.SetDirty(loot); }
        EditorUtility.SetDirty(g); EditorSceneManager.MarkSceneDirty(old.scene);
        return $"[R9TapeToOldHut] tape now on the old hut's table at {g.position:F2}";
    }
}
