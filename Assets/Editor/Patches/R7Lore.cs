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

// Round 7 lore (Cor 12-03 voice note), edited in place on the open scene (Assets/Campsite/TestForestVRC.unity).
// Idempotent: every part lives in its own container that a second run deletes and builds again the same way
// (deterministic placement); nothing else is duplicated. Does not save the scene.
//  1 buckets on the trees: 20 static wooden buckets (Poly Haven Wooden Bucket 01, Assets/Lore/Models/lore_bucket.fbx)
//    hung from nails in fir trunks along the loop trail, one per 1/20 of the loop, on the trail side, the bottom 2.0-2.4 m
//    over the ground; the bail tilted back toward the trunk (35-72 deg, so the bucket's back clears the bark measured
//    from the tree's own bark mesh); each has a ragged ~14 cm hole and a small one through its bottom (LoreKit/TreeBuckets)
//  2 the lake cabin (BuildingsKit/PierCabin) full of buckets with no holes: on the floor on a 0.36 m grid, stacked two or
//    three high along the walls, some on the table; the top ones hold soil (the fire bucket's soil mound), water (the
//    Bucket Water disc, unclipped) or moss and grass; a clear path from the door to the middle of the room; the chair and
//    the log stack go (the bed, the table and the stove stay) (PierCabin/R7Buckets)
//  3 a padlock on its door: a hasp on the leaf, a staple on the latch post, The Base Mesh padlock through it; CabinLock
//    (synced) keeps CabinDoor shut ("Locked", a rattle) until the key opens it; the shackle springs open and the padlock
//    drops onto the deck (PierCabin/R7Lock, CabinDoor/R7Hasp)
//  4 a fairy ring of 26 mushrooms (the KIRI mushroom scan, faintly glowing) on clear flat ground by the big tree, on its
//    trail side (LoreKit/FairyRing, FairyDig)
//  5 the fire kit's shovel back (FireShovel, kit_shovel), lying at the ring's edge, blade toward it (LoreKit/Shovel)
//  6 digging in the ring with it (three loads) grows a soil pile and turns up the key (LoreKit/FairyRing/CabinKey,
//    LoreKey, inactive until then); shovel and key get HeldGhost and join the PickupGroundWatch list
public static class R7Lore
{
    const int PickupLayer = 13, EnvironmentLayer = 11;
    const float Proximity = 4f;
    const string Dir = "Assets/Lore/", Gen = Dir + "Generated/", ModelDir = Dir + "Models/", ScriptDir = Dir + "Scripts/";
    const string CfGen = "Assets/CampfireTent/Generated/", CfModels = "Assets/CampfireTent/Models/", CsGen = "Assets/Campsite/Generated/";
    const string FadeShader = "Campsite/Prop Fade";
    const int TreeBucketCount = 20;
    static readonly List<string> log = new List<string>();

    // bucket model facts (lore_bucket.fbx, Tools~/lore_models_report.json)
    const float Rim = 0.349f, OuterR = 0.172f, PivotY = 0.3255f, InnerFloor = 0.05f;

