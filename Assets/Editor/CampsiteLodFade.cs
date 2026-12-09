using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-02 walkthrough #26: "there is a bit of popping instead of fading in". The carpet patches and the tall plant
// clumps had LODFadeMode.None (hard switches and a hard cull), the boulders the default None too, and the forest floor's
// Standard-shader scans (dry branches, picnic table...) could not fade at all: Unity's Standard shader ships without
// its LOD_FADE_CROSSFADE variant. The Campsite shaders (Foliage, Bark, Core, Impostor, Mossy Prop) already compile
// with dithercrossfade.
// Cor 12-02 VR note #11: "I would like all of the LODs to be fade-in". ApplyAll() now covers every LOD group in the open
// scene (kits too: the 640 litter pieces' one-level cull groups fade out instead of vanishing):
//  - every LODGroup gets CrossFade with animateCrossFading (a ~0.5 s dithered blend when a group switches level or
//    culls: only during that half second does the group draw both levels, with the crossfade shader variant);
//  - every opaque Standard material those groups draw with moves to "Campsite/Prop Fade" (Standard lighting, the
//    crossfade variant, and the Standard maps the props use: normal, metallic/smoothness, occlusion, emission).
//    Materials generated under Assets/Campsite/Generated or Assets/Boulders/Generated change in place (CampsiteBuild
//    rebuilds those anyway). Any other material (kit folders other threads own, materials inside model files) is
//    left alone: a "fade twin" copy under Assets/Campsite/Generated/FadeTwins takes its place on those renderers,
//    refreshed from the original on every run.
//  - cutout / transparent Standard materials, detail-map or parallax ones, and other shaders without a crossfade
//    variant keep popping; the log lists them.
// Terrain detail meshes (the low cover inside 32 m) are not LODGroups: Unity draws or skips them per patch, no fade.
// Idempotent: a second run finds nothing left to change. Safe on the final VRC scene (call it after every kit is placed).
// Next CampsiteBuild.Build sets the generated prop materials back to Standard: Build calls Apply() again at its end.
public static class CampsiteLodFade
{
    static readonly string[] InPlace = { "Assets/Campsite/Generated/", "Assets/Boulders/Generated/" };
    const string TwinParent = "Assets/Campsite/Generated", TwinDir = TwinParent + "/FadeTwins";
    const string FadeShader = "Campsite/Prop Fade";

    // CampsiteBuild.BuildScene calls this; same as ApplyAll
    [MenuItem("Campsite/LOD cross-fade (open scene)")]
    public static void Apply() { ApplyAll(); }

    public static void ApplyAll()
    {
        var fade = Shader.Find(FadeShader);
        if (fade == null) Debug.LogWarning("[Campsite] LOD fade: shader " + FadeShader + " not found, Standard props keep popping");
        int groups = 0, changed = 0, renderersSwapped = 0;
        var inPlace = new HashSet<Material>(); var twins = new Dictionary<Material, Material>(); var refreshed = new HashSet<Material>();
        var popping = new SortedDictionary<string, int>();
        void Pop(string why) { popping.TryGetValue(why, out int n); popping[why] = n + 1; }
        var seen = new HashSet<Renderer>();
        foreach (var lg in Object.FindObjectsOfType<LODGroup>(true))
        {
            if (!lg.gameObject.scene.IsValid()) continue;
            groups++;
            if (lg.fadeMode != LODFadeMode.CrossFade || !lg.animateCrossFading)
            {
                lg.fadeMode = LODFadeMode.CrossFade; lg.animateCrossFading = true; changed++;
                Dirty(lg);
            }
            foreach (var lod in lg.GetLODs())
                foreach (var r in lod.renderers)
                {
                    if (r == null || !seen.Add(r)) continue;
                    var sm = r.sharedMaterials; bool swap = false;
                    for (int i = 0; i < sm.Length; i++)
                    {
                        var m = sm[i]; if (m == null || m.shader == null) continue;
                        if (fade != null && m.shader == fade) { if (refreshed.Add(m)) { Keywords(m); EditorUtility.SetDirty(m); } continue; }
                        if (m.shader.name != "Standard")
                        {
                            if (!CanFade(m.shader)) Pop(m.shader.name + " (no crossfade variant): " + m.name);
                            continue;
                        }
                        if ((m.HasProperty("_Mode") && m.GetFloat("_Mode") > 0.5f) || m.renderQueue > 2450) { Pop("Standard cutout/transparent: " + m.name); continue; }
                        if (m.IsKeywordEnabled("_DETAIL_MULX2") || m.IsKeywordEnabled("_PARALLAXMAP")) { Pop("Standard detail/parallax: " + m.name); continue; }
                        if (fade == null) continue;
                        string path = AssetDatabase.GetAssetPath(m);
                        bool own = string.IsNullOrEmpty(path) || (path.EndsWith(".mat") && InPlace.Any(f => path.StartsWith(f)));
                        if (own)
                        {
                            m.shader = fade; m.enableInstancing = true; Keywords(m);
                            EditorUtility.SetDirty(m); inPlace.Add(m); refreshed.Add(m);
                        }
                        else
                        {
                            if (!twins.TryGetValue(m, out var tw)) twins[m] = tw = Twin(m, path, fade);
                            sm[i] = tw; swap = true;
                        }
                    }
                    if (swap) { r.sharedMaterials = sm; Dirty(r); renderersSwapped++; }
                }
        }
        if (twins.Count > 0 || inPlace.Count > 0) AssetDatabase.SaveAssets();
        var scene = EditorSceneManager.GetActiveScene();
        if (changed > 0 || renderersSwapped > 0 || inPlace.Count > 0) EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log($"[Campsite] LOD fade: {groups} LOD groups ({changed} switched to animated cross-fade); {inPlace.Count} Standard materials moved to {FadeShader} in place" +
                  (inPlace.Count > 0 ? ": " + string.Join(", ", inPlace.Select(m => m.name)) : "") +
                  $"; {twins.Count} fade twins on {renderersSwapped} renderers" + (twins.Count > 0 ? ": " + string.Join(", ", twins.Keys.Select(m => m.name)) : "") +
                  (popping.Count > 0 ? "\n  still popping (renderers): " + string.Join("; ", popping.Select(p => p.Key + " x" + p.Value)) : "\n  nothing left that pops"));
    }

