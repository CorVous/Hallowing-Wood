using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Admin-free map (Cor 12-11: "get the map into a state where i don't need any admin panels except for maybe day/night
// and rain toggles", "an appropriate amount" of every item placed around the map). Applied IN PLACE to the open scene
// (Assets/Campsite/TestForestVRC.unity); does not save it. Run once (it refuses a second run: the shack board is gone).
//   Items   chosen pool items of the shack's ShackSpawner leave their VRCObjectPool (else the pool switches them off at
//           load) and are switched on where they belong: on a table top, on the ground near a place, inside the stage
//           camp cooler, at a shack spot. Each is seated by its meshes' lowest point on a surface found by a ray, turned
//           like the shack presents it plus a seeded random yaw, its box clear of every other collider. The items left
//           in the pools stay parked (nothing spawns them now); their pools and ShackSpawner stay so the
//           parked items' hidden helpers are still switched off at load (_StowIdleDeps).
//   Tents   each of the 20 tent bags lies on a tent pad (15 Loop A sites, 5 at the stage camp), with its TentManager's
//           kitSpot moved there: the master lays the kit's other parts out beside the bag 3 s in (KitCheck/Unpack).
//   Boards  the shack spawner board, the counselor board, the haunt board and every teleport board are switched off
//           (Cor 12-11); the options board (day/night, rain) is no longer counselor-only (out of CampCounselor's staff lists).
// Cor's picks (12-11): perishables in the cooler, nothing that is already findable (potatoes, mushrooms, sardines,
// sauces, cup noodles stay out); the shack has no tapes, one boombox, one flashlight, one lantern and no fire kit; the
// fire kit is spread over the map; no reset of any kind.
public static class R11NoAdmin
{
    const string DefaultLog = "../mech/noadmin/R11NoAdmin_log.txt";
    static List<string> log = new List<string>();
    static System.Random rnd;
    static ShackSpawner shack;
    static Dictionary<string, int> poolIdx;
    static Dictionary<string, int> taken = new Dictionary<string, int>();
    static Transform root;
    const int PickupLayer = 13;
    static readonly int SolidMask = ~((1 << 23) | (1 << 18) | (1 << 2) | (1 << 5));   // not foliage, UI, ignore-raycast (17 walk-through stays: the picnic tables' colliders live there)

    [MenuItem("Campsite/No admin/Apply (open scene)")]
    public static void Menu() { Debug.Log(Apply()); EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene()); }

    public static string Apply() { return Apply(DefaultLog); }

    public static string Apply(string logPath)
    {
        log.Clear(); taken.Clear();
        rnd = new System.Random(1211);
        shack = Object.FindObjectOfType<ShackSpawner>(true);
        if (shack == null) return "no ShackSpawner";
        var board = Object.FindObjectsOfType<ShackButton>(true).Select(b => b.GetComponentInParent<Canvas>(true)).FirstOrDefault(c => c != null);
        if (board == null || !board.transform.parent.gameObject.activeSelf) return "already applied (the shack board is off)";
        poolIdx = new Dictionary<string, int>();
        for (int i = 0; i < shack.pools.Length; i++) if (shack.pools[i] != null) poolIdx[shack.pools[i].name] = i;
        root = new GameObject("NoAdminSpots").transform;
        Undo.RegisterCreatedObjectUndo(root.gameObject, "no admin");

        Tents();
        Sites();
        Shack();
        Kitchen();
        FireKit();
        Lake();
        Cans();
        Boards();

        Physics.SyncTransforms();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(logPath)));
        File.WriteAllLines(logPath, log);
        int warn = log.Count(l => l.StartsWith("WARNING"));
        return $"[NoAdmin] {log.Count(l => l.StartsWith("put "))} items placed, {warn} warnings, log {Path.GetFullPath(logPath)}";
    }

    // ---- pool items -----------------------------------------------------------------------------------------------
    // the next parked item of a pool, taken out of the pool's list (switched on by Put)
    static GameObject Take(string pool)
    {
        if (!poolIdx.TryGetValue(pool, out int i)) { log.Add("WARNING no pool " + pool); return null; }
        var p = shack.pools[i];
        var list = p.Pool.ToList();
        // every item still in the list is parked (active in the scene, under the map: the pool switches it off at load)
        var g = list.FirstOrDefault(x => x != null);
        if (g == null) { log.Add("WARNING pool " + pool + " has no item left"); return null; }
        Undo.RecordObject(p, "no admin");
        list.Remove(g);
        p.Pool = list.ToArray();
        EditorUtility.SetDirty(p);
        return g;
    }

    // a placement that found no room: the item goes back into its pool, parked as it was
    static void Untake(string pool, GameObject g)
    {
        if (g == null || !poolIdx.TryGetValue(pool, out int i)) return;
        var p = shack.pools[i];
        Undo.RecordObject(p, "no admin");
        p.Pool = p.Pool.Concat(new[] { g }).ToArray();
        EditorUtility.SetDirty(p);
    }

    // the shack's presentation rotation for a pool's items (its spot's), turned about the vertical by yaw
    static Quaternion Pose(string pool, float yaw)
    {
        Quaternion r = Quaternion.identity;
        if (poolIdx.TryGetValue(pool, out int i) && shack.spots != null && i < shack.spots.Length && shack.spots[i] != null) r = shack.spots[i].rotation;
        return Quaternion.Euler(0, yaw, 0) * r;
    }

    // the item's drawn meshes, in the item's own space: their bounds (for seating and clearance)
    static Bounds LocalBounds(GameObject g)
    {
        bool any = false; var b = new Bounds();
        foreach (var mf in g.GetComponentsInChildren<MeshFilter>(true))
        {
            var mr = mf.GetComponent<MeshRenderer>();
            if (mf.sharedMesh == null || mr == null || !mr.enabled || !mf.gameObject.activeSelf) continue;
            if (mf.transform != g.transform && !mf.transform.parent.gameObject.activeSelf) continue;
            var mb = mf.sharedMesh.bounds;
            for (int k = 0; k < 8; k++)
            {
                var c = mb.center + Vector3.Scale(mb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                var p = g.transform.InverseTransformPoint(mf.transform.TransformPoint(c));
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
            }
        }
        if (!any) b = new Bounds(Vector3.zero, Vector3.one * 0.1f);
        return b;
    }

    // world-space lowest point offset and footprint of the item at rotation r (position-free)
    static void Shape(GameObject g, Quaternion r, out float bottom, out Vector3 centre, out Vector3 half)
    {
        var lb = LocalBounds(g);
        Vector3 s = g.transform.lossyScale;
        Vector3 mn = Vector3.one * 1e9f, mx = -Vector3.one * 1e9f;
        for (int k = 0; k < 8; k++)
        {
            var c = lb.center + Vector3.Scale(lb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
            var w = r * Vector3.Scale(c, s);
            mn = Vector3.Min(mn, w); mx = Vector3.Max(mx, w);
        }
        bottom = mn.y; centre = (mn + mx) / 2; half = (mx - mn) / 2;
    }

    // clear of other colliders (the surface it stands on ignored), with the item's own colliders not yet in physics
    static bool Clear(Vector3 pos, Vector3 centre, Vector3 half, Transform surface, GameObject self)
    {
        var c = pos + centre + Vector3.up * 0.01f;
        var h = new Vector3(Mathf.Max(0.02f, half.x * 0.9f), Mathf.Max(0.01f, half.y * 0.9f), Mathf.Max(0.02f, half.z * 0.9f));
        foreach (var col in Physics.OverlapBox(c, h, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
        {
            if (col is TerrainCollider || (surface != null && col.transform.IsChildOf(surface))) continue;
            if (self != null && col.transform.IsChildOf(self.transform)) continue;
            return false;
        }
        return true;
    }

    static void Switch(GameObject g, Vector3 pos, Quaternion rot, string where)
    {
        Undo.RecordObject(g.transform, "no admin");
        g.transform.SetPositionAndRotation(pos, rot);
        if (!g.activeSelf) { Undo.RecordObject(g, "no admin"); g.SetActive(true); }
        EditorUtility.SetDirty(g.transform);
        Physics.SyncTransforms();
        log.Add($"put {g.name} ({g.transform.parent?.name}) {where} at {pos.x:F2} {pos.y:F2} {pos.z:F2}");
    }

    // ---- on a surface ---------------------------------------------------------------------------------------------
    // on top of `surface` (a table, a locker): points over its drawn top, rays down; the hit must be on that object
    // and within `band` of its highest hit (the table top, not a bench)
    static bool OnTop(string pool, Transform surface, string where)
    {
        var g = Take(pool); if (g == null) return false;
        if (!OnTopOf(g, pool, surface, where)) { log.Add("WARNING no room for " + pool + " " + where); Untake(pool, g); return false; }
        return true;
    }

    static bool OnTopOf(GameObject g, string pool, Transform surface, string where)
    {
        var rends = surface.GetComponentsInChildren<Renderer>(true).Where(r => r.enabled).ToArray();
        if (rends.Length == 0) return false;
        var sb = rends[0].bounds; foreach (var r in rends) sb.Encapsulate(r.bounds);
        var pts = new List<Vector3>();
        for (float x = sb.min.x + 0.12f; x < sb.max.x - 0.1f; x += 0.11f)
            for (float z = sb.min.z + 0.12f; z < sb.max.z - 0.1f; z += 0.11f) pts.Add(new Vector3(x, sb.max.y + 1f, z));
        // the top: the highest hits on the surface
        var hits = new List<RaycastHit>();
        foreach (var p in pts)
            if (Physics.Raycast(p, Vector3.down, out var h, 3f, SolidMask | (1 << PickupLayer), QueryTriggerInteraction.Ignore) && h.collider.transform.IsChildOf(surface) && h.normal.y > 0.9f) hits.Add(h);
        if (hits.Count == 0) return false;
        float top = hits.Max(h => h.point.y);
        var cand = hits.Where(h => h.point.y > top - 0.04f).OrderBy(_ => rnd.Next()).ToList();
        foreach (var h in cand)
        {
            var rot = Pose(pool, rnd.Next(360));
            Shape(g, rot, out float bottom, out var centre, out var half);
            var pos = new Vector3(h.point.x - centre.x, h.point.y - bottom + 0.003f, h.point.z - centre.z);
            // the whole footprint must stand on the top
            bool edge = false;
            foreach (var d in new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(-1, 1), new Vector2(1, 1) })
            {
                var q = new Vector3(pos.x + centre.x + d.x * half.x * 0.8f, top + 0.5f, pos.z + centre.z + d.y * half.z * 0.8f);
                if (!Physics.Raycast(q, Vector3.down, out var e, 1f, SolidMask, QueryTriggerInteraction.Ignore) || !e.collider.transform.IsChildOf(surface) || e.point.y < top - 0.04f) { edge = true; break; }
            }
            if (edge || !Clear(pos, centre, half, surface, g)) continue;
            Switch(g, pos, rot, where);
            return true;
        }
        return false;
    }

    // ---- on the ground near a point -------------------------------------------------------------------------------
    static bool Ground(string pool, Vector3 at, float r0, float r1, string where, float minY = -1e9f)
    {
        var g = Take(pool); if (g == null) return false;
        for (int t = 0; t < 400; t++)
        {
            float a = (float)rnd.NextDouble() * Mathf.PI * 2f, r = Mathf.Lerp(r0, r1, (float)rnd.NextDouble());
            var p = at + new Vector3(Mathf.Cos(a) * r, 4f, Mathf.Sin(a) * r);
            if (!Physics.Raycast(p, Vector3.down, out var h, 12f, SolidMask, QueryTriggerInteraction.Ignore)) continue;
            if (h.normal.y < 0.85f || h.point.y < minY || h.collider.gameObject.layer == PickupLayer || h.collider.gameObject.layer == 17) continue;
            if (!(h.collider is TerrainCollider) && !h.collider.gameObject.isStatic) continue;   // ground and static floors only
            var ter = Terrain.activeTerrain;
            if (ter != null && h.point.y - (ter.SampleHeight(h.point) + ter.transform.position.y) > 0.8f) continue;   // not on a roof or a table
            var rot = Pose(pool, rnd.Next(360));
            Shape(g, rot, out float bottom, out var centre, out var half);
            var pos = new Vector3(h.point.x - centre.x, h.point.y - bottom + 0.005f, h.point.z - centre.z);
            if (!Clear(pos, centre, half, h.collider.transform, g)) continue;
            Switch(g, pos, rot, where);
            return true;
        }
        log.Add("WARNING no ground for " + pool + " " + where);
        Untake(pool, g);
        return false;
    }

    static Transform Find(string name)
    {
        var t = Object.FindObjectsOfType<Transform>(true).FirstOrDefault(x => x.name == name);
        if (t == null) log.Add("WARNING no " + name);
        return t;
    }

    // the picnic table whose model is nearest a point (several share a name)
    static Transform TableNear(Vector3 p)
    {
        var t = Object.FindObjectsOfType<Transform>(true).Where(x => x.name.StartsWith("wooden_picnic_table") && x.GetComponentInChildren<Collider>(true) != null)
            .OrderBy(x => (x.position - p).sqrMagnitude).FirstOrDefault();
        while (t != null && t.parent != null && t.parent.name.StartsWith("wooden_picnic_table")) t = t.parent;   // the whole table, both LODs' colliders
        return t;
    }

    static Vector3 Place(string label)
    {
        var cc = Object.FindObjectOfType<CampCounselor>(true);
        for (int i = 0; i < cc.places.Length; i++) if (cc.placeNames[i] == label && cc.places[i] != null) return cc.places[i].position;
        log.Add("WARNING no place " + label); return Vector3.zero;
    }

    // ---- what goes where ------------------------------------------------------------------------------------------
    static string[] SiteTables() { return Enumerable.Range(1, 15).Select(i => "A" + i + "_table").ToArray(); }

    static Vector3 PadCentre(int site, out float yaw)
    {
        var pads = Object.FindObjectsOfType<Transform>(true).Where(t => t.name == "A" + site + "_tentpad_timber").ToList();
        yaw = pads.Count > 0 ? pads[0].eulerAngles.y : 0f;
        if (pads.Count == 0) return Vector3.zero;
        var c = Vector3.zero; foreach (var p in pads) c += p.position; return c / pads.Count;
    }

    static void Tents()
    {
        var tms = Object.FindObjectsOfType<TentManager>(true).OrderBy(t => t.name).ToList();
        int n = 0;
        foreach (var tm in tms)
        {
            if (tm.bag == null || tm.pool == null) { log.Add("WARNING tent " + tm.name + " without bag or pool"); continue; }
            var g = tm.bag.gameObject;
            var p = tm.pool;
            Undo.RecordObject(p, "no admin"); p.Pool = p.Pool.Where(x => x != g).ToArray(); EditorUtility.SetDirty(p);
            n++;
            Vector3 at; float yaw;
            if (n <= 15) at = PadCentre(n, out yaw);
            else { yaw = 30f * n; at = new Vector3(-99f + 3.2f * (n - 16), 3f, -12f); }   // stage camp: a row west of the camp tables
            var spot = new GameObject("KitSpot_" + tm.name).transform; spot.SetParent(root, false);
            if (!Physics.Raycast(at + Vector3.up * 3f, Vector3.down, out var h, 8f, SolidMask, QueryTriggerInteraction.Ignore)) { log.Add("WARNING no ground at " + at); continue; }
            spot.SetPositionAndRotation(h.point, Quaternion.Euler(0, yaw, 0));
            Undo.RecordObject(tm, "no admin"); tm.kitSpot = spot; EditorUtility.SetDirty(tm);
            var rot = Quaternion.Euler(0, yaw - g.transform.eulerAngles.y, 0) * g.transform.rotation;   // as parked, turned to the pad
            Shape(g, rot, out float bottom, out var centre, out var half);
            Switch(g, new Vector3(h.point.x - centre.x, h.point.y - bottom + 0.005f, h.point.z - centre.z), rot, n <= 15 ? "on the A" + n + " tent pad" : "at the stage camp");
        }
    }

    static readonly string[] BagPools = { "Bags_green", "Bags_navy", "Bags_red", "Bags_mustard", "Bags_brown", "Bags_grey" };

    static void Sites()
    {
        var tables = SiteTables();
        for (int i = 0; i < tables.Length; i++)
        {
            var t = Find(tables[i]); if (t == null) continue;
            string w = "on the " + tables[i];
            // the sleeping bags lie on the ground between the tent pad and the table (too long for the table top, and
            // off the pad, where the tent unrolls)
            var mid = Vector3.Lerp(PadCentre(i + 1, out _), t.position, 0.5f);
            Ground(BagPools[(2 * i) % 6], mid, 0f, 2.4f, "between the A" + (i + 1) + " tent pad and table");
            Ground(BagPools[(2 * i + 1) % 6], mid, 0f, 2.4f, "between the A" + (i + 1) + " tent pad and table");
            OnTop("WoodenLanterns", t, w);
            OnTop("Matchbox", t, w);
        }
    }

    static void AtSpot(string pool, int k)
    {
        var g = Take(pool); if (g == null) return;
        int i = poolIdx[pool]; var sp = shack.spots[i];
        Vector3 pos = sp.position + sp.rotation * (shack.spread[i] * (k - 1.5f));
        Switch(g, pos, sp.rotation, "at the shack's " + sp.name);
    }

    static void Shack()
    {
        // ten sleeping bags in two piles of five on the shack's floor by the bag spot, one boombox and one
        // flashlight on the shack's table, one hurricane lantern at its spot; no tapes, no fire kit (Cor)
        var bagSpot = shack.spots[poolIdx["Bags_green"]];
        if (Physics.Raycast(bagSpot.position + Vector3.up * 0.5f, Vector3.down, out var bh, 3f, SolidMask, QueryTriggerInteraction.Ignore))
        {
            // two pile spots on the shack's floor near the bag spot, each with a free 0.7 m x 1.3 m column (no table,
            // wall or shelf in it) and 0.75 m apart
            var floor = bh.collider;
            var piles = new List<Vector3>();
            for (float r = 0f; r <= 1.5f && piles.Count < 2; r += 0.1f)
                for (int a = 0; a < 16 && piles.Count < 2; a++)
                {
                    var c = bh.point + Quaternion.Euler(0, a * 22.5f, 0) * Vector3.forward * r;
                    if (piles.Any(q => (q - c).sqrMagnitude < 0.75f * 0.75f)) continue;
                    if (!Physics.Raycast(c + Vector3.up * 0.3f, Vector3.down, out var fh, 0.6f, SolidMask, QueryTriggerInteraction.Ignore) || fh.collider != floor) continue;
                    var hits = Physics.OverlapBox(fh.point + Vector3.up * 0.7f, new Vector3(0.35f, 0.65f, 0.35f), Quaternion.identity, SolidMask, QueryTriggerInteraction.Ignore);
                    if (hits.Any(x => x != floor && !(x is TerrainCollider))) continue;
                    piles.Add(fh.point);
                }
            int[] per = { 2, 2, 2, 2, 1, 1 };
            var order = new List<string>(); for (int c = 0; c < 6; c++) for (int j = 0; j < per[c]; j++) order.Add(BagPools[c]);
            float[] lvl = { 0, 0 };
            for (int k = 0; k < order.Count; k++)
            {
                int pile = piles.Count == 2 ? k % 2 : 0;
                if (piles.Count == 0) { log.Add("WARNING no free floor in the shack for the sleeping bags"); break; }
                var g = Take(order[k]); if (g == null) continue;
                var rot = Pose(order[k], 0f);
                Shape(g, rot, out float bottom, out var centre, out var half);
                var at = piles[pile];
                var pos = new Vector3(at.x - centre.x, at.y + lvl[pile] - bottom + 0.003f, at.z - centre.z);
                lvl[pile] += half.y * 2f + 0.002f;
                Switch(g, pos, rot, "on the shack's floor, pile " + (pile + 1));
            }
        }
        else log.Add("WARNING nothing under the shack's bag spot");
        var lampSpot = shack.spots[poolIdx["Flashlights"]];
        Transform table = null;
        if (Physics.Raycast(lampSpot.position + Vector3.up * 0.3f, Vector3.down, out var th, 2f, SolidMask, QueryTriggerInteraction.Ignore))
        {
            table = th.collider.transform;   // the collider's own object has no renderer: climb to the one that does
            while (table.parent != null && table.GetComponentsInChildren<Renderer>(true).Length == 0) table = table.parent;
        }
        AtSpot("HurricaneLanterns", 1);   // first, so the boombox and flashlight keep clear of it
        foreach (var pool in new[] { "Boomboxes", "Flashlights" })
            if (table == null || !OnTop(pool, table, "on the shack's table"))
                Ground(pool, shack.centre.position, 0.3f, 1.6f, "on the shack's floor");
    }

    static void Kitchen()
    {
        var stage = Find("StageTable");
        var dish = TableNear(new Vector3(-87, 2, 1));
        var fire = TableNear(new Vector3(-91, 2, 4));
        string ws = "on the stage camp table", wd = "on the camp table by the stage", wf = "on the camp table by the marshmallows";
        foreach (var p in new[] { "Skillet", "Skillet", "CookingPot", "CookingPot", "RiceCooker", "RiceSpoon", "Knife", "Knife", "CuttingBoard", "CuttingBoard" }) OnTop(p, stage, ws);
        foreach (var p in new[] { "Plate", "Plate", "Plate", "Bowls", "Bowls", "Bowls", "Mugs", "Mugs", "Mugs", "Mugs", "Mugs", "Mugs" }) OnTop(p, dish, wd);
        for (int i = 0; i < 6; i++) { OnTop("Forks", dish, wd); OnTop("EatSpoons", dish, wd); }
        // not perishable, not found elsewhere
        foreach (var p in new[] { "Bread", "Bread", "Corn", "Corn", "Corn", "HurricaneLanterns" }) OnTop(p, stage, ws);
        foreach (var p in new[] { "RoastSticks", "RoastSticks", "RoastSticks", "RoastSticks", "RoastSticks", "RoastSticks", "MallowBags", "MallowBags" }) OnTop(p, fire, wf);
        Cooler(new[] { "Chicken", "Chicken", "Chicken", "BurgerPatties", "BurgerPatties", "BurgerPatties", "Eggs", "Eggs", "Eggs", "Eggs", "Lettuce", "Lettuce", "Tomatoes", "Tomatoes", "Tomatoes" });
    }

    // inside the stage camp cooler (lid open, R11 cooler): a grid over its floor, rays down (stacking on what is in)
    static void Cooler(string[] pools)
    {
        var cooler = Find("Cooler"); if (cooler == null) return;
        var body = cooler.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(m => m.sharedMesh != null && m.sharedMesh.name == "esky_cooler");
        if (body == null) { log.Add("WARNING no cooler body"); return; }
        Transform b = body.transform;
        float rim = b.TransformPoint(new Vector3(0, 0.28f, 0)).y;
        foreach (var pool in pools)
        {
            var g = Take(pool); if (g == null) continue;
            bool ok = false;
            var pts = new List<Vector3>();
            for (float x = -0.29f; x <= 0.29f; x += 0.058f) for (float z = -0.13f; z <= 0.13f; z += 0.065f) pts.Add(new Vector3(x, 0.5f, z));
            foreach (var lp in pts.OrderBy(_ => rnd.Next()))
            {
                var p = b.TransformPoint(lp);
                if (!Physics.Raycast(p, Vector3.down, out var h, 1f, SolidMask | (1 << PickupLayer), QueryTriggerInteraction.Ignore)) continue;
                if (!(h.collider.transform.IsChildOf(cooler) || h.collider.gameObject.layer == PickupLayer)) continue;
                var rot = Pose(pool, rnd.Next(360));
                Shape(g, rot, out float bottom, out var centre, out var half);
                var pos = new Vector3(h.point.x - centre.x, h.point.y - bottom + 0.003f, h.point.z - centre.z);
                if (pos.y + centre.y + half.y > rim + 0.02f) continue;   // stays below the rim
                // inside the walls
                var lc = b.InverseTransformPoint(pos + centre);
                if (Mathf.Abs(lc.x) + half.x > 0.345f || Mathf.Abs(lc.z) + half.z > 0.2f) continue;
                if (!Clear(pos, centre, half, h.collider.transform, g)) continue;
                Switch(g, pos, rot, "in the stage camp cooler");
                ok = true; break;
            }
            if (!ok) { log.Add("WARNING no room in the cooler for " + pool); Untake(pool, g); }
        }
    }

    static void FireKit()
    {
        // Loop A: buckets by three fire rings, the small things on the tables / food lockers
        foreach (var s in new[] { 3, 8, 13 }) { var r = Find("A" + s + "_firering_rocks"); if (r) Ground("Bucket", r.position, 1.2f, 2f, "by the A" + s + " fire ring"); }
        foreach (var s in new[] { 5, 11 }) { var t = Find("A" + s + "_food_locker"); if (t) OnTop("Lighter", t, "on the A" + s + " food locker"); }
        foreach (var s in new[] { 1, 9 }) { var t = Find("A" + s + "_food_locker"); if (t) { OnTop("FireSteel", t, "on the A" + s + " food locker"); OnTop("Flint", t, "on the A" + s + " food locker"); } }
        foreach (var s in new[] { 2, 7, 12, 15 }) { var t = Find("A" + s + "_food_locker"); if (t) { OnTop("FireStarters", t, "on the A" + s + " food locker"); OnTop("FireStarters", t, "on the A" + s + " food locker"); } }
        foreach (var s in new[] { 4, 14 }) { var t = Find("A" + s + "_food_locker"); if (t) OnTop("KitchenRoll", t, "on the A" + s + " food locker"); }
        // around the map, on the ground by each place
        Ground("Lighter", Place("the bus stop"), 1.5f, 4f, "by the bus stop");
        Ground("KitchenRoll", Place("the bus stop"), 1.5f, 4f, "by the bus stop");
        Ground("FireSteel", Place("the river bridge"), 1.5f, 4f, "by the river bridge");
        Ground("Flint", Place("the river bridge"), 1.5f, 4f, "by the river bridge");
        Ground("FireStarters", Place("the river bridge"), 1.5f, 4f, "by the river bridge");
        Ground("FireStarters", Place("the river bridge"), 1.5f, 4f, "by the river bridge");
        Ground("KitchenRoll", Place("the ranger cabin"), 1.5f, 4f, "by the ranger cabin");
        Ground("FireSteel", Place("the old hut"), 1.5f, 4f, "by the old hut");
        Ground("Flint", Place("the old hut"), 1.5f, 4f, "by the old hut");
        Ground("Lighter", Place("the mossy hut"), 1.5f, 4f, "by the mossy hut");
        Ground("Bucket", Place("the pier cabin"), 1.5f, 4f, "by the pier cabin");
        Ground("FireStarters", Place("the trail cabin"), 1.5f, 4f, "by the trail cabin");
        Ground("FireStarters", Place("the trail cabin"), 1.5f, 4f, "by the trail cabin");
        var fire = TableNear(new Vector3(-91, 2, 4));
        Ground("Bucket", fire.position, 1.6f, 3f, "by the camp table at the marshmallows");
        OnTop("KitchenRoll", TableNear(new Vector3(-87, 2, 1)), "on the camp table by the stage");
    }

    static void Lake()
    {
        // the shore by the pier cabin, above the water line (the lake stands at -10.894; the toy beach on the west shore
        // lies just under it)
        var at = Place("the pier cabin");
        for (int i = 0; i < 4; i++) Ground("InnerTubes", at, 2f, 9f, "on the shore by the pier cabin", -10.75f);
        for (int i = 0; i < 4; i++) Ground("PoolNoodles", at, 2f, 9f, "on the shore by the pier cabin", -10.75f);
    }

    static void Cans()
    {
        Ground("TrashBags", new Vector3(-77.3f, 2.4f, 5.5f), 1f, 2.5f, "by the shack");
        Ground("TrashBags", Find("StageTable").position, 2.2f, 3.2f, "by the stage camp table");
        Ground("TrashBags", Place("the bus stop"), 1.5f, 3.5f, "by the bus stop");
        foreach (var s in new[] { 3, 8, 13 }) { var t = Find("A" + s + "_food_locker"); if (t) Ground("TrashBags", t.position, 1f, 1.8f, "by the A" + s + " food locker"); }
    }

    static void Boards()
    {
        var cc = Object.FindObjectOfType<CampCounselor>(true);
        var spawnerBoard = Object.FindObjectsOfType<ShackButton>(true).Select(b => b.GetComponentInParent<Canvas>(true)).First().transform.parent.gameObject;
        var counselorBoard = cc.boardCanvas != null ? cc.boardCanvas.transform.parent.gameObject : null;
        Undo.RecordObject(spawnerBoard, "no admin"); spawnerBoard.SetActive(false);
        log.Add("off: " + spawnerBoard.name + " (" + spawnerBoard.transform.parent?.name + ")");
        if (counselorBoard != null) { Undo.RecordObject(counselorBoard, "no admin"); counselorBoard.SetActive(false); log.Add("off: " + counselorBoard.name); }
        // no teleport boards (Cor 12-11)
        foreach (var t in Object.FindObjectsOfType<Transform>(true).Where(x => x.name == "TeleportBoard").ToList())
        { Undo.RecordObject(t.gameObject, "no admin"); t.gameObject.SetActive(false); log.Add("off: TeleportBoard @" + t.position.ToString("F0")); }
        // no haunt board (Cor 12-11)
        var haunt = Find("HauntBoard");
        if (haunt != null) { Undo.RecordObject(haunt.gameObject, "no admin"); haunt.gameObject.SetActive(false); log.Add("off: HauntBoard"); }
        // what stays counselor-only: nothing but what lived on the boards switched off
        Undo.RecordObject(cc, "no admin");
        var keepC = cc.staffCanvases.Where(c => c != null && c.transform.IsChildOf(spawnerBoard.transform)).ToArray();
        foreach (var c in cc.staffCanvases.Where(c => c != null && !keepC.Contains(c))) { log.Add("open to everyone: " + c.transform.parent.name + " @" + c.transform.position.ToString("F0")); c.enabled = true; EditorUtility.SetDirty(c); }
        var keepCol = cc.staffColliders.Where(c => c != null && c.transform.IsChildOf(spawnerBoard.transform)).ToArray();
        foreach (var c in cc.staffColliders.Where(c => c != null && !keepCol.Contains(c))) { c.enabled = true; EditorUtility.SetDirty(c); }
        cc.staffCanvases = keepC; cc.staffColliders = keepCol;
        EditorUtility.SetDirty(cc);
        // CanvasNear's counselor gate: the open boards must never be blocked
        foreach (var cn in Object.FindObjectsOfType<CanvasNear>(true)) if (cn.blocked) { Undo.RecordObject(cn, "no admin"); cn.blocked = false; EditorUtility.SetDirty(cn); log.Add("unblocked CanvasNear " + cn.name); }
    }
}
