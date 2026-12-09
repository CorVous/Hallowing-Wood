using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRCLightVolumes;
using Object = UnityEngine.Object;

// Round 20 (Cor 12-03): "start clearing out the camping area for actual staging, just keep the hut, a few tables,
// [a display tent] with white coverings"; "nothing" else stays at the walk-in camp, "everything we need should be
// spawnable", "3 tables, one table under tent, tent next to supply shack". Edits the open scene
// (Assets/Campsite/TestForestVRC.unity) in place; idempotent; does not save. Run it AFTER R9Boxes (and every other patch).
// Only the walk-in camp is touched (CampC, CampR); LoreKit is never touched.
//  Kept   the supply shack (BuildingsKit/Woodshed, all of it), the three picnic tables: ForestFloor/wooden_picnic_table
//         (+ PicnicTableTop, its colliders), CookingKit/Table, and a copy of it StageCamp/StageTable under the tent spot.
//         CookingKit/Kitchen (CookKitchen) stays: every food and dish in the world uses it. The fire pool
//         (CampfireKit/Campfire_*, FireManager), LitterManager, CampLights, the kindling pool and the natural ground cover stay.
//  Spawnable  the camp kit's live objects (not copies, so every manager's arrays stay valid) move into VRCObjectPools under
//         BuildingsKit/Woodshed/Supply/CampKit, parked out of sight, with a "Camp kit" board on the shack's outside wall and
//         a plank counter under it; a second ShackSpawner hands them out (Take / Put the kit back). Counselors only, like
//         the shack's other boards. Fire starters, matchbox, lighter, flint, fire steel, kitchen roll, bucket, fire ring
//         rocks, axe, skillet, cooking pot, bowls, knife, cutting board, plate, chicken tray, cup noodles, potatoes,
//         tomatoes, corn, mushrooms, lettuce, bread, burger patties, eggs, chicken, sardine tins, sauce bottles, trash bags.
//  Removed  tarp shelter, water barrel, stone fire pit, cook fire marker, the tent kit (TentKit, all), camp woodpile and
//         its firewood sets, sticks and cones in camp, stools, barrels, wooden bucket and crate, table lanterns, the
//         chalkboard, rice cooker and rice spoon, the cleanup spot, the camp teleport spots (Campfire, Cooking table,
//         Cleanup spot) and their rows on every teleport board. Litter lying in camp is moved out into the forest
//         (its chunk's synced pose too), never deleted (litter ids are fixed).
//  Moved  the wagon (PH_wagon + PH_wagon_handle) and the two floats to the camp's edge, same way round.
//  References  before anything is destroyed: FireManager's parallel fuel arrays are filtered together, its stone pit is
//         switched off (pitRadius 0); CampLights' lights / baseIntensity / alwaysOn together; CookKitchen.fire -> the
//         kitchen itself (campfires drive the heat); then EVERY MonoBehaviour in the scene is swept: array entries that
//         point at a removed object are taken out (never left null), single references are cleared and logged, list
//         elements holding one (the scene descriptor's NetworkIDs) are removed. Light Volumes registry order resynced.
//  StageTentSpot  StageCamp/StageTentSpot: an empty at the display tent's footprint centre beside the shack (on the side
//         away from the door), +Z = the tent's open front, pointing away from the shack; footprint 4.6 x 3.1 m clear of
//         the shack (measured from the shed's meshes, roof overhang included).
// Every deleted path and every rewired reference goes to the log file given to Apply(logPath).
public static class R9Stage
{
    public const string DefaultLog = "D:/VRChat Worlds/Campsite/mech/r20stage/R9Stage_log.txt";
    static readonly Vector3 CampC = new Vector3(-84f, 0f, -6f);
    const float CampR = 15f;
    const int PickupLayer = 13, Foliage = 23;
    const float TentW = 4.6f, TentD = 3.1f, TentGap = 0.35f;
    const float BoardW = 1.5f, BoardH = 0.9f, CounterTop = 0.85f, CounterLen = 2.0f, CounterDepth = 0.5f;

    static List<string> log;
    static HashSet<Object> dead;

