using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-02: "We should make it so that every object on the map is compatible with VRC light volumes, please."
// The lanterns and street lamps are VRC Light Volumes point lights, and the map's ambient is one big Light Volume that
// darkens under the canopy: only shaders that sample Light Volumes see either. Unity's Standard shader does not.
// Export post pass (CampsiteVRC.ExportLocalTest, after CampsiteMaterials.Apply and CampsiteLodFade.ApplyAll):
//  - every opaque or cutout material on Unity's "Standard" moves to "Campsite/Prop Fade", the Campsite Standard stand-in
//    (same property names and keywords, Light Volumes ambient + point lights, LOD cross-fade, cutout, detail x2 maps);
//  - "Campsite/Vertex AO" (the bus's lights, sign and plate) moves to "Campsite/Vertex AO PBR" (its LV-aware superset;
//    with no maps it renders as Vertex AO did);
//  - Mochie shaders with a Light Volumes toggle get it on (only on materials outside the Mochie folder);
//  - materials already on Prop Fade (CampsiteLodFade's in-place ones and its FadeTwins) get their keywords refreshed, so
//    cutout / detail / occlusion follow the maps CampsiteMaterials just set.
// Which materials: every MeshRenderer / SkinnedMeshRenderer of the open scene, the terrain's detail and tree prototypes,
// and every material a script in the scene holds (CampLights' on/off sets, CampButton's lamps: Udon swaps those in at
// runtime, so they must be LV-aware too even when no renderer shows them at export).
// Where: a .mat under Assets/ changes in place (the kits that rebuild these set Standard again on their next build, and
// this pass moves them back at export); never anything under Packages, RED_SIM or Mochie, and materials inside model files
// cannot be edited: those get an "LV twin" copy under Assets/Campsite/Generated/LvTwins (same scheme as CampsiteLodFade's
// FadeTwins), refreshed from the original on every run and swapped onto the renderers. A twinned material that a script
// references is listed in the log (the script would swap the original back in at runtime).
// Left alone and listed: transparent / fade Standard (glass), Standard (Specular setup), parallax; and the shaders that
// are not lit surfaces (particles, sky, UI, water, mirror, RED_SIM fog/rain).
// Idempotent: a second run changes nothing. Menu: Campsite/LV materials (open scene).
public static class CampsiteLvMaterials
{
    const string StandardLv = "Campsite/Prop Fade", VertexAOLv = "Campsite/Vertex AO PBR";
    const string TwinParent = "Assets/Campsite/Generated", TwinDir = TwinParent + "/LvTwins";

    // lit shaders that already read Light Volumes (CampsiteLV.cginc or CampsitePointLights.cginc)
    static readonly HashSet<string> LvAware = new HashSet<string>
    {
        "Campsite/Prop Fade", "Campsite/Mossy Prop", "Campsite/Vertex AO PBR", "Campsite/Foliage", "Campsite/Bark",
        "Campsite/Core", "Campsite/Impostor", "Campsite/Terrain AO", "Campsite/Road",
    };
    // not lit surfaces (or not ours to change): never touched, only counted
    static readonly string[] Ignored =
    {
        "Legacy Shaders/Particles/", "Particles/", "Mobile/Particles/", "Skybox/", "UI/", "Unlit/", "Sprites/", "TextMeshPro/",
        "GUI/", "Hidden/", "FX/", "VRChat/", "RED_SIM/", "Mochie/Water", "Mochie/Underwater", "Mochie/Particle", "Mochie/Screen",
        "Campsite/FogSheet",
    };

    static readonly HashSet<string> Primitive = new HashSet<string> { "int", "float", "double", "bool", "char", "UInt8", "SInt8", "UInt16", "SInt16", "unsigned int", "SInt64", "UInt64", "Vector2", "Vector3", "Vector4", "Quaternion", "Color", "string" };

    static bool Forbidden(string path) =>
        path.StartsWith("Packages/") || path.StartsWith("Assets/RED_SIM/") || path.StartsWith("Assets/Mochie/") || path.Contains("/Mochie/");

    [MenuItem("Campsite/LV materials (open scene)")]
    static void Menu() => Apply();

