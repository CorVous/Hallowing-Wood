using System.Collections.Generic;
using System.IO;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Round 14 asset swaps (Cor's picks, 12-03), applied IN PLACE to the open scene (Assets/Campsite/TestForestVRC.unity).
// Idempotent: run it twice and nothing doubles (the cooker's model is re-made from its FBX each run, the fish forms are
// refilled). It does not save the scene. Run it after R9Cook and R9Pantry (it works on what they built).
//   Rice cooker   food/ricecooker/ricecooker.fbx is now Blend Swap #29091 "National cooker" by biwochan (CC BY 4.0), made
//                 a game asset (Models/_src~/make_r14_cooker.py): cooker_body, cooker_panel, cooker_lid (the lift-off lid
//                 leaning on the cooker's back, on its rim) and cooker_rice, one 1024 atlas (Cook_ricecooker: Prop Fade with
//                 metallic/smoothness). The TableFood/RiceCooker root keeps its place; the model stands upright with its
//                 panel toward the nearest bench (as R9Cook #20); RiceTop, RiceCookerBox, RiceSteam and every CookSpoon
//                 (cooker, cookerRadius, the spoon standing in the rice, handle out) are re-measured from the new rice.
//                 The lid turns to the first of back / 35 degrees either side where it touches nothing else on the table.
//   Sardines      food/sardine/sardine.fbx + its three maps are now Cor's CC0 scan (ffish.asia / floraZia, Sketchfab),
//                 whole, 9.1 cm, 1,390 tris (make_r14_sardine.py + make_r14_sardine_cooked.py). The six tin fish ("Sardine
//                 1a".."2c") get the new mesh in their Form0, the box collider and CookFood formHeight/box re-measured,
//                 and SardineTin.fishSpot/fishYaw recomputed (three side by side, 19 mm apart, heads and tails alternating).
//   Credits       "National cooker" by biwochan (Blend Swap) appended to the credits board's models card (CC BY 4.0).
public static class R9Swap
{
    const string Food = "Assets/Cooking/Models/food/", MatDir = "Assets/Cooking/Materials/";
    const string CookerFbx = Food + "ricecooker/ricecooker.fbx", CookerAlb = Food + "ricecooker/ricecooker_body_albedo.png", CookerMg = Food + "ricecooker/ricecooker_body_mg.png";
    const string FishFbx = Food + "sardine/sardine.fbx", FishAlb = Food + "sardine/sardine_albedo.png", FishCooked = Food + "sardine/sardine_cooked.png", FishNormal = Food + "sardine/sardine_normal.png";
    const string FadeShader = "Campsite/Prop Fade", CookShader = "Campsite/Cook Food";
    const float FishLength = 0.091f, FishGap = 0.019f;
    public const string CreditLine = "<b><color=#F1F4F7>“National cooker”</color></b> by biwochan (Blend Swap)";
    static List<string> log;

    [MenuItem("Campsite/Patches/R9Swap (National rice cooker, scanned sardines)")]
    public static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        if (Shader.Find(FadeShader) == null || Shader.Find(CookShader) == null) return "[R9Swap] shader " + FadeShader + " or " + CookShader + " missing: nothing done";
        AssetDatabase.Refresh();
        void Try(string what, System.Action a)
        {
            try { a(); }
            catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); }
        }
        Try("rice cooker", RiceCooker);
        Try("sardines", Sardines);
        Try("credits", Credits);
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        return "[R9Swap] " + string.Join("; ", log);
    }

    // ================================================================================================= assets
    static GameObject Model(string path)
    {
        var mi = AssetImporter.GetAtPath(path) as ModelImporter;
        if (mi == null) { log.Add("WARNING no model " + path); return null; }
        if (mi.materialImportMode != ModelImporterMaterialImportMode.None || mi.importAnimation || mi.animationType != ModelImporterAnimationType.None
            || mi.importNormals != ModelImporterNormals.Import)
        {
            mi.materialImportMode = ModelImporterMaterialImportMode.None; mi.importAnimation = false; mi.animationType = ModelImporterAnimationType.None;
            mi.importNormals = ModelImporterNormals.Import; mi.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<GameObject>(path);
    }

    static Texture2D Tex(string path, bool normal = false, bool linear = false, int max = 1024)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) { log.Add("WARNING no texture " + path); return null; }
        bool dirty = false;
        if (normal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; dirty = true; }
        if (!normal && ti.textureType != TextureImporterType.Default) { ti.textureType = TextureImporterType.Default; dirty = true; }
        if (!normal && ti.sRGBTexture == linear) { ti.sRGBTexture = !linear; dirty = true; }
        if (ti.maxTextureSize != max) { ti.maxTextureSize = max; dirty = true; }
        if (!ti.mipmapEnabled) { ti.mipmapEnabled = true; dirty = true; }
        if (!ti.streamingMipmaps) { ti.streamingMipmaps = true; dirty = true; }
        if (ti.textureCompression != TextureImporterCompression.Compressed) { ti.textureCompression = TextureImporterCompression.Compressed; dirty = true; }
        if (dirty) ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // the cooker atlas: Campsite/Prop Fade (Light Volumes), metallic (R) / smoothness (A) map; the AO is in the albedo
    static Material CookerMat()
    {
        string path = MatDir + "Cook_ricecooker.mat";
        var sh = Shader.Find(FadeShader);
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh; m.enableInstancing = true; m.color = Color.white;
        m.mainTexture = Tex(CookerAlb);
        m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP");
        var g = Tex(CookerMg, linear: true);
        if (g != null) { m.SetTexture("_MetallicGlossMap", g); m.SetFloat("_GlossMapScale", 1f); m.SetFloat("_SmoothnessTextureChannel", 0f); m.EnableKeyword("_METALLICGLOSSMAP"); }
        else { m.DisableKeyword("_METALLICGLOSSMAP"); m.SetFloat("_Glossiness", 0.5f); m.SetFloat("_Metallic", 0f); }
        m.DisableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
        m.SetTexture("_OcclusionMap", null); m.DisableKeyword("_PROPFADE_OCCLUSION");
        m.DisableKeyword("_DETAIL_MULX2"); m.DisableKeyword("_ALPHATEST_ON");
        EditorUtility.SetDirty(m);
        return m;
    }

    // as R9Pantry.FishMat (same asset), the scan's maps at 1024
    static Material FishMat()
    {
        string path = MatDir + "CookF_sardine.mat";
        var sh = Shader.Find(CookShader);
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh;
        m.SetTexture("_MainTex", Tex(FishAlb));
        m.SetTexture("_CookTex", Tex(FishCooked));
        m.SetColor("_RawTint", Color.white);
        m.SetFloat("_Glossiness", 0.6f); m.SetFloat("_CookGloss", 0.35f);
        var n = Tex(FishNormal, normal: true);
        if (n != null) { m.SetTexture("_BumpMap", n); m.SetFloat("_BumpScale", 0.8f); m.EnableKeyword("_NORMALMAP"); }
        else { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
        m.enableInstancing = true; EditorUtility.SetDirty(m);
        return m;
    }

    // ================================================================================================= helpers
    static Bounds LocalBounds(Transform frame, IEnumerable<Renderer> rs)
    {
        bool any = false; Bounds b = default;
        foreach (var r in rs)
        {
            if (r == null) continue;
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

    static GameObject Inst(GameObject src, Transform parent, string name)
    {
        var g = (GameObject)Object.Instantiate(src);
        g.name = name;
        g.transform.SetParent(parent, false);
        g.transform.localPosition = Vector3.zero; g.transform.localRotation = src.transform.localRotation; g.transform.localScale = src.transform.localScale;
        foreach (var c in g.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        foreach (var t in g.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = parent.gameObject.layer;
        return g;
    }

    static void Dress(Renderer r, Material m, bool reflections)
    {
        r.sharedMaterials = Enumerable.Repeat(m, Mathf.Max(1, r.sharedMaterials.Length)).ToArray();
        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        r.reflectionProbeUsage = reflections ? UnityEngine.Rendering.ReflectionProbeUsage.BlendProbes : UnityEngine.Rendering.ReflectionProbeUsage.Off;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        GameObjectUtility.SetStaticEditorFlags(r.gameObject, 0);
    }

    // ================================================================================================= rice cooker
    static void RiceCooker()
    {
        var root = GameObject.Find("TableFood")?.transform.Find("RiceCooker");
        if (root == null) root = GameObject.Find("RiceCooker")?.transform;
        if (root == null) { log.Add("no RiceCooker: cooker left as it is"); return; }
        var src = Model(CookerFbx); if (src == null) return;
        var srcParts = src.GetComponentsInChildren<MeshFilter>(true).Select(m => m.name).ToList();
        if (!srcParts.Contains("cooker_lid") || !srcParts.Contains("cooker_rice") || !srcParts.Contains("cooker_panel"))
        { log.Add("ricecooker.fbx is not the round 14 model (parts " + string.Join(",", srcParts) + "): cooker left as it is"); return; }
        var mat = CookerMat();
        var riceMat = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "Food_rice.mat");

        // the old model out (R9Cook's "ricecooker(Clone)"), the rice material it wore kept if Food_rice is missing
        foreach (var old in Enumerable.Range(0, root.childCount).Select(i => root.GetChild(i)).Where(t => t.name.StartsWith("ricecooker(")).ToList())
        {
            if (riceMat == null) riceMat = old.GetComponentsInChildren<Renderer>(true).Where(r => r.name.StartsWith("cooker_rice")).Select(r => r.sharedMaterial).FirstOrDefault();
            Object.DestroyImmediate(old.gameObject);
        }
        if (riceMat == null) { riceMat = mat; log.Add("WARNING no Food_rice material: the rice wears the cooker atlas"); }

        var model = Inst(src, root, "ricecooker(Clone)").transform;
        foreach (var r in model.GetComponentsInChildren<Renderer>(true))
        {
            bool isRice = r.name.StartsWith("cooker_rice");
            Dress(r, isRice ? riceMat : mat, !isRice);
            if (isRice) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        Renderer Part(string p) => model.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name.StartsWith(p));
        var body = Part("cooker_body"); var rice = Part("cooker_rice"); var panel = Part("cooker_panel"); var lid = Part("cooker_lid");
        if (body == null || rice == null || panel == null || lid == null) { log.Add("rice cooker parts missing"); return; }

        // upright: the model's own up (its rice above its body's middle) turned to the world's up (as R9Cook #20)
        var upL = model.InverseTransformPoint(rice.bounds.center) - model.InverseTransformPoint(body.bounds.center);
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
            Vector3 across = sz.x < sz.z ? top.transform.right : top.transform.forward;
            across.y = 0; across.Normalize();
            var tc = tb != null ? top.transform.TransformPoint(tb.center) : top.transform.position;
            float side = Vector3.Dot(root.position - tc, across);
            want = across * (side >= 0 ? 1f : -1f);
        }
        if (front.sqrMagnitude > 1e-6f && want.sqrMagnitude > 1e-6f) model.RotateAround(body.bounds.center, Vector3.up, Vector3.SignedAngle(front, want, Vector3.up));
        // the body's base centre on the root
        var bl = LocalBounds(root, new[] { body });
        model.position += root.TransformVector(-new Vector3(bl.center.x, bl.min.y, bl.center.z));
        bl = LocalBounds(root, new[] { body }); var rl = LocalBounds(root, new[] { rice });

        // the rice surface marker (CookSpoon.cooker), the collider and the steam
        var riceTop = root.Find("RiceTop");
        if (riceTop == null) { riceTop = new GameObject("RiceTop").transform; riceTop.SetParent(root, false); riceTop.gameObject.layer = root.gameObject.layer; }
        riceTop.localPosition = new Vector3(rl.center.x, rl.max.y, rl.center.z); riceTop.localRotation = Quaternion.identity;
        var box = root.Find("RiceCookerBox");
        if (box != null)
        {
            var bc = R6Ens.Get<BoxCollider>(box.gameObject);
            // turned with the model (its handles along the box's x), as wide as the shell, up to the rice
            var fwL = root.InverseTransformDirection(want.sqrMagnitude > 1e-6f ? want.normalized : root.forward); fwL.y = 0;
            box.localPosition = Vector3.zero; box.localRotation = fwL.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(fwL.normalized, Vector3.up) : Quaternion.identity;
            var bb = LocalBounds(box, new[] { body }); var rb = LocalBounds(box, new[] { rice });
            float shell = Mathf.Min(bb.size.x, bb.size.z) * 0.97f;
            float h = Mathf.Max(0.02f, rb.center.y - bb.min.y);
            bc.center = new Vector3(bb.center.x, bb.min.y + h * 0.5f, bb.center.z); bc.size = new Vector3(shell, h, shell);
            EditorUtility.SetDirty(bc);
        }
        var steam = root.Find("RiceSteam");
        if (steam != null) steam.position = riceTop.position + Vector3.up * 0.01f;

        // every rice spoon: the new rice; the one by this cooker stands in it, handle leaning out over the front rim (R9Cook #20)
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
                    Vector3 tipL = headL; float far = -1f;
                    foreach (var p in spMesh.sharedMesh.vertices)
                    {
                        var q = sp.transform.InverseTransformPoint(spMesh.transform.TransformPoint(p));
                        float d = (q - headL).sqrMagnitude; if (d > far) { far = d; tipL = q; }
                    }
                    if (far < 0.01f) log.Add("spoon " + sp.name + ": no vertices read, left where it is");
                    else
                    {
                        var A = (tipL - headL).normalized;
                        var fw = want.sqrMagnitude > 1e-6f ? want.normalized : Vector3.forward;
                        var D = (fw * 0.55f + Vector3.up * 0.84f).normalized;
                        sp.transform.rotation = Quaternion.LookRotation(D, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(A, Vector3.up));
                        var target = riceTop.position + Vector3.up * 0.012f - fw * 0.02f;
                        sp.transform.position += target - sp.head.position;
                        var rbd = sp.GetComponent<Rigidbody>(); if (rbd != null) rbd.isKinematic = true;
                        spoons++;
                    }
                }
            }
            UdonSharpEditorUtility.CopyProxyToUdon(sp);
            EditorUtility.SetDirty(sp);
        }

        // the lid: behind the cooker as modelled; else turned 35 degrees either way, to the first spot that touches nothing
        var pivot = body.bounds.center;
        var others = Object.FindObjectsOfType<Renderer>(false)
            .Where(r => r != null && r.enabled && !r.transform.IsChildOf(root) && r.GetComponentInParent<CookSpoon>() == null
                        && r.bounds.size.x < 0.6f && r.bounds.size.y < 0.6f && r.bounds.size.z < 0.6f
                        && Vector3.Distance(r.bounds.center, pivot) < 1.0f).ToList();
        string lidHow = null; var lid0Pos = lid.transform.position; var lid0Rot = lid.transform.rotation;
        foreach (float ang in new[] { 0f, 35f, -35f })
        {
            lid.transform.SetPositionAndRotation(lid0Pos, lid0Rot);
            lid.transform.RotateAround(pivot, Vector3.up, ang);
            var lb = lid.bounds; lb.Expand(-0.004f);
            var hits = others.Where(r => r.bounds.Intersects(lb)).Select(r => r.name).Distinct().ToList();
            if (hits.Count == 0) { lidHow = ang == 0f ? "behind the cooker" : "behind, turned " + ang.ToString("+0;-0") + " deg"; break; }
            if (ang == -35f) { lid.transform.SetPositionAndRotation(lid0Pos, lid0Rot); lidHow = "behind the cooker (WARNING it touches " + string.Join(", ", hits) + ")"; }
        }

        EditorUtility.SetDirty(root.gameObject);
        log.Add("rice cooker swapped (National cooker, " + model.GetComponentsInChildren<MeshFilter>(true).Sum(m => m.sharedMesh != null ? m.sharedMesh.triangles.Length / 3 : 0)
                + " tris), panel toward the bench (" + want.ToString("F2") + "), body " + bl.size.ToString("F3") + ", rice top " + riceTop.position.ToString("F3")
                + " r " + Mathf.Min(rl.extents.x, rl.extents.z).ToString("F3") + ", spoons in the rice " + spoons + ", lid " + lidHow);
    }

    // ================================================================================================= sardines
    static void Sardines()
    {
        var src = Model(FishFbx); if (src == null) return;
        var mat = FishMat();
        int tins = 0, fishDone = 0;
        foreach (var st in Object.FindObjectsOfType<SardineTin>(true))
        {
            UdonSharpEditorUtility.CopyUdonToProxy(st);
            var g = st.transform;
            var lids = st.lidSegs;
            if (lids == null || lids.Length < 2 || lids[0] == null || lids[1] == null || st.fish == null) { log.Add(g.name + ": no lid strips or fish, skipped"); continue; }
            // the tin's frame as R9Pantry: d along the tin (hinge -> ring), a across, its floor
            var d = g.InverseTransformDirection(lids[1].position - lids[0].position); d.y = 0f; d.Normalize();
            var a = Vector3.Cross(d, Vector3.up).normalized;
            if ((Quaternion.AngleAxis(20f, a) * d).y < 0f) a = -a;
            var model = g.Find("tin");
            Transform bodyT = model != null ? model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "tin_body") : null;
            var bb = LocalBounds(g, (bodyT != null ? bodyT : (model != null ? model : g)).GetComponentsInChildren<Renderer>(true));
            float floor = st.tin != null ? st.tin.surfaceY : bb.min.y + 0.003f;
            var spots = new Vector3[st.fish.Length]; var yaws = new float[st.fish.Length];
            for (int k = 0; k < st.fish.Length; k++)
            {
                var cf = st.fish[k];
                if (cf == null) continue;
                UdonSharpEditorUtility.CopyUdonToProxy(cf);
                var fg = cf.transform;
                // Form0 kept (CookFood.forms[0] points at it), its mesh refilled from the new model
                var f0 = (cf.forms != null && cf.forms.Length > 0 && cf.forms[0] != null) ? cf.forms[0].transform : fg.Find("Form0");
                if (f0 == null) { log.Add(fg.name + ": no Form0, skipped"); continue; }
                bool wasActive = f0.gameObject.activeSelf;
                for (int i = f0.childCount - 1; i >= 0; i--) Object.DestroyImmediate(f0.GetChild(i).gameObject);
                var tmp = Inst(src, fg, "_r9swap_tmp");
                f0.localPosition = Vector3.zero; f0.localRotation = src.transform.localRotation; f0.localScale = src.transform.localScale;
                foreach (var t in Enumerable.Range(0, tmp.transform.childCount).Select(i => tmp.transform.GetChild(i)).ToList()) t.SetParent(f0, false);
                Object.DestroyImmediate(tmp);
                foreach (var r in f0.GetComponentsInChildren<Renderer>(true)) { Dress(r, mat, false); r.gameObject.layer = fg.gameObject.layer; }
                // real size (rescaled only when off by more than 3 %: a unit mix-up), base centre on the fish's origin
                var fb = LocalBounds(fg, f0.GetComponentsInChildren<Renderer>(true));
                float longest = Mathf.Max(fb.size.x, Mathf.Max(fb.size.y, fb.size.z));
                if (longest > 1e-4f && Mathf.Abs(longest / FishLength - 1f) > 0.03f) { f0.localScale *= FishLength / longest; log.Add(fg.name + " rescaled x" + (FishLength / longest).ToString("F3")); }
                fb = LocalBounds(fg, f0.GetComponentsInChildren<Renderer>(true));
                f0.localPosition -= new Vector3(fb.center.x, fb.min.y, fb.center.z);
                fb = LocalBounds(fg, f0.GetComponentsInChildren<Renderer>(true));
                f0.gameObject.SetActive(wasActive);
                // where it lies in the tin
                var len = fb.size.x >= fb.size.z ? Vector3.right : Vector3.forward;
                float yaw = Vector3.SignedAngle(len, d, Vector3.up) + (k == 1 ? 180f : 0f);
                var spot = new Vector3(bb.center.x, floor + 0.0003f, bb.center.z) + a * (FishGap * (k - 1));
                spots[k] = spot; yaws[k] = yaw;
                if (!cf.alive) fg.SetPositionAndRotation(g.TransformPoint(spot), g.rotation * Quaternion.Euler(0f, yaw, 0f));
                // its pickup box and CookFood's per-form numbers
                var fbc = R6Ens.Get<BoxCollider>(fg.gameObject);
                fbc.center = fb.center; fbc.size = Vector3.Max(fb.size, new Vector3(0.02f, 0.008f, 0.02f));
                if (cf.formHeight != null && cf.formHeight.Length > 0) cf.formHeight[0] = Mathf.Min(fb.size.y, 0.08f);
                if (cf.boxCenter != null && cf.boxCenter.Length > 0) cf.boxCenter[0] = fbc.center;
                if (cf.boxSize != null && cf.boxSize.Length > 0) cf.boxSize[0] = fbc.size;
                UdonSharpEditorUtility.CopyProxyToUdon(cf);
                EditorUtility.SetDirty(fbc); EditorUtility.SetDirty(cf); EditorUtility.SetDirty(fg.gameObject);
                fishDone++;
            }
            st.fishSpot = spots; st.fishYaw = yaws;
            UdonSharpEditorUtility.CopyProxyToUdon(st);
            EditorUtility.SetDirty(st);
            tins++;
        }
        foreach (var t in Object.FindObjectsOfType<Transform>(true).Where(t => t != null && t.name == "_r9swap_tmp").ToList()) Object.DestroyImmediate(t.gameObject);
        log.Add("sardines: " + fishDone + " fish in " + tins + " tins re-made from the scan (" + FishLength * 100f + " cm, " + FishGap * 1000f + " mm apart)");
    }

    // ================================================================================================= credits board
    static void Credits()
    {
        var board = Object.FindObjectsOfType<Transform>(true).FirstOrDefault(t => t.parent == null && t.name == CampCreditsBoard.Name);
        if (board == null) { log.Add("credits: no CreditsBoard in the scene: add the line by hand (" + CreditLine + ")"); return; }
        var card = board.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "card_models");
        if (card == null) { log.Add("credits: no card_models on the board"); return; }
        var texts = card.GetComponentsInChildren<Text>(true).Where(t => t.name == "col_a" || t.name == "col_b" || t.name == "body").ToList();
        if (texts.Count == 0) { log.Add("credits: card_models has no text"); return; }
        if (texts.Any(t => t.text.Contains("National cooker"))) { log.Add("credits: already there"); return; }
        // after the last entry: the second column when it has one, else the first (or the old single body)
        var into = texts.FirstOrDefault(t => t.name == "col_b" && t.text.Trim().Length > 0);
        if (into == null) into = texts.FirstOrDefault(t => t.name == "col_a");
        if (into == null) into = texts[0];
        into.text = into.text.TrimEnd() + (into.text.Trim().Length > 0 ? "\n\n" : "") + CreditLine;
        EditorUtility.SetDirty(into);
        // does it still fit? (R9Counsel took the scroll bar off when everything fitted)
        var content = board.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(t => t.name == "content");
        var view = board.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(t => t.name == "view");
        string fit = "";
        if (content != null && view != null)
        {
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            float h = LayoutUtility.GetPreferredHeight(content), vh = view.rect.height;
            bool scrolls = board.GetComponentsInChildren<ScrollRect>(true).Any();
            fit = scrolls ? " (the board scrolls)" : h <= vh + 1f ? " (" + h.ToString("F0") + " of " + vh.ToString("F0") + " mm: still fits)"
                : " (WARNING " + h.ToString("F0") + " mm of cards in a " + vh.ToString("F0") + " mm view with no scroll bar: re-run R9Counsel's credits step to rebuild the board with it)";
        }
        log.Add("credits: \"National cooker\" by biwochan (Blend Swap) added to the models card" + fit);
    }
}
