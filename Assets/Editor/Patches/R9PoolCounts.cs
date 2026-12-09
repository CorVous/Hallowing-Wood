using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;
using VRCLightVolumes;
using Object = UnityEngine.Object;

// Round 29 (Cor 12-03): "can we get like, 20 each" of the items on the supply board. Edits the open scene
// (Assets/Campsite/TestForestVRC.unity) in place; idempotent (a pool already at its number is left alone, nothing is ever
// taken out); does not save. Run it after R9OneBoard (and every other patch that adds pools).
//  Targets  the table below, by pool name (Supply/Spawner's ShackSpawner.pools); "Bags_" and Tape_ pools by prefix (20)
//         (one of each song); Tent* pools are left as they are; any other pool gets Default. A pool never shrinks.
//  Copies   each new item is a full working copy of one of the pool's own items (round robin over the pool's originals:
//         the four bowls, the sauces, the potatoes all stay mixed) together with its hidden dependents: whatever it (or
//         something under <pool>/hidden pointing back at it) references under <pool>/hidden (cut food pieces, the
//         matchbox's matches, the kitchen roll's sheets and loose end). Dependents are copied into the same hidden holder,
//         at the originals' poses (stowed / not alive, as the originals). Every reference inside the copied group points at
//         the copies; references outside it (FireManager, CookKitchen, SauceBook, CampLights, the hub...) are kept. Names
//         "<orig> (n)". Items parked at y -50 in a lane per pool under the spawner (inactive in the pool at run time).
//  Lists    every place the originals are registered gets the copies too: FireManager's parallel fuel arrays together
//         (the synced wet byte array is sized from fuel at Start), its rocks and water sources; CassetteHub.boxes (each
//         boombox's id = its index); Light Volumes (onboarded, registry order resynced); then EVERY other MonoBehaviour in
//         the scene: a top-level array holding an original gets the copies' counterparts (HeldGhost.all, CampLights.lanterns,
//         CookKitchen.vessels / foods, LitterManager.bags, a pot's buckets, TentManager hammer heads + pickups together...);
//         an array with same-length siblings that cannot be proven parallel is left alone and logged. A copy's single
//         reference to another pool's original (the steel's flint, the rice spoon's cooker) goes to the copy with the same
//         number (steel (3) strikes flint (3)) until FireSteel / CookSpoon take lists (flints / cookers: filled when present).
//         Then R9Sauce.WireAll() and, if it exists, R9LanternFlame.Apply().
// Every step goes to the log file given to Apply(logPath).
public static class R9PoolCounts
{
    public const string DefaultLog = "D:/VRChat Worlds/Campsite/mech/r29counts/R9PoolCounts_log.txt";

    // ================================================================================================================ the numbers
    // Cor: change any number here. A pool smaller than its number gets copies; a bigger one is left as it is.
    public const int Default = 20;                                   // a pool not named below
    static readonly Dictionary<string, int> Targets = new Dictionary<string, int> {
        // lights, mugs
        { "HurricaneLanterns", 20 }, { "WoodenLanterns", 20 }, { "Flashlights", 20 }, { "Mugs", 20 },
        // fire
        { "FireStarters", 20 }, { "Matchbox", 20 }, { "Lighter", 20 }, { "Flint", 20 }, { "FireSteel", 20 }, { "KitchenRoll", 20 },
        { "Bucket", 20 }, { "FireRocks", 20 }, { "Axe", 20 },
        // cooking tools and dishes
        { "Skillet", 20 }, { "CookingPot", 20 }, { "RiceCooker", 20 }, { "RiceSpoon", 20 }, { "Bowls", 20 }, { "Knife", 20 },
        { "CuttingBoard", 20 }, { "Plate", 20 }, { "ChickenTray", 20 },
        // music, litter
        { "Boomboxes", 20 }, { "TrashBags", 20 },
        // food
        // food: 20 too (Cor 12-04: "no, 20 of literally everything spawnable")
        { "CupNoodles", 20 }, { "Potatoes", 20 }, { "Tomatoes", 20 }, { "Corn", 20 }, { "Mushrooms", 20 }, { "Lettuce", 20 }, { "Bread", 20 },
        { "BurgerPatties", 20 }, { "Eggs", 20 }, { "Chicken", 20 }, { "SardineTins", 20 }, { "Sauces", 20 } };
    // by name prefix (after the table): n, or -1 = leave the pool as it is
    static readonly (string prefix, int n)[] Prefixes = { ("Bags_", 40), ("Tape_", 20), ("Tent", -1) };
    // a copied kitchen roll's sheets (each one is a synced pickup and a fuel entry; the original roll has 20); -1 = as many
    // as the original. A copied matchbox's matches likewise (the original has 10).
    public const int SheetsPerNewRoll = 5;
    public const int MatchesPerNewBox = 5;

    const float LaneGap = 3f;          // m between the pools' parking lanes
    static readonly Regex Suffix = new Regex(@" \(\d+\)$");

