using System.Collections.Generic;
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Round 33 #5 (Cor's 12-04 09:28 video 28:23-28:54): "I do not know where the inner tube just spawned, or the pool
// noodle ... I have no clue where they went" and "there's just one inner tube sitting out here. Get rid of that."
//
// Where they went: R9FloatPool put both spots 4 m out from the shack door (spot_InnerTubes at about (-76.2, 2.6, -2.3),
// spot_PoolNoodles 1.6 m beside it), with no spread, so every spawn landed on the same point in the dark, out of
// sight of the board. The shack floor is too small for them (about 2.5 x 2 m, already holding ~30 items' spawn spots;
// a 1.2 m tube or a 1.5 m noodle would land on top of them), and the lake is ~150 m away (no shore near the shack).
// So they now come out RIGHT IN FRONT OF THE DOOR, in plain view as you step out:
//  - inner tubes: a row of four places across the front of the doorway (1.35 m apart, so quick spawns never start
//    inside each other), lying flat on the ground ~1.5-2 m out;
//  - pool noodles: a row of four parallel noodles (0.35 m apart), lying across the door line just beyond the tubes.
// The spot is searched near the door: the first distance / sideways offset where all four places are on ground that is
// nearly level and free of solid scene colliders (tables, posts, fences, rocks; terrain, triggers, pickups and the
// pools themselves ignored). If nothing is free the old spot is kept and the log says WARNING.
// The board rows' second line reads "Just outside the door" (Text "sub" of Item_InnerTubes / Item_PoolNoodles).
// The lone world tube (Placeholders/PH_innertube, not a pool member: the source R9FloatPool copied) is switched off:
// an inactive object syncs nothing; it stays in the scene so older patches that look for it still find it.
// Set AlsoLoneNoodle to true to switch off Placeholders/PH_pool_noodle the same way (it lies 1.3 m from that tube).
// Run after R9TubeGrab (it reads the tube's real size from the pool's CampFloat). Idempotent. Does not save.
public static class R9FloatSpot
{
    const bool AlsoLoneNoodle = false;
    const int PickupLayer = 13;
    const float TubeStep = 1.35f, NoodleStep = 0.35f;

