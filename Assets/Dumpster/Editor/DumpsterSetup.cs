// The big dumpster (Cor 12-11, admin-free map: "put a big garbage bin somewhere for people to dump trash cans"):
// "Dumpster" by jacobsiepker (Blend Swap 17893, CC BY 3.0, see ../CREDITS.md). A resting prop: hollow (floor + four
// walls, each as high as the rim above it, so trash and cans can go in), no rigidbody. A trigger box over the open top
// carries Dumpster.cs: a trash can held over it and tipped upside down is emptied for good (LitterManager._EmptyCan),
// with a metal clang for everyone. Build(): import settings, Prop Fade material, U# program asset, prefab. Place(): one
// dumpster on flat clear ground near the stage camp, wired to the LitterManager. Idempotent; does not save the scene.
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

public static class DumpsterSetup
{
    const string Dir = "Assets/Dumpster/";
    const string PrefabPath = Dir + "Generated/Dumpster.prefab";
    const int PickupLayer = 13, Foliage = 23, IgnoreRaycast = 2;
    const float Wall = 0.05f;

    [MenuItem("Campsite/Dumpster/Import settings + prefab")]
    public static string Build()
    {
        Importers();
        ProgramAsset();
        if (!AssetDatabase.IsValidFolder(Dir + "Generated")) AssetDatabase.CreateFolder("Assets/Dumpster", "Generated");
        var mesh = AssetDatabase.LoadAllAssetsAtPath(Dir + "Models/dumpster.fbx").OfType<Mesh>().FirstOrDefault();
        if (mesh == null) return "[Dumpster] no mesh in dumpster.fbx";
        var mat = Mat();
        var g = new GameObject("Dumpster");
        var model = new GameObject("model"); model.transform.SetParent(g.transform, false);
        var b = mesh.bounds;
        var o = new Vector3(-b.center.x, -b.min.y, -b.center.z);
        model.transform.localPosition = o;
        model.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = model.AddComponent<MeshRenderer>(); r.sharedMaterial = mat;
        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
        // hollow body: each wall as high as the highest vertex along it (the rim slopes from back to front)
        var v = mesh.vertices;
        float Top(System.Func<Vector3, bool> near) { var s = v.Where(near).ToArray(); return s.Length > 0 ? s.Max(p => p.y) : b.max.y; }
        float x1 = b.extents.x, z1 = b.extents.z, x0 = x1 - Wall, z0 = z1 - Wall, h = b.size.y;
        float hBack = Top(p => p.z - b.center.z > z1 - 0.12f) - b.min.y, hFront = Top(p => p.z - b.center.z < -z1 + 0.12f) - b.min.y;
        float hSide = Mathf.Max(hBack, hFront);
        void Box(Vector3 min, Vector3 max, GameObject on = null) { var bc = (on ?? g).AddComponent<BoxCollider>(); bc.center = (min + max) / 2f; bc.size = max - min; }
        Box(new Vector3(-x1, 0f, -z1), new Vector3(x1, 0.12f, z1));            // floor (the model's base sits ~10 cm up)
        Box(new Vector3(-x1, 0f, -z1), new Vector3(-x0, hSide, z1));           // left
        Box(new Vector3(x0, 0f, -z1), new Vector3(x1, hSide, z1));             // right
        Box(new Vector3(-x0, 0f, -z1), new Vector3(x0, hFront, -z0));          // front
        Box(new Vector3(-x0, 0f, z0), new Vector3(x0, hBack, z1));             // back
        // the dump zone over the opening
        var zone = new GameObject("DumpZone"); zone.transform.SetParent(g.transform, false); zone.layer = IgnoreRaycast;
        var zc = zone.AddComponent<BoxCollider>(); zc.isTrigger = true;
        float lo = Mathf.Min(hFront, hBack) - 0.3f, hi = Mathf.Max(hFront, hBack) + 0.7f;
        zc.center = new Vector3(0f, (lo + hi) / 2f, 0f); zc.size = new Vector3(2f * x0, hi - lo, 2f * z0);
        var src = zone.AddComponent<AudioSource>();
        src.playOnAwake = false; src.spatialBlend = 1f; src.rolloffMode = AudioRolloffMode.Logarithmic; src.minDistance = 2f; src.maxDistance = 25f; src.volume = 0.8f;
        var d = zone.AddUdonSharpComponent<Dumpster>();
        d.audioSource = src;
        d.clangs = new[] { "000", "001", "002" }.Select(n => AssetDatabase.LoadAssetAtPath<AudioClip>(Dir + "Sounds/dump_" + n + ".ogg")).Where(c => c != null).ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(d);
        var lod = g.AddComponent<LODGroup>();
        lod.fadeMode = LODFadeMode.CrossFade; lod.animateCrossFading = true;
        lod.SetLODs(new[] { new LOD(0.01f, new Renderer[] { r }) });
        GameObjectUtility.SetStaticEditorFlags(g, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);
        GameObjectUtility.SetStaticEditorFlags(model, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.OccluderStatic);
        PrefabUtility.SaveAsPrefabAsset(g, PrefabPath);
        Object.DestroyImmediate(g);
        return $"[Dumpster] prefab {PrefabPath}: {mesh.triangles.Length / 3} tris, size {b.size:F2}, rim front {hFront:F2} back {hBack:F2}";
    }