    // a prefab instance keeps the change only as a recorded override
    static void Dirty(Object o)
    {
        if (PrefabUtility.IsPartOfPrefabInstance(o)) PrefabUtility.RecordPrefabInstancePropertyModifications(o);
        EditorUtility.SetDirty(o);
    }

    static bool CanFade(Shader s)
    {
        foreach (var k in s.keywordSpace.keywordNames) if (k == "LOD_FADE_CROSSFADE") return true;
        return false;
    }

    // Prop Fade's feature keywords follow the maps the material has (Standard's own inspector does the same)
    static void Keywords(Material m)
    {
        void K(string k, bool on) { if (on) m.EnableKeyword(k); else m.DisableKeyword(k); }
        bool Tex(string p) => m.HasProperty(p) && m.GetTexture(p) != null;
        K("_NORMALMAP", Tex("_BumpMap"));
        K("_METALLICGLOSSMAP", Tex("_MetallicGlossMap"));
        K("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A", m.HasProperty("_SmoothnessTextureChannel") && m.GetFloat("_SmoothnessTextureChannel") > 0.5f);
        K("_PROPFADE_OCCLUSION", Tex("_OcclusionMap"));
        // _EMISSION: kept as the Standard material had it
    }

    // a copy of a material this pass must not edit, on Prop Fade; same path every run, refreshed from the source
    static Material Twin(Material src, string srcPath, Shader fade)
    {
        if (!AssetDatabase.IsValidFolder(TwinDir)) AssetDatabase.CreateFolder(TwinParent, "FadeTwins");
        string Safe(string s) => new string(s.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray());
        string key = srcPath.StartsWith("Assets/") ? srcPath.Substring(7) : srcPath;
        key = System.IO.Path.ChangeExtension(key, null);
        if (!srcPath.EndsWith(".mat")) key += "__" + src.name;   // a material inside a model file
        if (key.Length > 120) key = key.Substring(key.Length - 120);
        string p = TwinDir + "/" + Safe(key) + ".mat";
        var tw = AssetDatabase.LoadAssetAtPath<Material>(p);
        bool make = tw == null;
        if (make) tw = new Material(fade);
        tw.CopyPropertiesFromMaterial(src);
        tw.shader = fade;
        tw.name = Safe(key);
        tw.enableInstancing = true;
        tw.globalIlluminationFlags = src.globalIlluminationFlags;
        tw.doubleSidedGI = src.doubleSidedGI;
        tw.renderQueue = -1;
        Keywords(tw);
        if (src.IsKeywordEnabled("_EMISSION")) tw.EnableKeyword("_EMISSION"); else tw.DisableKeyword("_EMISSION");
        if (make) AssetDatabase.CreateAsset(tw, p); else EditorUtility.SetDirty(tw);
        return tw;
    }
}
