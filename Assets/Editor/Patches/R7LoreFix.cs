using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// In-place touch-ups after looking at R7Lore stills (12-03): 4 bucket stacks stood outside the pier cabin's front wall;
// the fairy ring's mushrooms were lost in saplings/ferns. Idempotent; does not save the scene.
public static class R7LoreFix
{
    const float MushScale = 1.8f, Clear = 1.9f;

    [MenuItem("Campsite/Patches/R7LoreFix")]
    public static string Apply()
    {
        var log = new List<string>();
        // 1 stacks past the door wall (door is in the front wall: anything on the outer side of its plane is outside)
        var cab = GameObject.Find("BuildingsKit/PierCabin"); var door = GameObject.Find("BuildingsKit/PierCabin/CabinDoor");
        var bk = GameObject.Find("BuildingsKit/PierCabin/R7Buckets");
        if (cab != null && door != null && bk != null)
        {
            var od = door.transform.position - cab.transform.position; od.y = 0; od.Normalize();
            var gone = new List<GameObject>();
            foreach (Transform c in bk.transform) if (Vector3.Dot(c.position - door.transform.position, od) > 0.05f) gone.Add(c.gameObject);
            foreach (var g in gone) Object.DestroyImmediate(g);
            log.Add($"removed {gone.Count} bucket stacks outside the front wall ({bk.transform.childCount} left inside)");
        }
        // 2 fairy ring: bigger mushrooms (once), clear the plants inside and just round the ring
        var ring = GameObject.Find("LoreKit/FairyRing");
        if (ring != null)
        {
            var c = ring.transform.position;
            int scaled = 0;
            foreach (var r in ring.GetComponentsInChildren<MeshRenderer>(true))
            {
                var t = r.transform; if (t == ring.transform) continue;
                if (t.localScale.x > 0 && !t.name.EndsWith("_big")) { t.localScale *= MushScale; t.name += "_big"; scaled++; }
            }
            // terrain detail (ferns/saplings/oxalis) inside the clearing
            var terr = Terrain.activeTerrain; int cleared = 0;
            if (terr != null)
            {
                var td = terr.terrainData; var tp = terr.transform.position;
                int res = td.detailResolution; float sx = td.size.x / res, sz = td.size.z / res;
                int x0 = Mathf.FloorToInt((c.x - Clear - tp.x) / sx), x1 = Mathf.CeilToInt((c.x + Clear - tp.x) / sx);
                int z0 = Mathf.FloorToInt((c.z - Clear - tp.z) / sz), z1 = Mathf.CeilToInt((c.z + Clear - tp.z) / sz);
                x0 = Mathf.Clamp(x0, 0, res - 1); x1 = Mathf.Clamp(x1, 0, res - 1); z0 = Mathf.Clamp(z0, 0, res - 1); z1 = Mathf.Clamp(z1, 0, res - 1);
                int w = x1 - x0 + 1, h = z1 - z0 + 1;
                Undo.RegisterCompleteObjectUndo(td, "R7LoreFix clear");
                for (int L = 0; L < td.detailPrototypes.Length; L++)
                {
                    var map = td.GetDetailLayer(x0, z0, w, h, L); bool ch = false;
                    for (int j = 0; j < h; j++) for (int i = 0; i < w; i++)
                    {
                        float wx = tp.x + (x0 + i + 0.5f) * sx, wz = tp.z + (z0 + j + 0.5f) * sz;
                        if ((new Vector2(wx - c.x, wz - c.z)).magnitude < Clear && map[j, i] != 0) { cleared += map[j, i]; map[j, i] = 0; ch = true; }
                    }
                    if (ch) td.SetDetailLayer(x0, z0, L, map);
                }
                EditorUtility.SetDirty(td);
            }
            // scattered objects (tall cover, carpet, floor props) whose centre is inside the clearing
            int removed = 0;
            foreach (var root in new[] { "GroundCoverTall", "CarpetPatches" })
            {
                var g = GameObject.Find(root); if (g == null) continue;
                var kill = new List<GameObject>();
                foreach (Transform t in g.transform) { var p = t.position; if (new Vector2(p.x - c.x, p.z - c.z).magnitude < Clear) kill.Add(t.gameObject); }
                foreach (var k in kill) Object.DestroyImmediate(k); removed += kill.Count;
            }
            log.Add($"fairy ring: {scaled} mushrooms x{MushScale}, {cleared} detail instances and {removed} cover objects cleared within {Clear} m");
        }
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        return "[R7LoreFix] " + string.Join("; ", log);
    }
}