    public static void Apply()
    {
        var std = Shader.Find(StandardLv); var vao = Shader.Find(VertexAOLv);
        if (std == null) { Debug.LogError("[Campsite] LV materials: shader " + StandardLv + " not found, nothing changed"); return; }

        var report = new SortedDictionary<string, int>();   // what each material ended up as
        void Note(string k) { report.TryGetValue(k, out int n); report[k] = n + 1; }
        var done = new Dictionary<Material, Material>();    // material -> what renderers should show (itself or its twin)
        var twins = new Dictionary<Material, Material>();
        var inPlace = new List<string>(); var left = new SortedSet<string>();
        int renderersSwapped = 0;

        // what a material becomes; returns the material to draw with (itself, or an LV twin)
        Material Fix(Material m, bool canTwin)
        {
            if (m == null || m.shader == null) return m;
            if (done.TryGetValue(m, out var r)) return r;
            r = m;
            string sh = m.shader.name, path = AssetDatabase.GetAssetPath(m);
            bool editable = string.IsNullOrEmpty(path) || (path.StartsWith("Assets/") && path.EndsWith(".mat") && !Forbidden(path));
            if (sh == "Standard" || sh == StandardLv)
            {
                string why = sh == "Standard" ? Unsupported(m) : null;
                if (why != null) { left.Add(m.name + " (Standard " + why + ")"); Note("left on Standard: " + why); }
                else if (sh == StandardLv) { if (editable) { Keywords(m, IsCutout(m), m); EditorUtility.SetDirty(m); } Note(StandardLv + " (already)"); }
                else if (editable) { ToStandardLv(m, std); inPlace.Add(m.name); Note("Standard -> " + StandardLv + " in place"); }
                else if (canTwin && !path.StartsWith("Packages/com.vrchat")) { r = Twin(m, path, std, twins); Note("Standard -> " + StandardLv + " twin"); }
                else { left.Add(m.name + " (" + path + ")"); Note("left on Standard: not editable"); }
            }
            else if (sh == "Campsite/Vertex AO" && vao != null)
            {
                if (editable) { int rq = m.renderQueue; m.shader = vao; m.renderQueue = rq; EditorUtility.SetDirty(m); inPlace.Add(m.name); Note("Vertex AO -> " + VertexAOLv + " in place"); }
                else if (canTwin) { r = Twin(m, path, vao, twins); Note("Vertex AO -> " + VertexAOLv + " twin"); }
                else { left.Add(m.name + " (" + path + ")"); Note("left on Vertex AO: not editable"); }
            }
            else if (m.HasProperty("_LightVolumesToggle"))   // Mochie: LV toggle on
            {
                if (m.GetFloat("_LightVolumesToggle") > 0.5f) Note(sh + " (LV on)");
                else if (editable) { m.SetFloat("_LightVolumesToggle", 1); EditorUtility.SetDirty(m); Note(sh + " (LV toggled on)"); }
                else { left.Add(m.name + " (" + sh + ", LV toggle off, in " + path + ")"); Note(sh + " (LV off, not editable)"); }
            }
            else if (LvAware.Contains(sh)) Note(sh);
            else if (Ignored.Any(p => sh.StartsWith(p))) Note("ignored: " + sh);
            else { left.Add(m.name + " (" + sh + ")"); Note("NOT LV-aware, left: " + sh); }
            done[m] = r;
            return r;
        }

        // 1) renderers of the open scene
        foreach (var rd in Object.FindObjectsOfType<Renderer>(true))
        {
            if (!(rd is MeshRenderer || rd is SkinnedMeshRenderer) || !rd.gameObject.scene.IsValid()) continue;
            var sm = rd.sharedMaterials; bool swap = false;
            for (int i = 0; i < sm.Length; i++)
            {
                var to = Fix(sm[i], true);
                if (to != sm[i]) { sm[i] = to; swap = true; }
            }
            if (swap) { rd.sharedMaterials = sm; Dirty(rd); renderersSwapped++; }
        }
        // 2) terrain detail meshes and trees draw their prototype prefabs' materials (in place only: no prefab edits)
        foreach (var t in Object.FindObjectsOfType<Terrain>(true))
        {
            if (t.terrainData == null) continue;
            var protos = t.terrainData.detailPrototypes.Where(p => p.usePrototypeMesh && p.prototype != null).Select(p => p.prototype)
                         .Concat(t.terrainData.treePrototypes.Where(p => p.prefab != null).Select(p => p.prefab));
            foreach (var go in protos)
                foreach (var rd in go.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in rd.sharedMaterials) Fix(m, false);
        }
        // 3) materials scripts hold (Udon swaps these in at runtime): in place; a twinned one is reported
        var scriptHeld = new SortedSet<string>();
        foreach (var mb in Object.FindObjectsOfType<MonoBehaviour>(true))
        {
            if (mb == null || !mb.gameObject.scene.IsValid()) continue;
            var so = new SerializedObject(mb); var p = so.GetIterator();
            bool enter = true;
            while (p.Next(enter))
            {
                enter = !(p.isArray && Primitive.Contains(p.arrayElementType));   // no walking through big number / byte arrays
                if (p.propertyType != SerializedPropertyType.ObjectReference || !(p.objectReferenceValue is Material m)) continue;
                Fix(m, false);
                if (twins.ContainsKey(m)) scriptHeld.Add(mb.GetType().Name + " on " + mb.name + " holds " + m.name + " (twinned: its runtime swap shows the non-LV original)");
            }
        }

        if (twins.Count > 0 || inPlace.Count > 0) AssetDatabase.SaveAssets();
        if (renderersSwapped > 0) EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        Debug.Log($"[Campsite] LV materials: {done.Count} materials checked; {inPlace.Count} changed in place, {twins.Count} LV twins on {renderersSwapped} renderers\n  " +
                  string.Join("\n  ", report.Select(kv => kv.Key + " x" + kv.Value)) +
                  (inPlace.Count > 0 ? "\n  in place: " + string.Join(", ", inPlace) : "") +
                  (twins.Count > 0 ? "\n  twins: " + string.Join(", ", twins.Keys.Select(m => m.name)) : "") +
                  (left.Count > 0 ? "\n  still without Light Volumes: " + string.Join("; ", left) : "\n  every lit material reads Light Volumes") +
                  (scriptHeld.Count > 0 ? "\n  WARNING " + string.Join("\n  WARNING ", scriptHeld) : ""));
    }

