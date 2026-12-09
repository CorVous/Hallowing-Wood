using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Round 16 mushrooms (Cor 12-03: "scatter the mushrooms around the forest and also make the fairy circle mushrooms
// pick-upable"), edited IN PLACE on the open scene (Assets/Campsite/TestForestVRC.unity). Idempotent: run it twice and
// nothing doubles. Does not save the scene.
//  1 the fairy ring's 33 mushrooms (LoreKit/FairyRing/mushrooms, flipped and sunk by hand: their transforms are kept,
//    and their glowing lore_mushroom material) become pickups: a box fitted to the part above the ground, a Rigidbody
//    (kinematic where it grows, free after the first drop: ForageShroom), VRCPickup, VRCObjectSync, HeldGhost on the
//    PickupGroundWatch list. Pickup layer, so the shovel's ground rays (FireManager.coverMask) and the dig zone ignore
//    them. The ring's shared LOD group goes (a mushroom carried away would vanish with the ring); each gets its own.
//  2 a pool of dormant kitchen mushrooms (ForestMushrooms/KitchenPool: copies of the picnic table's "Mushroom 1" and
//    its pieces, CookFood, alive = false, on the kitchen's foods list after every existing food)
//  3 ~46 clusters of 1-5 forest mushrooms (same KIRI A79 scan, a plain and a darker brown material, no glow) by tree
//    bases (shade side), fallen logs and stumps, off the trail tread, not in water, camp, buildings or kits, on bare
//    terrain (deterministic seed); pickups like the ring's, plus forageable: let go over a dish they wake a pool
//    mushroom there (ForageShroom). Grass and ferns right round each cluster are cleared.
public static class R9Shrooms
{
    const int PickupLayer = 13, Seed = 16031, Clusters = 46, PoolSize = 12;
    const float Proximity = 2.5f, CullHeight = 0.002f;
    const string Script = "Assets/Campsite/Scripts/ForageShroom.asset", HeldScript = "Assets/Campsite/Scripts/HeldGhost.asset";
    const string MushFbx = "Assets/Lore/Models/lore_mushroom.fbx", Gen = "Assets/Lore/Generated/";
    static readonly Vector3 Park = new Vector3(950f, 40f, 950f);   // off the terrain (x, z in -300..300), over respawn height
    static List<string> log;
    static Terrain terr;
    static HeldGhost watch;

    [MenuItem("Campsite/Patches/R9Shrooms (fairy ring mushroom pickups, forest mushrooms)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(Script) == null)
            return "[R9Shrooms] no program asset " + Script + " (make it and compile first): nothing done";
        terr = Terrain.activeTerrain != null ? Terrain.activeTerrain : Object.FindObjectOfType<Terrain>();
        if (terr == null) return "[R9Shrooms] no terrain: nothing done";
        var wg = GameObject.Find("PickupGroundWatch");
        watch = wg != null ? wg.GetComponent<HeldGhost>() : null;
        if (watch != null) UdonSharpEditorUtility.CopyUdonToProxy(watch); else log.Add("WARNING no PickupGroundWatch");
        Physics.SyncTransforms();
        var ghosts = new List<HeldGhost>();

        Step("fairy ring", () => Ring(ghosts));
        CookKitchen kitchen = Object.FindObjectsOfType<CookKitchen>(true).OrderBy(k => k.transform.root.name == "CookingKit" ? 0 : 1).FirstOrDefault();
        CookFood[] pool = new CookFood[0];
        if (kitchen == null) log.Add("WARNING no CookKitchen: forest mushrooms are plain pickups");
        else Step("kitchen pool", () => pool = Pool(kitchen, ghosts));
        Step("forest mushrooms", () => Forest(kitchen, pool, ghosts));

        if (watch != null)
        {
            var list = (watch.all ?? new HeldGhost[0]).ToList(); int before = list.Count;
            list = list.Where(h => h != null).ToList(); int nulls = before - list.Count, added = 0;
            foreach (var h in ghosts) if (h != null && !list.Contains(h)) { list.Add(h); added++; }
            watch.all = list.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch); EditorUtility.SetDirty(watch);
            log.Add($"PickupGroundWatch {before} -> {list.Count} ({added} added, {nulls} stale dropped)");
        }
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        var s = "[R9Shrooms] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static void Step(string what, System.Action a)
    {
        try { a(); Physics.SyncTransforms(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); }
    }

    // ================================================================================================================ helpers
    static float G(float x, float z) => terr.SampleHeight(new Vector3(x, 0, z)) + terr.transform.position.y;

    static GameObject FindPath(string path)
    {
        var parts = path.Split('/');
        foreach (var r in EditorSceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (r.name != parts[0]) continue;
            var t = r.transform;
            for (int i = 1; i < parts.Length && t != null; i++) t = t.Find(parts[i]);
            if (t != null) return t.gameObject;
        }
        return null;
    }

    static Transform SceneRoot(string name)
    {
        var g = FindPath(name);
        if (g == null) g = new GameObject(name);
        return g.transform;
    }

    static Transform Child(Transform parent, string name)
    {
        var t = parent.Find(name);
        if (t != null) return t;
        t = new GameObject(name).transform; t.SetParent(parent, false); t.gameObject.layer = 0;
        return t;
    }

    static Transform Fresh(Transform parent, string name)
    {
        for (int i = parent.childCount - 1; i >= 0; i--) if (parent.GetChild(i).name == name) Object.DestroyImmediate(parent.GetChild(i).gameObject);
        var t = new GameObject(name).transform; t.SetParent(parent, false); t.gameObject.layer = 0;
        return t;
    }

    static void GroundSettings(HeldGhost hg)
    {
        if (watch == null) return;
        hg.terrain = watch.terrain != null ? watch.terrain : terr.GetComponent<TerrainCollider>();
        hg.terrainMask = watch.terrainMask; hg.groundMask = watch.groundMask;
    }

    // the box round the part of the mesh above the ground (the mushrooms are sunk a little: a box down to the mesh's
    // bottom would sit under the terrain, and the ground watch would lift them out)
    static BoxCollider FitBox(GameObject g, Mesh mesh)
    {
        var t = g.transform; var verts = mesh.vertices;
        Vector3 mn = Vector3.one * 1e9f, mx = Vector3.one * -1e9f; int kept = 0;
        foreach (var v in verts)
        {
            var w = t.TransformPoint(v);
            if (w.y < G(w.x, w.z) - 0.004f) continue;
            mn = Vector3.Min(mn, v); mx = Vector3.Max(mx, v); kept++;
        }
        if (kept < 8) { mn = mesh.bounds.min; mx = mesh.bounds.max; }
        var box = R6Ens.Get<BoxCollider>(g);
        float s = Mathf.Max(1e-3f, t.lossyScale.x), minSide = 0.015f / s;
        box.center = (mn + mx) * 0.5f;
        box.size = new Vector3(Mathf.Max(mx.x - mn.x, minSide), Mathf.Max(mx.y - mn.y, minSide), Mathf.Max(mx.z - mn.z, minSide));
        box.isTrigger = false; box.enabled = true;
        return box;
    }

    // a mushroom pickup on `g` (which holds its MeshFilter + MeshRenderer); got-or-added, so a second run only refreshes
    static HeldGhost Pickup(GameObject g, Mesh mesh, bool forage, CookKitchen kitchen, CookFood[] pool, int seed)
    {
        g.layer = PickupLayer;
        GameObjectUtility.SetStaticEditorFlags(g, 0);
        var mr = g.GetComponent<MeshRenderer>();
        mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = true;
        var box = FitBox(g, mesh);
        var rb = R6Ens.Get<Rigidbody>(g);
        rb.mass = 0.05f; rb.drag = 0.4f; rb.angularDrag = 0.8f; rb.useGravity = true; rb.isKinematic = true;
        rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        var pk = R6Ens.Get<VRCPickup>(g);
        pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.orientation = VRC.SDKBase.VRC_Pickup.PickupOrientation.Any;
        pk.InteractionText = "Mushroom"; pk.UseText = ""; pk.proximity = Proximity; pk.pickupable = true;
        var os = R6Ens.Get<VRCObjectSync>(g);
        os.AllowCollisionOwnershipTransfer = false;
        var fs = g.GetComponent<ForageShroom>();
        if (fs == null) fs = g.AddUdonSharpComponent<ForageShroom>(); else UdonSharpEditorUtility.CopyUdonToProxy(fs);
        fs.forage = forage && kitchen != null && pool != null && pool.Length > 0;
        fs.kitchen = kitchen; fs.pool = pool ?? new CookFood[0]; fs.kind = "mushroom"; fs.seed = seed; fs.park = Park; fs.reach = 0.07f;
        UdonSharpEditorUtility.CopyProxyToUdon(fs); EditorUtility.SetDirty(fs);
        var hg = g.GetComponent<HeldGhost>();
        if (hg == null) hg = g.AddUdonSharpComponent<HeldGhost>(); else UdonSharpEditorUtility.CopyUdonToProxy(hg);
        hg.solid = new Collider[] { box }; GroundSettings(hg);
        UdonSharpEditorUtility.CopyProxyToUdon(hg); EditorUtility.SetDirty(hg);
        // its own LOD group (culled when it is a speck on screen; it travels with the mushroom)
        var lg = R6Ens.Get<LODGroup>(g);
        lg.SetLODs(new[] { new LOD(CullHeight, new Renderer[] { mr }) });
        lg.fadeMode = LODFadeMode.None; lg.animateCrossFading = false;
        lg.RecalculateBounds();
        EditorUtility.SetDirty(g);
        return hg;
    }

    // ================================================================================================================ 1 the ring
    static void Ring(List<HeldGhost> ghosts)
    {
        var ring = FindPath("LoreKit/FairyRing");
        var mush = ring != null ? ring.transform.Find("mushrooms") : null;
        if (mush == null) { log.Add("1 WARNING no LoreKit/FairyRing/mushrooms"); return; }
        var shared = mush.GetComponent<LODGroup>();
        if (shared != null) { Object.DestroyImmediate(shared); log.Add("1 the ring's shared LOD group removed"); }
        GameObjectUtility.SetStaticEditorFlags(mush.gameObject, 0);
        int n = 0, glow = 0; var under = new List<string>();
        // the spoil pile at full size (R7Dig: scale 0.62 x 0.15 x 0.62 of the mound mesh) beside the pit
        var pile = ring.transform.Find("pile"); float pileR = 0f; Vector3 pileC = Vector3.zero;
        if (pile != null) { var pm = pile.GetComponent<MeshFilter>(); if (pm != null && pm.sharedMesh != null) { pileR = Mathf.Max(pm.sharedMesh.bounds.extents.x, pm.sharedMesh.bounds.extents.z) * 0.62f; pileC = pile.position; } }
        foreach (Transform t in mush)
        {
            var mf = t.GetComponent<MeshFilter>(); var mr = t.GetComponent<MeshRenderer>();
            if (mf == null || mr == null || mf.sharedMesh == null) continue;
            if (mr.sharedMaterial != null && mr.sharedMaterial.IsKeywordEnabled("_EMISSION")) glow++;
            ghosts.Add(Pickup(t.gameObject, mf.sharedMesh, false, null, null, n));
            if (pileR > 0f && new Vector2(t.position.x - pileC.x, t.position.z - pileC.z).magnitude < pileR + 0.04f) under.Add(t.name);
            n++;
        }
        var ds = ring.GetComponent<DigSite>();
        string zone = ds != null ? $"dig zone r {ds.radius:F2} m (the shovel's rays and the zone test ignore the Pickup layer)" : "no DigSite on the ring";
        log.Add($"1 fairy ring: {n} mushrooms are pickups (transforms kept, {glow} with the glowing material), {zone}; pit mouth r <= 0.34 m, nearest mushroom " +
                $"{(n > 0 ? mush.Cast<Transform>().Min(t => new Vector2(t.position.x - ring.transform.position.x, t.position.z - ring.transform.position.z).magnitude) : 0f):F2} m from the middle" +
                (under.Count > 0 ? $"; NOTE {under.Count} stand where the full spoil pile grows: {string.Join(", ", under)}" : "; none under the spoil pile"));
    }

    // ================================================================================================================ 2 the pool
    static CookFood[] Pool(CookKitchen kitchen, List<HeldGhost> ghosts)
    {
        UdonSharpEditorUtility.CopyUdonToProxy(kitchen);
        var foods = (kitchen.foods ?? new CookFood[0]).ToList();
        foreach (var f in foods) if (f != null) UdonSharpEditorUtility.CopyUdonToProxy(f);
        var src = foods.FirstOrDefault(f => f != null && f.name == "Mushroom 1")
               ?? foods.FirstOrDefault(f => f != null && f.kind == "mushroom" && !f.name.Contains(" piece ") && !f.transform.IsChildOf(SceneRoot("ForestMushrooms")));
        if (src == null) { log.Add("2 WARNING no table mushroom (CookFood kind mushroom) to copy: no pool, forest mushrooms are plain pickups"); return new CookFood[0]; }
        var srcPieces = (src.split ?? new CookFood[0]).Where(p => p != null).ToList();
        foreach (var p in srcPieces) UdonSharpEditorUtility.CopyUdonToProxy(p);
        var root = SceneRoot("ForestMushrooms");
        var poolT = Child(root, "KitchenPool");
        var top = GameObject.Find("PicnicTableTop");
        var at = top != null ? top.transform.position : kitchen.transform.position;
        poolT.position = at;
        var wholes = new List<CookFood>(); var all = new List<CookFood>();
        for (int i = 0; i < PoolSize; i++)
        {
            string nm = $"Forest mushroom {i + 1:00}";
            var whole = CloneFood(src, poolT, nm, at, ghosts);
            var pcs = new List<CookFood>();
            for (int k = 0; k < srcPieces.Count; k++) pcs.Add(CloneFood(srcPieces[k], poolT, nm + " piece " + (k + 1), at, ghosts));
            whole.split = pcs.ToArray(); whole.spawnForm = 0;
            whole.form = 0; whole.cook = 0f; whole.chops = 0; whole.vesselIdx = -1; whole.baseIdx = -1; whole.localPos = Vector3.zero; whole.alive = false;
            Hide(whole); UdonSharpEditorUtility.CopyProxyToUdon(whole); EditorUtility.SetDirty(whole);
            foreach (var p in pcs)
            {
                p.split = new CookFood[0]; p.cook = 0f; p.chops = 0; p.vesselIdx = -1; p.baseIdx = -1; p.localPos = Vector3.zero; p.alive = false;
                Hide(p); UdonSharpEditorUtility.CopyProxyToUdon(p); EditorUtility.SetDirty(p);
            }
            wholes.Add(whole); all.Add(whole); all.AddRange(pcs);
        }
        int before = foods.Count, added = 0;
        foreach (var f in all) if (!foods.Contains(f)) { foods.Add(f); added++; }
        kitchen.foods = foods.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(kitchen); EditorUtility.SetDirty(kitchen);
        log.Add($"2 kitchen pool: {wholes.Count} dormant mushrooms copied from {src.name} (+{srcPieces.Count} pieces each, {all.Count} CookFoods) under ForestMushrooms/KitchenPool; kitchen foods {before} -> {kitchen.foods.Length} ({added} added at the end)");
        return wholes.ToArray();
    }

    // a copy of a table food: its root components and form children, a CookFood with every public field copied (forms
    // pointed at the copy's own children); built without instantiating any Udon object
    static CookFood CloneFood(CookFood src, Transform parent, string name, Vector3 at, List<HeldGhost> ghosts)
    {
        var t = parent.Find(name);
        var g = t != null ? t.gameObject : new GameObject(name);
        if (t == null) g.transform.SetParent(parent, false);
        g.layer = src.gameObject.layer;
        g.transform.SetPositionAndRotation(at, src.transform.rotation); g.transform.localScale = src.transform.localScale;
        GameObjectUtility.SetStaticEditorFlags(g, 0);
        // the forms: fresh copies of the source's children (plain meshes)
        for (int i = g.transform.childCount - 1; i >= 0; i--) Object.DestroyImmediate(g.transform.GetChild(i).gameObject);
        foreach (Transform c in src.transform)
        {
            var cc = Object.Instantiate(c.gameObject, g.transform); cc.name = c.name;
            cc.transform.localPosition = c.localPosition; cc.transform.localRotation = c.localRotation; cc.transform.localScale = c.localScale;
            foreach (var mb in cc.GetComponentsInChildren<MonoBehaviour>(true)) log.Add($"2 WARNING {src.name}/{c.name} carries {mb.GetType().Name}: copied as is");
        }
        // root components
        foreach (var type in new[] { typeof(BoxCollider), typeof(Rigidbody), typeof(VRCPickup) })
        {
            var sc = src.GetComponent(type); if (sc == null) continue;
            var dc = g.GetComponent(type); if (dc == null) dc = g.AddComponent(type);
            EditorUtility.CopySerialized(sc, dc);
        }
        var cf = g.GetComponent<CookFood>();
        if (cf == null) cf = g.AddUdonSharpComponent<CookFood>(); else UdonSharpEditorUtility.CopyUdonToProxy(cf);
        foreach (var fi in typeof(CookFood).GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            var v = fi.GetValue(src);
            if (v is System.Array a) v = a.Clone();
            fi.SetValue(cf, v);
        }
        cf.forms = (src.forms ?? new GameObject[0]).Select(f => f == null ? null : g.transform.Find(AnimationUtility.CalculateTransformPath(f.transform, src.transform))?.gameObject).ToArray();
        if (cf.forms.Any(f => f == null)) log.Add($"2 WARNING {name}: a form of {src.name} is not one of its children");
        cf.split = new CookFood[0];
        UdonSharpEditorUtility.GetBackingUdonBehaviour(cf).SyncMethod = UdonSharpEditorUtility.GetBackingUdonBehaviour(src).SyncMethod;
        var hg = g.GetComponent<HeldGhost>();
        if (hg == null) hg = g.AddUdonSharpComponent<HeldGhost>(); else UdonSharpEditorUtility.CopyUdonToProxy(hg);
        hg.solid = g.GetComponents<Collider>(); GroundSettings(hg);
        UdonSharpEditorUtility.CopyProxyToUdon(hg); EditorUtility.SetDirty(hg);
        ghosts.Add(hg);
        return cf;   // the caller sets its state and calls CopyProxyToUdon
    }

    // dormant: as CookFood.ShowAlive leaves a food that is not alive
    static void Hide(CookFood f)
    {
        if (f.forms != null) foreach (var fo in f.forms) if (fo != null) fo.SetActive(false);
        var b = f.GetComponent<BoxCollider>(); if (b != null) b.enabled = false;
        var pk = f.GetComponent<VRCPickup>(); if (pk != null) pk.pickupable = false;
        var rb = f.GetComponent<Rigidbody>(); if (rb != null) rb.isKinematic = true;
    }

    // ================================================================================================================ 3 forest
    enum Kind { Tree, Log, Stump }
    class Anchor { public Kind kind; public Vector2 c, axis; public float r, len; }

    static void Forest(CookKitchen kitchen, CookFood[] pool, List<HeldGhost> ghosts)
    {
        var mesh = AssetDatabase.LoadAllAssetsAtPath(MushFbx).OfType<Mesh>().FirstOrDefault(m => m.name == "lore_mushroom");
        if (mesh == null) { log.Add("3 WARNING no lore_mushroom mesh in " + MushFbx + ": no forest mushrooms"); return; }
        var matLight = ForestMat("forest_mushroom", new Color(0.96f, 0.92f, 0.86f));
        var matDark = ForestMat("forest_mushroom_brown", new Color(0.74f, 0.61f, 0.49f));
        if (matLight == null || matDark == null) { log.Add("3 WARNING no lore_mushroom material to copy: no forest mushrooms"); return; }
        var forest = FindPath("Forest");
        if (forest == null) { log.Add("3 WARNING no Forest: no forest mushrooms"); return; }
        var root = SceneRoot("ForestMushrooms");
        var box = Fresh(root, "Wild");   // not "Forest": GameObject.Find("Forest") must keep finding the trees
        Physics.SyncTransforms();
        CampsiteBigTree.Reset();
        CampsiteGround.Ecology.Build(forest.transform, G);

        // ---- the anchors: tree trunks, fallen logs, stumps ----
        var trees = new List<Anchor>(); var logs = new List<Anchor>(); var stumps = new List<Anchor>();
        foreach (var cap in forest.GetComponentsInChildren<CapsuleCollider>(true))
        {
            if (cap.name != "trunk_collider" || (cap.transform.parent != null && cap.transform.parent.name == "BigTree")) continue;
            var w = cap.transform.TransformPoint(cap.center);
            trees.Add(new Anchor { kind = Kind.Tree, c = new Vector2(w.x, w.z), r = cap.radius * Mathf.Max(cap.transform.lossyScale.x, cap.transform.lossyScale.z) });
        }
        var floor = GameObject.Find("ForestFloor");
        if (floor != null)
            foreach (var t in floor.GetComponentsInChildren<Transform>(true))
            {
                bool isLog = t.name.StartsWith("dead_tree_trunk"), isStump = t.name.StartsWith("tree_stump");
                if ((!isLog && !isStump) || t.name.Contains("LOD")) continue;
                var mc = t.GetComponentsInChildren<MeshCollider>(true).FirstOrDefault(m => m.sharedMesh != null);
                if (mc == null) continue;
                var b = mc.sharedMesh.bounds; var ls = mc.transform.lossyScale;
                var ext = Vector3.Scale(b.extents, new Vector3(Mathf.Abs(ls.x), Mathf.Abs(ls.y), Mathf.Abs(ls.z)));
                var w = mc.transform.TransformPoint(b.center);
                if (isStump) { stumps.Add(new Anchor { kind = Kind.Stump, c = new Vector2(w.x, w.z), r = Mathf.Max(ext.x, ext.z) }); continue; }
                // the log's long axis: its longest local extent
                Vector3 ax = ext.x >= ext.y && ext.x >= ext.z ? Vector3.right : (ext.y >= ext.z ? Vector3.up : Vector3.forward);
                float len = Vector3.Dot(ext, ax) * 2f;
                var others = new[] { ext.x, ext.y, ext.z }.OrderByDescending(e => e).ToArray();
                var wa = mc.transform.TransformDirection(ax); var a2 = new Vector2(wa.x, wa.z);
                if (a2.sqrMagnitude < 0.25f) continue;   // standing up: not a fallen log
                logs.Add(new Anchor { kind = Kind.Log, c = new Vector2(w.x, w.z), axis = a2.normalized, len = len, r = others[1] });
            }
        var rng = new System.Random(Seed); float R() => (float)rng.NextDouble();
        void Shuffle(List<Anchor> l) { l.Sort((p, q) => p.c.x != q.c.x ? p.c.x.CompareTo(q.c.x) : p.c.y.CompareTo(q.c.y)); for (int i = l.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); var tmp = l[i]; l[i] = l[j]; l[j] = tmp; } }
        Shuffle(trees); Shuffle(logs); Shuffle(stumps);

        // ---- places nothing grows: kits, camp, buildings, lore ----
        var near8 = new List<Vector2>(); var near1 = new List<Vector2>();
        foreach (var n in new[] { "TentKit", "CampfireKit", "CookingKit", "BagsKit", "Placeholders", "LightsKit", "TableFood" })
        { var g = GameObject.Find(n); if (g != null) foreach (var c in g.GetComponentsInChildren<Renderer>(true)) near8.Add(new Vector2(c.bounds.center.x, c.bounds.center.z)); }
        foreach (var n in new[] { "Woodcutting", "LitterKit" })
        { var g = GameObject.Find(n); if (g != null) foreach (var c in g.GetComponentsInChildren<Transform>(true)) near1.Add(new Vector2(c.position.x, c.position.z)); }
        var lore = new List<(Vector2 p, float r)>();
        var ring = FindPath("LoreKit/FairyRing"); if (ring != null) lore.Add((new Vector2(ring.transform.position.x, ring.transform.position.z), 5f));
        foreach (var n in new[] { "LoreKit/DigSites", "LoreKit/GroundBuckets", "LoreKit/TreeBuckets", "LoreKit/CabinBuckets", "LoreKit/Shovel" })
        { var g = FindPath(n); if (g != null) foreach (Transform c in g.transform) lore.Add((new Vector2(c.position.x, c.position.z), 2.5f)); }
        var buildings = new List<Bounds>();
        var bk = GameObject.Find("BuildingsKit");
        if (bk != null) foreach (Transform c in bk.transform)
        {
            var rs = c.GetComponentsInChildren<Renderer>(true); if (rs.Length == 0) continue;
            var bb = rs[0].bounds; foreach (var r in rs) bb.Encapsulate(r.bounds);
            bb.Expand(new Vector3(8f, 0f, 8f)); buildings.Add(bb);
        }
        bool Near(List<Vector2> l, Vector2 p, float d) { float d2 = d * d; foreach (var q in l) if ((q - p).sqrMagnitude < d2) return true; return false; }
        float tc = terr.terrainData.size.x;
        Vector3 tp = terr.transform.position;
        string Why(Vector2 p)
        {
            if (p.x < tp.x + 12f || p.y < tp.z + 12f || p.x > tp.x + tc - 12f || p.y > tp.z + terr.terrainData.size.z - 12f) return "edge";
            if (CampsiteLayout.TrailDist(p.x, p.y) < 2.2f) return "trail";
            if (CampsiteLayout.LakeE(p.x, p.y) < 1.12f || CampsiteLayout.River.Dist(p.x, p.y) < CampsiteLayout.RiverHalfWidth + 2.5f) return "water";
            if (CampsiteLayout.CampDist(p.x, p.y) < 32f || Near(near8, p, 8f)) return "camp";
            if (Near(near1, p, 1f)) return "kit";
            if (CampsiteBigTree.Inside(p.x, p.y, 2.5f)) return "bigtree";
            foreach (var (q, r) in lore) if ((q - p).magnitude < r) return "lore";
            foreach (var b in buildings) if (p.x > b.min.x && p.x < b.max.x && p.y > b.min.z && p.y < b.max.z) return "building";
            float slope = Mathf.Max(Mathf.Abs(G(p.x + 0.4f, p.y) - G(p.x - 0.4f, p.y)), Mathf.Abs(G(p.x, p.y + 0.4f) - G(p.x, p.y - 0.4f))) / 0.8f;
            if (slope > 0.55f) return "slope";
            return null;
        }
        // bare terrain straight under (nothing over it: roof, deck, rock, log), nothing standing right there
        bool OnBareGround(Vector3 p, float clear, out RaycastHit hit)
        {
            if (!Physics.Raycast(p + Vector3.up * 8f, Vector3.down, out hit, 10f, ~0, QueryTriggerInteraction.Ignore) || !(hit.collider is TerrainCollider)) return false;
            foreach (var c in Physics.OverlapSphere(hit.point + Vector3.up * (clear + 0.02f), clear, ~0, QueryTriggerInteraction.Ignore)) if (!(c is TerrainCollider)) return false;
            return true;
        }

        // ---- the clusters ----
        var placed = new List<(Vector3 c, float r)>(); var reject = new Dictionary<string, int>();
        void Rej(string w) { reject[w] = reject.TryGetValue(w, out var k) ? k + 1 : 1; }
        int ti = 0, li = 0, si = 0, total = 0, byTree = 0, byLog = 0, byStump = 0, forage = 0;
        var sizes = new List<float>();
        for (int tries = 0; tries < 6000 && placed.Count < Clusters; tries++)
        {
            float pick = R();
            Anchor a = pick < 0.55f ? (ti < trees.Count ? trees[ti++] : null) : pick < 0.85f ? (li < logs.Count ? logs[li++] : null) : (si < stumps.Count ? stumps[si++] : null);
            if (a == null) { if (ti >= trees.Count && li >= logs.Count && si >= stumps.Count) break; continue; }
            Vector2 c;
            if (a.kind == Kind.Log)
            {
                var perp = new Vector2(-a.axis.y, a.axis.x) * (R() < 0.5f ? 1f : -1f);
                c = a.c + a.axis * ((R() - 0.5f) * 0.75f * a.len) + perp * (a.r + 0.14f + R() * 0.3f);
            }
            else
            {
                // trees: mostly on the north (shade) side; stumps: anywhere round
                float ang = a.kind == Kind.Tree ? Mathf.PI * 0.5f + (R() * 2f - 1f) * Mathf.PI * 0.7f : R() * Mathf.PI * 2f;
                c = a.c + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * (a.r + (a.kind == Kind.Tree ? 0.2f + R() * 0.7f : 0.12f + R() * 0.35f));
            }
            var why = Why(c); if (why != null) { Rej(why); continue; }
            if (placed.Any(q => new Vector2(q.c.x - c.x, q.c.z - c.y).magnitude < 9f)) { Rej("spacing"); continue; }
            // damp shade, near enough to a trail to be found
            float td = CampsiteLayout.TrailDist(c.x, c.y);
            float want = (0.35f + 0.65f * CampsiteGround.Ecology.Shade(c.x, c.y) + 0.5f * CampsiteGround.Ecology.Moisture(c.x, c.y)) * (td <= 25f ? 1f : td <= 60f ? 0.55f : 0.25f);
            if (R() > want * 0.75f) { Rej("chance"); continue; }
            var c3 = new Vector3(c.x, G(c.x, c.y), c.y);
            if (!OnBareGround(c3, 0.12f, out _)) { Rej("covered"); continue; }

            int idx = placed.Count;
            float rn = R(); int count = rn < 0.22f ? 1 : rn < 0.50f ? 2 : rn < 0.75f ? 3 : rn < 0.90f ? 4 : 5;
            var cl = new GameObject($"cluster_{idx:00}").transform; cl.SetParent(box, false); cl.position = c3;
            var mat = R() < 0.35f ? matDark : matLight;
            var pts = new List<(Vector3 p, float s)>(); float spread = 0f;
            for (int k = 0, guard = 0; k < count && guard < 30; guard++)
            {
                float s = k == 0 ? 0.72f + R() * 0.38f : 0.42f + R() * 0.4f;
                float ang = R() * Mathf.PI * 2f, dist = k == 0 ? R() * 0.04f : 0.06f + R() * 0.24f;
                var p = c3 + new Vector3(Mathf.Cos(ang), 0, Mathf.Sin(ang)) * dist;
                if (!OnBareGround(p, 0.03f, out var hit)) continue;
                if (pts.Any(q => new Vector2(q.p.x - hit.point.x, q.p.z - hit.point.z).magnitude < (q.s + s) * 0.05f)) continue;
                float h = s * (0.85f + R() * 0.4f);
                var g = new GameObject($"shroom_{idx:00}_{k}"); g.transform.SetParent(cl, false);
                g.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = g.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat;
                // the mesh is cap-down: flipped about x, turned, leaned half-way to the ground's slope and a little more
                var up = Vector3.Slerp(Vector3.up, hit.normal, 0.5f);
                var rot = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler((R() - 0.5f) * 16f, R() * 360f, (R() - 0.5f) * 10f) * Quaternion.Euler(180f, 0f, 0f);
                g.transform.rotation = rot; g.transform.localScale = new Vector3(s, h, s);
                // its base 0.6-1.4 cm into the ground
                float low = float.MaxValue; foreach (var v in mesh.vertices) low = Mathf.Min(low, (rot * Vector3.Scale(v, g.transform.localScale)).y);
                g.transform.position = new Vector3(hit.point.x, hit.point.y - low - (0.006f + R() * 0.008f), hit.point.z);
                ghosts.Add(Pickup(g, mesh, true, kitchen, pool, idx * 5 + k));
                if (g.GetComponent<ForageShroom>().forage) forage++;
                pts.Add((hit.point, s)); sizes.Add(s); spread = Mathf.Max(spread, new Vector2(hit.point.x - c3.x, hit.point.z - c3.z).magnitude);
                k++;
            }
            if (pts.Count == 0) { Object.DestroyImmediate(cl.gameObject); Rej("no room"); continue; }
            placed.Add((c3, spread + 0.4f)); total += pts.Count;
            if (a.kind == Kind.Tree) byTree++; else if (a.kind == Kind.Log) byLog++; else byStump++;
        }
        var (det, objs) = ClearPlants(placed);
        float mw = mesh.bounds.size.x;
        log.Add($"3 forest: {placed.Count} clusters, {total} mushrooms ({forage} forageable into the kitchen pool) by {byTree} trees, {byLog} fallen logs, {byStump} stumps " +
                $"(anchors {trees.Count} trees, {logs.Count} logs, {stumps.Count} stumps); caps {mw * (sizes.Count > 0 ? sizes.Min() : 0) * 100f:F0}-{mw * (sizes.Count > 0 ? sizes.Max() : 0) * 100f:F0} cm wide; " +
                $"rejected spots: {string.Join(", ", reject.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + " " + kv.Value))}; cleared {det} grass/fern detail plants and {objs} ground-cover clumps round them");
    }

    static Material ForestMat(string name, Color tint)
    {
        var src = AssetDatabase.LoadAssetAtPath<Material>(Gen + "lore_mushroom.mat");
        if (src == null) return null;
        string path = Gen + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(src); AssetDatabase.CreateAsset(m, path); }
        else { m.shader = src.shader; m.CopyPropertiesFromMaterial(src); }
        m.color = tint;
        // no glow: that is the fairy ring's
        m.DisableKeyword("_EMISSION"); m.SetColor("_EmissionColor", Color.black); m.SetTexture("_EmissionMap", null);
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    // terrain grass and ferns within each cluster's radius, and ground-cover clumps (no colliders: plants) whose middle is
    // within it plus 0.3 m
    static (int, int) ClearPlants(List<(Vector3 c, float r)> spots)
    {
        int det = 0, objs = 0; var td = terr.terrainData; var tpos = terr.transform.position; int res = td.detailResolution;
        float sx = td.size.x / res, sz = td.size.z / res;
        Undo.RegisterCompleteObjectUndo(td, "R9Shrooms clear");
        foreach (var (c, rd) in spots)
        {
            int x0 = Mathf.Clamp(Mathf.FloorToInt((c.x - rd - tpos.x) / sx), 0, res - 1), x1 = Mathf.Clamp(Mathf.CeilToInt((c.x + rd - tpos.x) / sx), 0, res - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((c.z - rd - tpos.z) / sz), 0, res - 1), z1 = Mathf.Clamp(Mathf.CeilToInt((c.z + rd - tpos.z) / sz), 0, res - 1);
            for (int L = 0; L < td.detailPrototypes.Length; L++)
            {
                var map = td.GetDetailLayer(x0, z0, x1 - x0 + 1, z1 - z0 + 1, L); bool ch = false;
                for (int j = 0; j <= z1 - z0; j++) for (int i = 0; i <= x1 - x0; i++)
                {
                    float wx = tpos.x + (x0 + i + 0.5f) * sx, wz = tpos.z + (z0 + j + 0.5f) * sz;
                    if (new Vector2(wx - c.x, wz - c.z).magnitude < rd && map[j, i] != 0) { det += map[j, i]; map[j, i] = 0; ch = true; }
                }
                if (ch) td.SetDetailLayer(x0, z0, L, map);
            }
            foreach (var rootName in new[] { "GroundCoverTall", "ForestFloor" })
            {
                var gg = GameObject.Find(rootName); if (gg == null) continue;
                var kill = new List<GameObject>();
                foreach (Transform t in gg.transform)
                {
                    if (t.name.StartsWith("FloorCells") || t.GetComponentInChildren<Collider>(true) != null || t.GetComponent<LODGroup>() == null) continue;
                    string ln = t.name.ToLowerInvariant();
                    if (ln.Contains("table") || ln.Contains("lantern") || ln.Contains("pit") || ln.Contains("sign") || ln.Contains("bench") || ln.Contains("chair")) continue;
                    var q = t.position; if (new Vector2(q.x - c.x, q.z - c.z).magnitude < rd + 0.3f) kill.Add(t.gameObject);
                }
                foreach (var k in kill) Object.DestroyImmediate(k); objs += kill.Count;
            }
        }
        EditorUtility.SetDirty(td);
        return (det, objs);
    }
}
