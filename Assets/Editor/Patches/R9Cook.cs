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

// Cooking notes from Cor's 12-03 09:29 VR test (triage #17-#22, #24, #26, #27), applied IN PLACE to the open scene
// (Assets/Campsite/TestForestVRC.unity). Idempotent: run it twice and nothing doubles. It does not save the scene.
// Run it AFTER R9Pantry (that one removes the egg carton from kitchen.vessels, remapping indices, and adds the pot,
// the sardines and the non-wood bowls: this one only appends to the arrays, and gives every bowl, theirs too, its ramen).
//   #18 #24  tomatoes and chicken breasts get their cut forms rebuilt from the new tomato_cut / chicken_cut models:
//            4 round tomato slices, 5 chicken slices (2 new piece pickups per breast), each diced in one flat layer
//   #26      every CookFood gets its form names (Potato / Potato slice / Diced potato ...) and cook words (Cooked,
//            Fried, Toasted, Wilted, Burnt ...); greens and mushrooms wilt; bread slices spread diced bits (#21)
//   #19      the cutting board's top (surfaceY) measured from its mesh (the code change does the rest)
//   #27      the skillet's grab box measured from the pan's own vertices (the bowl found by its width, the box from
//            2.5 cm past the rim to the handle's end) and its VR reach cut to 12 cm (CookVessel.vrProximity)
//   #20      the rice cooker re-made from the fixed model (rice and panel faced inward: see-through, buttons inside),
//            turned so its panel faces the nearest bench, the rice spoon standing in the rice with its handle out
//   #17      (R9Ramen.Cups) the three cup noodles become CookVessels (kind 5): lid on / peeled, noodles and broth inside, the
//            VRCObjectSync replaced by the vessel's own sync; every bowl gets a hidden ramen (noodles + broth)
//   #22      (textures, shader and code: nothing here but the importer sizes)
public static class R9Cook
{
    const string Dir = "Assets/Cooking/Models/food/", Kiri = "Assets/Campsite/Kiri/", MatDir = "Assets/Cooking/Materials/";
    static List<string> log;

    public static string Apply()
    {
        log = new List<string>();
        mats.Clear();
        var scene = EditorSceneManager.GetActiveScene();
        var kitchen = Object.FindObjectsOfType<CookKitchen>(true).OrderBy(k => k.transform.root.name == "CookingKit" ? 0 : 1).FirstOrDefault();
        if (kitchen == null) return "[R9Cook] no CookKitchen in the open scene: nothing done";
        if (Shader.Find("Campsite/Cook Food") == null || Shader.Find("Campsite/Prop Fade") == null) return "[R9Cook] shader Campsite/Cook Food or Campsite/Prop Fade missing: nothing done";
        UdonSharpEditorUtility.CopyUdonToProxy(kitchen);
        foreach (var t in Object.FindObjectsOfType<Transform>(true).Where(t => t != null && t.name == "_r9cook_tmp" && t.parent == null).ToList()) Object.DestroyImmediate(t.gameObject);

        Importers();
        Foods(kitchen);
        Names(kitchen);
        Board(kitchen);
        Skillet(kitchen);
        RiceCooker();
        Cups(kitchen);
        Bowls(kitchen);
        UdonSharpEditorUtility.CopyProxyToUdon(kitchen);
        EditorUtility.SetDirty(kitchen);

        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(scene);
        return "[R9Cook] " + string.Join("; ", log);
    }

