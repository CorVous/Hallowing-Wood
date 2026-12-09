using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// r33 #17 (Cor 12-04 VOD 8:42: "we need a fork ... and a regular spoon to be able to eat the food with"). Edits the open
// scene in place; idempotent; does not save.
//  Fork   Supply/CampKit/Forks: a VRCObjectPool with one "Fork" (The Base Mesh fork, CC0, steel like the knife): a
//         physics pickup synced by VRCObjectSync, on the ground watch (HeldGhost), as the mugs are. R9PoolCounts makes it 20.
//  Spoon  Supply/CampKit/EatSpoons: one "Spoon" (The Base Mesh spoon, CC0, the same steel): a copy of the rice spoon's
//         rig (CookSpoon, its own continuous sync, HeldGhost) with `eat` on: it takes a bite out of a dish's rice ball or
//         the cooker, and the bite is eaten when the spoon comes to your mouth (desktop: Use). R9PoolCounts makes it 20.
//         Its clump of rice is fitted to the spoon's bowl (R9RiceShapes.FitClump).
//  Both come out on the shack floor beside the knife and plate (KitSpots/spot_Forks, spot_EatSpoons), parked at y -50 in
//  their pools like every other pooled item (switched off until taken: no sync, no Update).
//  Board  two rows, copies of the Knife row (so they keep the board's theme): "Fork" and "Spoon" right after the chicken
//         tray in Cooking; the rows under them move down one line. ShackSpawner gets the two pools, spots, spreads and
//         counts. R9OneBoard's and R9TentPicker's lists know the two rows, so a later rebuild keeps them in Cooking.
// The models' axes are worked out from their meshes (long axis, head end, which way the bowl / the tines curve), so the
// FBX import's axis conversion does not matter (the FBX axis gotcha). Run order: see mech/r33food/NOTES.md.
public static class R9Utensils
{
    const string ForkFbx = "Assets/Cooking/Models/utensils/fork.fbx";
    const string SpoonFbx = "Assets/Cooking/Models/utensils/spoon.fbx";
    const string SteelMat = "Assets/Cooking/Materials/KnifeBlade.mat";
    const int PickupLayer = 13;
    const float ForkLen = 0.185f, SpoonLen = 0.175f;
    static List<string> log;

