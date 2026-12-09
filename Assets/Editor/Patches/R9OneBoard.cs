using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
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

// Round 26 (Cor 12-03): "yes put the rice cooker and spoon back on the board" and "also make all the items spawnable on
// the same board, with a scroll bar that's possible to scroll by click and drag on the content area". Edits the open
// scene (Assets/Campsite/TestForestVRC.unity) in place; idempotent; does not save. Run it after R9Stage (and Gemini's
// 12-03 restore of TableFood/RiceCooker + TableFood/Rice spoon).
//  Rice cooker  TableFood/RiceCooker becomes a pickup (Rigidbody, VRCPickup, VRCObjectSync, HeldGhost on the ground
//         watch's list; its RiceCookerBox collider, fitted to the shell up to the rice by R9Swap, is the solid one and
//         moves to the Pickup layer; a root BoxCollider from the body's bounds only if that box is missing). It and the
//         Rice spoon each go into a one-item VRCObjectPool under BuildingsKit/Woodshed/Supply/CampKit (RiceCooker,
//         RiceSpoon); their spots (CampKit/OneBoardSpots) are where they stand now: the cooker on its table, the spoon
//         lying beside it toward the table's middle. CookSpoon.cooker (RiceTop) moves with the cooker.
//  One board  every pool of the shack's ShackSpawner (Supply/Spawner: lanterns, flashlights, mugs, bags, tapes,
//         boomboxes) and of the camp kit's (CampKit/KitSpawner: 29 rows) plus the two new pools go onto Supply/Spawner;
//         the old spots are kept (items come out where they always did, the row says where). The shack board
//         (Supply/Board, its pose on the back wall kept) is rebuilt as one 1.3 x 0.9 m board: a title, a scroll list of
//         every row in two columns (drag the list itself or the scrollbar on the right with the laser; desktop mouse wheel
//         too), and "Put everything back" under it. The tape board (Supply/TapeBoard; its shelf under Supply/Tapes stays),
//         the kit board (CampKit/KitBoard) and CampKit/KitSpawner are removed; the kit counter and its spots stay.
//  Who    all three old boards were counselor-only (R9Counsel Staff(), R9Stage), so the merged one is too: CampCounselor
//         staffCanvases / staffColliders lose the removed boards' entries (no nulls) and get the new canvas + collider.
//  Lanterns / flashlights in the pools get lit = false / on = false in the scene, so a late joiner never sees one
//         come out lit before its first sync.
// Every step goes to the log file given to Apply(logPath).
public static class R9OneBoard
{
    public const string DefaultLog = "D:/VRChat Worlds/Campsite/mech/r26board/R9OneBoard_log.txt";
    const int PickupLayer = 13;
    const float BoardW = 1.3f, BoardH = 0.9f;
    const float Proximity = 4f;
    static List<string> log;

