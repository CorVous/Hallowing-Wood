using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;

// Round 15 condiments and hut supplies (Cor 12-03), applied IN PLACE to the open scene (Assets/Campsite/TestForestVRC.unity).
// Idempotent: run it twice and nothing doubles; nothing already placed moves again. It does not save the scene.
// Run it after R9Pantry, R9Ramen and R9Swap (it copies what they built).
//   Bottles  six Blend Swap bottles made game props (Models/_src~/make_r15_condiments.py + make_r15_labels.py; the brand
//            names on the labels swapped for parodies): food/condiments/condiment_<name>.fbx + _albedo / _mg maps,
//            Campsite/Prop Fade materials "Condiment_<name>" (Light Volumes aware, glossy glass or plastic).
//            TableFood/PH_sriracha keeps its object, pickup, sync and HeldGhost; its bottle becomes the hot sauce
//            ("Hot Like Mocha", label toward the nearer bench). Five new table pickups copied from PH_bbq_sauce (VRCPickup,
//            VRCObjectSync, Rigidbody, HeldGhost on PickupGroundWatch.all), each at the free table spot nearest the
//            sauces: PH_tobasko, PH_flinchs_mustard, PH_squeeze_ketchup, PH_squeeze_mustard, PH_heinous_ketchup.
//            The BBQ sauce and the mayo are not touched.
//   Huts     PierCabin, OldHut, TrailCaretaker_1, TrailMossHut_1 (Cor: "put a few sardine cans in each hut that has
//            buckets", "distribute the condiment bottles that are shelf stable as well", "tuck them in random spots",
//            "potato and matches too"): under <hut>/R15Stock, full working copies of the live table objects (the
//            references among a copied group re-pointed at the copies): sardine tins with their three hidden fish,
//            shelf-stable bottles (no mayo), cup noodles (dry), loose potatoes with their hidden cut pieces, one
//            matchbox with its matches. Each stands on a real surface found by rays (the floor, a table, a bookshelf
//            top, the log pile), in a tucked spot (walls and furniture close around it) picked with a seed per hut,
//            clear of every collider and small prop, away from the door, with room above for a hand.
//            Vessels and foods go into the kitchen's arrays, every pickup onto PickupGroundWatch.all.
//   Credits  the two CC BY 4.0 models appended to the credits board's models card.
public static class R9Condiments
{
    const string Dir = "Assets/Cooking/Models/food/condiments/", MatDir = "Assets/Cooking/Materials/", FadeShader = "Campsite/Prop Fade";
    public const string CreditTabasco = "<b><color=#F1F4F7>“Tabasco Sauce”</color></b> by Efra_lo (Blend Swap)";
    public const string CreditKetchup = "<b><color=#F1F4F7>“Ketchup Bottle”</color></b> by genx473 (Blend Swap)";
    const int MatchesPerHutBox = 5;            // each match is its own continuously synced pickup: fewer than the camp box's 10
    const int PickupLayer = 13;
    static List<string> log;

    // name in the scene, model, height (m), hover text
    static readonly (string go, string model, float h, string text)[] TableBottles = {
        ("PH_tobasko", "tobasko", 0.146f, "Tobasko pepper sauce"),
        ("PH_flinchs_mustard", "flinchs_mustard", 0.1834f, "Mustard"),
        ("PH_squeeze_ketchup", "squeeze_ketchup", 0.1995f, "Ketchup"),
        ("PH_squeeze_mustard", "squeeze_mustard", 0.1995f, "Mustard"),
        ("PH_heinous_ketchup", "heinous_ketchup", 0.1998f, "Ketchup") };
    const float HotSauceH = 0.1698f;
    // shelf stable: what goes into the huts (no mayo)
    static readonly string[] HutBottles = { "PH_sriracha", "PH_tobasko", "PH_bbq_sauce", "PH_flinchs_mustard", "PH_squeeze_mustard", "PH_squeeze_ketchup", "PH_heinous_ketchup" };
    // hut: tins, bottles, cups, potatoes, matchboxes
    static readonly (string hut, int tins, int bottles, int cups, int potatoes, int boxes)[] Huts = {
        ("PierCabin", 4, 4, 2, 3, 1), ("OldHut", 3, 3, 2, 2, 1), ("TrailCaretaker_1", 3, 3, 1, 3, 1), ("TrailMossHut_1", 2, 2, 1, 2, 1) };