    [MenuItem("Campsite/Patches/R9Utensils (fork and eating spoon on the shack board)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        var supply = GameObject.Find("BuildingsKit/Woodshed/Supply")?.transform;
        var spawner = supply != null ? supply.Find("Spawner")?.GetComponent<ShackSpawner>() : null;
        var kit = supply != null ? supply.Find("CampKit") : null;
        if (spawner == null || kit == null) return "[R9Utensils] no Supply/Spawner or Supply/CampKit: nothing done";
        UdonSharpEditorUtility.CopyUdonToProxy(spawner);
        var pools = spawner.pools.ToList();
        int knifeI = pools.FindIndex(p => p != null && p.name == "Knife");
        int spoonI = pools.FindIndex(p => p != null && p.name == "RiceSpoon");
        if (knifeI < 0 || spoonI < 0) return "[R9Utensils] no Knife or RiceSpoon pool: nothing done";
        var knife = pools[knifeI].Pool.FirstOrDefault(g => g != null && !g.name.Contains("("));
        var riceSpoon = pools[spoonI].Pool.FirstOrDefault(g => g != null && !g.name.Contains("(") && g.GetComponent<CookSpoon>() != null);
        var steel = AssetDatabase.LoadAssetAtPath<Material>(SteelMat);
        var forkM = AssetDatabase.LoadAssetAtPath<GameObject>(ForkFbx); var spoonM = AssetDatabase.LoadAssetAtPath<GameObject>(SpoonFbx);
        if (knife == null || riceSpoon == null || steel == null || forkM == null || spoonM == null)
            return $"[R9Utensils] missing: knife {knife != null}, rice spoon {riceSpoon != null}, {SteelMat} {steel != null}, {ForkFbx} {forkM != null}, {SpoonFbx} {spoonM != null}: nothing done";

        var forkPool = Pool(kit, "Forks", () => MakeFork(knife, forkM, steel));
        var spoonPool = Pool(kit, "EatSpoons", () => MakeSpoon(riceSpoon, spoonM, steel));
        if (forkPool == null || spoonPool == null) { EditorSceneManager.MarkSceneDirty(supply.gameObject.scene); return "[R9Utensils] " + string.Join("\n  ", log); }
        Ghosts(new[] { forkPool, spoonPool });

        // spots on the shack floor, between the knife's, the plate's and the skillet's
        var knifeSpot = spawner.spots[knifeI];
        Transform Spot(string name, string between1, string between2, Vector3 fallback)
        {
            var s = knifeSpot.parent.Find(name);
            if (s != null) return s;
            s = new GameObject(name).transform; s.SetParent(knifeSpot.parent, false);
            var a = knifeSpot.parent.Find(between1); var b = knifeSpot.parent.Find(between2);
            var p = a != null && b != null ? (a.position + b.position) * 0.5f : knifeSpot.position + knifeSpot.rotation * fallback;
            p.y = knifeSpot.position.y;
            s.SetPositionAndRotation(p, knifeSpot.rotation);
            log.Add($"{name} at {p:F2}");
            return s;
        }
        var fSpot = Spot("spot_Forks", "spot_Knife", "spot_Plate", new Vector3(0, 0, 0.3f));
        var sSpot = Spot("spot_EatSpoons", "spot_Plate", "spot_Skillet", new Vector3(0, 0, 0.6f));

        // the spawner's lists
        int fi = Add(spawner, forkPool, fSpot, knifeI), si = Add(spawner, spoonPool, sSpot, knifeI);
        UdonSharpEditorUtility.CopyProxyToUdon(spawner); EditorUtility.SetDirty(spawner);

        // the board
        Rows(supply, spawner, fi, si);
        UdonSharpEditorUtility.CopyProxyToUdon(spawner); EditorUtility.SetDirty(spawner);
        EditorSceneManager.MarkSceneDirty(supply.gameObject.scene);
        return "[R9Utensils] " + string.Join("\n  ", log);
    }

    // ================================================================================================================ pools
    static VRCObjectPool Pool(Transform kit, string name, System.Func<GameObject> make)
    {
        var pt = kit.Find(name);
        if (pt == null) { pt = new GameObject(name).transform; pt.SetParent(kit, false); }
        var pool = pt.GetComponent<VRCObjectPool>();
        if (pool == null) pool = pt.gameObject.AddComponent<VRCObjectPool>();
        var have = (pool.Pool ?? new GameObject[0]).Where(g => g != null).ToList();
        if (have.Count > 0) { log.Add($"pool {name}: {have.Count} already"); return pool; }
        var g0 = make();
        if (g0 == null) { log.Add($"WARNING pool {name}: item not made"); return null; }
        g0.transform.SetParent(pt, true);
        var at = new Vector3(pt.position.x + 40f, -50f, pt.position.z + (name == "Forks" ? 0.6f : 1.2f));
        g0.transform.position = at;
        var rb = g0.GetComponent<Rigidbody>(); if (rb != null) rb.position = at;
        pool.Pool = new[] { g0 }; EditorUtility.SetDirty(pool);
        log.Add($"pool {name}: made with {g0.name} (R9PoolCounts makes it 20)");
        return pool;
    }

    static int Add(ShackSpawner sp, VRCObjectPool pool, Transform spot, int like)
    {
        int i = System.Array.IndexOf(sp.pools, pool);
        if (i >= 0) return i;
        var P = sp.pools.ToList(); var S = sp.spots.ToList(); var D = (sp.spread ?? new Vector3[0]).ToList(); var C = (sp.counts ?? new Text[0]).ToList();
        while (D.Count < P.Count) D.Add(Vector3.zero); while (C.Count < P.Count) C.Add(null);
        P.Add(pool); S.Add(spot); D.Add(like < D.Count ? D[like] : new Vector3(0.09f, 0, 0)); C.Add(null);
        sp.pools = P.ToArray(); sp.spots = S.ToArray(); sp.spread = D.ToArray(); sp.counts = C.ToArray();
        log.Add($"spawner: pool {pool.name} is row {P.Count - 1}");
        return P.Count - 1;
    }

    // ================================================================================================================ items
    // the model under a new transform at the origin, turned so its long axis is +X with the head (tines / bowl) at +X
    // and the side the head curves toward (a spoon's bowl opening, a fork's tines) up, `len` m long, lowest point at y 0
    static GameObject Model(GameObject src, Material mat, float len, bool spoon, out Vector3 headC, out float bowlFloor)
    {
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(src);
        if (inst == null) inst = Object.Instantiate(src);
        if (PrefabUtility.IsPartOfPrefabInstance(inst)) PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        var V = Verts(inst.transform, null);
        var b = new Bounds(V[0], Vector3.zero); foreach (var p in V) b.Encapsulate(p);
        int la = b.size.x >= b.size.y && b.size.x >= b.size.z ? 0 : (b.size.y >= b.size.z ? 1 : 2);
        float lo = b.min[la], hi = b.max[la], L = hi - lo;
        // the head: the end that is wider
        float WidthNear(float from, float to) { float w = 0f; foreach (var p in V) { float s = p[la]; if (s >= from && s <= to) for (int k = 0; k < 3; k++) if (k != la) w = Mathf.Max(w, Mathf.Abs(p[k] - b.center[k])); } return w; }
        float sign = WidthNear(hi - 0.3f * L, hi) >= WidthNear(lo, lo + 0.3f * L) ? 1f : -1f;
        var hdir = Ax(la) * sign;
        float headLo = sign > 0 ? hi - 0.32f * L : lo, headHi = sign > 0 ? hi : lo + 0.32f * L;
        var head = V.Where(p => p[la] >= headLo && p[la] <= headHi).ToList();
        var hb = new Bounds(head[0], Vector3.zero); foreach (var p in head) hb.Encapsulate(p);
        int o1 = (la + 1) % 3, o2 = (la + 2) % 3;
        int da = hb.size[o1] <= hb.size[o2] ? o1 : o2, wa = da == o1 ? o2 : o1;   // depth (thin) and width axes of the head
        float up;
        if (spoon)
        {
            // the bowl's rim is higher than its middle on the side it opens to
            float wHalf = hb.extents[wa];
            var edge = head.Where(p => Mathf.Abs(p[wa] - hb.center[wa]) > 0.75f * wHalf).Select(p => p[da]).DefaultIfEmpty(hb.center[da]).Average();
            var mid = head.Where(p => Mathf.Abs(p[wa] - hb.center[wa]) < 0.25f * wHalf && Mathf.Abs(p[la] - hb.center[la]) < 0.25f * hb.extents[la]).Select(p => p[da]).DefaultIfEmpty(hb.center[da]).Average();
            up = edge >= mid ? 1f : -1f;
        }
        else
        {
            // the tines' tips bend toward the side the fork lies with up
            float tipA = sign > 0 ? hi - 0.08f * L : lo, tipB = sign > 0 ? hi : lo + 0.08f * L;
            float neckA = sign > 0 ? hi - 0.45f * L : lo + 0.3f * L, neckB = sign > 0 ? hi - 0.3f * L : lo + 0.45f * L;
            var tip = V.Where(p => p[la] >= tipA && p[la] <= tipB).Select(p => p[da]).DefaultIfEmpty(0f).Average();
            var neck = V.Where(p => p[la] >= neckA && p[la] <= neckB).Select(p => p[da]).DefaultIfEmpty(0f).Average();
            up = tip >= neck ? 1f : -1f;
        }
        var udir = Ax(da) * up;
        var R = Quaternion.Inverse(Quaternion.LookRotation(Vector3.Cross(hdir, udir), udir));   // hdir -> +X, udir -> +Y
        var root = new GameObject("model").transform;
        inst.transform.SetParent(root, false);
        inst.transform.localRotation = R;
        inst.transform.localScale = Vector3.one * (len / L);
        var V2 = Verts(root, null);
        var b2 = new Bounds(V2[0], Vector3.zero); foreach (var p in V2) b2.Encapsulate(p);
        inst.transform.localPosition = new Vector3(-b2.center.x, -b2.min.y, -b2.center.z);
        foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
        {
            r.sharedMaterials = Enumerable.Repeat(mat, r.sharedMaterials.Length).ToArray();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
        }
        foreach (var t in inst.GetComponentsInChildren<Transform>(true)) { t.gameObject.layer = 0; GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0); }
        // the bowl (spoon): its middle along X near the head end, and its floor
        var V3 = Verts(root, null);
        var b3 = new Bounds(V3[0], Vector3.zero); foreach (var p in V3) b3.Encapsulate(p);
        float x0 = b3.max.x - 0.35f * b3.size.x;
        var hv = V3.Where(p => p.x >= x0).ToList();
        float wmax = hv.Max(p => Mathf.Abs(p.z));
        var wide = hv.Where(p => Mathf.Abs(p.z) > 0.6f * wmax).ToList();
        float cx = wide.Count > 0 ? (wide.Min(p => p.x) + wide.Max(p => p.x)) * 0.5f : (x0 + b3.max.x) * 0.5f;
        var midV = hv.Where(p => Mathf.Abs(p.x - cx) < 0.01f && Mathf.Abs(p.z) < 0.3f * wmax).ToList();
        bowlFloor = midV.Count > 0 ? midV.Min(p => p.y) : 0f;
        headC = new Vector3(cx, bowlFloor + 0.004f, 0f);
        log.Add($"{src.name}: long axis {la} head {(sign > 0 ? "+" : "-")}, up axis {da} {(up > 0 ? "+" : "-")}, {L:F3} -> {len:F3} m; head middle x {cx:F3}");
        return root.gameObject;
    }