    [MenuItem("Campsite/Patches/R9Stage (clear the walk-in camp for staging)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply() { return Apply(DefaultLog); }

    public static string Apply(string logPath)
    {
        log = new List<string>();
        var scene = EditorSceneManager.GetActiveScene();
        var shed = GameObject.Find("BuildingsKit/Woodshed")?.transform;
        var supply = shed != null ? shed.Find("Supply") : null;
        if (shed == null || supply == null) return Finish("[R9Stage] no BuildingsKit/Woodshed/Supply: nothing done", logPath);
        Physics.SyncTransforms();

        // 1. the kit into pools (live objects, reparented; nothing destroyed yet)
        var kitRoot = supply.Find("CampKit"); if (kitRoot == null) { kitRoot = new GameObject("CampKit").transform; kitRoot.SetParent(supply, false); }
        kitRoot.localPosition = Vector3.zero; kitRoot.localRotation = Quaternion.identity;
        var rows = Try("pools", () => Pools(kitRoot)) ?? new List<Row>();

        // 2. what goes
        var doomed = Doomed();
        dead = new HashSet<Object>();
        foreach (var g in doomed)
            foreach (var t in g.GetComponentsInChildren<Transform>(true))
            { dead.Add(t.gameObject); foreach (var c in t.GetComponents<Component>()) if (c != null) dead.Add(c); }
        log.Add($"doomed: {doomed.Count} roots, {dead.Count(o => o is GameObject)} GameObjects in all");

        // 3. references, before anything is destroyed
        Try("teleport rows", () => { TeleportRows(); return 0; });
        Try("fire manager", () => { FireArrays(); return 0; });
        Try("camp lights", () => { LightArrays(); return 0; });
        Try("kitchen", () => { Kitchen(); return 0; });
        Try("sweep", () => { Sweep(); return 0; });

        // 4. destroy
        foreach (var g in doomed)
        {
            if (g == null) continue;
            if (PrefabUtility.IsPartOfPrefabInstance(g) && !PrefabUtility.IsOutermostPrefabInstanceRoot(g)) { log.Add("WARNING kept (inside a prefab instance): " + PathOf(g.transform)); continue; }
            log.Add("deleted " + PathOf(g.transform) + Kids(g));
            Object.DestroyImmediate(g);
        }
        Physics.SyncTransforms();
        Try("network ids", () => { NetworkIds(); return 0; });
        Try("light volumes", () => { LightVolumes(); return 0; });

        // 5. what moves
        Try("litter", () => { Litter(); return 0; });
        Try("cart", () => { Cart(); return 0; });

        // 6. the tent spot, its table, the kit board
        int side = 1;
        Try("tent spot", () => { side = TentSpot(shed); return 0; });
        Try("kit board", () => { KitBoard(shed, supply, kitRoot, rows, -side); return 0; });

        EditorSceneManager.MarkSceneDirty(scene);
        return Finish("[R9Stage] " + string.Join("\n  ", log), logPath);
    }

    static string Finish(string s, string logPath)
    {
        Debug.Log(s);
        try { if (!string.IsNullOrEmpty(logPath)) { Directory.CreateDirectory(Path.GetDirectoryName(logPath)); File.WriteAllText(logPath, s.Replace("\n  ", "\n") + "\n"); } }
        catch (System.Exception e) { Debug.LogWarning("[R9Stage] log file: " + e.Message); }
        return s;
    }

    static T Try<T>(string what, System.Func<T> f)
    {
        try { return f(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); return default; }
    }

    // ================================================================================================================ helpers
    static string PathOf(Transform t) { var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }
    static string Kids(GameObject g) { int n = g.GetComponentsInChildren<Transform>(true).Length - 1; return n > 0 ? $" (+{n} children)" : ""; }
    static GameObject Root(string name) => EditorSceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(r => r.name == name);
    static Transform Find(string path)
    {
        var parts = path.Split('/'); var r = Root(parts[0]); if (r == null) return null;
        var t = r.transform;
        for (int i = 1; i < parts.Length && t != null; i++) t = t.Find(parts[i]);
        return t;
    }
    static List<Transform> Children(string path, string regex = null)
    {
        var p = Find(path); if (p == null) return new List<Transform>();
        var re = regex != null ? new Regex(regex) : null;
        return p.Cast<Transform>().Where(c => re == null || re.IsMatch(c.name)).ToList();
    }
    static float Flat(Vector3 a, Vector3 b) { a.y = 0; b.y = 0; return Vector3.Distance(a, b); }
    static bool InCamp(Transform t, float extra = 0f) => Flat(t.position, CampC) < CampR + extra;

    static float Ground(float x, float z, float from = 60f)
    {
        var t = Terrain.activeTerrain;
        float y = t != null ? t.SampleHeight(new Vector3(x, 0, z)) + t.transform.position.y : -1e4f;
        var hits = Physics.RaycastAll(new Vector3(x, from, z), Vector3.down, 200f, ~(1 << Foliage | 1 << PickupLayer), QueryTriggerInteraction.Ignore);
        foreach (var h in hits) if (h.collider is TerrainCollider) y = Mathf.Max(y, h.point.y);
        return y;
    }

    static void Pull(UdonSharpBehaviour b) { if (b != null) UdonSharpEditorUtility.CopyUdonToProxy(b); }
    static void Push(UdonSharpBehaviour b) { if (b == null) return; UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b); }

    // ================================================================================================================ pools
    class Row { public string label; public VRCObjectPool pool; public bool big; }

    // name, board label, ground spot (big), the objects pooled, the dependents that move along (hidden pieces, matches...)
    static List<Row> Pools(Transform kitRoot)
    {
        var rows = new List<Row>();
        var kit = "CampfireKit/Kit";
        List<GameObject> G(IEnumerable<Transform> ts) => ts.Where(t => t != null).Select(t => t.gameObject).ToList();
        List<GameObject> Food(string regex) => G(Children("TableFood", regex));
        List<GameObject> Pieces(List<GameObject> wholes)
        {
            var o = new List<GameObject>();
            foreach (var w in wholes)
            {
                var f = w.GetComponent<CookFood>(); if (f == null) continue; Pull(f);
                if (f.split != null) o.AddRange(f.split.Where(s => s != null).Select(s => s.gameObject));
                var st = w.GetComponent<SardineTin>();
                if (st != null) { Pull(st); if (st.fish != null) o.AddRange(st.fish.Where(s => s != null).Select(s => s.gameObject)); }
            }
            return o;
        }
        void Add(string name, string label, bool big, System.Func<List<GameObject>> src, System.Func<List<GameObject>, List<GameObject>> deps = null)
        {
            var pt = kitRoot.Find(name);
            VRCObjectPool pool = pt != null ? pt.GetComponent<VRCObjectPool>() : null;
            var list = pool != null && pool.Pool != null ? pool.Pool.Where(x => x != null).ToList() : new List<GameObject>();
            if (list.Count == 0)
            {
                var s = src().Where(g => g != null).Distinct().ToList();
                if (s.Count == 0) { log.Add($"pool {name}: WARNING nothing found to pool, no row"); return; }
                if (pt == null) { pt = new GameObject(name).transform; pt.SetParent(kitRoot, false); }
                pool = R6Ens.Get<VRCObjectPool>(pt.gameObject);
                var d = deps != null ? deps(s).Where(g => g != null && !s.Contains(g)).Distinct().ToList() : new List<GameObject>();
                foreach (var g in s) { log.Add($"pooled {PathOf(g.transform)} -> {PathOf(pt)}"); g.transform.SetParent(pt, true); }
                if (d.Count > 0)
                {
                    var hold = pt.Find("hidden"); if (hold == null) { hold = new GameObject("hidden").transform; hold.SetParent(pt, false); }
                    foreach (var g in d) { log.Add($"moved along (hidden, not pooled) {PathOf(g.transform)} -> {PathOf(hold)}"); g.transform.SetParent(hold, true); }
                }
                list = s;
            }
            else log.Add($"pool {name}: already made ({list.Count})");
            for (int i = 0; i < list.Count; i++)
                list[i].transform.position = new Vector3(pt.position.x + rows.Count * 0.6f + i * 0.25f, -50f, pt.position.z);   // parked until spawned
            pool.Pool = list.ToArray(); EditorUtility.SetDirty(pool);
            rows.Add(new Row { label = label, pool = pool, big = big });
        }

        // fire
        Add("FireStarters", "Fire starter", false, () => G(Children(kit, @"^fire_starter")));
        Add("Matchbox", "Matchbox", false, () => G(Children(kit, @"^matchbox$")), s =>
        {
            var o = new List<GameObject>();
            foreach (var g in s) { var mb = g.GetComponent<FireMatchbox>(); if (mb == null) continue; Pull(mb); if (mb.matches != null) o.AddRange(mb.matches.Where(m => m != null && !m.transform.IsChildOf(g.transform)).Select(m => m.gameObject)); }
            return o;
        });
        Add("Lighter", "Lighter", false, () => G(Children(kit, @"^lighter$")));
        Add("Flint", "Flint", false, () => G(Children(kit, @"^flint$")));
        Add("FireSteel", "Fire steel", false, () => G(Children(kit, @"^steel$")));
        Add("KitchenRoll", "Kitchen roll", false, () => G(Children(kit, @"^kitchen_roll$")), s =>
        {
            var o = G(Children(kit, @"^towel_end$"));
            foreach (var g in s) { var r = g.GetComponent<FireTowelRoll>(); if (r == null) continue; Pull(r); if (r.sheets != null) o.AddRange(r.sheets.Where(m => m != null && !m.transform.IsChildOf(g.transform)).Select(m => m.gameObject)); }
            o.AddRange(G(Children(kit, @"^paper_towel")));
            return o;
        });
        Add("Bucket", "Water bucket", true, () => G(Children(kit, @"^bucket$")));
        Add("FireRocks", "Fire ring rock", true, () => G(Children(kit, @"^rock")));
        Add("Axe", "Axe", true, () => G(new[] { Find("ForestFloor/Axe") }));
        // cooking
        Add("Skillet", "Skillet", false, () => G(new[] { Find("CookingKit/Skillet") }));
        Add("CookingPot", "Cooking pot", true, () => G(new[] { Find("CookingKit/Cooking pot") }));
        Add("Bowls", "Bowl", false, () => G(new[] { Find("CookingKit/BowlBlue"), Find("CookingKit/BowlRed"), Find("TableFood/Enamel bowl"), Find("TableFood/Ceramic bowl") }));
        Add("Knife", "Knife", false, () => G(new[] { Find("CookingKit/Knife") }));
        Add("CuttingBoard", "Cutting board", false, () => G(new[] { Find("TableFood/Cutting board") }));
        Add("Plate", "Plate", false, () => G(new[] { Find("TableFood/Plate") }));
        Add("ChickenTray", "Chicken tray", false, () => G(new[] { Find("TableFood/PH_chicken_tray") }));
        Add("CupNoodles", "Cup noodles", false, () => G(new[] { Find("Placeholders/PH_top_ramen"), Find("Placeholders/PH_cup_noodles_2"), Find("Placeholders/PH_cup_noodles_3") }));
        // food: the wholes pooled, their hidden cut pieces along
        Add("Potatoes", "Potato", false, () => Food(@"^Potato \d+$"), Pieces);
        Add("Tomatoes", "Tomato", false, () => Food(@"^Tomato \d+$"), Pieces);
        Add("Corn", "Corn", false, () => Food(@"^Corn \d+$"), Pieces);
        Add("Mushrooms", "Mushroom", false, () => Food(@"^Mushroom \d+$"), Pieces);
        Add("Lettuce", "Lettuce", false, () => Food(@"^Lettuce \d+$"), Pieces);
        Add("Bread", "Bread slice", false, () => Food(@"^Bread slice \d+$"), Pieces);
        Add("BurgerPatties", "Burger patty", false, () => Food(@"^Burger patty \d+$"), Pieces);
        Add("Eggs", "Egg", false, () => Food(@"^Egg \d+$"), Pieces);
        Add("Chicken", "Chicken breast", false, () => Food(@"^Chicken breast \d+$"), Pieces);
        Add("SardineTins", "Sardine tin", false, () => Food(@"^Sardine tin \d+$"), Pieces);
        Add("Sauces", "Sauce bottle", false, () => G(new[] { "PH_sriracha", "PH_bbq_sauce", "PH_mayo", "PH_tobasko", "PH_flinchs_mustard", "PH_squeeze_ketchup", "PH_squeeze_mustard", "PH_heinous_ketchup" }
            .SelectMany(n => new[] { Find("TableFood/" + n), Find("Placeholders/" + n) })));
        // litter
        Add("TrashBags", "Trash bag", true, () => G(Children("LitterKit/CleanupSpot", @"^TrashCan")));

        // food that sat in a dish at the table (the chicken in its tray) comes out loose: the dish is pooled on its own
        foreach (var r in rows)
            foreach (var g in r.pool.Pool)
            {
                var f = g != null ? g.GetComponent<CookFood>() : null; if (f == null) continue;
                Pull(f);
                if (f.vesselIdx != -1 || f.baseIdx != -1) { log.Add($"{PathOf(g.transform)}: vesselIdx {f.vesselIdx} / baseIdx {f.baseIdx} -> -1 (spawns loose)"); f.vesselIdx = -1; f.baseIdx = -1; f.localPos = Vector3.zero; Push(f); }
            }
        log.Add($"pools: {rows.Count} rows, {rows.Sum(r => r.pool.Pool.Length)} items: " + string.Join(", ", rows.Select(r => r.label + " x" + r.pool.Pool.Length)));
        return rows;
    }

    // ================================================================================================================ doomed
    static List<GameObject> Doomed()
    {
        var d = new List<Transform>();
        void P(string p) { var t = Find(p); if (t != null) d.Add(t); }
        P("CampfireKit/PH_tarp_shelter"); P("CampfireKit/PH_water_barrel");
        P("CookingKit/CookFire");
        foreach (var c in Children("CookingKit")) if (c.name != "Kitchen" && c.name != "Table" && c.name != "CookFire") d.Add(c);   // anything the pools left
        P("TableFood");                                                    // what is left: rice cooker, rice spoon
        P("TentKit");
        P("Woodcutting/CampWoodpile");
        foreach (var s in Children("Woodcutting/Firewood"))
            if (s.childCount > 0 && s.Cast<Transform>().All(k => InCamp(k))) d.Add(s);
        foreach (var c in Children("Woodcutting/Sticks and cones")) if (InCamp(c)) d.Add(c);
        foreach (var c in Children("LightsKit", @"^TableLantern")) d.Add(c);
        foreach (var n in new[] { "Campfire", "Cooking table", "Cleanup spot" }) P("LightsKit/TeleportSpots/" + n);
        var keepPH = new[] { "PH_wagon", "PH_wagon_handle", "PH_innertube", "PH_pool_noodle" };
        foreach (var c in Children("Placeholders")) if (InCamp(c, 2f) && !keepPH.Contains(c.name)) d.Add(c);
        foreach (var c in Children("ForestFloor", @"^(folding_wooden_stool|stone_fire_pit|wooden_barrels|wooden_bucket|wooden_crate)")) if (InCamp(c)) d.Add(c);
        P("LitterKit/CleanupSpot");
        var kit = Find("CampfireKit/Kit");
        if (kit != null)
        {
            var left = kit.Cast<Transform>().ToList();
            if (left.Count == 0) d.Add(kit);
            else foreach (var c in left) if (InCamp(c)) d.Add(c);
        }
        // never LoreKit, never the shack, never the kept tables
        var keep = new[] { "LoreKit", "BuildingsKit" };
        return d.Where(t => t != null && !keep.Contains(t.root.name)).Select(t => t.gameObject).Distinct()
            .Where(g => !d.Any(o => o.gameObject != g && g.transform.IsChildOf(o)))   // outermost only
            .ToList();
    }

    static bool Dead(Object o) => o != null && (dead.Contains(o) || (o is Component c && dead.Contains(c.gameObject)));

    // ================================================================================================================ references
    // teleport rows for the removed spots (the camp options board in the shed, the floating board at each spot); the rows
    // below move up into the gap
    static void TeleportRows()
    {
        var byCard = new Dictionary<Transform, List<CampUIButton>>();
        foreach (var b in Object.FindObjectsOfType<CampUIButton>(true))
        {
            if (Dead(b)) continue;
            Pull(b);
            if (b.target == null || b.transform.parent == null) continue;
            if (!byCard.TryGetValue(b.transform.parent, out var l)) byCard[b.transform.parent] = l = new List<CampUIButton>();
            l.Add(b);
        }
        foreach (var kv in byCard)
        {
            var rowsHere = kv.Value.OrderByDescending(b => ((RectTransform)b.transform).anchoredPosition.y).ToList();
            if (!rowsHere.Any(b => Dead(b.target))) continue;
            var slots = rowsHere.Select(b => ((RectTransform)b.transform).anchoredPosition).ToList();
            var alive = rowsHere.Where(b => !Dead(b.target)).ToList();
            foreach (var b in rowsHere.Where(b => Dead(b.target)))
            { log.Add($"teleport row removed: {PathOf(b.transform)} (to {b.target.name})"); dead.Add(b.gameObject); foreach (var c in b.GetComponentsInChildren<Component>(true)) dead.Add(c); foreach (var t in b.GetComponentsInChildren<Transform>(true)) dead.Add(t.gameObject); }
            for (int i = 0; i < alive.Count; i++) ((RectTransform)alive[i].transform).anchoredPosition = slots[i];
            foreach (var b in rowsHere.Where(b => Dead(b.target))) Object.DestroyImmediate(b.gameObject);
        }
    }

    static T[] Keep<T>(T[] a, bool[] keep) { if (a == null) return null; var o = new List<T>(); for (int i = 0; i < a.Length && i < keep.Length; i++) if (keep[i]) o.Add(a[i]); return o.ToArray(); }

    // FireManager: fuel and its parallel arrays filtered together; the stone pit off
    static void FireArrays()
    {
        foreach (var fm in Object.FindObjectsOfType<FireManager>(true))
        {
            Pull(fm);
            int n = fm.fuel != null ? fm.fuel.Length : 0;
            var keep = new bool[n]; int drop = 0;
            for (int i = 0; i < n; i++) { keep[i] = fm.fuel[i] != null && !Dead(fm.fuel[i]); if (!keep[i]) { drop++; log.Add($"FireManager fuel[{i}] removed: {(fm.fuel[i] != null ? PathOf(fm.fuel[i]) : "null")}"); } }
            if (drop > 0)
            {
                fm.fuel = Keep(fm.fuel, keep); fm.fuelKind = Keep(fm.fuelKind, keep); fm.fuelWood = Keep(fm.fuelWood, keep); fm.fuelTinder = Keep(fm.fuelTinder, keep);
                fm.fuelPickup = Keep(fm.fuelPickup, keep); fm.fuelRend = Keep(fm.fuelRend, keep); fm.fuelBase = Keep(fm.fuelBase, keep); fm.wetStart = Keep(fm.wetStart, keep);
                if (fm.fuelLitter != null) fm.fuelLitter = Keep(fm.fuelLitter, keep);   // may be shorter: only its own indexes
                if (fm.burnFire != null && fm.burnFire.Length == n) fm.burnFire = Keep(fm.burnFire, keep);
            }
            var pit = Find("ForestFloor/stone_fire_pit_rocks");
            bool pitGoing = pit == null || Dead(pit);
            if (pitGoing && fm.pitRadius > 0f)
            { log.Add($"FireManager pitPos {fm.pitPos} radius {fm.pitRadius} -> radius 0 at (0,-1000,0): the stone pit is gone"); fm.pitRadius = 0f; fm.pitPos = new Vector3(0, -1000, 0); }
            Push(fm);
            log.Add($"FireManager: fuel {n} -> {fm.fuel.Length} (parallel arrays filtered together)");
        }
    }

    // CampLights: the fixed point lights and their parallel arrays together
    static void LightArrays()
    {
        foreach (var cl in Object.FindObjectsOfType<CampLights>(true))
        {
            Pull(cl);
            int n = cl.lights != null ? cl.lights.Length : 0;
            var keep = new bool[n]; int drop = 0;
            for (int i = 0; i < n; i++) { keep[i] = cl.lights[i] != null && !Dead(cl.lights[i]); if (!keep[i]) { drop++; log.Add($"CampLights lights[{i}] removed: {(cl.lights[i] != null ? PathOf(cl.lights[i].transform) : "null")}"); } }
            if (drop > 0)
            {
                cl.lights = Keep(cl.lights, keep);
                if (cl.baseIntensity != null && cl.baseIntensity.Length == n) cl.baseIntensity = Keep(cl.baseIntensity, keep);
                if (cl.alwaysOn != null && cl.alwaysOn.Length == n) cl.alwaysOn = Keep(cl.alwaysOn, keep);
            }
            if (cl.tent != null && Dead(cl.tent)) { log.Add("CampLights.tent -> null (TentKit removed)"); cl.tent = null; }
            Push(cl);
        }
    }

    // CookKitchen: the fixed fire marker goes (heat comes from the campfire pool); dishes / foods removed: indexes remapped
    static void Kitchen()
    {
        foreach (var k in Object.FindObjectsOfType<CookKitchen>(true))
        {
            if (Dead(k)) continue;
            Pull(k);
            if (k.fire == null || Dead(k.fire)) { log.Add($"CookKitchen.fire {(k.fire != null ? PathOf(k.fire) : "null")} -> {PathOf(k.transform)} (campfires: {(k.campfires != null ? k.campfires.Length : 0)})"); k.fire = k.transform; }
            var vs = k.vessels ?? new CookVessel[0]; var fs = k.foods ?? new CookFood[0];
            var vMap = new int[vs.Length]; var fMap = new int[fs.Length]; int vn = 0, fn = 0;
            for (int i = 0; i < vs.Length; i++) vMap[i] = vs[i] != null && !Dead(vs[i]) ? vn++ : -1;
            for (int i = 0; i < fs.Length; i++) fMap[i] = fs[i] != null && !Dead(fs[i]) ? fn++ : -1;
            if (vn != vs.Length || fn != fs.Length)
            {
                for (int i = 0; i < vs.Length; i++) if (vMap[i] < 0) log.Add($"CookKitchen vessels[{i}] removed: {(vs[i] != null ? PathOf(vs[i].transform) : "null")}");
                for (int i = 0; i < fs.Length; i++) if (fMap[i] < 0) log.Add($"CookKitchen foods[{i}] removed: {(fs[i] != null ? PathOf(fs[i].transform) : "null")}");
                int re = 0;
                foreach (var f in fs)
                {
                    if (f == null || Dead(f)) continue;
                    Pull(f);
                    int v = f.vesselIdx >= 0 && f.vesselIdx < vMap.Length ? vMap[f.vesselIdx] : -1, b = f.baseIdx >= 0 && f.baseIdx < fMap.Length ? fMap[f.baseIdx] : -1;
                    if (v != f.vesselIdx || b != f.baseIdx) { f.vesselIdx = v; f.baseIdx = b; Push(f); re++; }
                }
                k.vessels = vs.Where((x, i) => vMap[i] >= 0).ToArray(); k.foods = fs.Where((x, i) => fMap[i] >= 0).ToArray();
                log.Add($"CookKitchen: vessels {vs.Length} -> {k.vessels.Length}, foods {fs.Length} -> {k.foods.Length}, {re} foods' indexes remapped");
            }
            Push(k);
        }
    }

    // every MonoBehaviour left in the scene: array entries pointing at a removed object are taken out (never left null),
    // list elements holding one are removed, single references are cleared; each change logged
    static void Sweep()
    {
        int seen = 0, changedN = 0;
        foreach (var mb in Object.FindObjectsOfType<MonoBehaviour>(true))
        {
            if (mb == null || Dead(mb) || mb is VRC.Udon.UdonBehaviour) continue;
            var ns = mb.GetType().Namespace ?? "";
            if (ns.StartsWith("UnityEngine.UI") || ns.StartsWith("TMPro") || ns.StartsWith("UnityEngine.EventSystems")) continue;
            seen++;
            if (!Hits(new SerializedObject(mb))) continue;
            var us = mb as UdonSharpBehaviour;
            if (us != null) Pull(us);
            var so = new SerializedObject(mb);
            var arrayHits = new List<(string arr, int idx, string what)>(); var singles = new List<(string path, string what)>();
            var it = so.GetIterator();
            while (it.Next(true))
            {
                if (it.propertyType != SerializedPropertyType.ObjectReference || !Dead(it.objectReferenceValue)) continue;
                string p = it.propertyPath, what = Describe(it.objectReferenceValue);
                // the innermost array holding this reference: an element itself (x.Array.data[3]) or a field of one
                var all = Regex.Matches(p, @"\.Array\.data\[(\d+)\]");
                if (all.Count > 0)
                {
                    var last = all[all.Count - 1];
                    arrayHits.Add((p.Substring(0, last.Index), int.Parse(last.Groups[1].Value), what + (last.Index + last.Length < p.Length ? " (in " + p.Substring(last.Index + last.Length + 1) + ")" : "")));
                }
                else singles.Add((p, what));
            }
            string owner = PathOf(mb.transform) + " " + mb.GetType().Name;
            foreach (var grp in arrayHits.GroupBy(h => h.arr))
            {
                var ap = so.FindProperty(grp.Key); if (ap == null || !ap.isArray) continue;
                int before = ap.arraySize;
                foreach (var h in grp.OrderByDescending(h => h.idx).GroupBy(h => h.idx).Select(g => g.First()))
                {
                    int sz = ap.arraySize;
                    ap.DeleteArrayElementAtIndex(h.idx);
                    if (ap.arraySize == sz) ap.DeleteArrayElementAtIndex(h.idx);   // older Unity: an object slot is nulled first
                    log.Add($"rewired {owner}.{grp.Key}[{h.idx}] removed ({h.what})");
                }
                log.Add($"rewired {owner}.{grp.Key}: {before} -> {ap.arraySize}");
            }
            foreach (var s in singles)
            {
                var sp = so.FindProperty(s.path); if (sp == null) continue;
                sp.objectReferenceValue = null;
                log.Add($"rewired {owner}.{s.path} -> null (was {s.what})");
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            if (us != null) Push(us); else EditorUtility.SetDirty(mb);
            changedN++;
        }
        log.Add($"sweep: {seen} behaviours checked, {changedN} changed");
    }

    static bool Hits(SerializedObject so)
    {
        var it = so.GetIterator();
        while (it.Next(true)) if (it.propertyType == SerializedPropertyType.ObjectReference && Dead(it.objectReferenceValue)) return true;
        return false;
    }

    static string Describe(Object o) => o is Component c ? PathOf(c.transform) + " (" + c.GetType().Name + ")" : o is GameObject g ? PathOf(g.transform) : o.name;

    // the scene descriptor's network id list: pairs whose object is gone (the sweep took the ones it saw; this catches the rest)
    static void NetworkIds()
    {
        foreach (var mb in Object.FindObjectsOfType<MonoBehaviour>(true))
        {
            if (mb == null || mb.GetType().Name != "VRCSceneDescriptor") continue;
            foreach (var fi in mb.GetType().GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (!(fi.GetValue(mb) is System.Collections.IList list) || list.Count == 0) continue;
                var et = list.GetType().IsArray ? list.GetType().GetElementType() : list.GetType().GetGenericArguments().FirstOrDefault();
                var gf = et?.GetField("gameObject"); if (gf == null || gf.FieldType != typeof(GameObject) || list.IsFixedSize) continue;
                int before = list.Count;
                for (int i = list.Count - 1; i >= 0; i--) { var g = gf.GetValue(list[i]) as GameObject; if (g == null) list.RemoveAt(i); }
                if (list.Count != before) { log.Add($"{mb.GetType().Name}.{fi.Name}: {before} -> {list.Count} (entries for removed objects)"); EditorUtility.SetDirty(mb); }
            }
        }
    }

    // Light Volumes: each point light's RegistryOrder must be its index in the manager's list again
    static void LightVolumes()
    {
        var backend = typeof(LightVolumeManager).Assembly.GetTypes().Concat(System.AppDomain.CurrentDomain.GetAssemblies().SelectMany(a => { try { return a.GetTypes(); } catch { return new System.Type[0]; } }))
            .FirstOrDefault(t => t.Name == "LightVolumeManagerEditorBackend");
        var sync = backend?.GetMethod("SynchronizeRegistryMetadata", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        foreach (var m in Object.FindObjectsOfType<LightVolumeManager>(true))
        {
            Pull(m);
            if (m.PointLightVolumeInstances != null && m.PointLightVolumeInstances.Any(p => p == null))
            { int b = m.PointLightVolumeInstances.Length; m.PointLightVolumeInstances = m.PointLightVolumeInstances.Where(p => p != null).ToArray(); log.Add($"LightVolumeManager point lights {b} -> {m.PointLightVolumeInstances.Length}"); Push(m); }
            if (sync != null) { sync.Invoke(null, new object[] { m }); log.Add("Light Volumes registry order resynced"); }
            else
            {
                var pl = m.PointLightVolumeInstances ?? new PointLightVolumeInstance[0];
                for (int i = 0; i < pl.Length; i++) if (pl[i] != null && pl[i].RegistryOrder != i) { pl[i].RegistryOrder = i; Push(pl[i]); }
                log.Add("Light Volumes registry order set by hand (backend not found)");
            }
        }
    }

    // ================================================================================================================ moves
    // litter in camp: out into the forest round it (18-30 m from the middle), the chunk's synced pose with it
    static void Litter()
    {
        int moved = 0;
        foreach (var ch in Object.FindObjectsOfType<LitterChunk>(true))
        {
            Pull(ch);
            if (ch.items == null) continue;
            bool any = false;
            for (int i = 0; i < ch.items.Length; i++)
            {
                var t = ch.items[i];
                if (t == null || t.position.y < -20f || !InCamp(t, 1f)) continue;
                if (ch.st != null && i < ch.st.Length && ch.st[i] != 0) continue;
                var rng = new System.Random(ch.baseId + i + 7919);
                Vector3 to = t.position; bool ok = false;
                for (int k = 0; k < 24 && !ok; k++)
                {
                    float a = (float)(rng.NextDouble() * Mathf.PI * 2), r = 18f + (float)rng.NextDouble() * 12f;
                    float x = CampC.x + Mathf.Cos(a) * r, z = CampC.z + Mathf.Sin(a) * r, y = Ground(x, z);
                    if (Mathf.Abs(y - 2.3f) > 4f) continue;                     // not down by the lake or up a slope
                    to = new Vector3(x, y + 0.03f, z); ok = true;
                }
                if (!ok) { log.Add($"litter {t.name}: WARNING no spot found, left"); continue; }
                log.Add($"litter {PathOf(t)} {t.position:F1} -> {to:F1}");
                t.position = to;
                var rb = t.GetComponent<Rigidbody>(); if (rb != null) rb.position = to;
                if (ch.pos != null && i < ch.pos.Length) ch.pos[i] = to;
                any = true; moved++;
            }
            if (any) Push(ch);
        }
        log.Add($"litter: {moved} pieces moved out of camp");
    }

    // the wagon (and the floats beside it): out to the camp's edge, same way round, re-seated on the ground
    static void Cart()
    {
        var wagon = Find("Placeholders/PH_wagon"); var handle = Find("Placeholders/PH_wagon_handle");
        if (wagon == null) { log.Add("cart: no Placeholders/PH_wagon"); return; }
        if (Flat(wagon.position, CampC) > CampR - 2.5f) { log.Add($"cart: already at the edge {wagon.position:F1}"); return; }
        var group = new[] { wagon, handle, Find("Placeholders/PH_innertube"), Find("Placeholders/PH_pool_noodle") }.Where(t => t != null).ToList();
        var own = new HashSet<Collider>(group.SelectMany(t => t.GetComponentsInChildren<Collider>(true)));
        var dir = wagon.position - CampC; dir.y = 0; dir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.left;
        Vector3 best = Vector3.zero; bool found = false;
        foreach (float ang in new[] { 0f, 15f, -15f, 30f, -30f, 45f, -45f })
        {
            foreach (float dist in new[] { 13.5f, 14.5f, 15.5f, 16.5f })
            {
                var p = CampC + Quaternion.Euler(0, ang, 0) * dir * dist;
                float y0 = Ground(p.x, p.z);
                var hits = Physics.OverlapBox(new Vector3(p.x, y0 + 0.8f, p.z), new Vector3(2.2f, 0.6f, 2.2f), Quaternion.identity, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore)
                    .Where(c => !(c is TerrainCollider) && !own.Contains(c)).ToList();
                float lo = 1e9f, hi = -1e9f;
                foreach (var o in new[] { new Vector2(-1.5f, -1.5f), new Vector2(1.5f, -1.5f), new Vector2(-1.5f, 1.5f), new Vector2(1.5f, 1.5f) })
                { float y = Ground(p.x + o.x, p.z + o.y); lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y); }
                if (hits.Count == 0 && hi - lo < 0.5f) { best = p; found = true; break; }
            }
            if (found) break;
        }
        if (!found) { best = CampC + dir * 14f; log.Add("cart: WARNING no clear spot found, put 14 m out anyway"); }
        var d = best - new Vector3(wagon.position.x, 0, wagon.position.z);
        d.y = Ground(best.x, best.z) - Ground(wagon.position.x, wagon.position.z);
        foreach (var t in group)
        {
            var from = t.position; t.position += d;
            var rb = t.GetComponent<Rigidbody>(); if (rb != null) rb.position = t.position;
            log.Add($"moved {PathOf(t)} {from:F2} -> {t.position:F2}");
        }
    }

    // ================================================================================================================ tent spot
    // the shed's own meshes as temporary colliders: rays find its walls and roof overhang (its walls have no colliders)
    static List<Collider> ShedColliders(Transform shed, List<Collider> temp)
    {
        var supply = shed.Find("Supply");
        var cols = new List<Collider>();
        foreach (var mf in shed.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null || (supply != null && mf.transform.IsChildOf(supply)) || !mf.gameObject.activeInHierarchy) continue;
            var mc = mf.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; mc.convex = false;
            temp.Add(mc); cols.Add(mc);
        }
        foreach (var c in shed.GetComponentsInChildren<Collider>(true)) if (!cols.Contains(c) && !(supply != null && c.transform.IsChildOf(supply)) && c.enabled && !c.isTrigger) cols.Add(c);
        Physics.SyncTransforms();
        return cols;
    }

    // outermost local x (side +1) or -x (side -1) of the shed at any height, and the local z range it spans
    static (float ext, float zMin, float zMax) Extent(Transform shed, List<Collider> cols, int side, float h0, float h1, float z0, float z1, bool nearest)
    {
        var q = Quaternion.Euler(0, shed.eulerAngles.y, 0); var c = shed.position;
        float ext = float.NegativeInfinity, zMin = float.PositiveInfinity, zMax = float.NegativeInfinity;
        var faces = new List<float>();
        for (float h = h0; h <= h1 + 1e-3f; h += 0.15f)
            for (float lz = z0; lz <= z1 + 1e-3f; lz += 0.25f)
            {
                var ray = new Ray(c + q * new Vector3(side * 9f, h, lz), q * new Vector3(-side, 0, 0));
                float bd = float.MaxValue; Vector3 bp = Vector3.zero;
                foreach (var col in cols) if (col.Raycast(ray, out var hit, 18f) && hit.distance < bd) { bd = hit.distance; bp = hit.point; }
                if (bd == float.MaxValue) continue;
                var l = Quaternion.Inverse(q) * (bp - c);
                ext = Mathf.Max(ext, side * l.x); faces.Add(side * l.x); zMin = Mathf.Min(zMin, l.z); zMax = Mathf.Max(zMax, l.z);
            }
        if (nearest && faces.Count > 0) { faces.Sort(); ext = faces[faces.Count / 2]; }   // the wall: the median hit, not the overhang
        return (ext, zMin, zMax);
    }

    static int TentSpot(Transform shed)
    {
        var stage = Root("StageCamp"); if (stage == null) { stage = new GameObject("StageCamp"); log.Add("made StageCamp"); }
        var spot = stage.transform.Find("StageTentSpot");
        int side;
        if (spot != null)
        {
            // already placed: keep it; which side of the shed it is on
            var q0 = Quaternion.Euler(0, shed.eulerAngles.y, 0);
            side = (Quaternion.Inverse(q0) * (spot.position - shed.position)).x >= 0 ? 1 : -1;
            log.Add($"StageTentSpot: already at {spot.position:F2}, yaw {spot.eulerAngles.y:F1} (kept)");
        }
        else
        {
            var temp = new List<Collider>();
            try
            {
                var cols = ShedColliders(shed, temp);
                var q = Quaternion.Euler(0, shed.eulerAngles.y, 0);
                // the door's side of the shed: the tent goes on the other side, clear of the way in
                var door = shed.Find("R6Door"); float doorX = door != null ? (Quaternion.Inverse(q) * (door.position - shed.position)).x : -1f;
                var order = doorX < 0 ? new[] { 1, -1 } : new[] { -1, 1 };
                Vector3 pos = Vector3.zero; Quaternion rot = Quaternion.identity; side = order[0]; string why = "";
                foreach (int s in order)
                {
                    var (ext, zMin, zMax) = Extent(shed, cols, s, 0.1f, 3.4f, -3f, 3f, false);
                    if (float.IsInfinity(ext)) { ext = 2f; zMin = -1.6f; zMax = 1.6f; why += $" side {s}: no shed hits, assumed 2 m;"; }
                    float lx = s * (ext + TentGap + TentD / 2), lz = (zMin + zMax) / 2;
                    var p = shed.position + q * new Vector3(lx, 0, lz);
                    p.y = Ground(p.x, p.z);
                    var r = Quaternion.LookRotation(q * new Vector3(s, 0, 0), Vector3.up);   // +Z out, away from the shack
                    var block = Physics.OverlapBox(p + Vector3.up * 1.3f, new Vector3(TentW / 2, 1.1f, TentD / 2), r, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore)
                        .Where(c => !(c is TerrainCollider) && !c.transform.IsChildOf(shed)).Select(c => PathOf(c.transform)).Distinct().ToList();
                    var trees = TreesIn(p, r);
                    float lo = 1e9f, hi = -1e9f;
                    foreach (var o in new[] { new Vector3(-1, 0, -1), new Vector3(1, 0, -1), new Vector3(-1, 0, 1), new Vector3(1, 0, 1), Vector3.zero })
                    { var w = p + r * Vector3.Scale(o, new Vector3(TentW / 2, 0, TentD / 2)); float y = Ground(w.x, w.z); lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y); }
                    why += $" side {(s > 0 ? "+x" : "-x")}: shed reaches {ext:F2} m, ground {hi - lo:F2} m across, {block.Count} colliders{(block.Count > 0 ? " (" + string.Join(", ", block.Take(5)) + ")" : "")}, {trees} terrain trees;";
                    pos = p; rot = r; side = s;
                    if (block.Count == 0 && trees == 0 && hi - lo < 0.45f) break;
                }
                var go = new GameObject("StageTentSpot"); go.transform.SetParent(stage.transform, false);
                go.transform.SetPositionAndRotation(pos, rot);
                spot = go.transform;
                log.Add($"StageTentSpot: StageCamp/StageTentSpot at {pos:F2}, yaw {rot.eulerAngles.y:F1} (+Z = open front, away from the shack), footprint {TentW} x {TentD} m;{why}");
            }
            finally { foreach (var c in temp) if (c != null) Object.DestroyImmediate(c); Physics.SyncTransforms(); }
        }

        // the third table, centred under the tent, its long side along the tent's width
        if (stage.transform.Find("StageTable") == null)
        {
            var src = Find("CookingKit/Table");
            if (src == null) { log.Add("StageTable: WARNING no CookingKit/Table to copy"); return side; }
            var t = Object.Instantiate(src.gameObject, stage.transform); t.name = "StageTable";
            // its footprint in its own space (renderers), and how high its origin sits over the ground
            var b = new Bounds(); bool any = false;
            foreach (var mf in t.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var m = t.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix; var mb = mf.sharedMesh.bounds;
                for (int k = 0; k < 8; k++)
                {
                    var c = m.MultiplyPoint3x4(new Vector3((k & 1) == 0 ? mb.min.x : mb.max.x, (k & 2) == 0 ? mb.min.y : mb.max.y, (k & 4) == 0 ? mb.min.z : mb.max.z));
                    if (!any) { b = new Bounds(c, Vector3.zero); any = true; } else b.Encapsulate(c);
                }
            }
            float lift = src.position.y - Ground(src.position.x, src.position.z);
            var rot = spot.rotation * (any && Vector3.Scale(b.size, src.lossyScale).z > Vector3.Scale(b.size, src.lossyScale).x ? Quaternion.Euler(0, 90, 0) : Quaternion.identity);
            var off = rot * Vector3.Scale(new Vector3(b.center.x, 0, b.center.z), src.lossyScale);
            var p = spot.position - off; p.y = Ground(p.x, p.z) + lift;
            t.transform.SetPositionAndRotation(p, rot);
            log.Add($"StageTable: copy of CookingKit/Table under the tent at {p:F2}, yaw {rot.eulerAngles.y:F1}, footprint {Vector3.Scale(b.size, src.lossyScale).x:F2} x {Vector3.Scale(b.size, src.lossyScale).z:F2} m");
        }
        else log.Add("StageTable: already there (kept)");
        return side;
    }

