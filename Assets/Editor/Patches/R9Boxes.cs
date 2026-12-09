using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Round 17 dig-box supplies (Cor 12-03: "pack the metal boxes with supplies too, paper towel rolls, fire starters, match
// boxes, sardine tins, baubles, maybe like 2 items each box", "make the baubles like old toys"). Applied IN PLACE to the
// open scene (Assets/Campsite/TestForestVRC.unity). Idempotent: a box that already holds an "R17 " object is left alone;
// the registrations (FireManager fuel, CookKitchen arrays, PickupGroundWatch) are re-checked every run and only add what
// is missing. It does not save the scene.
//   Boxes    every MetalBox/Contents that has a CassetteSlot (the 21 LoreKit/DigSites boxes and the pier's GreenLightBox).
//            Two different kinds per box, picked with a seed per box (its path), from: paper towels, fire starters,
//            matches, sardines, an old toy. They lie on the box floor beside the cassette (a 2 mm grid search in the
//            free floor, every existing child of Contents counted as taken, 4 mm clear of walls and each other, under
//            the lid); a kind that does not fit is swapped for the next one.
//   Copies   full working copies of the live camp objects (references inside a copied group re-pointed at the copies,
//            the rest, e.g. FireManager / CookKitchen, kept): the kitchen roll at 0.6 scale (a 14 cm camp roll lying
//            down; 3 stowed sheets), 2 fire starter pucks side by side (1 if 2 don't fit), the matchbox with 3 matches,
//            a sardine tin with its three hidden fish. Nothing depends on where the camp originals stand.
//   Toys     four CC0 models (Models/toys/toy_*.fbx, Tools~/make_r17_toys.py): carved wooden elephant (Poly Haven),
//            toy train (KayKit Holiday Bits), tin rocket and peg doll (The Base Mesh). Campsite/Prop Fade materials in
//            Lore/Generated. Pickup like the tapes: Rigidbody, BoxCollider, VRCPickup, VRCObjectSync, HeldGhost.
//   Still    every solid item is kinematic and held where it lies by DigLoot until first dropped (as the tapes); the
//            sardine tin keeps its own CookVessel rest logic.
//   Lists    starters and sheets appended to FireManager's fuel arrays; tins and fish to CookKitchen.vessels / foods;
//            every HeldGhost to PickupGroundWatch.all.
public static class R9Boxes
{
    const string Tag = "R17 ";
    // the box inside, in Contents space (R7Dig: BL 0.32, BW 0.18, BH 0.12, walls 8 mm, floor 20 mm; Contents sits on the floor)
    const float InX = 0.152f, InZ = 0.082f, MaxH = 0.092f, Gap = 0.004f, Step = 0.002f, Lift = 0.0015f;
    const float RollScale = 0.6f;
    const int SheetsPerRoll = 3, MatchesPerBox = 3, PickupLayer = 13;
    const float Proximity = 4f;
    const string FadeShader = "Campsite/Prop Fade", ToyDir = "Assets/Lore/Models/toys/", GenDir = "Assets/Lore/Generated/";
    static readonly string[] Kinds = { "towels", "starters", "matches", "sardines", "toy" };
    // model, hover text, longest side (m), expected height standing (m), mass, smoothness, metallic, has a normal map
    static readonly (string n, string label, float longest, float height, float mass, float gloss, float metal, bool nrm)[] Toys = {
        ("elephant", "Carved wooden elephant", 0.085f, 0.0749f, 0.08f, 0.38f, 0f, true),
        ("train", "Toy train", 0.10f, 0.0756f, 0.12f, 0.30f, 0f, false),
        ("rocket", "Tin rocket", 0.12f, 0.12f, 0.07f, 0.55f, 0.35f, false),
        ("peg", "Peg doll", 0.08f, 0.08f, 0.03f, 0.25f, 0f, false) };
    static readonly Quaternion[] Upright = { Quaternion.identity, Quaternion.Euler(0, 90, 0) };
    static readonly Quaternion[] Lying = { Quaternion.Euler(0, 0, 90), Quaternion.Euler(90, 0, 0), Quaternion.Euler(0, 90, 0) * Quaternion.Euler(0, 0, 90), Quaternion.Euler(0, 90, 0) * Quaternion.Euler(90, 0, 0) };

    static List<string> log;
    static FireTowelRoll srcRoll; static FireTinder srcStarter; static FireMatchbox srcBox; static SardineTin srcTin;
    static Mesh[] toyMesh; static Quaternion[] toyRot; static Material[] toyMat;

    class Item { public List<GameObject> solids = new List<GameObject>(), all = new List<GameObject>(); public Quaternion[] poses; public string what; }

    [MenuItem("Campsite/Patches/R9Boxes (dig box supplies, old toys)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        if (Shader.Find(FadeShader) == null) return "[R9Boxes] shader " + FadeShader + " missing: nothing done";
        var mgr = Object.FindObjectsOfType<FireManager>(true).FirstOrDefault();
        var kitchen = Object.FindObjectsOfType<CookKitchen>(true).OrderBy(k => k.transform.root.name == "CookingKit" ? 0 : 1).FirstOrDefault();
        var watch = GameObject.Find("PickupGroundWatch")?.GetComponent<HeldGhost>();
        if (mgr != null) UdonSharpEditorUtility.CopyUdonToProxy(mgr);
        if (kitchen != null) UdonSharpEditorUtility.CopyUdonToProxy(kitchen);
        if (watch != null) UdonSharpEditorUtility.CopyUdonToProxy(watch);
        int pickBefore = Object.FindObjectsOfType<VRCPickup>(true).Length, osBefore = Object.FindObjectsOfType<VRCObjectSync>(true).Length, syncBefore = SyncedBehaviours();

        var boxes = Object.FindObjectsOfType<Transform>(true)
            .Where(t => t.name == "Contents" && t.parent != null && t.parent.name == "MetalBox" && t.Find("CassetteSlot") != null)
            .OrderBy(Path).ToList();
        if (boxes.Count == 0) return "[R9Boxes] no MetalBox/Contents with a CassetteSlot in the open scene: nothing done";

        Sources(mgr);
        try { ToyAssets(); } catch (System.Exception e) { toyMesh = null; log.Add("toys: FAILED " + e.Message); Debug.LogException(e); }
        var have = new Dictionary<string, bool> {
            { "towels", srcRoll != null && mgr != null }, { "starters", srcStarter != null && mgr != null }, { "matches", srcBox != null },
            { "sardines", srcTin != null && kitchen != null }, { "toy", false } };
        var toyOk = toyMesh == null ? new List<int>() : Enumerable.Range(0, Toys.Length).Where(i => toyMesh[i] != null && toyMat[i] != null).ToList();
        have["toy"] = toyOk.Count > 0;
        log.Add("sources: roll " + Name(srcRoll) + ", starter " + Name(srcStarter) + ", matchbox " + Name(srcBox) + ", tin " + Name(srcTin)
                + ", toys " + (toyOk.Count > 0 ? string.Join("/", toyOk.Select(i => Toys[i].n)) : "none") + (mgr == null ? "; WARNING no FireManager" : "") + (kitchen == null ? "; WARNING no CookKitchen" : ""));

        var counts = Kinds.ToDictionary(k => k, k => 0); var toyCount = new int[Toys.Length];
        int packed = 0, skipped = 0, items = 0; var notes = new List<string>();
        // the plan: a fixed, shuffled deck of 2 kinds per box (toys 3 in 11, the rest 2 in 11 each; never twice the same
        // kind in a box), the toys taking the four models in turn; dealt to the boxes in path order
        var deck = Deck(boxes.Count);
        for (int bi = 0; bi < boxes.Count; bi++)
        {
            var contents = boxes[bi];
            string path = Path(contents.parent.parent);
            if (Enumerable.Range(0, contents.childCount).Any(i => contents.GetChild(i).name.StartsWith(Tag))) { skipped++; continue; }
            try
            {
                var rng = new System.Random(Seed(path));
                var plan = new List<(string kind, int toy)> { deck[2 * bi], deck[2 * bi + 1] };
                // fallbacks, should a planned kind be missing or not fit: the other kinds in a seeded order
                foreach (var k in Kinds.OrderBy(_ => rng.Next())) plan.Add((k, toyOk.Count > 0 ? toyOk[(bi + plan.Count) % toyOk.Count] : -1));
                var occ = Taken(contents);
                var got = new List<string>(); var used = new HashSet<string>();
                foreach (var (kind, toyWant) in plan)
                {
                    if (got.Count >= 2) break;
                    if (!have[kind] || used.Contains(kind)) continue;
                    int toy = kind == "toy" ? (toyOk.Contains(toyWant) ? toyWant : toyOk[bi % toyOk.Count]) : -1;
                    var it = Make(kind, contents, bi + 1, toy);
                    if (it == null) continue;
                    bool ok = Place(it, contents, occ);
                    while (!ok && kind == "starters" && it.solids.Count > 1)
                    {   // two pucks don't fit: one
                        var last = it.solids[it.solids.Count - 1]; it.solids.Remove(last); it.all.Remove(last); Object.DestroyImmediate(last);
                        ok = Place(it, contents, occ);
                    }
                    if (!ok) { foreach (var g in it.all) if (g != null) Object.DestroyImmediate(g); notes.Add(path + ": " + kind + " did not fit"); continue; }
                    Settle(it);
                    used.Add(kind); got.Add(it.what); counts[kind]++; items++; if (toy >= 0) toyCount[toy]++;
                }
                packed++;
                if (got.Count < 2) notes.Add(path + ": only " + got.Count + " item(s)");
                log.Add(path + ": " + string.Join(" + ", got));
            }
            catch (System.Exception e) { log.Add(path + ": FAILED " + e.Message); Debug.LogException(e); }
        }
        log.Add("boxes: " + packed + " packed, " + skipped + " already packed (left alone), " + items + " items: "
                + string.Join(", ", Kinds.Select(k => counts[k] + " " + k)) + " (toys: " + string.Join(", ", Toys.Select((t, i) => toyCount[i] + " " + t.n)) + ")");
        if (notes.Count > 0) log.Add("NOTE " + string.Join("; ", notes));

        Register(boxes, mgr, kitchen, watch);
        log.Add("totals: VRCPickup " + pickBefore + " -> " + Object.FindObjectsOfType<VRCPickup>(true).Length
                + ", VRCObjectSync " + osBefore + " -> " + Object.FindObjectsOfType<VRCObjectSync>(true).Length
                + ", synced UdonBehaviours " + syncBefore + " -> " + SyncedBehaviours()
                + " (all inside closed boxes: inactive, so silent on the network, until a box is opened)");
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        var s = "[R9Boxes] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static string Name(Component c) => c != null ? Path(c.transform) : "none";
    static int SyncedBehaviours() =>
        Object.FindObjectsOfType<VRC.Udon.UdonBehaviour>(true).Count(u => u.SyncMethod == VRC.SDKBase.Networking.SyncType.Continuous || u.SyncMethod == VRC.SDKBase.Networking.SyncType.Manual);
    static string Path(Transform t) { var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }
    static int Seed(string s) { unchecked { uint h = 2166136261; foreach (char c in s) { h ^= c; h *= 16777619; } return (int)(h & 0x7fffffff); } }

    // kinds for 2 x `boxes` slots, fixed by a seed; each pair (a box) two different kinds; toys numbered 0.. in deck order
    static List<(string kind, int toy)> Deck(int boxes)
    {
        var cycle = new[] { "toy", "toy", "toy", "towels", "towels", "starters", "starters", "matches", "matches", "sardines", "sardines" };
        var rng = new System.Random(Seed("R17 boxes"));
        var d = Enumerable.Range(0, boxes * 2).Select(i => cycle[i % cycle.Length]).OrderBy(_ => rng.Next()).ToList();
        for (int i = 0; i + 1 < d.Count; i += 2)
        {
            if (d[i] != d[i + 1]) continue;
            for (int j = 0; j < d.Count; j++)
            {
                if (j / 2 == i / 2) continue;
                string partner = j % 2 == 0 ? d[j + 1] : d[j - 1];
                if (d[j] != d[i] && partner != d[i + 1]) { var tmp = d[j]; d[j] = d[i + 1]; d[i + 1] = tmp; break; }
            }
        }
        var toyOrder = new[] { 0, 1, 2, 3 }.OrderBy(_ => rng.Next()).ToArray();
        int t = 0;
        return d.Select(k => (k, k == "toy" ? toyOrder[t++ % toyOrder.Length] : -1)).ToList();
    }

    // a copy (ours, a hut's stock, or anything already in a box) is never a source
    static bool Mine(Transform t)
    {
        for (var p = t; p != null; p = p.parent)
        {
            if (p.name.StartsWith(Tag) || p.name.StartsWith("R15") || p.name == "R15Stock") return true;
            if (p.name == "Contents" && p.parent != null && p.parent.name == "MetalBox") return true;
        }
        return false;
    }

    // ================================================================================================================= sources
    static void Sources(FireManager mgr)
    {
        srcRoll = mgr != null && mgr.towel != null && !Mine(mgr.towel.transform) ? mgr.towel
                : Object.FindObjectsOfType<FireTowelRoll>(true).Where(r => !Mine(r.transform)).OrderBy(r => r.name == "kitchen_roll" ? 0 : 1).FirstOrDefault();
        srcStarter = Object.FindObjectsOfType<FireTinder>(true).Where(t => t.name.StartsWith("fire_starter") && !Mine(t.transform)).OrderBy(t => t.name).FirstOrDefault();
        srcBox = Object.FindObjectsOfType<FireMatchbox>(true).Where(b => !Mine(b.transform)).OrderBy(b => b.name == "matchbox" ? 0 : 1).FirstOrDefault();
        var tinT = GameObject.Find("TableFood")?.transform.Find("Sardine tin 1");
        srcTin = tinT != null ? tinT.GetComponent<SardineTin>() : null;
        if (srcTin == null || Mine(srcTin.transform)) srcTin = Object.FindObjectsOfType<SardineTin>(true).Where(t => !Mine(t.transform)).OrderBy(t => t.name).FirstOrDefault();
        foreach (var c in new Component[] { srcRoll, srcStarter, srcBox, srcTin })
            if (c != null) foreach (var u in c.GetComponents<UdonSharpBehaviour>()) UdonSharpEditorUtility.CopyUdonToProxy(u);
        if (srcRoll != null && srcRoll.sheets != null) foreach (var t in srcRoll.sheets) if (t != null) UdonSharpEditorUtility.CopyUdonToProxy(t);
        if (srcBox != null && srcBox.matches != null) foreach (var m in srcBox.matches) if (m != null) UdonSharpEditorUtility.CopyUdonToProxy(m);
        if (srcTin != null && srcTin.fish != null) foreach (var f in srcTin.fish) if (f != null) UdonSharpEditorUtility.CopyUdonToProxy(f);
    }

    // ================================================================================================================= copies
    // copies of a group of scene objects (each with its children) under `parent`, original -> copy for every GameObject
    // and component; then every U# behaviour in the copies re-pointed at the copies and pushed to its Udon
    static GameObject[] Clone(GameObject[] srcs, Transform parent, string[] names)
    {
        var map = new Dictionary<Object, Object>();
        var clones = new GameObject[srcs.Length];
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
            clones[i] = c;
        }
        foreach (var c in clones)
            foreach (var u in c.GetComponentsInChildren<UdonSharpBehaviour>(true))
            {
                UdonSharpEditorUtility.CopyUdonToProxy(u);
                var so = new SerializedObject(u);
                var it = so.GetIterator(); bool changed = false;
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference || it.objectReferenceValue == null) continue;
                    if (map.TryGetValue(it.objectReferenceValue, out var to) && to != null) { it.objectReferenceValue = to; changed = true; }
                }
                if (changed) so.ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon(u);
                EditorUtility.SetDirty(u);
            }
        foreach (var c in clones) foreach (var t in c.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
        return clones;
    }

    static Item Make(string kind, Transform contents, int boxNo, int toy)
    {
        var it = new Item(); string n = boxNo.ToString("00");
        switch (kind)
        {
            case "towels":
            {
                var sheets = (srcRoll.sheets ?? new FireTinder[0]).Where(s => s != null).Take(SheetsPerRoll).ToList();
                var srcs = new[] { srcRoll.gameObject }.Concat(sheets.Select(s => s.gameObject)).ToArray();
                var names = new[] { Tag + "paper towels " + n }.Concat(sheets.Select((s, j) => Tag + "paper towels " + n + " sheet " + (j + 1))).ToArray();
                var c = Clone(srcs, contents, names);
                var roll = c[0].GetComponent<FireTowelRoll>(); UdonSharpEditorUtility.CopyUdonToProxy(roll);
                roll.sheets = c.Skip(1).Select(g => g.GetComponent<FireTinder>()).Where(t => t != null).ToArray();
                roll.startSheets = roll.sheets.Length; roll.left = roll.sheets.Length;
                roll.endGrab = null; roll.endFlap = null; roll.endSheet = null;
                UdonSharpEditorUtility.CopyProxyToUdon(roll); EditorUtility.SetDirty(roll);
                foreach (var t in roll.sheets) Stow(t);
                c[0].transform.localScale = c[0].transform.localScale * RollScale;
                it.solids.Add(c[0]); it.all.AddRange(c); it.poses = Lying; it.what = "paper towels (" + roll.sheets.Length + " sheets)";
                return it;
            }
            case "starters":
            {
                var a = Clone(new[] { srcStarter.gameObject }, contents, new[] { Tag + "fire starter " + n + "a" })[0];
                var b = Clone(new[] { srcStarter.gameObject }, contents, new[] { Tag + "fire starter " + n + "b" })[0];
                // side by side along the first puck's x, 4 mm apart
                var lb = LocalBounds(a.transform, new[] { a });
                b.transform.SetPositionAndRotation(a.transform.TransformPoint(new Vector3(lb.size.x + 0.004f, 0, 0)), a.transform.rotation * Quaternion.Euler(0, 37f, 0));
                foreach (var g in new[] { a, b }) { var t = g.GetComponent<FireTinder>(); UdonSharpEditorUtility.CopyUdonToProxy(t); if (t.stowed) { t.stowed = false; UdonSharpEditorUtility.CopyProxyToUdon(t); } }
                it.solids.Add(a); it.solids.Add(b); it.all.Add(a); it.all.Add(b); it.poses = Upright; it.what = "fire starters";
                return it;
            }
            case "matches":
            {
                var ms = (srcBox.matches ?? new FireMatch[0]).Where(m => m != null).Take(MatchesPerBox).ToList();
                var srcs = new[] { srcBox.gameObject }.Concat(ms.Select(m => m.gameObject)).ToArray();
                var names = new[] { Tag + "matchbox " + n }.Concat(ms.Select((m, j) => Tag + "matchbox " + n + " match " + (j + 1))).ToArray();
                var c = Clone(srcs, contents, names);
                var mb = c[0].GetComponent<FireMatchbox>(); UdonSharpEditorUtility.CopyUdonToProxy(mb);
                mb.matches = c.Skip(1).Select(g => g.GetComponent<FireMatch>()).Where(m => m != null).ToArray();
                UdonSharpEditorUtility.CopyProxyToUdon(mb); EditorUtility.SetDirty(mb);
                foreach (var m in mb.matches)
                {
                    UdonSharpEditorUtility.CopyUdonToProxy(m); m.stowed = true; UdonSharpEditorUtility.CopyProxyToUdon(m);
                    var rb = m.GetComponent<Rigidbody>(); if (rb != null) rb.isKinematic = true;
                }
                it.solids.Add(c[0]); it.all.AddRange(c); it.poses = Upright; it.what = "matchbox (" + mb.matches.Length + " matches)";
                return it;
            }
            case "sardines":
            {
                var fish = (srcTin.fish ?? new CookFood[0]).Where(f => f != null).ToList();
                var srcs = new[] { srcTin.gameObject }.Concat(fish.Select(f => f.gameObject)).ToArray();
                var names = new[] { Tag + "sardine tin " + n }.Concat(fish.Select((f, j) => Tag + "sardine tin " + n + " fish " + (char)('a' + j))).ToArray();
                var c = Clone(srcs, contents, names);
                foreach (var g in c.Skip(1))
                    foreach (var f in g.GetComponents<CookFood>())
                    {
                        UdonSharpEditorUtility.CopyUdonToProxy(f);
                        if (f.alive || f.vesselIdx != -1 || f.baseIdx != -1) { f.alive = false; f.vesselIdx = -1; f.baseIdx = -1; f.localPos = Vector3.zero; UdonSharpEditorUtility.CopyProxyToUdon(f); }
                    }
                it.solids.Add(c[0]); it.all.AddRange(c); it.poses = Upright; it.what = "sardine tin";
                return it;
            }
            default:
            {
                var g = ToyObject(toy, contents, n);
                it.solids.Add(g); it.all.Add(g); it.poses = Upright.Concat(Lying).ToArray(); it.what = Toys[toy].label.ToLowerInvariant();
                return it;
            }
        }
    }

    static void Stow(FireTinder t)
    {
        UdonSharpEditorUtility.CopyUdonToProxy(t);
        t.stowed = true; UdonSharpEditorUtility.CopyProxyToUdon(t); EditorUtility.SetDirty(t);
        if (t.mesh != null) t.mesh.SetActive(false);
        var col = t.GetComponent<Collider>(); if (col != null) col.enabled = false;
        var rb = t.GetComponent<Rigidbody>(); if (rb != null) rb.isKinematic = true;
    }

    // ================================================================================================================= packing
    // the floor already taken in a box (the cassette, anything else already in it), as x-z rects in Contents space
    static List<Rect> Taken(Transform contents)
    {
        var occ = new List<Rect>();
        for (int i = 0; i < contents.childCount; i++)
        {
            var c = contents.GetChild(i);
            if (c.name.StartsWith(Tag)) continue;
            var rs = c.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer)).ToArray();
            if (rs.Length == 0)
            {
                if (c.name != "CassetteSlot") continue;
                var p = c.localPosition;   // an empty slot: keep a tape's room free
                occ.Add(Rect.MinMaxRect(p.x - 0.052f, p.z - 0.034f, p.x + 0.052f, p.z + 0.034f));
                continue;
            }
            var b = LocalBounds(contents, rs.Select(r => r.gameObject));
            occ.Add(Rect.MinMaxRect(b.min.x, b.min.z, b.max.x, b.max.z));
        }
        return occ;
    }

    // try each pose: the group turned, measured, then the first free floor spot from the far (+x) end; moved there
    static bool Place(Item it, Transform contents, List<Rect> occ)
    {
        var pivot = it.solids[0].transform;
        var relP = it.all.Select(g => pivot.InverseTransformPoint(g.transform.position)).ToList();
        var relR = it.all.Select(g => Quaternion.Inverse(pivot.rotation) * g.transform.rotation).ToList();
        void Pose(Vector3 at, Quaternion rot)
        {
            pivot.SetPositionAndRotation(at, rot);
            for (int i = 0; i < it.all.Count; i++) if (it.all[i].transform != pivot) it.all[i].transform.SetPositionAndRotation(pivot.TransformPoint(relP[i]), pivot.rotation * relR[i]);
        }
        foreach (var q in it.poses)
        {
            Pose(contents.position, contents.rotation * q);
            var b = LocalBounds(contents, it.solids);
            if (b.size.y > MaxH) continue;
            float hx = b.extents.x, hz = b.extents.z;
            for (float x = InX - Gap - hx; x >= -InX + Gap + hx; x -= Step)
                for (float z = -InZ + Gap + hz; z <= InZ - Gap - hz; z += Step)
                {
                    var r = Rect.MinMaxRect(x - hx, z - hz, x + hx, z + hz);
                    if (occ.Any(o => Rect.MinMaxRect(o.xMin - Gap, o.yMin - Gap, o.xMax + Gap, o.yMax + Gap).Overlaps(r))) continue;
                    var at = contents.TransformPoint(new Vector3(x - b.center.x, Lift - b.min.y, z - b.center.z));
                    Pose(at, contents.rotation * q);
                    occ.Add(r);
                    return true;
                }
        }
        return false;
    }

    // held still where it lies (kinematic, DigLoot) until first dropped; the sardine tin rests by its own CookVessel logic
    static void Settle(Item it)
    {
        foreach (var g in it.solids)
        {
            var rb = g.GetComponent<Rigidbody>(); if (rb != null) rb.isKinematic = true;
            if (g.GetComponent<CookVessel>() != null) continue;
            var loot = g.GetComponent<DigLoot>(); if (loot == null) loot = g.AddUdonSharpComponent<DigLoot>();
            loot.home = g.transform.position; loot.homeReach = 0.06f;
            UdonSharpEditorUtility.CopyProxyToUdon(loot); EditorUtility.SetDirty(loot);
        }
        foreach (var g in it.all) EditorUtility.SetDirty(g);
    }

    static Bounds LocalBounds(Transform frame, IEnumerable<GameObject> roots)
    {
        bool any = false; Bounds b = default;
        foreach (var r in roots.SelectMany(g => g.GetComponentsInChildren<Renderer>(true)))
        {
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            var mb = mf.sharedMesh.bounds;
            for (int k = 0; k < 8; k++)
            {
                var c = mb.center + Vector3.Scale(mb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                var p = frame.InverseTransformPoint(r.transform.TransformPoint(c));
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
            }
        }
        return b;
    }

    // ================================================================================================================= toys
    static void ToyAssets()
    {
        toyMesh = new Mesh[Toys.Length]; toyRot = new Quaternion[Toys.Length]; toyMat = new Material[Toys.Length];
        if (!AssetDatabase.IsValidFolder("Assets/Lore/Generated")) AssetDatabase.CreateFolder("Assets/Lore", "Generated");
        var sh = Shader.Find(FadeShader);
        for (int i = 0; i < Toys.Length; i++)
        {
            var t = Toys[i]; string fbx = ToyDir + "toy_" + t.n + ".fbx";
            var mi = AssetImporter.GetAtPath(fbx) as ModelImporter;
            if (mi == null) { log.Add("WARNING no " + fbx); continue; }
            if (mi.materialImportMode != ModelImporterMaterialImportMode.None || mi.importAnimation || mi.animationType != ModelImporterAnimationType.None || mi.isReadable)
            { mi.materialImportMode = ModelImporterMaterialImportMode.None; mi.importAnimation = false; mi.animationType = ModelImporterAnimationType.None; mi.isReadable = false; mi.SaveAndReimport(); }
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            var mf = go != null ? go.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(m => m.sharedMesh != null) : null;
            if (mf == null) { log.Add("WARNING no mesh in " + fbx); continue; }
            toyMesh[i] = mf.sharedMesh;
            toyRot[i] = Quaternion.Inverse(go.transform.rotation) * mf.transform.rotation;
            string mp = GenDir + "toy_" + t.n + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(mp);
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, mp); }
            m.shader = sh; m.enableInstancing = true; m.color = Color.white;
            m.mainTexture = Tex(ToyDir + "toy_" + t.n + "_albedo.png", false, t.n == "rocket" || t.n == "peg" ? 128 : 512);
            var nrm = t.nrm ? Tex(ToyDir + "toy_" + t.n + "_normal.png", true, 512) : null;
            if (nrm != null) { m.SetTexture("_BumpMap", nrm); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP"); }
            else { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
            m.SetTexture("_MetallicGlossMap", null); m.DisableKeyword("_METALLICGLOSSMAP");
            m.SetFloat("_Glossiness", t.gloss); m.SetFloat("_Metallic", t.metal);
            m.SetTexture("_OcclusionMap", null); m.DisableKeyword("_PROPFADE_OCCLUSION"); m.DisableKeyword("_DETAIL_MULX2");
            EditorUtility.SetDirty(m);
            toyMat[i] = m;
        }
    }

    static Texture2D Tex(string path, bool normal, int max)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) { log.Add("WARNING no texture " + path); return null; }
        bool dirty = false;
        var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        if (ti.textureType != type) { ti.textureType = type; dirty = true; }
        if (!normal && !ti.sRGBTexture) { ti.sRGBTexture = true; dirty = true; }
        if (ti.maxTextureSize != max) { ti.maxTextureSize = max; dirty = true; }
        if (!ti.mipmapEnabled) { ti.mipmapEnabled = true; dirty = true; }
        if (!ti.streamingMipmaps) { ti.streamingMipmaps = true; dirty = true; }
        if (ti.textureCompression != TextureImporterCompression.Compressed) { ti.textureCompression = TextureImporterCompression.Compressed; dirty = true; }
        if (dirty) ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Bounds MeshBounds(Mesh mesh, Quaternion rot)
    {
        var mb = mesh.bounds; Bounds b = default;
        for (int k = 0; k < 8; k++)
        {
            var p = rot * (mb.center + Vector3.Scale(mb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)));
            if (k == 0) b = new Bounds(p, Vector3.zero); else b.Encapsulate(p);
        }
        return b;
    }

    // one toy pickup: real size, base centre on its origin, standing upright (the FBX's up checked against the expected
    // height: the turn of the three that matches best is used)
    static GameObject ToyObject(int i, Transform contents, string n)
    {
        var t = Toys[i]; var mesh = toyMesh[i];
        var g = new GameObject(Tag + "toy " + t.n + " " + n); g.layer = PickupLayer;
        g.transform.SetParent(contents, false); g.transform.localPosition = Vector3.zero; g.transform.localRotation = Quaternion.identity;
        Quaternion best = toyRot[i]; float bestErr = float.MaxValue;
        foreach (var fix in new[] { Quaternion.identity, Quaternion.Euler(-90, 0, 0), Quaternion.Euler(90, 0, 0) })
        {
            var q = fix * toyRot[i]; var b = MeshBounds(mesh, q);
            float longest = Mathf.Max(b.size.x, b.size.y, b.size.z); if (longest < 1e-6f) continue;
            float err = Mathf.Abs(b.size.y / longest - t.height / t.longest);
            if (err < bestErr - 1e-4f) { bestErr = err; best = q; }
        }
        var mb2 = MeshBounds(mesh, best);
        float s = t.longest / Mathf.Max(mb2.size.x, mb2.size.y, mb2.size.z);
        var model = new GameObject("model"); model.layer = PickupLayer; model.transform.SetParent(g.transform, false);
        model.transform.localRotation = best; model.transform.localScale = Vector3.one * s;
        model.transform.localPosition = -new Vector3(mb2.center.x, mb2.min.y, mb2.center.z) * s;
        model.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = model.AddComponent<MeshRenderer>(); r.sharedMaterial = toyMat[i];
        r.shadowCastingMode = ShadowCastingMode.On; r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
        var lb = LocalBounds(g.transform, new[] { g });
        var bc = g.AddComponent<BoxCollider>(); bc.center = lb.center; bc.size = lb.size;
        var rb = g.AddComponent<Rigidbody>(); rb.mass = t.mass; rb.drag = 0.1f; rb.angularDrag = 0.6f; rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative; rb.isKinematic = true; rb.useGravity = true;
        var pk = g.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = t.label; pk.UseText = ""; pk.proximity = Proximity;
        g.AddComponent<VRCObjectSync>();
        foreach (var x in g.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(x.gameObject, 0);
        if (Mathf.Abs(lb.size.y - t.height) > t.height * 0.15f) log.Add("WARNING " + g.name + ": stands " + lb.size.y.ToString("F3") + " m, expected " + t.height.ToString("F3"));
        return g;
    }

    // ================================================================================================================= lists
    static void Register(List<Transform> boxes, FireManager mgr, CookKitchen kitchen, HeldGhost watch)
    {
        var ours = boxes.SelectMany(c => Enumerable.Range(0, c.childCount).Select(i => c.GetChild(i))).Where(t => t.name.StartsWith(Tag)).Select(t => t.gameObject).ToList();
        // HeldGhost: the copies bring their own; toys get one; the hidden pieces (fish, stowed sheets and matches) keep theirs
        var ghosts = new List<HeldGhost>();
        foreach (var g in ours)
        {
            var hg = g.GetComponent<HeldGhost>();
            if (hg == null && g.GetComponent<VRCPickup>() != null && g.name.Contains(" toy "))
            {
                hg = g.AddUdonSharpComponent<HeldGhost>();
                hg.solid = g.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger).ToArray();
                if (watch != null) { hg.terrain = watch.terrain; hg.terrainMask = watch.terrainMask; hg.groundMask = watch.groundMask; }
                UdonSharpEditorUtility.CopyProxyToUdon(hg); EditorUtility.SetDirty(hg);
            }
            if (hg != null) ghosts.Add(hg);
        }
        if (watch != null)
        {
            var list = (watch.all ?? new HeldGhost[0]).Where(h => h != null).ToList(); int before = list.Count;
            foreach (var h in ghosts) if (h != watch && !list.Contains(h)) list.Add(h);
            if (list.Count != (watch.all ?? new HeldGhost[0]).Length) { watch.all = list.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch); EditorUtility.SetDirty(watch); }
            log.Add("PickupGroundWatch " + before + " -> " + list.Count);
        }
        else log.Add("WARNING no PickupGroundWatch: no ground watch for the box items");

        // fuel: starters (kind 0) and towel sheets (kind 2), each like the camp's own entries of that kind
        if (mgr != null)
        {
            int n0 = mgr.fuel.Length;
            var fuel = mgr.fuel.ToList(); var kind = mgr.fuelKind.ToList(); var fw = mgr.fuelWood.ToList(); var ft = mgr.fuelTinder.ToList();
            var fp = mgr.fuelPickup.ToList(); var fr = mgr.fuelRend.ToList(); var fb = mgr.fuelBase.ToList(); var wet = mgr.wetStart.ToList();
            var lit = Enumerable.Repeat(-1, n0).ToList();
            if (mgr.fuelLitter != null) for (int i = 0; i < mgr.fuelLitter.Length && i < n0; i++) lit[i] = mgr.fuelLitter[i];
            foreach (var t in ours.SelectMany(g => g.GetComponentsInChildren<FireTinder>(true)))
            {
                if (fuel.Contains(t.transform)) continue;
                int k = t.GetComponentInParent<FireTowelRoll>() != null || t.name.Contains(" sheet ") ? 2 : 0;
                int like = Enumerable.Range(0, n0).FirstOrDefault(i => kind[i] == k && ft[i] != null && !Mine(ft[i].transform));
                bool has = n0 > 0 && kind[like] == k && ft[like] != null;
                fuel.Add(t.transform); kind.Add(k); fw.Add(null); ft.Add(t); fp.Add(t.GetComponent<VRCPickup>());
                fr.Add(t.mesh != null ? t.mesh.GetComponent<Renderer>() : t.GetComponentInChildren<Renderer>(true));
                fb.Add(has ? fb[like] : Color.white); wet.Add(has ? wet[like] : 0f); lit.Add(-1);
            }
            if (fuel.Count != n0)
            {
                mgr.fuel = fuel.ToArray(); mgr.fuelKind = kind.ToArray(); mgr.fuelWood = fw.ToArray(); mgr.fuelTinder = ft.ToArray();
                mgr.fuelPickup = fp.ToArray(); mgr.fuelRend = fr.ToArray(); mgr.fuelBase = fb.ToArray(); mgr.wetStart = wet.ToArray(); mgr.fuelLitter = lit.ToArray();
                UdonSharpEditorUtility.CopyProxyToUdon(mgr); EditorUtility.SetDirty(mgr);
            }
            log.Add("fuel " + n0 + " -> " + fuel.Count + " pieces");
        }
        // the kitchen: tins and their fish
        if (kitchen != null)
        {
            var vs = (kitchen.vessels ?? new CookVessel[0]).ToList(); var fs = (kitchen.foods ?? new CookFood[0]).ToList(); int v0 = vs.Count, f0 = fs.Count;
            foreach (var g in ours)
            {
                foreach (var v in g.GetComponentsInChildren<CookVessel>(true)) if (!vs.Contains(v)) vs.Add(v);
                foreach (var f in g.GetComponentsInChildren<CookFood>(true)) if (!fs.Contains(f)) fs.Add(f);
            }
            if (vs.Count != v0 || fs.Count != f0)
            {
                kitchen.vessels = vs.ToArray(); kitchen.foods = fs.ToArray();
                UdonSharpEditorUtility.CopyProxyToUdon(kitchen); EditorUtility.SetDirty(kitchen);
            }
            log.Add("kitchen: vessels " + v0 + " -> " + vs.Count + ", foods " + f0 + " -> " + fs.Count);
        }
    }
}