    // why a Standard material cannot move to Prop Fade (null: it can)
    static string Unsupported(Material m)
    {
        if (m.HasProperty("_Mode") && m.GetFloat("_Mode") > 1.5f) return "transparent/fade";
        if (m.renderQueue > 2500) return "transparent queue";
        if (m.IsKeywordEnabled("_PARALLAXMAP")) return "parallax";
        return null;
    }

    static bool IsCutout(Material m) =>
        (m.HasProperty("_Mode") && Mathf.Abs(m.GetFloat("_Mode") - 1f) < 0.1f) || m.IsKeywordEnabled("_ALPHATEST_ON");

    static void ToStandardLv(Material m, Shader std)
    {
        bool cutout = IsCutout(m);
        bool emission = m.IsKeywordEnabled("_EMISSION"), detail = m.IsKeywordEnabled("_DETAIL_MULX2");
        m.shader = std;
        if (emission) m.EnableKeyword("_EMISSION"); else m.DisableKeyword("_EMISSION");
        if (detail) m.EnableKeyword("_DETAIL_MULX2");
        Keywords(m, cutout, m);
        EditorUtility.SetDirty(m);
    }

    // Prop Fade's feature keywords from the maps the material has (as Standard's inspector and CampsiteLodFade do), plus
    // cutout (queue 2450, RenderType TransparentCutout, as Standard sets them) and detail x2 when the Standard source had it
    static void Keywords(Material m, bool cutout, Material src)
    {
        void K(string k, bool on) { if (on) m.EnableKeyword(k); else m.DisableKeyword(k); }
        bool Tex(string p) => m.HasProperty(p) && m.GetTexture(p) != null;
        K("_NORMALMAP", Tex("_BumpMap"));
        K("_METALLICGLOSSMAP", Tex("_MetallicGlossMap"));
        K("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A", m.HasProperty("_SmoothnessTextureChannel") && m.GetFloat("_SmoothnessTextureChannel") > 0.5f);
        K("_PROPFADE_OCCLUSION", Tex("_OcclusionMap"));
        K("_DETAIL_MULX2", src.IsKeywordEnabled("_DETAIL_MULX2") && (Tex("_DetailAlbedoMap") || Tex("_DetailNormalMap")));
        K("_ALPHATEST_ON", cutout);
        m.SetOverrideTag("RenderType", cutout ? "TransparentCutout" : "");
        if (cutout) m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
        else if (m.renderQueue >= 2450) m.renderQueue = -1;   // an opaque material's own custom queue below that stays
        // _EMISSION: kept as the Standard material had it
    }

    // a prefab instance keeps the change only as a recorded override
    static void Dirty(Object o)
    {
        if (PrefabUtility.IsPartOfPrefabInstance(o)) PrefabUtility.RecordPrefabInstancePropertyModifications(o);
        EditorUtility.SetDirty(o);
    }

    // a copy of a material this pass must not edit, on an LV-aware shader; same path every run, refreshed from the source
    static Material Twin(Material src, string srcPath, Shader to, Dictionary<Material, Material> twins)
    {
        if (twins.TryGetValue(src, out var have)) return have;
        if (!AssetDatabase.IsValidFolder(TwinDir)) AssetDatabase.CreateFolder(TwinParent, "LvTwins");
        string Safe(string s) => new string(s.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray());
        string key = string.IsNullOrEmpty(srcPath) ? src.name : srcPath.StartsWith("Assets/") ? srcPath.Substring(7) : srcPath;
        key = System.IO.Path.ChangeExtension(key, null);
        if (!string.IsNullOrEmpty(srcPath) && !srcPath.EndsWith(".mat")) key += "__" + src.name;   // a material inside a model file
        if (key.Length > 120) key = key.Substring(key.Length - 120);
        string p = TwinDir + "/" + Safe(key) + ".mat";
        var tw = AssetDatabase.LoadAssetAtPath<Material>(p);
        bool make = tw == null;
        if (make) tw = new Material(to);
        bool cutout = IsCutout(src);
        tw.CopyPropertiesFromMaterial(src);
        tw.shader = to;
        tw.name = Safe(key);
        tw.enableInstancing = src.enableInstancing;
        tw.globalIlluminationFlags = src.globalIlluminationFlags;
        tw.doubleSidedGI = src.doubleSidedGI;
        if (src.IsKeywordEnabled("_EMISSION")) tw.EnableKeyword("_EMISSION"); else tw.DisableKeyword("_EMISSION");
        if (to.name == StandardLv) Keywords(tw, cutout, src);
        else tw.renderQueue = src.renderQueue;
        if (make) AssetDatabase.CreateAsset(tw, p); else EditorUtility.SetDirty(tw);
        twins[src] = tw;
        return tw;
    }
}
