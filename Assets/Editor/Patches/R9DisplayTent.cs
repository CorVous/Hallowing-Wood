using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

// Round 21 display tent (Cor 12-03: put the display tent at the walk-in camp "with white coverings"), applied IN PLACE to
// the open scene (Assets/Campsite/TestForestVRC.unity). Idempotent: run it twice and nothing doubles. It does not save.
//   Assets   Models/DisplayTent/display_tent.fbx: "Display Tent" by Dimension Dazzle (Sketchfab, CC BY 4.0) made a
//            4.5 x 3.0 m pop-up canopy, 3.09 m peak, valance bottom 2.05 m, low side and back covers 0.76 m, 5 legs
//            (none in the middle of the open side), decimated 79k -> 8k tris; submesh 0 white fabric, 1 metal frame
//            (Tools~/prep_display_tent.py, Blender 4.5). Import: bake axis conversion, no FBX materials. Materials
//            DisplayTent_Fabric / DisplayTent_Frame on Campsite/Prop Fade (Light Volumes aware).
//   Place    under the empty "StageTentSpot" (made by the staging helper beside the supply shack, +Z toward the open
//            side, a table centred under it): DisplayTent at local zero, its open side along +Z (read from the FBX's
//            "open_side" marker). No StageTentSpot: a warning, assets still imported, nothing placed. A DisplayTent
//            already in the scene keeps its transform (Cor may have nudged it) and only has its parts rebuilt.
//   Colliders thin boxes: 5 legs, the valance band (2.05-2.34 m), the low side and back covers. Nothing between
//            the ground and 2.05 m across the open front, so players walk in under it.
//   Credits  the CC BY line appended to the credits board's models card (CampCreditsBoard.Extra has it for rebuilds).
public static class R9DisplayTent
{
    const string Dir = "Assets/Campsite/Models/DisplayTent/";
    const string Fbx = Dir + "display_tent.fbx", TexPath = Dir + "display_tent_fabric.png";
    const string FadeShader = "Campsite/Prop Fade", SpotName = "StageTentSpot", RootName = "DisplayTent";
    const string ModelName = "tent_model", CollName = "tent_colliders";
    public const string Credit = "<b><color=#F1F4F7>“Display Tent”</color></b> by Dimension Dazzle (Sketchfab)";
    const float Peak = 3.089f, Aspect = 3.089f / 4.516f;   // height, height / long side of the prepped mesh
    const int Foliage = 23, PickupLayer = 13;
    static List<string> log;

    // tent space: open side +Z, X along the open side, origin on the ground at the centre (prep_display_tent.py info.json)
    static readonly (string name, Vector3 centre, Vector3 size)[] Boxes = {
        ("col_leg_front_l",  new Vector3(-2.222f, 0.88f,  1.439f), new Vector3(0.07f, 2.36f, 0.07f)),   // legs: 0.3 m into the ground to the valance
        ("col_leg_front_r",  new Vector3( 2.222f, 0.88f,  1.439f), new Vector3(0.07f, 2.36f, 0.07f)),
        ("col_leg_back_l",   new Vector3(-2.222f, 0.88f, -1.439f), new Vector3(0.07f, 2.36f, 0.07f)),
        ("col_leg_back_mid", new Vector3( 0f,     0.88f, -1.439f), new Vector3(0.07f, 2.36f, 0.07f)),
        ("col_leg_back_r",   new Vector3( 2.222f, 0.88f, -1.439f), new Vector3(0.07f, 2.36f, 0.07f)),
        ("col_roof",         new Vector3( 0f,     2.195f, 0f),     new Vector3(4.52f, 0.30f, 3.02f)),   // the valance band, 2.045-2.345 m
        ("col_cover_l",      new Vector3(-2.224f, 0.39f,  0f),     new Vector3(0.05f, 0.78f, 2.84f)),   // low covers, 0.76 m
        ("col_cover_r",      new Vector3( 2.224f, 0.39f,  0f),     new Vector3(0.05f, 0.78f, 2.84f)),
        ("col_cover_back",   new Vector3( 0f,     0.39f, -1.439f), new Vector3(4.42f, 0.78f, 0.05f)) };

