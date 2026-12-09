using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;

// Round 13 pantry notes (Cor's 12-03 09:29 VR test, triage #14 #15 #16 #23 #25), applied IN PLACE to the open scene
// (Assets/Campsite/TestForestVRC.unity). Idempotent: run it twice and nothing doubles; nothing already placed moves again.
// It does not save the scene.
//   #14  the BBQ, chili and mayo bottles get the round 13 meshes (same shapes, UVs the whole way round) and their own map
//        sets: the old label art printed on ambientCG Paper 001, a back label, glossy glass (BBQ, mayo) or squeeze-bottle
//        plastic (chili, ambientCG Plastic 013 A), reflection probes on. The cup noodles get a paper detail (Paper 001) and
//        the chicken tray a foam detail (ambientCG Styrofoam 001).
//   #15  the long-life food (cans and milk carton, SCAN_pantry_broth) is removed; two sardine tins take its place. Each is a
//        CookVessel (kind 4, takes only "sardine") with a SardineTin: Use while held peels the lid back (no sync of its own)
//        and wakes the three little fish inside (hidden CookFood "sardine" pickups, cookable in the skillet or the pot).
//   #16  a cooking pot (Poly Haven Pot Enamel 01, a CookVessel like the skillet: kind 0, heats on the fire, sizzle, steam and
//        smoke, tips its food into a bowl) on the fire ring opposite the skillet; an enamel (graniteware) bowl and a glazed
//        ceramic bowl (CookVessel bowls that take rice) on the picnic table.
//   #23  the egg carton goes (out of the kitchen's vessels; every food's vessel index is remapped); its six eggs lie loose on
//        their sides where it stood, still CookFood eggs.
//   #25  the hamburger buns (SCAN_buns) are removed.
public static class R9Pantry
{
    const string Models = "Assets/Cooking/Models/", Pan = Models + "food/pantry/", Sar = Models + "food/sardine/", Ware = Models + "cookware/";
    const string MatDir = "Assets/Cooking/Materials/", Scripts = "Assets/Cooking/Scripts/";
    const string FadeShader = "Campsite/Prop Fade", CookShader = "Campsite/Cook Food";
    static List<string> log;

