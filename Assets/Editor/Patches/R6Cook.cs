using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;

// Round 6 cooking notes (Cor's 12-02 21:32 VR test, triage #13-#25, #33, #34), applied IN PLACE to the open scene
// (Assets/Campsite/TestForestVRC.unity). Idempotent: run it twice and nothing doubles. It does not save the scene.
//   #13 #34 #33 #24 #22  every picnic-table CookFood gets its forms rebuilt from the models (whole + its own piece + that
//               piece diced), new Campsite/Cook Food materials (raw -> cooked texture), and hidden sibling pickups for
//               its other pieces ("<food> piece k": tomato wedges, potato rounds, mushroom slices, chicken strips,
//               lettuce leaves, corn kernels, bread halves) that appear when the whole is cut. Bread slices are bases.
//   #14         cutting board footprint (halfSize), knife edge box + chop sound source and clips
//   #15         corn: the ear splits into the bare cob and a pile of kernels
//   #16         the ramen packs become three cup noodles (PH_top_ramen + PH_cup_noodles_2/_3)
//   #17         (the pantry label atlas is a file: pantry_albedo.png, 2048) importer size
//   #18         the big wooden lantern on the picnic table is removed
//   #19         the rice cooker stands upright (its FBX root rotation was lost), the rice top / box / spoon follow it
//   #20         the skillet's pickup box is its handle only
//   #21         steam and smoke particle systems on the skillet, gentle steam over the rice cooker
//   #23         (code: food on a dish is a trigger) + nothing here
//   #25         picnic table: a mesh collider of the table (top, benches, legs) on Walkthrough (17: pickups collide,
//               players walk through), the food-top box made 12 cm deep; same for the cooking kit's table
public static class R6Cook
{
    const string Dir = "Assets/Cooking/Models/food/", Kiri = "Assets/Campsite/Kiri/", MatDir = "Assets/Cooking/Materials/";
    const int Walkthrough = 17;
    static List<string> log;

    class Spec
    {
        public string[] whole; public string wholeForm1, cut, pieceLabel;
        public int[] knife, hand, pKnife, pHand; public bool[] spread, pSpread; public bool isBase;
    }
    static Spec S(string[] whole, string cut, string pieceLabel, int[] knife, int[] hand, bool[] spread, int[] pKnife = null, int[] pHand = null, bool[] pSpread = null, bool isBase = false, string wholeForm1 = null)
        => new Spec { whole = whole, cut = cut, pieceLabel = pieceLabel, knife = knife, hand = hand, spread = spread, pKnife = pKnife ?? knife, pHand = pHand ?? new[] { -1, -1, -1 }.Take(knife.Length).ToArray(), pSpread = pSpread ?? spread, isBase = isBase, wholeForm1 = wholeForm1 };

    static readonly Dictionary<string, Spec> Specs = new Dictionary<string, Spec>
    {
        { "potato",     S(new[] { "potato/potato_a", "potato/potato_b" }, "potato/potato_cut", "Potato slice", new[] { 1, 2, -1 }, new[] { -1, -1, -1 }, new[] { false, false, true }) },
        { "tomato",     S(new[] { "tomato/tomato" }, "tomato/tomato_cut", "Tomato wedge", new[] { 1, 2, -1 }, new[] { -1, -1, -1 }, new[] { false, false, true }) },
        { "mushroom",   S(new[] { "mushroom/mushroom" }, "mushroom/mushroom_cut", "Mushroom slice", new[] { 1, 2, -1 }, new[] { -1, -1, -1 }, new[] { false, false, true }) },
        { "chicken",    S(new[] { "chicken/chicken" }, "chicken/chicken_cut", "Chicken strip", new[] { 1, 2, -1 }, new[] { -1, -1, -1 }, new[] { false, false, true }) },
        { "lettuce",    S(new[] { "lettuce/lettuce" }, "lettuce/lettuce_cut", "Lettuce leaf", new[] { 1, 2, -1 }, new[] { 1, -1, -1 }, new[] { false, false, true }) },
        { "corn",       S(new[] { "corn/corn" }, "corn/corn_cut", "Corn kernels", new[] { 1, -1 }, new[] { -1, -1 }, new[] { false, false }, new[] { -1, -1 }, new[] { -1, -1 }, new[] { false, true }) },
        { "breadslice", S(new[] { "bread/bread_r10" }, "bread/bread_r10", "Half slice", new[] { 1, -1 }, new[] { -1, -1 }, new[] { false, false }, isBase: true) },
        { "egg",        S(new[] { "egg/egg" }, null, null, new[] { 1, -1 }, new[] { 1, -1 }, new[] { false, false }, wholeForm1: "Form1") },
        { "patty",      S(new[] { "patty/patty" }, null, null, new[] { -1 }, new[] { -1 }, new[] { false }) },
    };

    public static string Apply()
    {
        log = new List<string>();
        var scene = EditorSceneManager.GetActiveScene();
        var kitchen = Object.FindObjectsOfType<CookKitchen>(true).OrderBy(k => k.transform.root.name == "CookingKit" ? 0 : 1).FirstOrDefault();
        if (kitchen == null) return "[R6Cook] no CookKitchen in the open scene: nothing done";
        UdonSharpEditorUtility.CopyUdonToProxy(kitchen);
        if (Shader.Find("Campsite/Cook Food") == null) return "[R6Cook] shader Campsite/Cook Food is missing (import Assets/Cooking/Shaders/CookFood.shader first): nothing done";

        foreach (var t in Object.FindObjectsOfType<Transform>(true).Where(t => t != null && t.name == "_r6cook_tmp" && t.parent == null).ToList()) Object.DestroyImmediate(t.gameObject);
        Importers();
        Foods(kitchen);
        Board(kitchen);
        Knife(kitchen);
        Skillet(kitchen);
        RiceCooker(kitchen);
        CupNoodles();
        Lantern();
        Tables();
        kitchen.logEvery = 30f;
        UdonSharpEditorUtility.CopyProxyToUdon(kitchen);

        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(scene);
        return "[R6Cook] " + string.Join("; ", log);
    }