    [MenuItem("Campsite/Patches/R9DisplayTent (display tent at the walk-in camp)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        var sh = Shader.Find(FadeShader);
        if (sh == null) return "[R9DisplayTent] shader " + FadeShader + " missing: nothing done";
        AssetDatabase.Refresh();
        var mesh = ImportModel(out var modelRot, out var modelScale, out bool axesOk);
        var fabric = Mat(sh, "DisplayTent_Fabric", true);
        var frame = Mat(sh, "DisplayTent_Frame", false);
        AssetDatabase.SaveAssets();

        if (mesh == null) log.Add("WARNING no mesh in " + Fbx + ": nothing placed");
        else if (!axesOk) log.Add("WARNING the model's axes look wrong (see above): nothing placed");
        else
        {
            var spot = SceneTransforms().FirstOrDefault(t => t.name == SpotName);
            var root = SceneTransforms().FirstOrDefault(t => t.name == RootName && t.Find(ModelName) != null);
            if (root == null && spot == null)
            {
                Debug.LogWarning("[R9DisplayTent] no " + SpotName + " in the open scene: tent assets imported, tent not placed");
                log.Add("WARNING no " + SpotName + ": assets imported, tent not placed (run again once the staging helper's spot is in)");
            }
            else Place(spot, root, mesh, modelRot, modelScale, fabric, frame);
        }
        try { Credits(); }
        catch (System.Exception e) { log.Add("credits: FAILED " + e.Message); Debug.LogException(e); }

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        var s = "[R9DisplayTent] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static IEnumerable<Transform> SceneTransforms() =>
        Object.FindObjectsOfType<Transform>(true).Where(t => t.gameObject.scene.IsValid() && !EditorUtility.IsPersistent(t));

    // ================================================================================================================= assets
    // the import settings, then the mesh and how to stand it: open side (the FBX's "open_side" empty) to +Z, base on y 0
    static Mesh ImportModel(out Quaternion rot, out float scale, out bool axesOk)
    {
        rot = Quaternion.identity; scale = 1f; axesOk = false;
        var mi = AssetImporter.GetAtPath(Fbx) as ModelImporter;
        if (mi == null) { log.Add("WARNING no model importer at " + Fbx); return null; }
        bool dirty = false;
        if (!mi.bakeAxisConversion) { mi.bakeAxisConversion = true; dirty = true; }
        if (mi.materialImportMode != ModelImporterMaterialImportMode.None) { mi.materialImportMode = ModelImporterMaterialImportMode.None; dirty = true; }
        if (mi.importAnimation || mi.animationType != ModelImporterAnimationType.None) { mi.importAnimation = false; mi.animationType = ModelImporterAnimationType.None; dirty = true; }
        if (mi.importCameras || mi.importLights) { mi.importCameras = false; mi.importLights = false; dirty = true; }
        if (mi.isReadable) { mi.isReadable = false; dirty = true; }
        if (mi.addCollider) { mi.addCollider = false; dirty = true; }
        if (mi.importNormals != ModelImporterNormals.Import) { mi.importNormals = ModelImporterNormals.Import; dirty = true; }
        if (mi.meshCompression != ModelImporterMeshCompression.Off) { mi.meshCompression = ModelImporterMeshCompression.Off; dirty = true; }
        if (dirty) { mi.SaveAndReimport(); log.Add("model import settings fixed and reimported"); }

        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx);
        var mf = asset != null ? asset.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(f => f.sharedMesh != null) : null;
        if (mf == null) return null;
        var mesh = mf.sharedMesh;
        var at = asset.transform;
        var b = mesh.bounds;
        // the mesh in the FBX root's space (bake axis conversion leaves the node unrotated; keep whatever is there)
        var toRoot = at.worldToLocalMatrix * mf.transform.localToWorldMatrix;
        var meshRot = toRoot.rotation; var meshScale = mf.transform.lossyScale.x / Mathf.Max(1e-6f, at.lossyScale.x);
        Vector3 centre = toRoot.MultiplyPoint3x4(b.center);
        var mark = asset.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "open_side");
        float yaw = 0f;
        if (mark != null)
        {
            var d = at.InverseTransformPoint(mark.position) - centre; d.y = 0;
            if (d.sqrMagnitude > 1e-4f) yaw = Mathf.Round(Vector3.SignedAngle(d, Vector3.forward, Vector3.up) / 90f) * 90f;
            log.Add("open side marker at " + d.ToString("F2") + " from the centre: model turned " + yaw.ToString("F0") + " deg");
        }
        else log.Add("WARNING no open_side marker in the FBX: open side assumed +Z (Blender -Y)");
        rot = Quaternion.Euler(0, yaw, 0) * meshRot;

        var size = Extent(b, rot, meshScale, out _);
        if (Mathf.Abs(size.y / Mathf.Max(size.x, size.z) - Aspect) > 0.12f)
        { log.Add("WARNING model stands " + size.ToString("F2") + " (expected about 4.52 x 3.09 x 3.00): axes off, check bakeAxisConversion"); return mesh; }
        axesOk = true;
        scale = meshScale;
        if (Mathf.Abs(size.y / Peak - 1f) > 0.03f) { scale *= Peak / size.y; log.Add("model rescaled x" + (Peak / size.y).ToString("F3") + " (stood " + size.y.ToString("F2") + " m)"); }
        int tris = 0; for (int i = 0; i < mesh.subMeshCount; i++) tris += (int)mesh.GetSubMesh(i).indexCount / 3;
        log.Add("model " + mesh.name + ": " + tris + " tris, " + mesh.subMeshCount + " submeshes, " + Extent(b, rot, scale, out _).ToString("F2") + " m");
        return mesh;
    }

