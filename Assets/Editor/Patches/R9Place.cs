using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Round 31 placements (Cor's VR playtest 12-04), edited in place on the open scene (Assets/Campsite/TestForestVRC.unity).
// Apply() runs the four patches in order; each can also run on its own:
//   R9BigTreeBark  the big tree's trunk and roots get a mesh collider (no branches)
//   R9FireRocks    every fire ring rock (the pickups and the stone rings) one grey basalt look; 40 more loose in the forest
//   R9ToolsOut     an axe on the dock, two axes leaning on the river bridge, an axe and a shovel at the roadside shed,
//                  shelf-stable supplies on the drive-in sites' tables and food lockers
//   R9ShackWood    a small stack of firewood rounds in a corner of the supply shack
// This file also holds what they share: full working copies of scene objects (references inside a copied group
// re-pointed at the copies, as R9PoolCounts does), the registration sweep (every list that holds an original gets its
// copies: FireManager's parallel fuel arrays and rocks, the tents' hammer lists, the kitchen's vessels and foods, the
// ground watch...), and ground / surface helpers. Idempotent: a holder that already has its objects is left alone.
// Nothing is saved.
public static class R9Place
{
    public const int PickupLayer = 13, Walkthrough = 17, Foliage = 23, Environment = 11;
    public const string HolderRoot = "R31Placed";

    [MenuItem("Campsite/Patches/R9Place (r31: tree collider, rocks, tools, supplies, shack firewood)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        var outs = new List<string>();
        outs.Add(R9BigTreeBark.Apply());
        outs.Add(R9FireRocks.Apply());
        outs.Add(R9ToolsOut.Apply());
        outs.Add(R9ShackWood.Apply());
        return string.Join("\n", outs);
    }

    // ============================================================================================================ log, run
    public static List<string> log = new List<string>();
    static Dictionary<Object, int> groupOf;
    static List<List<Dictionary<Object, Object>>> groupClones;
    static Dictionary<GameObject, int> groupKey;
    static HashSet<GameObject> cloneGos;
    static List<GameObject> cloneRoots;

    public static void Begin()
    {
        log = new List<string>();
        groupOf = new Dictionary<Object, int>(); groupClones = new List<List<Dictionary<Object, Object>>>();
        groupKey = new Dictionary<GameObject, int>(); cloneGos = new HashSet<GameObject>(); cloneRoots = new List<GameObject>();
        Physics.SyncTransforms();
    }

    public static string End(string tag)
    {
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        var s = "[" + tag + "] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    public static void Try(string what, System.Action a)
    {
        try { a(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); }
    }

    // ============================================================================================================ scene
    public static string PathOf(Transform t) { var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }
    public static GameObject Root(string name) => EditorSceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(r => r.name == name);
    public static Transform Find(string path)
    {
        var parts = path.Split('/'); var r = Root(parts[0]); if (r == null) return null;
        var t = r.transform;
        for (int i = 1; i < parts.Length && t != null; i++) t = t.Find(parts[i]);
        return t;
    }
    // R31Placed/<name>: made when missing; `fresh` false when it already holds something (the step was done before)
    public static Transform Holder(string name, out bool fresh)
    {
        var root = Root(HolderRoot);
        if (root == null) root = new GameObject(HolderRoot);
        var h = root.transform.Find(name);
        if (h == null) { h = new GameObject(name).transform; h.SetParent(root.transform, false); }
        fresh = h.childCount == 0;
        return h;
    }
    public static Transform HolderUnder(Transform parent, string name, out bool fresh)
    {
        var h = parent.Find(name);
        if (h == null) { h = new GameObject(name).transform; h.SetParent(parent, false); }
        fresh = h.childCount == 0;
        return h;
    }

    public static void Pull(UdonSharpBehaviour b) { if (b != null) UdonSharpEditorUtility.CopyUdonToProxy(b); }
    public static void Push(UdonSharpBehaviour b) { if (b == null) return; UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b); }

    // is it one of the items of a VRCObjectPool (the shack's pools)?
    public static bool Pooled(GameObject g)
    {
        foreach (var p in Object.FindObjectsOfType<VRCObjectPool>(true))
            if (p.Pool != null && p.Pool.Contains(g)) return true;
        return false;
    }

    // ============================================================================================================ ground
    static Terrain terrain;
    public static Terrain Terr()
    {
        if (terrain == null) terrain = Terrain.activeTerrain != null ? Terrain.activeTerrain : Object.FindObjectOfType<Terrain>();
        return terrain;
    }
    public static float TY(float x, float z) { var t = Terr(); return t.SampleHeight(new Vector3(x, 0f, z)) + t.transform.position.y; }
    public static float TY(Vector3 p) => TY(p.x, p.z);
    public static Vector3 TNormal(float x, float z)
    {
        var t = Terr(); var d = t.terrainData; var o = t.transform.position;
        return d.GetInterpolatedNormal((x - o.x) / d.size.x, (z - o.z) / d.size.z);
    }
    public static bool InWater(float x, float z) =>
        CampsiteLayout.River.Dist(x, z) < CampsiteLayout.RiverHalfWidth + 1.5f || CampsiteLayout.LakeE(x, z) < 1.06f;

    // the first solid thing straight down at (x, z) is the terrain (not a log, a boulder, a deck or a table)
    public static bool TerrainFirst(float x, float z)
    {
        float top = TY(x, z) + 40f;
        var hits = Physics.RaycastAll(new Vector3(x, top, z), Vector3.down, 80f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore);
        if (hits.Length == 0) return false;
        var first = hits.OrderBy(h => h.distance).First();
        return first.collider is TerrainCollider;
    }

    // world vertices of the meshes under `root` (not particles), at most `max`, spread over all of them
    public static List<Vector3> Verts(Transform root, int max = 600, System.Func<MeshFilter, bool> keep = null)
    {
        var all = new List<Vector3>();
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null || (keep != null && !keep(mf))) continue;
            var mr = mf.GetComponent<MeshRenderer>(); if (mr == null || !mr.enabled || !mf.gameObject.activeSelf) continue;   // not the shovel's hidden dirt clump
            var m = mf.transform.localToWorldMatrix;   // (the editor reads meshes that aren't Read/Write enabled too)
            foreach (var v in mf.sharedMesh.vertices) all.Add(m.MultiplyPoint3x4(v));
        }
        if (all.Count <= max) return all;
        var o = new List<Vector3>(); float step = all.Count / (float)max;
        for (float i = 0; i < all.Count; i += step) o.Add(all[(int)i]);
        // keep the extremes too (the foot, the top, the ends)
        o.Add(all.OrderBy(v => v.y).First()); o.Add(all.OrderBy(v => -v.y).First());
        return o;
    }

    // the MeshRenderers' bounds under `root` (never particles), or false when there are none
    public static bool RBounds(Transform root, out Bounds b)
    {
        b = default; bool any = false;
        foreach (var r in root.GetComponentsInChildren<MeshRenderer>(false))
        {
            if (!r.enabled) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        return any;
    }

    // lowers / raises `root` so its lowest point rests `sink` metres into the terrain (positive = into the ground)
    public static void SeatOnTerrain(Transform root, float sink)
    {
        Physics.SyncTransforms();
        var vs = Verts(root, 500);
        if (vs.Count == 0) return;
        float lo = vs.Min(v => v.y - TY(v));
        root.position -= Vector3.up * (lo + sink);
    }

    // ============================================================================================================ copies
    static void AddGroup(GameObject root, int g)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            groupOf[t.gameObject] = g;
            foreach (var c in t.GetComponents<Component>()) if (c != null) groupOf[c] = g;
        }
    }

    static bool SkipBehaviour(MonoBehaviour mb)
    {
        if (mb == null || mb is VRC.Udon.UdonBehaviour) return true;
        var ns = mb.GetType().Namespace ?? "";
        return ns.StartsWith("UnityEngine.UI") || ns.StartsWith("TMPro") || ns.StartsWith("UnityEngine.EventSystems");
    }

    // A full working copy of srcs[0] (the item) and srcs[1..] (its dependents, e.g. a tin's hidden fish), each at its
    // original's pose under `parent`, named names[i]. Every reference inside the group points at the copies; references
    // out of it (FireManager, the kitchen, shared pools) are kept. A copied PoolDeps keeps only dependents that were
    // copied with it (else switching the copy on would switch on the original's hidden helpers). Returns original -> copy.
    public static Dictionary<Object, Object> Clone(GameObject[] srcs, Transform parent, string[] names, out GameObject[] made)
    {
        if (!groupKey.TryGetValue(srcs[0], out int g))
        {
            g = groupClones.Count; groupClones.Add(new List<Dictionary<Object, Object>>()); groupKey[srcs[0]] = g;
            foreach (var s in srcs) AddGroup(s, g);
        }
        foreach (var s in srcs) foreach (var u in s.GetComponentsInChildren<UdonSharpBehaviour>(true)) Pull(u);
        var map = new Dictionary<Object, Object>();
        made = new GameObject[srcs.Length];
        for (int i = 0; i < srcs.Length; i++)
        {
            var c = Object.Instantiate(srcs[i], parent, true);
            c.name = names[i];
            var a = srcs[i].GetComponentsInChildren<Transform>(true); var b = c.GetComponentsInChildren<Transform>(true);
            for (int k = 0; k < a.Length && k < b.Length; k++)
            {
                map[a[k].gameObject] = b[k].gameObject;
                var ca = a[k].GetComponents<Component>(); var cb = b[k].GetComponents<Component>();
                for (int j = 0; j < ca.Length && j < cb.Length; j++) if (ca[j] != null && cb[j] != null && ca[j].GetType() == cb[j].GetType()) map[ca[j]] = cb[j];
            }
            made[i] = c;
        }
        var mine = new HashSet<GameObject>(made.SelectMany(m => m.GetComponentsInChildren<Transform>(true)).Select(t => t.gameObject));
        foreach (var c in made)
            foreach (var mb in c.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (SkipBehaviour(mb)) continue;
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
        foreach (var c in made)
            foreach (var pd in c.GetComponentsInChildren<PoolDeps>(true))
            {
                Pull(pd);
                var keep = (pd.deps ?? new GameObject[0]).Where(d => d != null && mine.Contains(d)).ToArray();
                if (keep.Length != (pd.deps?.Length ?? 0)) { log.Add($"{c.name}: PoolDeps kept {keep.Length} of {pd.deps?.Length ?? 0} (the rest are the original's)"); pd.deps = keep; Push(pd); }
            }
        foreach (var go in mine) { GameObjectUtility.SetStaticEditorFlags(go, 0); cloneGos.Add(go); EditorUtility.SetDirty(go); }
        groupClones[g].Add(map);
        cloneRoots.AddRange(made);
        return map;
    }

    // a copy that found no place: forgotten (no list gets it) and destroyed
    public static void Discard(GameObject[] made)
    {
        var set = new HashSet<GameObject>(made.Where(m => m != null).SelectMany(m => m.GetComponentsInChildren<Transform>(true)).Select(t => t.gameObject));
        foreach (var l in groupClones) l.RemoveAll(m => m.Values.OfType<GameObject>().Any(set.Contains));
        foreach (var go in set) cloneGos.Remove(go);
        cloneRoots.RemoveAll(r => r == null || set.Contains(r));
        foreach (var m in made) if (m != null) Object.DestroyImmediate(m);
    }

    public static GameObject CloneOne(GameObject src, Transform parent, string name)
    {
        Clone(new[] { src }, parent, new[] { name }, out var made);
        return made[0];
    }

    // a pickup copy held still where it was put until it is first picked up and dropped (DigLoot, as R9TreeShovels)
    public static void Pin(GameObject g, float reach = 0.08f)
    {
        var rb = g.GetComponent<Rigidbody>(); if (rb != null) { rb.isKinematic = true; EditorUtility.SetDirty(rb); }
        var loot = g.GetComponent<DigLoot>(); if (loot == null) loot = g.AddUdonSharpComponent<DigLoot>();
        loot.home = g.transform.position; loot.homeReach = reach;
        Push(loot);
    }

    // an axe copy held still where it was put until first grabbed: Axe.stuck with nothing in it (see Axe.cs, r31)
    public static void PinAxe(GameObject g)
    {
        var rb = g.GetComponent<Rigidbody>(); if (rb != null) { rb.isKinematic = true; EditorUtility.SetDirty(rb); }
        var axe = g.GetComponent<Axe>(); if (axe == null) return;
        Pull(axe);
        var so = new SerializedObject(axe); var st = so.FindProperty("stuck");
        if (st == null) { log.Add($"WARNING {g.name}: Axe.stuck is not public (copy r31place's Axe.cs first): it rests on physics only"); return; }
        st.boolValue = true; so.ApplyModifiedPropertiesWithoutUndo();
        Push(axe);
    }

    // ============================================================================================================ registration
    static Object Counter(Object o, Dictionary<Object, Object> m) => o != null && m.TryGetValue(o, out var c) ? c : null;
    static IEnumerable<Dictionary<Object, Object>> CopiesOf(Object o) =>
        o != null && groupOf.TryGetValue(o, out int g) ? groupClones[g] : Enumerable.Empty<Dictionary<Object, Object>>();

    // Every list that holds an original gets the copies made since Begin(). FireManager first (its fuel arrays grow
    // together, rocks), then a sweep of every other behaviour (as R9PoolCounts.Sweep), then the ground watch.
    public static void Register()
    {
        if (cloneRoots.Count == 0) { log.Add("registration: nothing was copied"); return; }
        Try("fire manager", Fuel);
        Try("sweep", Sweep);
        Try("ground watch", Watch);
    }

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
                    fb.Add(fb[i]); wet.Add(wet[i]); lit.Add(-1);
                    have.Add(cf); added++;
                }
            }
            if (added > 0)
            {
                fm.fuel = fuel.ToArray(); fm.fuelKind = kind.ToArray(); fm.fuelWood = fw.ToArray(); fm.fuelTinder = ft.ToArray();
                fm.fuelPickup = fp.ToArray(); fm.fuelRend = fr.ToArray(); fm.fuelBase = fb.ToArray(); fm.wetStart = wet.ToArray(); fm.fuelLitter = lit.ToArray();
                if (fm.burnFire != null && fm.burnFire.Length == n0) fm.burnFire = fm.burnFire.Concat(Enumerable.Repeat(-1, added)).ToArray();
            }
            int r0 = fm.rocks?.Length ?? 0;
            if (fm.rocks != null)
            {
                var l = fm.rocks.ToList(); var hv = new HashSet<Object>(fm.rocks.Where(x => x != null));
                foreach (var x in fm.rocks) foreach (var m in CopiesOf(x)) if (Counter(x, m) is Transform c && hv.Add(c)) l.Add(c);
                fm.rocks = l.ToArray();
            }
            Push(fm);
            log.Add($"FireManager {PathOf(fm.transform)}: fuel {n0} -> {fm.fuel.Length} (parallel arrays together), rocks {r0} -> {fm.rocks?.Length ?? 0}");
        }
    }

    static readonly Dictionary<string, string[]> Parallel = new Dictionary<string, string[]> {
        { "CampLights", new[] { "lights", "baseIntensity", "alwaysOn" } },
        { "TentManager", new[] { "hammerHeads", "hammerPickups" } } };
    static readonly Dictionary<string, string[]> PlainLists = new Dictionary<string, string[]> {
        { "HeldGhost", new[] { "all" } }, { "CampLights", new[] { "lanterns", "lampLights" } }, { "CookKitchen", new[] { "vessels", "foods" } },
        { "LitterManager", new[] { "bags" } }, { "CookVessel", new[] { "buckets" } } };
    static readonly string[] SkipTypes = { "FireManager", "CassetteHub", "LightVolumeManager", "VRCObjectPool", "ShackSpawner", "PoolDeps", "VRCSceneDescriptor", "PipelineManager" };
    static readonly Regex TopElem = new Regex(@"^([^\.]+)\.Array\.data\[(\d+)\]$");

    static void Sweep()
    {
        int seen = 0, changedN = 0;
        foreach (var mb in Object.FindObjectsOfType<MonoBehaviour>(true))
        {
            if (SkipBehaviour(mb) || SkipTypes.Contains(mb.GetType().Name)) continue;
            if (cloneGos.Contains(mb.gameObject)) continue;          // the copies were wired when they were made
            seen++;
            int og = groupOf.TryGetValue(mb.gameObject, out int x) ? x : -1;
            bool Hit(Object o, out int g) => groupOf.TryGetValue(o, out g) && g != og && groupClones[g].Count > 0;
            bool any = false;
            { var it = new SerializedObject(mb).GetIterator(); while (it.Next(true)) if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue != null && Hit(it.objectReferenceValue, out _)) { any = true; break; } }
            if (!any) continue;
            var us = mb as UdonSharpBehaviour; if (us != null) Pull(us);
            var so = new SerializedObject(mb);
            var hits = new List<(string arr, int idx, Object val)>();
            var p = so.GetIterator();
            while (p.Next(true))
            {
                if (p.propertyType != SerializedPropertyType.ObjectReference || p.objectReferenceValue == null || !Hit(p.objectReferenceValue, out _)) continue;
                var m = TopElem.Match(p.propertyPath);
                if (m.Success) hits.Add((m.Groups[1].Value, int.Parse(m.Groups[2].Value), p.objectReferenceValue));
            }
            string owner = PathOf(mb.transform) + " " + mb.GetType().Name, tn = mb.GetType().Name;
            bool ch = false;
            var tops = new List<SerializedProperty>();
            { var q = so.GetIterator(); q.Next(true); do { if (q.isArray && q.propertyType != SerializedPropertyType.String) tops.Add(q.Copy()); } while (q.Next(false)); }
            foreach (var grp in hits.GroupBy(h => h.arr))
            {
                var arr = so.FindProperty(grp.Key); if (arr == null) continue;
                int size = arr.arraySize;
                string[] set;
                if (Parallel.TryGetValue(tn, out var par) && par.Contains(grp.Key)) set = par.Where(n => so.FindProperty(n) != null && so.FindProperty(n).isArray && so.FindProperty(n).arraySize == size).ToArray();
                else if (PlainLists.TryGetValue(tn, out var pl) && pl.Contains(grp.Key)) set = new[] { grp.Key };
                else
                {
                    var sib = tops.Where(t => t.name != grp.Key && t.arraySize == size).ToList();
                    if (sib.Count == 0) set = new[] { grp.Key };
                    else if (sib.All(t => t.arrayElementType.StartsWith("PPtr") && grp.All(h => { var e = t.GetArrayElementAtIndex(h.idx).objectReferenceValue; return e != null && groupOf.TryGetValue(e, out int eg) && groupOf.TryGetValue(h.val, out int hg) && eg == hg; })))
                        set = new[] { grp.Key }.Concat(sib.Select(t => t.name)).ToArray();
                    else { log.Add($"WARNING {owner}.{grp.Key}: holds an original but has same-length siblings ({string.Join(", ", sib.Select(t => t.name))}) not proven parallel: not extended"); continue; }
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
                if (so.FindProperty(grp.Key).arraySize != before) log.Add($"{owner}.{grp.Key}: {before} -> {so.FindProperty(grp.Key).arraySize}" + (set.Length > 1 ? " (with " + string.Join(", ", set.Where(n => n != grp.Key)) + ")" : ""));
            }
            if (!ch) continue;
            so.ApplyModifiedPropertiesWithoutUndo();
            if (us != null) Push(us); else EditorUtility.SetDirty(mb);
            changedN++;
        }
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
            default: return false;
        }
    }

    // every HeldGhost of the copies on the PickupGroundWatch list (the sweep adds those whose originals were on it;
    // this catches the rest)
    static void Watch()
    {
        var watchGo = GameObject.Find(CampsiteInteract.WatchName);
        var watch = watchGo != null ? watchGo.GetComponent<HeldGhost>() : null;
        if (watch == null) { log.Add("WARNING no PickupGroundWatch: copies not on the ground watch"); return; }
        Pull(watch);
        var list = (watch.all ?? new HeldGhost[0]).Where(h => h != null).ToList(); int before = list.Count;
        foreach (var r in cloneRoots) if (r != null) foreach (var h in r.GetComponentsInChildren<HeldGhost>(true)) if (h != watch && !list.Contains(h)) list.Add(h);
        watch.all = list.ToArray(); Push(watch);
        log.Add($"PickupGroundWatch.all {before} -> {list.Count}");
    }

    // ============================================================================================================ leaning
    // Leans `root` against `wall` (colliders) on the wall side `N` (horizontal, pointing out of the wall at `wallPoint`):
    // rotFor(N) gives its rotation (foot down, top tilted toward the wall). Its foot stands on the terrain and it slides
    // toward the wall until its first vertex is 4 mm off it (horizontal rays from every vertex), re-seated each step.
    // False (and why) when nothing of the wall is in front of it, or the first touch is low on it (it would tip over).
    public static bool Lean(Transform root, System.Func<Vector3, Quaternion> rotFor, Vector3 wallPoint, Vector3 N, float startOut, List<Collider> wall, out string why)
    {
        why = "";
        root.rotation = rotFor(N);
        var p = wallPoint + N * startOut; p.y = TY(p) + 1f;
        root.position = p;
        float minC = 0f; Vector3 touch = Vector3.zero;
        for (int iter = 0; iter < 5; iter++)
        {
            SeatOnTerrain(root, -0.004f);
            Physics.SyncTransforms();
            var vs = Verts(root, 500);
            minC = float.MaxValue;
            foreach (var v in vs)
            {
                var ray = new Ray(v + N * 2f, -N);
                foreach (var c in wall)
                    if (c != null && c.Raycast(ray, out var h, 4f)) { float cl = h.distance - 2f; if (cl < minC) { minC = cl; touch = v; } }
            }
            if (minC == float.MaxValue) { why = "nothing of the wall in front of it"; return false; }
            root.position -= N * (minC - 0.004f);
        }
        SeatOnTerrain(root, -0.004f);
        Physics.SyncTransforms();
        var fin = Verts(root, 500);
        float lo = fin.Min(v => v.y), hi = fin.Max(v => v.y);
        // the touching point after the last slide
        float best = float.MaxValue; Vector3 tp = Vector3.zero;
        foreach (var v in fin)
        {
            var ray = new Ray(v + N * 2f, -N);
            foreach (var c in wall) if (c != null && c.Raycast(ray, out var h, 4f)) { float cl = h.distance - 2f; if (cl < best) { best = cl; tp = v; } }
        }
        float frac = (tp.y - lo) / Mathf.Max(0.01f, hi - lo);
        if (best > 0.03f) { why = $"ends {best:F3} m off the wall"; return false; }
        if (frac < 0.55f) { why = $"touches the wall low ({frac:F2} of its height): would tip"; return false; }
        // the very top has the wall right behind it (not a window or a gap it pokes into)
        var top = fin.OrderBy(v => -v.y).First(); float topGap = float.MaxValue;
        foreach (var c in wall) if (c != null && c.Raycast(new Ray(top + N * 2f, -N), out var th, 4f)) topGap = Mathf.Min(topGap, th.distance - 2f);
        if (topGap > 0.08f) { why = topGap == float.MaxValue ? "nothing of the wall behind its top: would tip" : $"its top stands {topGap:F2} m off the wall (a gap or window): would tip"; return false; }
        why = $"touches at {frac:F2} of its height";
        return true;
    }

    // nothing but `allowed`, the terrain and its own colliders in a thin capsule along the item (foot to top)
    public static bool ClearAlong(Transform root, IEnumerable<Collider> allowed, float radius = 0.03f)
    {
        Physics.SyncTransforms();
        var vs = Verts(root, 400);
        if (vs.Count == 0) return true;
        var lo = vs.OrderBy(v => v.y).First(); var hi = vs.OrderBy(v => -v.y).First();
        var ok = new HashSet<Collider>(allowed ?? new Collider[0]);
        var a = Vector3.Lerp(lo, hi, 0.12f); var b = Vector3.Lerp(lo, hi, 0.92f);
        foreach (var c in Physics.OverlapCapsule(a, b, radius, ~0, QueryTriggerInteraction.Ignore))
        {
            if (c is TerrainCollider || ok.Contains(c) || c.transform.IsChildOf(root)) continue;
            return false;
        }
        return true;
    }

    // ============================================================================================================ surfaces
    // Puts `item` (copy, already made) upright with a random turn on the flat top of `surface` (colliders), at a free
    // spot: all four corners of its footprint on that top within 1.2 cm, its box clear of everything else, `gap` metres
    // from `taken` spots. The top is the highest flat part found by rays (a table top, not its benches).
    public static bool PutOn(GameObject item, List<Collider> surface, Bounds area, System.Random rng, List<Vector3> taken, float gap, out string where)
    {
        where = "";
        Physics.SyncTransforms();
        var pts = new List<Vector3>();
        for (float x = area.min.x + 0.05f; x <= area.max.x - 0.05f; x += 0.05f)
            for (float z = area.min.z + 0.05f; z <= area.max.z - 0.05f; z += 0.05f)
            {
                var ray = new Ray(new Vector3(x, area.max.y + 1f, z), Vector3.down);
                float bestD = float.MaxValue; RaycastHit bh = default;
                foreach (var c in surface) if (c != null && c.Raycast(ray, out var h, area.size.y + 2f) && h.distance < bestD) { bestD = h.distance; bh = h; }
                if (bestD < float.MaxValue && bh.normal.y > 0.95f) pts.Add(bh.point);
            }
        if (pts.Count == 0) { where = "no flat top found"; return false; }
        float top = pts.Max(q => q.y);
        var cands = pts.Where(q => q.y > top - 0.03f).OrderBy(_ => rng.Next()).ToList();
        var t = item.transform;
        var up0 = Quaternion.FromToRotation(t.rotation * Vector3.up, Vector3.up) * t.rotation;
        var own = new HashSet<Collider>(item.GetComponentsInChildren<Collider>(true));
        var surf = new HashSet<Collider>(surface);
        foreach (var c in cands)
        {
            if (taken.Any(q => Vector2.Distance(new Vector2(q.x, q.z), new Vector2(c.x, c.z)) < gap)) continue;
            t.rotation = Quaternion.AngleAxis((float)rng.NextDouble() * 360f, Vector3.up) * up0;
            t.position = c + Vector3.up * 0.5f;
            Physics.SyncTransforms();
            if (!RBounds(t, out var b)) { where = "no renderer"; return false; }
            t.position += new Vector3(c.x - b.center.x, c.y + 0.002f - b.min.y, c.z - b.center.z);
            Physics.SyncTransforms();
            RBounds(t, out b);
            // the footprint on the top
            bool flat = true;
            float ix = b.extents.x * 0.85f, iz = b.extents.z * 0.85f;
            foreach (var (dx, dz) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
            {
                var ray = new Ray(new Vector3(b.center.x + dx * ix, b.min.y + 0.3f, b.center.z + dz * iz), Vector3.down);
                float bestD = float.MaxValue; RaycastHit bh = default;
                foreach (var s in surface) if (s != null && s.Raycast(ray, out var h, 1f) && h.distance < bestD) { bestD = h.distance; bh = h; }
                if (bestD == float.MaxValue || Mathf.Abs(bh.point.y - c.y) > 0.012f) { flat = false; break; }
            }
            if (!flat) continue;
            // nothing else in its box (a hand's room above it too)
            var box = Physics.OverlapBox(b.center + Vector3.up * 0.04f, b.extents + new Vector3(0.01f, 0.03f, 0.01f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            if (box.Any(x => !own.Contains(x) && !surf.Contains(x) && !(x is TerrainCollider))) continue;
            taken.Add(c);
            where = $"({c.x:F2}, {c.y:F2}, {c.z:F2})";
            return true;
        }
        where = $"no free spot among {cands.Count}";
        return false;
    }
}