    static void ProgramAsset()
    {
        string asset = Dir + "Scripts/Dumpster.asset";
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(asset) != null) return;
        var pa = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
        pa.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(Dir + "Scripts/Dumpster.cs");
        AssetDatabase.CreateAsset(pa, asset);
        AssetDatabase.SaveAssets();
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync(new UdonSharp.Compiler.UdonSharpCompileOptions { IsEditorBuild = true });
    }

    static void Importers()
    {
        var mi = AssetImporter.GetAtPath(Dir + "Models/dumpster.fbx") as ModelImporter;
        if (mi != null)
        {
            bool dirty = false;
            if (!mi.bakeAxisConversion) { mi.bakeAxisConversion = true; dirty = true; }
            if (mi.materialImportMode != ModelImporterMaterialImportMode.None) { mi.materialImportMode = ModelImporterMaterialImportMode.None; dirty = true; }
            if (mi.importCameras || mi.importLights || mi.importAnimation) { mi.importCameras = false; mi.importLights = false; mi.importAnimation = false; dirty = true; }
            if (dirty) mi.SaveAndReimport();
        }
        foreach (var (f, size) in new[] { ("dumpster_albedo.png", 1024), ("dumpster_normal.png", 1024), ("dumpster_ms.png", 512) })
        {
            var ti = AssetImporter.GetAtPath(Dir + "Textures/" + f) as TextureImporter;
            if (ti == null) { Debug.LogWarning("[Dumpster] missing " + f); continue; }
            bool dirty = false;
            if (ti.maxTextureSize != size) { ti.maxTextureSize = size; dirty = true; }
            if (ti.textureCompression != TextureImporterCompression.Compressed) { ti.textureCompression = TextureImporterCompression.Compressed; dirty = true; }
            if (!ti.crunchedCompression) { ti.crunchedCompression = true; ti.compressionQuality = f.Contains("normal") ? 85 : 70; dirty = true; }
            if (f.Contains("normal") && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; dirty = true; }
            if (f.Contains("_ms") && ti.sRGBTexture) { ti.sRGBTexture = false; dirty = true; }
            if (f.Contains("albedo") && ti.alphaSource != TextureImporterAlphaSource.None) { ti.alphaSource = TextureImporterAlphaSource.None; dirty = true; }
            if (dirty) ti.SaveAndReimport();
        }
        foreach (var n in new[] { "000", "001", "002" })
        {
            var ai = AssetImporter.GetAtPath(Dir + "Sounds/dump_" + n + ".ogg") as AudioImporter;
            if (ai == null) continue;
            if (!ai.forceToMono) { ai.forceToMono = true; ai.SaveAndReimport(); }
        }
    }

    static Material Mat()
    {
        string path = Dir + "Generated/dumpster.mat";
        var sh = Shader.Find("Campsite/Prop Fade") ?? Shader.Find("Standard");
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh; m.enableInstancing = true;
        Texture2D Tex(string f) => AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Textures/" + f);
        m.SetTexture("_MainTex", Tex("dumpster_albedo.png")); m.SetColor("_Color", Color.white);
        m.SetTexture("_BumpMap", Tex("dumpster_normal.png")); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP");
        var ms = Tex("dumpster_ms.png");
        m.SetTexture("_MetallicGlossMap", ms); m.EnableKeyword("_METALLICGLOSSMAP"); m.SetFloat("_GlossMapScale", 1f);
        m.SetTexture("_OcclusionMap", ms); m.SetFloat("_OcclusionStrength", 1f); m.EnableKeyword("_PROPFADE_OCCLUSION");
        EditorUtility.SetDirty(m); AssetDatabase.SaveAssets();
        return m;
    }

    // ---- place: flat clear ground near the stage camp, its open front toward the camp -----------------------------
    [MenuItem("Campsite/Dumpster/Place near the stage camp (open scene)")]
    public static void PlaceMenu() { Debug.Log(Place(new Vector3(-80f, 0f, 10f))); EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene()); }

    // Cor 12-11: by the park's restroom (the vault toilet on the campground road), on its dirt pad beside it, the open
    // front toward the road
    [MenuItem("Campsite/Dumpster/Place by the restroom (open scene)")]
    public static void PlaceRestroomMenu() { Debug.Log(PlaceRestroom()); EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene()); }
    public static string PlaceRestroom()
    {
        var wc = GameObject.Find("VaultToilet");
        if (wc == null) return "no VaultToilet";
        var t = wc.transform; var f = t.forward; f.y = 0; f.Normalize(); var side = Vector3.Cross(Vector3.up, f);
        // the doors are on the toilet's -Z face: stand beside it, open front the same way as the doors
        string r = "";
        foreach (float sx in new[] { 1f, -1f })
        {
            var at = t.position + side * (3.3f * sx) - f * 0.4f;
            r = Place(at, at - f * 10f, 1.5f);
            if (r.StartsWith("dumpster at")) return r;
        }
        return r;
    }

    public static string Place(Vector3 near) { var camp = GameObject.Find("StageTable"); return Place(near, camp != null ? camp.transform.position : near, 14f); }

    public static string Place(Vector3 near, Vector3 look, float reach)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null) { Debug.Log(Build()); prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath); }
        foreach (var old in Object.FindObjectsOfType<Dumpster>(true).Select(x => x.transform.root.gameObject).Distinct().ToList()) Object.DestroyImmediate(old);
        var lm = Object.FindObjectOfType<LitterManager>(true);
        var cols = prefab.GetComponents<BoxCollider>();
        var bmin = cols.Select(c => c.center - c.size / 2).Aggregate(Vector3.Min); var bmax = cols.Select(c => c.center + c.size / 2).Aggregate(Vector3.Max);
        var half = (bmax - bmin) / 2 + new Vector3(0.3f, 0f, 0.3f); var ctr = (bmin + bmax) / 2;
        Physics.SyncTransforms();
        int mask = ~(1 << Foliage | 1 << PickupLayer | 1 << IgnoreRaycast);
        for (float r = 0f; r <= reach; r += 0.25f)
            for (int a = 0; a < 24; a++)
            {
                var p0 = near + Quaternion.Euler(0, a * 15f, 0) * Vector3.forward * r;
                var dir = look - p0; dir.y = 0; if (dir.sqrMagnitude < 0.01f) dir = Vector3.forward;
                var rot = Quaternion.LookRotation(-dir.normalized);   // the low front (model -Z) faces the camp
                // flat: the four corners and the centre within 15 cm of each other
                var ys = new[] { Vector3.zero, new Vector3(-half.x, 0, -half.z), new Vector3(half.x, 0, -half.z), new Vector3(-half.x, 0, half.z), new Vector3(half.x, 0, half.z) }
                    .Select(c => Ground(p0 + rot * c)).ToArray();
                if (ys.Max() - ys.Min() > 0.15f) continue;
                var p = new Vector3(p0.x, ys.Min() - 0.02f, p0.z);
                var hits = Physics.OverlapBox(p + rot * ctr + Vector3.up * 0.1f, half, rot, mask, QueryTriggerInteraction.Ignore).Where(h => !(h is TerrainCollider)).ToArray();
                if (hits.Length > 0) continue;
                // keep off the roads/paths' middle: no road collider under the centre
                var g = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                g.name = "Dumpster"; g.transform.SetPositionAndRotation(p, rot);
                var d = g.GetComponentInChildren<Dumpster>(true);
                if (d != null && lm != null) { d.manager = lm; UdonSharpEditorUtility.CopyProxyToUdon(d); PrefabUtility.RecordPrefabInstancePropertyModifications(d); }
                return $"dumpster at {p:F2} yaw {g.transform.eulerAngles.y:F0} ({Credits()})";
            }
        return "no flat clear spot near " + near;
    }

    static float Ground(Vector3 at)
    {
        var t = Terrain.activeTerrain;
        float y = t != null ? t.SampleHeight(at) + t.transform.position.y : 0;
        if (Physics.Raycast(new Vector3(at.x, y + 3, at.z), Vector3.down, out var hit, 6f, ~(1 << Foliage | 1 << PickupLayer | 1 << IgnoreRaycast), QueryTriggerInteraction.Ignore)) y = Mathf.Max(y, hit.point.y);
        return y;
    }

    public const string Credit = "<b><color=#F1F4F7>“Dumpster”</color></b> by jacobsiepker (Blend Swap)";
    public static string Credits()
    {
        var board = GameObject.Find(CampCreditsBoard.Name);
        if (board == null) return "no credits board: add by hand: " + Credit;
        var card = board.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "card_models");
        if (card == null) return "no card_models on the board";
        var texts = card.GetComponentsInChildren<Text>(true).Where(t => t.name == "col_a" || t.name == "col_b" || t.name == "body").ToList();
        if (texts.Count == 0) return "card_models has no text";
        if (texts.Any(t => t.text.Contains("“Dumpster”"))) return "credit already on the board";
        var into = texts.FirstOrDefault(t => t.name == "col_b" && t.text.Trim().Length > 0) ?? texts.FirstOrDefault(t => t.name == "col_a") ?? texts[0];
        Undo.RecordObject(into, "Dumpster credit");
        into.text = into.text.TrimEnd() + (into.text.Trim().Length > 0 ? "\n\n" : "") + Credit;
        EditorUtility.SetDirty(into);
        return "credit added to " + into.name;
    }
}