    static List<string> log;
    // every object of an original's group (item + hidden dependents, all GameObjects and components) and of its copies -> group id
    static Dictionary<Object, int> groupOf;
    static List<List<Dictionary<Object, Object>>> groupClones;   // per group: per copy, original -> copy
    static Dictionary<GameObject, (int g, int i)> cloneIndex;      // every copied GameObject -> (group, copy number 0..)
    static List<GameObject> newRoots;                             // every new item and dependent (roots)
    static Dictionary<Transform, List<Object>> refCache;

    [MenuItem("Campsite/Patches/R9PoolCounts (20 of each supply item)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply() { return Apply(DefaultLog); }

    public static string Apply(string logPath)
    {
        log = new List<string>();
        groupOf = new Dictionary<Object, int>(); groupClones = new List<List<Dictionary<Object, Object>>>();
        cloneIndex = new Dictionary<GameObject, (int, int)>(); newRoots = new List<GameObject>(); refCache = new Dictionary<Transform, List<Object>>();
        var scene = EditorSceneManager.GetActiveScene();
        var spawner = Find("BuildingsKit/Woodshed/Supply/Spawner")?.GetComponent<ShackSpawner>();
        if (spawner == null) spawner = Object.FindObjectsOfType<ShackSpawner>(true).Where(s => s.pools != null && s.pools.Length > 0).OrderByDescending(s => s.pools.Length).FirstOrDefault();
        if (spawner == null) return Finish("[R9PoolCounts] no ShackSpawner with pools in the open scene: nothing done", logPath);
        Pull(spawner);
        int pickBefore = Object.FindObjectsOfType<VRCPickup>(true).Length, osBefore = Object.FindObjectsOfType<VRCObjectSync>(true).Length, syncBefore = SyncedBehaviours();
        log.Add($"spawner {PathOf(spawner.transform)}: {spawner.pools?.Length ?? 0} pools");

        // 1. copies
        var grown = new List<VRCObjectPool>();
        var pools = (spawner.pools ?? new VRCObjectPool[0]).Where(p => p != null).Distinct().ToList();
        for (int pi = 0; pi < pools.Count; pi++)
        {
            var pool = pools[pi];
            int lane = pi;
            Try("pool " + pool.name, () => { if (Grow(pool, spawner.transform, lane)) grown.Add(pool); return 0; });
        }
        int made = newRoots.Count;
        log.Add($"copies: {made} new items and dependents, {cloneIndex.Count} GameObjects in all ({grown.Count} pools grew)");

        // 2. registrations (only when something was copied: a second run changes nothing)
        if (made > 0)
        {
            Try("fire manager", () => { Fuel(); return 0; });
            Try("cassette hub", () => { Hub(); return 0; });
            Try("sweep", () => { Sweep(); return 0; });
            Try("light volumes", () => { LightVolumes(grown); return 0; });
            Try("lights off", () => { LightsOff(); return 0; });
            Try("sauce", () => { var s = R9Sauce.WireAll(); log.Add("R9Sauce.WireAll: " + First(s)); return 0; });
            Try("lantern flame", () => { LanternFlame(); return 0; });
        }
        else log.Add("nothing copied: registrations not touched");
        // every run (also after FireSteel / CookSpoon gain their lists): each steel and spoon lists every flint / cooker
        Try("flint / cooker lists", () => { FillAll<FireSteel>("flint", "flints"); FillAll<CookSpoon>("cooker", "cookers"); return 0; });

        log.Add("totals: VRCPickup " + pickBefore + " -> " + Object.FindObjectsOfType<VRCPickup>(true).Length
                + ", VRCObjectSync " + osBefore + " -> " + Object.FindObjectsOfType<VRCObjectSync>(true).Length
                + ", synced UdonBehaviours " + syncBefore + " -> " + SyncedBehaviours()
                + " (pooled items are inactive until taken; copied hidden dependents are as active as their originals)");
        EditorSceneManager.MarkSceneDirty(scene);
        return Finish("[R9PoolCounts] " + string.Join("\n  ", log), logPath);
    }

    static string Finish(string s, string logPath)
    {
        Debug.Log(s);
        try { if (!string.IsNullOrEmpty(logPath)) { Directory.CreateDirectory(Path.GetDirectoryName(logPath)); File.WriteAllText(logPath, s.Replace("\n  ", "\n") + "\n"); } }
        catch (System.Exception e) { Debug.LogWarning("[R9PoolCounts] log file: " + e.Message); }
        return s;
    }

    static T Try<T>(string what, System.Func<T> f)
    {
        try { return f(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); return default; }
    }

    // ================================================================================================================ helpers
    static string First(string s) { if (s == null) return "null"; int i = s.IndexOf('\n'); return i < 0 ? s : s.Substring(0, i) + " ..."; }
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
    static int SyncedBehaviours() =>
        Object.FindObjectsOfType<VRC.Udon.UdonBehaviour>(true).Count(u => u.SyncMethod == VRC.SDKBase.Networking.SyncType.Continuous || u.SyncMethod == VRC.SDKBase.Networking.SyncType.Manual);
    static string BaseName(string n) => Suffix.Replace(n, "");
    static Transform TransformOf(Object o) => o is GameObject g ? g.transform : o is Component c ? c.transform : null;

    static int Target(string pool)
    {
        if (Targets.TryGetValue(pool, out int n)) return n;
        foreach (var (prefix, pn) in Prefixes) if (pool.StartsWith(prefix)) return pn;
        return Default;
    }

    static bool Skip(MonoBehaviour mb)
    {
        if (mb == null || mb is VRC.Udon.UdonBehaviour) return true;
        var ns = mb.GetType().Namespace ?? "";
        return ns.StartsWith("UnityEngine.UI") || ns.StartsWith("TMPro") || ns.StartsWith("UnityEngine.EventSystems");
    }

    // object references held by every MonoBehaviour under t (U# proxies read as they are: pulled first by the caller)
    static List<Object> Refs(Transform t)
    {
        if (refCache.TryGetValue(t, out var l)) return l;
        l = new List<Object>();
        foreach (var mb in t.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (Skip(mb)) continue;
            var it = new SerializedObject(mb).GetIterator();
            while (it.Next(true)) if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue != null) l.Add(it.objectReferenceValue);
        }
        refCache[t] = l;
        return l;
    }

    static Transform TopUnder(Object o, Transform holder)
    {
        var t = TransformOf(o);
        if (t == null || holder == null || t == holder || !t.IsChildOf(holder)) return null;
        while (t.parent != holder) t = t.parent;
        return t;
    }

    static void AddGroup(GameObject root, int g)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            groupOf[t.gameObject] = g;
            foreach (var c in t.GetComponents<Component>()) if (c != null) groupOf[c] = g;
        }
    }

    // ================================================================================================================ copies
    // an item's hidden dependents: what it references under <pool>/hidden, what those reference there, and anything there
    // that references the group (the kitchen roll's loose end points at the roll); top-level children of hidden
    static List<GameObject> Deps(GameObject item, Transform hidden)
    {
        if (hidden == null) return new List<GameObject>();
        var tops = hidden.Cast<Transform>().ToList();
        var group = new List<Transform> { item.transform };
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var r in group.ToList())
                foreach (var o in Refs(r))
                {
                    var top = TopUnder(o, hidden);
                    if (top != null && !group.Contains(top)) { group.Add(top); changed = true; }
                }
            foreach (var top in tops)
            {
                if (group.Contains(top)) continue;
                if (Refs(top).Any(o => { var t = TransformOf(o); return t != null && group.Any(g => t.IsChildOf(g)); })) { group.Add(top); changed = true; }
            }
        }
        return group.Skip(1).OrderBy(t => t.GetSiblingIndex()).Select(t => t.gameObject).ToList();
    }

    // the pool up to its number: copies of its originals in turn; true when it grew
    static bool Grow(VRCObjectPool pool, Transform anchor, int lane)
    {
        var items = (pool.Pool ?? new GameObject[0]).Where(g => g != null).ToList();
        int target = Target(pool.name);
        if (target < 0) { log.Add($"pool {pool.name}: {items.Count}, left as it is (Tent pools are the tent helper's)"); return false; }
        if (items.Count >= target) { log.Add($"pool {pool.name}: {items.Count} (target {target}): kept"); return false; }
        if (items.Count == 0) { log.Add($"pool {pool.name}: WARNING empty, nothing to copy"); return false; }

        var pt = pool.transform; var hidden = pt.Find("hidden");
        foreach (var u in pt.GetComponentsInChildren<UdonSharpBehaviour>(true)) Pull(u);
        var sources = items.Where(g => !Suffix.IsMatch(g.name)).ToList(); if (sources.Count == 0) sources = items.ToList();

        // each source's group (item + dependents) and id; dependents past the roll / box caps stay out of the copies
        var gid = new Dictionary<GameObject, int>(); var deps = new Dictionary<GameObject, List<GameObject>>();
        var claimed = new Dictionary<GameObject, GameObject>();
        foreach (var s in sources)
        {
            var d = Deps(s, hidden);
            foreach (var x in d)
            {
                if (claimed.TryGetValue(x, out var other) && other != s) log.Add($"pool {pool.name}: WARNING {x.name} is a dependent of both {other.name} and {s.name}");
                claimed[x] = s;
            }
            int g = groupClones.Count; groupClones.Add(new List<Dictionary<Object, Object>>());
            AddGroup(s, g); foreach (var x in d) AddGroup(x, g);
            gid[s] = g;
            var keep = new List<GameObject>(d);
            var roll = s.GetComponent<FireTowelRoll>();
            if (roll != null && SheetsPerNewRoll >= 0 && roll.sheets != null && roll.sheets.Length > SheetsPerNewRoll)
                foreach (var sh in roll.sheets.Skip(SheetsPerNewRoll)) { var top = sh != null ? TopUnder(sh, hidden) : null; if (top != null) keep.Remove(top.gameObject); }
            var box = s.GetComponent<FireMatchbox>();
            if (box != null && MatchesPerNewBox >= 0 && box.matches != null && box.matches.Length > MatchesPerNewBox)
                foreach (var m in box.matches.Skip(MatchesPerNewBox)) { var top = m != null ? TopUnder(m, hidden) : null; if (top != null) keep.Remove(top.gameObject); }
            deps[s] = keep;
        }

        // the lane: under the spawner, y -50, one lane per pool, items spaced by their size
        float step = 0.3f;
        foreach (var s in sources)
        {
            var rs = s.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer)).ToArray();
            if (rs.Length == 0) continue;
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
            step = Mathf.Max(step, Mathf.Max(b.size.x, b.size.z) + 0.15f);
        }
        var names = new HashSet<string>(pt.Cast<Transform>().Select(t => t.name));
        if (hidden != null) foreach (Transform t in hidden) names.Add(t.name);

        int need = target - items.Count, before = items.Count, depN = 0;
        var list = new List<GameObject>(items);
        for (int c = 0; c < need; c++)
        {
            var s = sources[c % sources.Count]; var d = deps[s];
            int k = 1;
            while (names.Contains(BaseName(s.name) + " (" + k + ")") || d.Any(x => names.Contains(BaseName(x.name) + " (" + k + ")"))) k++;
            var park = anchor.position + new Vector3(lane * LaneGap, 0f, 2f + c * step); park.y = -50f;
            var copy = CloneOne(s, d, k, park, gid[s], hidden);
            names.Add(copy.name); foreach (var x in d) names.Add(BaseName(x.name) + " (" + k + ")");
            list.Add(copy); depN += d.Count;
        }
        pool.Pool = list.ToArray(); EditorUtility.SetDirty(pool);
        log.Add($"pool {pool.name}: {before} -> {list.Count} (target {target}; {need} copies of {sources.Count} original{(sources.Count == 1 ? "" : "s")}"
                + (depN > 0 ? $", {depN} hidden dependents copied with them" : "") + ")");
        return true;
    }

    // one copy: the item and its dependents, every reference inside the group re-pointed at the copies
    static GameObject CloneOne(GameObject src, List<GameObject> deps, int k, Vector3 park, int g, Transform hidden)
    {
        var srcs = new List<GameObject> { src }; srcs.AddRange(deps);
        var map = new Dictionary<Object, Object>();
        var made = new List<GameObject>();
        foreach (var s in srcs)
        {
            var c = Object.Instantiate(s, s.transform.parent, true);
            c.name = BaseName(s.name) + " (" + k + ")";
            var a = s.GetComponentsInChildren<Transform>(true); var b = c.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < a.Length && i < b.Length; i++)
            {
                map[a[i].gameObject] = b[i].gameObject;
                var ca = a[i].GetComponents<Component>(); var cb = b[i].GetComponents<Component>();
                for (int j = 0; j < ca.Length && j < cb.Length; j++) if (ca[j] != null && cb[j] != null && ca[j].GetType() == cb[j].GetType()) map[ca[j]] = cb[j];
            }
            made.Add(c);
        }
        // the item parked in its lane; the dependents stay where the originals' are (stowed, hidden, not alive)
        var root = made[0];
        root.transform.SetPositionAndRotation(park, src.transform.rotation);
        var rb = root.GetComponent<Rigidbody>(); if (rb != null) { rb.position = park; rb.rotation = src.transform.rotation; }

        var mine = new HashSet<GameObject>(made.SelectMany(m => m.GetComponentsInChildren<Transform>(true)).Select(t => t.gameObject));
        foreach (var c in made)
            foreach (var mb in c.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (Skip(mb)) continue;
                var us = mb as UdonSharpBehaviour; if (us != null) Pull(us);
                var so = new SerializedObject(mb); var it = so.GetIterator(); bool ch = false;
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference || it.objectReferenceValue == null) continue;
                    if (map.TryGetValue(it.objectReferenceValue, out var to) && to != null) { it.objectReferenceValue = to; ch = true; }
                }
                if (ch) so.ApplyModifiedPropertiesWithoutUndo();
                if (us != null) Push(us); else if (ch) EditorUtility.SetDirty(mb);
            }

        // the roll's sheets / the box's matches: only the copied ones (the caps)
        foreach (var roll in root.GetComponentsInChildren<FireTowelRoll>(true))
        {
            Pull(roll);
            var sh = (roll.sheets ?? new FireTinder[0]).Where(s => s != null && mine.Contains(s.gameObject)).ToArray();
            if (sh.Length != (roll.sheets?.Length ?? 0) || roll.startSheets != sh.Length || roll.left != sh.Length) { roll.sheets = sh; roll.startSheets = sh.Length; roll.left = sh.Length; Push(roll); }
        }
        foreach (var box in root.GetComponentsInChildren<FireMatchbox>(true))
        {
            Pull(box);
            var ms = (box.matches ?? new FireMatch[0]).Where(m => m != null && mine.Contains(m.gameObject)).ToArray();
            if (ms.Length != (box.matches?.Length ?? 0)) { box.matches = ms; Push(box); }
        }
        // lights come out off; a copied point light gets its own place in the Light Volumes list (onboarding, later)
        foreach (var l in root.GetComponentsInChildren<CampLantern>(true)) { Pull(l); if (l.lit) { l.lit = false; Push(l); } }
        foreach (var f in root.GetComponentsInChildren<ShackFlashlight>(true)) { Pull(f); if (f.on) { f.on = false; Push(f); } }
        foreach (var c in made)
            foreach (var pl in c.GetComponentsInChildren<PointLightVolumeInstance>(true)) { Pull(pl); pl.RegistryOrder = int.MaxValue; Push(pl); }

        // anything still pointing into the original's group (a dependent left out by a cap, say)
        int stray = 0; var strayNames = new List<string>();
        foreach (var c in made)
            foreach (var mb in c.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (Skip(mb)) continue;
                var it = new SerializedObject(mb).GetIterator();
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference || it.objectReferenceValue == null) continue;
                    var o = it.objectReferenceValue;
                    if (groupOf.TryGetValue(o, out int og) && og == g && !(TransformOf(o) != null && mine.Contains(TransformOf(o).gameObject)))
                    { stray++; if (strayNames.Count < 3) strayNames.Add(mb.GetType().Name + "." + it.propertyPath); }
                }
            }
        if (stray > 0) log.Add($"WARNING {root.name}: {stray} references still to the original's group ({string.Join(", ", strayNames)})");

        foreach (var go in mine) { GameObjectUtility.SetStaticEditorFlags(go, 0); EditorUtility.SetDirty(go); }
        int ci = groupClones[g].Count; groupClones[g].Add(map);
        foreach (var c in made) { AddGroup(c, g); foreach (var t in c.GetComponentsInChildren<Transform>(true)) cloneIndex[t.gameObject] = (g, ci); newRoots.Add(c); }
        return root;
    }

    // the counterpart of o in the given copy, or null
    static Object Counter(Object o, Dictionary<Object, Object> m) => o != null && m.TryGetValue(o, out var c) ? c : null;
    static IEnumerable<Dictionary<Object, Object>> CopiesOf(Object o) =>
        o != null && groupOf.TryGetValue(o, out int g) ? groupClones[g] : Enumerable.Empty<Dictionary<Object, Object>>();

    // ================================================================================================================ fire manager
    // fuel and its parallel arrays together (each copy's starter / sheet like its original's row); rocks, water sources
    static void Fuel()
    {
        foreach (var fm in Object.FindObjectsOfType<FireManager>(true))
        {
            Pull(fm);
            int n0 = fm.fuel != null ? fm.fuel.Length : 0;
            T At<T>(T[] a, int i) => a != null && i < a.Length ? a[i] : default;
            var fuel = (fm.fuel ?? new Transform[0]).ToList(); var kind = Enumerable.Range(0, n0).Select(i => At(fm.fuelKind, i)).ToList();
            var fw = Enumerable.Range(0, n0).Select(i => At(fm.fuelWood, i)).ToList(); var ft = Enumerable.Range(0, n0).Select(i => At(fm.fuelTinder, i)).ToList();
            var fp = Enumerable.Range(0, n0).Select(i => At(fm.fuelPickup, i)).ToList(); var fr = Enumerable.Range(0, n0).Select(i => At(fm.fuelRend, i)).ToList();
            var fb = Enumerable.Range(0, n0).Select(i => fm.fuelBase != null && i < fm.fuelBase.Length ? fm.fuelBase[i] : Color.white).ToList();
            var wet = Enumerable.Range(0, n0).Select(i => At(fm.wetStart, i)).ToList();
            var lit = Enumerable.Range(0, n0).Select(i => fm.fuelLitter != null && i < fm.fuelLitter.Length ? fm.fuelLitter[i] : -1).ToList();
            var have = new HashSet<Transform>(fuel.Where(x => x != null));
            int added = 0;
            for (int i = 0; i < n0; i++)
            {
                var f = fm.fuel[i]; if (f == null) continue;
                foreach (var m in CopiesOf(f))
                {
                    var cf = Counter(f, m) as Transform;
                    if (cf == null || have.Contains(cf)) continue;
                    T Map<T>(T o) where T : Object { var c = Counter(o, m) as T; return c != null ? c : o; }
                    fuel.Add(cf); kind.Add(kind[i]); fw.Add(Map(fw[i])); ft.Add(Map(ft[i])); fp.Add(Map(fp[i])); fr.Add(Map(fr[i]));
                    fb.Add(fb[i]); wet.Add(wet[i]); lit.Add(-1);    // litter ids belong to one piece each
                    have.Add(cf); added++;
                }
            }
            if (added > 0)
            {
                fm.fuel = fuel.ToArray(); fm.fuelKind = kind.ToArray(); fm.fuelWood = fw.ToArray(); fm.fuelTinder = ft.ToArray();
                fm.fuelPickup = fp.ToArray(); fm.fuelRend = fr.ToArray(); fm.fuelBase = fb.ToArray(); fm.wetStart = wet.ToArray(); fm.fuelLitter = lit.ToArray();
                if (fm.burnFire != null && fm.burnFire.Length == n0) fm.burnFire = fm.burnFire.Concat(Enumerable.Repeat(-1, added)).ToArray();
            }
            int r0 = fm.rocks?.Length ?? 0, w0 = fm.waterSources?.Length ?? 0;
            fm.rocks = Plain(fm.rocks); fm.waterSources = Plain(fm.waterSources);
            Push(fm);
            log.Add($"FireManager {PathOf(fm.transform)}: fuel {n0} -> {fm.fuel.Length} (parallel arrays together; synced wet bytes follow at Start), rocks {r0} -> {fm.rocks?.Length ?? 0}, water sources {w0} -> {fm.waterSources?.Length ?? 0}");
        }
    }

    // a plain list: each original's copies appended after it is found (no duplicates)
    static T[] Plain<T>(T[] a) where T : Object
    {
        if (a == null) return null;
        var l = a.ToList(); var have = new HashSet<Object>(a.Where(x => x != null));
        foreach (var x in a)
            foreach (var m in CopiesOf(x))
                if (Counter(x, m) is T c && have.Add(c)) l.Add(c);
        return l.ToArray();
    }

    // ================================================================================================================ cassette hub
    static void Hub()
    {
        foreach (var hub in Object.FindObjectsOfType<CassetteHub>(true))
        {
            Pull(hub);
            int b0 = hub.boxes?.Length ?? 0;
            hub.boxes = Plain(hub.boxes ?? new Boombox[0]);
            for (int i = b0; i < hub.boxes.Length; i++) { var b = hub.boxes[i]; Pull(b); b.id = i; b.hub = hub; Push(b); }
            // tapes too (12-04: 20 of each song): a boombox loads by the tape's id = its index in hub.tapes
            int t0 = hub.tapes?.Length ?? 0;
            hub.tapes = Plain(hub.tapes ?? new CassetteTape[0]);
            for (int i = t0; i < hub.tapes.Length; i++) { var t = hub.tapes[i]; Pull(t); t.id = i; t.hub = hub; Push(t); }
            if (hub.tapes.Length != t0) log.Add($"CassetteHub: tapes {t0} -> {hub.tapes.Length} (new tapes' id = their index)");
            Push(hub);
            if (hub.boxes.Length != b0) log.Add($"CassetteHub: boxes {b0} -> {hub.boxes.Length} (new boomboxes' id = their index)");
        }
    }

    // ================================================================================================================ sweep
    // owner type -> arrays that always grow together (a row each); owner type -> plain lists (no sibling check)
    static readonly Dictionary<string, string[]> Parallel = new Dictionary<string, string[]> {
        { "CampLights", new[] { "lights", "baseIntensity", "alwaysOn" } },
        { "TentManager", new[] { "hammerHeads", "hammerPickups" } } };
    static readonly Dictionary<string, string[]> PlainLists = new Dictionary<string, string[]> {
        { "HeldGhost", new[] { "all", "solid" } }, { "CampLights", new[] { "lanterns", "lampLights" } }, { "CookKitchen", new[] { "vessels", "foods" } },
        { "LitterManager", new[] { "bags" } }, { "CookVessel", new[] { "buckets" } } };
    static readonly string[] SkipTypes = { "FireManager", "CassetteHub", "LightVolumeManager", "VRCObjectPool", "ShackSpawner", "VRCSceneDescriptor", "PipelineManager" };
    static readonly Regex TopElem = new Regex(@"^([^\.]+)\.Array\.data\[(\d+)\]$");

    static void Sweep()
    {
        int seen = 0, changedN = 0;
        var pairs = new Dictionary<string, int>();
        foreach (var mb in Object.FindObjectsOfType<MonoBehaviour>(true))
        {
            if (Skip(mb) || SkipTypes.Contains(mb.GetType().Name)) continue;
            seen++;
            int og = groupOf.TryGetValue(mb.gameObject, out int x) ? x : -1;
            bool isCopy = cloneIndex.TryGetValue(mb.gameObject, out var ci);
            bool Hit(Object o, out int g) => groupOf.TryGetValue(o, out g) && g != og && groupClones[g].Count > 0;
            // a quick look first (no pull)
            bool any = false;
            { var it = new SerializedObject(mb).GetIterator(); while (it.Next(true)) if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue != null && Hit(it.objectReferenceValue, out _)) { any = true; break; } }
            if (!any) continue;
            var us = mb as UdonSharpBehaviour; if (us != null) Pull(us);
            var so = new SerializedObject(mb);
            var hits = new List<(string arr, int idx, Object val)>(); var singles = new List<(string path, Object val, int g)>(); var nested = new List<string>();
            var p = so.GetIterator();
            while (p.Next(true))
            {
                if (p.propertyType != SerializedPropertyType.ObjectReference || p.objectReferenceValue == null || !Hit(p.objectReferenceValue, out int g)) continue;
                var m = TopElem.Match(p.propertyPath);
                if (m.Success) hits.Add((m.Groups[1].Value, int.Parse(m.Groups[2].Value), p.objectReferenceValue));
                else if (!p.propertyPath.Contains(".Array.")) singles.Add((p.propertyPath, p.objectReferenceValue, g));
                else nested.Add(p.propertyPath);
            }
            string owner = PathOf(mb.transform) + " " + mb.GetType().Name, tn = mb.GetType().Name;
            bool ch = false;
            foreach (var n in nested.Take(3)) log.Add($"WARNING {owner}.{n}: an original inside a nested array: not extended");

            // single references of a copy to another pool's original: the copy with the same number
            if (isCopy)
                foreach (var s in singles)
                {
                    var list = groupClones[s.g];
                    if (ci.i >= list.Count) continue;
                    var to = Counter(s.val, list[ci.i]); if (to == null) continue;
                    var sp = so.FindProperty(s.path); if (sp == null) continue;
                    sp.objectReferenceValue = to; ch = true;
                    string key = tn + "." + s.path; pairs[key] = pairs.TryGetValue(key, out int pc) ? pc + 1 : 1;
                }

            // arrays
            var tops = new List<SerializedProperty>();
            { var q = so.GetIterator(); q.Next(true); do { if (q.isArray && q.propertyType != SerializedPropertyType.String) tops.Add(q.Copy()); } while (q.Next(false)); }
            foreach (var grp in hits.GroupBy(h => h.arr))
            {
                var arr = so.FindProperty(grp.Key); if (arr == null) continue;
                int size = arr.arraySize;
                string[] set = null;
                if (Parallel.TryGetValue(tn, out var par) && par.Contains(grp.Key)) set = par.Where(n => so.FindProperty(n) != null && so.FindProperty(n).isArray && so.FindProperty(n).arraySize == size).ToArray();
                else if (PlainLists.TryGetValue(tn, out var pl) && pl.Contains(grp.Key)) set = new[] { grp.Key };
                else
                {
                    var sib = tops.Where(t => t.name != grp.Key && t.arraySize == size).ToList();
                    if (sib.Count == 0) set = new[] { grp.Key };
                    else if (sib.All(t => t.arrayElementType.StartsWith("PPtr") && grp.All(h => { var e = t.GetArrayElementAtIndex(h.idx).objectReferenceValue; return e != null && groupOf.TryGetValue(e, out int eg) && groupOf.TryGetValue(h.val, out int hg) && eg == hg; })))
                        set = new[] { grp.Key }.Concat(sib.Select(t => t.name)).ToArray();
                    else { log.Add($"WARNING {owner}.{grp.Key}: holds {grp.Count()} original(s) but has same-length siblings ({string.Join(", ", sib.Select(t => t.name))}) not proven parallel: not extended"); continue; }
                }
                int before = size;
                var present = new HashSet<Object>(Enumerable.Range(0, size).Select(i => arr.GetArrayElementAtIndex(i).objectReferenceValue).Where(o => o != null));
                foreach (var h in grp.GroupBy(h => h.idx).Select(g => g.First()).OrderBy(h => h.idx))
                    foreach (var m in CopiesOf(h.val))
                    {
                        var c = Counter(h.val, m);
                        if (c == null || present.Contains(c)) continue;
                        present.Add(c);
                        foreach (var name in set)
                        {
                            var a = so.FindProperty(name);
                            int ni = a.arraySize; a.arraySize = ni + 1;
                            var src = a.GetArrayElementAtIndex(h.idx); var dst = a.GetArrayElementAtIndex(ni);
                            if (src.propertyType == SerializedPropertyType.ObjectReference) { var v = src.objectReferenceValue; var cv = Counter(v, m); dst.objectReferenceValue = cv != null ? cv : v; }
                            else if (!CopyValue(src, dst)) log.Add($"WARNING {owner}.{name}[{ni}]: value type {src.propertyType} not copied");
                        }
                        ch = true;
                    }
                if (arr.arraySize != before) log.Add($"{owner}.{grp.Key}: {before} -> {so.FindProperty(grp.Key).arraySize}" + (set.Length > 1 ? " (with " + string.Join(", ", set.Where(n => n != grp.Key)) + ")" : ""));
            }
            if (!ch) continue;
            so.ApplyModifiedPropertiesWithoutUndo();
            if (us != null) Push(us); else EditorUtility.SetDirty(mb);
            changedN++;
        }
        foreach (var kv in pairs) log.Add($"paired by number: {kv.Value} copies' {kv.Key} -> the other pool's copy with the same number");
        log.Add($"sweep: {seen} behaviours checked, {changedN} changed");
    }

    static bool CopyValue(SerializedProperty s, SerializedProperty d)
    {
        switch (s.propertyType)
        {
            case SerializedPropertyType.Integer: case SerializedPropertyType.LayerMask: case SerializedPropertyType.Character: d.longValue = s.longValue; return true;
            case SerializedPropertyType.Boolean: d.boolValue = s.boolValue; return true;
            case SerializedPropertyType.Float: d.doubleValue = s.doubleValue; return true;
            case SerializedPropertyType.String: d.stringValue = s.stringValue; return true;
            case SerializedPropertyType.Color: d.colorValue = s.colorValue; return true;
            case SerializedPropertyType.Vector2: d.vector2Value = s.vector2Value; return true;
            case SerializedPropertyType.Vector3: d.vector3Value = s.vector3Value; return true;
            case SerializedPropertyType.Vector4: d.vector4Value = s.vector4Value; return true;
            case SerializedPropertyType.Quaternion: d.quaternionValue = s.quaternionValue; return true;
            case SerializedPropertyType.Enum: d.enumValueIndex = s.enumValueIndex; return true;
            case SerializedPropertyType.Rect: d.rectValue = s.rectValue; return true;
            case SerializedPropertyType.Bounds: d.boundsValue = s.boundsValue; return true;
            default: return false;
        }
    }

    // ================================================================================================================ light volumes
    static void LightVolumes(List<VRCObjectPool> grown)
    {
        var pls = newRoots.Where(g => g != null).SelectMany(g => g.GetComponentsInChildren<PointLightVolumeInstance>(true)).ToList();
        if (pls.Count == 0) { log.Add("light volumes: no copied point lights"); return; }
        var asm = typeof(LightVolumeManager).Assembly; var all = System.AppDomain.CurrentDomain.GetAssemblies();
        System.Type T(string n) => asm.GetType("VRCLightVolumes." + n) ?? all.SelectMany(a => { try { return a.GetTypes(); } catch { return new System.Type[0]; } }).FirstOrDefault(t => t.Name == n);
        var onboard = T("LightVolumeSceneSetup")?.GetMethod("OnboardHierarchy", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        var roots = grown.Where(p => p != null && p.Pool != null && p.Pool.Any(g => g != null && g.GetComponentInChildren<PointLightVolumeInstance>(true) != null)).Select(p => p.gameObject).ToList();
        if (onboard != null) foreach (var r in roots) onboard.Invoke(null, new object[] { r, null, false });
        else log.Add("light volumes: WARNING onboarding not found: registered by hand");
        var mgr = Object.FindObjectsOfType<LightVolumeManager>(true).FirstOrDefault();
        if (mgr == null) { log.Add("light volumes: WARNING no LightVolumeManager"); return; }
        Pull(mgr);
        var list = (mgr.PointLightVolumeInstances ?? new PointLightVolumeInstance[0]).ToList(); int before = list.Count, byHand = 0;
        foreach (var pl in pls)
        {
            if (list.Contains(pl)) continue;
            Pull(pl); pl.LightVolumeManager = mgr; pl.RegistryOrder = list.Count; Push(pl);
            list.Add(pl); byHand++;
        }
        if (byHand > 0) { mgr.PointLightVolumeInstances = list.ToArray(); Push(mgr); }
        var sync = T("LightVolumeManagerEditorBackend")?.GetMethod("SynchronizeRegistryMetadata", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (sync != null) sync.Invoke(null, new object[] { mgr });
        else for (int i = 0; i < list.Count; i++) if (list[i] != null && list[i].RegistryOrder != i) { Pull(list[i]); list[i].RegistryOrder = i; Push(list[i]); }
        Pull(mgr);
        log.Add($"light volumes: {pls.Count} copied point lights ({roots.Count} pools onboarded, {byHand} added by hand); registry {before} -> {mgr.PointLightVolumeInstances?.Length ?? 0}, order {(sync != null ? "resynced" : "set by hand")}"
                + " (the manager draws at most 128 lit at once; pooled ones count only while out and on)");
    }

    // ================================================================================================================ flints, cookers
    // once FireSteel has `Collider[] flints` / CookSpoon `Transform[] cookers`, every one lists them all (originals + copies)
    static void FillAll<T>(string single, string many) where T : UdonSharpBehaviour
    {
        var owners = Object.FindObjectsOfType<T>(true);
        if (owners.Length == 0) return;
        var vals = new List<Object>();
        foreach (var o in owners)
        {
            var v = new SerializedObject(o).FindProperty(single)?.objectReferenceValue;
            if (v == null) continue;
            if (!vals.Contains(v)) vals.Add(v);
            foreach (var m in CopiesOf(v)) { var c = Counter(v, m); if (c != null && !vals.Contains(c)) vals.Add(c); }
        }
        if (new SerializedObject(owners[0]).FindProperty(many) == null) { log.Add($"{typeof(T).Name}: no `{many}` list yet: copies use the {single} with the same number"); return; }
        int n = 0;
        foreach (var o in owners)
        {
            Pull(o);
            var so = new SerializedObject(o); var a = so.FindProperty(many);
            if (a == null || !a.isArray) continue;
            a.arraySize = vals.Count;
            for (int i = 0; i < vals.Count; i++) a.GetArrayElementAtIndex(i).objectReferenceValue = vals[i];
            so.ApplyModifiedPropertiesWithoutUndo(); Push(o); n++;
        }
        log.Add($"{typeof(T).Name}.{many}: {n} filled with {vals.Count}");
    }

    // ================================================================================================================ the rest
    static void LightsOff()
    {
        int n = 0;
        foreach (var g in newRoots.Where(g => g != null))
        {
            foreach (var l in g.GetComponentsInChildren<CampLantern>(true)) { Pull(l); if (l.lit) { l.lit = false; Push(l); n++; } }
            foreach (var f in g.GetComponentsInChildren<ShackFlashlight>(true)) { Pull(f); if (f.on) { f.on = false; Push(f); n++; } }
        }
        log.Add($"lights: {n} more copied lanterns / flashlights set to start off");
    }

    // another helper's wooden-lantern flame registration, when it is in the project
    static void LanternFlame()
    {
        var t = System.AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("R9LanternFlame")).FirstOrDefault(x => x != null);
        var m = t?.GetMethod("Apply", BindingFlags.Static | BindingFlags.Public, null, System.Type.EmptyTypes, null);
        if (m == null) { log.Add("R9LanternFlame: not in the project, skipped (run it after this patch when it lands)"); return; }
        var r = m.Invoke(null, null);
        log.Add("R9LanternFlame.Apply: " + First(r as string ?? "(done)"));
    }
}