    [MenuItem("Campsite/Patches/R9FloatSpot (r33: tubes + noodles spawn in front of the shack door, lone tube off)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        var log = new List<string>();
        var scene = EditorSceneManager.GetActiveScene();
        var shed = GameObject.Find("BuildingsKit/Woodshed"); if (shed == null) return "[R9FloatSpot] no BuildingsKit/Woodshed";
        var kit = shed.transform.Find("Supply/CampKit");
        var sp = shed.transform.Find("Supply/Spawner")?.GetComponent<ShackSpawner>();
        var door = shed.transform.Find("R6Door");
        if (kit == null || sp == null || door == null) return "[R9FloatSpot] missing Supply/CampKit, Supply/Spawner or R6Door";
        int iT = System.Array.FindIndex(sp.pools, p => p != null && p.name == "InnerTubes");
        int iN = System.Array.FindIndex(sp.pools, p => p != null && p.name == "PoolNoodles");
        if (iT < 0 || iN < 0) return "[R9FloatSpot] no InnerTubes / PoolNoodles pool on the spawner (run R9FloatPool first)";
        if (sp.spots == null || sp.spots.Length <= Mathf.Max(iT, iN) || sp.spots[iT] == null || sp.spots[iN] == null) return "[R9FloatSpot] the pools have no spots";

        // sizes from the pools' first items
        float tubeR = 0.61f, tubeHalf = 0.16f, noodleHalfLen = 0.75f, noodleR = 0.05f;
        var t0 = sp.pools[iT].Pool != null && sp.pools[iT].Pool.Length > 0 ? sp.pools[iT].Pool[0] : null;
        var cf = t0 != null ? t0.GetComponent<CampFloat>() : null;
        if (cf != null) { tubeR = cf.outerRadius; tubeHalf = cf.halfThick; }
        var n0 = sp.pools[iN].Pool != null && sp.pools[iN].Pool.Length > 0 ? sp.pools[iN].Pool[0] : null;
        var cc = n0 != null ? n0.GetComponent<CapsuleCollider>() : null;
        if (cc != null) { noodleHalfLen = cc.height * 0.5f; noodleR = cc.radius; }
        log.Add($"tube {2f * tubeR:F2} m across, noodle {2f * noodleHalfLen:F2} m long");

        Physics.SyncTransforms();
        var outDir = door.position - shed.transform.position; outDir.y = 0f; outDir.Normalize();
        var side = Vector3.Cross(Vector3.up, outDir);          // = the spot's local +x (LookRotation(outDir))
        var rot = Quaternion.LookRotation(outDir, Vector3.up);
        float doorY = door.position.y;

        // ---- tubes: four across the doorway's front ----
        Vector3 tubeBase = Vector3.zero; float tubeGround = 0f; bool tubeOk = false; float tubeD = 0f;
        foreach (float d in new[] { 1.5f, 1.8f, 2.1f, 2.4f, 2.8f, 3.2f })
        {
            foreach (float c in new[] { 0f, 0.4f, -0.4f, 0.8f, -0.8f, 1.3f, -1.3f })
            {
                var b = door.position + outDir * d + side * c;
                var pts = new Vector3[4]; for (int k = 0; k < 4; k++) pts[k] = b + side * (TubeStep * (k - 1.5f));
                if (Free(pts, new Vector3(tubeR + 0.05f, tubeHalf + 0.05f, tubeR + 0.05f), rot, doorY, kit, null, out float gy))
                { tubeBase = b; tubeGround = gy; tubeOk = true; tubeD = d; break; }
            }
            if (tubeOk) break;
        }
        // ---- noodles: four parallel, across the door line, beyond the tubes ----
        Vector3 noodleBase = Vector3.zero; float noodleGround = 0f; bool noodleOk = false;
        var tubeBoxes = new List<Bounds>();
        if (tubeOk) for (int k = 0; k < 4; k++) tubeBoxes.Add(new Bounds(tubeBase + side * (TubeStep * (k - 1.5f)), new Vector3(2f * tubeR + 0.1f, 4f, 2f * tubeR + 0.1f)));
        float startD = tubeOk ? tubeD + tubeR + 0.2f + 1.5f * NoodleStep + noodleR : 1.8f;
        foreach (float d in new[] { startD, startD + 0.3f, startD + 0.6f, startD + 1.0f, startD + 1.5f })
        {
            foreach (float c in new[] { 0f, 0.4f, -0.4f, 0.8f, -0.8f })
            {
                var b = door.position + outDir * d + side * c;
                var pts = new Vector3[4]; for (int k = 0; k < 4; k++) pts[k] = b + outDir * (NoodleStep * (k - 1.5f));
                if (Free(pts, new Vector3(noodleHalfLen + 0.05f, noodleR + 0.05f, noodleR + 0.06f), rot, doorY, kit, tubeBoxes, out float gy))
                { noodleBase = b; noodleGround = gy; noodleOk = true; break; }
            }
            if (noodleOk) break;
        }

        var spread = (sp.spread ?? new Vector3[0]).ToList(); while (spread.Count < sp.pools.Length) spread.Add(Vector3.zero);
        if (tubeOk)
        {
            var s = sp.spots[iT];
            s.SetPositionAndRotation(new Vector3(tubeBase.x, tubeGround + tubeHalf + 0.06f, tubeBase.z), rot);
            spread[iT] = new Vector3(TubeStep, 0f, 0f);
            EditorUtility.SetDirty(s);
            log.Add($"InnerTubes: spot {s.position:F2} ({Vector3.Distance(Flat(s.position), Flat(door.position)):F1} m from the door), 4 places {TubeStep} m apart across the door");
        }
        else log.Add("WARNING InnerTubes: no free level ground in front of the door, old spot kept " + sp.spots[iT].position.ToString("F2"));
        if (noodleOk)
        {
            var s = sp.spots[iN];
            s.SetPositionAndRotation(new Vector3(noodleBase.x, noodleGround + noodleR + 0.06f, noodleBase.z), rot);
            spread[iN] = new Vector3(0f, 0f, NoodleStep);
            EditorUtility.SetDirty(s);
            log.Add($"PoolNoodles: spot {s.position:F2} ({Vector3.Distance(Flat(s.position), Flat(door.position)):F1} m from the door), 4 parallel {NoodleStep} m apart");
        }
        else log.Add("WARNING PoolNoodles: no free level ground in front of the door, old spot kept " + sp.spots[iN].position.ToString("F2"));
        sp.spread = spread.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(sp); EditorUtility.SetDirty(sp);

        // ---- the board rows' second line ----
        var board = shed.transform.Find("Supply/Board");
        if (board != null)
        {
            int set = 0;
            foreach (var row in board.GetComponentsInChildren<RectTransform>(true))
            {
                if (row.name != "Item_InnerTubes" && row.name != "Item_PoolNoodles") continue;
                var sub = row.Find("sub")?.GetComponent<Text>();
                if (sub != null) { if (sub.text != "Just outside the door") { sub.text = "Just outside the door"; EditorUtility.SetDirty(sub); } set++; }
            }
            log.Add($"board: {set} row labels say \"Just outside the door\"");
        }
        else log.Add("note: no Supply/Board, labels unchanged");

        // ---- the lone world tube (and optionally noodle): off ----
        foreach (var path in AlsoLoneNoodle ? new[] { "Placeholders/PH_innertube", "Placeholders/PH_pool_noodle" } : new[] { "Placeholders/PH_innertube" })
        {
            var g = FindPath(scene, path);
            if (g == null) { log.Add(path + ": not in the scene"); continue; }
            bool inPool = sp.pools.Any(p => p != null && p.Pool != null && p.Pool.Contains(g));
            if (inPool) { log.Add(path + ": is a pool member, left to its pool"); continue; }
            if (g.activeSelf) { g.SetActive(false); log.Add(path + ": switched off (was at " + g.transform.position.ToString("F1") + ")"); }
            else log.Add(path + ": already off");
        }

        EditorSceneManager.MarkSceneDirty(scene);
        return "[R9FloatSpot] " + string.Join("\n  ", log);
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    static GameObject FindPath(UnityEngine.SceneManagement.Scene scene, string path)
    {
        var parts = path.Split('/');
        foreach (var r in scene.GetRootGameObjects())
        {
            if (r.name != parts[0]) continue;
            var t = r.transform;
            for (int i = 1; i < parts.Length && t != null; i++) t = t.Find(parts[i]);
            if (t != null) return t.gameObject;
        }
        return null;
    }

    // all four places: ground found under each (not on a pickup), within 0.12 m of each other and of the door's floor
    // level +-0.6 m, and the box over each (its bottom 6 cm over the ground) free of solid scene colliders that
    // stand more than 0.15 m over the ground.
    static bool Free(Vector3[] pts, Vector3 half, Quaternion rot, float doorY, Transform kit, List<Bounds> avoid, out float groundY)
    {
        groundY = 0f;
        float lo = float.MaxValue, hi = float.MinValue;
        var gys = new float[pts.Length];
        for (int k = 0; k < pts.Length; k++)
        {
            var from = new Vector3(pts[k].x, doorY + 1.2f, pts[k].z);
            var hits = Physics.RaycastAll(from, Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance);
            bool found = false;
            foreach (var h in hits)
            {
                if (h.collider.gameObject.layer == PickupLayer || h.collider.transform.IsChildOf(kit)) continue;
                gys[k] = h.point.y; found = true; break;
            }
            if (!found) return false;
            lo = Mathf.Min(lo, gys[k]); hi = Mathf.Max(hi, gys[k]);
        }
        if (hi - lo > 0.12f || Mathf.Abs(hi - doorY) > 0.6f) return false;
        groundY = hi;
        for (int k = 0; k < pts.Length; k++)
        {
            var centre = new Vector3(pts[k].x, hi + 0.06f + half.y, pts[k].z);
            if (avoid != null) foreach (var a in avoid) if (Overlap2D(a, centre, half, rot)) return false;
            foreach (var c in Physics.OverlapBox(centre, half, rot, ~0, QueryTriggerInteraction.Ignore))
            {
                if (c is TerrainCollider) continue;
                if (c.gameObject.layer == PickupLayer || c.transform.IsChildOf(kit)) continue;
                if (c.gameObject.layer == 9 || c.gameObject.layer == 10) continue;   // players
                if (c.bounds.max.y < hi + 0.15f) continue;                            // flat ground pieces (paths, mats, roots)
                return false;
            }
        }
        return true;
    }

    // does the rotated box (centre, half, rot) overlap the axis-aligned bounds a in x/z? (its four corners or a's inside)
    static bool Overlap2D(Bounds a, Vector3 centre, Vector3 half, Quaternion rot)
    {
        var ex = rot * new Vector3(half.x, 0f, 0f); var ez = rot * new Vector3(0f, 0f, half.z);
        float rx = Mathf.Abs(ex.x) + Mathf.Abs(ez.x), rz = Mathf.Abs(ex.z) + Mathf.Abs(ez.z);   // the rotated box's x/z extents
        return Mathf.Abs(centre.x - a.center.x) < rx + a.extents.x && Mathf.Abs(centre.z - a.center.z) < rz + a.extents.z;
    }
}
