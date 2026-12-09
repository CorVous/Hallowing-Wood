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

    static long seen, kept;

    public void OnProcessShader(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
    {
        int before = data.Count;
        seen += before;
        var pass = snippet.passType;
        if (pass == PassType.Deferred || pass == PassType.Meta)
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
