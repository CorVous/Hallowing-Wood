// 12-08 (Cor: an hour of build time is too long): strip shader variants Campsite can never draw. A build compiled
// ~15.7k variants; most of them were combinations this world never uses:
//  - deferred passes: every Campsite camera renders forward (Player Settings: Forward, and
//    VRChat world cameras follow it), so these passes never run;
//  - the Meta pass: used only when Unity bakes lightmaps or realtime GI in the editor, never in a player;
//  - lightmap and shadowmask keywords: the scene has no baked lightmaps (no Lighting Data asset, realtime GI off; its
//    light comes from VRC Light Volumes), so LIGHTMAP_ON / DIRLIGHTMAP_COMBINED / DYNAMICLIGHTMAP_ON /
//    LIGHTMAP_SHADOW_MIXING / SHADOWS_SHADOWMASK are never set;
//  - post-processing Uber: Campsite's profiles use Bloom (fast mode off), Color Grading, Vignette and AO only, so lens
//    distortion, chromatic aberration, grain and low-quality bloom are never on.
//  - (12-09) realtime shadow receiving outside the ShadowCaster pass: the sun casts no shadows (scene setting, and
//    CampGraphics only restores the scene's own setting, None) and the campfire point lights are unshadowed, so
//    SHADOWS_SCREEN / SHADOWS_DEPTH / SHADOWS_CUBE / SHADOWS_SOFT never turn on for the world's own lights. A shadowed
//    light an avatar brings in still lights the props: Unity draws the closest kept variant, the same one without its
//    shadow. ShadowCaster passes keep theirs (the camera depth texture renders through them).
//  - (12-09) terrain shaders nothing draws: Terrain AO's Fallback "Nature/Terrain/Diffuse" (with its Diffuse-AddPass and
//    Diffuse-Base) only runs on GPUs that can't run Terrain AO itself, and Standard-AddPass only draws a terrain with
//    more than 4 layers (ForestTerrain has 4). If a 5th terrain layer is ever added, take Standard-AddPass out of NeverDrawn.
// 12-09 audit: 30,951 kept variants (vertex + fragment) -> about 14,000 with the two additions.
// Logs "[CampsiteShaderStrip] kept N of M" at the end of each build's shader compile (per shader in -verbose builds).
// If a new effect or baked lighting is ever added, update the lists below.
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

public class CampsiteShaderStrip : IPreprocessShaders, IPostprocessBuildWithReport
{
    public int callbackOrder => 10;   // after the SDK and Light Volumes strippers

    static readonly ShaderKeyword[] NoLightmaps =
    {
        new ShaderKeyword("LIGHTMAP_ON"), new ShaderKeyword("DIRLIGHTMAP_COMBINED"), new ShaderKeyword("DYNAMICLIGHTMAP_ON"),
        new ShaderKeyword("LIGHTMAP_SHADOW_MIXING"), new ShaderKeyword("SHADOWS_SHADOWMASK"),
    };
    static readonly string[] UnusedPost = { "DISTORT", "CHROMATIC_ABERRATION", "CHROMATIC_ABERRATION_LOW", "GRAIN", "BLOOM_LOW" };

    static readonly ShaderKeyword[] ShadowRecv =
    {
        new ShaderKeyword("SHADOWS_SCREEN"), new ShaderKeyword("SHADOWS_DEPTH"), new ShaderKeyword("SHADOWS_CUBE"), new ShaderKeyword("SHADOWS_SOFT"),
    };
    static readonly HashSet<string> NeverDrawn = new HashSet<string>
    {
        "Nature/Terrain/Diffuse", "Hidden/TerrainEngine/Splatmap/Diffuse-AddPass", "Hidden/TerrainEngine/Splatmap/Diffuse-Base",
        "Hidden/TerrainEngine/Splatmap/Standard-AddPass",
    };

    static long seen, kept;

    public void OnProcessShader(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
    {
        int before = data.Count;
        seen += before;
        var pass = snippet.passType;
        if (pass == PassType.Deferred || pass == PassType.Meta || NeverDrawn.Contains(shader.name))
        {
            data.Clear();
            return;
        }
        bool uber = shader.name == "Hidden/PostProcessing/Uber";
        ShaderKeyword[] post = null;
        if (uber) { post = new ShaderKeyword[UnusedPost.Length]; for (int i = 0; i < post.Length; i++) post[i] = new ShaderKeyword(UnusedPost[i]); }
        for (int i = data.Count - 1; i >= 0; i--)
        {
            var set = data[i].shaderKeywordSet;
            bool drop = false;
            foreach (var k in NoLightmaps) if (set.IsEnabled(k)) { drop = true; break; }
            if (!drop && pass != PassType.ShadowCaster) foreach (var k in ShadowRecv) if (set.IsEnabled(k)) { drop = true; break; }
            if (!drop && uber) foreach (var k in post) if (set.IsEnabled(k)) { drop = true; break; }
            if (drop) data.RemoveAt(i);
        }
        kept += data.Count;
        // audit: with the file Library/strip_log present, every kept variant is written to Library/strip_variants.txt
        if (File.Exists("Library/strip_log"))
        {
            var sb = new System.Text.StringBuilder();
            foreach (var d in data)
            {
                sb.Append(shader.name).Append('|').Append(snippet.passName).Append('|').Append(snippet.shaderType).Append('|');
                foreach (var k in d.shaderKeywordSet.GetShaderKeywords()) sb.Append(k.name).Append(' ');
                sb.Append('\n');
            }
            File.AppendAllText("Library/strip_variants.txt", sb.ToString());
        }
    }

    public void OnPostprocessBuild(BuildReport report) { Report(); }

    public static void Report()
    {
        if (seen > 0) Debug.Log("[CampsiteShaderStrip] kept " + kept + " of " + seen + " variants");
        seen = kept = 0;
    }
}
