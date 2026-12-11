// Chest cooler prop (12-11): "Esky Cooler" by rileylane (Sketchfab, CC BY 4.0, see ../CREDITS.md). A resting decor prop:
// box collider, no rigidbody, no pickup. Import settings (1K albedo/normal, 512 linear mask), one Prop Fade material
// (R metallic, G occlusion, A smoothness from cooler_ms.png), a prefab, and Place(): one cooler beside the stage camp's
// picnic table on the first clear side. Also refreshes the credits board's models card in place.
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

public static class CoolerSetup
{
    const string Dir = "Assets/Cooler/";
    const string PrefabPath = Dir + "Generated/Cooler.prefab";
    const int PickupLayer = 13, Foliage = 23;

    [MenuItem("Campsite/Cooler/Import settings + prefab")]
    public static void Build()
    {
        Importers();
        if (!AssetDatabase.IsValidFolder(Dir + "Generated")) AssetDatabase.CreateFolder("Assets/Cooler", "Generated");
        var mesh = AssetDatabase.LoadAllAssetsAtPath(Dir + "Models/esky_cooler.fbx").OfType<Mesh>().FirstOrDefault();
        if (mesh == null) { Debug.LogError("[Cooler] no mesh in esky_cooler.fbx"); return; }
        var mat = Mat();
        var g = new GameObject("Cooler");
        var model = new GameObject("model"); model.transform.SetParent(g.transform, false);
        var b = mesh.bounds;
        model.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);
        model.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = model.AddComponent<MeshRenderer>(); r.sharedMaterial = mat;
        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
        var bc = g.AddComponent<BoxCollider>(); bc.size = b.size; bc.center = new Vector3(0, b.size.y / 2, 0);
        var lod = g.AddComponent<LODGroup>();
        lod.fadeMode = LODFadeMode.CrossFade; lod.animateCrossFading = true;
        lod.SetLODs(new[] { new LOD(0.012f, new Renderer[] { r }) });
        foreach (var t in g.GetComponentsInChildren<Transform>(true))
            GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);
        PrefabUtility.SaveAsPrefabAsset(g, PrefabPath);
        Object.DestroyImmediate(g);
        Debug.Log($"[Cooler] prefab {PrefabPath}: {mesh.triangles.Length / 3} tris, size {b.size:F2}");
    }

    static void Importers()
    {
        var mi = AssetImporter.GetAtPath(Dir + "Models/esky_cooler.fbx") as ModelImporter;
        if (mi != null)
        {
            bool dirty = false;
            if (!mi.bakeAxisConversion) { mi.bakeAxisConversion = true; dirty = true; }
            if (mi.materialImportMode != ModelImporterMaterialImportMode.None) { mi.materialImportMode = ModelImporterMaterialImportMode.None; dirty = true; }
            if (mi.importCameras || mi.importLights || mi.importAnimation) { mi.importCameras = false; mi.importLights = false; mi.importAnimation = false; dirty = true; }
            if (dirty) mi.SaveAndReimport();
        }
        foreach (var (f, size) in new[] { ("cooler_albedo.png", 1024), ("cooler_normal.png", 1024), ("cooler_ms.png", 512) })
        {
            var ti = AssetImporter.GetAtPath(Dir + "Textures/" + f) as TextureImporter;
            if (ti == null) { Debug.LogWarning("[Cooler] missing " + f); continue; }
            bool dirty = false;
            if (ti.maxTextureSize != size) { ti.maxTextureSize = size; dirty = true; }
            if (ti.textureCompression != TextureImporterCompression.Compressed) { ti.textureCompression = TextureImporterCompression.Compressed; dirty = true; }
            if (f == "cooler_normal.png" && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; dirty = true; }
            if (f == "cooler_ms.png" && ti.sRGBTexture) { ti.sRGBTexture = false; dirty = true; }
            if (f == "cooler_albedo.png" && ti.alphaSource != TextureImporterAlphaSource.None) { ti.alphaSource = TextureImporterAlphaSource.None; dirty = true; }   // DXT1
            if (dirty) ti.SaveAndReimport();
        }
    }

    static Material Mat()
    {
        string path = Dir + "Generated/esky_cooler.mat";
        var sh = Shader.Find("Campsite/Prop Fade") ?? Shader.Find("Standard");
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh; m.enableInstancing = true;
        Texture2D Tex(string f) => AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Textures/" + f);
        m.SetTexture("_MainTex", Tex("cooler_albedo.png")); m.SetColor("_Color", Color.white);
        m.SetTexture("_BumpMap", Tex("cooler_normal.png")); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP");
        var ms = Tex("cooler_ms.png");
        m.SetTexture("_MetallicGlossMap", ms); m.EnableKeyword("_METALLICGLOSSMAP"); m.SetFloat("_GlossMapScale", 1f);
        m.SetTexture("_OcclusionMap", ms); m.SetFloat("_OcclusionStrength", 1f); m.EnableKeyword("_PROPFADE_OCCLUSION");
        EditorUtility.SetDirty(m); AssetDatabase.SaveAssets();
        return m;
    }

    // ---- place: one cooler on the ground beside the stage camp's picnic table, long side along the table ----------------
    [MenuItem("Campsite/Cooler/Place at the stage camp (open scene)")]
    public static void PlaceMenu() { Place(); EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene()); }

    public static string Place()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null) { Build(); prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath); }
        var table = GameObject.Find("StageTable");
        if (table == null) return "no StageTable";
        var parent = table.transform.parent;
        for (var o = parent.Find("Cooler"); o != null; o = parent.Find("Cooler")) Object.DestroyImmediate(o.gameObject);
        // the table mesh in its own space: long axis and ends
        var tm = table.GetComponentInChildren<MeshFilter>();
        var tt = tm.transform; var tb = tm.sharedMesh.bounds;
        // the table model may be Z-up: of its three local axes, the one nearest world up is the height; of the other two
        // the longer is the table's length
        var ax = new[] { (tt.right, tb.extents.x * tt.lossyScale.x), (tt.up, tb.extents.y * tt.lossyScale.y), (tt.forward, tb.extents.z * tt.lossyScale.z) }
            .OrderBy(a => Mathf.Abs(a.Item1.y)).Take(2).OrderByDescending(a => a.Item2).ToArray();
        Vector3 axis = ax[0].Item1; axis.y = 0; axis.Normalize();
        Vector3 side = Vector3.Cross(Vector3.up, axis);
        float halfLong = ax[0].Item2, halfShort = ax[1].Item2;
        var c = tt.TransformPoint(tb.center); c.y = table.transform.position.y;
        var bc = prefab.GetComponent<BoxCollider>();
        Physics.SyncTransforms();
        int mask = ~(1 << Foliage | 1 << PickupLayer);
        var cands = new[] {
            (c + axis * (halfLong + 0.45f), Quaternion.LookRotation(axis)),   // past either end, cooler across the end
            (c - axis * (halfLong + 0.45f), Quaternion.LookRotation(axis)),
            (c + side * (halfShort + 0.5f) + axis * (halfLong - 0.5f), Quaternion.LookRotation(side)),
            (c - side * (halfShort + 0.5f) + axis * (halfLong - 0.5f), Quaternion.LookRotation(side)) };
        foreach (var (p0, rot) in cands)
        {
            float y = Ground(p0.x, p0.z);
            var p = new Vector3(p0.x, y - 0.015f, p0.z);   // sunk 1.5 cm so the rounded bottom meets the uneven ground
            var hits = Physics.OverlapBox(p + rot * bc.center + Vector3.up * 0.03f, bc.size / 2 + new Vector3(0.05f, 0, 0.05f), rot, mask, QueryTriggerInteraction.Ignore).Where(h => !(h is TerrainCollider)).ToArray();
            if (hits.Length > 0) continue;
            var g = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            g.name = "Cooler"; g.transform.SetPositionAndRotation(p, rot);   // cooler long side (X): across the table's end, or along its side
            Credits();
            return $"cooler at {p:F2} yaw {g.transform.eulerAngles.y:F0}";
        }
        return "no clear spot beside the table";
    }

    static float Ground(float x, float z)
    {
        var t = Terrain.activeTerrain;
        float y = t != null ? t.SampleHeight(new Vector3(x, 0, z)) + t.transform.position.y : 0;
        if (Physics.Raycast(new Vector3(x, y + 3, z), Vector3.down, out var hit, 6f, ~(1 << Foliage | 1 << PickupLayer), QueryTriggerInteraction.Ignore)) y = Mathf.Max(y, hit.point.y);
        return y;
    }

    // the CC BY line appended once to the credits board's models card in place, as R9DisplayTent does (the board is not
    // rebuilt; CampCreditsBoard.Extra has the line for rebuilds)
    public const string Credit = "<b><color=#F1F4F7>“Esky Cooler”</color></b> by rileylane (Sketchfab)";
    public static string Credits()
    {
        var board = GameObject.Find(CampCreditsBoard.Name);
        if (board == null) return "no credits board: add by hand: " + Credit;
        var card = board.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "card_models");
        if (card == null) return "no card_models on the board";
        var texts = card.GetComponentsInChildren<Text>(true).Where(t => t.name == "col_a" || t.name == "col_b" || t.name == "body").ToList();
        if (texts.Count == 0) return "card_models has no text";
        if (texts.Any(t => t.text.Contains("Esky Cooler"))) return "credit already on the board";
        var into = texts.FirstOrDefault(t => t.name == "col_b" && t.text.Trim().Length > 0) ?? texts.FirstOrDefault(t => t.name == "col_a") ?? texts[0];
        Undo.RecordObject(into, "Cooler credit");
        into.text = into.text.TrimEnd() + (into.text.Trim().Length > 0 ? "\n\n" : "") + Credit;
        EditorUtility.SetDirty(into);
        return "credit added to " + into.name;
    }
}