    [MenuItem("Campsite/Patches/R9Pantry (bottles, sardines, pot, bowls, loose eggs)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        var scene = EditorSceneManager.GetActiveScene();
        if (!ProgramAssetReady()) return "[R9Pantry] " + string.Join("; ", log);
        if (Shader.Find(FadeShader) == null || Shader.Find(CookShader) == null) return "[R9Pantry] shader " + FadeShader + " or " + CookShader + " missing: nothing done";
        var kitchen = Object.FindObjectsOfType<CookKitchen>(true).OrderBy(k => k.transform.root.name == "CookingKit" ? 0 : 1).FirstOrDefault();
        if (kitchen == null) return "[R9Pantry] no CookKitchen in the open scene: nothing done";
        var table = GameObject.Find("TableFood");
        if (table == null) return "[R9Pantry] no TableFood: nothing done";
        UdonSharpEditorUtility.CopyUdonToProxy(kitchen);
        var watch = GameObject.Find("PickupGroundWatch")?.GetComponent<HeldGhost>();
        if (watch != null) UdonSharpEditorUtility.CopyUdonToProxy(watch);
        Physics.SyncTransforms();

        // ---- #14 bottles and packs --------------------------------------------------------------------------------------
        try { Bottles(); Packs(); }
        catch (System.Exception e) { log.Add("bottles: FAILED " + e.Message); Debug.LogException(e); }

        // ---- removals (positions kept for what takes their place) --------------------------------------------------------
        Vector3? brothAt = PosOf("SCAN_pantry_broth"), bunsAt = PosOf("SCAN_buns");
        int gone = 0;
        foreach (var n in new[] { "SCAN_pantry_broth", "SCAN_buns" })
            foreach (var t in Object.FindObjectsOfType<Transform>(true).Where(t => t != null && t.name == n).ToList()) { Object.DestroyImmediate(t.gameObject); gone++; }
        log.Add("removed long-life food + buns: " + gone);

        // ---- #23 the carton: its eggs let out, it leaves the kitchen ------------------------------------------------------
        var carton = table.transform.Find("PH_egg_carton");
        CookVessel cartonV = carton != null ? carton.GetComponent<CookVessel>() : null;
        Vector3 cartonAt = carton != null ? carton.position : Vector3.zero; Quaternion cartonRot = carton != null ? carton.rotation : Quaternion.identity;
        var eggs = table.GetComponentsInChildren<CookFood>(true).Where(f => f.name.StartsWith("Egg ") && !f.name.Contains(" piece ")).OrderBy(f => f.name).ToList();

        // ---- the kitchen's vessels: the carton out, every food's index remapped -----------------------------------------------
        var oldV = kitchen.vessels ?? new CookVessel[0];
        foreach (var v in oldV) if (v != null) UdonSharpEditorUtility.CopyUdonToProxy(v);
        var newV = new List<CookVessel>(); var map = new Dictionary<int, int>();
        for (int i = 0; i < oldV.Length; i++)
        {
            if (oldV[i] == null || oldV[i] == cartonV) { map[i] = -1; continue; }
            map[i] = newV.Count; newV.Add(oldV[i]);
        }
        int remapped = 0;
        foreach (var f in (kitchen.foods ?? new CookFood[0]).Where(f => f != null))
        {
            UdonSharpEditorUtility.CopyUdonToProxy(f);
            if (f.vesselIdx < 0) continue;
            int to = map.TryGetValue(f.vesselIdx, out var m2) ? m2 : -1;
            if (to == f.vesselIdx) continue;
            f.vesselIdx = to; if (to < 0) f.localPos = Vector3.zero;
            UdonSharpEditorUtility.CopyProxyToUdon(f); remapped++;
        }
        if (carton != null) { Object.DestroyImmediate(carton.gameObject); log.Add("egg carton removed"); }
        log.Add("vessels " + oldV.Length + " -> " + newV.Count + " before new ones, " + remapped + " food vessel indices remapped");

        // ---- the table's free spots ----------------------------------------------------------------------------------------
        var ghosts = new List<HeldGhost>();
        Occ occ = null;
        var topT = GameObject.Find("PicnicTableTop");
        if (topT != null && topT.GetComponent<BoxCollider>() != null) occ = new Occ(topT.transform, topT.GetComponent<BoxCollider>(), eggs.Select(e => e.transform).ToList());
        else log.Add("WARNING no PicnicTableTop: new things go where the old ones stood");

        // eggs: lying on their sides where the carton stood (only on the run that removed it)
        if (cartonV != null && eggs.Count > 0)
        {
            try { LooseEggs(eggs, cartonAt, cartonRot, occ); }
            catch (System.Exception e) { log.Add("eggs: FAILED " + e.Message); Debug.LogException(e); }
        }

        var fishAll = new List<CookFood>(); var vesselsAdd = new List<CookVessel>();
        // ---- #15 sardine tins ----------------------------------------------------------------------------------------------
        try
        {
            var mayo = GameObject.Find("PH_mayo");
            Vector3 pref = brothAt ?? (mayo != null ? mayo.transform.position + (topT != null ? topT.transform.forward : Vector3.forward) * 0.18f : table.transform.position);
            for (int i = 1; i <= 2; i++)
            {
                var (v, fish) = SardineTin(i, table.transform, kitchen, pref, occ, ghosts);
                if (v != null) { vesselsAdd.Add(v); fishAll.AddRange(fish); }
            }
        }
        catch (System.Exception e) { log.Add("sardines: FAILED " + e.Message); Debug.LogException(e); }

        // ---- #16 bowls and the pot ---------------------------------------------------------------------------------------------
        try
        {
            var plate = table.transform.Find("Plate");
            var b1 = Bowl("Enamel bowl", "bowl_enamel", 0.0055f, 0.06f, table.transform, kitchen, bunsAt ?? table.transform.position, occ, ghosts);
            var b2 = Bowl("Ceramic bowl", "bowl_ceramic", 0.0131f, 0.0667f, table.transform, kitchen, plate != null ? plate.position : (bunsAt ?? table.transform.position), occ, ghosts);
            if (b1 != null) vesselsAdd.Add(b1); if (b2 != null) vesselsAdd.Add(b2);
        }
        catch (System.Exception e) { log.Add("bowls: FAILED " + e.Message); Debug.LogException(e); }
        try { var pot = Pot(kitchen, ghosts); if (pot != null) vesselsAdd.Insert(0, pot); }
        catch (System.Exception e) { log.Add("pot: FAILED at " + potStep + ": " + e.Message); Debug.LogException(e); }

        // ---- the kitchen: new vessels after the old ones, the fish after every food -------------------------------------------
        foreach (var v in vesselsAdd) if (!newV.Contains(v)) newV.Add(v);
        kitchen.vessels = newV.ToArray();
        var foods = (kitchen.foods ?? new CookFood[0]).ToList();   // nothing is taken out: bread slices keep their indices
        foreach (var f in fishAll) if (f != null && !foods.Contains(f)) foods.Add(f);
        kitchen.foods = foods.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(kitchen); EditorUtility.SetDirty(kitchen);
        foreach (var v in newV) { UdonSharpEditorUtility.CopyUdonToProxy(v); if (v.kitchen != kitchen) { v.kitchen = kitchen; UdonSharpEditorUtility.CopyProxyToUdon(v); } }
        log.Add("kitchen: " + kitchen.vessels.Length + " vessels [" + string.Join(", ", kitchen.vessels.Select(v => v.name)) + "], " + kitchen.foods.Length + " foods");

        // ---- the ground watch: the new pickups on it, the removed ones off ---------------------------------------------------
        if (watch != null)
        {
            var list = (watch.all ?? new HeldGhost[0]).ToList(); int before = list.Count;
            list = list.Where(h => h != null).ToList(); int nulls = before - list.Count;
            foreach (var h in ghosts) if (h != null && !list.Contains(h)) list.Add(h);
            watch.all = list.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch); EditorUtility.SetDirty(watch);
            log.Add("PickupGroundWatch " + before + " -> " + list.Count + " (" + nulls + " removed pickups dropped)");
        }
        else log.Add("WARNING no PickupGroundWatch");

        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(scene);
        var s = "[R9Pantry] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    // ================================================================================================================= assets
    static bool ProgramAssetReady()
    {
        const string asset = Scripts + "SardineTin.asset";
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(asset) != null) return true;
        var src = AssetDatabase.LoadAssetAtPath<MonoScript>(Scripts + "SardineTin.cs");
        if (src == null) { log.Add("missing " + Scripts + "SardineTin.cs: nothing done"); return false; }
        var pa = ScriptableObject.CreateInstance<UdonSharpProgramAsset>(); pa.sourceCsScript = src;
        AssetDatabase.CreateAsset(pa, asset); AssetDatabase.SaveAssets();
        log.Add("made program asset " + asset + ": compile U# (UdonSharpCompilerV1.CompileSync) and run this patch again");
        return false;
    }