    static int TreesIn(Vector3 p, Quaternion r)
    {
        var t = Terrain.activeTerrain; if (t == null) return 0;
        var td = t.terrainData; int n = 0; var inv = Quaternion.Inverse(r);
        foreach (var ti in td.treeInstances)
        {
            var w = Vector3.Scale(ti.position, td.size) + t.transform.position;
            var l = inv * (w - p);
            if (Mathf.Abs(l.x) < TentW / 2 + 0.4f && Mathf.Abs(l.z) < TentD / 2 + 0.4f) n++;
        }
        return n;
    }

    // ================================================================================================================ kit board
    static float Lift(VRCObjectPool p)
    {
        var g = p.Pool != null ? p.Pool.FirstOrDefault(x => x != null) : null; if (g == null) return 0.05f;
        float lo = 0; bool any = false;
        foreach (var r in g.GetComponentsInChildren<MeshFilter>(true))
        {
            if (r.sharedMesh == null) continue;
            var m = g.transform.worldToLocalMatrix * r.transform.localToWorldMatrix; var b = r.sharedMesh.bounds;
            for (int k = 0; k < 8; k++)
            {
                var c = m.MultiplyPoint3x4(new Vector3((k & 1) == 0 ? b.min.x : b.max.x, (k & 2) == 0 ? b.min.y : b.max.y, (k & 4) == 0 ? b.min.z : b.max.z));
                var y = Vector3.Scale(c, g.transform.lossyScale).y;
                if (!any || y < lo) { lo = y; any = true; }
            }
        }
        return Mathf.Clamp(any ? -lo : 0.05f, 0f, 0.6f);
    }