    // ================================================================================================= assets
    static void Importers()
    {
        void Size(string path, int max)
        {
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) return;
            if (ti.maxTextureSize != max) { ti.maxTextureSize = max; ti.SaveAndReimport(); }
        }
        Size(Dir + "ramen/ramen_albedo.png", 512);
        Size(Dir + "tomato/tomato_cut_albedo.png", 1024);
        Size(Dir + "ricecooker/ricecooker_albedo.png", 1024);
        if (Directory.Exists(Dir + "cooked")) foreach (var p in Directory.GetFiles(Dir + "cooked", "*_cooked.png")) Size(p.Replace('\\', '/'), 1024);
    }

    static Texture2D Tex(string path, bool normal)
    {
        if (path == null || !File.Exists(path)) return null;
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti != null && normal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // FBX material slot -> its Campsite/Cook Food material (R6Cook.Mat: same names, so the same assets)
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
        else if (slot.StartsWith("cut_")) { food = slot.Substring(4); raw = Dir + food + "/" + food + "_cut_albedo.png"; cooked = Dir + "cooked/" + food + "_cut_cooked.png"; }
        else if (slot == "mince") { food = "patty"; raw = "Assets/Cooking/Models/beef/mince_detail.jpg"; cooked = Dir + "cooked/mince_cooked.png"; }
        else { food = slot; raw = Dir + slot + "/" + slot + "_albedo.png"; normal = Dir + slot + "/" + slot + "_normal.png"; cooked = Dir + "cooked/" + slot + "_cooked.png"; }
        if (!File.Exists(cooked)) { log.Add("no cooked texture for " + slot); cooked = raw; }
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

    // a Campsite/Prop Fade material (Light Volumes) for the ramen
    static Material FadeMat(string name, string tex, float gloss)
    {
        string path = MatDir + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Campsite/Prop Fade")); AssetDatabase.CreateAsset(m, path); }
        m.shader = Shader.Find("Campsite/Prop Fade");
        m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(tex));
        m.SetColor("_Color", Color.white); m.SetFloat("_Glossiness", gloss); m.SetFloat("_Metallic", 0f);
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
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

    static float MaxC(Vector3 v) => Mathf.Max(v.x, Mathf.Max(v.y, v.z));

    static Transform Child(Transform root, string name) => root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t != root && t.name == name);

    static GameObject Inst(string fbx, Transform parent)
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(Dir + fbx + ".fbx");
        if (src == null) throw new System.Exception("[R9Cook] missing model " + Dir + fbx + ".fbx");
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

    static void Plain(Renderer r, Material m)
    {
        r.sharedMaterials = Enumerable.Repeat(m, r.sharedMaterials.Length).ToArray();
        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        GameObjectUtility.SetStaticEditorFlags(r.gameObject, 0);
    }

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

    // ================================================================================================= #18 #24 tomato, chicken
    class Spec { public string whole, cut, pieceLabel; public int[] knife, hand; public bool[] spread; }
    static readonly Dictionary<string, Spec> Specs = new Dictionary<string, Spec>
    {
        { "tomato",  new Spec { whole = "tomato/tomato",   cut = "tomato/tomato_cut",   pieceLabel = "Tomato slice",  knife = new[] { 1, 2, -1 }, hand = new[] { -1, -1, -1 }, spread = new[] { false, false, true } } },
        { "chicken", new Spec { whole = "chicken/chicken", cut = "chicken/chicken_cut", pieceLabel = "Chicken slice", knife = new[] { 1, 2, -1 }, hand = new[] { -1, -1, -1 }, spread = new[] { false, false, true } } },
    };

    static void Foods(CookKitchen kitchen)
    {
        var table = GameObject.Find("TableFood");
        if (table == null) { log.Add("no TableFood"); return; }
        var all = table.GetComponentsInChildren<CookFood>(true).ToList();
        foreach (var f in all) UdonSharpEditorUtility.CopyUdonToProxy(f);
        var watch = GameObject.Find("PickupGroundWatch")?.GetComponent<HeldGhost>();
        if (watch != null) UdonSharpEditorUtility.CopyUdonToProxy(watch);
        var newGhosts = new List<HeldGhost>(); var everyFood = new List<CookFood>();
        int rebuilt = 0, pieces = 0, made = 0, chopAlt = 0;
        foreach (var f in all.Where(f => !f.name.Contains(" piece ") && Specs.ContainsKey(f.kind)))
        {
            var s = Specs[f.kind]; var R = f.transform;
            var oldWhole = R.Find("Form0");
            float size = oldWhole != null ? MaxC(LocalBounds(R, oldWhole.GetComponentsInChildren<Renderer>(true)).size) : 0f;
            if (size < 0.01f) { log.Add(f.name + ": no whole form to measure, skipped"); continue; }
            var tmp = new GameObject("_r9cook_tmp").transform; tmp.SetPositionAndRotation(R.position, R.rotation);
            var whole = Inst(s.whole, tmp);
            var w0 = Child(whole.transform, "Form0") ?? whole.transform;
            var b0 = LocalBounds(tmp, w0.GetComponentsInChildren<Renderer>(true));
            float k = size / Mathf.Max(MaxC(b0.size), 1e-4f);
            whole.transform.localScale *= k;
            b0 = LocalBounds(tmp, w0.GetComponentsInChildren<Renderer>(true));
            var shift = new Vector3(b0.center.x, b0.min.y, b0.center.z);
            whole.transform.localPosition -= shift;
            var cut = Inst(s.cut, tmp); cut.transform.localScale *= k; cut.transform.localPosition -= shift;

            ClearForms(R);
            var formList = new List<GameObject>(); var siblings = new List<CookFood>(); var offsets = new List<Vector3>();
            int nP = 0; while (Child(cut.transform, "P" + nP) != null) nP++;
            formList.Add(Form(R, "Form0", w0, tmp, Vector3.zero));
            for (int p = 0; p < nP; p++)
            {
                var P = Child(cut.transform, "P" + p); var D = Child(cut.transform, "D" + p);
                var pb = LocalBounds(tmp, P.GetComponentsInChildren<Renderer>(true));
                var at = new Vector3(pb.center.x, pb.min.y, pb.center.z);
                offsets.Add(at);
                Transform owner; CookFood pf;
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
                    everyFood.Add(pf); pieces++;
                }
            }
            Object.DestroyImmediate(tmp.gameObject);
            // a sibling left from an earlier cut with more pieces stays hidden and out of the split
            SetForms(f, s, formList, false, (chopAlt++ % 2 == 0) ? 3 : 4);
            f.split = siblings.ToArray(); f.splitForm = 1; f.splitOffset = offsets.ToArray();
            f.alive = true; f.form = 0; f.chops = 0; f.baseIdx = -1;
            Backing(f).SyncMethod = VRC.SDKBase.Networking.SyncType.Manual;
            UdonSharpEditorUtility.CopyProxyToUdon(f);
            rebuilt++;
        }
        var keep = (kitchen.foods ?? new CookFood[0]).Where(x => x != null).ToList();
        int before = keep.Count;
        foreach (var x in everyFood) if (!keep.Contains(x)) keep.Add(x);
        kitchen.foods = keep.ToArray();
        foreach (var x in everyFood) { x.kitchen = kitchen; UdonSharpEditorUtility.CopyProxyToUdon(x); }
        if (watch != null && newGhosts.Count > 0)
        {
            var list = (watch.all ?? new HeldGhost[0]).Where(h => h != null).ToList(); int b = list.Count;
            foreach (var h in newGhosts) if (!list.Contains(h)) list.Add(h);
            watch.all = list.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch);
            log.Add("PickupGroundWatch +" + (list.Count - b));
        }
        log.Add("tomato/chicken: " + rebuilt + " rebuilt, " + pieces + " piece pickups (" + made + " new), kitchen foods " + before + " -> " + kitchen.foods.Length);
    }

    static void SetForms(CookFood f, Spec s, List<GameObject> forms, bool piece, int chopsNeeded)
    {
        int n = forms.Count;
        int[] knife = s.knife, hand = s.hand; bool[] spread = s.spread;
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
        for (int i = 0; i < n; i++) if (f.boxSize[i] == Vector3.zero && n > 1) { f.boxCenter[i] = f.boxCenter[1]; f.boxSize[i] = f.boxSize[1]; f.formHeight[i] = f.formHeight[1]; }
        int shown = piece ? 1 : 0;
        for (int i = 0; i < n; i++) forms[i].SetActive(!piece && i == shown);
        var bc = f.GetComponent<BoxCollider>();
        if (bc != null && shown < n) { bc.center = f.boxCenter[shown]; bc.size = f.boxSize[shown]; }
        f.cookShader = true; f.chopsNeeded = chopsNeeded;
    }

    static CookFood Sibling(CookFood f, Transform R, Spec s, int p, Vector3 at, CookKitchen kitchen, List<HeldGhost> ghosts, ref int made)
    {
        string name = f.name + " piece " + p;
        var existing = R.parent != null ? R.parent.Find(name) : null;
        GameObject g;
        if (existing != null) g = existing.gameObject;
        else { g = new GameObject(name); g.layer = R.gameObject.layer; g.transform.SetParent(R.parent, false); made++; }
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

    // ================================================================================================= #26 #21 #22 names, spread, wilt
    // kind -> names of forms 0, 1, 2 (a piece's form 0 is never shown), the 4 cook words, wilt
    static readonly Dictionary<string, (string[] names, string[] words, float wilt)> Words = new Dictionary<string, (string[], string[], float)>
    {
        { "potato",     (new[] { "Potato", "Potato slice", "Diced potato" },          new[] { "", "Cooked ", "Fried ", "Burnt " }, 0f) },
        { "tomato",     (new[] { "Tomato", "Tomato slice", "Diced tomato" },          new[] { "", "Cooked ", "Roasted ", "Burnt " }, 0.12f) },
        { "mushroom",   (new[] { "Mushroom", "Mushroom slice", "Diced mushroom" },    new[] { "", "Cooked ", "Fried ", "Burnt " }, 0.25f) },
        { "chicken",    (new[] { "Chicken breast", "Chicken slice", "Diced chicken" },new[] { "", "Cooked ", "Seared ", "Burnt " }, 0f) },
        { "lettuce",    (new[] { "Lettuce", "Lettuce leaf", "Shredded lettuce" },     new[] { "", "Wilted ", "Wilted ", "Burnt " }, 0.5f) },
        { "corn",       (new[] { "Corn on the cob", "Corn cob", "Corn kernels" },     new[] { "", "Cooked ", "Roasted ", "Charred " }, 0f) },
        { "breadslice", (new[] { "Bread slice", "Half slice", "Half slice" },         new[] { "", "Toasted ", "Toasted ", "Burnt " }, 0f) },
        { "egg",        (new[] { "Egg", "Egg", "Egg" },                               new[] { "", "Fried ", "Fried ", "Burnt " }, 0f) },
        { "patty",      (new[] { "Burger patty", "Burger patty", "Burger patty" },    new[] { "", "Cooked ", "Seared ", "Burnt " }, 0f) },
    };

    static void Names(CookKitchen kitchen)
    {
        int named = 0, skipped = 0, bases = 0;
        foreach (var f in Object.FindObjectsOfType<CookFood>(true))
        {
            UdonSharpEditorUtility.CopyUdonToProxy(f);
            if (f.kind == null || !Words.TryGetValue(f.kind, out var w)) { skipped++; continue; }
            int n = f.forms != null ? f.forms.Length : 0;
            var names = Enumerable.Range(0, n).Select(i => w.names[Mathf.Min(i, w.names.Length - 1)]).ToArray();
            // corn: the ear's own piece is the bare cob, the other piece is the kernels cut off it
            if (f.kind == "corn" && n > 1) names[1] = f.name.Contains(" piece ") ? "Corn kernels" : "Corn cob";
            f.formNames = names; f.cookWords = w.words; f.wilt = w.wilt;
            if (f.isBase && n > 0)
            {
                var rs = f.forms[0].GetComponentsInChildren<Renderer>(true);
                var b = LocalBounds(f.transform, rs);
                if (b.size.sqrMagnitude > 0f) f.spreadRadius = Mathf.Clamp(Mathf.Min(b.size.x, b.size.z) * 0.36f, 0.02f, 0.05f);
                bases++;
            }
            var pk = f.GetComponent<VRCPickup>();
            if (pk != null && n > 0) { int shown = f.name.Contains(" piece ") ? 1 : Mathf.Clamp(f.form, 0, n - 1); pk.InteractionText = names[Mathf.Min(shown, n - 1)]; }
            UdonSharpEditorUtility.CopyProxyToUdon(f);
            EditorUtility.SetDirty(f);
            named++;
        }
        log.Add("names: " + named + " foods (" + skipped + " of other kinds left), " + bases + " bread bases");
    }

    // ================================================================================================= #19 board
    static void Board(CookKitchen kitchen)
    {
        foreach (var v in (kitchen.vessels ?? new CookVessel[0]).Where(v => v != null && v.kind == 3))
        {
            UdonSharpEditorUtility.CopyUdonToProxy(v);
            var lb = LocalBounds(v.transform, v.GetComponentsInChildren<MeshRenderer>(true));
            float before = v.surfaceY;
            if (lb.size.sqrMagnitude > 0f) v.surfaceY = lb.max.y;
            UdonSharpEditorUtility.CopyProxyToUdon(v);
            log.Add("board " + v.name + " top " + before.ToString("F4") + " -> " + v.surfaceY.ToString("F4"));
        }
    }

    // ================================================================================================= #27 skillet
    static void Skillet(CookKitchen kitchen)
    {
        // the skillet only (R9Pantry's "Cooking pot" is kind 0 too, and keeps its own grab)
        foreach (var v in (kitchen.vessels ?? new CookVessel[0]).Where(v => v != null && v.kind == 0 && v.name.IndexOf("pot", System.StringComparison.OrdinalIgnoreCase) < 0))
        {
            UdonSharpEditorUtility.CopyUdonToProxy(v);
            var bc = v.GetComponent<BoxCollider>();
            // every vertex of the pan in the skillet's frame
            var pts = new List<Vector3>();
            foreach (var mf in v.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || (v.riceMound != null && mf.transform.IsChildOf(v.riceMound))) continue;
                foreach (var p in mf.sharedMesh.vertices) pts.Add(v.transform.InverseTransformPoint(mf.transform.TransformPoint(p)));
            }
            if (bc == null || pts.Count < 10) { log.Add("skillet " + v.name + ": no box or no vertices"); continue; }
            var mn = pts.Aggregate(Vector3.Min); var mx = pts.Aggregate(Vector3.Max);
            int ax = (mx.x - mn.x) >= (mx.z - mn.z) ? 0 : 2, cr = 2 - ax;
            // the pan's width across, in 60 slices along its length: the bowl is where it is wide
            const int N = 60; var wmin = Enumerable.Repeat(float.MaxValue, N).ToArray(); var wmax = Enumerable.Repeat(float.MinValue, N).ToArray();
            float L = mx[ax] - mn[ax];
            foreach (var p in pts) { int i = Mathf.Clamp((int)((p[ax] - mn[ax]) / L * N), 0, N - 1); wmin[i] = Mathf.Min(wmin[i], p[cr]); wmax[i] = Mathf.Max(wmax[i], p[cr]); }
            float wide = Enumerable.Range(0, N).Where(i => wmax[i] > wmin[i]).Max(i => wmax[i] - wmin[i]);
            var bowl = Enumerable.Range(0, N).Where(i => wmax[i] > wmin[i] && wmax[i] - wmin[i] > wide * 0.2f).ToList();
            float b0 = mn[ax] + bowl.Min() * L / N, b1 = mn[ax] + (bowl.Max() + 1) * L / N;
            bool plus = (mx[ax] - b1) > (b0 - mn[ax]);                         // the handle sticks out on the + side
            float from = plus ? b1 + 0.025f : mn[ax], to = plus ? mx[ax] : b0 - 0.025f;
            var handle = pts.Where(p => p[ax] >= Mathf.Min(from, to) && p[ax] <= Mathf.Max(from, to)).ToList();
            if (handle.Count < 4 || Mathf.Abs(to - from) < 0.05f) { log.Add("skillet " + v.name + ": handle not found (bowl " + b0.ToString("F3") + ".." + b1.ToString("F3") + " of " + mn[ax].ToString("F3") + ".." + mx[ax].ToString("F3") + ")"); continue; }
            var hmn = handle.Aggregate(Vector3.Min); var hmx = handle.Aggregate(Vector3.Max);
            var c = (hmn + hmx) * 0.5f; var s = hmx - hmn;
            c[ax] = (from + to) * 0.5f; s[ax] = Mathf.Abs(to - from);
            s[cr] = Mathf.Max(0.04f, s[cr] + 0.02f); s.y = Mathf.Max(0.04f, s.y + 0.02f);
            bc.center = c; bc.size = s;
            v.vrProximity = 0.12f;
            UdonSharpEditorUtility.CopyProxyToUdon(v);
            EditorUtility.SetDirty(bc);
            log.Add("skillet " + v.name + " bowl " + b0.ToString("F3") + ".." + b1.ToString("F3") + " (" + (b1 - b0).ToString("F3") + " wide), grab box = handle " + c.ToString("F3") + " size " + s.ToString("F3") + ", VR reach 0.12");
        }
    }

    // ================================================================================================= #20 rice cooker
    static void RiceCooker()
    {
        var root = GameObject.Find("TableFood")?.transform.Find("RiceCooker") ?? GameObject.Find("RiceCooker")?.transform;
        if (root == null) { log.Add("no RiceCooker"); return; }
        var old = Enumerable.Range(0, root.childCount).Select(i => root.GetChild(i)).FirstOrDefault(t => t.name.StartsWith("ricecooker"));
        // the materials the old parts had (Food_ricecooker, Food_rice), by part name
        var keepMats = new Dictionary<string, Material[]>();
        Vector3 scale = Vector3.one;
        if (old != null)
        {
            foreach (var r in old.GetComponentsInChildren<Renderer>(true)) keepMats[r.name] = r.sharedMaterials;
            var src0 = AssetDatabase.LoadAssetAtPath<GameObject>(Dir + "ricecooker/ricecooker.fbx");
            if (src0 != null) scale = new Vector3(old.localScale.x / src0.transform.localScale.x, old.localScale.y / src0.transform.localScale.y, old.localScale.z / src0.transform.localScale.z);
            Object.DestroyImmediate(old.gameObject);
        }
        var fallback = AssetDatabase.LoadAssetAtPath<Material>("Assets/Cooking/Materials/Food_ricecooker.mat");
        var riceMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Cooking/Materials/Food_rice.mat");
        var model = Inst("ricecooker/ricecooker", root).transform; model.name = "ricecooker(Clone)";
        model.localScale = Vector3.Scale(model.localScale, scale);
        foreach (var r in model.GetComponentsInChildren<Renderer>(true))
        {
            Material[] ms = keepMats.TryGetValue(r.name, out var k) ? k : new[] { r.name == "cooker_rice" ? (riceMat ?? fallback) : fallback };
            if (ms.Length == 0 || ms[0] == null) ms = new[] { fallback };
            Plain(r, ms[0]);
            r.gameObject.layer = root.gameObject.layer;
        }
        Renderer Part(string p) => model.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name.StartsWith(p));
        var body = Part("cooker_body"); var rice = Part("cooker_rice"); var panel = Part("cooker_panel");
        if (body == null || rice == null || panel == null) { log.Add("rice cooker parts missing"); return; }
        // upright: the model's own up (its rice above its body's middle) turned to the world's up (R6Cook #19)
        var upL = model.InverseTransformPoint(rice.transform.position) - model.InverseTransformPoint(body.transform.position);
        int ax = Mathf.Abs(upL.x) >= Mathf.Abs(upL.y) && Mathf.Abs(upL.x) >= Mathf.Abs(upL.z) ? 0 : Mathf.Abs(upL.y) >= Mathf.Abs(upL.z) ? 1 : 2;
        var axis = Vector3.zero; axis[ax] = Mathf.Sign(upL[ax]);
        var worldUp = model.TransformDirection(axis).normalized;
        if (Vector3.Angle(worldUp, Vector3.up) > 0.5f) model.rotation = Quaternion.FromToRotation(worldUp, Vector3.up) * model.rotation;
        // its panel toward the nearest bench: the picnic table's long side the cooker is on
        var front = panel.bounds.center - body.bounds.center; front.y = 0;
        var top = GameObject.Find("PicnicTableTop");
        Vector3 want = front;
        if (top != null)
        {
            var tb = top.GetComponent<BoxCollider>();
            Vector3 sz = tb != null ? Vector3.Scale(tb.size, top.transform.lossyScale) : Vector3.one;
            Vector3 across = sz.x < sz.z ? top.transform.right : top.transform.forward;      // the table's short axis
            across.y = 0; across.Normalize();
            var tc = tb != null ? top.transform.TransformPoint(tb.center) : top.transform.position;
            float side = Vector3.Dot(root.position - tc, across);
            want = across * (side >= 0 ? 1f : -1f);
        }
        if (front.sqrMagnitude > 1e-6f && want.sqrMagnitude > 1e-6f)
        {
            float ang = Vector3.SignedAngle(front, want, Vector3.up);
            model.RotateAround(body.bounds.center, Vector3.up, ang);
        }
        // the body's base centre on the root
        var bl = LocalBounds(root, new[] { body });
        model.position += root.TransformVector(-new Vector3(bl.center.x, bl.min.y, bl.center.z));
        bl = LocalBounds(root, new[] { body }); var rl = LocalBounds(root, new[] { rice });
        var riceTop = root.Find("RiceTop");
        if (riceTop == null) { riceTop = new GameObject("RiceTop").transform; riceTop.SetParent(root, false); }
        riceTop.localPosition = new Vector3(rl.center.x, rl.max.y, rl.center.z); riceTop.localRotation = Quaternion.identity;
        var box = root.Find("RiceCookerBox");
        if (box != null)
        {
            var bc = box.GetComponent<BoxCollider>();
            box.localPosition = Vector3.zero; box.localRotation = Quaternion.identity;
            bc.center = new Vector3(bl.center.x, rl.center.y * 0.5f, bl.center.z);
            bc.size = new Vector3(bl.size.x * 0.95f, Mathf.Max(0.02f, rl.center.y), bl.size.z * 0.95f);
        }
        var steam = root.Find("RiceSteam");
        if (steam != null) steam.position = riceTop.position + Vector3.up * 0.01f;
        // the spoon stands in the rice, its handle leaning out over the front rim: plain to see what it is for
        int spoons = 0;
        foreach (var sp in Object.FindObjectsOfType<CookSpoon>(true))
        {
            UdonSharpEditorUtility.CopyUdonToProxy(sp);
            sp.cooker = riceTop; sp.cookerRadius = Mathf.Min(rl.extents.x, rl.extents.z) * 0.95f;
            if (sp.head != null && Vector3.Distance(sp.transform.position, root.position) < 1.5f)
            {
                var spMesh = sp.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(m => m.sharedMesh != null && !m.transform.IsChildOf(sp.head));
                if (spMesh != null)
                {
                    var headL = sp.transform.InverseTransformPoint(sp.head.position);
                    Vector3 tipL = headL; float far = -1f;   // (edit mode reads any mesh's vertices; no importer change)
                    foreach (var p in spMesh.sharedMesh.vertices)
                    {
                        var q = sp.transform.InverseTransformPoint(spMesh.transform.TransformPoint(p));
                        float d = (q - headL).sqrMagnitude; if (d > far) { far = d; tipL = q; }
                    }
                    if (far < 0.01f) { log.Add("spoon " + sp.name + ": no vertices read, left where it is"); UdonSharpEditorUtility.CopyProxyToUdon(sp); continue; }
                    var A = (tipL - headL).normalized; var U = Vector3.up;
                    var fw = want.sqrMagnitude > 1e-6f ? want.normalized : Vector3.forward;
                    var D = (fw * 0.55f + Vector3.up * 0.84f).normalized;
                    var rot = Quaternion.LookRotation(D, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(A, U));
                    sp.transform.rotation = rot;
                    var target = riceTop.position + Vector3.up * 0.012f - fw * 0.02f;
                    sp.transform.position += target - sp.head.position;
                    var rb = sp.GetComponent<Rigidbody>(); if (rb != null) rb.isKinematic = true;
                    var pk = sp.GetComponent<VRCPickup>(); if (pk != null) pk.InteractionText = "Rice spoon";
                    spoons++;
                }
            }
            UdonSharpEditorUtility.CopyProxyToUdon(sp);
        }
        log.Add("rice cooker re-made, panel toward the bench (" + want.ToString("F2") + "), body " + bl.size.ToString("F3") + ", rice top " + riceTop.position.ToString("F3") + ", spoons in the rice " + spoons);
    }

    // ================================================================================================= #17 cup noodles, bowls
    // the cups are R9Ramen's now (they start as dry noodles that need boiling water): one place builds them
    static void Cups(CookKitchen kitchen) => R9Ramen.Cups(kitchen, log);

    static void Bowls(CookKitchen kitchen)
    {
        var ramenMat = FadeMat("Cook_ramen", Dir + "ramen/ramen_albedo.png", 0.55f);
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(Dir + "ramen/ramen_bowl.fbx");
        if (src == null) { log.Add("no ramen_bowl model"); return; }
        var done = new List<string>();
        foreach (var v in (kitchen.vessels ?? new CookVessel[0]).Where(v => v != null && v.kind == 1))
        {
            UdonSharpEditorUtility.CopyUdonToProxy(v);
            var old = v.transform.Find("Ramen"); if (old != null) Object.DestroyImmediate(old.gameObject);
            var holder = new GameObject("Ramen").transform; holder.SetParent(v.transform, false); holder.gameObject.layer = v.gameObject.layer;
            var g = (GameObject)Object.Instantiate(src); g.name = "ramen_bowl";
            foreach (var c in g.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            g.transform.SetParent(holder, false);
            g.transform.localPosition = Vector3.zero; g.transform.localRotation = src.transform.localRotation; g.transform.localScale = src.transform.localScale;
            foreach (var r in g.GetComponentsInChildren<Renderer>(true)) { Plain(r, ramenMat); r.gameObject.layer = v.gameObject.layer; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; }
            // the broth disc (r 5 cm in the model) to 90 % of the bowl's inner radius, its noodles 1.2 cm over the floor
            var lb = LocalBounds(holder, g.GetComponentsInChildren<Renderer>(true));
            float k = v.innerRadius * 0.9f / Mathf.Max(0.001f, Mathf.Max(lb.extents.x, lb.extents.z));
            holder.localScale = new Vector3(k, 1f, k);
            lb = LocalBounds(holder, g.GetComponentsInChildren<Renderer>(true));
            g.transform.localPosition -= new Vector3(lb.center.x, lb.min.y, lb.center.z);
            holder.localPosition = new Vector3(0f, v.surfaceY + 0.01f, 0f);
            var brothR = g.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name == "broth");
            float brothTop = brothR != null ? LocalBounds(v.transform, new[] { brothR }).max.y : v.surfaceY + 0.015f;
            v.ramenShow = holder.gameObject; v.ramenLift = Mathf.Max(0.004f, brothTop - v.surfaceY - 0.003f);
            holder.gameObject.SetActive(false);
            UdonSharpEditorUtility.CopyProxyToUdon(v);
            EditorUtility.SetDirty(v);
            done.Add(v.name);
        }
        log.Add("bowls with ramen: " + done.Count + " [" + string.Join(", ", done) + "]");
    }
}
