using System.Collections.Generic;
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-04 (20:12 video 3:30): "Everything should just spawn inside the shack. It is a bit weird to click a button and
// then it's not inside the shack." The camp kit's spots (Supply/CampKit/KitSpots, outside on and by the kit counter)
// and the rice cooker / spoon spots (OneBoardSpots, at the picnic table) move onto the shack's floor: a 0.33 m grid over
// the deck (R6Deck), keeping only cells with nothing in them up to 1 m (furnishings, shelves, the bag pile, other
// spots' items) and clear of the doorway (1 m from R6Door), nearest the middle first. Each pool's four spawn places
// step 9 cm sideways so two quick presses don't land inside each other. The tents stay outside (a kit is bigger than
// the shack). Idempotent (the spots are re-laid every run). Does not save.
public static class R9ShackInside
{
    public static string Apply()
    {
        var shed = GameObject.Find("BuildingsKit/Woodshed"); if (shed == null) return "[R9ShackInside] no Woodshed";
        var deck = shed.transform.Find("R6Deck"); var door = shed.transform.Find("R6Door");
        var kit = shed.transform.Find("Supply/CampKit");
        var sp = shed.transform.Find("Supply/Spawner")?.GetComponent<ShackSpawner>();
        if (deck == null || kit == null || sp == null) return "[R9ShackInside] missing R6Deck / CampKit / Spawner";
        var spots = new List<Transform>();
        foreach (var n in new[] { "KitSpots", "OneBoardSpots" }) { var r = kit.Find(n); if (r != null) foreach (Transform t in r) spots.Add(t); }
        if (spots.Count == 0) return "[R9ShackInside] no spots";

        var dr = deck.GetComponentsInChildren<Renderer>(true); var db = dr[0].bounds; foreach (var r in dr) db.Encapsulate(r.bounds);
        float floorY = db.max.y;
        var q = Quaternion.Euler(0f, shed.transform.eulerAngles.y, 0f);
        // the deck's extents in the shed's yaw frame
        var corners = new List<Vector3>(); foreach (var r in dr) { var b = r.bounds; corners.Add(b.min); corners.Add(b.max); }
        Vector3 c0 = db.center; float hx = 0f, hz = 0f;
        foreach (var mf in deck.GetComponentsInChildren<MeshFilter>(true))
            foreach (var v in mf.sharedMesh.vertices) { var w = mf.transform.TransformPoint(v); var l = Quaternion.Inverse(q) * (w - c0); hx = Mathf.Max(hx, Mathf.Abs(l.x)); hz = Mathf.Max(hz, Mathf.Abs(l.z)); }
        hx -= 0.28f; hz -= 0.28f;   // off the walls

        // what is in the way: every collider but the deck, the ground and pickups that are pooled (they are parked away)
        var own = new HashSet<Collider>(deck.GetComponentsInChildren<Collider>(true));
        Physics.SyncTransforms();
        const float step = 0.33f;
        var cells = new List<Vector3>();
        for (float x = -hx; x <= hx + 1e-3f; x += step)
            for (float z = -hz; z <= hz + 1e-3f; z += step)
            {
                var p = c0 + q * new Vector3(x, 0f, z); p.y = floorY;
                if (door != null && Vector2.Distance(new Vector2(p.x, p.z), new Vector2(door.position.x, door.position.z)) < 1.0f) continue;
                var hits = Physics.OverlapBox(p + Vector3.up * 0.55f, new Vector3(0.14f, 0.5f, 0.14f), q, ~0, QueryTriggerInteraction.Ignore)
                    .Where(h => !own.Contains(h) && !(h is TerrainCollider) && h.GetComponentInParent<VRC.SDK3.Components.VRCPickup>() == null).ToList();
                if (hits.Count > 0) continue;
                // the spots that stay (lanterns, mugs, bags, boombox, tapes): keep 0.35 m off them
                bool near = false;
                for (int i = 0; i < sp.spots.Length && !near; i++) { var s = sp.spots[i]; if (s == null || spots.Contains(s)) continue; var d = s.position - p; d.y = 0; if (d.magnitude < 0.3f) near = true; }
                if (!near) cells.Add(p);
            }
        cells = cells.OrderBy(p => (p - new Vector3(c0.x, floorY, c0.z)).sqrMagnitude).ToList();
        if (cells.Count < spots.Count) return $"[R9ShackInside] only {cells.Count} free cells for {spots.Count} spots: nothing moved";

        // big things (bucket, rocks, pot, axe, trash bags) on the outer cells, small ones in the middle
        string[] big = { "Bucket", "FireRocks", "Axe", "CookingPot", "TrashBags", "RiceCooker" };
        var order = spots.OrderBy(s => big.Any(b => s.name.EndsWith(b)) ? 1 : 0).ThenBy(s => s.name).ToList();
        var inner = cells.Take(spots.Count).ToList();
        var bigN = order.Count(s => big.Any(b => s.name.EndsWith(b)));
        var assign = new Dictionary<Transform, Vector3>();
        var outerFirst = inner.OrderByDescending(p => (p - new Vector3(c0.x, floorY, c0.z)).sqrMagnitude).ToList();
        var bigSpots = order.Where(s => big.Any(b => s.name.EndsWith(b))).ToList();
        var smallSpots = order.Except(bigSpots).ToList();
        for (int i = 0; i < bigSpots.Count; i++) assign[bigSpots[i]] = outerFirst[i];
        var rest = outerFirst.Skip(bigSpots.Count).Reverse().ToList();
        for (int i = 0; i < smallSpots.Count; i++) assign[smallSpots[i]] = rest[i];
        foreach (var kv in assign)
        {
            kv.Key.SetPositionAndRotation(kv.Value + Vector3.up * 0.12f, q);
            EditorUtility.SetDirty(kv.Key);
        }
        // spread: 9 cm sideways for these pools
        var D = (sp.spread ?? new Vector3[0]).ToList(); while (D.Count < sp.pools.Length) D.Add(Vector3.zero);
        int spreadSet = 0;
        for (int i = 0; i < sp.pools.Length; i++) if (sp.spots[i] != null && assign.ContainsKey(sp.spots[i])) { D[i] = new Vector3(0.09f, 0f, 0f); spreadSet++; }
        sp.spread = D.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(sp); EditorUtility.SetDirty(sp);
        EditorSceneManager.MarkSceneDirty(shed.scene);
        return $"[R9ShackInside] {assign.Count} spots moved onto the shack floor (y {floorY:F2}) from {cells.Count} free cells ({bigSpots.Count} big ones round the edge); spread set on {spreadSet} pools";
    }
}