    // on the shed's outside wall opposite the tent: the board, a plank counter under it, the spots, the spawner
    static void KitBoard(Transform shed, Transform supply, Transform kitRoot, List<Row> rows, int side)
    {
        if (rows.Count == 0) { log.Add("kit board: no pools, no board"); return; }
        foreach (var n in new[] { "KitBoard", "KitCounter", "KitSpots" }) { var o = kitRoot.Find(n); if (o != null) Object.DestroyImmediate(o.gameObject); }
        var q = Quaternion.Euler(0, shed.eulerAngles.y, 0);
        float wall; float zMid = 0f;
        var temp = new List<Collider>();
        try
        {
            var cols = ShedColliders(shed, temp);
            var (all, zMin, zMax) = Extent(shed, cols, side, 0.1f, 3.4f, -3f, 3f, false);
            if (!float.IsInfinity(all)) zMid = (zMin + zMax) / 2 - 0.25f;   // a little toward the back, off the door's corner
            var (face, _, _) = Extent(shed, cols, side, 1.1f, 1.9f, zMid - 0.6f, zMid + 0.6f, true);
            wall = float.IsInfinity(face) ? 1.8f : face;
            log.Add($"kit board: shed wall at local x {side * wall:F2} (roof reaches {side * all:F2}), board centred at local z {zMid:F2}");
        }
        finally { foreach (var c in temp) if (c != null) Object.DestroyImmediate(c); Physics.SyncTransforms(); }

        var outDir = q * new Vector3(side, 0, 0);                     // out of the wall
        var along = q * Vector3.forward;                              // along the wall
        var wallC = shed.position + q * new Vector3(side * wall, 0, zMid);
        float g0 = Ground(wallC.x + outDir.x * 0.4f, wallC.z + outDir.z * 0.4f);
        var faceRot = Quaternion.LookRotation(-outDir, Vector3.up);   // the canvas is read from its -Z side: +Z into the wall

        // ---- counter ---------------------------------------------------------------------------------------------------
        var counter = new GameObject("KitCounter").transform; counter.SetParent(kitRoot, true);
        var cc = wallC + outDir * (0.05f + CounterDepth / 2); cc.y = g0 + CounterTop - 0.015f;
        counter.SetPositionAndRotation(cc, Quaternion.LookRotation(outDir, Vector3.up));
        var wood = AssetDatabase.LoadAssetAtPath<Material>("Assets/Road/Generated/road_wood.mat");
        void Part(string n, Vector3 pos, Vector3 size)
        {
            var c = GameObject.CreatePrimitive(PrimitiveType.Cube); c.name = n;
            c.transform.SetParent(counter, false); c.transform.localPosition = pos; c.transform.localScale = size;
            if (wood != null) c.GetComponent<Renderer>().sharedMaterial = wood;
            GameObjectUtility.SetStaticEditorFlags(c, StaticEditorFlags.BatchingStatic);
        }
        Part("top", Vector3.zero, new Vector3(CounterLen, 0.03f, CounterDepth));
        Part("lip", new Vector3(0, 0.025f, CounterDepth / 2 - 0.01f), new Vector3(CounterLen, 0.02f, 0.02f));
        foreach (float sx in new[] { -CounterLen / 2 + 0.06f, CounterLen / 2 - 0.06f })
            foreach (float sz in new[] { -CounterDepth / 2 + 0.06f, CounterDepth / 2 - 0.06f })
            {
                var w = counter.TransformPoint(new Vector3(sx, 0, sz)); float gy = Ground(w.x, w.z);
                float h = cc.y - gy; Part("leg", new Vector3(sx, -h / 2, sz), new Vector3(0.06f, Mathf.Max(0.1f, h), 0.06f));
            }
        if (wood == null) log.Add("WARNING no road_wood.mat for the counter");
        float topY = cc.y + 0.015f;

        // ---- spots: small things on the counter (8 x 3), big ones on the ground in front ----------------------------------------
        var spotsRoot = new GameObject("KitSpots").transform; spotsRoot.SetParent(kitRoot, true);
        var spots = new Transform[rows.Count]; var spread = new Vector3[rows.Count];
        var itemRot = Quaternion.LookRotation(-outDir, Vector3.up);
        int si = 0, bi = 0, bigN = rows.Count(r => r.big);
        var smallN = rows.Count(r => !r.big); int cols8 = Mathf.Max(1, Mathf.CeilToInt(smallN / 3f));
        for (int i = 0; i < rows.Count; i++)
        {
            var s = new GameObject("spot_" + rows[i].pool.name).transform; s.SetParent(spotsRoot, true);
            float lift = Lift(rows[i].pool);
            Vector3 p;
            if (!rows[i].big)
            {
                int cx = si % cols8, rz = si / cols8; si++;
                float x = -CounterLen / 2 + 0.12f + (CounterLen - 0.24f) * (cols8 > 1 ? cx / (float)(cols8 - 1) : 0.5f);
                p = wallC + outDir * (0.05f + 0.1f + rz * 0.15f) + along * x; p.y = topY + lift + 0.03f;
                spread[i] = new Vector3(0.04f, 0, 0);
            }
            else
            {
                float x = (bi - (bigN - 1) / 2f) * 0.5f; bi++;
                p = wallC + outDir * (0.05f + CounterDepth + 0.45f) + along * x; p.y = Ground(p.x, p.z) + lift + 0.08f;
                spread[i] = new Vector3(0.1f, 0, 0);
            }
            s.SetPositionAndRotation(p, itemRot);
            spots[i] = s;
        }

        // ---- the board ----------------------------------------------------------------------------------------------------------
        var board = new GameObject("KitBoard").transform; board.SetParent(kitRoot, true);
        var bc = wallC + outDir * 0.035f; bc.y = topY + 0.2f + BoardH / 2;
        board.SetPositionAndRotation(bc, faceRot);
        var spawnerGo = kitRoot.Find("KitSpawner")?.gameObject;
        if (spawnerGo == null) { spawnerGo = new GameObject("KitSpawner"); spawnerGo.transform.SetParent(kitRoot, false); }
        spawnerGo.transform.position = bc;
        var spawner = spawnerGo.GetComponent<ShackSpawner>(); if (spawner == null) spawner = spawnerGo.AddUdonSharpComponent<ShackSpawner>();

        var ui = CampUI.Canvas(board, "UI", BoardW * 1000, BoardH * 1000, true);
        var cv = ui.transform;
        CampUI.Rounded(cv, "bg", 0, 0, BoardW * 1000, BoardH * 1000, CampUI.Bg, 36);
        CampUI.Label(cv, "title", 32, 14, 900, 56, "Camp kit", 36, CampUI.Ink, true);
        var counts = new List<Text>();
        void Bind(Button b, int index)
        {
            var sb = b.gameObject.AddUdonSharpComponent<ShackButton>();
            sb.spawner = spawner; sb.index = index;
            UdonSharpEditorUtility.CopyProxyToUdon(sb);
            UnityEventTools.AddStringPersistentListener(b.onClick, UdonSharpEditorUtility.GetBackingUdonBehaviour(sb).SendCustomEvent, "_Click");
        }
        int perCol = Mathf.CeilToInt(rows.Count / 3f); float colW = (BoardW * 1000 - 16 * 4) / 3f;
        float rowH = Mathf.Min(62f, (BoardH * 1000 - 84 - 80) / perCol - 6f), step = rowH + 6f;
        for (int i = 0; i < rows.Count; i++)
        {
            float x = 16 + (i / perCol) * (colW + 16), y = 80 + (i % perCol) * step;
            var b = CampUI.RowButton(cv, "Item_" + rows[i].pool.name, x, y, colW, rowH, CampUI.Row, CampUI.RowHover, CampUI.RowPress, 14);
            var l = CampUI.Label(b.transform, "label", 16, 0, colW - 190, rowH, rows[i].label, 22, CampUI.Ink, true);
            l.resizeTextForBestFit = true; l.resizeTextMinSize = 14; l.resizeTextMaxSize = 22;
            counts.Add(CampUI.Label(b.transform, "count", colW - 172, 0, 80, rowH, "", 17, CampUI.Muted, false));
            var go = CampUI.Rounded(b.transform, "go", colW - 88, (rowH - 40) / 2, 78, 40, CampUI.Go, 20).transform;
            CampUI.Label(go, "text", 0, 0, 78, 40, "Take", 19, Color.white, true, TextAnchor.MiddleCenter);
            Bind(b, i);
        }
        {
            float y = BoardH * 1000 - 16 - 64;
            var b = CampUI.RowButton(cv, "ReturnAll", 16, y, BoardW * 1000 - 32, 64, CampUI.Card, CampUI.RowHover, CampUI.RowPress, 16);
            CampUI.Label(b.transform, "label", 20, 0, 500, 64, "Put the kit back", 24, CampUI.Ink, true);
            CampUI.Label(b.transform, "sub", 420, 0, 600, 64, "Whatever nobody is holding", 18, CampUI.Muted, false);
            var go = CampUI.Rounded(b.transform, "go", BoardW * 1000 - 32 - 112, 10, 100, 44, CampUI.Accent, 22).transform;
            CampUI.Label(go, "text", 0, 0, 100, 44, "Return", 20, CampUI.Bg, true, TextAnchor.MiddleCenter);
            Bind(b, -1);
        }
        foreach (var r in board.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.Off;

        spawner.pools = rows.Select(r => r.pool).ToArray(); spawner.spots = spots; spawner.spread = spread; spawner.counts = counts.ToArray();
        spawner.centre = board; spawner.nearDistance = 16f;
        Push(spawner);
        log.Add($"kit board: {rows.Count} rows + Put the kit back on the shed's {(side > 0 ? "+x" : "-x")} outside wall at {bc:F2}; counter {CounterLen} m at {cc:F2}; {rows.Count(r => r.big)} big items on the ground in front");

        // counselors only, like the shack's own boards
        var cc2 = Object.FindObjectsOfType<CampCounselor>(true).FirstOrDefault();
        if (cc2 != null)
        {
            Pull(cc2);
            var canv = (cc2.staffCanvases ?? new Canvas[0]).Where(c => c != null).ToList(); var coll = (cc2.staffColliders ?? new Collider[0]).Where(c => c != null).ToList();
            foreach (var c in board.GetComponentsInChildren<Canvas>(true)) { if (!canv.Contains(c)) canv.Add(c); foreach (var k in c.GetComponents<Collider>()) if (!coll.Contains(k)) coll.Add(k); }
            cc2.staffCanvases = canv.ToArray(); cc2.staffColliders = coll.ToArray();
            Push(cc2);
            log.Add($"kit board: counselors only (CampCounselor staff canvases {canv.Count}, colliders {coll.Count})");
        }
        else log.Add("kit board: no CampCounselor: shown to everyone");
    }
}
