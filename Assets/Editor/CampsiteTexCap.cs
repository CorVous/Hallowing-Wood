using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

// Cor 12-02: "yes to 1k texture" (keep an eye on VRAM and download size).
// Small props, ground cover, food/kitchen scans, lanterns and the fire kit import at most 1024 px.
// Opaque colour maps also switch to DXT + crunch (smaller download, half the VRAM of BC7); normal maps and
// alpha-tested foliage stay CompressedHQ (BC5/BC7) so normals and cutout edges keep their quality.
// Runs after CampsiteImport / CampfireImport (which set 2048 / CompressedHQ), so a reimport keeps the cap.
// Not touched: terrain layers (Campsite/Ground), trees, road, bridge, buildings (own caps), boulders, litter,
// sleeping bags (own code), Mochie, and the green-light pier (walked on, seen up close).
public class CampsiteTexCap : AssetPostprocessor
{
    public const int Max = 1024;
    static readonly string[] Roots =
    {
        "Assets/Campsite/Props/", "Assets/Campsite/Scans/", "Assets/Campsite/Kiri/",
        "Assets/Cooking/Models/", "Assets/Lights/Textures/", "Assets/CampfireTent/Textures/",
    };
    static readonly string[] Skip = { "/modular_wooden_pier/" };

    public static bool Applies(string path) => Roots.Any(path.StartsWith) && !Skip.Any(path.Contains);

    public override int GetPostprocessOrder() => 1000;

    void OnPreprocessTexture()
    {
        if (!Applies(assetPath)) return;
        var t = (TextureImporter)assetImporter;
        bool normal = t.textureType == TextureImporterType.NormalMap || NormalMapImport.LooksNormal(assetPath);
        bool alpha = t.alphaSource != TextureImporterAlphaSource.None && t.DoesSourceTextureHaveAlpha();
        var ps = t.GetDefaultPlatformTextureSettings();
        ps.maxTextureSize = Mathf.Min(ps.maxTextureSize, Max);
        if (normal || alpha) { ps.textureCompression = TextureImporterCompression.CompressedHQ; ps.crunchedCompression = false; }
        else { ps.textureCompression = TextureImporterCompression.Compressed; ps.crunchedCompression = true; ps.compressionQuality = 60; }
        t.SetPlatformTextureSettings(ps);
        t.maxTextureSize = ps.maxTextureSize;
        t.textureCompression = ps.textureCompression;
        t.crunchedCompression = ps.crunchedCompression;
        t.compressionQuality = ps.compressionQuality;
        foreach (var plat in new[] { "Standalone", "Android", "iPhone" })
        {
            var o = t.GetPlatformTextureSettings(plat);
            if (o.overridden) { o.overridden = false; t.SetPlatformTextureSettings(o); }
        }
    }

    // ---- apply + measure (menu, or call Run() over MCP) ----

    static long Storage(Texture t)
    {
        var tu = typeof(Editor).Assembly.GetType("UnityEditor.TextureUtil");
        var m = tu?.GetMethod("GetStorageMemorySizeLong", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        return m != null ? (long)m.Invoke(null, new object[] { t }) : 0;
    }

    // Textures the open scene uses: total and the capped set (count, runtime bytes, storage bytes).
    public static string Measure()
    {
        var roots = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
        var deps = EditorUtility.CollectDependencies(roots.Cast<Object>().ToArray()).OfType<Texture2D>().Distinct().ToList();
        long aR = 0, aS = 0, cR = 0, cS = 0; int cN = 0;
        foreach (var t in deps)
        {
            long r = UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(t), s = Storage(t);
            aR += r; aS += s;
            if (Applies(AssetDatabase.GetAssetPath(t))) { cN++; cR += r; cS += s; }
        }
        return $"scene textures {deps.Count}: runtime {aR / 1048576f:F0} MB, storage {aS / 1048576f:F0} MB | capped set {cN}: runtime {cR / 1048576f:F0} MB, storage {cS / 1048576f:F0} MB";
    }

    [MenuItem("Campsite/Textures/Cap small props to 1K")]
    public static string Run()
    {
        string before = Measure();
        var paths = AssetDatabase.FindAssets("t:Texture2D").Select(AssetDatabase.GUIDToAssetPath).Where(Applies).ToList();
        AssetDatabase.StartAssetEditing();
        try { foreach (var p in paths) AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate); }
        finally { AssetDatabase.StopAssetEditing(); }
        AssetDatabase.SaveAssets();
        string after = Measure();
        string msg = $"[TexCap] reimported {paths.Count}\n before: {before}\n after:  {after}";
        Debug.Log(msg);
        return msg;
    }

    // Per capped scene texture: path, source size, imported size/format, runtime bytes (for before/after estimates).
    public static void Detail()
    {
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        var roots = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
        var deps = EditorUtility.CollectDependencies(roots.Cast<Object>().ToArray()).OfType<Texture2D>().Distinct();
        var sb = new System.Text.StringBuilder();
        foreach (var t in deps)
        {
            string p = AssetDatabase.GetAssetPath(t); if (!Applies(p)) continue;
            var ti = AssetImporter.GetAtPath(p) as TextureImporter; int w = 0, h = 0;
            if (ti != null) ti.GetSourceTextureWidthAndHeight(out w, out h);
            sb.AppendLine($"{p}	{w}	{h}	{t.width}	{t.height}	{t.format}	{UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(t)}	{Storage(t)}");
        }
        File.WriteAllText("../tools/texcap/detail.tsv", sb.ToString());
    }

    // Batch: Unity -batchmode -projectPath ... -executeMethod CampsiteTexCap.Batch -quit (only when no editor has the
    // project open). Opens the upload scene to measure; never saves it.
    public static void Batch()
    {
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        File.WriteAllText("../tools/texcap/result.txt", Run());
    }
}