    [MenuItem("Campsite/Patches/R9Condiments (condiment bottles, hut supplies)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        if (Shader.Find(FadeShader) == null) return "[R9Condiments] shader " + FadeShader + " missing: nothing done";
        var kitchen = Object.FindObjectsOfType<CookKitchen>(true).OrderBy(k => k.transform.root.name == "CookingKit" ? 0 : 1).FirstOrDefault();
        if (kitchen == null) return "[R9Condiments] no CookKitchen in the open scene: nothing done";
        var table = GameObject.Find("TableFood");
        if (table == null) return "[R9Condiments] no TableFood: nothing done";
        AssetDatabase.Refresh();
        UdonSharpEditorUtility.CopyUdonToProxy(kitchen);
        var watch = GameObject.Find("PickupGroundWatch")?.GetComponent<HeldGhost>();
        if (watch != null) UdonSharpEditorUtility.CopyUdonToProxy(watch);
        int pickBefore = Object.FindObjectsOfType<VRCPickup>(true).Length, osBefore = Object.FindObjectsOfType<VRCObjectSync>(true).Length, syncBefore = SyncedBehaviours();
        Physics.SyncTransforms();
        var ghosts = new List<HeldGhost>();
        void Try(string what, System.Action a)
        {
            try { a(); }
            catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); }
        }
        Try("hot sauce", () => HotSauce(table.transform));
        Try("table bottles", () => NewTableBottles(table.transform));
        Try("huts", () => StockHuts(table.transform, kitchen));
        Try("credits", Credits);