    [MenuItem("Campsite/Patches/R9OneBoard (one scrolling supply board, rice cooker back)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply() { return Apply(DefaultLog); }

    public static string Apply(string logPath)
    {
        log = new List<string>();
        var scene = EditorSceneManager.GetActiveScene();
        var shed = GameObject.Find("BuildingsKit/Woodshed")?.transform;
        var supply = shed != null ? shed.Find("Supply") : null;
        if (supply == null) return Finish("[R9OneBoard] no BuildingsKit/Woodshed/Supply: nothing done", logPath);
        var spawner = supply.Find("Spawner")?.GetComponent<ShackSpawner>();
        var board = supply.Find("Board");
        if (spawner == null || board == null) return Finish("[R9OneBoard] no Supply/Spawner (ShackSpawner) or Supply/Board: nothing done", logPath);
        var kitRoot = supply.Find("CampKit"); if (kitRoot == null) { kitRoot = new GameObject("CampKit").transform; kitRoot.SetParent(supply, false); log.Add("made Supply/CampKit"); }
        Physics.SyncTransforms();

        // 1. the rice cooker and spoon: pickups, pools, spots
        var extra = Try("rice cooker", () => Rice(kitRoot)) ?? new List<Entry>();

        // 2. every pool onto Supply/Spawner
        var entries = Try("merge", () => Merge(supply, kitRoot, spawner, extra)) ?? new List<Entry>();
        if (entries.Count == 0) { EditorSceneManager.MarkSceneDirty(scene); return Finish("[R9OneBoard] " + string.Join("\n  ", log) + "\n  WARNING no pools: board not rebuilt", logPath); }

        // 3. old boards out, the one board in
        Try("old boards", () => { OldBoards(supply, kitRoot); return 0; });
        Try("board", () => { Board(board, spawner, entries); return 0; });
        Try("counselor", () => { Counselor(board); return 0; });
        Try("lights off", () => { LightsOff(entries); return 0; });
        Try("network ids", () => { NetworkIds(); return 0; });

        EditorSceneManager.MarkSceneDirty(scene);
        return Finish("[R9OneBoard] " + string.Join("\n  ", log), logPath);
    }

    static string Finish(string s, string logPath)
    {
        Debug.Log(s);
        try { if (!string.IsNullOrEmpty(logPath)) { Directory.CreateDirectory(Path.GetDirectoryName(logPath)); File.WriteAllText(logPath, s.Replace("\n  ", "\n") + "\n"); } }
        catch (System.Exception e) { Debug.LogWarning("[R9OneBoard] log file: " + e.Message); }
        return s;
    }

    static T Try<T>(string what, System.Func<T> f)
    {
        try { return f(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); return default; }
    }

    static string PathOf(Transform t) { var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }
    static GameObject Root(string name) => EditorSceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(r => r.name == name);
    static Transform Find(string path)
    {
        var parts = path.Split('/'); var r = Root(parts[0]); if (r == null) return null;
        var t = r.transform;
        for (int i = 1; i < parts.Length && t != null; i++) t = t.Find(parts[i]);
        return t;
    }
    static void Pull(UdonSharpBehaviour b) { if (b != null) UdonSharpEditorUtility.CopyUdonToProxy(b); }
    static void Push(UdonSharpBehaviour b) { if (b == null) return; UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b); }

    class Entry { public VRCObjectPool pool; public Transform spot; public Vector3 spread; }

    // ================================================================================================================ rice
    static List<Entry> Rice(Transform kitRoot)
    {
        var o = new List<Entry>();
        var cookerPoolT = kitRoot.Find("RiceCooker"); var spoonPoolT = kitRoot.Find("RiceSpoon");
        var cooker = cookerPoolT != null ? cookerPoolT.Find("RiceCooker") : null;
        if (cooker == null) cooker = Find("TableFood/RiceCooker");
        Transform spoon = spoonPoolT != null ? spoonPoolT.Find("Rice spoon") : null;
        if (spoon == null) spoon = Find("TableFood/Rice spoon");
        if (spoon == null) spoon = Object.FindObjectsOfType<CookSpoon>(true).Select(s => s.transform).FirstOrDefault(t => t.name == "Rice spoon");
        if (cooker == null) { log.Add("rice: WARNING no TableFood/RiceCooker (nor CampKit/RiceCooker/RiceCooker): no cooker row"); }
        if (spoon == null) log.Add("rice: WARNING no Rice spoon: no spoon row");

        // ---- spots: where they stand now (first run only; later runs keep them) ----------------------------------------
        var spots = kitRoot.Find("OneBoardSpots"); if (spots == null) { spots = new GameObject("OneBoardSpots").transform; spots.SetParent(kitRoot, false); }
        var cSpot = spots.Find("spot_RiceCooker"); var sSpot = spots.Find("spot_RiceSpoon");
        if (cooker != null && cSpot == null)
        {
            if (cooker.position.y < -20f) log.Add("rice: WARNING the cooker is parked and has no spot: no cooker row");
            else
            {
                cSpot = new GameObject("spot_RiceCooker").transform; cSpot.SetParent(spots, true);
                cSpot.SetPositionAndRotation(cooker.position + Vector3.up * 0.015f, cooker.rotation);
                log.Add($"rice: cooker spot where it stands, {cSpot.position:F2} (by {TableName(cSpot.position)})");
            }
        }
        if (spoon != null && sSpot == null && cSpot != null)
        {
            // lying beside the cooker, toward the table's middle, bowl up; its lowest point just over the cooker's base
            var tbl = NearestTable(cSpot.position);
            var dir = tbl != null ? TableCentre(tbl) - cSpot.position : -cSpot.forward; dir.y = 0;
            if (dir.sqrMagnitude < 1e-4f) dir = -cSpot.forward; dir.y = 0; dir.Normalize();
            var side = Vector3.Cross(Vector3.up, dir);
            var rot = Quaternion.LookRotation(side, Vector3.up);
            var oldPos = spoon.position; var oldRot = spoon.rotation;
            spoon.rotation = rot;
            float lowY = float.MaxValue;
            foreach (var r in spoon.GetComponentsInChildren<Renderer>(true)) if (!(r is ParticleSystemRenderer)) lowY = Mathf.Min(lowY, r.bounds.min.y);
            float down = lowY < float.MaxValue ? spoon.position.y - lowY : 0.02f;
            spoon.SetPositionAndRotation(oldPos, oldRot);
            sSpot = new GameObject("spot_RiceSpoon").transform; sSpot.SetParent(spots, true);
            var p = cSpot.position - Vector3.up * 0.015f + dir * 0.24f; p.y += down + 0.004f;
            sSpot.SetPositionAndRotation(p, rot);
            log.Add($"rice: spoon spot lying beside the cooker toward the table's middle, {p:F2} (kinematic spoon: exact resting height)");
        }

        // ---- the cooker: a pickup ------------------------------------------------------------------------------------------
        if (cooker != null && cSpot != null)
        {
            var g = cooker.gameObject;
            int layered = 0;
            foreach (var t in g.GetComponentsInChildren<Transform>(true)) if (t.gameObject.layer != PickupLayer) { t.gameObject.layer = PickupLayer; layered++; }
            var box = cooker.Find("RiceCookerBox")?.GetComponent<BoxCollider>();
            if (box == null)
            {
                var bc = R6Ens.Get<BoxCollider>(g);
                var b = LocalBounds(cooker, cooker.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer)).ToArray());
                bc.center = b.center; bc.size = b.size; bc.isTrigger = false;
                log.Add("rice: WARNING no RiceCookerBox: a root BoxCollider from the renderers' bounds instead (the spoon cannot dip below its top)");
            }
            else box.isTrigger = false;
            bool fresh = g.GetComponent<VRCPickup>() == null;
            var rb = R6Ens.Get<Rigidbody>(g);
            if (fresh) { rb.mass = 1.5f; rb.drag = 0.1f; rb.angularDrag = 0.6f; }
            rb.isKinematic = false; rb.useGravity = true; rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            var pk = R6Ens.Get<VRCPickup>(g);
            if (fresh) { pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = "Rice cooker"; pk.proximity = Proximity; }
            R6Ens.Get<VRCObjectSync>(g);
            EditorUtility.SetDirty(g);
            log.Add($"rice: cooker {(fresh ? "made a pickup" : "already a pickup")} (Rigidbody, VRCPickup, VRCObjectSync; {layered} objects to the Pickup layer)");
            o.Add(new Entry { pool = OnePool(kitRoot, "RiceCooker", g, 0), spot = cSpot, spread = Vector3.zero });
        }
        if (spoon != null && sSpot != null)
            o.Add(new Entry { pool = OnePool(kitRoot, "RiceSpoon", spoon.gameObject, 1), spot = sSpot, spread = Vector3.zero });
        Ghosts(o.Select(e => e.pool).Where(p => p != null));
        return o;
    }

    static VRCObjectPool OnePool(Transform kitRoot, string name, GameObject g, int park)
    {
        var pt = kitRoot.Find(name); if (pt == null) { pt = new GameObject(name).transform; pt.SetParent(kitRoot, false); }
        var pool = R6Ens.Get<VRCObjectPool>(pt.gameObject);
        if (g.transform.parent != pt) { log.Add($"pooled {PathOf(g.transform)} -> {PathOf(pt)}"); g.transform.SetParent(pt, true); }
        else log.Add($"pool {name}: already made");
        var at = new Vector3(pt.position.x + 40f + park * 0.6f, -50f, pt.position.z);   // parked until spawned
        g.transform.position = at;
        var rb = g.GetComponent<Rigidbody>(); if (rb != null) rb.position = at;
        // keep the copies R9PoolCounts made (12-04: re-running this used to cut the pool back to its one original,
        // leaving the 19 copies live and unpooled)
        var keep = (pool.Pool ?? new GameObject[0]).Where(x => x != null && x != g && x.transform.parent == pt).ToList();
        keep.Insert(0, g);
        pool.Pool = keep.ToArray(); EditorUtility.SetDirty(pool);
        return pool;
    }

    static readonly string[] TablePaths = { "CookingKit/Table", "ForestFloor/wooden_picnic_table", "StageCamp/StageTable" };
    static Transform NearestTable(Vector3 p)
    {
        Transform best = null; float bd = 3f;
        foreach (var tp in TablePaths) { var t = Find(tp); if (t == null) continue; float d = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(TableCentre(t).x, TableCentre(t).z)); if (d < bd) { bd = d; best = t; } }
        return best;
    }
    static Vector3 TableCentre(Transform t)
    {
        var rs = t.GetComponentsInChildren<Renderer>(true); if (rs.Length == 0) return t.position;
        var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); return b.center;
    }
    static string TableName(Vector3 p)
    {
        var t = NearestTable(p);
        if (t == null) return "a table";
        return t.name == "Table" ? "the cooking table" : t.name == "StageTable" ? "the table under the tent" : "the picnic table";
    }
    static string Where(Vector3 p)
    {
        var t = NearestTable(p);
        if (t == null) return "Back where it stood";
        return t.name == "Table" ? "On the cooking table" : t.name == "StageTable" ? "On the table under the tent" : "On the picnic table";
    }

    static Bounds LocalBounds(Transform root, Renderer[] rs)
    {
        var b = new Bounds(); bool any = false;
        foreach (var r in rs)
        {
            var mf = r.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
            var m = root.worldToLocalMatrix * r.transform.localToWorldMatrix; var mb = mf.sharedMesh.bounds;
            for (int k = 0; k < 8; k++)
            {
                var c = m.MultiplyPoint3x4(new Vector3((k & 1) == 0 ? mb.min.x : mb.max.x, (k & 2) == 0 ? mb.min.y : mb.max.y, (k & 4) == 0 ? mb.min.z : mb.max.z));
                if (!any) { b = new Bounds(c, Vector3.zero); any = true; } else b.Encapsulate(c);
            }
        }
        if (!any) b = new Bounds(new Vector3(0, 0.12f, 0), new Vector3(0.25f, 0.24f, 0.25f));
        return b;
    }

    // HeldGhost on the pools' pickups and on the ground watch's list (as R6Shack.Ghosts)
    static void Ghosts(IEnumerable<VRCObjectPool> pools)
    {
        var watchGo = GameObject.Find("PickupGroundWatch");
        var watch = watchGo != null ? watchGo.GetComponent<HeldGhost>() : null;
        if (watch == null) { log.Add("WARNING no PickupGroundWatch: the cooker has no HeldGhost"); return; }
        Pull(watch);
        var all = (watch.all ?? new HeldGhost[0]).Where(x => x != null).ToList(); int before = all.Count, added = 0;
        foreach (var p in pools)
            foreach (var g in p.Pool ?? new GameObject[0])
            {
                if (g == null) continue;
                var solid = g.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger && !(c is MeshCollider mc && !mc.convex)).ToArray();
                var hg = g.GetComponent<HeldGhost>();
                if (hg == null) { hg = g.AddUdonSharpComponent<HeldGhost>(); added++; }
                else Pull(hg);
                hg.solid = solid; hg.terrain = watch.terrain; hg.terrainMask = watch.terrainMask; hg.groundMask = watch.groundMask;
                Push(hg);
                if (!all.Contains(hg)) all.Add(hg);
            }
        if (all.Count != before || (watch.all != null && watch.all.Length != all.Count)) { watch.all = all.ToArray(); Push(watch); }
        log.Add($"HeldGhost: {added} added, ground watch list {before} -> {all.Count}");
    }

    // ================================================================================================================ merge
    static List<Entry> Merge(Transform supply, Transform kitRoot, ShackSpawner spawner, List<Entry> extra)
    {
        var list = new List<Entry>();
        void Take(ShackSpawner s, string who)
        {
            Pull(s);
            int n = s.pools != null ? s.pools.Length : 0, took = 0, dropped = 0;
            for (int i = 0; i < n; i++)
            {
                var p = s.pools[i];
                var sp = s.spots != null && i < s.spots.Length ? s.spots[i] : null;
                if (p == null || sp == null) { dropped++; log.Add($"{who}: WARNING entry {i} has no {(p == null ? "pool" : "spot")}: dropped"); continue; }
                if (list.Any(e => e.pool == p)) continue;
                list.Add(new Entry { pool = p, spot = sp, spread = s.spread != null && i < s.spread.Length ? s.spread[i] : Vector3.zero }); took++;
            }
            log.Add($"{who}: {n} pools, {took} taken{(dropped > 0 ? $", {dropped} dropped" : "")}");
        }
        Take(spawner, "Supply/Spawner");
        var kitSp = kitRoot.Find("KitSpawner")?.GetComponent<ShackSpawner>();
        if (kitSp != null && kitSp != spawner) Take(kitSp, "CampKit/KitSpawner");
        else log.Add("CampKit/KitSpawner: gone already (merged by an earlier run)");
        foreach (var e in extra) if (e.pool != null && !list.Any(x => x.pool == e.pool)) list.Add(e);

        spawner.pools = list.Select(e => e.pool).ToArray(); spawner.spots = list.Select(e => e.spot).ToArray(); spawner.spread = list.Select(e => e.spread).ToArray();
        spawner.counts = new Text[list.Count];   // the board fills them in
        if (spawner.centre == null) spawner.centre = spawner.transform;
        spawner.nearDistance = Mathf.Max(spawner.nearDistance, 16f);
        Push(spawner);
        if (kitSp != null && kitSp != spawner) { log.Add("deleted " + PathOf(kitSp.transform)); Object.DestroyImmediate(kitSp.gameObject); }
        log.Add($"merged: Supply/Spawner now {list.Count} pools, {list.Sum(e => e.pool.Pool != null ? e.pool.Pool.Length : 0)} items");
        return list;
    }

    static void OldBoards(Transform supply, Transform kitRoot)
    {
        foreach (var t in new[] { supply.Find("TapeBoard"), kitRoot.Find("KitBoard") })
            if (t != null) { log.Add("deleted " + PathOf(t) + " (its rows are on the one board now)"); Object.DestroyImmediate(t.gameObject); }
    }

    // ================================================================================================================ rows
    class RowInfo { public int index; public string label, sub; public int group, order; public Color? dot; public Texture2D strip; }

    static readonly string[] BagColours = { "green", "navy", "red", "mustard", "brown", "grey" };
    static readonly Color[] BagDots = { CampUI.Hex(0x5B7A2A), CampUI.Hex(0x3A5A9A), CampUI.Hex(0xB8392C), CampUI.Hex(0xC89A2E), CampUI.Hex(0x8A5A32), CampUI.Hex(0x8A9096) };
    // the camp kit's rows (R9Stage order), the rice cooker and spoon after the cooking pot; true = big (on the ground)
    static readonly (string pool, string label, bool big)[] Kit = {
        ("FireStarters", "Fire starter", false), ("Matchbox", "Matchbox", false), ("Lighter", "Lighter", false), ("Flint", "Flint", false),
        ("FireSteel", "Fire steel", false), ("KitchenRoll", "Kitchen roll", false), ("Bucket", "Water bucket", true), ("FireRocks", "Fire ring rock", true),
        ("Axe", "Axe", true), ("Skillet", "Skillet", false), ("CookingPot", "Cooking pot", true), ("RiceCooker", "Rice cooker", false), ("RiceSpoon", "Rice spoon", false),
        ("Bowls", "Bowl", false), ("Knife", "Knife", false), ("CuttingBoard", "Cutting board", false), ("Plate", "Plate", false), ("ChickenTray", "Chicken tray", false), ("Forks", "Fork", false), ("EatSpoons", "Spoon", false),   // r33 R9Utensils
       
        ("CupNoodles", "Cup noodles", false), ("Potatoes", "Potato", false), ("Tomatoes", "Tomato", false), ("Corn", "Corn", false), ("Mushrooms", "Mushroom", false),
        ("Lettuce", "Lettuce", false), ("Bread", "Bread slice", false), ("BurgerPatties", "Burger patty", false), ("Eggs", "Egg", false), ("Chicken", "Chicken breast", false),
        ("SardineTins", "Sardine tin", false), ("Sauces", "Sauce bottle", false), ("MallowBags", "Marshmallows", false), ("RoastSticks", "Roasting stick", true),   // r36 R9Mallow
        ("TrashBags", "Trash bag", true) };

    static RowInfo Info(int index, Entry e)
    {
        string n = e.pool.name;
        var r = new RowInfo { index = index, label = n, sub = "", group = 9, order = index };
        switch (n)
        {
            case "HurricaneLanterns": r.label = "Hurricane lantern"; r.sub = "On the counter"; r.group = 0; r.order = 0; return r;
            case "WoodenLanterns": r.label = "Wooden lantern"; r.sub = "On the counter"; r.group = 0; r.order = 1; return r;
            case "Flashlights": r.label = "Flashlight"; r.sub = "On the counter"; r.group = 0; r.order = 2; return r;
            case "Mugs": r.label = "Camp mug"; r.sub = "On the counter"; r.group = 0; r.order = 3; return r;
            case "CabinKeys": r.label = "Cabin key"; r.sub = "On the counter"; r.group = 0; r.order = 4; return r;   // r33 R9KeyPool
            case "InnerTubes": r.label = "Inner tube"; r.sub = "Outside the shack door"; r.group = 1; r.order = 50; return r;
            case "PoolNoodles": r.label = "Pool noodle"; r.sub = "Outside the shack door"; r.group = 1; r.order = 51; return r;
            case "Boomboxes": r.label = "Boombox"; r.sub = "On the floor under this board"; r.group = 2; r.order = 0; return r;
        }
        if (n.StartsWith("Bags_"))
        {
            var c = n.Substring(5); int k = System.Array.IndexOf(BagColours, c);
            r.label = char.ToUpper(c[0]) + c.Substring(1) + " sleeping bag"; r.sub = "On the floor by the wall"; r.group = 1; r.order = k < 0 ? 99 : k;
            r.dot = BagDots[(k < 0 ? 0 : k) % BagDots.Length]; return r;
        }
        if (n.StartsWith("Tape_"))
        {
            var id = n.Substring(5); var t = R8Cassettes.Tapes.FirstOrDefault(x => x.n == id);
            r.group = 4; int.TryParse(id, out r.order);
            r.label = t != null ? t.title : "Tape " + id; r.sub = t != null ? t.shortPerformer + ", " + t.year : "On the tape shelf";
            r.strip = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Cassettes/Labels/tape_strip_" + id + ".png");
            return r;
        }
        int ki = System.Array.FindIndex(Kit, k => k.pool == n);
        if (ki >= 0)
        {
            r.label = Kit[ki].label; r.group = 3; r.order = ki;
            r.sub = "On the shack floor";   // 12-04 R9ShackInside: the kit spawns inside now
            return r;
        }
        // anything else a later patch added: its name in words
        r.label = System.Text.RegularExpressions.Regex.Replace(n, "(?<=[a-z])(?=[A-Z])", " ").Replace('_', ' ');
        r.label = r.label.Length > 1 ? r.label[0] + r.label.Substring(1).ToLower() : r.label;
        r.sub = "Near the shack"; r.group = 5;
        return r;
    }

    // ================================================================================================================ board
    static void Board(Transform board, ShackSpawner spawner, List<Entry> entries)
    {
        // the board keeps its pose (R9Counsel put it on the back wall's left half, clear of the post); its face is rebuilt
        foreach (Transform c in board.Cast<Transform>().ToList()) Object.DestroyImmediate(c.gameObject);
        foreach (var c in board.GetComponents<Component>()) if (!(c is Transform)) Object.DestroyImmediate(c);

        float W = BoardW * 1000, H = BoardH * 1000;
        var ui = CampUI.Canvas(board, "UI", W, H, true);
        var cv = ui.transform;
        CampUI.Rounded(cv, "bg", 0, 0, W, H, CampUI.Bg, 40);
        CampUI.Label(cv, "title", 32, 14, 600, 60, "Supply shack", 36, CampUI.Ink, true);
        CampUI.Label(cv, "hint", W - 32 - 560, 14, 560, 60, "Drag the list to scroll", 20, CampUI.Muted, false, TextAnchor.MiddleRight);

        void Bind(Button b, int index)
        {
            var sb = b.gameObject.AddUdonSharpComponent<ShackButton>();
            sb.spawner = spawner; sb.index = index;
            UdonSharpEditorUtility.CopyProxyToUdon(sb);
            UnityEventTools.AddStringPersistentListener(b.onClick, UdonSharpEditorUtility.GetBackingUdonBehaviour(sb).SendCustomEvent, "_Click");
        }

        // ---- the scroll list: view (mask + transparent raycast image: what a drag grabs), content, scrollbar ---------------
        const float pad = 24, top0 = 84, bar = 16, gap = 14, retH = 72;
        float listH = H - top0 - 14 - retH - 16;
        var list = CampUI.Box(cv, "list", pad, top0, W - pad * 2, listH);
        float viewW = W - pad * 2 - bar - gap;
        var view = CampUI.Box(list, "view", 0, 0, viewW, listH);
        var vim = view.gameObject.AddComponent<Image>(); vim.color = new Color(0, 0, 0, 0); vim.raycastTarget = true;
        view.gameObject.AddComponent<RectMask2D>();
        var content = new GameObject("content", typeof(RectTransform)).GetComponent<RectTransform>(); content.gameObject.layer = view.gameObject.layer;
        content.SetParent(view, false);
        content.anchorMin = new Vector2(0, 1); content.anchorMax = new Vector2(1, 1); content.pivot = new Vector2(0.5f, 1);
        var cim = content.gameObject.AddComponent<Image>(); cim.color = new Color(0, 0, 0, 0); cim.raycastTarget = true;   // the gaps between rows drag too

        var rows = entries.Select((e, i) => Info(i, e)).OrderBy(r => r.group).ThenBy(r => r.order).ThenBy(r => r.index).ToList();
        const float colGap = 14, rowH = 78, step = 86;
        float colW = (viewW - colGap) / 2;
        var counts = new Text[entries.Count];
        for (int j = 0; j < rows.Count; j++)
        {
            var r = rows[j];
            float x = (j % 2) * (colW + colGap), y = (j / 2) * step;
            var b = CampUI.RowButton(content, "Item_" + entries[r.index].pool.name, x, y, colW, rowH, CampUI.Row, CampUI.RowHover, CampUI.RowPress, 14);
            float lx = 20;
            if (r.dot.HasValue) { CampUI.Rounded(b.transform, "swatch", 16, (rowH - 36) / 2, 36, 36, r.dot.Value, 18); lx = 66; }
            float textW = colW - lx - 236;
            var l = CampUI.Label(b.transform, "label", lx, 6, textW, 38, r.label, 25, CampUI.Ink, true);
            l.verticalOverflow = VerticalWrapMode.Truncate; l.resizeTextForBestFit = true; l.resizeTextMinSize = 15; l.resizeTextMaxSize = 25;
            float sx = lx;
            if (r.strip != null)
            {
                var pic = CampUI.Box(b.transform, "strip", lx, 50, 120, 17).gameObject.AddComponent<RawImage>();
                pic.texture = r.strip; pic.raycastTarget = false; sx = lx + 130;
            }
            var s = CampUI.Label(b.transform, "sub", sx, 44, textW - (sx - lx), 28, r.sub, 17, CampUI.Muted, false);
            s.verticalOverflow = VerticalWrapMode.Truncate; s.resizeTextForBestFit = true; s.resizeTextMinSize = 12; s.resizeTextMaxSize = 17;
            // (tapes had no "n left" while there was one of each; 12-04 there are 20 of each)
                counts[r.index] = CampUI.Label(b.transform, "count", colW - 224, 0, 112, rowH, "", 18, CampUI.Muted, false, TextAnchor.MiddleRight);
            var go = CampUI.Rounded(b.transform, "go", colW - 100, (rowH - 44) / 2, 88, 44, CampUI.Go, 22).transform;
            CampUI.Label(go, "text", 0, 0, 88, 44, "Take", 20, Color.white, true, TextAnchor.MiddleCenter);
            Bind(b, r.index);
        }
        int lines = (rows.Count + 1) / 2;
        float contentH = Mathf.Max(listH, lines * step - (step - rowH));
        content.anchoredPosition = Vector2.zero; content.sizeDelta = new Vector2(0, contentH);

        var track = CampUI.Rounded(list, "scrollbar", W - pad * 2 - bar, 0, bar, listH, CampUI.Divider, 8, true);
        var area = CampUI.Box(track.transform, "area", 0, 0, bar, listH);
        area.anchorMin = Vector2.zero; area.anchorMax = Vector2.one; area.pivot = new Vector2(0.5f, 0.5f); area.anchoredPosition = Vector2.zero; area.sizeDelta = Vector2.zero;
        var handle = CampUI.Rounded(area, "handle", 0, 0, bar, 100, CampUI.Muted, 8, true);
        var hr = handle.rectTransform; hr.anchorMin = Vector2.zero; hr.anchorMax = Vector2.one; hr.pivot = new Vector2(0.5f, 0.5f); hr.anchoredPosition = Vector2.zero; hr.sizeDelta = Vector2.zero;
        var sbar = track.gameObject.AddComponent<Scrollbar>();
        sbar.handleRect = hr; sbar.targetGraphic = handle; sbar.direction = Scrollbar.Direction.BottomToTop; sbar.navigation = new Navigation { mode = Navigation.Mode.None };
        var sbc = sbar.colors; sbc.normalColor = Color.white; sbc.highlightedColor = new Color(1.15f, 1.15f, 1.15f); sbc.pressedColor = new Color(1.3f, 1.3f, 1.3f); sbc.selectedColor = Color.white; sbc.colorMultiplier = 1; sbar.colors = sbc;
        sbar.size = Mathf.Clamp01(listH / contentH); sbar.value = 1f;
        var sr = list.gameObject.AddComponent<ScrollRect>();
        sr.content = content; sr.viewport = view; sr.horizontal = false; sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped; sr.inertia = true; sr.decelerationRate = 0.05f; sr.scrollSensitivity = 40f;
        sr.verticalScrollbar = sbar; sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
        sr.verticalNormalizedPosition = 1f;

        // ---- put everything back ------------------------------------------------------------------------------------------
        {
            var b = CampUI.RowButton(cv, "ReturnAll", pad, H - 16 - retH, W - pad * 2, retH, CampUI.Card, CampUI.RowHover, CampUI.RowPress, 16);
            CampUI.Label(b.transform, "label", 20, 0, 420, retH, "Put everything back", 26, CampUI.Ink, true);
            var rsub = CampUI.Label(b.transform, "sub", 440, 0, 560, retH, "Whatever nobody is holding", 19, CampUI.Muted, false);
            var go = CampUI.Rounded(b.transform, "go", W - pad * 2 - 124, (retH - 48) / 2, 112, 48, CampUI.Accent, 24).transform;
            var rpill = CampUI.Label(go, "text", 0, 0, 112, 48, "Return", 21, CampUI.Bg, true, TextAnchor.MiddleCenter);
            Bind(b, -1);
            // 12-04: asks before putting everything back (ShackButton: first press asks, second does it)
            var rb = b.GetComponent<ShackButton>(); rb.sub = rsub; rb.pill = rpill; UdonSharpEditorUtility.CopyProxyToUdon(rb);
        }
        foreach (var rr in board.GetComponentsInChildren<Renderer>(true)) rr.shadowCastingMode = ShadowCastingMode.Off;

        Pull(spawner); spawner.counts = counts; Push(spawner);
        log.Add($"board: Supply/Board rebuilt in place at {board.position:F2}, {W:F0} x {H:F0} mm: {rows.Count} rows in 2 columns ({lines} lines, "
                + $"{contentH:F0} mm of list in a {listH:F0} mm view, about {Mathf.FloorToInt(listH / step) * 2} rows on screen) + Put everything back; "
                + string.Join(", ", rows.GroupBy(r => r.group).Select(g => new[] { "shack", "bags", "boombox", "camp kit", "tapes", "other" }[Mathf.Min(g.Key, 5)] + " " + g.Count())));
    }

    // ================================================================================================================ counselors
    static void Counselor(Transform board)
    {
        var cc = Object.FindObjectsOfType<CampCounselor>(true).FirstOrDefault();
        if (cc == null) { log.Add("counselor: WARNING no CampCounselor: the board shows to everyone"); return; }
        Pull(cc);
        int cb = cc.staffCanvases != null ? cc.staffCanvases.Length : 0, lb = cc.staffColliders != null ? cc.staffColliders.Length : 0;
        var canv = (cc.staffCanvases ?? new Canvas[0]).Where(c => c != null).ToList();
        var coll = (cc.staffColliders ?? new Collider[0]).Where(c => c != null).ToList();
        foreach (var c in board.GetComponentsInChildren<Canvas>(true)) { if (!canv.Contains(c)) canv.Add(c); foreach (var k in c.GetComponents<Collider>()) if (!coll.Contains(k)) coll.Add(k); }
        cc.staffCanvases = canv.ToArray(); cc.staffColliders = coll.ToArray();
        Push(cc);
        log.Add($"counselor: the one board is counselor-only like the three it replaces; staff canvases {cb} -> {canv.Count}, colliders {lb} -> {coll.Count} (removed boards' entries dropped, no nulls)");
    }

    // pooled lanterns / torches start switched off in the scene: a late joiner's copy is never lit when one comes out
    static void LightsOff(List<Entry> entries)
    {
        int n = 0;
        foreach (var e in entries)
            foreach (var g in e.pool.Pool ?? new GameObject[0])
            {
                if (g == null) continue;
                var l = g.GetComponent<CampLantern>(); if (l != null) { Pull(l); if (l.lit) { l.lit = false; Push(l); n++; } }
                var f = g.GetComponent<ShackFlashlight>(); if (f != null) { Pull(f); if (f.on) { f.on = false; Push(f); n++; } }
            }
        log.Add($"lights: {n} pooled lanterns / flashlights set to start off");
    }

    // the scene descriptor's network id list: entries whose object is gone (as R9Stage.NetworkIds)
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
}