    static Texture2D Tex(string path, bool normal = false, bool linear = false, int max = 1024)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) { log.Add("WARNING no texture " + path); return null; }
        bool dirty = false;
        if (normal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; dirty = true; }
        if (!normal && linear && ti.sRGBTexture) { ti.sRGBTexture = false; dirty = true; }
        if (ti.maxTextureSize != max) { ti.maxTextureSize = max; dirty = true; }
        if (!ti.mipmapEnabled) { ti.mipmapEnabled = true; dirty = true; }
        if (!ti.streamingMipmaps) { ti.streamingMipmaps = true; dirty = true; }
        if (ti.textureCompression != TextureImporterCompression.Compressed) { ti.textureCompression = TextureImporterCompression.Compressed; dirty = true; }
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

    // a Campsite/Prop Fade material (Light Volumes aware): albedo, optional normal, metallic (R) / smoothness (A), occlusion (G)
    static Material Fade(string name, string albedo, string normal, string mg, string ao, float gloss = 0.3f, int max = 1024)
    {
        string path = MatDir + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        var sh = Shader.Find(FadeShader);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh; m.enableInstancing = true; m.color = Color.white;
        m.mainTexture = albedo != null ? Tex(albedo, max: max) : null;
        var n = normal != null ? Tex(normal, true, max: max) : null;
        if (n != null) { m.SetTexture("_BumpMap", n); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP"); } else { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
        var g = mg != null ? Tex(mg, linear: true, max: max) : null;
        if (g != null) { m.SetTexture("_MetallicGlossMap", g); m.SetFloat("_GlossMapScale", 1f); m.SetFloat("_SmoothnessTextureChannel", 0f); m.EnableKeyword("_METALLICGLOSSMAP"); }
        else { m.SetTexture("_MetallicGlossMap", null); m.DisableKeyword("_METALLICGLOSSMAP"); m.SetFloat("_Glossiness", gloss); m.SetFloat("_Metallic", 0f); }
        var o = ao != null ? Tex(ao, linear: true, max: max) : null;
        if (o != null) { m.SetTexture("_OcclusionMap", o); m.SetFloat("_OcclusionStrength", 1f); m.EnableKeyword("_PROPFADE_OCCLUSION"); } else { m.SetTexture("_OcclusionMap", null); m.DisableKeyword("_PROPFADE_OCCLUSION"); }
        m.DisableKeyword("_DETAIL_MULX2");
        EditorUtility.SetDirty(m);
        return m;
    }

    static void Dress(GameObject root, Material[] mats, bool reflections)
    {
        foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            r.sharedMaterials = Enumerable.Range(0, Mathf.Max(1, r.sharedMaterials.Length)).Select(i => mats[Mathf.Min(i, mats.Length - 1)]).ToArray();
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = reflections ? UnityEngine.Rendering.ReflectionProbeUsage.BlendProbes : UnityEngine.Rendering.ReflectionProbeUsage.Off;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            GameObjectUtility.SetStaticEditorFlags(r.gameObject, 0);
        }
    }

    // ================================================================================================================= helpers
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

    static Vector3? PosOf(string name)
    {
        var t = Object.FindObjectsOfType<Transform>(true).FirstOrDefault(x => x != null && x.name == name);
        return t != null ? t.position : (Vector3?)null;
    }

    static Transform Deep(Transform root, string name) => root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t != root && t.name == name);

    // an FBX instance (plain objects, no prefab link) under `parent`, keeping the model's own root rotation, no colliders
    static GameObject Inst(GameObject src, Transform parent, string name)
    {
        var g = (GameObject)Object.Instantiate(src);
        g.name = name;
        g.transform.SetParent(parent, false);
        g.transform.localPosition = Vector3.zero; g.transform.localRotation = src.transform.localRotation; g.transform.localScale = src.transform.localScale;
        foreach (var c in g.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        g.layer = parent.gameObject.layer;
        foreach (var t in g.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = parent.gameObject.layer;
        return g;
    }

    // scale an instance so its longest side is `size` (when it is off by more than 3 %: guards against unit mix-ups), then
    // stand its base centre on the parent's origin
    static void Seat(GameObject inst, Transform frame, float size)
    {
        var b = LocalBounds(frame, inst.GetComponentsInChildren<Renderer>(true));
        float longest = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
        if (size > 0f && longest > 1e-4f && Mathf.Abs(longest / size - 1f) > 0.03f) { inst.transform.localScale *= size / longest; log.Add(inst.name + " rescaled x" + (size / longest).ToString("F3")); }
        b = LocalBounds(frame, inst.GetComponentsInChildren<Renderer>(true));
        inst.transform.localPosition -= new Vector3(b.center.x, b.min.y, b.center.z);
    }

    static GameObject Child(Transform parent, string name, out bool made)
    {
        var t = parent.Find(name); made = t == null;
        if (t != null) return t.gameObject;
        var g = new GameObject(name); g.transform.SetParent(parent, false); g.layer = parent.gameObject.layer;
        return g;
    }

    // pickup basics copied from an existing pickup of the same kind (only when first added)
    static void PickupLike(GameObject g, GameObject like, string text, string use, bool kinematic = true)
    {
        var rb = g.GetComponent<Rigidbody>();
        if (rb == null) { rb = g.AddComponent<Rigidbody>(); var o = like != null ? like.GetComponent<Rigidbody>() : null; if (o != null) EditorUtility.CopySerialized(o, rb); }
        rb.isKinematic = kinematic;
        var pk = g.GetComponent<VRCPickup>();
        if (pk == null) { pk = g.AddComponent<VRCPickup>(); var o = like != null ? like.GetComponent<VRCPickup>() : null; if (o != null) EditorUtility.CopySerialized(o, pk); }
        pk.InteractionText = text; pk.UseText = use; pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes;
        if (like != null) g.layer = like.layer;
    }

    static HeldGhost Ghost(GameObject g, List<HeldGhost> ghosts)
    {
        var watch = GameObject.Find("PickupGroundWatch")?.GetComponent<HeldGhost>();
        var hg = g.GetComponent<HeldGhost>();
        if (hg == null) hg = g.AddUdonSharpComponent<HeldGhost>(); else UdonSharpEditorUtility.CopyUdonToProxy(hg);
        if (watch != null) { hg.terrain = watch.terrain; hg.terrainMask = watch.terrainMask; hg.groundMask = watch.groundMask; }
        hg.solid = g.GetComponents<Collider>().ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(hg);
        ghosts.Add(hg);
        return hg;
    }

    static CookVessel Vessel(GameObject g, CookKitchen k, int kind, float innerR, float surfaceY, string only)
    {
        var v = g.GetComponent<CookVessel>();
        if (v == null) v = g.AddUdonSharpComponent<CookVessel>(); else UdonSharpEditorUtility.CopyUdonToProxy(v);
        v.kitchen = k; v.kind = kind; v.innerRadius = innerR; v.surfaceY = surfaceY; v.slots = new Vector3[0]; v.only = only;
        v.halfSize = Vector2.zero; v.riceMax = 4;
        UdonSharpEditorUtility.GetBackingUdonBehaviour(v).SyncMethod = VRC.SDKBase.Networking.SyncType.Continuous;
        return v;   // the caller finishes it and calls CopyProxyToUdon
    }

    // ================================================================================================================= #14
    static void Bottles()
    {
        foreach (var (go, n) in new[] { ("PH_sriracha", "chili_sauce"), ("PH_bbq_sauce", "bbq_sauce"), ("PH_mayo", "mayo") })
        {
            var g = GameObject.Find(go);
            if (g == null) { log.Add("no " + go); continue; }
            var mat = Fade("Bottle_" + n, Pan + "bottle_" + n + "_albedo.png", Pan + "bottle_" + n + "_normal.png", Pan + "bottle_" + n + "_mg.png", null);
            var model = g.transform.Find("bottle_r13");
            if (model == null)
            {
                var src = Model(Pan + "pantry_" + n + "_r13.fbx"); if (src == null) continue;
                var olds = Enumerable.Range(0, g.transform.childCount).Select(i => g.transform.GetChild(i)).Where(c => c.GetComponentInChildren<Renderer>(true) != null).ToList();
                var ob = LocalBounds(g.transform, olds.SelectMany(c => c.GetComponentsInChildren<Renderer>(true)));
                if (ob.size.y < 0.02f) { log.Add(go + ": old bottle not measurable, left as is"); continue; }
                var inst = Inst(src, g.transform, "bottle_r13");
                if (olds.Count == 1) inst.transform.localRotation = olds[0].localRotation;
                var nb = LocalBounds(g.transform, inst.GetComponentsInChildren<Renderer>(true));
                float k = ob.size.y / Mathf.Max(1e-4f, nb.size.y);
                inst.transform.localScale *= k;
                nb = LocalBounds(g.transform, inst.GetComponentsInChildren<Renderer>(true));
                inst.transform.localPosition += new Vector3(ob.center.x - nb.center.x, ob.min.y - nb.min.y, ob.center.z - nb.center.z);
                foreach (var o in olds) Object.DestroyImmediate(o.gameObject);
                model = inst.transform;
                log.Add(go + ": round 13 bottle in (fit x" + k.ToString("F3") + ", " + (nb.size * 1000f).ToString("F0") + " mm)");
            }
            Dress(model.gameObject, new[] { mat }, true);
        }
    }

    static void Packs()
    {
        var atlas = Pan + "pantry_albedo.png";
        Material Detail(string name, string kind, float gloss, float tiling)
        {
            var m = Fade(name, atlas, null, null, null, gloss, 2048);
            m.SetTexture("_DetailAlbedoMap", Tex(Pan + kind + "_detail.png", max: 512));
            m.SetTexture("_DetailNormalMap", Tex(Pan + kind + "_detail_normal.png", true, max: 512));
            m.SetTextureScale("_DetailAlbedoMap", new Vector2(tiling, tiling)); m.SetFloat("_DetailNormalMapScale", 0.8f); m.SetFloat("_UVSec", 0f);
            m.EnableKeyword("_DETAIL_MULX2"); EditorUtility.SetDirty(m);
            return m;
        }
        var paper = Detail("Pantry_paper", "pantry_paper", 0.3f, 10f);
        var foam = Detail("Pantry_foam", "pantry_foam", 0.12f, 8f);
        int n = 0;
        foreach (var go in new[] { "PH_top_ramen", "PH_cup_noodles_2", "PH_cup_noodles_3" })
        { var g = GameObject.Find(go); if (g != null) { Dress(g, new[] { paper }, false); n++; } }
        var tray = GameObject.Find("PH_chicken_tray"); if (tray != null) { Dress(tray, new[] { foam }, false); n++; }
        log.Add("packs re-dressed (paper / foam detail): " + n);
    }

    // ================================================================================================================= table spots
    // the picnic table's top as a grid in its own frame: what stands on it (renderer footprints) is taken, new things go to
    // the free spot nearest where they are wanted
    class Occ
    {
        public Transform t; public float topY; Vector2 half; readonly List<Rect> taken = new List<Rect>();
        public Occ(Transform top, BoxCollider bc, List<Transform> ignore)
        {
            t = top; topY = bc.center.y + bc.size.y * 0.5f; half = new Vector2(bc.size.x * 0.5f - 0.03f, bc.size.z * 0.5f - 0.03f);
            float wy = t.TransformPoint(new Vector3(0, topY, 0)).y;
            foreach (var r in Object.FindObjectsOfType<Renderer>())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || r is ParticleSystemRenderer) continue;
                if (ignore.Any(i => r.transform.IsChildOf(i))) continue;
                var b = r.bounds;
                if (b.size.x > 0.6f || b.size.z > 0.6f || b.max.y < wy - 0.02f || b.min.y > wy + 0.4f) continue;
                var lc = t.InverseTransformPoint(b.center);
                if (Mathf.Abs(lc.x) > half.x + 0.15f || Mathf.Abs(lc.z) > half.y + 0.15f) continue;
                Take(b);
            }
        }
        public void Take(Bounds b)
        {
            float x0 = 1e9f, x1 = -1e9f, z0 = 1e9f, z1 = -1e9f;
            for (int k = 0; k < 8; k++)
            {
                var c = b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                var l = t.InverseTransformPoint(c); x0 = Mathf.Min(x0, l.x); x1 = Mathf.Max(x1, l.x); z0 = Mathf.Min(z0, l.z); z1 = Mathf.Max(z1, l.z);
            }
            taken.Add(Rect.MinMaxRect(x0, z0, x1, z1));
        }
        // a free table-local centre for a footprint of half size hx (across) x hz (along) near `want` (world); the world point on the top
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

    // stand `g` (already turned) with its renderers' base centre on world point p
    static void StandAt(GameObject g, Vector3 p, float lift = 0.0005f)
    {
        var rs = g.GetComponentsInChildren<Renderer>(false).Where(r => !(r is ParticleSystemRenderer)).ToList();
        if (rs.Count == 0) { g.transform.position = p; return; }
        var b = rs[0].bounds; foreach (var r in rs.Skip(1)) b.Encapsulate(r.bounds);
        g.transform.position += new Vector3(p.x - b.center.x, p.y + lift - b.min.y, p.z - b.center.z);
    }

    // ================================================================================================================= #23 eggs
    static void LooseEggs(List<CookFood> eggs, Vector3 at, Quaternion rot, Occ occ)
    {
        var offs = new[] { new Vector2(-0.035f, -0.05f), new Vector2(0.03f, -0.04f), new Vector2(-0.03f, 0.01f), new Vector2(0.04f, 0.02f), new Vector2(-0.02f, 0.065f), new Vector2(0.045f, 0.075f) };
        var yaws = new[] { 20f, -35f, 75f, 140f, -80f, 10f };
        for (int i = 0; i < eggs.Count; i++)
        {
            var e = eggs[i];
            UdonSharpEditorUtility.CopyUdonToProxy(e);
            e.vesselIdx = -1; e.baseIdx = -1; e.localPos = Vector3.zero;
            var rb = e.GetComponent<Rigidbody>(); if (rb != null) rb.isKinematic = true;
            var bc = e.GetComponent<BoxCollider>(); if (bc != null) { bc.isTrigger = false; bc.enabled = true; }
            // on its side: the egg's long axis (its local up) turned flat, then a turn about the table's up
            e.transform.rotation = rot * Quaternion.Euler(0f, yaws[i % yaws.Length], 0f) * Quaternion.Euler(90f, 0f, 0f);
            var o = offs[i % offs.Length];
            var want = at + rot * new Vector3(o.x, 0f, o.y);
            Vector3 p = occ != null ? occ.Spot(want, 0.03f, 0.03f) : want;
            StandAt(e.gameObject, p);
            UdonSharpEditorUtility.CopyProxyToUdon(e); EditorUtility.SetDirty(e);
        }
        log.Add("eggs: " + eggs.Count + " lying loose on the table");
    }

    // ================================================================================================================= #15 sardines
    static (CookVessel, List<CookFood>) SardineTin(int idx, Transform table, CookKitchen kitchen, Vector3 pref, Occ occ, List<HeldGhost> ghosts)
    {
        var tinFbx = Model(Sar + "sardine_tin.fbx"); var fishFbx = Model(Sar + "sardine.fbx");
        if (tinFbx == null || fishFbx == null) return (null, null);
        var tinMat = Fade("Sardine_tin", Sar + "sardine_tin_albedo.png", Sar + "sardine_tin_normal.png", Sar + "sardine_tin_mg.png", null);
        var lidMat = Fade("Sardine_lid", Sar + "sardine_lid_albedo.png", null, Sar + "sardine_lid_mg.png", null);
        var tray = table.Find("PH_chicken_tray")?.gameObject;
        var g = Child(table, "Sardine tin " + idx, out bool made);
        if (made && tray != null) g.transform.rotation = tray.transform.rotation;
        PickupLike(g, tray, "Sardine tin", "Peel open");

        // the model: body + the lid strips chained hinge to ring
        var model = g.transform.Find("tin");
        if (model == null) { model = Inst(tinFbx, g.transform, "tin").transform; Seat(model.gameObject, g.transform, 0.1074f); }
        var lids = Enumerable.Range(0, 8).Select(i => Deep(model, "lid_" + i)).ToArray();
        if (lids.Any(l => l == null)) { log.Add("sardine tin model has no lid_0..lid_7"); return (null, null); }
        for (int i = 1; i < lids.Length; i++) if (lids[i].parent != lids[i - 1]) lids[i].SetParent(lids[i - 1], true);
        var body = Deep(model, "tin_body");
        Dress(model.gameObject, new[] { lidMat }, true);
        if (body != null) Dress(body.gameObject, new[] { tinMat }, true);

        // its frame: d along the tin (hinge -> ring), a across (the peel axis), floor
        var d = g.transform.InverseTransformDirection(lids[1].position - lids[0].position); d.y = 0f; d.Normalize();
        if (made)
        {
            // long side across the table
            var tableRight = occ != null ? occ.t.right : Vector3.right;
            var dW = g.transform.TransformDirection(d);
            float yaw0 = Vector3.SignedAngle(new Vector3(dW.x, 0f, dW.z), new Vector3(tableRight.x, 0f, tableRight.z), Vector3.up);
            g.transform.rotation = Quaternion.Euler(0f, yaw0 + (idx == 2 ? 180f : 0f), 0f) * g.transform.rotation;
        }
        var a = Vector3.Cross(d, Vector3.up).normalized;
        if ((Quaternion.AngleAxis(20f, a) * d).y < 0f) a = -a;
        var bb = LocalBounds(g.transform, (body != null ? body : model).GetComponentsInChildren<Renderer>(true));
        float floor = bb.min.y + 0.003f * bb.size.y / 0.0214f;

        var bc = R6Ens.Get<BoxCollider>(g); bc.center = bb.center; bc.size = bb.size; bc.isTrigger = false; bc.enabled = true;
        var v = Vessel(g, kitchen, 4, 0.045f, floor, "sardine");
        v.riceMound = null; v.sizzle = null; v.steam = null; v.smoke = null;
        UdonSharpEditorUtility.CopyProxyToUdon(v);

        // the fish: hidden CookFood pickups, side by side in the tin, heads and tails alternating
        var fishMat = FishMat();
        var fish = new List<CookFood>(); var spots = new List<Vector3>(); var yawL = new List<float>();
        var patty = table.Find("Burger patty 1")?.gameObject;
        for (int k = 0; k < 3; k++)
        {
            var name = "Sardine " + idx + (char)('a' + k);
            var fg = Child(table, name, out bool fmade);
            PickupLike(fg, patty, "Sardine", "");
            fg.GetComponent<VRCPickup>().pickupable = false;
            var f0 = fg.transform.Find("Form0");
            if (f0 == null) { f0 = Inst(fishFbx, fg.transform, "Form0").transform; Seat(f0.gameObject, fg.transform, 0.079f); }
            Dress(f0.gameObject, new[] { fishMat }, false);
            // the fish model's own length axis (root frame) -> along the tin, odd ones turned round
            var fb = LocalBounds(fg.transform, f0.GetComponentsInChildren<Renderer>(true));
            var len = fb.size.x >= fb.size.z ? Vector3.right : Vector3.forward;
            float yaw = Vector3.SignedAngle(len, d, Vector3.up) + (k == 1 ? 180f : 0f);
            var spot = new Vector3(bb.center.x, floor + 0.0003f, bb.center.z) + a * (0.019f * (k - 1));
            spots.Add(spot); yawL.Add(yaw);
            fg.transform.SetPositionAndRotation(g.transform.TransformPoint(spot), g.transform.rotation * Quaternion.Euler(0f, yaw, 0f));
            var fbc = R6Ens.Get<BoxCollider>(fg);
            fb = LocalBounds(fg.transform, f0.GetComponentsInChildren<Renderer>(true));
            fbc.center = fb.center; fbc.size = Vector3.Max(fb.size, new Vector3(0.02f, 0.008f, 0.02f)); fbc.isTrigger = false; fbc.enabled = false;
            var cf = fg.GetComponent<CookFood>();
            if (cf == null) cf = fg.AddUdonSharpComponent<CookFood>(); else UdonSharpEditorUtility.CopyUdonToProxy(cf);
            cf.kitchen = kitchen; cf.kind = "sardine"; cf.forms = new[] { f0.gameObject };
            cf.spreadForm = new[] { false }; cf.knifeNext = new[] { -1 }; cf.handNext = new[] { -1 };
            cf.formHeight = new[] { Mathf.Min(fb.size.y, 0.08f) }; cf.boxCenter = new[] { fbc.center }; cf.boxSize = new[] { fbc.size };
            cf.rawColor = Color.white; cf.cookedColor = Color.white; cf.speed = 1.3f; cf.coalChar = 1.2f; cf.cookShader = true; cf.chopsNeeded = 3; cf.isBase = false;
            cf.split = new CookFood[0]; cf.splitForm = 1; cf.splitOffset = new Vector3[0]; cf.spawnForm = 0;
            cf.form = 0; cf.cook = 0f; cf.vesselIdx = -1; cf.baseIdx = -1; cf.localPos = Vector3.zero; cf.alive = false; cf.chops = 0;
            UdonSharpEditorUtility.GetBackingUdonBehaviour(cf).SyncMethod = VRC.SDKBase.Networking.SyncType.Manual;
            UdonSharpEditorUtility.CopyProxyToUdon(cf);
            f0.gameObject.SetActive(false);
            Ghost(fg, ghosts);
            fish.Add(cf);
        }

        var st = g.GetComponent<SardineTin>();
        if (st == null) st = g.AddUdonSharpComponent<SardineTin>(); else UdonSharpEditorUtility.CopyUdonToProxy(st);
        st.tin = v; st.fish = fish.ToArray(); st.fishSpot = spots.ToArray(); st.fishYaw = yawL.ToArray(); st.lidSegs = lids;
        st.peelAxis = lids[0].InverseTransformDirection(g.transform.TransformDirection(a)).normalized;
        st.bend = 30f; st.firstBend = 22f; st.peelTime = 1.2f;
        UdonSharpEditorUtility.CopyProxyToUdon(st);
        Ghost(g, ghosts);

        if (made)
        {
            // footprint in the table's frame: the tin's length lies across the table
            float hx = (Mathf.Abs(d.x) * bb.size.x + Mathf.Abs(d.z) * bb.size.z) * 0.5f + 0.004f, hz = (Mathf.Abs(a.x) * bb.size.x + Mathf.Abs(a.z) * bb.size.z) * 0.5f + 0.004f;
            var p = occ != null ? occ.Spot(pref, hx, hz) : pref;
            StandAt(g, p);
            // the hidden fish follow the tin to its spot
            for (int k = 0; k < fish.Count; k++) fish[k].transform.SetPositionAndRotation(g.transform.TransformPoint(spots[k]), g.transform.rotation * Quaternion.Euler(0f, yawL[k], 0f));
            log.Add(g.name + " placed at " + g.transform.position.ToString("F2"));
        }
        EditorUtility.SetDirty(g);
        log.Add(g.name + ": tin " + (bb.size * 1000f).ToString("F0") + " mm, floor " + (floor * 1000f).ToString("F1") + " mm, 3 fish, peel axis " + st.peelAxis.ToString("F2"));
        return (v, fish);
    }

    static Material FishMat()
    {
        string path = MatDir + "CookF_sardine.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find(CookShader)); AssetDatabase.CreateAsset(m, path); }
        m.shader = Shader.Find(CookShader);
        m.SetTexture("_MainTex", Tex(Sar + "sardine_albedo.png", max: 512));
        m.SetTexture("_CookTex", Tex(Sar + "sardine_cooked.png", max: 512));
        m.SetColor("_RawTint", Color.white);
        m.SetFloat("_Glossiness", 0.62f); m.SetFloat("_CookGloss", 0.35f);
        var n = Tex(Sar + "sardine_normal.png", true, max: 512);
        if (n != null) { m.SetTexture("_BumpMap", n); m.SetFloat("_BumpScale", 0.6f); m.EnableKeyword("_NORMALMAP"); }
        m.enableInstancing = true; EditorUtility.SetDirty(m);
        return m;
    }

    // ================================================================================================================= #16 bowls, pot
    static CookVessel Bowl(string name, string file, float floor, float height, Transform table, CookKitchen kitchen, Vector3 pref, Occ occ, List<HeldGhost> ghosts)
    {
        var src = Model(Ware + "bowls/" + file + ".fbx"); if (src == null) return null;
        var mat = Fade(file == "bowl_enamel" ? "Bowl_enamel" : "Bowl_ceramic", Ware + "bowls/" + file + "_albedo.png", Ware + "bowls/" + file + "_normal.png", Ware + "bowls/" + file + "_mg.png", null);
        var like = (kitchen.vessels ?? new CookVessel[0]).FirstOrDefault(x => x != null && x.kind == 1 && x.riceMound != null);
        if (like != null) UdonSharpEditorUtility.CopyUdonToProxy(like);
        var g = Child(table, name, out bool made);
        if (made && occ != null) g.transform.rotation = occ.t.rotation;
        PickupLike(g, like != null ? like.gameObject : null, name, "");
        var model = g.transform.Find(file);
        if (model == null) { model = Inst(src, g.transform, file).transform; Seat(model.gameObject, g.transform, 0.15f); }
        Dress(model.gameObject, new[] { mat }, true);
        var bb = LocalBounds(g.transform, model.GetComponentsInChildren<Renderer>(true));
        float k = bb.size.y / height;
        var bc = R6Ens.Get<BoxCollider>(g); bc.center = bb.center; bc.size = bb.size; bc.isTrigger = false; bc.enabled = true;
        var v = Vessel(g, kitchen, 1, bb.size.x * 0.5f * 0.83f, bb.min.y + floor * k, "");
        // cooked rice: a copy of the wooden bowl's dome (the spoon serves into it)
        var rice = g.transform.Find("Rice");
        if (rice == null && like != null && like.riceMound != null)
        {
            var rg = (GameObject)Object.Instantiate(like.riceMound.gameObject, g.transform); rg.name = "Rice"; rice = rg.transform;
        }
        if (rice != null) { rice.localPosition = new Vector3(bb.center.x, v.surfaceY, bb.center.z); rice.localRotation = Quaternion.identity; rice.gameObject.SetActive(false); }
        v.riceMound = rice; v.sizzle = null; v.steam = null; v.smoke = null;
        UdonSharpEditorUtility.CopyProxyToUdon(v);
        Ghost(g, ghosts);
        if (made)
        {
            var p = occ != null ? occ.Spot(pref, bb.size.x * 0.5f + 0.005f, bb.size.z * 0.5f + 0.005f) : pref;
            StandAt(g, p);
            log.Add(name + " placed at " + g.transform.position.ToString("F2"));
        }
        EditorUtility.SetDirty(g);
        log.Add(name + ": " + (bb.size * 1000f).ToString("F0") + " mm, inner r " + v.innerRadius.ToString("F3") + ", floor " + v.surfaceY.ToString("F3") + (rice != null ? ", takes rice" : ", NO rice dome"));
        return v;
    }

    // ---- the pot on its own (coordinator 12-03: re-runnable without the rest; idempotent) ---------------------------------
    public static string ApplyPot()
    {
        log = new List<string>();
        var scene = EditorSceneManager.GetActiveScene();
        if (Shader.Find(FadeShader) == null) return "[R9Pantry.Pot] shader " + FadeShader + " missing: nothing done";
        var kitchen = Object.FindObjectsOfType<CookKitchen>(true).OrderBy(k => k.transform.root.name == "CookingKit" ? 0 : 1).FirstOrDefault();
        if (kitchen == null) return "[R9Pantry.Pot] no CookKitchen: nothing done";
        UdonSharpEditorUtility.CopyUdonToProxy(kitchen);
        Physics.SyncTransforms();
        var ghosts = new List<HeldGhost>();
        CookVessel pot = null;
        try { pot = Pot(kitchen, ghosts); }
        catch (System.Exception e) { log.Add("pot: FAILED at " + potStep + ": " + e.Message); Debug.LogException(e); }
        if (pot != null)
        {
            var vs = (kitchen.vessels ?? new CookVessel[0]).Where(v => v != null).ToList();
            if (vs.Count != (kitchen.vessels ?? new CookVessel[0]).Length) log.Add("WARNING kitchen.vessels had empty entries: dropped (food vessel indices NOT remapped, check)");
            if (!vs.Contains(pot)) vs.Add(pot);
            kitchen.vessels = vs.ToArray();
            UdonSharpEditorUtility.CopyProxyToUdon(kitchen); EditorUtility.SetDirty(kitchen);
            log.Add("kitchen vessels: " + kitchen.vessels.Length + ", pot index " + System.Array.IndexOf(kitchen.vessels, pot));
            var watch = GameObject.Find("PickupGroundWatch")?.GetComponent<HeldGhost>();
            if (watch != null)
            {
                UdonSharpEditorUtility.CopyUdonToProxy(watch);
                var list = (watch.all ?? new HeldGhost[0]).Where(h => h != null).ToList();
                foreach (var h in ghosts) if (h != null && !list.Contains(h)) list.Add(h);
                watch.all = list.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch); EditorUtility.SetDirty(watch);
            }
        }
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(scene);
        var s = "[R9Pantry.Pot] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static string potStep = "";

    static CookVessel Pot(CookKitchen kitchen, List<HeldGhost> ghosts)
    {
        potStep = "model";
        var src = Model(Ware + "pot_enamel/pot_enamel.fbx"); if (src == null) return null;
        var mat = Fade("Pot_enamel", Ware + "pot_enamel/pot_enamel_diff_1k.jpg", Ware + "pot_enamel/pot_enamel_nor_gl_1k.jpg", Ware + "pot_enamel/pot_enamel_mg_1k.png", Ware + "pot_enamel/pot_enamel_ao_1k.png");
        potStep = "skillet";
        var vessels = (kitchen.vessels ?? new CookVessel[0]).Where(x => x != null).ToList();
        foreach (var x in vessels) UdonSharpEditorUtility.CopyUdonToProxy(x);
        var skillet = vessels.FirstOrDefault(x => x.kind == 0 && x.name == "Skillet") ?? vessels.FirstOrDefault(x => x.kind == 0 && !x.name.ToLower().Contains("pot"));
        var kitGo = GameObject.Find("CookingKit");
        Transform parent = kitGo != null ? kitGo.transform : (skillet != null ? skillet.transform.parent : null);
        if (parent == null) { log.Add("pot: no CookingKit and no skillet"); return null; }

        potStep = "object";
        var g = Child(parent, "Cooking pot", out bool made);
        PickupLike(g, skillet != null ? skillet.gameObject : null, "Cooking pot", "");
        var model = g.transform.Find("pot_enamel");
        if (model == null) { model = Inst(src, g.transform, "pot_enamel").transform; Seat(model.gameObject, g.transform, 0.2629f); }
        Dress(model.gameObject, new[] { mat }, true);
        var bb = LocalBounds(g.transform, model.GetComponentsInChildren<Renderer>(true));
        float k = bb.size.y > 1e-4f ? bb.size.y / 0.1316f : 1f;
        // grab it by the rim and handles (a band round the top), so food inside stays the nearer thing to a hand in the pot
        var bc = R6Ens.Get<BoxCollider>(g);
        bc.center = new Vector3(bb.center.x, bb.max.y - 0.02f * k, bb.center.z); bc.size = new Vector3(bb.size.x, 0.04f * k, bb.size.z); bc.isTrigger = false; bc.enabled = true;

        potStep = "vessel";
        var v = Vessel(g, kitchen, 0, 0.0802f * k * 0.92f, bb.min.y + 0.006f * k, "");
        v.riceMound = null;
        // sizzle (quieter: a simmer), steam and smoke: copies of the skillet's, when it has them
        Transform Copy(string n, Vector3 lp)
        {
            var t = g.transform.Find(n);
            if (t == null && skillet != null)
            {
                var s = skillet.transform.Find(n);
                if (s != null) { t = ((GameObject)Object.Instantiate(s.gameObject, g.transform)).transform; t.name = n; }
            }
            if (t != null) { t.localPosition = lp; t.localRotation = Quaternion.identity; }
            return t;
        }
        potStep = "sizzle/steam";
        var sz = Copy("sizzle", new Vector3(bb.center.x, v.surfaceY + 0.02f, bb.center.z));
        var stT = Copy("Steam", new Vector3(bb.center.x, bb.max.y - 0.01f, bb.center.z));
        var smT = Copy("Smoke", new Vector3(bb.center.x, bb.max.y - 0.01f, bb.center.z));
        v.sizzle = sz != null ? sz.GetComponent<AudioSource>() : null; v.sizzleVolume = 0.38f;
        v.steam = stT != null ? stT.GetComponent<ParticleSystem>() : null; v.smoke = smT != null ? smT.GetComponent<ParticleSystem>() : null;
        foreach (var ps in new[] { v.steam, v.smoke }) if (ps != null) { var sh = ps.shape; sh.radius = 0.065f * k; }
        v.steamRate = 18f; v.smokeRate = 8f;
        UdonSharpEditorUtility.CopyProxyToUdon(v);
        potStep = "ghost";
        Ghost(g, ghosts);

        // ---- where: on the ground inside the camp's fire ring, opposite the skillet --------------------------------------------
        potStep = "place";
        var fireT = kitGo != null ? kitGo.transform.Find("CookFire") : null;
        Vector3 c = fireT != null ? fireT.position : new Vector3(-84.0f, g.transform.position.y, -7.0f);
        bool placed = !made && HDist(g.transform.position, c) < 1.6f;   // a pot left half-made at the kit's origin by an earlier failed run is placed again
        if (!placed)
        {
            Vector3 off = skillet != null ? skillet.transform.position - c : new Vector3(0.6f, 0f, 0f); off.y = 0f;
            if (off.magnitude < 0.35f || off.magnitude > 0.95f) off = (off.sqrMagnitude > 1e-6f ? off.normalized : Vector3.right) * 0.62f;
            var dir = Quaternion.Euler(0f, 120f, 0f) * off;
            var xz = c + dir;
            float y = skillet != null ? skillet.transform.position.y : c.y;
            string on = "skillet height";
            // temporary colliders on the ring's rocks and ash bed (and the old scanned pit if it is still there) near the fire
            potStep = "place/colliders";
            var temps = new List<MeshCollider>();
            foreach (var mf in Object.FindObjectsOfType<MeshFilter>())
            {
                if (mf == null || mf.sharedMesh == null || !mf.gameObject.activeInHierarchy) continue;
                string n = mf.name.ToLower(), pn = mf.transform.parent != null ? mf.transform.parent.name.ToLower() : "";
                bool ring = n.StartsWith("rocks_lod0") || n.StartsWith("ash_bed") || pn.Contains("firering") || n.StartsWith("stone_fire_pit_lod0");
                if (!ring || HDist(mf.transform.position, c) > 2.0f || mf.GetComponent<Collider>() != null) continue;
                var mc = mf.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; temps.Add(mc);
            }
            Physics.SyncTransforms();
            potStep = "place/raycast";
            var hits = Physics.RaycastAll(new Vector3(xz.x, c.y + 2f, xz.z), Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore)
                .Where(h => h.collider != null && !h.collider.transform.IsChildOf(g.transform)
                            && (temps.Contains(h.collider as MeshCollider) || h.collider is TerrainCollider))
                .OrderBy(h => h.distance).ToList();
            if (hits.Count > 0) { y = hits[0].point.y; on = hits[0].collider.name; }
            foreach (var mc in temps) if (mc != null) Object.DestroyImmediate(mc);
            Physics.SyncTransforms();
            potStep = "place/move";
            g.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
            g.transform.position = new Vector3(xz.x, y, xz.z);
            g.transform.position += Vector3.up * (y - g.transform.TransformPoint(bb.min).y);   // its base on what is there
            log.Add("pot placed at " + g.transform.position.ToString("F3") + " on " + on + ", " + off.magnitude.ToString("F2") + " m from the fire (" + temps.Count + " temporary ring colliders)");
        }
        else log.Add("pot already placed at " + g.transform.position.ToString("F3") + " (not moved)");
        EditorUtility.SetDirty(g);
        log.Add("pot: " + (bb.size * 1000f).ToString("F0") + " mm, inner r " + v.innerRadius.ToString("F3") + ", floor " + v.surfaceY.ToString("F3") + ", sizzle " + (v.sizzle != null) + ", steam " + (v.steam != null));
        potStep = "done";
        return v;
    }

    static float HDist(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return Vector3.Distance(a, b); }
}