    // ================================================================================================= assets
    static void Importers()
    {
        void Size(string path, int max, bool normal = false)
        {
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) return;
            bool dirty = false;
            if (ti.maxTextureSize != max) { ti.maxTextureSize = max; dirty = true; }
            if (normal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; dirty = true; }
            if (dirty) ti.SaveAndReimport();
        }
        Size(Dir + "pantry/pantry_albedo.png", 2048);
        foreach (var f in new[] { "tomato", "potato", "mushroom", "chicken", "corn", "lettuce", "bread" }) Size(Dir + f + "/" + f + "_cut_albedo.png", 1024);
        if (Directory.Exists(Dir + "cooked")) foreach (var p in Directory.GetFiles(Dir + "cooked", "*_cooked.png")) Size(p.Replace('\\', '/'), 1024);
    }

    static Texture2D Tex(string path, bool normal)
    {
        if (path == null || !File.Exists(path)) return null;
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti != null && normal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // FBX material slot -> a Campsite/Cook Food material: raw albedo (+ normal, AO), cooked albedo, glosses, raw tint
    static readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();
    static Material Mat(string slot)
    {
        slot = Regex.Replace(slot.Split(' ')[0], @"\.\d+$", "");
        if (mats.TryGetValue(slot, out var cached) && cached != null) return cached;
        string raw, normal = null, ao = null, cooked, food;
        if (slot.StartsWith("kiri_"))
        {
            string s = slot.Substring(5); raw = Kiri + s + "_albedo.jpg"; normal = Kiri + s + "_normal.png"; ao = Kiri + s + "_ao.png";
            cooked = Dir + "cooked/" + slot + "_cooked.png";
            food = s.Contains("Potato") ? "potato" : s.Contains("Mushroom") ? "mushroom" : "lettuce";
        }
        else if (slot.StartsWith("cut_"))
        {
            food = slot.Substring(4); raw = Dir + food + "/" + food + "_cut_albedo.png"; cooked = Dir + "cooked/" + food + "_cut_cooked.png";
        }
        else if (slot == "mince") { food = "patty"; raw = "Assets/Cooking/Models/beef/mince_detail.jpg"; cooked = Dir + "cooked/mince_cooked.png"; }
        else { food = slot; raw = Dir + slot + "/" + slot + "_albedo.png"; normal = Dir + slot + "/" + slot + "_normal.png"; cooked = Dir + "cooked/" + slot + "_cooked.png"; }
        if (!File.Exists(cooked)) { log.Add("no cooked texture for " + slot); cooked = raw; }
        // smoothness raw / cooked, raw tint
        float g0 = 0.3f, g1 = 0.3f; Color tint = Color.white;
        switch (food)
        {
            case "potato": g0 = 0.25f; g1 = 0.4f; break;
            case "tomato": g0 = 0.6f; g1 = 0.5f; break;
            case "mushroom": g0 = 0.25f; g1 = 0.5f; break;
            case "lettuce": g0 = 0.3f; g1 = 0.55f; break;
            case "chicken": g0 = 0.5f; g1 = 0.3f; tint = slot.StartsWith("cut_") ? new Color(1f, 0.9f, 0.88f) : new Color(1f, 0.8f, 0.78f); break;
            case "corn": g0 = 0.4f; g1 = 0.45f; break;
            case "egg": g0 = 0.45f; g1 = 0.3f; tint = new Color(0.9f, 0.9f, 0.86f); break;
            case "patty": g0 = 0.45f; g1 = 0.3f; tint = new Color(0.86f, 0.27f, 0.3f); break;
            case "bread": g0 = 0.12f; g1 = 0.18f; break;
        }
        string path = MatDir + "CookF_" + slot + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Campsite/Cook Food")); AssetDatabase.CreateAsset(m, path); }
        m.shader = Shader.Find("Campsite/Cook Food");
        m.SetTexture("_MainTex", Tex(raw, false));
        m.SetTexture("_CookTex", Tex(cooked, false));
        m.SetColor("_RawTint", tint);
        m.SetFloat("_Glossiness", g0); m.SetFloat("_CookGloss", g1);
        var n = Tex(normal, true);
        if (n != null) { m.SetTexture("_BumpMap", n); m.EnableKeyword("_NORMALMAP"); } else { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
        var a = Tex(ao, false);
        if (a != null) { m.SetTexture("_OcclusionMap", a); m.EnableKeyword("_PROPFADE_OCCLUSION"); } else { m.SetTexture("_OcclusionMap", null); m.DisableKeyword("_PROPFADE_OCCLUSION"); }
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        mats[slot] = m;
        return m;
    }

    // ================================================================================================= helpers
    static Bounds LocalBounds(Transform frame, IEnumerable<Renderer> rs)
    {
        bool any = false; Bounds b = default;
        foreach (var r in rs)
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

    static Transform Child(Transform root, string name) => root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t != root && t.name == name);

    // an FBX instance under `parent` at its local origin, keeping the model's own root rotation (the axis conversion:
    // the rice cooker and the patty lost it before, #19)
    static GameObject Inst(string fbx, Transform parent)
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(Dir + fbx + ".fbx");
        if (src == null) throw new System.Exception("[R6Cook] missing model " + Dir + fbx + ".fbx");
        var g = (GameObject)Object.Instantiate(src);
        g.transform.SetParent(parent, false);
        g.transform.localPosition = Vector3.zero; g.transform.localRotation = src.transform.localRotation; g.transform.localScale = src.transform.localScale;
        foreach (var c in g.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        return g;
    }

    static void Dress(Renderer r)
    {
        r.sharedMaterials = r.sharedMaterials.Select(m => Mat(m != null ? m.name : "cut_bread")).ToArray();
        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        GameObjectUtility.SetStaticEditorFlags(r.gameObject, 0);
    }

    // a form root under `owner`, holding `src`'s meshes laid out relative to the point `at` (frame-local) of `frame`
    static GameObject Form(Transform owner, string name, Transform src, Transform frame, Vector3 at)
    {
        var f = new GameObject(name);
        f.transform.SetParent(frame, false); f.transform.localPosition = at;
        if (src != null)
            foreach (var r in src.GetComponentsInChildren<MeshRenderer>(true)) { r.transform.SetParent(f.transform, true); Dress(r); }
        f.transform.SetParent(owner, false);
        f.transform.localPosition = Vector3.zero; f.transform.localRotation = Quaternion.identity; f.transform.localScale = Vector3.one;
        f.layer = owner.gameObject.layer;
        return f;
    }

    static void ClearForms(Transform root)
    {
        foreach (var t in Enumerable.Range(0, root.childCount).Select(i => root.GetChild(i)).Where(t => t.name.StartsWith("Form")).ToList()) Object.DestroyImmediate(t.gameObject);
    }

    static VRC.Udon.UdonBehaviour Backing(UdonSharpBehaviour b) => UdonSharpEditorUtility.GetBackingUdonBehaviour(b);

    // ================================================================================================= #13 #22 #24 #33 #34 the food
    static void Foods(CookKitchen kitchen)
    {
        var table = GameObject.Find("TableFood");
        if (table == null) { log.Add("no TableFood"); return; }
        var all = table.GetComponentsInChildren<CookFood>(true).ToList();
        foreach (var f in all) UdonSharpEditorUtility.CopyUdonToProxy(f);
        var originals = all.Where(f => !f.name.Contains(" piece ")).ToList();
        var watch = GameObject.Find("PickupGroundWatch")?.GetComponent<HeldGhost>();
        if (watch != null) UdonSharpEditorUtility.CopyUdonToProxy(watch);
        var newGhosts = new List<HeldGhost>();
        var everyFood = new List<CookFood>();
        int rebuilt = 0, pieces = 0, made = 0; var byKind = new Dictionary<string, int>();
        int chopAlt = 0;
        foreach (var f in originals)
        {
            if (!Specs.TryGetValue(f.kind, out var s)) { log.Add("unknown food kind " + f.kind + " on " + f.name); everyFood.Add(f); continue; }
            var R = f.transform;
            int variant = 0; var m = Regex.Match(f.name, @"(\d+)$"); if (m.Success) variant = int.Parse(m.Groups[1].Value) - 1;
            // its size: the whole form's longest side as it stands (the same model at the same scale on a re-run)
            var oldWhole = R.Find("Form0");
            float size = oldWhole != null ? LocalBounds(R, oldWhole.GetComponentsInChildren<Renderer>(true)).size.MaxComponent() : 0f;
            if (size < 0.01f) { log.Add(f.name + ": no whole form to measure, skipped"); everyFood.Add(f); continue; }

            var tmp = new GameObject("_r6cook_tmp").transform; tmp.SetPositionAndRotation(R.position, R.rotation);
            var whole = Inst(s.whole[variant % s.whole.Length], tmp);
            var w0 = Child(whole.transform, "Form0") ?? whole.transform;
            var b0 = LocalBounds(tmp, w0.GetComponentsInChildren<Renderer>(true));
            float k = size / Mathf.Max(b0.size.MaxComponent(), 1e-4f);
            whole.transform.localScale *= k;
            b0 = LocalBounds(tmp, w0.GetComponentsInChildren<Renderer>(true));
            var shift = new Vector3(b0.center.x, b0.min.y, b0.center.z);
            whole.transform.localPosition -= shift;
            GameObject cut = null;
            if (s.cut != null)
            {
                cut = s.cut == s.whole[0] ? whole : Inst(s.cut, tmp);
                if (cut != whole) { cut.transform.localScale *= k; cut.transform.localPosition -= shift; }
            }

            ClearForms(R);
            // pieces first (they need the whole's meshes still in place to measure nothing else; order does not matter)
            var formList = new List<GameObject>();
            var siblings = new List<CookFood>(); var offsets = new List<Vector3>();
            int nP = 0;
            if (cut != null) while (Child(cut.transform, "P" + nP) != null) nP++;
            var F0 = Form(R, "Form0", w0, tmp, Vector3.zero);
            formList.Add(F0);
            if (s.wholeForm1 != null) formList.Add(Form(R, "Form1", Child(whole.transform, s.wholeForm1), tmp, Vector3.zero));
            for (int p = 0; p < nP; p++)
            {
                var P = Child(cut.transform, "P" + p); var D = Child(cut.transform, "D" + p);
                var pb = LocalBounds(tmp, P.GetComponentsInChildren<Renderer>(true));
                var at = new Vector3(pb.center.x, pb.min.y, pb.center.z);
                offsets.Add(at);
                Transform owner;
                CookFood pf;
                if (p == 0) { owner = R; pf = f; }
                else
                {
                    pf = Sibling(f, R, s, p, at, kitchen, newGhosts, ref made);
                    owner = pf.transform; siblings.Add(pf);
                    ClearForms(owner);
                    Form(owner, "Form0", null, tmp, at);
                }
                var F1 = Form(owner, "Form1", P, tmp, at);
                GameObject F2 = D != null ? Form(owner, "Form2", D, tmp, at) : null;
                if (p == 0) { formList.Add(F1); if (F2 != null) formList.Add(F2); }
                else
                {
                    var pforms = new List<GameObject> { owner.Find("Form0").gameObject, F1 }; if (F2 != null) pforms.Add(F2);
                    SetForms(pf, s, pforms, true, (chopAlt++ % 2 == 0) ? 3 : 4);
                    pf.spawnForm = 1;
                    everyFood.Add(pf);
                    pieces++;
                }
            }
            Object.DestroyImmediate(tmp.gameObject);

            SetForms(f, s, formList, false, (chopAlt++ % 2 == 0) ? 3 : 4);
            f.split = siblings.ToArray(); f.splitForm = 1; f.splitOffset = offsets.ToArray();
            f.alive = true; f.form = 0; f.chops = 0; f.baseIdx = -1;
            Backing(f).SyncMethod = VRC.SDKBase.Networking.SyncType.Manual;
            everyFood.Insert(0, f);
            rebuilt++;
            byKind[f.kind] = (byKind.TryGetValue(f.kind, out var c) ? c : 0) + 1 + siblings.Count;
        }
        // the kitchen knows every food: the originals keep their order, then the pieces
        var keep = (kitchen.foods ?? new CookFood[0]).Where(x => x != null).ToList();
        foreach (var x in everyFood) if (!keep.Contains(x)) keep.Add(x);
        kitchen.foods = keep.ToArray();
        foreach (var x in keep) { x.kitchen = kitchen; UdonSharpEditorUtility.CopyProxyToUdon(x); }
        if (watch != null && newGhosts.Count > 0)
        {
            var list = (watch.all ?? new HeldGhost[0]).Where(h => h != null).ToList();
            int before = list.Count;
            foreach (var h in newGhosts) if (!list.Contains(h)) list.Add(h);
            watch.all = list.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch);
            log.Add("PickupGroundWatch +" + (list.Count - before) + " (" + list.Count + ")");
        }
        log.Add("food: " + rebuilt + " rebuilt, " + pieces + " piece pickups (" + made + " new), kitchen foods " + kitchen.foods.Length
                + " [" + string.Join(", ", byKind.Select(kv => kv.Key + " " + kv.Value)) + "]");
    }

    // per-form arrays, the box per form, materials flagged for the Cook Food shader
    static void SetForms(CookFood f, Spec s, List<GameObject> forms, bool piece, int chopsNeeded)
    {
        int n = forms.Count;
        int[] knife = (piece ? s.pKnife : s.knife), hand = (piece ? s.pHand : s.hand); bool[] spread = piece ? s.pSpread : s.spread;
        f.forms = forms.ToArray();
        f.knifeNext = Enumerable.Range(0, n).Select(i => i < knife.Length && knife[i] < n ? knife[i] : -1).ToArray();
        f.handNext = Enumerable.Range(0, n).Select(i => i < hand.Length && hand[i] < n ? hand[i] : -1).ToArray();
        f.spreadForm = Enumerable.Range(0, n).Select(i => i < spread.Length && spread[i]).ToArray();
        f.formHeight = new float[n]; f.boxCenter = new Vector3[n]; f.boxSize = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            var rs = forms[i].GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) continue;
            var b = LocalBounds(f.transform, rs);
            f.formHeight[i] = f.spreadForm[i] ? Mathf.Min(b.size.y, 0.02f) : Mathf.Min(b.size.y, 0.08f);
            f.boxCenter[i] = b.center; f.boxSize[i] = Vector3.Max(b.size, new Vector3(0.02f, 0.008f, 0.02f));
        }
        // a piece's unused whole form borrows its piece box
        for (int i = 0; i < n; i++) if (f.boxSize[i] == Vector3.zero && n > 1) { f.boxCenter[i] = f.boxCenter[1]; f.boxSize[i] = f.boxSize[1]; f.formHeight[i] = f.formHeight[1]; }
        int shown = piece ? 1 : 0;
        for (int i = 0; i < n; i++) forms[i].SetActive(!piece && i == shown);
        var bc = f.GetComponent<BoxCollider>();
        if (bc != null && shown < n) { bc.center = f.boxCenter[shown]; bc.size = f.boxSize[shown]; }
        f.cookShader = true; f.chopsNeeded = chopsNeeded; f.isBase = s.isBase;
    }

    // the hidden pickup for piece p of food f: found by name, or made like the food's own root
    static CookFood Sibling(CookFood f, Transform R, Spec s, int p, Vector3 at, CookKitchen kitchen, List<HeldGhost> ghosts, ref int made)
    {
        string name = f.name + " piece " + p;
        var existing = R.parent != null ? R.parent.Find(name) : null;
        GameObject g;
        if (existing != null) g = existing.gameObject;
        else
        {
            g = new GameObject(name); g.layer = R.gameObject.layer;
            g.transform.SetParent(R.parent, false);
            made++;
        }
        g.transform.SetPositionAndRotation(R.TransformPoint(at), R.rotation);
        var bc = R6Ens.Get<BoxCollider>(g);
        bc.isTrigger = false; bc.enabled = false;
        var rb = g.GetComponent<Rigidbody>();
        if (rb == null) { rb = g.AddComponent<Rigidbody>(); var orb = R.GetComponent<Rigidbody>(); if (orb != null) EditorUtility.CopySerialized(orb, rb); }
        rb.isKinematic = true;
        var pk = g.GetComponent<VRCPickup>();
        if (pk == null) { pk = g.AddComponent<VRCPickup>(); var opk = R.GetComponent<VRCPickup>(); if (opk != null) EditorUtility.CopySerialized(opk, pk); }
        pk.InteractionText = s.pieceLabel; pk.UseText = ""; pk.pickupable = false;
        var cf = g.GetComponent<CookFood>();
        if (cf == null) cf = g.AddUdonSharpComponent<CookFood>(); else UdonSharpEditorUtility.CopyUdonToProxy(cf);
        cf.kitchen = kitchen; cf.kind = f.kind; cf.rawColor = f.rawColor; cf.cookedColor = f.cookedColor; cf.speed = f.speed; cf.coalChar = f.coalChar;
        cf.alive = false; cf.form = 1; cf.cook = 0; cf.vesselIdx = -1; cf.baseIdx = -1; cf.chops = 0;
        cf.split = new CookFood[0]; cf.splitOffset = new Vector3[0]; cf.splitForm = 1;
        Backing(cf).SyncMethod = VRC.SDKBase.Networking.SyncType.Manual;
        var oh = R.GetComponent<HeldGhost>();
        var hg = g.GetComponent<HeldGhost>();
        if (oh != null)
        {
            UdonSharpEditorUtility.CopyUdonToProxy(oh);
            if (hg == null) hg = g.AddUdonSharpComponent<HeldGhost>(); else UdonSharpEditorUtility.CopyUdonToProxy(hg);
            hg.terrain = oh.terrain; hg.terrainMask = oh.terrainMask; hg.groundMask = oh.groundMask; hg.solid = new Collider[] { bc };
            UdonSharpEditorUtility.CopyProxyToUdon(hg);
            ghosts.Add(hg);
        }
        return cf;
    }

    // ================================================================================================= #14 board, knife
    static CookVessel FindVessel(CookKitchen kitchen, int kind, string name = null)
        => (kitchen.vessels ?? new CookVessel[0]).FirstOrDefault(v => v != null && v.kind == kind && (name == null || v.name == name));

    static void Board(CookKitchen kitchen)
    {
        int n = 0;
        foreach (var v in (kitchen.vessels ?? new CookVessel[0]).Where(v => v != null && v.kind == 3))
        {
            UdonSharpEditorUtility.CopyUdonToProxy(v);
            var bc = v.GetComponent<BoxCollider>();
            Vector3 size;
            if (bc != null) size = bc.size;
            else size = LocalBounds(v.transform, v.GetComponentsInChildren<Renderer>(true)).size;
            v.halfSize = new Vector2(size.x * 0.5f, size.z * 0.5f);
            UdonSharpEditorUtility.CopyProxyToUdon(v);
            n++;
            log.Add("board " + v.name + " half " + v.halfSize.ToString("F3"));
        }
        if (n == 0) log.Add("no cutting board vessel");
    }

    static void Knife(CookKitchen kitchen)
    {
        var knives = Object.FindObjectsOfType<CookKnife>(true);
        var clips = new[] { "chop_0", "chop_1", "chop_2" }.Select(c => AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Cooking/Audio/" + c + ".ogg")).Where(c => c != null).ToArray();
        foreach (var kn in knives)
        {
            UdonSharpEditorUtility.CopyUdonToProxy(kn);
            var box = kn.GetComponent<BoxCollider>();
            if (kn.blade != null && box != null)
            {
                // the blade: the knife's box from its middle out to the tip, along the axis the tip lies on
                var tip = kn.transform.InverseTransformPoint(kn.blade.position);
                int ax = Mathf.Abs(tip.x) >= Mathf.Abs(tip.y) && Mathf.Abs(tip.x) >= Mathf.Abs(tip.z) ? 0 : Mathf.Abs(tip.y) >= Mathf.Abs(tip.z) ? 1 : 2;
                Vector3 mn = box.center - box.size * 0.5f, mx = box.center + box.size * 0.5f;
                float t = tip[ax];
                if (t > 0) { mn[ax] = Mathf.Max(mn[ax], box.center[ax]); mx[ax] = Mathf.Min(mx[ax], t); }
                else { mx[ax] = Mathf.Min(mx[ax], box.center[ax]); mn[ax] = Mathf.Max(mn[ax], t); }
                kn.edgeMin = mn; kn.edgeMax = mx;
            }
            var a = kn.transform.Find("ChopAudio");
            if (a == null) { a = new GameObject("ChopAudio").transform; a.SetParent(kn.transform, false); }
            if (kn.blade != null) a.position = kn.blade.position;
            var src = R6Ens.Get<AudioSource>(a.gameObject);
            src.playOnAwake = false; src.loop = false; src.spatialBlend = 1f; src.volume = 0.9f;
            src.rolloffMode = AudioRolloffMode.Logarithmic; src.minDistance = 0.4f; src.maxDistance = 10f; src.dopplerLevel = 0f;
            kn.chopSource = src; kn.chopClips = clips;
            UdonSharpEditorUtility.CopyProxyToUdon(kn);
            log.Add("knife " + kn.name + " edge box " + kn.edgeMin.ToString("F3") + ".." + kn.edgeMax.ToString("F3") + ", " + clips.Length + " chop clips");
        }
    }

    // ================================================================================================= #20 #21 skillet
    static Material ParticleMat(string name, string from)
    {
        string path = MatDir + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        if (AssetDatabase.LoadAssetAtPath<Material>(from) != null && AssetDatabase.CopyAsset(from, path)) return AssetDatabase.LoadAssetAtPath<Material>(path);
        var sh = Shader.Find("Legacy Shaders/Particles/Alpha Blended") ?? Shader.Find("Particles/Standard Unlit");
        m = new Material(sh); m.mainTexture = AssetDatabase.GetBuiltinExtraResource<Texture2D>("Default-Particle.psd");
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    // a soft puff system (unlit, world space, starts stopped): CookVessel ramps its rate
    static ParticleSystem Puffs(Transform parent, string name, Vector3 localPos, Material mat, Color col, float life, float speed, float size0, float size1, int max, bool playing, float rate)
    {
        var t = parent.Find(name);
        if (t == null) { t = new GameObject(name).transform; t.SetParent(parent, false); }
        t.localPosition = localPos; t.localRotation = Quaternion.identity;
        var ps = R6Ens.Get<ParticleSystem>(t.gameObject);
        var main = ps.main;
        main.loop = true; main.playOnAwake = playing; main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.7f, life);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.6f, speed); main.startSize = new ParticleSystem.MinMaxCurve(size0, size1);
        main.startColor = col; main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = max;
        main.gravityModifier = -0.02f; main.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.28f);
        var em = ps.emission; em.enabled = true; em.rateOverTime = rate;
        var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Circle; sh.radius = 0.06f; sh.rotation = new Vector3(-90f, 0f, 0f);
        var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.5f, 1f, 1.6f));
        var cl = ps.colorOverLifetime; cl.enabled = true;
        var gr = new Gradient();
        gr.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                   new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0.6f, 0.6f), new GradientAlphaKey(0f, 1f) });
        cl.color = new ParticleSystem.MinMaxGradient(gr);
        var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-0.03f, 0.03f); vel.y = new ParticleSystem.MinMaxCurve(0.02f, 0.06f); vel.z = new ParticleSystem.MinMaxCurve(-0.03f, 0.03f);
        var pr = t.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = mat; pr.renderMode = ParticleSystemRenderMode.Billboard; pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; pr.receiveShadows = false;
        pr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; pr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        if (!playing) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        return ps;
    }

    static void Skillet(CookKitchen kitchen)
    {
        var steamMat = ParticleMat("Cook_steam", "Assets/CampfireTent/Generated/cf_p_steam.mat");
        var smokeMat = ParticleMat("Cook_smoke", "Assets/CampfireTent/Generated/cf_p_smoke.mat");
        foreach (var v in (kitchen.vessels ?? new CookVessel[0]).Where(v => v != null && v.kind == 0))
        {
            UdonSharpEditorUtility.CopyUdonToProxy(v);
            // #20: the pickup box is the handle only (the pan has no physics: it stays where it is let go)
            var bc = v.GetComponent<BoxCollider>();
            var lb = LocalBounds(v.transform, v.GetComponentsInChildren<MeshRenderer>(true).Where(r => v.riceMound == null || !r.transform.IsChildOf(v.riceMound)));
            if (bc != null && lb.size.sqrMagnitude > 0f)
            {
                int ax = lb.size.x >= lb.size.z ? 0 : 2, cr = 2 - ax;
                float rp = lb.size[cr] * 0.5f;                                   // the pan's radius
                bool plus = lb.max[ax] > -lb.min[ax];                            // the handle sticks out on the + side
                float from = plus ? rp * 0.92f : lb.min[ax], to = plus ? lb.max[ax] : -rp * 0.92f;
                var c = lb.center; var s = lb.size;
                c[ax] = (from + to) * 0.5f; s[ax] = Mathf.Abs(to - from);
                c[cr] = 0f; s[cr] = Mathf.Min(0.05f, lb.size[cr]);
                s.y = Mathf.Max(0.04f, lb.size.y);
                bc.center = c; bc.size = s;
                log.Add("skillet " + v.name + " grab box = handle " + c.ToString("F3") + " size " + s.ToString("F3") + " (pan r " + rp.ToString("F3") + ")");
            }
            // #21: steam while food in it heats, smoke when it burns
            var at = new Vector3(0f, v.surfaceY + 0.02f, 0f);
            v.steam = Puffs(v.transform, "Steam", at, steamMat, new Color(1f, 1f, 1f, 0.32f), 1.6f, 0.18f, 0.06f, 0.14f, 40, false, 1f);
            v.smoke = Puffs(v.transform, "Smoke", at, smokeMat, new Color(0.22f, 0.21f, 0.2f, 0.5f), 2.4f, 0.28f, 0.1f, 0.22f, 30, false, 1f);
            v.steamRate = 14f; v.smokeRate = 8f;
            UdonSharpEditorUtility.CopyProxyToUdon(v);
        }
    }

    // ================================================================================================= #19 rice cooker
    static void RiceCooker(CookKitchen kitchen)
    {
        var root = GameObject.Find("TableFood")?.transform.Find("RiceCooker") ?? GameObject.Find("RiceCooker")?.transform;
        if (root == null) { log.Add("no RiceCooker"); return; }
        var model = Enumerable.Range(0, root.childCount).Select(i => root.GetChild(i)).FirstOrDefault(t => t.name.StartsWith("ricecooker"));
        if (model == null) { log.Add("rice cooker model missing"); return; }
        Renderer Part(string p) => model.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name.StartsWith(p));
        var body = Part("cooker_body"); var rice = Part("cooker_rice");
        if (body == null || rice == null) { log.Add("rice cooker parts missing"); return; }
        // the model's own up (its rice sits above its body's middle) turned to the world's up, keeping its turn
        var upL = model.InverseTransformPoint(rice.transform.position) - model.InverseTransformPoint(body.transform.position);
        int ax = Mathf.Abs(upL.x) >= Mathf.Abs(upL.y) && Mathf.Abs(upL.x) >= Mathf.Abs(upL.z) ? 0 : Mathf.Abs(upL.y) >= Mathf.Abs(upL.z) ? 1 : 2;
        var axis = Vector3.zero; axis[ax] = Mathf.Sign(upL[ax]);
        var worldUp = model.TransformDirection(axis).normalized;
        bool already = Vector3.Angle(worldUp, Vector3.up) < 1f;
        if (!already) model.rotation = Quaternion.FromToRotation(worldUp, Vector3.up) * model.rotation;
        // stand the body's base centre on the spot (the root; measured from the meshes, in the root's frame)
        var bl = LocalBounds(root, new[] { body });
        model.position += root.TransformVector(-new Vector3(bl.center.x, bl.min.y, bl.center.z));
        bl = LocalBounds(root, new[] { body }); var rl = LocalBounds(root, new[] { rice });
        var top = root.Find("RiceTop");
        if (top == null) { top = new GameObject("RiceTop").transform; top.SetParent(root, false); }
        top.localPosition = new Vector3(rl.center.x, rl.max.y, rl.center.z); top.localRotation = Quaternion.identity;
        var box = root.Find("RiceCookerBox");
        if (box != null)
        {
            var bc = box.GetComponent<BoxCollider>();
            box.localPosition = Vector3.zero; box.localRotation = Quaternion.identity;
            bc.center = new Vector3(bl.center.x, rl.center.y * 0.5f, bl.center.z);
            bc.size = new Vector3(bl.size.x * 0.95f, Mathf.Max(0.02f, rl.center.y), bl.size.z * 0.95f);
        }
        foreach (var sp in Object.FindObjectsOfType<CookSpoon>(true))
        {
            UdonSharpEditorUtility.CopyUdonToProxy(sp);
            sp.cooker = top; sp.cookerRadius = Mathf.Min(rl.extents.x, rl.extents.z) * 0.95f;
            UdonSharpEditorUtility.CopyProxyToUdon(sp);
        }
        // a little steam off the warm rice (plays by itself, no script)
        var steamMat = ParticleMat("Cook_steam", "Assets/CampfireTent/Generated/cf_p_steam.mat");
        var ps = Puffs(root, "RiceSteam", root.InverseTransformPoint(top.position + Vector3.up * 0.01f), steamMat, new Color(1f, 1f, 1f, 0.18f), 1.8f, 0.1f, 0.04f, 0.09f, 12, true, 2.5f);
        var shp = ps.shape; shp.radius = Mathf.Min(rl.extents.x, rl.extents.z) * 0.7f;
        log.Add("rice cooker " + (already ? "already upright" : "stood upright") + ", body " + bl.size.ToString("F3") + ", rice top " + top.position.ToString("F3"));
    }

    // ================================================================================================= #16 cup noodles
    static void CupNoodles()
    {
        var ramen = GameObject.Find("PH_top_ramen");
        if (ramen == null) { log.Add("no PH_top_ramen"); return; }
        var pantryMat = GameObject.Find("PH_sriracha")?.GetComponentInChildren<Renderer>()?.sharedMaterial;
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(Dir + "pantry/pantry_cupnoodles.fbx");
        if (src == null) { log.Add("no cup noodles model"); return; }
        var fwd = GameObject.Find("PicnicTableTop") != null ? GameObject.Find("PicnicTableTop").transform.forward : ramen.transform.forward;
        fwd.y = 0; fwd.Normalize();
        // the stand the packs were on: their lowest point
        var rends = ramen.GetComponentsInChildren<Renderer>(true);
        float floorY = rends.Length > 0 ? rends.Min(r => r.bounds.min.y) : ramen.transform.position.y;
        var basePos = new Vector3(ramen.transform.position.x, floorY, ramen.transform.position.z);
        var made = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            GameObject g = i == 0 ? ramen : GameObject.Find("PH_cup_noodles_" + (i + 1));
            if (g == null)
            {
                g = new GameObject("PH_cup_noodles_" + (i + 1)); g.layer = ramen.layer;
                g.transform.SetParent(ramen.transform.parent, false);
                var rb = g.AddComponent<Rigidbody>(); EditorUtility.CopySerialized(ramen.GetComponent<Rigidbody>(), rb);
                g.AddComponent<BoxCollider>();
                var pk = g.AddComponent<VRCPickup>(); EditorUtility.CopySerialized(ramen.GetComponent<VRCPickup>(), pk);
                g.AddComponent<VRCObjectSync>();
                var oh = ramen.GetComponent<HeldGhost>();
                if (oh != null)
                {
                    UdonSharpEditorUtility.CopyUdonToProxy(oh);
                    var hg = g.AddUdonSharpComponent<HeldGhost>();
                    hg.terrain = oh.terrain; hg.terrainMask = oh.terrainMask; hg.groundMask = oh.groundMask; hg.solid = new Collider[] { g.GetComponent<BoxCollider>() };
                    UdonSharpEditorUtility.CopyProxyToUdon(hg);
                    var watch = GameObject.Find("PickupGroundWatch")?.GetComponent<HeldGhost>();
                    if (watch != null)
                    {
                        UdonSharpEditorUtility.CopyUdonToProxy(watch);
                        if (watch.all == null || !watch.all.Contains(hg)) { watch.all = (watch.all ?? new HeldGhost[0]).Concat(new[] { hg }).ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch); }
                    }
                }
            }
            // the cup: the model (its own root rotation kept), 9.5 cm tall, standing on the old packs' base
            g.transform.SetPositionAndRotation(basePos + fwd * (0.105f * i), Quaternion.Euler(0, ramen.transform.eulerAngles.y + 20f * i, 0));
            foreach (var t in Enumerable.Range(0, g.transform.childCount).Select(k => g.transform.GetChild(k)).ToList()) Object.DestroyImmediate(t.gameObject);
            var cup = (GameObject)Object.Instantiate(src); cup.name = "cup_noodles";
            foreach (var c in cup.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            cup.transform.SetParent(g.transform, false);
            cup.transform.localPosition = Vector3.zero; cup.transform.localRotation = src.transform.localRotation; cup.transform.localScale = src.transform.localScale;
            var lb = LocalBounds(g.transform, cup.GetComponentsInChildren<Renderer>(true));
            cup.transform.localScale *= 0.095f / Mathf.Max(lb.size.y, 1e-4f);
            lb = LocalBounds(g.transform, cup.GetComponentsInChildren<Renderer>(true));
            cup.transform.localPosition -= new Vector3(lb.center.x, lb.min.y, lb.center.z);
            lb = LocalBounds(g.transform, cup.GetComponentsInChildren<Renderer>(true));
            foreach (var r in cup.GetComponentsInChildren<Renderer>(true))
            {
                if (pantryMat != null) r.sharedMaterials = Enumerable.Repeat(pantryMat, r.sharedMaterials.Length).ToArray();
                r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            }
            var bc = g.GetComponent<BoxCollider>(); bc.center = lb.center; bc.size = lb.size;
            g.GetComponent<VRCPickup>().InteractionText = "Cup noodles";
            made.Add(g.name);
        }
        log.Add("cup noodles: " + string.Join(", ", made) + (pantryMat != null ? "" : " (no pantry material found!)"));
    }

    // ================================================================================================= #18 lantern
    static void Lantern()
    {
        var table = new Vector3(-78.5f, 3.06f, -2.5f);
        var top = GameObject.Find("PicnicTableTop"); if (top != null) table = top.transform.position;
        var hits = Object.FindObjectsOfType<Transform>(true).Where(t => t.name == "wooden_lantern_01" && t.GetComponent<LODGroup>() != null
                    && Vector3.Distance(new Vector3(t.position.x, 0, t.position.z), new Vector3(table.x, 0, table.z)) < 1.6f && Mathf.Abs(t.position.y - table.y) < 0.4f).ToList();
        foreach (var t in hits) Object.DestroyImmediate(t.gameObject);
        log.Add("big table lantern removed: " + hits.Count);
    }

    // ================================================================================================= #25 tables
    static void Tables()
    {
        int n = 0;
        // the camp's picnic table (a ForestFloor LOD prop): its food-top box deeper, and the whole table as a mesh collider
        var top = GameObject.Find("PicnicTableTop");
        if (top != null)
        {
            var bc = top.GetComponent<BoxCollider>();
            if (bc != null && bc.size.y < 0.1f)
            {
                float topY = bc.center.y + bc.size.y * 0.5f;   // where the food stands: kept
                bc.size = new Vector3(bc.size.x, 0.12f, bc.size.z); bc.center = new Vector3(bc.center.x, topY - 0.06f, bc.center.z);
            }
            top.layer = Walkthrough;
            var lod = Object.FindObjectsOfType<LODGroup>(true).Where(l => l.name == "wooden_picnic_table")
                        .OrderBy(l => Vector3.Distance(new Vector3(l.transform.position.x, 0, l.transform.position.z), new Vector3(top.transform.position.x, 0, top.transform.position.z))).FirstOrDefault();
            if (lod != null && Vector3.Distance(new Vector3(lod.transform.position.x, 0, lod.transform.position.z), new Vector3(top.transform.position.x, 0, top.transform.position.z)) < 1.5f)
                n += TableMesh(lod.transform, top.transform);
        }
        // the cooking kit's table
        var kit = GameObject.Find("CookingKit")?.transform.Find("Table");
        if (kit != null) n += TableMesh(kit, kit);
        log.Add("table mesh colliders " + n);
    }

    // a non-convex mesh collider of the table's lowest-detail mesh, on Walkthrough, in a child of `host`
    static int TableMesh(Transform tableRoot, Transform host)
    {
        var mfs = tableRoot.GetComponentsInChildren<MeshFilter>(true).Where(m => m.sharedMesh != null && m.name != "TableCollider")
                    .OrderBy(m => Enumerable.Range(0, m.sharedMesh.subMeshCount).Sum(i => (long)m.sharedMesh.GetIndexCount(i))).ToList();
        if (mfs.Count == 0) return 0;
        var mf = mfs[0];
        var t = host.Find("TableCollider");
        if (t == null) { t = new GameObject("TableCollider").transform; t.SetParent(host, false); }
        t.SetPositionAndRotation(mf.transform.position, mf.transform.rotation);
        t.localScale = Vector3.one;
        var ls = mf.transform.lossyScale; var ps = host.lossyScale;
        t.localScale = new Vector3(ls.x / ps.x, ls.y / ps.y, ls.z / ps.z);
        t.gameObject.layer = Walkthrough;
        GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
        var mc = R6Ens.Get<MeshCollider>(t.gameObject);
        mc.sharedMesh = mf.sharedMesh; mc.convex = false;
        return 1;
    }
}

static class R6CookExt
{
    public static float MaxComponent(this Vector3 v) => Mathf.Max(v.x, Mathf.Max(v.y, v.z));
}
