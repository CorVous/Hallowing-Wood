// Build-size tools (12-09, faster builds and uploads). Read-only: opens TestForestVRC.unity, changes nothing.
//   Audit: every texture the world scene uses, with its import settings, its stored size, how many renderers use it and the
//          largest of them, plus the terrain data's parts. Writes Campsite/renders/buildsize/textures.tsv and terrain.txt.
//   Shots: the tour spots plus close-ups of one textured renderer per asset folder, 1920x1080, into renders/buildsize/<tag>/.
//          The close-up list is fixed in closeups.txt on the first run, so later runs frame the same renderers.
// Run (Unity closed on the project):
//   Unity -batchmode -quit -projectPath ... -executeMethod CampsiteBuildSize.Audit
//   Unity -batchmode -quit -projectPath ... -executeMethod CampsiteBuildSize.Shots -bsTag before
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

public static class CampsiteBuildSize
{
    const string Scene = "Assets/Campsite/TestForestVRC.unity";
    static string Dir => Path.GetFullPath(Path.Combine(Application.dataPath, "../../renders/buildsize"));

    static long Storage(Texture t)
    {
        var tu = typeof(Editor).Assembly.GetType("UnityEditor.TextureUtil");
        var m = tu?.GetMethod("GetStorageMemorySizeLong", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        try { return m != null ? (long)m.Invoke(null, new object[] { t }) : 0; } catch { return 0; }
    }

    class Use { public int renderers; public float maxSize; public float maxTiling = 1; public string example = ""; public HashSet<string> props = new HashSet<string>(); }

    static Dictionary<Texture, Use> Uses()
    {
        var uses = new Dictionary<Texture, Use>();
        foreach (var r in Object.FindObjectsOfType<Renderer>(true))
        {
            float sz = r.bounds.size.magnitude;
            foreach (var m in r.sharedMaterials)
            {
                if (m == null) continue;
                foreach (var p in m.GetTexturePropertyNames())
                {
                    var t = m.GetTexture(p); if (t == null) continue;
                    if (!uses.TryGetValue(t, out var u)) uses[t] = u = new Use();
                    u.renderers++; u.props.Add(p);
                    var sc = m.GetTextureScale(p); u.maxTiling = Mathf.Max(u.maxTiling, Mathf.Abs(sc.x), Mathf.Abs(sc.y));
                    if (sz > u.maxSize) { u.maxSize = sz; u.example = r.name; }
                }
            }
        }
        foreach (var terr in Object.FindObjectsOfType<Terrain>(true))
            foreach (var l in terr.terrainData.terrainLayers)
                foreach (var t in new Texture[] { l?.diffuseTexture, l?.normalMapTexture, l?.maskMapTexture })
                {
                    if (t == null) continue;
                    if (!uses.TryGetValue(t, out var u)) uses[t] = u = new Use();
                    u.renderers++; u.props.Add("terrainLayer"); u.maxSize = 9999; u.maxTiling = 99; u.example = terr.name;
                }
        return uses;
    }

    public static void Audit()
    {
        EditorSceneManager.OpenScene(Scene);
        Directory.CreateDirectory(Dir);
        var uses = Uses();
        var deps = AssetDatabase.GetDependencies(Scene, true);
        var sb = new StringBuilder("storageMB\tpath\ttype\tsrcW\tsrcH\tw\th\tmaxSize\tcompression\tcrunch\tquality\tformat\treadable\tmips\trenderers\tmaxObjSize\texample\tprops\n");
        foreach (var path in deps)
        {
            foreach (var t in AssetDatabase.LoadAllAssetsAtPath(path).OfType<Texture>())
            {
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                int sw = 0, sh = 0;
                if (imp != null) imp.GetSourceTextureWidthAndHeight(out sw, out sh);
                uses.TryGetValue(t, out var u);
                var fmt = t is Texture2D t2 ? t2.format.ToString() : t is Texture2DArray ta ? ta.format.ToString() : t.GetType().Name;
                sb.Append((Storage(t) / 1048576.0).ToString("F2")).Append('\t').Append(path + (t.name != Path.GetFileNameWithoutExtension(path) ? "#" + t.name : "")).Append('\t')
                  .Append(imp != null ? imp.textureType.ToString() : t.GetType().Name).Append('\t').Append(sw).Append('\t').Append(sh).Append('\t')
                  .Append(t.width).Append('\t').Append(t.height).Append('\t')
                  .Append(imp != null ? imp.maxTextureSize.ToString() : "").Append('\t')
                  .Append(imp != null ? imp.textureCompression.ToString() : "").Append('\t')
                  .Append(imp != null && imp.crunchedCompression ? "crunch" : "").Append('\t')
                  .Append(imp != null ? imp.compressionQuality.ToString() : "").Append('\t')
                  .Append(fmt).Append('\t').Append(t.isReadable ? "R" : "").Append('\t').Append(t.mipmapCount).Append('\t')
                  .Append(u != null ? u.renderers : 0).Append('\t').Append(u != null ? u.maxSize.ToString("F1") : "").Append('\t')
                  .Append(u != null ? u.example : "").Append('\t').Append(u != null ? string.Join(",", u.props) : "").Append('\n');
            }
        }
        File.WriteAllText(Path.Combine(Dir, "textures.tsv"), sb.ToString());

        var tb = new StringBuilder();
        foreach (var terr in Object.FindObjectsOfType<Terrain>(true))
        {
            var d = terr.terrainData;
            tb.AppendLine(terr.name + " " + AssetDatabase.GetAssetPath(d) + " size " + d.size);
            tb.AppendLine("  heightmap " + d.heightmapResolution + "  alphamap " + d.alphamapWidth + "x" + d.alphamapHeight + " x " + d.alphamapLayers + " layers (" + d.alphamapTextureCount + " textures)");
            tb.AppendLine("  basemap " + d.baseMapResolution + "  detail " + d.detailWidth + "x" + d.detailHeight + " res/patch " + d.detailResolutionPerPatch + "  detail prototypes " + d.detailPrototypes.Length + "  trees " + d.treeInstanceCount + " (" + d.treePrototypes.Length + " kinds)  holes " + d.holesResolution + " enabled " + d.enableHolesTextureCompression);
            for (int i = 0; i < d.alphamapTextureCount; i++) { var a = d.GetAlphamapTexture(i); tb.AppendLine("  alphamap tex " + i + " " + a.format + " " + a.width + " " + (Storage(a) / 1048576.0).ToString("F2") + " MB"); }
            tb.AppendLine("  terrain enabled " + terr.enabled + " drawHeightmap " + terr.drawHeightmap + " drawTrees " + terr.drawTreesAndFoliage + " collider " + (terr.GetComponent<TerrainCollider>() != null));
        }
        File.WriteAllText(Path.Combine(Dir, "terrain.txt"), tb.ToString());
        Debug.Log("[CampsiteBuildSize] audit written to " + Dir);
    }

    public static void AuditAndShots() { Audit(); Shots(); }

    public static void Shots()
    {
        var args = Environment.GetCommandLineArgs();
        int ai = Array.IndexOf(args, "-bsTag"); string tag = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "shot";
        float oldBias = QualitySettings.lodBias; QualitySettings.lodBias = 2; QualitySettings.maximumLODLevel = 0;
        int oldLimit = QualitySettings.globalTextureMipmapLimit; QualitySettings.globalTextureMipmapLimit = 0;
        EditorSceneManager.OpenScene(Scene);
        var shots = CampsiteBuild.TourShots().Select(s => (s.name, s.pos, s.target)).ToList();
        var desc = Object.FindObjectOfType<VRC.SDKBase.VRC_SceneDescriptor>();
        if (desc != null && desc.spawns != null && desc.spawns.Length > 0 && desc.spawns[0] != null)
        {
            var sp = desc.spawns[0];
            shots.Insert(0, ("bus_seat", sp.position + Vector3.up * 1.2f, sp.position + Vector3.up * 1.2f + sp.forward * 10f));
        }
        Physics.SyncTransforms();
        // ground close-ups: standing height, looking 2.5 m ahead and down, at each tour spot
        foreach (var s in CampsiteBuild.TourShots().ToList())
        {
            var fwd = s.target - s.pos; fwd.y = 0; if (fwd.sqrMagnitude < 0.01f) continue; fwd.Normalize();
            if (!Physics.Raycast(s.pos + Vector3.up * 50, Vector3.down, out var hit, 200)) continue;
            var eye = hit.point + Vector3.up * 1.6f;
            var look = eye + fwd * 2.5f; look.y = hit.point.y;
            shots.Add(("ground_" + s.name, eye, look));
        }

        // close-ups: one renderer per texture folder, fixed on the first run by hierarchy path
        Directory.CreateDirectory(Dir);
        string listPath = Path.Combine(Dir, "closeups.txt");
        var all = Object.FindObjectsOfType<Renderer>(false).Where(r => r.enabled && r.gameObject.activeInHierarchy && !(r is ParticleSystemRenderer)).ToList();
        string HPath(Transform t) => t.parent == null ? t.name : HPath(t.parent) + "/" + t.name;
        var picks = new List<Renderer>();
        if (File.Exists(listPath))
        {
            var byPath = new Dictionary<string, Renderer>();
            foreach (var r in all.OrderBy(r => r.name)) { var hp = HPath(r.transform); if (!byPath.ContainsKey(hp)) byPath[hp] = r; }   // the same first match the list was made from
            foreach (var line in File.ReadAllLines(listPath)) { var p = line.Split('\t'); if (p.Length > 1 && byPath.TryGetValue(p[1], out var r)) picks.Add(r); }
        }
        else
        {
            var seen = new HashSet<string>(); var sb = new StringBuilder();
            foreach (var r in all.OrderBy(r => r.name))
            {
                var m = r.sharedMaterial; var t = m != null ? m.mainTexture : null; if (t == null) continue;
                var tp = AssetDatabase.GetAssetPath(t); var parts = tp.Split('/'); if (parts.Length < 4) continue;
                string folder = parts[1] + "/" + parts[2] + "/" + (parts.Length > 4 ? parts[3] : "");
                if (!seen.Add(folder)) continue;
                float s = r.bounds.size.magnitude; if (s < 0.08f || s > 40f) { seen.Remove(folder); continue; }
                picks.Add(r); sb.Append(folder).Append('\t').Append(HPath(r.transform)).Append('\n');
            }
            File.WriteAllText(listPath, sb.ToString());
        }
        for (int i = 0; i < picks.Count; i++)
        {
            var b = picks[i].bounds; float d = Mathf.Max(0.5f, b.extents.magnitude * 1.6f);
            var dir = new Vector3(0.6f, 0.45f, -0.65f).normalized;
            string nm = "close_" + i.ToString("D2") + "_" + new string(picks[i].name.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
            shots.Add((nm, b.center + dir * d, b.center));
        }

        foreach (var c in Object.FindObjectsOfType<Camera>(true)) c.enabled = false;
        string outDir = Path.Combine(Dir, tag); Directory.CreateDirectory(outDir);
        var go = new GameObject("BuildSizeCam"); var cam = go.AddComponent<Camera>();
        cam.farClipPlane = 1500; cam.fieldOfView = 60; cam.allowMSAA = true;
        var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt;
        foreach (var s in shots)
        {
            float dist = (s.target - s.pos).magnitude; cam.nearClipPlane = Mathf.Clamp(dist * 0.05f, 0.02f, 0.1f);
            cam.transform.position = s.pos; cam.transform.LookAt(s.target);
            for (int k = 0; k < 3; k++) cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0); tex.Apply();
            File.WriteAllBytes(Path.Combine(outDir, s.name + ".png"), tex.EncodeToPNG());
            RenderTexture.active = null; Object.DestroyImmediate(tex);
        }
        Object.DestroyImmediate(go);
        QualitySettings.lodBias = oldBias; QualitySettings.globalTextureMipmapLimit = oldLimit;
        Debug.Log("[CampsiteBuildSize] " + shots.Count + " shots in " + outDir);
    }

    // a local world build of the scene (same path as the upload's bundle build), timed: renders/buildsize/build_<tag>.txt
    //   Unity -batchmode -quit -projectPath ... -executeMethod CampsiteBuildSize.Build -bsTag after
    public static void Build()
    {
        var args = Environment.GetCommandLineArgs();
        int ai = Array.IndexOf(args, "-bsTag"); string tag = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "build";
        EditorSceneManager.OpenScene(Scene);
        var t0 = DateTime.Now;
        string r = CampsiteVRC.BuildOpenScene();
        var secs = (DateTime.Now - t0).TotalSeconds;
        string path = UnityEngine.Networking.UnityWebRequest.UnEscapeURL(EditorPrefs.GetString("lastVRCPath"));
        long size = File.Exists(path) ? new FileInfo(path).Length : -1;
        Directory.CreateDirectory(Dir);
        File.WriteAllText(Path.Combine(Dir, "build_" + tag + ".txt"), r + " | seconds " + secs.ToString("F0") + " | bytes " + size + Environment.NewLine);
        Debug.Log("[CampsiteBuildSize] build " + tag + ": " + r + " in " + secs.ToString("F0") + " s, " + size + " bytes");
    }

    // The texture trim (12-09). For every texture the world scene uses, from Assets/ only (not packages or RED_SIM):
    //  - crunch: Default (colour, masks) at quality 70, normal maps at 85: crunched DXT is stored already compressed, about a
    //    quarter of BC7/DXT, which the bundle's LZMA barely shrinks. Kept uncrunched: terrain layers (the ground everywhere
    //    underfoot), readable textures (scripts read them), text (road signs, cassette labels), the sky, Generated/ masks.
    //  - size: a texture whose every renderer is small and untiled gets at most 1024 (object under 2 m across) or 512
    //    (under 0.6 m): 2k on a 30 cm bowl is ~7000 texels a metre, far past what a headset can show at arm's length.
    // Every change is logged to renders/buildsize/changes.tsv. -bsDry lists without changing.
    public static void Apply()
    {
        bool dry = Environment.GetCommandLineArgs().Contains("-bsDry");
        EditorSceneManager.OpenScene(Scene);
        Directory.CreateDirectory(Dir);
        var uses = Uses();
        var sb = new StringBuilder("path\tchange\tmaxObj\ttiling\n");
        var paths = new List<string>();
        string[] keepPlain = { "Assets/Campsite/Ground/", "Assets/Campsite/Sky/", "Assets/Campsite/Generated/", "Assets/Cassettes/Labels/", "Assets/Road/Textures/road_signs", "Assets/RED_SIM/" };
        var terrainTex = new HashSet<Texture>(uses.Where(kv => kv.Value.props.Contains("terrainLayer")).Select(kv => kv.Key));
        try
        {
            if (!dry) AssetDatabase.StartAssetEditing();
            foreach (var path in AssetDatabase.GetDependencies(Scene, true))
            {
                if (!path.StartsWith("Assets/")) continue;
                var imp = AssetImporter.GetAtPath(path) as TextureImporter; if (imp == null) continue;
                if (imp.textureType != TextureImporterType.Default && imp.textureType != TextureImporterType.NormalMap) continue;
                if (imp.isReadable || imp.textureShape != TextureImporterShape.Texture2D) continue;
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path); if (tex == null) continue;
                uses.TryGetValue(tex, out var u);
                bool plain = keepPlain.Any(k => path.StartsWith(k)) || terrainTex.Contains(tex);
                var changes = new List<string>();
                int max = imp.maxTextureSize;
                if (u != null && u.maxTiling <= 1.01f && u.maxSize > 0 && !plain)
                {
                    int cap = u.maxSize < 0.6f ? 512 : u.maxSize < 2f ? 1024 : max;
                    if (cap < max) { changes.Add("max " + max + "->" + cap); max = cap; }
                }
                bool normal = imp.textureType == TextureImporterType.NormalMap;
                int q = normal ? 85 : 70;
                bool crunch = !plain && !(imp.crunchedCompression && imp.compressionQuality == q && imp.textureCompression == TextureImporterCompression.Compressed);
                if (crunch) changes.Add("crunch " + imp.textureCompression + (imp.crunchedCompression ? "+crunch" + imp.compressionQuality : "") + "->crunch" + q);
                var ps = imp.GetPlatformTextureSettings("Standalone");
                if (ps.overridden) changes.Add("standalone override off (was " + ps.format + " " + ps.maxTextureSize + ")");
                if (changes.Count == 0) continue;
                sb.Append(path).Append('\t').Append(string.Join("; ", changes)).Append('\t').Append(u != null ? u.maxSize.ToString("F2") : "").Append('\t').Append(u != null ? u.maxTiling.ToString("F1") : "").Append('\n');
                if (dry) continue;
                imp.maxTextureSize = max;
                if (crunch) { imp.textureCompression = TextureImporterCompression.Compressed; imp.crunchedCompression = true; imp.compressionQuality = q; }
                if (ps.overridden) { ps.overridden = false; imp.SetPlatformTextureSettings(ps); }
                imp.SaveAndReimport(); paths.Add(path);
            }
        }
        finally { if (!dry) { AssetDatabase.StopAssetEditing(); AssetDatabase.Refresh(); } }
        File.WriteAllText(Path.Combine(Dir, dry ? "changes_dry.tsv" : "changes.tsv"), sb.ToString());
        Debug.Log("[CampsiteBuildSize] apply " + (dry ? "(dry) " : "") + paths.Count + " textures changed");
    }