    public static string Apply()
    {
        log.Clear(); lockComp = null;
        var scene = EditorSceneManager.GetActiveScene();
        ProgramAssetsCheck();
        Imports();
        if (!LoadAssets()) { string w = "[R7Lore] " + string.Join("; ", log); Debug.LogWarning(w); return w; }
        Physics.SyncTransforms();
        var root = SceneRoot("LoreKit");
        Step("tree buckets", () => TreeBuckets(root));
        Step("cabin buckets", CabinBuckets);
        Step("padlock", Padlock);
        Step("fairy ring", () => FairyRing(root));
        Step("held ghosts", Ghosts);
        EditorSceneManager.MarkSceneDirty(scene);
        string s = "[R7Lore] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    [MenuItem("Campsite/Patches/R7Lore (tree buckets, bucket cabin, padlock, fairy ring, shovel, key)")]
    static void Menu() { Apply(); }

    static void Step(string what, System.Action a)
    {
        try { a(); Physics.SyncTransforms(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); }
    }

    // ================================================================================================================
    // helpers
    // ================================================================================================================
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

    // a fresh container under `parent` (the old one, if any, is deleted)
    static Transform Fresh(Transform parent, string name)
    {
        for (int i = parent.childCount - 1; i >= 0; i--) if (parent.GetChild(i).name == name) Object.DestroyImmediate(parent.GetChild(i).gameObject);
        var t = new GameObject(name).transform; t.SetParent(parent, false); t.gameObject.layer = 0;
        return t;
    }

    static bool Under(Transform t, Transform root) { for (var p = t; p != null; p = p.parent) if (p == root) return true; return false; }

    static GameObject Model(Transform parent, string name, Mesh mesh, Vector3 pos, Quaternion rot, Vector3 scale, ShadowCastingMode shadows, params Material[] mats)
    {
        var g = new GameObject(name); g.layer = parent.gameObject.layer;
        g.transform.SetParent(parent, false); g.transform.localPosition = pos; g.transform.localRotation = rot; g.transform.localScale = scale;
        g.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = g.AddComponent<MeshRenderer>();
        var ms = new Material[Mathf.Max(1, mesh.subMeshCount)];
        for (int i = 0; i < ms.Length; i++) ms[i] = mats[Mathf.Min(i, mats.Length - 1)];
        r.sharedMaterials = ms; r.shadowCastingMode = shadows; r.receiveShadows = true;
        return g;
    }

    static void Static(Transform root)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);
    }

    static void Moving(Transform root)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
    }

    static void Lods(GameObject g, Renderer[] lod0, Renderer[] lod1, float h0, float h1)
    {
        var lg = R6Ens.Get<LODGroup>(g);
        lg.SetLODs(lod1 != null && lod1.Length > 0
            ? new[] { new LOD(h0, lod0), new LOD(h1, lod1) }
            : new[] { new LOD(h1, lod0) });
        lg.fadeMode = LODFadeMode.CrossFade; lg.animateCrossFading = true;
        lg.RecalculateBounds();
    }

    static float Hash01(float x, float z, int salt)
    {
        float h = Mathf.Sin(x * 12.9898f + z * 78.233f + salt * 37.719f) * 43758.5453f;
        return h - Mathf.Floor(h);
    }

    static Material MatAsset(string path, string shader)
    {
        var sh = Shader.Find(shader);
        if (sh == null) { log.Add($"WARNING shader {shader} not found, {path} uses {FadeShader}"); sh = Shader.Find(FadeShader); }
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        if (m.shader != sh) m.shader = sh;
        return m;
    }

    static Material Fade(string name, Texture alb, Texture nrm, Color tint, float metal, float smooth, Color emission = default, Texture emitMap = null)
    {
        var m = MatAsset(Gen + name + ".mat", FadeShader);
        m.SetTexture("_MainTex", alb); m.color = tint;
        if (nrm != null) { m.SetTexture("_BumpMap", nrm); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP"); }
        else { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
        m.SetFloat("_Metallic", metal); m.SetFloat("_Glossiness", smooth);
        if (emission.maxColorComponent > 0f)
        {
            m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", emission); m.SetTexture("_EmissionMap", emitMap);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        else { m.DisableKeyword("_EMISSION"); m.SetColor("_EmissionColor", Color.black); }
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    static void NormalMap(Texture t)
    {
        if (t == null) return;
        var ti = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(t)) as TextureImporter;
        if (ti != null && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); }
    }

    static void ProgramAssetsCheck()
    {
        foreach (var n in new[] { "CabinLock", "LoreKey", "FairyDig" })
            if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(ScriptDir + n + ".asset") == null)
                log.Add("WARNING no program asset " + ScriptDir + n + ".asset (make it and compile before this patch)");
    }

    // the importer rules (LoreImport does this on import; a model imported before it compiled is fixed here)
    static void Imports()
    {
        foreach (var n in new[] { "lore_bucket", "lore_padlock", "lore_key", "lore_mushroom" })
        {
            var mi = AssetImporter.GetAtPath(ModelDir + n + ".fbx") as ModelImporter;
            if (mi == null) { log.Add("WARNING missing " + ModelDir + n + ".fbx"); continue; }
            if (!mi.bakeAxisConversion || mi.materialImportMode != ModelImporterMaterialImportMode.None) { LoreImport.Apply(mi); mi.SaveAndReimport(); log.Add("reimported " + n); }
        }
        foreach (var n in new[] { "lock_rattle", "lock_open" })
        {
            var ai = AssetImporter.GetAtPath(Dir + "Audio/" + n + ".ogg") as AudioImporter;
            if (ai != null && !ai.forceToMono) { LoreImport.Apply(ai); ai.SaveAndReimport(); }
        }
    }

    // ================================================================================================================
    // assets
    // ================================================================================================================
    static Mesh mBody, mBody1, mHoled, mHoled1, mHandle, mHandle1, mPadBody, mPadShackle, mKey, mMushroom, mShovel, mMound, mDisc, mNail, mGrassA, mGrassB;
    static Material matBucket, matHoleEdge, matSteel, matBrass, matMushroom, matSoil, matWater, matMoss, matGrass, matHoleDirt, matSpade, matClump;
    static AudioClip clipRattle, clipOpen;
    static float handleReach = 0.224f;
    static float innerBottom = 0.128f, innerTop = 0.146f;

    static Mesh M(string file, string name)
    {
        var m = AssetDatabase.LoadAllAssetsAtPath(file).OfType<Mesh>().FirstOrDefault(x => x.name == name);
        if (m == null) log.Add($"WARNING mesh {name} not in {file}");
        return m;
    }

    static bool LoadAssets()
    {
        if (!AssetDatabase.IsValidFolder(Dir.TrimEnd('/'))) AssetDatabase.CreateFolder("Assets", "Lore");
        if (!AssetDatabase.IsValidFolder(Gen.TrimEnd('/'))) AssetDatabase.CreateFolder("Assets/Lore", "Generated");
        string bf = ModelDir + "lore_bucket.fbx";
        mBody = M(bf, "lore_bucket_body"); mBody1 = M(bf, "lore_bucket_body_lod1");
        mHoled = M(bf, "lore_bucket_holed"); mHoled1 = M(bf, "lore_bucket_holed_lod1");
        mHandle = M(bf, "lore_bucket_handle"); mHandle1 = M(bf, "lore_bucket_handle_lod1");
        mPadBody = M(ModelDir + "lore_padlock.fbx", "lore_padlock_body"); mPadShackle = M(ModelDir + "lore_padlock.fbx", "lore_padlock_shackle");
        mKey = M(ModelDir + "lore_key.fbx", "lore_key"); mMushroom = M(ModelDir + "lore_mushroom.fbx", "lore_mushroom");
        mShovel = M(CfModels + "kit_shovel.fbx", "kit_shovel");
        mMound = AssetDatabase.LoadAssetAtPath<Mesh>(CfGen + "cf_soil_mound.asset");
        mDisc = AssetDatabase.LoadAssetAtPath<Mesh>(CfGen + "cf_disc.asset");
        mNail = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");
        mGrassA = AssetDatabase.LoadAssetAtPath<Mesh>(CsGen + "detail_grass_medium_02_a.asset");
        mGrassB = AssetDatabase.LoadAssetAtPath<Mesh>(CsGen + "detail_grass_medium_02_c.asset");
        if (mHandle != null) handleReach = mHandle.bounds.max.y;

        matBucket = AssetDatabase.LoadAssetAtPath<Material>(CfGen + "cf_k_bucket.mat");
        matSteel = AssetDatabase.LoadAssetAtPath<Material>(CfGen + "cf_k_steel_dark.mat");
        matSpade = AssetDatabase.LoadAssetAtPath<Material>(CfGen + "cf_k_spade.mat");
        matClump = AssetDatabase.LoadAssetAtPath<Material>(CfGen + "cf_dirt.mat");
        matSoil = AssetDatabase.LoadAssetAtPath<Material>(CfGen + "cf_bucket_dirt.mat");
        matMoss = AssetDatabase.LoadAssetAtPath<Material>(CsGen + "cover_moss_mound.mat");
        matGrass = AssetDatabase.LoadAssetAtPath<Material>(CsGen + "prop_grass_medium_02.mat");
        var water = AssetDatabase.LoadAssetAtPath<Material>(CfGen + "cf_bucket_water.mat");
        foreach (var (m, n) in new[] { (matBucket, "cf_k_bucket"), (matSteel, "cf_k_steel_dark"), (matSpade, "cf_k_spade"), (matClump, "cf_dirt"), (matSoil, "cf_bucket_dirt"), (matMoss, "cover_moss_mound"), (matGrass, "prop_grass_medium_02"), (water, "cf_bucket_water") })
            if (m == null) log.Add("WARNING material " + n + " not found");

        matHoleEdge = Fade("lore_hole_edge", null, null, new Color(0.075f, 0.052f, 0.036f), 0f, 0.05f);
        var steelTex = matSteel != null ? matSteel.GetTexture("_MainTex") : null;
        matBrass = Fade("lore_brass", steelTex, null, new Color(0.86f, 0.66f, 0.33f), 0.85f, 0.55f);
        var mushA = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Campsite/Kiri/A79_Mushroom_mid_albedo.jpg");
        var mushN = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Campsite/Kiri/A79_Mushroom_mid_normal.png");
        NormalMap(mushN);
        // faintly glowing (follows the cap's own colour): barely there by day, a pale ring at night
        matMushroom = Fade("lore_mushroom", mushA, mushN, new Color(1f, 0.97f, 0.92f), 0f, 0.25f, new Color(0.09f, 0.12f, 0.1f), mushA);
        var soilTex = matSoil != null ? matSoil.GetTexture("_MainTex") : null;
        var soilNrm = matSoil != null ? matSoil.GetTexture("_BumpMap") : null;
        matHoleDirt = Fade("lore_hole_dirt", soilTex, soilNrm, new Color(0.3f, 0.26f, 0.24f), 0f, 0.04f);
        if (water != null)
        {
            matWater = AssetDatabase.LoadAssetAtPath<Material>(Gen + "lore_bucket_water.mat");
            if (matWater == null) { matWater = new Material(water); AssetDatabase.CreateAsset(matWater, Gen + "lore_bucket_water.mat"); }
            else matWater.CopyPropertiesFromMaterial(water);
            matWater.SetFloat("_BucketLen", 0f);   // still water in a still bucket: no clipping
            matWater.renderQueue = 3000; matWater.enableInstancing = true;
            EditorUtility.SetDirty(matWater);
        }
        clipRattle = AssetDatabase.LoadAssetAtPath<AudioClip>(Dir + "Audio/lock_rattle.ogg");
        clipOpen = AssetDatabase.LoadAssetAtPath<AudioClip>(Dir + "Audio/lock_open.ogg");

        var fb = Object.FindObjectOfType<FireBucket>(true);
        if (fb != null && fb.innerTop > 0.05f) { innerBottom = fb.innerBottom; innerTop = fb.innerTop; }
        AssetDatabase.SaveAssets();
        bool ok = mBody && mHoled && mHandle && mPadBody && mPadShackle && mKey && mMushroom && mShovel && mMound && mDisc && matBucket && matSteel && matSpade;
        if (!ok) log.Add("missing models or materials: nothing placed (import Assets/Lore/Models first)");
        return ok;
    }

    // inner radius of the bucket at height y (bucket space)
    static float InnerR(float y) => Mathf.Lerp(innerBottom, innerTop, Mathf.Clamp01((y - InnerFloor) / (Rim - InnerFloor)));

    // a bucket: body (holed or not) + bail at `bail` degrees about the lug axis (+ toward local +Z); returns the LOD sets
    static void Bucket(Transform parent, string name, Vector3 pos, Quaternion rot, bool holed, float bail, ShadowCastingMode shadows,
                       List<Renderer> lod0, List<Renderer> lod1, out Transform bucket)
    {
        bucket = new GameObject(name).transform; bucket.SetParent(parent, false); bucket.gameObject.layer = parent.gameObject.layer;
        bucket.localPosition = pos; bucket.localRotation = rot;
        var mats = holed ? new[] { matBucket, matHoleEdge } : new[] { matBucket };
        lod0.Add(Model(bucket, "body", holed ? mHoled : mBody, Vector3.zero, Quaternion.identity, Vector3.one, shadows, mats).GetComponent<Renderer>());
        var b1 = holed ? mHoled1 : mBody1;
        if (b1 != null) lod1.Add(Model(bucket, "body_lod1", b1, Vector3.zero, Quaternion.identity, Vector3.one, shadows, mats).GetComponent<Renderer>());
        var hr = Quaternion.Euler(bail, 0f, 0f);
        lod0.Add(Model(bucket, "bail", mHandle, new Vector3(0, PivotY, 0), hr, Vector3.one, ShadowCastingMode.Off, matBucket).GetComponent<Renderer>());
        if (mHandle1 != null) lod1.Add(Model(bucket, "bail_lod1", mHandle1, new Vector3(0, PivotY, 0), hr, Vector3.one, ShadowCastingMode.Off, matBucket).GetComponent<Renderer>());
    }

    // ================================================================================================================
    // 1 buckets on the trees
    // ================================================================================================================
    class Tree { public Transform t; public Vector3 c; public float r; public float surf; public int idx; public Vector2 trailPt; public float score; }
    static readonly Dictionary<Mesh, Vector3[]> vertCache = new Dictionary<Mesh, Vector3[]>();
    static Vector3[] Verts(Mesh m) { if (!vertCache.TryGetValue(m, out var v)) vertCache[m] = v = m.vertices; return v; }

    static void TreeBuckets(Transform root)
    {
        var box = Fresh(root, "TreeBuckets");
        var forest = GameObject.Find("Forest");
        if (forest == null) { log.Add("1 WARNING no Forest: no tree buckets"); return; }
        var terrain = Terrain.activeTerrain != null ? Terrain.activeTerrain : Object.FindObjectOfType<Terrain>();
        var trail = CampsiteLayout.Trail; int N = trail.pts.Count;
        var cands = new List<Tree>();
        foreach (Transform t in forest.transform)
        {
            if (!(t.name.StartsWith("fir_v") || t.name.StartsWith("Foreground")) || t.position.x > 1000 || t.GetComponent<LODGroup>() == null) continue;
            var tcT = t.Find(CampsiteTreeColliders.ChildName); var tc = tcT != null ? tcT.GetComponent<CapsuleCollider>() : null;
            if (tc == null) continue;
            var c = tc.transform.TransformPoint(tc.center);
            float r = tc.radius * Mathf.Max(Mathf.Abs(tc.transform.lossyScale.x), Mathf.Abs(tc.transform.lossyScale.z));
            float d = trail.Dist(c.x, c.z, out int idx);
            if (idx < 0) continue;
            float surf = d - r;
            if (surf < 1.8f || surf > 6.5f) continue;
            if (CampsiteRoads.Edge(c.x, c.z) < 3f + r) continue;
            if (CampsiteLayout.BigTreeDist(c.x, c.z) < 40f || CampsiteLayout.CampDist(c.x, c.z) < 18f) continue;
            cands.Add(new Tree { t = t, c = c, r = r, surf = surf, idx = idx, trailPt = trail.pts[idx], score = Mathf.Abs(surf - 3.2f) + Hash01(c.x, c.z, 1) * 0.6f });
        }
        int made = 0, rejected = 0; var notes = new List<string>();
        for (int bin = 0; bin < TreeBucketCount; bin++)
        {
            int i0 = bin * N / TreeBucketCount, i1 = (bin + 1) * N / TreeBucketCount;
            bool done = false;
            foreach (var tr in cands.Where(x => x.idx >= i0 && x.idx < i1).OrderBy(x => x.score).ThenBy(x => x.c.x))
            {
                if (HangOn(box, tr, terrain, made, out string why)) { made++; done = true; break; }
                rejected++; if (notes.Count < 6) notes.Add(tr.t.name + " " + why);
            }
            if (!done) notes.Add($"bin {bin}: no tree");
        }
        Static(box);
        log.Add($"1 tree buckets: {made}/{TreeBucketCount} hung ({cands.Count} trees 1.8-6.5 m off the trail, {rejected} tried and rejected){(notes.Count > 0 ? "; " + string.Join("; ", notes) : "")}");
    }

    // bark of the tree's LOD0: world points where the bark triangles cut the height y
    static List<Vector2> Slice(Tree tr, float y)
    {
        var res = new List<Vector2>();
        var lods = tr.t.GetComponent<LODGroup>().GetLODs(); if (lods.Length == 0) return res;
        foreach (var r in lods[0].renderers)
        {
            var mf = r != null ? r.GetComponent<MeshFilter>() : null; if (mf == null || mf.sharedMesh == null) continue;
            var m = mf.sharedMesh; var vs = Verts(m); var w = mf.transform.localToWorldMatrix;
            for (int s = 0; s < m.subMeshCount; s++)
            {
                var mat = s < r.sharedMaterials.Length ? r.sharedMaterials[s] : null;
                if (!(r.name.Contains("bark") || (mat != null && mat.name.Contains("bark")))) continue;
                var tri = m.GetTriangles(s);
                for (int i = 0; i < tri.Length; i += 3)
                    for (int e = 0; e < 3; e++)
                    {
                        Vector3 a = w.MultiplyPoint3x4(vs[tri[i + e]]), b = w.MultiplyPoint3x4(vs[tri[i + (e + 1) % 3]]);
                        if ((a.y - y) * (b.y - y) > 0f || Mathf.Abs(a.y - b.y) < 1e-5f) continue;
                        var p = Vector3.Lerp(a, b, (y - a.y) / (b.y - a.y));
                        res.Add(new Vector2(p.x, p.z));
                    }
            }
        }
        return res;
    }

    // how far the bark reaches toward d (within the bucket's width) at height y, from the trunk's axis
    static float BarkOut(Tree tr, Vector2 d, float y)
    {
        var side = new Vector2(-d.y, d.x); var c = new Vector2(tr.c.x, tr.c.z);
        float best = -1f, cap = 1.6f * tr.r + 0.35f;
        foreach (var p in Slice(tr, y))
        {
            var q = p - c;
            if (q.magnitude > cap) continue;   // a branch, not the trunk
            float along = Vector2.Dot(q, d), lat = Mathf.Abs(Vector2.Dot(q, side));
            if (along > 0f && lat < 0.22f) best = Mathf.Max(best, along);
        }
        return best > 0f ? best : tr.r;
    }

    static bool HangOn(Transform box, Tree tr, Terrain terrain, int k, out string why)
    {
        why = "";
        var d = (tr.trailPt - new Vector2(tr.c.x, tr.c.z)).normalized;
        var dir = new Vector3(d.x, 0, d.y);
        float reachIn = handleReach - 0.008f;
        float h = 2.0f + 0.4f * Hash01(tr.c.x, tr.c.z, 7);
        // the ground at the bucket's foot (the terrain; trees stand on it)
        System.Func<Vector3, float> G = p => terrain != null ? terrain.SampleHeight(p) + terrain.transform.position.y : tr.t.position.y;
        float A = tr.r + OuterR + 0.05f, phi = 55f * Mathf.Deg2Rad, nailOut = 0.012f, bottomY = 0f, apexY = 0f, rNail = tr.r;
        for (int it = 0; it < 3; it++)
        {
            var foot = tr.c + dir * A;
            bottomY = G(foot) + h;
            float pivotY = bottomY + PivotY;
            apexY = pivotY + reachIn * Mathf.Cos(phi);
            float rBack = 0f;
            for (float y = bottomY; y <= bottomY + Rim + 0.001f; y += 0.07f) rBack = Mathf.Max(rBack, BarkOut(tr, d, y));
            rNail = BarkOut(tr, d, apexY);
            A = rBack + OuterR + 0.015f;
            float need = A - (rNail + 0.012f), s = need / reachIn;
            const float sMax = 0.951f, sMin = 0.574f;   // sin 72, sin 35
            if (s > sMax) { phi = Mathf.Asin(sMax); nailOut = A - reachIn * sMax - rNail; }
            else if (s < sMin) { phi = Mathf.Asin(sMin); A = rNail + 0.012f + reachIn * sMin; nailOut = 0.012f; }
            else { phi = Mathf.Asin(s); nailOut = 0.012f; }
        }
        if (nailOut > 0.25f) { why = $"bark bulges ({nailOut:F2} m nail)"; return false; }
        var pos = tr.c + dir * A; pos.y = bottomY;
        var rot = Quaternion.LookRotation(dir, Vector3.up);
        // nothing solid in the bucket's way (other trunks, rocks, buildings) but its own tree's trunk capsule
        var own = tr.t.Find(CampsiteTreeColliders.ChildName).GetComponent<Collider>();
        foreach (var c in Physics.OverlapBox(pos + Vector3.up * (Rim * 0.5f + 0.02f), new Vector3(OuterR + 0.02f, Rim * 0.5f + 0.02f, OuterR + 0.02f), rot, ~0, QueryTriggerInteraction.Ignore))
            if (c != own && !(c is TerrainCollider)) { why = "blocked by " + c.name; return false; }
        // nor the tree's own branches (LOD0 vertices other than its bark inside the bucket's box)
        int inside = 0;
        var inv = Matrix4x4.TRS(pos, rot, Vector3.one).inverse;
        var lods = tr.t.GetComponent<LODGroup>().GetLODs();
        if (lods.Length > 0)
            foreach (var r in lods[0].renderers)
            {
                var mf = r != null ? r.GetComponent<MeshFilter>() : null; if (mf == null || mf.sharedMesh == null) continue;
                var m = mf.sharedMesh; var vs = Verts(m); var w = inv * mf.transform.localToWorldMatrix;
                for (int s = 0; s < m.subMeshCount; s++)
                {
                    var mat = s < r.sharedMaterials.Length ? r.sharedMaterials[s] : null;
                    if (r.name.Contains("bark") || (mat != null && mat.name.Contains("bark"))) continue;
                    foreach (int vi in m.GetTriangles(s))
                    {
                        var p = w.MultiplyPoint3x4(vs[vi]);
                        if (Mathf.Abs(p.x) < OuterR + 0.05f && Mathf.Abs(p.z) < OuterR + 0.05f && p.y > -0.05f && p.y < Rim + handleReach) inside++;
                    }
                }
            }
        if (inside > 12) { why = $"branches in the way ({inside})"; return false; }

        // build
        var holder = new GameObject($"HungBucket_{k:00}").transform; holder.SetParent(box, false); holder.gameObject.layer = 0;
        holder.SetPositionAndRotation(pos, rot);
        var lod0 = new List<Renderer>(); var lod1 = new List<Renderer>();
        Bucket(holder, "bucket", Vector3.zero, Quaternion.identity, true, -phi * Mathf.Rad2Deg, ShadowCastingMode.On, lod0, lod1, out _);
        // the nail: from 2 cm in the bark to 1.8 cm past the bail, just under the bail's inner top
        float contact = A - reachIn * Mathf.Sin(phi);
        float n0 = rNail - 0.02f, n1 = contact + 0.018f, len = n1 - n0;
        var nailMid = tr.c + dir * ((n0 + n1) * 0.5f); nailMid.y = bottomY + PivotY + reachIn * Mathf.Cos(phi) - 0.0045f;
        var nail = Model(holder, "nail", mNail, Vector3.zero, Quaternion.identity, Vector3.one, ShadowCastingMode.Off, matSteel);
        nail.transform.SetPositionAndRotation(nailMid, Quaternion.FromToRotation(Vector3.up, dir));
        nail.transform.localScale = new Vector3(0.009f, len * 0.5f, 0.009f);
        lod0.Add(nail.GetComponent<Renderer>());
        Lods(holder.gameObject, lod0.ToArray(), lod1.ToArray(), 0.08f, 0.012f);
        return true;
    }

    // ================================================================================================================
    // 2 the lake cabin full of buckets
    // ================================================================================================================
    // the pier cabin's model frame (R6Shack calibrated it: -x,z,-y, 100 %): Blender (x, y, z) -> the model's local (-x, z, -y)
    static Transform cabin, cabinInst;
    const float CabinFloorZ = 0.181f;
    static Vector3 CW(float x, float y, float z) => cabinInst.TransformPoint(new Vector3(-x, z, -y));
    // the room is a square turned 30 degrees in the model: u along 30 deg, v along 120 deg, the door on -v
    static Vector3 RoomW(float u, float v, float z) => CW(u * 0.866f - v * 0.5f, u * 0.5f + v * 0.866f, z);
    static Vector2 RoomUV(Vector3 w)
    {
        var l = cabinInst.InverseTransformPoint(w); float x = -l.x, y = -l.z;
        return new Vector2(x * 0.866f + y * 0.5f, -x * 0.5f + y * 0.866f);
    }

    static bool FindCabin()
    {
        var g = FindPath("BuildingsKit/PierCabin");
        if (g == null) { log.Add("WARNING no BuildingsKit/PierCabin"); return false; }
        cabin = g.transform;
        cabinInst = cabin.Find("19_log_cabin"); if (cabinInst == null && cabin.childCount > 0) cabinInst = cabin.GetChild(0);
        return cabinInst != null;
    }

    static bool Ours(Transform t)
    {
        for (var p = t; p != null; p = p.parent) if (p.name == "R7Buckets" || p.name == "R7Lock" || p.name == "R7Hasp" || p.name == "LoreKit") return true;
        return false;
    }
    static bool Furnishing(Transform t, out Transform piece)
    {
        piece = null;
        for (var p = t; p != null; p = p.parent) { if (p.parent != null && p.parent.name == "R6Furnishings") { piece = p; return true; } }
        return false;
    }

    static void CabinBuckets()
    {
        if (!FindCabin()) return;
        // make room: the chair and the logs go (bed, table and stove stay)
        int removed = 0;
        var furn = cabin.Find("R6Furnishings");
        if (furn != null)
            for (int i = furn.childCount - 1; i >= 0; i--)
            {
                var n = furn.GetChild(i).name;
                if (n == "chair" || n == "logs") { Object.DestroyImmediate(furn.GetChild(i).gameObject); removed++; }
            }
        Physics.SyncTransforms();
        var box = Fresh(cabin, "R7Buckets");
        var centre = RoomW(0, 0, CabinFloorZ);
        float floorY = centre.y;
        // the floor under the middle
        foreach (var hcol in Physics.RaycastAll(centre + Vector3.up * 0.6f, Vector3.down, 1.2f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
        { Transform pc; if (Ours(hcol.collider.transform) || Furnishing(hcol.collider.transform, out pc)) continue; floorY = hcol.point.y; break; }
        // walls: rays from the middle at knee height along +-u, +-v
        Vector3 du = (RoomW(1, 0, 0) - RoomW(0, 0, 0)).normalized, dv = (RoomW(0, 1, 0) - RoomW(0, 0, 0)).normalized;
        du.y = 0; dv.y = 0; du.Normalize(); dv.Normalize();
        float Wall(Vector3 dirW)
        {
            var o = new Vector3(centre.x, floorY + 0.5f, centre.z);
            foreach (var hit in Physics.RaycastAll(o, dirW, 3f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
            { Transform pc; if (Ours(hit.collider.transform) || Furnishing(hit.collider.transform, out pc)) continue; return Mathf.Clamp(hit.distance, 0.8f, 2.2f); }
            return 1.3f;
        }
        float uMin = -Wall(-du), uMax = Wall(du), vMin = -Wall(-dv), vMax = Wall(dv);
        // the door: its leaf's middle in room coordinates (on -v)
        var doorT = cabin.Find("CabinDoor");
        float uDoor = 0f;
        if (doorT != null) { var bc = doorT.GetComponent<BoxCollider>(); var dw = bc != null ? doorT.TransformPoint(bc.center) : doorT.position; uDoor = RoomUV(dw).x; }
        bool Path(float u, float v) => (Mathf.Abs(u - uDoor) < 0.45f && v < 0.35f) || new Vector2(u - uDoor, v - 0.15f).magnitude < 0.55f;

        var placed = new List<Vector3>();   // world xz + y of every bucket base placed (also the stacked ones)
        int floorN = 0, tableN = 0, stacked = 0, idx = 0; int[] kinds = new int[3];
        const float Step = 0.36f, Half = 0.165f;
        for (float u = uMin + 0.2f; u <= uMax - 0.2f + 1e-3f; u += Step)
            for (float v = vMin + 0.2f; v <= vMax - 0.2f + 1e-3f; v += Step)
            {
                if (Path(u, v)) continue;
                var p = RoomW(u, v, CabinFloorZ);
                // what is under it: the floor, the table's top, or something else (skip)
                float baseY = float.NaN; Collider onCol = null; bool onTable = false;
                foreach (var hit in Physics.RaycastAll(new Vector3(p.x, floorY + 1.6f, p.z), Vector3.down, 2.0f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
                {
                    if (Ours(hit.collider.transform)) continue;
                    if (Furnishing(hit.collider.transform, out var piece))
                    {
                        if (piece.name == "table" && hit.normal.y > 0.9f && hit.point.y > floorY + 0.5f && hit.point.y < floorY + 1.0f)
                        { baseY = hit.point.y; onCol = hit.collider; onTable = true; }
                        break;
                    }
                    if (Mathf.Abs(hit.point.y - floorY) < 0.12f) { baseY = hit.point.y; onCol = hit.collider; }
                    break;
                }
                if (float.IsNaN(baseY)) continue;
                var at = new Vector3(p.x, baseY + 0.002f, p.z);
                if (placed.Any(q => new Vector2(q.x - at.x, q.z - at.z).magnitude < 0.35f && Mathf.Abs(q.y - at.y) < 0.3f)) continue;
                if (onTable)
                {   // the whole foot on the table top
                    bool all = true;
                    foreach (var o in new[] { du * 0.13f, -du * 0.13f, dv * 0.13f, -dv * 0.13f })
                        if (!Physics.Raycast(at + o + Vector3.up * 0.3f, Vector3.down, out var th, 0.4f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore) || th.collider != onCol || Mathf.Abs(th.point.y - baseY) > 0.01f) { all = false; break; }
                    if (!all) continue;
                }
                if (Blocked(at, Half, onCol)) continue;
                float uw = Mathf.Min(u - uMin, uMax - u), vw = Mathf.Min(v - vMin, vMax - v);
                bool wallSide = Mathf.Min(uw, vw) < 0.45f, corner = uw < 0.45f && vw < 0.45f;
                int levels = 1;
                float hh = Hash01(at.x, at.z, 3);
                if (!onTable && wallSide && hh < 0.6f) levels = 2;
                if (!onTable && corner && hh < 0.3f) levels = 3;
                // the stack must fit too
                while (levels > 1 && Blocked(at + Vector3.up * (Rim * (levels - 1)), Half, null)) levels--;
                Stack(box, at, du, levels, idx, kinds);
                for (int l = 0; l < levels; l++) placed.Add(at + Vector3.up * (Rim * l));
                idx++; if (onTable) tableN++; else floorN++; stacked += levels - 1;
            }
        Static(box);
        log.Add($"2 cabin buckets: {floorN} on the floor, {tableN} on the table, {stacked} stacked on top ({floorN + tableN + stacked} buckets; soil {kinds[0]}, water {kinds[1]}, moss {kinds[2]}); room u {uMin:F2}..{uMax:F2}, v {vMin:F2}..{vMax:F2}, door at u {uDoor:F2}, path kept; removed {removed} furnishings (chair, logs)");
    }

    static bool Blocked(Vector3 at, float half, Collider standOn)
    {
        foreach (var c in Physics.OverlapBox(at + Vector3.up * (Rim * 0.5f + 0.025f), new Vector3(half, Rim * 0.5f - 0.01f, half), Quaternion.identity, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore))
            if (c != standOn && !Ours(c.transform)) return true;
        return false;
    }

    // a stack of `levels` buckets (no holes); the top one holds soil, water or moss
    static void Stack(Transform box, Vector3 at, Vector3 du, int levels, int idx, int[] kinds)
    {
        var holder = new GameObject($"Stack_{idx:00}").transform; holder.SetParent(box, false);
        holder.position = at; holder.rotation = Quaternion.identity;
        var lod0 = new List<Renderer>(); var lod1 = new List<Renderer>();
        for (int l = 0; l < levels; l++)
        {
            float yaw = Hash01(at.x + l, at.z, 11) * 360f;
            bool top = l == levels - 1;
            float hb = Hash01(at.x, at.z + l, 13);
            float bail = !top ? (hb < 0.5f ? 118f : -118f) : hb < 0.4f ? 0f : hb < 0.7f ? 118f : -118f;   // under another bucket the bail lies down
            Bucket(holder, "bucket_" + l, Vector3.up * (Rim * l), Quaternion.Euler(0, yaw, 0), false, bail, ShadowCastingMode.Off, lod0, lod1, out var b);
            if (!top) continue;
            int kind = (idx * 7 + 3 + (int)(Hash01(at.x, at.z, 17) * 3f)) % 3;
            kinds[kind]++;
            Contents(b, kind, Hash01(at.z, at.x, 19), lod0, lod1);
        }
        var col = holder.gameObject.AddComponent<BoxCollider>();   // players walk round them, not through
        col.size = new Vector3(OuterR * 2f, Rim * levels, OuterR * 2f); col.center = new Vector3(0, Rim * levels * 0.5f, 0);
        Lods(holder.gameObject, lod0.ToArray(), lod1.ToArray(), 0.1f, 0.015f);
    }

    static void Contents(Transform b, int kind, float h, List<Renderer> lod0, List<Renderer> lod1)
    {
        void Both(GameObject g) { var r = g.GetComponent<Renderer>(); lod0.Add(r); lod1.Add(r); }
        if (kind == 1)
        {   // water: the Bucket Water disc, level 55-80 % up
            float y = InnerFloor + (0.55f + 0.25f * h) * (Rim - 0.03f - InnerFloor), r = InnerR(y);
            Both(Model(b, "water", mDisc, new Vector3(0, y, 0), Quaternion.identity, new Vector3(r * 2f * 0.995f, 1f, r * 2f * 0.995f), ShadowCastingMode.Off, Or(matWater, matSoil)));
            return;
        }
        // soil (as the fire bucket's) or a moss mound, 70-92 % up
        float level = InnerFloor + (0.7f + 0.22f * h) * (Rim - 0.03f - InnerFloor), rr = InnerR(level);
        float mh = kind == 0 ? 0.045f : 0.06f;
        Both(Model(b, kind == 0 ? "soil" : "moss", mMound, new Vector3(0, level - mh * 0.4f, 0), Quaternion.Euler(0, h * 360f, 0), new Vector3(rr * 1.96f, mh, rr * 1.96f), ShadowCastingMode.Off, kind == 0 ? matSoil : Or(matMoss, matSoil)));
        if (kind != 2 || matGrass == null) return;
        // grass: two or three small tufts out of the moss
        int n = h < 0.5f ? 2 : 3;
        for (int i = 0; i < n; i++)
        {
            var gm = i % 2 == 0 ? mGrassA : mGrassB; if (gm == null) continue;
            var sz = gm.bounds.size;
            float tall = 0.11f + 0.08f * Hash01(h, i, 23);
            float s = Mathf.Min(tall / Mathf.Max(sz.y, 1e-3f), 0.16f / Mathf.Max(Mathf.Max(sz.x, sz.z), 1e-3f));
            float a = (h * 5f + i * 2.1f) * Mathf.PI, off = rr * (0.2f + 0.35f * Hash01(i, h, 29));
            var g = Model(b, "grass_" + i, gm, new Vector3(Mathf.Cos(a) * off, level + 0.015f - gm.bounds.min.y * s, Mathf.Sin(a) * off), Quaternion.Euler(0, a * 57f, 0), Vector3.one * s, ShadowCastingMode.Off, matGrass);
            lod0.Add(g.GetComponent<Renderer>());
        }
    }

    // ================================================================================================================
    // 3 the padlock
    // ================================================================================================================
    static CabinLock lockComp;

    static void Padlock()
    {
        if (!FindCabin()) return;
        var doorT = cabin.Find("CabinDoor");
        var door = doorT != null ? doorT.GetComponent<CabinDoor>() : null;
        var bc = doorT != null ? doorT.GetComponent<BoxCollider>() : null;
        if (door == null || bc == null) { log.Add("3 WARNING no CabinDoor with its box on PierCabin: no padlock"); return; }
        for (int i = doorT.childCount - 1; i >= 0; i--) if (doorT.GetChild(i).name == "R7Hasp") Object.DestroyImmediate(doorT.GetChild(i).gameObject);
        var lockRoot = Fresh(cabin, "R7Lock");
        // the door's closed frame (it may stand open in the editor)
        var parent = doorT.parent;
        var closed = parent.localToWorldMatrix * Matrix4x4.TRS(doorT.localPosition, Quaternion.Euler(0, door.closedYaw, 0), doorT.localScale);
        var toClosed = closed.inverse;
        // which side is outside: away from the room's middle
        var room = toClosed.MultiplyPoint3x4(RoomW(0, 0, CabinFloorZ));
        float sOut = room.z > bc.center.z ? -1f : 1f;
        float latchX = bc.center.x + bc.size.x * 0.5f, leafOut = bc.center.z + sOut * bc.size.z * 0.5f, bottom = bc.center.y - bc.size.y * 0.5f;
        // the latch post's outer face (Object099 of the model), in the closed door frame
        float postX = latchX + 0.05f, postOut = leafOut;
        var post = cabinInst.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name.StartsWith("Object099") && !Under(r.transform, doorT));
        if (post != null && post.GetComponent<MeshFilter>() != null && post.GetComponent<MeshFilter>().sharedMesh != null)
        {
            var mf = post.GetComponent<MeshFilter>(); var m = toClosed * mf.transform.localToWorldMatrix;
            float x0 = float.MaxValue, x1 = float.MinValue, zo = float.MinValue;
            foreach (var v in Verts(mf.sharedMesh)) { var p = m.MultiplyPoint3x4(v); if (p.y < bottom + 0.8f || p.y > bottom + 1.3f) continue; x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x); zo = Mathf.Max(zo, p.z * sOut); }
            if (x1 > x0 && x1 > latchX - 0.05f && x0 < latchX + 0.4f) { postX = Mathf.Clamp((Mathf.Max(x0, latchX) + x1) * 0.5f, latchX + 0.02f, latchX + 0.12f); postOut = zo * sOut; }
        }
        float face = sOut > 0 ? Mathf.Max(leafOut, postOut) : Mathf.Min(leafOut, postOut);
        float lockY = bottom + 1.05f;
        Vector3 F(float x, float y, float zOut) => new Vector3(x, y, face + sOut * zOut);   // closed-door frame point, zOut metres out of the face

        // hasp: a strap on the leaf over the post (moves with the door)
        var hasp = new GameObject("R7Hasp").transform; hasp.SetParent(doorT, false); hasp.gameObject.layer = doorT.gameObject.layer;
        var doorLocal = doorT.localToWorldMatrix.inverse * closed;   // closed frame -> the door's own (they differ only by the current swing)
        hasp.localPosition = doorLocal.MultiplyPoint3x4(F((latchX - 0.11f + postX + 0.025f) * 0.5f, lockY, 0.002f)); hasp.localRotation = doorLocal.rotation;
        Model(hasp, "strap", Cube(), Vector3.zero, Quaternion.identity, new Vector3(postX + 0.025f - (latchX - 0.11f), 0.05f, 0.004f), ShadowCastingMode.Off, matSteel);
        Moving(hasp);

        // staple on the post: two legs out of the face and a vertical bar; the padlock's bow hangs on the lower leg
        Vector3 W(Vector3 cp) => closed.MultiplyPoint3x4(cp);
        var outN = closed.MultiplyVector(new Vector3(0, 0, sOut)).normalized;
        var along = closed.MultiplyVector(Vector3.right).normalized;
        var rot = Quaternion.LookRotation(outN, Vector3.up);
        var staple = new GameObject("staple").transform; staple.SetParent(lockRoot, false);
        staple.SetPositionAndRotation(W(F(postX, lockY, 0f)), rot);
        Model(staple, "leg_top", Cube(), new Vector3(0, 0.024f, 0.016f), Quaternion.identity, new Vector3(0.007f, 0.006f, 0.03f), ShadowCastingMode.Off, matSteel);
        Model(staple, "leg_low", Cube(), new Vector3(0, -0.024f, 0.016f), Quaternion.identity, new Vector3(0.007f, 0.006f, 0.03f), ShadowCastingMode.Off, matSteel);
        Model(staple, "bar", Cube(), new Vector3(0, 0, 0.029f), Quaternion.identity, new Vector3(0.007f, 0.054f, 0.006f), ShadowCastingMode.Off, matSteel);
        Static(staple);

        // the padlock, its bow's inside top on the lower leg, between the face and the bar
        var pad = new GameObject("padlock").transform; pad.SetParent(lockRoot, false);
        pad.SetPositionAndRotation(W(F(postX, lockY - 0.024f + 0.003f, 0.016f)), rot);
        Model(pad, "body", mPadBody, Vector3.zero, Quaternion.identity, Vector3.one, ShadowCastingMode.Off, matSteel);
        var sb = mPadShackle.bounds;
        var legX = sb.min.x + 0.0045f;
        var shackle = new GameObject("shackle").transform; shackle.SetParent(pad, false); shackle.localPosition = new Vector3(legX, 0, 0);
        Model(shackle, "mesh", mPadShackle, new Vector3(-legX, 0, 0), Quaternion.identity, Vector3.one, ShadowCastingMode.Off, matSteel);
        var keyhole = new GameObject("keyhole").transform; keyhole.SetParent(pad, false); keyhole.localPosition = new Vector3(0, mPadBody.bounds.min.y + 0.004f, 0);
        Moving(pad);

        // where it lands: on the deck past the latch side, clear of the leaf's swing
        var dropFrom = pad.position + outN * 0.22f + along * 0.14f + Vector3.up * 0.1f;
        Vector3 dropPos = pad.position; Quaternion dropRot = pad.rotation; bool dropped = false;
        foreach (var hit in Physics.RaycastAll(dropFrom, Vector3.down, 2.4f, (1 << 0) | (1 << EnvironmentLayer) | (1 << 17), QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
        {
            if (Ours(hit.collider.transform) || Under(hit.collider.transform, doorT)) continue;
            dropPos = hit.point + Vector3.up * 0.0105f;
            dropRot = Quaternion.LookRotation(Vector3.up, outN) * Quaternion.Euler(0, 0, 25f);
            dropped = true; break;
        }

        // the sound and the lock itself
        var snd = staple.gameObject.AddComponent<AudioSource>();
        snd.playOnAwake = false; snd.loop = false; snd.spatialBlend = 1f; snd.rolloffMode = AudioRolloffMode.Linear; snd.minDistance = 1f; snd.maxDistance = 14f; snd.dopplerLevel = 0f; snd.volume = 1f;
        var cl = lockRoot.gameObject.AddUdonSharpComponent<CabinLock>();
        cl.door = door; cl.padlock = pad; cl.shackle = shackle; cl.keyhole = keyhole;
        cl.dropPos = dropPos; cl.dropRot = dropRot; cl.sound = snd; cl.rattleClip = clipRattle; cl.openClip = clipOpen; cl.doorText = "Door";
        UdonSharpEditorUtility.CopyProxyToUdon(cl); EditorUtility.SetDirty(cl);
        lockComp = cl;

        door.lockedBy = cl;
        UdonSharpEditorUtility.CopyProxyToUdon(door); EditorUtility.SetDirty(door);
        var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(door);
        if (ub != null) { ub.interactText = "Locked"; EditorUtility.SetDirty(ub); }
        log.Add($"3 padlock on the PierCabin door: hasp on the leaf, staple on the latch post ({(post != null ? post.name : "post not found, 5 cm past the leaf")}), lock {lockY - bottom:F2} m up, {(dropped ? $"drops {pad.position.y - dropPos.y:F2} m to {dropPos:F1}" : "no deck found under it: it opens where it hangs")}; door shows \"Locked\" until the key");
    }

    static Material Or(Material a, Material b) => a != null ? a : b;

    // something standing (not the terrain, not ground cover: carpets, ferns, clumps and floor props are cleared or ignored)
    static bool Solid(Collider c)
    {
        if (c is TerrainCollider) return false;
        for (var p = c.transform; p != null; p = p.parent)
            if (p.parent == null && (p.name == "ForestFloor" || p.name == "GroundCoverTall" || p.name == "CarpetPatches")) return false;
        return true;
    }
    static Mesh cube;
    static Mesh Cube() { if (cube == null) cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx"); return cube; }

    // ================================================================================================================
    // 4-6 the fairy ring, the shovel, the key
    // ================================================================================================================
    static HeldGhost ghostShovel, ghostKey;

    static void FairyRing(Transform root)
    {
        ghostShovel = ghostKey = null;
        var ringBox = Fresh(root, "FairyRing");
        var shovelOld = root.Find("Shovel"); if (shovelOld != null) Object.DestroyImmediate(shovelOld.gameObject);
        var big = GameObject.Find("BigTree");
        var terrain = Terrain.activeTerrain != null ? Terrain.activeTerrain : Object.FindObjectOfType<Terrain>();
        if (big == null || terrain == null) { log.Add("4 WARNING no BigTree or terrain: no fairy ring"); return; }
        float G(float x, float z) => terrain.SampleHeight(new Vector3(x, 0, z)) + terrain.transform.position.y;
        CampsiteBigTree.Reset();
        var bc = new Vector2(big.transform.position.x, big.transform.position.z);
        const float R = 1.15f;
        // the spot: clear of the roots (2 m), flat (25 cm over the ring), nothing standing in it, near the tree, toward the trail
        Vector2 best = Vector2.zero; float bestScore = float.MaxValue; int tried = 0;
        for (float dist = 5f; dist <= 34f; dist += 1f)
            for (int a = 0; a < 36; a++)
            {
                float ang = a * 10f * Mathf.Deg2Rad;
                var p = bc + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * dist;
                if (CampsiteBigTree.Inside(p.x, p.y, 2.0f)) continue;
                float td = CampsiteLayout.TrailDist(p.x, p.y);
                if (td < 3.5f) continue;
                float g0 = G(p.x, p.y), lo = g0, hi = g0; bool rootIn = false;
                for (int k = 0; k < 12 && !rootIn; k++)
                {
                    var q = p + new Vector2(Mathf.Cos(k * 0.5236f), Mathf.Sin(k * 0.5236f)) * (R + 0.4f);
                    if (CampsiteBigTree.Inside(q.x, q.y, 0.3f)) rootIn = true;
                    float g = G(q.x, q.y); lo = Mathf.Min(lo, g); hi = Mathf.Max(hi, g);
                }
                if (rootIn || hi - lo > 0.25f) continue;
                tried++;
                var c3 = new Vector3(p.x, g0, p.y);
                bool blocked = Physics.OverlapCapsule(c3 + Vector3.up * 0.25f, c3 + Vector3.up * 1.6f, R + 0.5f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore).Any(Solid);
                float score = dist + Mathf.Abs(td - 7f) * 0.6f + (blocked ? 1000f : 0f);   // blocked spots only when nothing else is flat
                if (score < bestScore) { bestScore = score; best = p; }
            }
        if (bestScore == float.MaxValue) { log.Add("4 WARNING no flat spot clear of the roots by the big tree: no fairy ring"); return; }
        if (bestScore >= 1000f) log.Add($"4 note: all {tried} flat spots by the big tree have something standing in them; the ring takes the best of them");
        var centre = new Vector3(best.x, G(best.x, best.y), best.y);
        ringBox.position = centre;
        // ground cover standing in the ring (ferns, clumps, floor props) goes, so the mushrooms show and stand on the ground
        int cleared = 0;
        foreach (var rootName in new[] { "ForestFloor", "GroundCoverTall" })
        {
            var gr = GameObject.Find(rootName); if (gr == null) continue;
            for (int i = gr.transform.childCount - 1; i >= 0; i--)
            {
                var c = gr.transform.GetChild(i);
                var dx = new Vector2(c.position.x - centre.x, c.position.z - centre.z).magnitude;
                if (dx < R + 0.45f) { Object.DestroyImmediate(c.gameObject); cleared++; }
            }
        }
        if (cleared > 0) { Physics.SyncTransforms(); log.Add($"4 cleared {cleared} ground-cover pieces out of the ring"); }

        // mushrooms: 26 round the ring, a few with a small one beside
        var mush = new GameObject("mushrooms").transform; mush.SetParent(ringBox, false);
        var rs = new List<Renderer>(); int n = 26;
        for (int i = 0; i < n + 7; i++)
        {
            bool baby = i >= n;
            int j = baby ? (i * 5) % n : i;
            float ang = (j + (Hash01(j, 3, 31) - 0.5f) * 0.5f) * Mathf.PI * 2f / n;
            float rad = R + (Hash01(j, 5, 37) - 0.5f) * 0.22f + (baby ? 0.09f : 0f);
            var p = centre + new Vector3(Mathf.Cos(ang), 0, Mathf.Sin(ang)) * rad + (baby ? new Vector3(0.05f, 0, -0.04f) : Vector3.zero);
            if (!Physics.Raycast(new Vector3(p.x, centre.y + 1.2f, p.z), Vector3.down, out var hit, 2.4f, (1 << 0) | (1 << EnvironmentLayer), QueryTriggerInteraction.Ignore) || !(hit.collider is TerrainCollider)) continue;
            float s = baby ? 0.55f + 0.2f * Hash01(i, 7, 41) : 0.95f + 0.6f * Hash01(i, 9, 43);
            var tilt = Quaternion.FromToRotation(Vector3.up, Vector3.Slerp(Vector3.up, hit.normal, 0.5f)) * Quaternion.Euler((Hash01(i, 11, 47) - 0.5f) * 14f, Hash01(i, 13, 53) * 360f, 0);
            var g = Model(mush, "mushroom_" + i, mMushroom, Vector3.zero, Quaternion.identity, Vector3.one * s, ShadowCastingMode.Off, matMushroom);
            g.transform.SetPositionAndRotation(hit.point - Vector3.up * 0.005f, tilt);
            rs.Add(g.GetComponent<Renderer>());
        }
        Lods(mush.gameObject, rs.ToArray(), null, 0, 0.06f);
        Static(mush);

        // the dig: a dark hole in the middle and a soil pile beside it (both hidden until the first dig)
        var hole = Model(ringBox, "hole", mDisc, Vector3.up * 0.012f, Quaternion.identity, new Vector3(0.42f, 1f, 0.42f), ShadowCastingMode.Off, Or(matHoleDirt, matSoil));
        hole.SetActive(false);
        var pileFull = new Vector3(0.62f, 0.15f, 0.62f);
        var pilePos = new Vector3(0.38f, 0.0f, 0.12f);
        var pile = Model(ringBox, "pile", mMound, pilePos, Quaternion.Euler(0, 40f, 0), pileFull, ShadowCastingMode.On, matSoil);
        var pmc = pile.AddComponent<MeshCollider>(); pmc.sharedMesh = mMound;   // the key rests on it
        pile.SetActive(false);

        // the key: on the pile, inactive until the third dig
        var keyGo = new GameObject("CabinKey"); keyGo.layer = PickupLayer;
        keyGo.transform.SetParent(ringBox, false);
        keyGo.transform.localPosition = pilePos + Vector3.up * (pileFull.y * 0.95f + 0.02f);
        keyGo.transform.localRotation = Quaternion.Euler(0, 70f, 0);
        var km = Model(keyGo.transform, "mesh", mKey, Vector3.zero, Quaternion.identity, Vector3.one, ShadowCastingMode.Off, matBrass);
        km.layer = PickupLayer;
        var kb = mKey.bounds;
        var kbox = keyGo.AddComponent<BoxCollider>(); kbox.center = kb.center; kbox.size = new Vector3(Mathf.Max(kb.size.x, 0.03f), Mathf.Max(kb.size.y, 0.02f), Mathf.Max(kb.size.z, 0.03f));
        var krb = keyGo.AddComponent<Rigidbody>(); krb.mass = 0.08f; krb.drag = 0.2f; krb.angularDrag = 0.6f; krb.interpolation = RigidbodyInterpolation.Interpolate;
        var kpk = keyGo.AddComponent<VRCPickup>(); kpk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; kpk.InteractionText = "Key"; kpk.UseText = "Unlock"; kpk.proximity = Proximity;
        keyGo.AddComponent<VRCObjectSync>();
        // the bit is the narrower end of the key
        float zMin = kb.min.z, zMax = kb.max.z, wLo = 0f, wHi = 0f;
        { float a0 = float.MaxValue, a1 = float.MinValue, b0 = float.MaxValue, b1 = float.MinValue;
          foreach (var v in Verts(mKey)) { if (v.z < zMin + 0.015f) { a0 = Mathf.Min(a0, v.x); a1 = Mathf.Max(a1, v.x); } if (v.z > zMax - 0.015f) { b0 = Mathf.Min(b0, v.x); b1 = Mathf.Max(b1, v.x); } }
          wLo = a1 - a0; wHi = b1 - b0; }
        var tip = new GameObject("tip").transform; tip.SetParent(keyGo.transform, false); tip.gameObject.layer = PickupLayer;
        tip.localPosition = new Vector3(0, 0, wHi < wLo ? zMax : zMin);
        var lk = keyGo.AddUdonSharpComponent<LoreKey>();
        lk.cabinLock = lockComp; lk.tip = tip;
        UdonSharpEditorUtility.CopyProxyToUdon(lk); EditorUtility.SetDirty(lk);
        if (lockComp == null) log.Add("5 WARNING the key has no padlock to open (padlock step failed)");
        ghostKey = keyGo.AddUdonSharpComponent<HeldGhost>(); ghostKey.solid = new Collider[] { kbox };
        Moving(keyGo.transform);
        keyGo.SetActive(false);

        // FairyDig on the ring
        var mgr = Object.FindObjectOfType<FireManager>(true);
        if (mgr == null) log.Add("6 WARNING no FireManager: no dig puffs, and the shovel cannot work");
        var fd = ringBox.gameObject.AddUdonSharpComponent<FairyDig>();
        fd.manager = mgr; fd.key = keyGo; fd.pile = pile.transform; fd.pileFull = pileFull; fd.hole = hole.transform;
        fd.radius = R + 0.1f; fd.below = 0.6f; fd.above = 1.7f; fd.digsNeeded = 3;
        UdonSharpEditorUtility.CopyProxyToUdon(fd); EditorUtility.SetDirty(fd);

        // the shovel at the ring's edge, lying on flat ground, its blade toward the middle
        Vector3 sPos = Vector3.zero, sDir = Vector3.forward; bool found = false;
        for (int a = 0; a < 16 && !found; a++)
        {
            float ang = (200f + a * 22.5f) * Mathf.Deg2Rad;
            var outw = new Vector3(Mathf.Cos(ang), 0, Mathf.Sin(ang));
            var mid = centre + outw * (R + 0.75f);
            var inner = mid - outw * 0.5f; var outer = mid + outw * 0.6f;
            if (CampsiteBigTree.Inside(inner.x, inner.z, 0.4f) || CampsiteBigTree.Inside(outer.x, outer.z, 0.4f)) continue;
            float gi = G(inner.x, inner.z), go = G(outer.x, outer.z);
            if (Mathf.Abs(gi - go) > 0.15f) continue;
            var m3 = new Vector3(mid.x, G(mid.x, mid.z), mid.z);
            if (Physics.OverlapBox(m3 + Vector3.up * 0.15f, new Vector3(0.15f, 0.12f, 0.6f), Quaternion.LookRotation(-outw), ~(1 << PickupLayer), QueryTriggerInteraction.Ignore).Any(Solid)) continue;
            sPos = m3; sDir = -outw; found = true;
        }
        if (!found) { sDir = (centre - big.transform.position); sDir.y = 0; sDir.Normalize(); sPos = centre - sDir * (R + 0.75f); sPos.y = G(sPos.x, sPos.z); log.Add("5 note: no clear flat spot round the ring for the shovel; it lies on the tree's side"); }
        var shovel = Shovel(root, sPos, sDir, mgr, fd);
        if (shovel != null) ghostShovel = shovel;

        log.Add($"4 fairy ring at ({centre.x:F1}, {centre.y:F1}, {centre.z:F1}), {(new Vector2(centre.x, centre.z) - bc).magnitude:F1} m from the big tree, {CampsiteLayout.TrailDist(centre.x, centre.z):F1} m off the trail: {rs.Count} mushrooms, r {R} m; " +
                $"5 shovel at the ring's edge ({sPos.x:F1}, {sPos.z:F1}); 6 key under the ring (3 digs), bit at local z {tip.localPosition.z:F3}");
    }

    static HeldGhost Shovel(Transform root, Vector3 ground, Vector3 dir, FireManager mgr, FairyDig fd)
    {
        var g = new GameObject("Shovel"); g.layer = PickupLayer;
        g.transform.SetParent(root, false);
        var bb = mShovel.bounds;
        var box = g.AddComponent<BoxCollider>();
        box.size = new Vector3(Mathf.Max(bb.size.x, 0.06f), Mathf.Max(bb.size.y, 0.06f), Mathf.Max(bb.size.z, 0.06f)); box.center = new Vector3(0, 0, 0.115f);   // as CampfireSetup built it
        g.transform.SetPositionAndRotation(ground + Vector3.up * (box.size.y * 0.5f + 0.006f), Quaternion.LookRotation(dir, Vector3.up));
        var rb = g.AddComponent<Rigidbody>(); rb.mass = 1.2f; rb.drag = 0.1f; rb.angularDrag = 0.5f; rb.interpolation = RigidbodyInterpolation.Interpolate;
        var pk = g.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = "Shovel"; pk.UseText = "Dig"; pk.proximity = Proximity;
        g.AddComponent<VRCObjectSync>();
        var model = Model(g.transform, "kit_shovel", mShovel, Vector3.zero, Quaternion.Euler(0, 180, 0), Vector3.one, ShadowCastingMode.On, matSpade);
        model.layer = PickupLayer;
        var blade = new GameObject("blade"); blade.layer = PickupLayer; blade.transform.SetParent(g.transform, false); blade.transform.localPosition = new Vector3(0, 0, 0.54f);
        var clump = Model(g.transform, "dirt", Resources.GetBuiltinResource<Mesh>("Sphere.fbx"), new Vector3(0, 0.035f, 0.54f), Quaternion.identity, new Vector3(0.17f, 0.08f, 0.2f), ShadowCastingMode.Off, Or(matClump, matSoil));
        clump.layer = PickupLayer; clump.SetActive(false);
        var fs = g.AddUdonSharpComponent<FireShovel>();
        fs.manager = mgr; fs.bucket = Object.FindObjectOfType<FireBucket>(true); fs.blade = blade.transform; fs.dirt = clump; fs.fairy = fd;
        UdonSharpEditorUtility.CopyProxyToUdon(fs); EditorUtility.SetDirty(fs);
        if (fs.bucket == null) log.Add("5 note: no FireBucket in the scene (the shovel only digs and smothers)");
        var hg = g.AddUdonSharpComponent<HeldGhost>(); hg.solid = new Collider[] { box };
        Moving(g.transform);
        return hg;
    }

    // ---- HeldGhost ground settings and the watch list ---------------------------------------------------------------------
    static void Ghosts()
    {
        var watchGo = GameObject.Find(CampsiteInteract.WatchName);
        var watch = watchGo != null ? watchGo.GetComponent<HeldGhost>() : null;
        if (watch == null) { log.Add("held ghosts: WARNING no PickupGroundWatch"); return; }
        var terrain = watch.terrain;
        if (terrain == null) { var tt = Terrain.activeTerrain != null ? Terrain.activeTerrain : Object.FindObjectOfType<Terrain>(); if (tt != null) terrain = tt.GetComponent<TerrainCollider>(); }
        var list = (watch.all ?? new HeldGhost[0]).Where(h => h != null).ToList();
        int before = watch.all != null ? watch.all.Length : 0, added = 0;
        foreach (var hg in new[] { ghostShovel, ghostKey })
        {
            if (hg == null) continue;
            hg.terrain = terrain; hg.terrainMask = watch.terrainMask; hg.groundMask = watch.groundMask;
            UdonSharpEditorUtility.CopyProxyToUdon(hg); EditorUtility.SetDirty(hg);
            if (!list.Contains(hg)) { list.Add(hg); added++; }
        }
        watch.all = list.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch); EditorUtility.SetDirty(watch);
        log.Add($"held ghosts: shovel + key, watch list {before} -> {watch.all.Length} ({added} added, stale entries dropped)");
    }
}