    // size and min corner of a mesh's bounds turned and scaled
    static Vector3 Extent(Bounds b, Quaternion rot, float scale, out Vector3 min)
    {
        var lo = Vector3.one * 1e9f; var hi = -lo;
        for (int k = 0; k < 8; k++)
        {
            var c = b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
            var p = rot * (c * scale); lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
        }
        min = lo; return hi - lo;
    }

    static Texture2D Tex()
    {
        var ti = AssetImporter.GetAtPath(TexPath) as TextureImporter;
        if (ti == null) { log.Add("WARNING no texture " + TexPath); return null; }
        bool dirty = false;
        if (ti.textureType != TextureImporterType.Default) { ti.textureType = TextureImporterType.Default; dirty = true; }
        if (!ti.sRGBTexture) { ti.sRGBTexture = true; dirty = true; }
        if (ti.maxTextureSize != 1024) { ti.maxTextureSize = 1024; dirty = true; }
        if (!ti.mipmapEnabled) { ti.mipmapEnabled = true; dirty = true; }
        if (!ti.streamingMipmaps) { ti.streamingMipmaps = true; dirty = true; }
        if (ti.alphaSource != TextureImporterAlphaSource.None) { ti.alphaSource = TextureImporterAlphaSource.None; dirty = true; }
        if (ti.textureCompression != TextureImporterCompression.Compressed) { ti.textureCompression = TextureImporterCompression.Compressed; dirty = true; }
        if (dirty) ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath);
    }

    // Campsite/Prop Fade: white canvas (the source's folds kept as soft grey in the albedo) or plain brushed steel
    static Material Mat(Shader sh, string name, bool isFabric)
    {
        string path = Dir + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); log.Add("material " + name + " made"); }
        m.shader = sh; m.enableInstancing = true;
        m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP");
        m.SetTexture("_MetallicGlossMap", null); m.DisableKeyword("_METALLICGLOSSMAP");
        m.SetTexture("_OcclusionMap", null); m.DisableKeyword("_PROPFADE_OCCLUSION"); m.DisableKeyword("_DETAIL_MULX2");
        m.DisableKeyword("_EMISSION"); m.SetColor("_EmissionColor", Color.black);
        if (isFabric)
        {
            m.color = Color.white; m.mainTexture = Tex();
            m.SetFloat("_Metallic", 0f); m.SetFloat("_Glossiness", 0.12f);
        }
        else
        {
            m.color = new Color(0.62f, 0.63f, 0.65f); m.mainTexture = null;
            m.SetFloat("_Metallic", 0.75f); m.SetFloat("_Glossiness", 0.5f);
        }
        EditorUtility.SetDirty(m);
        return m;
    }

    // ================================================================================================================= place
    static void Place(Transform spot, Transform root, Mesh mesh, Quaternion rot, float scale, Material fabric, Material frame)
    {
        if (root == null)
        {
            root = new GameObject(RootName).transform;
            root.SetParent(spot, false); root.localPosition = Vector3.zero; root.localRotation = Quaternion.identity; root.localScale = Vector3.one;
            root.gameObject.layer = spot.gameObject.layer;
            log.Add("DisplayTent made under " + spot.name + " at " + root.position.ToString("F2") + ", open side facing " + root.forward.ToString("F2"));
        }
        else log.Add("DisplayTent already in the scene (under " + (root.parent != null ? root.parent.name : "the scene root") + "): parts rebuilt, transform kept");
        int layer = root.gameObject.layer;
        foreach (var n in new[] { ModelName, CollName })
            for (var t = root.Find(n); t != null; t = root.Find(n)) Object.DestroyImmediate(t.gameObject);

        // the model: open side +Z, base centre on the root
        var g = new GameObject(ModelName); g.layer = layer;
        g.transform.SetParent(root, false);
        Extent(mesh.bounds, rot, scale, out var lo);
        var size = Extent(mesh.bounds, rot, scale, out _);
        var centre = lo + size * 0.5f;
        g.transform.localRotation = rot; g.transform.localScale = Vector3.one * scale;
        g.transform.localPosition = -new Vector3(centre.x, lo.y, centre.z);
        g.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = g.AddComponent<MeshRenderer>();
        // the fabric is the bigger submesh (prep: ~6000 of 8000 tris), the frame the smaller
        var mats = new Material[Mathf.Max(1, mesh.subMeshCount)];
        int fabricSub = 0;
        for (int i = 1; i < mesh.subMeshCount; i++) if (mesh.GetSubMesh(i).indexCount > mesh.GetSubMesh(fabricSub).indexCount) fabricSub = i;
        for (int i = 0; i < mats.Length; i++) mats[i] = i == fabricSub ? fabric : frame;
        r.sharedMaterials = mats;
        r.shadowCastingMode = ShadowCastingMode.On; r.receiveShadows = true;
        r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
        GameObjectUtility.SetStaticEditorFlags(g, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);

        // ground under the legs (before our colliders exist): how far each foot floats or sinks
        Physics.SyncTransforms();
        int mask = ~(1 << Foliage | 1 << PickupLayer);
        var gaps = new List<string>(); float worst = 0f;
        foreach (var bx in Boxes.Where(x => x.name.StartsWith("col_leg")))
        {
            var foot = root.TransformPoint(new Vector3(bx.centre.x, 0, bx.centre.z));
            var hits = Physics.RaycastAll(foot + Vector3.up * 1.5f, Vector3.down, 4f, mask, QueryTriggerInteraction.Ignore)
                              .Where(h => !h.transform.IsChildOf(root)).OrderBy(h => h.distance).ToList();
            if (hits.Count == 0) { gaps.Add(bx.name.Substring(8) + " no ground"); continue; }
            float gap = foot.y - hits[0].point.y;
            if (Mathf.Abs(gap) > Mathf.Abs(worst)) worst = gap;
            if (Mathf.Abs(gap) > 0.05f) gaps.Add(bx.name.Substring(8) + (gap > 0 ? " floats " : " sinks ") + Mathf.Abs(gap).ToString("F2") + " m on " + hits[0].collider.name);
        }
        log.Add("feet: worst " + worst.ToString("+0.00;-0.00") + " m" + (gaps.Count > 0 ? " (" + string.Join(", ", gaps) + ")" : ", all on the ground"));

        // colliders: thin boxes, nothing across the open front below the valance
        var cg = new GameObject(CollName); cg.layer = layer; cg.transform.SetParent(root, false);
        GameObjectUtility.SetStaticEditorFlags(cg, StaticEditorFlags.BatchingStatic);
        var clash = new HashSet<string>();
        foreach (var bx in Boxes)
        {
            var c = new GameObject(bx.name); c.layer = layer; c.transform.SetParent(cg.transform, false);
            var bc = c.AddComponent<BoxCollider>(); bc.center = bx.centre; bc.size = bx.size;
            GameObjectUtility.SetStaticEditorFlags(c, StaticEditorFlags.BatchingStatic);
            // what else stands inside the tent's frame (the shack, a lamp...): reported, not moved
            var w = root.TransformPoint(bx.centre);
            foreach (var o in Physics.OverlapBox(w, Vector3.Scale(bx.size * 0.5f, root.lossyScale), root.rotation, mask, QueryTriggerInteraction.Ignore))
                if (!(o is TerrainCollider) && !o.transform.IsChildOf(root)) clash.Add(o.name + " (" + bx.name.Substring(4) + ")");
        }
        log.Add(Boxes.Length + " box colliders (5 legs, valance band 2.05-2.35 m, 3 low covers)"
                + (clash.Count > 0 ? "; WARNING overlapping: " + string.Join(", ", clash.Take(8)) : "; nothing else inside them"));
        EditorUtility.SetDirty(root.gameObject);
    }

    // ================================================================================================================= credits
    // as R9Condiments does: the line appended to the board's models card text, once
    static void Credits()
    {
        var board = SceneTransforms().FirstOrDefault(t => t.parent == null && t.name == CampCreditsBoard.Name);
        if (board == null) { log.Add("credits: no CreditsBoard in the scene: add by hand: " + Credit); return; }
        var card = board.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "card_models");
        if (card == null) { log.Add("credits: no card_models on the board"); return; }
        var texts = card.GetComponentsInChildren<Text>(true).Where(t => t.name == "col_a" || t.name == "col_b" || t.name == "body").ToList();
        if (texts.Count == 0) { log.Add("credits: card_models has no text"); return; }
        if (texts.Any(t => t.text.Contains("Display Tent"))) { log.Add("credits: already on the board"); return; }
        var into = texts.FirstOrDefault(t => t.name == "col_b" && t.text.Trim().Length > 0) ?? texts.FirstOrDefault(t => t.name == "col_a") ?? texts[0];
        into.text = into.text.TrimEnd() + (into.text.Trim().Length > 0 ? "\n\n" : "") + Credit;
        EditorUtility.SetDirty(into);
        string fit = "";
        var content = board.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(t => t.name == "content");
        var view = board.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(t => t.name == "view");
        if (content != null && view != null)
        {
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            float h = LayoutUtility.GetPreferredHeight(content), vh = view.rect.height;
            bool scrolls = board.GetComponentsInChildren<ScrollRect>(true).Any();
            fit = scrolls ? " (the board scrolls)" : h <= vh + 1f ? " (" + h.ToString("F0") + " of " + vh.ToString("F0") + ": still fits)"
                : " (WARNING " + h.ToString("F0") + " of cards in a " + vh.ToString("F0") + " view with no scroll bar: re-run R9Counsel's credits step)";
        }
        log.Add("credits: Display Tent line added to " + into.name + fit);
    }
}