    // The water maps' sun moments (Mochie bake, RGBA64): 1024 to 512, by keeping the existing mips 1..n. The moments are stored
    // linear (the baker's note: mipmaps average the depths correctly), so mip 1 is exactly the 512 bake's average of the 1024.
    public static void HalveWaterMoments()
    {
        foreach (var path in new[] { "Assets/Campsite/TestForestVRC/River Water Map.asset", "Assets/Campsite/TestForestVRC/Lake Water Map.asset" })
        {
            var m = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Texture2D>().FirstOrDefault(t => t.name.EndsWith(" Moments"));
            if (m == null || m.width <= 512) { Debug.Log("[CampsiteBuildSize] moments skip " + path); continue; }
            int w = m.width / 2, h = m.height / 2, mips = m.mipmapCount - 1;
            var data = new List<byte[]>();
            for (int i = 1; i < m.mipmapCount; i++) data.Add(m.GetPixelData<byte>(i).ToArray());
            int ow = m.width, oh = m.height;
            m.Reinitialize(w, h, m.format, true);
            for (int i = 0; i < data.Count && i < m.mipmapCount; i++) m.SetPixelData(data[i], i);
            m.Apply(false, false);
            EditorUtility.SetDirty(m);
            Debug.Log("[CampsiteBuildSize] moments " + path + " " + ow + "x" + oh + " -> " + w + "x" + h + " mips " + m.mipmapCount);
        }
        AssetDatabase.SaveAssets();
    }
}