        // ---- the kitchen and the ground watch: everything under the huts' R15Stock and the table's new bottles --------------
        var vs = (kitchen.vessels ?? new CookVessel[0]).ToList(); var fs = (kitchen.foods ?? new CookFood[0]).ToList();
        int v0 = vs.Count, f0 = fs.Count;
        var stock = Object.FindObjectsOfType<Transform>(true).Where(t => t.name == "R15Stock").ToList();
        foreach (var h in stock)
        {
            foreach (var v in h.GetComponentsInChildren<CookVessel>(true)) if (!vs.Contains(v)) vs.Add(v);
            foreach (var f in h.GetComponentsInChildren<CookFood>(true)) if (!fs.Contains(f)) fs.Add(f);
            ghosts.AddRange(h.GetComponentsInChildren<HeldGhost>(true));
        }
        foreach (var b in TableBottles.Select(x => table.transform.Find(x.go)).Where(t => t != null)) { var hg = b.GetComponent<HeldGhost>(); if (hg != null) ghosts.Add(hg); }
        kitchen.vessels = vs.ToArray(); kitchen.foods = fs.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(kitchen); EditorUtility.SetDirty(kitchen);
        log.Add("kitchen: vessels " + v0 + " -> " + vs.Count + ", foods " + f0 + " -> " + fs.Count);
        if (watch != null)
        {
            var list = (watch.all ?? new HeldGhost[0]).Where(h => h != null).ToList(); int before = list.Count;
            foreach (var h in ghosts) if (h != null && h != watch && !list.Contains(h)) list.Add(h);
            watch.all = list.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch); EditorUtility.SetDirty(watch);
            log.Add("PickupGroundWatch " + before + " -> " + list.Count);
        }
        else log.Add("WARNING no PickupGroundWatch");
        log.Add("totals: VRCPickup " + pickBefore + " -> " + Object.FindObjectsOfType<VRCPickup>(true).Length
                + ", VRCObjectSync " + osBefore + " -> " + Object.FindObjectsOfType<VRCObjectSync>(true).Length
                + ", synced UdonBehaviours " + syncBefore + " -> " + SyncedBehaviours());
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        var s = "[R9Condiments] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static int SyncedBehaviours() =>
        Object.FindObjectsOfType<VRC.Udon.UdonBehaviour>(true).Count(u => u.SyncMethod == VRC.SDKBase.Networking.SyncType.Continuous || u.SyncMethod == VRC.SDKBase.Networking.SyncType.Manual);

    // ================================================================================================================= assets
    static Texture2D Tex(string path, bool linear, int max)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) { log.Add("WARNING no texture " + path); return null; }
        bool dirty = false;
        if (ti.textureType != TextureImporterType.Default) { ti.textureType = TextureImporterType.Default; dirty = true; }
        if (ti.sRGBTexture == linear) { ti.sRGBTexture = !linear; dirty = true; }
        if (ti.maxTextureSize != max) { ti.maxTextureSize = max; dirty = true; }
        if (!ti.mipmapEnabled) { ti.mipmapEnabled = true; dirty = true; }
        if (!ti.streamingMipmaps) { ti.streamingMipmaps = true; dirty = true; }
        if (ti.textureCompression != TextureImporterCompression.Compressed) { ti.textureCompression = TextureImporterCompression.Compressed; dirty = true; }
        if (linear && ti.alphaSource != TextureImporterAlphaSource.FromInput) { ti.alphaSource = TextureImporterAlphaSource.FromInput; dirty = true; }
        if (dirty) ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static GameObject Model(string path)
    {
        var mi = AssetImporter.GetAtPath(path) as ModelImporter;
        if (mi == null) { log.Add("WARNING no model " + path); return null; }
        if (mi.materialImportMode != ModelImporterMaterialImportMode.None || mi.importAnimation || mi.animationType != ModelImporterAnimationType.None || mi.isReadable)
        { mi.materialImportMode = ModelImporterMaterialImportMode.None; mi.importAnimation = false; mi.animationType = ModelImporterAnimationType.None; mi.isReadable = false; mi.SaveAndReimport(); }
        return AssetDatabase.LoadAssetAtPath<GameObject>(path);
    }

    // Campsite/Prop Fade: albedo, metallic (R) / smoothness (A)
    static Material Mat(string model)
    {
        string path = MatDir + "Condiment_" + model + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        var sh = Shader.Find(FadeShader);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        int max = model.StartsWith("squeeze") ? 512 : 1024;
        m.shader = sh; m.enableInstancing = true; m.color = Color.white;
        m.mainTexture = Tex(Dir + "condiment_" + model + "_albedo.png", false, max);
        m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP");
        var g = Tex(Dir + "condiment_" + model + "_mg.png", true, max);
        if (g != null) { m.SetTexture("_MetallicGlossMap", g); m.SetFloat("_GlossMapScale", 1f); m.SetFloat("_SmoothnessTextureChannel", 0f); m.EnableKeyword("_METALLICGLOSSMAP"); }
        else { m.SetTexture("_MetallicGlossMap", null); m.DisableKeyword("_METALLICGLOSSMAP"); m.SetFloat("_Glossiness", 0.6f); m.SetFloat("_Metallic", 0f); }
        m.SetTexture("_OcclusionMap", null); m.DisableKeyword("_PROPFADE_OCCLUSION"); m.DisableKeyword("_DETAIL_MULX2");
        EditorUtility.SetDirty(m);
        return m;
    }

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

    static bool WorldBounds(GameObject g, out Bounds b)
    {
        b = default; bool any = false;
        foreach (var r in g.GetComponentsInChildren<Renderer>(false))
        {
            if (r is ParticleSystemRenderer || !r.enabled) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        return any;
    }

    // the bottle model on a pickup: old renderer children out, the FBX in ("bottle_r15"), real size, base centre on the
    // pickup's origin, label (+Z of the model) along the pickup's +Z; the box collider fitted
    static void PutModel(GameObject g, string model, float height)
    {
        var src = Model(Dir + "condiment_" + model + ".fbx"); if (src == null) return;
        var mat = Mat(model);
        var cur = g.transform.Find("bottle_r15");
        if (cur == null)
        {
            foreach (var t in Enumerable.Range(0, g.transform.childCount).Select(i => g.transform.GetChild(i)).Where(c => c.GetComponentInChildren<Renderer>(true) != null).ToList())
                Object.DestroyImmediate(t.gameObject);
            var inst = (GameObject)Object.Instantiate(src);
            inst.name = "bottle_r15";
            inst.transform.SetParent(g.transform, false);
            inst.transform.localPosition = Vector3.zero; inst.transform.localRotation = src.transform.localRotation; inst.transform.localScale = src.transform.localScale;
            foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            foreach (var t in inst.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = g.layer;
            var b0 = LocalBounds(g.transform, inst.GetComponentsInChildren<Renderer>(true));
            if (b0.size.y > 1e-4f && Mathf.Abs(b0.size.y / height - 1f) > 0.03f) { inst.transform.localScale *= height / b0.size.y; log.Add(g.name + ": model rescaled x" + (height / b0.size.y).ToString("F3")); }
            b0 = LocalBounds(g.transform, inst.GetComponentsInChildren<Renderer>(true));
            inst.transform.localPosition -= new Vector3(b0.center.x, b0.min.y, b0.center.z);
            cur = inst.transform;
        }
        foreach (var r in cur.GetComponentsInChildren<MeshRenderer>(true))
        {
            r.sharedMaterials = Enumerable.Repeat(mat, Mathf.Max(1, r.sharedMaterials.Length)).ToArray();
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.BlendProbes;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            GameObjectUtility.SetStaticEditorFlags(r.gameObject, 0);
        }
        var bb = LocalBounds(g.transform, cur.GetComponentsInChildren<Renderer>(true));
        var bc = R6Ens.Get<BoxCollider>(g); bc.center = bb.center; bc.size = bb.size; bc.isTrigger = false; bc.enabled = true;
        EditorUtility.SetDirty(g);
    }

    // ================================================================================================================= table
    static Transform TableTop() { var t = GameObject.Find("PicnicTableTop"); return t != null ? t.transform : null; }

    // label toward the nearer bench: out from the table's middle along its short side
    static Quaternion FaceBench(Vector3 at)
    {
        var top = TableTop(); var bc = top != null ? top.GetComponent<BoxCollider>() : null;
        if (top == null || bc == null) return Quaternion.identity;
        var l = top.InverseTransformPoint(at);
        Vector3 d = bc.size.x <= bc.size.z ? top.right * Mathf.Sign(l.x == 0 ? 1 : l.x) : top.forward * Mathf.Sign(l.z == 0 ? 1 : l.z);
        d.y = 0f;
        return d.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(d.normalized, Vector3.up) : Quaternion.identity;
    }

    static void HotSauce(Transform table)
    {
        var g = table.Find("PH_sriracha")?.gameObject ?? GameObject.Find("PH_sriracha");
        if (g == null) { log.Add("WARNING no PH_sriracha: no hot sauce"); return; }
        bool fresh = g.transform.Find("bottle_r15") == null;
        if (fresh) g.transform.rotation = FaceBench(g.transform.position);
        PutModel(g, "hot_sauce", HotSauceH);
        var pk = g.GetComponent<VRCPickup>(); if (pk != null) { pk.InteractionText = "Hot sauce"; EditorUtility.SetDirty(pk); }
        var hg = g.GetComponent<HeldGhost>();
        if (hg != null) { UdonSharpEditorUtility.CopyUdonToProxy(hg); hg.solid = g.GetComponents<Collider>(); UdonSharpEditorUtility.CopyProxyToUdon(hg); }
        log.Add("PH_sriracha is the hot sauce" + (fresh ? " (new model, label to the bench)" : " (already)"));
    }

    static void NewTableBottles(Transform table)
    {
        var like = table.Find("PH_bbq_sauce")?.gameObject ?? GameObject.Find("PH_bbq_sauce");
        if (like == null) { log.Add("WARNING no PH_bbq_sauce to copy: no new table bottles"); return; }
        var top = TableTop();
        Occ occ = top != null && top.GetComponent<BoxCollider>() != null ? new Occ(top, top.GetComponent<BoxCollider>()) : null;
        var mayo = table.Find("PH_mayo");
        Vector3 pref = like.transform.position;
        if (mayo != null) pref = (pref + mayo.position) * 0.5f;
        int made = 0;
        foreach (var (go, model, h, text) in TableBottles)
        {
            var t = table.Find(go);
            if (t != null) { PutModel(t.gameObject, model, h); continue; }
            var map = CloneSet(new[] { like }, table, new[] { go }, out var clones);
            var g = clones[0];
            g.transform.rotation = Quaternion.identity;
            PutModel(g, model, h);
            var pk = g.GetComponent<VRCPickup>(); if (pk != null) { pk.InteractionText = text; pk.UseText = ""; }
            FixRefs(clones, map);
            Physics.SyncTransforms();
            var bb = LocalBounds(g.transform, g.GetComponentsInChildren<Renderer>(true));
            float r = Mathf.Max(bb.extents.x, bb.extents.z) + 0.006f;
            Vector3 p = occ != null ? occ.Spot(pref, r, r) : pref;
            g.transform.rotation = FaceBench(p);
            g.transform.position = p + Vector3.up * 0.0008f;
            Physics.SyncTransforms();
            EditorUtility.SetDirty(g); made++;
            log.Add(go + " placed at " + g.transform.position.ToString("F2") + " (" + (bb.size * 1000f).ToString("F0") + " mm)");
        }
        log.Add("table bottles: " + made + " new, " + (TableBottles.Length - made) + " already there");
    }

    // the picnic table's top as a grid (as R9Pantry): what stands on it is taken, new things go to the nearest free spot
    class Occ
    {
        public Transform t; public float topY; Vector2 half; readonly List<Rect> taken = new List<Rect>();
        public Occ(Transform top, BoxCollider bc)
        {
            t = top; topY = bc.center.y + bc.size.y * 0.5f; half = new Vector2(bc.size.x * 0.5f - 0.03f, bc.size.z * 0.5f - 0.03f);
            float wy = t.TransformPoint(new Vector3(0, topY, 0)).y;
            foreach (var r in Object.FindObjectsOfType<Renderer>())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || r is ParticleSystemRenderer) continue;
                var b = r.bounds;
                if (b.size.x > 0.6f || b.size.z > 0.6f || b.max.y < wy - 0.02f || b.min.y > wy + 0.4f) continue;
                var lc = t.InverseTransformPoint(b.center);
                if (Mathf.Abs(lc.x) > half.x + 0.15f || Mathf.Abs(lc.z) > half.y + 0.15f) continue;
                Take(b);
            }
        }
        void Take(Bounds b)
        {
            float x0 = 1e9f, x1 = -1e9f, z0 = 1e9f, z1 = -1e9f;
            for (int k = 0; k < 8; k++)
            {
                var c = b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                var l = t.InverseTransformPoint(c); x0 = Mathf.Min(x0, l.x); x1 = Mathf.Max(x1, l.x); z0 = Mathf.Min(z0, l.z); z1 = Mathf.Max(z1, l.z);
            }
            taken.Add(Rect.MinMaxRect(x0, z0, x1, z1));
        }
        public Vector3 Spot(Vector3 want, float hx, float hz)
        {
            var w = t.InverseTransformPoint(want);
            Vector2 best = new Vector2(w.x, w.z); float bd = 1e9f; bool found = false;
            for (float dx = -0.6f; dx <= 0.6f; dx += 0.01f)
                for (float dz = -0.6f; dz <= 0.6f; dz += 0.01f)
                {
                    var c = new Vector2(w.x + dx, w.z + dz); float d = dx * dx + dz * dz;
                    if (d >= bd) continue;
                    if (Mathf.Abs(c.x) + hx > half.x || Mathf.Abs(c.y) + hz > half.y) continue;
                    var r = Rect.MinMaxRect(c.x - hx - 0.008f, c.y - hz - 0.008f, c.x + hx + 0.008f, c.y + hz + 0.008f);
                    if (taken.Any(q => q.Overlaps(r))) continue;
                    best = c; bd = d; found = true;
                }
            if (!found) log.Add("WARNING no free table spot near " + want.ToString("F2") + ": placed there anyway");
            taken.Add(Rect.MinMaxRect(best.x - hx, best.y - hz, best.x + hx, best.y + hz));
            return t.TransformPoint(new Vector3(best.x, topY, best.y));
        }
    }

    // ================================================================================================================= copies
    // copies of a group of scene objects (each with its children) under `parent`, in place; returns original -> copy for
    // every GameObject and component in the group
    static Dictionary<Object, Object> CloneSet(GameObject[] srcs, Transform parent, string[] names, out GameObject[] clones)
    {
        var map = new Dictionary<Object, Object>();
        clones = new GameObject[srcs.Length];
        for (int i = 0; i < srcs.Length; i++)
        {
            var c = (GameObject)Object.Instantiate(srcs[i], parent, true);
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
        return map;
    }

    // every U# behaviour in the copies: references to the originals re-pointed at the copies, then pushed to its Udon
    static void FixRefs(GameObject[] clones, Dictionary<Object, Object> map)
    {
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
    }

    // ================================================================================================================= huts
    static void StockHuts(Transform table, CookKitchen kitchen)
    {
        // what is copied: the live table objects (R9Swap's re-meshed fish, R9Ramen's dry cups)
        var tinT = table.Find("Sardine tin 1");
        var st = tinT != null ? tinT.GetComponent<SardineTin>() : null;
        if (st != null) UdonSharpEditorUtility.CopyUdonToProxy(st);
        var cup = table.Find("PH_top_ramen")?.gameObject;
        var potato = table.Find("Potato 1")?.GetComponent<CookFood>();
        if (potato != null) UdonSharpEditorUtility.CopyUdonToProxy(potato);
        var box = Object.FindObjectsOfType<FireMatchbox>(true).FirstOrDefault(b => !InStock(b.transform));
        if (box != null) UdonSharpEditorUtility.CopyUdonToProxy(box);
        var bottles = HutBottles.Select(n => table.Find(n)?.gameObject ?? GameObject.Find(n)).Where(g => g != null && !InStock(g.transform)).ToList();
        log.Add("hut sources: tin " + (st != null) + ", cup " + (cup != null) + ", potato " + (potato != null) + ", matchbox " + (box != null) + ", bottles " + bottles.Count);

        foreach (var (hutName, nTin, nBot, nCup, nPot, nBox) in Huts)
        {
            var hut = GameObject.Find("BuildingsKit/" + hutName)?.transform ?? Object.FindObjectsOfType<Transform>(true).FirstOrDefault(t => t.name == hutName && t.parent != null && t.parent.parent == null);
            if (hut == null) { log.Add(hutName + ": WARNING not in the scene"); continue; }
            var holder = hut.Find("R15Stock");
            if (holder != null && holder.childCount > 0) { log.Add(hutName + ": already stocked (" + holder.childCount + " objects under R15Stock, not moved)"); continue; }
            if (holder == null) { holder = new GameObject("R15Stock").transform; holder.SetParent(hut, false); holder.gameObject.layer = hut.gameObject.layer; }
            var rng = new System.Random(Seed(hutName));
            var plan = new List<(string kind, int k)>();
            for (int i = 0; i < nTin; i++) plan.Add(("tin", i));
            var pick = bottles.OrderBy(_ => rng.Next()).Take(nBot).ToList();
            for (int i = 0; i < pick.Count; i++) plan.Add(("bottle", i));
            for (int i = 0; i < nCup; i++) plan.Add(("cup", i));
            for (int i = 0; i < nPot; i++) plan.Add(("potato", i));
            for (int i = 0; i < nBox; i++) plan.Add(("box", i));
            plan = plan.OrderBy(_ => rng.Next()).ToList();
            var room = new Room(hut, rng);
            if (!room.ok) { log.Add(hutName + ": WARNING no R6Furnishings to find the room by: nothing put in"); continue; }
            var counts = new Dictionary<string, int>(); var missed = new List<string>();
            foreach (var (kind, k) in plan)
            {
                GameObject[] srcs; string[] names; string tag = (k + 1).ToString();
                switch (kind)
                {
                    case "tin":
                        if (st == null || st.fish == null) { missed.Add("tin (no source)"); continue; }
                        srcs = new[] { st.gameObject }.Concat(st.fish.Where(f => f != null).Select(f => f.gameObject)).ToArray();
                        names = new[] { "R15 sardine tin " + tag }.Concat(Enumerable.Range(0, srcs.Length - 1).Select(j => "R15 sardine tin " + tag + " fish " + (char)('a' + j))).ToArray();
                        break;
                    case "bottle":
                        srcs = new[] { pick[k] }; names = new[] { "R15 bottle " + tag + " " + pick[k].name.Replace("PH_", "") };
                        break;
                    case "cup":
                        if (cup == null) { missed.Add("cup (no source)"); continue; }
                        srcs = new[] { cup }; names = new[] { "R15 cup noodles " + tag };
                        break;
                    case "potato":
                        if (potato == null) { missed.Add("potato (no source)"); continue; }
                        srcs = new[] { potato.gameObject }.Concat((potato.split ?? new CookFood[0]).Where(f => f != null).Select(f => f.gameObject)).ToArray();
                        names = new[] { "R15 potato " + tag }.Concat(Enumerable.Range(0, srcs.Length - 1).Select(j => "R15 potato " + tag + " piece " + (j + 1))).ToArray();
                        break;
                    default:
                        if (box == null) { missed.Add("matchbox (no source)"); continue; }
                        var ms = (box.matches ?? new FireMatch[0]).Where(m => m != null).Take(MatchesPerHutBox).ToList();
                        srcs = new[] { box.gameObject }.Concat(ms.Select(m => m.gameObject)).ToArray();
                        names = new[] { "R15 matchbox" }.Concat(Enumerable.Range(0, ms.Count).Select(j => "R15 match " + j)).ToArray();
                        break;
                }
                var map = CloneSet(srcs, holder, names, out var clones);
                FixRefs(clones, map);
                // per kind: state and arrays the copy needs of its own
                if (kind == "box")
                {
                    var mb = clones[0].GetComponent<FireMatchbox>(); UdonSharpEditorUtility.CopyUdonToProxy(mb);
                    mb.matches = clones.Skip(1).Select(c => c.GetComponent<FireMatch>()).Where(m => m != null).ToArray();
                    UdonSharpEditorUtility.CopyProxyToUdon(mb);
                }
                if (kind == "potato")
                {
                    var w = clones[0].GetComponent<CookFood>(); UdonSharpEditorUtility.CopyUdonToProxy(w);
                    if (w.vesselIdx != -1 || w.baseIdx != -1) { w.vesselIdx = -1; w.baseIdx = -1; w.localPos = Vector3.zero; UdonSharpEditorUtility.CopyProxyToUdon(w); }
                }
                foreach (var c in clones.Skip(1)) foreach (var f in c.GetComponents<CookFood>()) { UdonSharpEditorUtility.CopyUdonToProxy(f); if (f.vesselIdx >= 0 && kind != "tin") { f.vesselIdx = -1; UdonSharpEditorUtility.CopyProxyToUdon(f); } }
                bool flat = kind != "bottle" && kind != "cup";
                if (room.Put(clones, flat, out string on)) { counts[kind] = (counts.TryGetValue(kind, out var n) ? n : 0) + 1; log.Add(hutName + ": " + clones[0].name + " on " + on); }
                else { foreach (var c in clones) Object.DestroyImmediate(c); missed.Add(kind + " " + tag + " (no free spot)"); }
            }
            log.Add(hutName + ": " + string.Join(", ", counts.Select(kv => kv.Value + " " + kv.Key)) + (missed.Count > 0 ? "; NOT PLACED: " + string.Join(", ", missed) : ""));
        }
    }

    static bool InStock(Transform t) { for (var p = t; p != null; p = p.parent) if (p.name == "R15Stock") return true; return false; }

    static int Seed(string s) { unchecked { uint h = 2166136261; foreach (char c in s) { h ^= c; h *= 16777619; } return (int)(h & 0x7fffffff); } }

    // a hut's room: surfaces found by rays, scored by how tucked away they are
    class Room
    {
        public bool ok; readonly Transform hut; readonly System.Random rng;
        float floorY; Bounds region; readonly List<Vector3> doors = new List<Vector3>();
        readonly List<Vector3> placed = new List<Vector3>();
        readonly List<(Vector3 p, float clear, float score, string on)> spots = new List<(Vector3, float, float, string)>();
        List<Bounds> smalls;

        public Room(Transform hut, System.Random rng)
        {
            this.hut = hut; this.rng = rng;
            var furn = hut.Find("R6Furnishings");
            if (furn == null || furn.childCount == 0) return;
            bool any = false;
            foreach (var r in furn.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { region = r.bounds; any = true; } else region.Encapsulate(r.bounds);
            }
            if (!any) return;
            floorY = furn.GetComponentsInChildren<Renderer>(true).Min(r => r.bounds.min.y);
            region.Expand(new Vector3(2.0f, 0f, 2.0f));
            foreach (var d in hut.GetComponentsInChildren<CabinDoor>(true)) { doors.Add(d.transform.position); var bc = d.GetComponent<Collider>(); if (bc != null) doors.Add(bc.bounds.center); }
            Physics.SyncTransforms();
            Scan();
            ok = true;
        }

        static string FurnPiece(Transform t)
        {
            for (var p = t; p != null; p = p.parent) if (p.parent != null && p.parent.name == "R6Furnishings") return p.name;
            return null;
        }
        bool Mine(Collider c) => c != null && c.transform.IsChildOf(hut) && !InStock(c.transform);

        void Scan()
        {
            spots.Clear();
            const float step = 0.08f;
            for (float x = region.min.x; x <= region.max.x; x += step)
                for (float z = region.min.z; z <= region.max.z; z += step)
                {
                    var foot = new Vector3(x, floorY + 0.08f, z);
                    // inside: a roof of the hut overhead, and the hut's walls all round
                    if (!Physics.Raycast(foot, Vector3.up, out var up, 4f, ~0, QueryTriggerInteraction.Ignore) || !Mine(up.collider)) continue;
                    bool walled = true;
                    foreach (var d in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
                        if (!Physics.Raycast(foot + Vector3.up * 0.5f, d, out var wh, 6f, ~0, QueryTriggerInteraction.Ignore) || !Mine(wh.collider)) { walled = false; break; }
                    if (!walled) continue;
                    // every surface under the roof, top down (rays restart just under each hit, so a shelf's floor shows too)
                    float ceil = up.point.y, above = ceil;
                    var from = new Vector3(x, ceil - 0.02f, z);
                    for (int layer = 0; layer < 5; layer++)
                    {
                        if (!Physics.Raycast(from, Vector3.down, out var h, from.y - floorY + 0.4f, ~0, QueryTriggerInteraction.Ignore)) break;
                        float clear = above - h.point.y;
                        above = h.point.y; from = h.point - Vector3.up * 0.004f;
                        if (h.normal.y < 0.85f) continue;
                        string piece = FurnPiece(h.collider.transform), on = null;
                        if (piece != null) { if (piece == "table" || piece == "bookshelf" || piece == "logs" || piece == "bed") on = piece; }
                        else if (Mine(h.collider) && h.collider.gameObject.layer != PickupLayer && Mathf.Abs(h.point.y - floorY) < 0.2f) on = "floor";
                        if (on == null) continue;
                        if (h.point.y > floorY + 1.9f) continue;   // out of reach
                        if (doors.Any(d => Flat(d - h.point) < 1.0f)) continue;
                        // tucked: walls and furniture close round it (8 rays at hand height over it)
                        int near = 0;
                        for (int k = 0; k < 8; k++)
                        {
                            float a = k * Mathf.PI / 4f; var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                            if (Physics.Raycast(h.point + Vector3.up * 0.07f, dir, 0.45f, ~0, QueryTriggerInteraction.Ignore)) near++;
                        }
                        float score = near + (on == "bookshelf" ? 2.5f : on == "logs" ? 1.5f : on == "table" ? -1f : on == "bed" ? -3f : 0f);
                        spots.Add((h.point, clear, score, on));
                    }
                }
        }

        static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

        // small props without colliders (lanterns, tapes...) in the room
        void Smalls()
        {
            smalls = new List<Bounds>();
            foreach (var r in Object.FindObjectsOfType<Renderer>())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || r is ParticleSystemRenderer) continue;
                var b = r.bounds;
                if (!b.Intersects(new Bounds(region.center, region.size + Vector3.up * 8f))) continue;
                if (Mathf.Max(b.size.x, b.size.z) > 1.2f || r.GetComponentInParent<Collider>() != null) continue;
                smalls.Add(b);
            }
        }

        // put a copied group: the first object at a free tucked spot, the rest (hidden fish, pieces, matches) kept with it
        public bool Put(GameObject[] group, bool flat, out string on)
        {
            on = null;
            if (smalls == null) Smalls();
            var main = group[0].transform;
            var rel = group.Skip(1).Select(g => (g.transform, Matrix4x4.Inverse(main.localToWorldMatrix) * g.transform.localToWorldMatrix)).ToList();
            Quaternion baseRot = main.rotation;
            var order = spots.Select(s => (s, key: s.score + (float)rng.NextDouble() * 3f)).OrderByDescending(x => x.key).Select(x => x.s).ToList();
            // one turn for this thing (its bounds measured once, where it stands now)
            float yaw = (float)rng.NextDouble() * 360f;
            main.rotation = Quaternion.Euler(0f, yaw, 0f) * baseRot;
            if (!WorldBounds(main.gameObject, out var b)) { main.rotation = baseRot; return false; }
            foreach (float spacing in new[] { 0.32f, 0.2f })
                foreach (var s in order)
                {
                    if (placed.Any(q => Flat(q - s.p) < spacing)) continue;
                    if (s.clear < b.size.y + 0.12f) continue;
                    var ext = new Vector3(b.extents.x + 0.008f, b.extents.y, b.extents.z + 0.008f);
                    var c = new Vector3(s.p.x, s.p.y + 0.01f + b.extents.y, s.p.z);
                    if (Physics.OverlapBox(c, ext, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore).Any(col => !group.Any(g => col.transform.IsChildOf(g.transform)))) continue;
                    var box = new Bounds(c, ext * 2f);
                    if (SmallHit(box)) continue;
                    // standing on it, not over an edge: the four corners land on the same surface
                    float top = s.p.y; bool held = true;
                    foreach (var dc in new[] { new Vector3(-1, 0, -1), new Vector3(1, 0, -1), new Vector3(-1, 0, 1), new Vector3(1, 0, 1) })
                    {
                        var q = new Vector3(s.p.x + dc.x * b.extents.x * 0.8f, s.p.y + 0.05f, s.p.z + dc.z * b.extents.z * 0.8f);
                        if (!Physics.Raycast(q, Vector3.down, out var hh, 0.1f, ~0, QueryTriggerInteraction.Ignore) || Mathf.Abs(hh.point.y - s.p.y) > 0.012f) { held = false; break; }
                        top = Mathf.Max(top, hh.point.y);
                    }
                    if (!held) continue;
                    // move: the bounds' base centre onto the spot
                    var off = main.position - new Vector3(b.center.x, b.min.y, b.center.z);
                    main.position = new Vector3(s.p.x, top + 0.0015f, s.p.z) + off;
                    foreach (var (t, m) in rel) { var w = main.localToWorldMatrix * m; t.SetPositionAndRotation(w.GetColumn(3), w.rotation); }
                    Physics.SyncTransforms();
                    placed.Add(s.p);
                    smalls.Add(new Bounds(c, ext * 2f));
                    on = s.on + " at " + main.position.ToString("F2");
                    foreach (var g in group) EditorUtility.SetDirty(g);
                    return true;
                }
            main.rotation = baseRot;
            return false;
        }

        // the group's own renderers are still at the table, never in the room, so they never count here
        bool SmallHit(Bounds box)
        {
            var shrunk = new Bounds(box.center, box.size - Vector3.one * 0.004f);
            return smalls.Any(q => q.Intersects(shrunk));
        }
    }

    // ================================================================================================================= credits
    static void Credits()
    {
        var board = Object.FindObjectsOfType<Transform>(true).FirstOrDefault(t => t.parent == null && t.name == CampCreditsBoard.Name);
        if (board == null) { log.Add("credits: no CreditsBoard in the scene: add by hand: " + CreditTabasco + " / " + CreditKetchup); return; }
        var card = board.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "card_models");
        if (card == null) { log.Add("credits: no card_models on the board"); return; }
        var texts = card.GetComponentsInChildren<Text>(true).Where(t => t.name == "col_a" || t.name == "col_b" || t.name == "body").ToList();
        if (texts.Count == 0) { log.Add("credits: card_models has no text"); return; }
        int added = 0;
        foreach (var (key, line) in new[] { ("Tabasco Sauce", CreditTabasco), ("Ketchup Bottle", CreditKetchup) })
        {
            if (texts.Any(t => t.text.Contains(key))) continue;
            var into = texts.FirstOrDefault(t => t.name == "col_b" && t.text.Trim().Length > 0) ?? texts.FirstOrDefault(t => t.name == "col_a") ?? texts[0];
            into.text = into.text.TrimEnd() + (into.text.Trim().Length > 0 ? "\n\n" : "") + line;
            EditorUtility.SetDirty(into); added++;
        }
        string fit = "";
        var content = board.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(t => t.name == "content");
        var view = board.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(t => t.name == "view");
        if (content != null && view != null && added > 0)
        {
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            float h = LayoutUtility.GetPreferredHeight(content), vh = view.rect.height;
            bool scrolls = board.GetComponentsInChildren<ScrollRect>(true).Any();
            fit = scrolls ? " (the board scrolls)" : h <= vh + 1f ? " (" + h.ToString("F0") + " of " + vh.ToString("F0") + ": still fits)"
                : " (WARNING " + h.ToString("F0") + " of cards in a " + vh.ToString("F0") + " view with no scroll bar: re-run R9Counsel's credits step)";
        }
        log.Add("credits: " + added + " CC BY lines added to the models card" + fit);
    }
}