    static List<Vector3> Verts(Transform space, Transform skip)
    {
        var l = new List<Vector3>();
        foreach (var mf in space.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null || (skip != null && mf.transform.IsChildOf(skip))) continue;
            var m = space.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            foreach (var p in mf.sharedMesh.vertices) l.Add(m.MultiplyPoint3x4(p));
        }
        return l;
    }

    static Vector3 Ax(int i) => i == 0 ? Vector3.right : (i == 1 ? Vector3.up : Vector3.forward);

    static BoxCollider Box(GameObject g, Transform skip)
    {
        var V = Verts(g.transform, skip);
        var b = new Bounds(V[0], Vector3.zero); foreach (var p in V) b.Encapsulate(p);
        var bc = g.GetComponent<BoxCollider>();
        if (bc == null) bc = g.AddComponent<BoxCollider>();
        var size = b.size; size.y = Mathf.Max(size.y, 0.012f); size.z = Mathf.Max(size.z, 0.012f);   // thin steel: a box you can grab
        bc.center = new Vector3(b.center.x, size.y * 0.5f, b.center.z); bc.size = size; bc.isTrigger = false;
        return bc;
    }

    static GameObject MakeFork(GameObject knife, GameObject fbx, Material steel)
    {
        var g = new GameObject("Fork"); g.layer = PickupLayer;
        var m = Model(fbx, steel, ForkLen, false, out _, out _);
        m.transform.SetParent(g.transform, false);
        Box(g, null);
        var rb = g.AddComponent<Rigidbody>();
        rb.mass = 0.05f; rb.drag = 0.1f; rb.angularDrag = 0.6f; rb.isKinematic = false; rb.useGravity = true;
        rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        var pk = g.AddComponent<VRCPickup>();
        var kpk = knife.GetComponent<VRCPickup>();
        if (kpk != null) EditorUtility.CopySerialized(kpk, pk);
        pk.InteractionText = "Fork"; pk.UseText = ""; pk.pickupable = true; pk.ExactGrip = null; pk.ExactGun = null;
        g.AddComponent<VRCObjectSync>();
        return g;
    }

    static GameObject MakeSpoon(GameObject riceSpoon, GameObject fbx, Material steel)
    {
        UdonSharpEditorUtility.CopyUdonToProxy(riceSpoon.GetComponent<CookSpoon>());
        var g = Object.Instantiate(riceSpoon, riceSpoon.transform.parent, true);
        g.name = "Spoon";
        g.transform.rotation = Quaternion.identity;
        var cs = g.GetComponent<CookSpoon>();
        UdonSharpEditorUtility.CopyUdonToProxy(cs);
        // the rice spoon's model out, the steel spoon in; its Head (with the clump) moved to the new bowl
        var head = cs.head; var clump = cs.clump != null ? cs.clump.transform : null;
        foreach (Transform c in g.transform.Cast<Transform>().ToList())
            if (c != head && (head == null || !head.IsChildOf(c))) Object.DestroyImmediate(c.gameObject);
        var m = Model(fbx, steel, SpoonLen, true, out var hc, out _);
        m.transform.SetParent(g.transform, false);
        if (head == null) { head = new GameObject("Head").transform; head.SetParent(g.transform, false); cs.head = head; }
        head.localPosition = hc; head.localRotation = Quaternion.identity; head.localScale = Vector3.one;
        Box(g, clump);
        var pk = g.GetComponent<VRCPickup>();
        if (pk != null) { pk.InteractionText = "Spoon"; pk.UseText = "Bite / eat"; EditorUtility.SetDirty(pk); }
        cs.eat = true; cs.full = false;
        UdonSharpEditorUtility.CopyProxyToUdon(cs); EditorUtility.SetDirty(cs);
        if (clump != null) clump.gameObject.SetActive(false);
        var fit = R9RiceShapes.FitClump(cs);
        log.Add("Spoon clump: " + (fit ?? "WARNING not fitted"));
        var hg = g.GetComponent<HeldGhost>();
        if (hg != null) { UdonSharpEditorUtility.CopyUdonToProxy(hg); hg.solid = g.GetComponents<Collider>().Where(c => !c.isTrigger).ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(hg); EditorUtility.SetDirty(hg); }
        return g;
    }

    // HeldGhost on each item and on the ground watch's list (as R9OneBoard.Ghosts)
    static void Ghosts(IEnumerable<VRCObjectPool> pools)
    {
        var watch = GameObject.Find(CampsiteInteract.WatchName)?.GetComponent<HeldGhost>();
        if (watch == null) { log.Add("WARNING no PickupGroundWatch: no HeldGhost"); return; }
        UdonSharpEditorUtility.CopyUdonToProxy(watch);
        var all = (watch.all ?? new HeldGhost[0]).Where(x => x != null).ToList(); int before = all.Count;
        foreach (var p in pools)
            foreach (var g in p.Pool ?? new GameObject[0])
            {
                if (g == null) continue;
                var hg = g.GetComponent<HeldGhost>();
                if (hg == null) hg = g.AddUdonSharpComponent<HeldGhost>(); else UdonSharpEditorUtility.CopyUdonToProxy(hg);
                hg.solid = g.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger && !(c is MeshCollider mc && !mc.convex)).ToArray();
                hg.terrain = watch.terrain; hg.terrainMask = watch.terrainMask; hg.groundMask = watch.groundMask;
                UdonSharpEditorUtility.CopyProxyToUdon(hg); EditorUtility.SetDirty(hg);
                if (!all.Contains(hg)) all.Add(hg);
            }
        if (all.Count != before) { watch.all = all.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch); EditorUtility.SetDirty(watch); }
        log.Add($"HeldGhost: ground watch list {before} -> {all.Count}");
    }

    // ================================================================================================================ board
    static void Rows(Transform supply, ShackSpawner sp, int fi, int si)
    {
        var board = supply.Find("Board");
        var content = board != null ? board.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(t => t.name == "content") : null;
        if (content == null) { log.Add("WARNING no board list: rows not made"); return; }
        var knifeRow = content.Find("Item_Knife") as RectTransform;
        var anchor = (content.Find("Item_ChickenTray") ?? content.Find("Item_Plate")) as RectTransform;
        if (knifeRow == null || anchor == null) { log.Add("WARNING no Item_Knife / Item_ChickenTray row: rows not made"); return; }
        if (content.Find("Item_Forks") != null && content.Find("Item_EatSpoons") != null)
        {
            Bind((RectTransform)content.Find("Item_Forks"), sp, fi, "Fork"); Bind((RectTransform)content.Find("Item_EatSpoons"), sp, si, "Spoon");
            log.Add("board: rows there already (rebound)"); return;
        }
        const float step = 86f;
        float colX = content.Cast<Transform>().Select(t => ((RectTransform)t).anchoredPosition.x).Max();
        float y0 = anchor.anchoredPosition.y;
        bool rightFree = anchor.anchoredPosition.x < 1f && !content.Cast<Transform>().Any(t => t != anchor && t.name.StartsWith("Item_") && Mathf.Abs(((RectTransform)t).anchoredPosition.y - y0) < 1f && ((RectTransform)t).anchoredPosition.x > 1f);
        var fPos = rightFree ? new Vector2(colX, y0) : new Vector2(0f, y0 - step);
        var sPos = rightFree ? new Vector2(0f, y0 - step) : new Vector2(colX, y0 - step);
        // everything below the anchor's line moves down one line
        int moved = 0;
        foreach (RectTransform t in content.Cast<Transform>().ToList())
        {
            if (t.anchoredPosition.y < y0 - 1f) { t.anchoredPosition += new Vector2(0f, -step); EditorUtility.SetDirty(t); moved++; }
        }
        content.sizeDelta += new Vector2(0f, step); EditorUtility.SetDirty(content);
        var fr = Clone(knifeRow, "Item_Forks", fPos); var sr = Clone(knifeRow, "Item_EatSpoons", sPos);
        Bind(fr, sp, fi, "Fork"); Bind(sr, sp, si, "Spoon");
        var scroll = board.GetComponentInChildren<ScrollRect>(true);
        if (scroll != null && scroll.verticalScrollbar != null) { var view = (RectTransform)content.parent; scroll.verticalScrollbar.size = Mathf.Clamp01(view.rect.height / content.sizeDelta.y); EditorUtility.SetDirty(scroll.verticalScrollbar); }
        log.Add($"board: Fork row at {fPos}, Spoon row at {sPos}; {moved} rows and headings below moved down {step}; list {content.sizeDelta.y:F0} px");
    }

    static RectTransform Clone(RectTransform src, string name, Vector2 pos)
    {
        var g = Object.Instantiate(src.gameObject, src.parent, false);
        g.name = name;
        var rt = (RectTransform)g.transform; rt.anchoredPosition = pos;
        return rt;
    }

    // the row's label, its "n left", its ShackButton's pool and the button's click (to this row's own UdonBehaviour)
    static void Bind(RectTransform row, ShackSpawner sp, int index, string label)
    {
        foreach (var t in row.GetComponentsInChildren<Text>(true))
        {
            if (t.name == "label") t.text = label;
            if (t.name == "count") { t.text = ""; if (index < sp.counts.Length) sp.counts[index] = t; }
            EditorUtility.SetDirty(t);
        }
        var sb = row.GetComponent<ShackButton>();
        if (sb == null) { log.Add("WARNING " + row.name + ": no ShackButton"); return; }
        UdonSharpEditorUtility.CopyUdonToProxy(sb);
        sb.spawner = sp; sb.index = index;
        UdonSharpEditorUtility.CopyProxyToUdon(sb); EditorUtility.SetDirty(sb);
        var btn = row.GetComponent<Button>();
        var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(sb);
        if (btn != null && ub != null)
        {
            bool ok = btn.onClick.GetPersistentEventCount() == 1 && btn.onClick.GetPersistentTarget(0) == ub;
            if (!ok)
            {
                while (btn.onClick.GetPersistentEventCount() > 0) UnityEventTools.RemovePersistentListener(btn.onClick, 0);
                UnityEventTools.AddStringPersistentListener(btn.onClick, ub.SendCustomEvent, "_Click");
                log.Add(row.name + ": click rebound to its own UdonBehaviour");
            }
            EditorUtility.SetDirty(btn);
        }
    }
}
