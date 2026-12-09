using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Cassette tapes (Cor 12-03, the "cassette / lore tapes" stretch goal): 22 songs, one per public-domain recording
// (Library of Congress National Jukebox / Internet Archive, Assets/Cassettes/Tools~/tapes.csv), each a synced pickup that
// plays its song from the tape when Used (CassetteTape; one tape per player at a time, CassetteHub). Edited in place on
// the open scene (Assets/Campsite/TestForestVRC.unity); idempotent; does not save.
//  - the supply shack's catalog: one VRCObjectPool per song (PerTape copy) under BuildingsKit/Woodshed/Supply/Tapes,
//    appended to the shack's ShackSpawner (so "Put everything back" covers them too), with their own board on the back
//    wall right of the shack's board (two columns: label picture, title, performer and year, Take) and a plank shelf
//    under it where each tape comes out, standing in a row side A out;
//  - one tape in every CassetteSlot (LoreKit/DigSites/<site>/MetalBox/Contents/CassetteSlot, the dig boxes under the
//    hanging buckets; Contents turn on when the box is opened), a child "Cassette" of the slot, one song per box,
//    "Ain't We Got Fun" first; held still in the box by DigLoot (as the fairy ring's key) until first
//    dropped, HeldGhost, on the ground watchdog's list (as R7Dig's Notes);
//  - a credits paragraph on the credits board by the bus (its text edited in place) and Caveat in its font line.
// The cassette is the tape from Poly Haven's "Cassette Player" (CC0, Model/, Tools~/prep_cassette.md) with our song's label
// strip (Labels/tape_strip_NN.png, Tools~/make_labels.py) over its writing box on side A and a blank one on side B.
public static class R8Cassettes
{
    const string Dir = "Assets/Cassettes/", Gen = Dir + "Generated/";
    const string FadeShader = "Campsite/Prop Fade";
    const int PickupLayer = 13, PerTape = 1;
    const float Proximity = 4f;
    const float BoardW = 1.04f, BoardH = 1.0f, BoardCY = 1.43f, ShelfTop = 0.84f, ShelfLen = 1.04f, ShelfDepth = 0.14f;
    // tape: 10.2 x 6.4 x 1.2 cm (x along, y thickness, z up the face)
    const float TX = 0.05025f, TY = 0.00355f, TZ = 0.03236f;   // the Poly Haven tape: 100.5 x 7.1 x 64.7 mm
    // its printed writing box on each face (model space: x across, z up the face): our label strip goes over it
    const float StripW = 0.0796f, StripH = 0.0114f, StripZ = 0.0192f;
    static readonly Quaternion TapeModelRot = Quaternion.identity;   // the FBX in our tape space (x across, y out of side A, z up)
    static readonly List<string> log = new List<string>();

    public class Tape { public string n, slug, title, performer, shortPerformer, year; public Color band; }
    public static readonly Tape[] Tapes = {
        T("01", "forever_blowing_bubbles_selvin", "I’m Forever Blowing Bubbles", "Selvin’s Novelty Orchestra", "Selvin’s Novelty Orch.", "1919", 0xc4553b),
        T("02", "forever_blowing_bubbles_burr_campbell", "I’m Forever Blowing Bubbles", "Henry Burr & Albert Campbell", "Burr & Campbell", "1919", 0x3b6fc4),
        T("03", "silver_threads", "Silver Threads Among the Gold", "Elsie Baker", "Elsie Baker", "1912", 0x8a8f98),
        T("04", "school_days", "School Days", "Byron G. Harlan", "Byron G. Harlan", "1907", 0xd19a2a),
        T("05", "long_long_ago", "Long, Long Ago", "Elsie Baker", "Elsie Baker", "1913", 0x6b4fa3),
        T("06", "good_old_summer_time", "In the Good Old Summer Time", "Sousa’s Band", "Sousa’s Band", "1902", 0x2f9a6a),
        T("07", "when_you_and_i_were_young_maggie", "When You and I Were Young, Maggie", "George W. Johnson", "George W. Johnson", "1909", 0xb0466f),
        T("08", "memories", "Memories", "Herbert Payne", "Herbert Payne", "1920", 0x4a8fa0),
        T("09", "aint_we_got_fun", "Ain’t We Got Fun", "Van and Schenck", "Van and Schenck", "1921", 0x3d8a3a),
        T("10", "old_oaken_bucket", "The Old Oaken Bucket", "Peerless Quartette", "Peerless Quartette", "1907", 0x8c5a2b),
        T("11", "after_the_ball", "After the Ball", "Vernon Dalhart and Company", "Vernon Dalhart & Co.", "1925", 0xe07a5f),
        T("12", "ben_bolt", "Ben Bolt", "John McCormack", "John McCormack", "1914", 0x1f3f7a),
        T("13", "loves_old_sweet_song", "Love’s Old Sweet Song", "Corinne Morgan", "Corinne Morgan", "1904", 0xc98fb0),
        T("14", "three_oclock_in_the_morning", "Three O’Clock in the Morning", "Paul Whiteman Orchestra", "Paul Whiteman Orch.", "1922", 0x5c5c8a),
        T("15", "auld_lang_syne", "Auld Lang Syne", "Evan Williams", "Evan Williams", "1912", 0xa83232),
        T("16", "home_sweet_home", "Home, Sweet Home", "Lillian Blauvelt", "Lillian Blauvelt", "1905", 0x7a9a3a),
        T("17", "down_by_the_old_mill_stream", "Down by the Old Mill Stream", "Brunswick Quartette", "Brunswick Quartette", "1911", 0x3a9ad9),
        T("18", "shade_of_the_old_apple_tree", "In the Shade of the Old Apple Tree", "Henry Burr", "Henry Burr", "1905", 0x9bbf5a),
        T("19", "banks_of_the_wabash", "On the Banks of the Wabash", "American Quartet", "American Quartet", "1913", 0xc46b2d),
        T("20", "moonlight_bay_medley", "Moonlight Bay Medley", "Conway’s Band", "Conway’s Band", "1912", 0xe3c34a),
        T("21", "when_you_were_sweet_sixteen", "When You Were Sweet Sixteen", "J. W. Myers", "J. W. Myers", "1901", 0xd86f9a),
        T("22", "sweet_genevieve", "Sweet Genevieve", "John McCormack", "John McCormack", "1913", 0x3b3b3b),
        // not in the catalog or the dig boxes: the one locked in the lake cabin (Gatsby ch. 5, played just before Ain't We Got Fun)
        T("23", "love_nest", "The Love Nest", "John Steel", "John Steel", "1920", 0x1fb5a0),
        T("24", "last_rose_of_summer", "The Last Rose of Summer", "Amelita Galli-Curci", "Amelita Galli-Curci", "1921", 0xe8a0a0),
        // 12-04 (R9MoreTapes builds these two; this patch is not re-run for them): on the shack's board and one loose copy each
        // in the trail cabins (25 in TrailCaretaker_1, 26 in TrailMossHut_1)
        T("25", "let_me_call_you_sweetheart", "Let Me Call You Sweetheart", "Columbia Quartette", "Columbia Quartette", "1911", 0x9c2f5e),
        T("26", "my_wild_irish_rose", "My Wild Irish Rose", "Harry Macdonough & Haydn Quartet", "Macdonough & Haydn Qt.", "1909", 0x2e5e4e) };
    // where each song is: Ain't We Got Fun (8) only in the box at the green light, The Love Nest (22) only in the lake
    // cabin; the other 22 are each in one dig box (box 1: The Last Rose of Summer) and on the shack's board
    const int GreenSong = 8, CabinSong = 22, FirstBoxSong = 23;
    // (24, 25: tapes 25 and 26, 12-04, so a re-run of this patch would not delete their pools as "no longer in the catalog")
    static readonly int[] Catalog = Enumerable.Range(0, 8).Concat(Enumerable.Range(9, 13)).Concat(new[] { 23, 24, 25 }).ToArray();
    static Tape T(string n, string slug, string title, string perf, string shortPerf, string year, int band)
        => new Tape { n = n, slug = slug, title = title, performer = perf, shortPerformer = shortPerf, year = year, band = CampUI.Hex(band) };

    public const string CreditsHead = "Music on the cassette tapes";
    public static string CreditsBody() =>
        "Public domain recordings, via Library of Congress National Jukebox / Internet Archive: "
        + string.Join("; ", Tapes.Select(t => "“" + t.title + "”, " + t.performer + " (" + t.year + ")")) + ".";

    // ---- for later patches that add tapes without re-running this one (R9MoreTapes, 12-04) ----------------------------------
    // PrepareTapes: program assets, importers (every tape's audio and label strip), the tape mesh, shell and label materials,
    // the clips; false (with the reason in TakeLog) when the program assets were just made or the mesh is missing.
    // BuildTape: one tape on `g` exactly as this patch makes them (song = index into Tapes). CreditsInPlace: the credits
    // board's music paragraph rewritten from Tapes (all of them). TakeLog: this patch's log lines since the last call.
    static Mesh prepMesh; static Material prepShell; static Material[] prepLabels; static AudioClip[] prepClips;
    public static bool PrepareTapes()
    {
        facesMeasured = false;
        if (!ProgramAssetsReady()) return false;
        Imports();
        prepMesh = TapeMesh(); prepShell = TapeBodyMat();
        prepLabels = Tapes.Select((t, i) => LabelMat(i)).ToArray();
        prepClips = Tapes.Select(t => AssetDatabase.LoadAssetAtPath<AudioClip>(Dir + "Audio/tape_" + t.n + "_" + t.slug + ".ogg")).ToArray();
        for (int i = 0; i < prepClips.Length; i++) if (prepClips[i] == null) log.Add("WARNING no clip for tape " + Tapes[i].n);
        return prepMesh != null;
    }
    public static CassetteTape BuildTape(GameObject g, int i, CassetteHub hub, bool waits) => SetupTape(g, i, prepMesh, prepShell, prepLabels, prepClips, hub, waits);
    public static void CreditsInPlace() => Credits();
    public static List<string> TakeLog() { var l = log.ToList(); log.Clear(); return l; }

    [MenuItem("Campsite/Patches/R8Cassettes (tapes)")]
    static void Menu() { Apply(); }

    public static string Apply()
    {
        log.Clear(); facesMeasured = false; deckMeasured = false; deckFace = 0f;
        var scene = EditorSceneManager.GetActiveScene();
        if (!ProgramAssetsReady()) { var w = "[R8Cassettes] " + string.Join("\n  ", log); Debug.LogWarning(w); return w; }
        Physics.SyncTransforms();
        Imports();
        var mesh = TapeMesh();
        var shell = TapeBodyMat();
        var labels = Tapes.Select((t, i) => LabelMat(i)).ToArray();
        var clips = Tapes.Select(t => AssetDatabase.LoadAssetAtPath<AudioClip>(Dir + "Audio/tape_" + t.n + "_" + t.slug + ".ogg")).ToArray();
        for (int i = 0; i < clips.Length; i++) if (clips[i] == null) log.Add("WARNING no clip for tape " + Tapes[i].n);

        var kit = Root("CassettesKit") ?? new GameObject("CassettesKit");
        var hub = kit.GetComponent<CassetteHub>(); if (hub == null) hub = kit.AddUdonSharpComponent<CassetteHub>();
        var all = new List<CassetteTape>();
        var watched = new List<GameObject>();
        boxes.Clear();
        BoomboxAssets();

        // ---- the shack: pools, shelf, board, spawner ------------------------------------------------------------------
        bool shackOk = false;
        try { shackOk = Shack(mesh, shell, labels, clips, hub, all, watched); }
        catch (System.Exception e) { log.Add("shack: FAILED " + e.Message); Debug.LogException(e); }

        // ---- tapes in the CassetteSlots --------------------------------------------------------------------------------
        try { Slots(kit.transform, mesh, shell, labels, clips, hub, all, watched); }
        catch (System.Exception e) { log.Add("slots: FAILED " + e.Message); Debug.LogException(e); }

        // ---- the lake cabin's locked tape and boombox ------------------------------------------------------------------------
        try { Cabin(mesh, shell, labels, clips, hub, all, watched); }
        catch (System.Exception e) { log.Add("cabin: FAILED " + e.Message); Debug.LogException(e); }

        // ---- Ain't We Got Fun in a metal box at the green light ----------------------------------------------------------------
        try { GreenLight(kit.transform, mesh, shell, labels, clips, hub, all, watched); }
        catch (System.Exception e) { log.Add("green light: FAILED " + e.Message); Debug.LogException(e); }

        for (int k = 0; k < all.Count; k++) { all[k].id = k; UdonSharpEditorUtility.CopyProxyToUdon(all[k]); }
        for (int k = 0; k < boxes.Count; k++) { boxes[k].id = k; boxes[k].hub = hub; UdonSharpEditorUtility.CopyProxyToUdon(boxes[k]); }
        hub.tapes = all.ToArray(); hub.boxes = boxes.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(hub); EditorUtility.SetDirty(hub);
        watched.AddRange(boxes.Select(b => b.gameObject));
        Ghosts(all.Select(t => t.gameObject).Concat(boxes.Select(b => b.gameObject)).Concat(watched).Distinct().ToList(), watched);

        try { Credits(); }
        catch (System.Exception e) { log.Add("credits: FAILED " + e.Message); Debug.LogException(e); }

        log.Add($"hub: {all.Count} tapes, {boxes.Count} boomboxes");
        EditorSceneManager.MarkSceneDirty(scene);
        string s = "[R8Cassettes] " + (shackOk ? "" : "(shack NOT done) ") + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    // ================================================================================================================
    // assets
    // ================================================================================================================
    static bool ProgramAssetsReady()
    {
        bool ok = true;
        foreach (var n in new[] { "CassetteTape", "CassetteHub", "Boombox", "BoomboxButton", "BoomboxState" })
        {
            string asset = Dir + "Scripts/" + n + ".asset";
            if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(asset) != null) continue;
            var pa = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
            pa.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(Dir + "Scripts/" + n + ".cs");
            AssetDatabase.CreateAsset(pa, asset);
            log.Add("made program asset " + asset + ": compile U# (UdonSharpCompilerV1.CompileSync) and run this patch again");
            ok = false;
        }
        if (!ok) AssetDatabase.SaveAssets();
        return ok;
    }

    // audio: mono Vorbis 40 % at 22.05 kHz, compressed in memory, not preloaded (loads on first play, synchronously so the seek
    // right after Play lands); labels: 512 px DXT1 with mips (not crunched: small text); palette: 8 px point, raw
    static void Imports()
    {
        long orig = 0, comp = 0;
        var compSize = typeof(AudioImporter).GetProperty("compSize", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        var origSize = typeof(AudioImporter).GetProperty("origSize", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        foreach (var t in Tapes)
        {
            string p = Dir + "Audio/tape_" + t.n + "_" + t.slug + ".ogg";
            var a = AssetImporter.GetAtPath(p) as AudioImporter; if (a == null) { log.Add("WARNING no audio " + p); continue; }
            var s = a.defaultSampleSettings;
            if (!a.forceToMono || a.loadInBackground || s.loadType != AudioClipLoadType.CompressedInMemory || s.compressionFormat != AudioCompressionFormat.Vorbis
                || Mathf.Abs(s.quality - 0.4f) > 0.001f || s.preloadAudioData || s.sampleRateSetting != AudioSampleRateSetting.OverrideSampleRate || s.sampleRateOverride != 22050)
            {
                a.forceToMono = true; a.loadInBackground = false;
                s.loadType = AudioClipLoadType.CompressedInMemory; s.compressionFormat = AudioCompressionFormat.Vorbis; s.quality = 0.4f;
                s.preloadAudioData = false; s.sampleRateSetting = AudioSampleRateSetting.OverrideSampleRate; s.sampleRateOverride = 22050;   // 78s hold nothing over ~8 kHz
                a.defaultSampleSettings = s;
                a.SaveAndReimport();
            }
            if (compSize != null) comp += System.Convert.ToInt64(compSize.GetValue(a));
            if (origSize != null) orig += System.Convert.ToInt64(origSize.GetValue(a));
        }
        log.Add($"audio: {Tapes.Length} clips (22.05 kHz, Vorbis 40 %), imported {comp / 1048576f:F1} MB compressed (from {orig / 1048576f:F1} MB PCM)");

        long tex = 0;
        var storage = typeof(Editor).Assembly.GetType("UnityEditor.TextureUtil")?.GetMethod("GetStorageMemorySizeLong", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        foreach (var t in Tapes)
        {
            string p = Dir + "Labels/tape_strip_" + t.n + ".png";
            var ti = AssetImporter.GetAtPath(p) as TextureImporter; if (ti == null) { log.Add("WARNING no label strip " + p); continue; }
            if (ti.maxTextureSize != 1024 || ti.crunchedCompression || ti.textureCompression != TextureImporterCompression.Compressed || !ti.mipmapEnabled
                || !ti.streamingMipmaps || ti.wrapMode != TextureWrapMode.Clamp || ti.alphaSource != TextureImporterAlphaSource.None || ti.anisoLevel != 4
                || ti.npotScale != TextureImporterNPOTScale.ToNearest)
            {
                ti.textureType = TextureImporterType.Default; ti.sRGBTexture = true; ti.maxTextureSize = 1024; ti.crunchedCompression = false;
                ti.textureCompression = TextureImporterCompression.Compressed; ti.mipmapEnabled = true; ti.streamingMipmaps = true;
                ti.wrapMode = TextureWrapMode.Clamp; ti.alphaSource = TextureImporterAlphaSource.None; ti.anisoLevel = 4; ti.npotScale = TextureImporterNPOTScale.ToNearest;   // 896 x 128 stored 1024 x 128 (DXT1); the UVs restore the shape
                ti.SaveAndReimport();
            }
            var tx = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
            if (tx != null && storage != null) tex += System.Convert.ToInt64(storage.Invoke(null, new object[] { tx }));
        }
        log.Add($"labels: {Tapes.Length} strips 896x128 (stored 1024x128) DXT1 + mips, {tex / 1024f:F0} KB storage");
    }

    // the tape: Poly Haven "Cassette Player"'s tape (CC0), Model/cassette.fbx (Tools~/prep_cassette.md), 1K maps
    static Mesh quadM; static Material blankLabel;
    static Mesh TapeMesh()
    {
        const string md = Dir + "Model/";
        var mi = AssetImporter.GetAtPath(md + "cassette.fbx") as ModelImporter;
        if (mi != null && (mi.materialImportMode != ModelImporterMaterialImportMode.None || mi.importAnimation || mi.animationType != ModelImporterAnimationType.None || mi.isReadable))
        { mi.materialImportMode = ModelImporterMaterialImportMode.None; mi.importAnimation = false; mi.animationType = ModelImporterAnimationType.None; mi.isReadable = false; mi.SaveAndReimport(); }
        var m = AssetDatabase.LoadAllAssetsAtPath(md + "cassette.fbx").OfType<Mesh>().FirstOrDefault();
        if (m == null) { log.Add("WARNING no cassette mesh"); return null; }
        quadM = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        log.Add($"tape mesh: {m.bounds.size * 1000} mm, {m.triangles.Length / 3} tris");
        return m;
    }

    static Material TapeBodyMat()
    {
        const string md = Dir + "Model/";
        void Tx(string f, bool normal, bool linear)
        {
            var ti = AssetImporter.GetAtPath(md + f) as TextureImporter; if (ti == null) { log.Add("WARNING no " + f); return; }
            if (ti.maxTextureSize != 1024 || (normal && ti.textureType != TextureImporterType.NormalMap) || (linear && ti.sRGBTexture) || !ti.crunchedCompression || !ti.streamingMipmaps)
            {
                if (normal) ti.textureType = TextureImporterType.NormalMap;
                if (linear) ti.sRGBTexture = false;
                ti.maxTextureSize = 1024; ti.textureCompression = TextureImporterCompression.Compressed; ti.crunchedCompression = true; ti.compressionQuality = 50;
                ti.streamingMipmaps = true; ti.mipmapEnabled = true;
                ti.SaveAndReimport();
            }
        }
        Tx("cassette_albedo.jpg", false, false); Tx("cassette_normal.png", true, true); Tx("cassette_ms.png", false, true);
        var m = Mat(md + "cassette.mat");
        m.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(md + "cassette_albedo.jpg");
        m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(md + "cassette_normal.png")); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP");
        var ms = AssetDatabase.LoadAssetAtPath<Texture2D>(md + "cassette_ms.png");
        m.SetTexture("_MetallicGlossMap", ms); m.EnableKeyword("_METALLICGLOSSMAP"); m.SetFloat("_GlossMapScale", 1f);
        m.SetTexture("_OcclusionMap", ms); m.SetFloat("_OcclusionStrength", 1f); m.EnableKeyword("_PROPFADE_OCCLUSION");
        EditorUtility.SetDirty(m);
        blankLabel = Mat(Gen + "tape_label_blank.mat"); blankLabel.mainTexture = null; blankLabel.color = new Color(0xEF / 255f, 0xE6 / 255f, 0xCF / 255f); blankLabel.SetFloat("_Glossiness", 0.15f);
        EditorUtility.SetDirty(blankLabel);
        long tex = 0;
        var storage = typeof(Editor).Assembly.GetType("UnityEditor.TextureUtil")?.GetMethod("GetStorageMemorySizeLong", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        foreach (var f in new[] { "cassette_albedo.jpg", "cassette_normal.png", "cassette_ms.png" })
        { var t = AssetDatabase.LoadAssetAtPath<Texture2D>(md + f); if (t != null && storage != null) tex += System.Convert.ToInt64(storage.Invoke(null, new object[] { t })); }
        log.Add($"tape maps: 3 x 1K crunched, {tex / 1024f:F0} KB");
        return m;
    }

    // where each face of the tape is at its writing box (model space y), measured on the mesh with a temporary collider
    static float faceA = TY, faceB = -TY; static bool facesMeasured;
    static void MeasureFaces(Mesh mesh)
    {
        if (facesMeasured || mesh == null) return;
        var go = new GameObject("_tape_probe"); go.transform.rotation = TapeModelRot;
        var mc = go.AddComponent<MeshCollider>(); mc.sharedMesh = mesh; Physics.SyncTransforms();
        if (mc.Raycast(new Ray(new Vector3(0, 0.05f, StripZ), Vector3.down), out var ha, 0.1f)) faceA = ha.point.y; else log.Add("WARNING tape side A face not found");
        if (mc.Raycast(new Ray(new Vector3(0, -0.05f, StripZ), Vector3.up), out var hb, 0.1f)) faceB = hb.point.y; else log.Add("WARNING tape side B face not found");
        Object.DestroyImmediate(go); facesMeasured = true;
        log.Add($"tape faces at the writing box: A {faceA * 1000:F2} mm, B {faceB * 1000:F2} mm");
    }

    static Material Mat(string path)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        var sh = Shader.Find(FadeShader); if (sh == null) { sh = Shader.Find("Standard"); log.Add("WARNING shader " + FadeShader + " not found"); }
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh; m.enableInstancing = true; m.color = Color.white; m.SetFloat("_Metallic", 0f);
        m.DisableKeyword("_NORMALMAP"); m.DisableKeyword("_METALLICGLOSSMAP"); m.DisableKeyword("_PROPFADE_OCCLUSION");
        return m;
    }

    static Material LabelMat(int i)
    {
        var m = Mat(Gen + "tape_label_" + Tapes[i].n + ".mat");
        m.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Labels/tape_strip_" + Tapes[i].n + ".png"); m.SetFloat("_Glossiness", 0.18f);
        EditorUtility.SetDirty(m); return m;
    }

    // ================================================================================================================
    // one tape (made or brought up to date in place)
    // ================================================================================================================
    static CassetteTape SetupTape(GameObject g, int i, Mesh mesh, Material shell, Material[] labels, AudioClip[] clips, CassetteHub hub, bool waits)
    {
        var t = Tapes[i];
        g.layer = PickupLayer;
        var mt = g.transform.Find("model");
        var model = mt != null ? mt.gameObject : new GameObject("model");
        model.transform.SetParent(g.transform, false); model.layer = PickupLayer;
        model.transform.localPosition = Vector3.zero; model.transform.localRotation = TapeModelRot; model.transform.localScale = Vector3.one;
        R6Ens.Get<MeshFilter>(model).sharedMesh = mesh;
        var r = R6Ens.Get<MeshRenderer>(model); r.sharedMaterials = new[] { shell }; r.shadowCastingMode = ShadowCastingMode.On;
        GameObjectUtility.SetStaticEditorFlags(model, 0);
        MeasureFaces(mesh);
        // the song's label strip over side A's writing box, a plain cream strip over side B's printed one; 0.25 mm proud
        MeshRenderer Strip(string n, float y, Vector3 outward, Material mat)
        {
            var t2 = g.transform.Find(n); var q = t2 != null ? t2.gameObject : new GameObject(n);
            q.transform.SetParent(g.transform, false); q.layer = PickupLayer;
            q.transform.localPosition = new Vector3(0, y, StripZ) + outward * 0.00025f;
            q.transform.localRotation = Quaternion.LookRotation(-outward, Vector3.forward);   // the quad's visible side out, its texture's up toward +z
            q.transform.localScale = new Vector3(StripW, StripH, 1f);
            R6Ens.Get<MeshFilter>(q).sharedMesh = quadM;
            var qr = R6Ens.Get<MeshRenderer>(q); qr.sharedMaterial = mat; qr.shadowCastingMode = ShadowCastingMode.Off;
            var qc = q.GetComponent<Collider>(); if (qc != null) Object.DestroyImmediate(qc);
            GameObjectUtility.SetStaticEditorFlags(q, 0);
            return qr;
        }
        var la = Strip("label_a", faceA, Vector3.up, labels[i]);
        var lb = Strip("label_b", faceB, Vector3.down, blankLabel);
        var bc = R6Ens.Get<BoxCollider>(g); bc.size = new Vector3(TX * 2, TY * 2 + 0.001f, TZ * 2); bc.center = Vector3.zero; bc.isTrigger = false;
        var rb = R6Ens.Get<Rigidbody>(g); rb.mass = 0.05f; rb.drag = 0.1f; rb.angularDrag = 0.6f; rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative; rb.isKinematic = waits; rb.useGravity = true;
        var pk = R6Ens.Get<VRCPickup>(g); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.proximity = Proximity;
        pk.InteractionText = t.title; pk.UseText = "";
        R6Ens.Get<VRCObjectSync>(g);
        // tapes no longer play themselves (the boombox does): drop an earlier run's speaker
        var oldSp = g.GetComponent<VRCSpatialAudioSource>(); if (oldSp != null) Object.DestroyImmediate(oldSp);
        var oldA = g.GetComponent<AudioSource>(); if (oldA != null) Object.DestroyImmediate(oldA);

        var tape = g.GetComponent<CassetteTape>(); if (tape == null) tape = g.AddUdonSharpComponent<CassetteTape>();
        tape.hub = hub; tape.title = t.title; tape.clip = clips[i]; tape.label = labels[i];
        tape.bodies = new Renderer[] { r, la, lb }; tape.cols = new Collider[] { bc }; tape.lockedBy = null;
        UdonSharpEditorUtility.CopyProxyToUdon(tape);
        EditorUtility.SetDirty(g);
        return tape;
    }

    // ================================================================================================================
    // the supply shack
    // ================================================================================================================
    static bool Shack(Mesh mesh, Material shell, Material[] labels, AudioClip[] clips, CassetteHub hub, List<CassetteTape> all, List<GameObject> watched)
    {
        var supply = GameObject.Find("BuildingsKit/Woodshed/Supply")?.transform;
        if (supply == null) { log.Add("shack: no BuildingsKit/Woodshed/Supply"); return false; }
        var board = supply.Find("Board"); var spawner = supply.Find("Spawner")?.GetComponent<ShackSpawner>();
        var spot0 = supply.Find("Spots/spot_0");
        if (board == null || spawner == null || spot0 == null) { log.Add("shack: board, spawner or spot_0 missing"); return false; }
        var back = board.forward; back.y = 0; back.Normalize();               // into the back wall
        var side = spot0.forward; side.y = 0; side -= back * Vector3.Dot(side, back); side.Normalize();   // the room's +x: toward the bags' wall
        float floorY = spot0.position.y;
        {   // the floor under the board: a ray down in front of it
            var o = board.position - back * 0.4f;
            var hits = Physics.RaycastAll(o, Vector3.down, 3f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore).OrderBy(h => h.distance).ToArray();
            floorY = hits.Length > 0 ? hits[0].point.y : board.position.y - 1.5f;
        }

        // ---- where: the back wall right of the shack's board (its 1.3 m board + a 6 cm gap) -----------------------------
        { var oldTb = supply.Find("TapeBoard"); if (oldTb != null) Object.DestroyImmediate(oldTb.gameObject); Physics.SyncTransforms(); }
        var centre = board.position + side * (1.3f / 2 + 0.06f + BoardW / 2);
        centre.y = floorY + BoardCY;
        // the wall face there: rays from 0.6 m out at three points across, the nearest hit
        float best = float.MaxValue; int hitsN = 0;
        foreach (float dx in new[] { -0.42f, 0f, 0.42f })
            foreach (float dy in new[] { -0.35f, 0.35f })
            {
                var o = centre + side * dx + Vector3.up * dy - back * 0.6f;
                if (Physics.Raycast(o, back, out var h, 1.5f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore)) { best = Mathf.Min(best, h.distance); hitsN++; }
            }
        var face = best < 1.5f ? centre - back * 0.6f + back * (best - 0.035f) : centre;
        log.Add($"shack: tape board {(best < 1.5f ? $"on the wall ({hitsN}/6 rays hit, nearest {best - 0.6f:+0.00;-0.00} m from the shack board's plane)" : "in the shack board's plane (the shed's walls have no colliders; R6Shack placed its board from the model)")}");

        // ---- pools ------------------------------------------------------------------------------------------------------
        var root = supply.Find("Tapes"); if (root == null) { root = new GameObject("Tapes").transform; root.SetParent(supply, false); }
        root.localPosition = Vector3.zero; root.localRotation = Quaternion.identity;
        var pools = new List<VRCObjectPool>(); int made = 0;
        for (int j = 0; j < Catalog.Length; j++)
        {
            int i = Catalog[j];
            string pn = "Tape_" + Tapes[i].n;
            var pt = root.Find(pn); if (pt == null) { pt = new GameObject(pn).transform; pt.SetParent(root, false); }
            pt.localPosition = Vector3.zero;
            var pool = R6Ens.Get<VRCObjectPool>(pt.gameObject);
            var list = new List<GameObject>();
            for (int k = 0; k < PerTape; k++)
            {
                string gn = pn + "_" + k;
                var gt = pt.Find(gn); GameObject g;
                if (gt != null) g = gt.gameObject; else { g = new GameObject(gn); g.transform.SetParent(pt, false); made++; }
                all.Add(SetupTape(g, i, mesh, shell, labels, clips, hub, false));
                g.transform.SetPositionAndRotation(new Vector3(pt.position.x + (j * PerTape + k) * 0.15f, -50f, pt.position.z), Quaternion.identity);   // parked until spawned
                list.Add(g); watched.Add(g);
            }
            for (int k = PerTape; k < 8; k++) { var extra = pt.Find(pn + "_" + k); if (extra != null) Object.DestroyImmediate(extra.gameObject); }   // an earlier run's copies
            pool.Pool = list.ToArray(); EditorUtility.SetDirty(pool);
            pools.Add(pool);
        }
        // pools of songs no longer in the catalog (Ain't We Got Fun moved to the green light)
        foreach (Transform c in root.Cast<Transform>().ToList())
            if (c.name.StartsWith("Tape_") && !Catalog.Any(i => "Tape_" + Tapes[i].n == c.name)) { log.Add("shack: removed pool " + c.name); Object.DestroyImmediate(c.gameObject); }
        log.Add($"shack: {pools.Count} tape pools x {PerTape} ({made} made)");

        // ---- the shelf under the board, a spot per tape ------------------------------------------------------------------
        var oldShelf = root.Find("Shelf"); if (oldShelf != null) Object.DestroyImmediate(oldShelf.gameObject);
        var shelf = new GameObject("Shelf").transform; shelf.SetParent(root, true);
        var rot = Quaternion.LookRotation(back, Vector3.up);
        var shelfC = new Vector3(face.x, floorY + ShelfTop - 0.0125f, face.z) - back * (ShelfDepth / 2 - 0.035f + 0.005f);
        shelf.SetPositionAndRotation(shelfC, rot);
        var wood = AssetDatabase.LoadAssetAtPath<Material>("Assets/Road/Generated/road_wood.mat");
        void Part(string n, Vector3 pos, Vector3 size, bool collide)
        {
            var c = GameObject.CreatePrimitive(PrimitiveType.Cube); c.name = n;
            if (!collide) Object.DestroyImmediate(c.GetComponent<Collider>());
            c.transform.SetParent(shelf, false); c.transform.localPosition = pos; c.transform.localScale = size;
            if (wood != null) c.GetComponent<Renderer>().sharedMaterial = wood;
            GameObjectUtility.SetStaticEditorFlags(c, StaticEditorFlags.BatchingStatic);
        }
        Part("plank", Vector3.zero, new Vector3(ShelfLen, 0.025f, ShelfDepth), true);
        Part("lip", new Vector3(0, 0.02f, -ShelfDepth / 2 + 0.008f), new Vector3(ShelfLen, 0.015f, 0.016f), true);   // a front lip so a tape does not slide off
        foreach (float sx in new[] { -0.4f, 0.4f })
            Part("bracket", new Vector3(sx, -0.06f, ShelfDepth / 2 - 0.05f), new Vector3(0.03f, 0.1f, 0.09f), false);
        if (wood == null) log.Add("WARNING no road_wood.mat for the shelf");

        // standing on its long edge, side A to the room, leaning 10 degrees back toward the wall (a row of tapes, like a rack)
        var spots = new Transform[Catalog.Length];
        float pitch = (ShelfLen - 0.06f) / Catalog.Length, lean = 10f * Mathf.Deg2Rad;
        Vector3 upT = Vector3.up * Mathf.Cos(lean) + back * Mathf.Sin(lean), faceT = -back * Mathf.Cos(lean) + Vector3.up * Mathf.Sin(lean);
        var standRot = Quaternion.LookRotation(upT, faceT);   // local z (up the label) = upT, local y (side A) = faceT
        for (int j = 0; j < Catalog.Length; j++)
        {
            int i = Catalog[j];
            var s = new GameObject("spot_tape_" + Tapes[i].n).transform; s.SetParent(shelf, true);
            // the bottom edge's middle 2 cm off the wall (the wall is 3.5 cm behind the board's face), 3 mm over the plank
            var bottom = new Vector3(face.x, shelfC.y + 0.0125f + 0.003f, face.z) + back * 0.015f + side * (-(ShelfLen - 0.06f) / 2 + pitch * (j + 0.5f));
            s.SetPositionAndRotation(bottom + upT * (TZ + 0.0008f), standRot);
            spots[j] = s;
        }

        // ---- boomboxes: a pool of BoomboxN, out on the floor under the shack's own board, stacked as they come -----------
        var bpt = root.Find("Boomboxes"); if (bpt == null) { bpt = new GameObject("Boomboxes").transform; bpt.SetParent(root, false); }
        bpt.localPosition = Vector3.zero;
        var bpool = R6Ens.Get<VRCObjectPool>(bpt.gameObject); var blist = new List<GameObject>();
        for (int k = 0; k < BoomboxN; k++)
        {
            var gt = bpt.Find("Boombox_" + k); var g = gt != null ? gt.gameObject : new GameObject("Boombox_" + k);
            if (gt == null) { g.transform.SetParent(bpt, false); made++; }
            boxes.Add(MakeBoombox(g, null, false));
            g.transform.SetPositionAndRotation(new Vector3(bpt.position.x + k * 0.8f, -52f, bpt.position.z), Quaternion.identity);
            blist.Add(g);
        }
        bpool.Pool = blist.ToArray(); EditorUtility.SetDirty(bpool);
        var bspot = new GameObject("spot_boombox").transform; bspot.SetParent(shelf, true);
        {
            var p = board.position - back * 0.42f + side * 0.2f; p.y = floorY + 0.02f + 0.35f * 1.5f;   // the lowest of the 4 stack places just over the floor
            bspot.SetPositionAndRotation(p, Quaternion.LookRotation(FrontSign < 0 ? back : -back, Vector3.up));   // its front to the room
        }

        // ---- the board ------------------------------------------------------------------------------------------------------
        var counts = Board(supply, face, rot, spawner, pools);

        // ---- the spawner: drop old tape entries, append these -----------------------------------------------------------------
        var oldPools = spawner.pools ?? new VRCObjectPool[0];
        var keep = new List<int>();
        // the shack's own pools come first (R6Shack); everything from the first tape/boombox (or a pool an earlier run removed) on is ours
        for (int i = 0; i < oldPools.Length; i++) { if (oldPools[i] == null || oldPools[i].name.StartsWith("Tape_") || oldPools[i].name == "Boomboxes") break; keep.Add(i); }
        T2[] Keep<T2>(T2[] arr) => keep.Select(i => arr != null && i < arr.Length ? arr[i] : default).ToArray();
        int baseIndex = keep.Count;
        spawner.pools = Keep(oldPools).Concat(pools).Concat(new[] { bpool }).ToArray();
        spawner.spots = Keep(spawner.spots).Concat(spots).Concat(new[] { bspot }).ToArray();
        spawner.spread = Keep(spawner.spread).Concat(Enumerable.Repeat(Vector3.zero, Catalog.Length)).Concat(new[] { new Vector3(0, 0.35f, 0) }).ToArray();   // tapes: one of each, always its own spot
        spawner.counts = Keep(spawner.counts).Concat(counts).ToArray();   // Board adds the boombox row's count last
        UdonSharpEditorUtility.CopyProxyToUdon(spawner); EditorUtility.SetDirty(spawner);
        // the buttons' indexes (Board made them before the base was known)
        foreach (var b in supply.Find("TapeBoard").GetComponentsInChildren<ShackButton>(true))
        { b.index = baseIndex + b.index; UdonSharpEditorUtility.CopyProxyToUdon(b); }
        log.Add($"shack: spawner {oldPools.Length} -> {spawner.pools.Length} pools (tapes from index {baseIndex})");
        return true;
    }

    static List<Text> Board(Transform supply, Vector3 face, Quaternion rot, ShackSpawner spawner, List<VRCObjectPool> pools)
    {
        var old = supply.Find("TapeBoard"); if (old != null) Object.DestroyImmediate(old.gameObject);
        var board = new GameObject("TapeBoard").transform; board.SetParent(supply, false);
        board.SetPositionAndRotation(face, rot);   // the canvas is read from its -Z side
        var ui = CampUI.Canvas(board, "UI", BoardW * 1000, BoardH * 1000, true);
        var cv = ui.transform;
        CampUI.Rounded(cv, "bg", 0, 0, BoardW * 1000, BoardH * 1000, CampUI.Bg, 40);
        var counts = new List<Text>();
        // two columns of 11: label picture, title, performer and year, Take (one of each tape, so no "n left")
        int perCol = (Catalog.Length + 1) / 2; float colW = (BoardW * 1000 - 48) / 2;
        for (int j = 0; j < Catalog.Length; j++)
        {
            var t = Tapes[Catalog[j]];
            float x = 16 + (j / perCol) * (colW + 16), y = 16 + (j % perCol) * 80;
            var b = CampUI.RowButton(cv, "Tape_" + t.n, x, y, colW, 74, CampUI.Row, CampUI.RowHover, CampUI.RowPress, 14);
            var pic = CampUI.Box(b.transform, "label", 8, 26, 154, 22).gameObject.AddComponent<RawImage>();
            pic.texture = AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Labels/tape_strip_" + t.n + ".png"); pic.raycastTarget = false;
            var title = CampUI.Label(b.transform, "title", 168, 5, colW - 264, 34, t.title, 21, CampUI.Ink, true);
            title.horizontalOverflow = HorizontalWrapMode.Wrap; title.verticalOverflow = VerticalWrapMode.Truncate;
            title.resizeTextForBestFit = true; title.resizeTextMinSize = 13; title.resizeTextMaxSize = 21;
            var sub = CampUI.Label(b.transform, "sub", 168, 40, colW - 264, 28, t.shortPerformer + ", " + t.year, 16, CampUI.Muted, false);
            sub.resizeTextForBestFit = true; sub.resizeTextMinSize = 12; sub.resizeTextMaxSize = 16;
            counts.Add(null);
            var go = CampUI.Rounded(b.transform, "go", colW - 92, 15, 84, 44, CampUI.Go, 22).transform;
            CampUI.Label(go, "text", 0, 0, 84, 44, "Take", 20, Color.white, true, TextAnchor.MiddleCenter);
            var sb = b.gameObject.AddUdonSharpComponent<ShackButton>();
            sb.spawner = spawner; sb.index = j;   // offset by the spawner's base index afterwards
            UdonSharpEditorUtility.CopyProxyToUdon(sb);
            var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(sb);
            UnityEventTools.AddStringPersistentListener(b.onClick, ub.SendCustomEvent, "_Click");
        }
        {   // the boombox row, across both columns
            float y = 16 + perCol * 80;
            var b = CampUI.RowButton(cv, "Boombox", 16, y, BoardW * 1000 - 32, 74, CampUI.Row, CampUI.RowHover, CampUI.RowPress, 14);
            CampUI.Label(b.transform, "title", 24, 5, 600, 34, "Boombox", 21, CampUI.Ink, true);
            CampUI.Label(b.transform, "sub", 24, 40, 600, 28, "Let go of a tape at its tape deck to play it; Use pops it out", 16, CampUI.Muted, false);
            counts.Add(CampUI.Label(b.transform, "count", BoardW * 1000 - 32 - 200, 22, 100, 30, "", 16, CampUI.Muted, false));
            var go = CampUI.Rounded(b.transform, "go", BoardW * 1000 - 32 - 92, 15, 84, 44, CampUI.Go, 22).transform;
            CampUI.Label(go, "text", 0, 0, 84, 44, "Take", 20, Color.white, true, TextAnchor.MiddleCenter);
            var sb = b.gameObject.AddUdonSharpComponent<ShackButton>();
            sb.spawner = spawner; sb.index = Catalog.Length;   // offset by the spawner's base index afterwards
            UdonSharpEditorUtility.CopyProxyToUdon(sb);
            var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(sb);
            UnityEventTools.AddStringPersistentListener(b.onClick, ub.SendCustomEvent, "_Click");
        }
        return counts;
    }

    // ================================================================================================================
    // the buried boxes' slots
    // ================================================================================================================
    static void Slots(Transform kit, Mesh mesh, Material shell, Material[] labels, AudioClip[] clips, CassetteHub hub, List<CassetteTape> all, List<GameObject> watched)
    {
        var oldFound = kit.Find("Found"); if (oldFound != null) Object.DestroyImmediate(oldFound.gameObject);   // an earlier layout
        var slots = EditorSceneManager.GetActiveScene().GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true))
            .Where(t => t.name == "CassetteSlot" && !t.IsChildOf(kit)).OrderBy(t => Path(t)).ToList();
        if (slots.Count == 0) { log.Add("slots: no CassetteSlot in the scene, no tapes placed in boxes"); return; }
        // one song per box: The Last Rose of Summer first, then the rest of the catalog (cycling only if there are more boxes)
        var order = new[] { FirstBoxSong }.Concat(Catalog.Where(k => k != FirstBoxSong)).ToArray();
        var per = new int[Tapes.Length]; int made = 0;
        for (int s = 0; s < slots.Count; s++)
        {
            int i = order[s % order.Length]; per[i]++;
            var gt = slots[s].Find("Cassette"); GameObject g;
            if (gt != null) g = gt.gameObject; else { g = new GameObject("Cassette"); g.transform.SetParent(slots[s], false); made++; }
            all.Add(SetupTape(g, i, mesh, shell, labels, clips, hub, true));
            // lying label up on the box floor, along the box's length
            g.transform.localPosition = new Vector3(0, TY + 0.0008f + 0.001f, 0); g.transform.localRotation = Quaternion.identity;
            var loot = g.GetComponent<DigLoot>(); if (loot == null) loot = g.AddUdonSharpComponent<DigLoot>();
            loot.home = g.transform.position; loot.homeReach = 0.06f;
            UdonSharpEditorUtility.CopyProxyToUdon(loot); EditorUtility.SetDirty(loot);
            watched.Add(g);
        }
        log.Add($"slots: {slots.Count} tapes in the dig boxes ({made} made; DigLoot, kinematic until first dropped): "
                + string.Join(", ", order.Select(i => Tapes[i].n + " x" + per[i])) + $"; box 1 = {Path(slots[0].parent.parent.parent)} at {slots[0].position}");
    }

    // "The Love Nest" on the lake cabin's table (BuildingsKit/PierCabin/R6Furnishings/table), at the free spot on its top
    // nearest the green light; held still by DigLoot and not pickupable until the cabin's padlock (CabinLock) is open
    static void Cabin(Mesh mesh, Material shell, Material[] labels, AudioClip[] clips, CassetteHub hub, List<CassetteTape> all, List<GameObject> watched)
    {
        var cabin = GameObject.Find("BuildingsKit/PierCabin")?.transform;
        var table = cabin != null ? cabin.Find("R6Furnishings/table") : null;
        var lk = cabin != null ? cabin.GetComponentInChildren<CabinLock>(true) : null;
        if (table == null || lk == null) { log.Add("cabin: WARNING no PierCabin table or CabinLock: no locked tape"); return; }
        var holder = cabin.Find("R8Tape"); if (holder == null) { holder = new GameObject("R8Tape").transform; holder.SetParent(cabin, false); }
        var gt = holder.Find("Cassette"); GameObject g;
        if (gt != null) g = gt.gameObject; else { g = new GameObject("Cassette"); g.transform.SetParent(holder, false); }
        g.SetActive(false);   // out of the way of its own search
        Physics.SyncTransforms();
        // the table top: its renderer's bounds; search a grid over it for a clear 11 x 7 cm spot whose top hit is the table
        var tr = table.GetComponentInChildren<Renderer>(); var b = tr.bounds;
        var green = GameObject.Find("GreenLightDock") ?? GameObject.Find("GreenLightPost");
        var toward = green != null ? green.transform.position - b.center : -cabin.forward; toward.y = 0; toward.Normalize();
        Vector3 best = Vector3.zero; float bestScore = float.MinValue;
        var fwdRot = Quaternion.LookRotation(toward, Vector3.up);   // label up, its top toward the green light
        var tabRot = Quaternion.Euler(0, table.eulerAngles.y, 0);
        int mask = ~(1 << PickupLayer);
        for (float x = b.min.x + 0.08f; x <= b.max.x - 0.08f; x += 0.03f)
            for (float z = b.min.z + 0.08f; z <= b.max.z - 0.08f; z += 0.03f)
            {
                if (!Physics.Raycast(new Vector3(x, b.max.y + 0.5f, z), Vector3.down, out var h, 1.0f, mask, QueryTriggerInteraction.Ignore)) continue;
                if (!h.collider.transform.IsChildOf(table) && h.collider.transform != table) continue;
                if (h.point.y < b.max.y - 0.06f) continue;
                var rot = fwdRot;
                var c = new Vector3(x, h.point.y + TY + 0.0015f, z);
                if (Physics.OverlapBox(c + Vector3.up * 0.01f, new Vector3(TX + 0.015f, TY + 0.004f, TZ + 0.015f), rot, mask, QueryTriggerInteraction.Ignore)
                        .Any(col => !col.transform.IsChildOf(table) && col.transform != table)) continue;
                // keep 8 cm in from the edge (sample the top around it)
                bool edge = false;
                foreach (var d in new[] { new Vector3(0.08f, 0, 0), new Vector3(-0.08f, 0, 0), new Vector3(0, 0, 0.08f), new Vector3(0, 0, -0.08f) })
                    if (!Physics.Raycast(new Vector3(x, b.max.y + 0.5f, z) + d, Vector3.down, out var h2, 1.0f, mask, QueryTriggerInteraction.Ignore) || Mathf.Abs(h2.point.y - h.point.y) > 0.01f) edge = true;
                if (edge) continue;
                float score = Vector3.Dot(new Vector3(x - b.center.x, 0, z - b.center.z), toward);
                if (score > bestScore) { bestScore = score; best = c; }
            }
        g.SetActive(true);
        if (bestScore == float.MinValue) { log.Add("cabin: WARNING no clear spot on the table top: tape at its middle"); best = new Vector3(b.center.x, b.max.y + TY + 0.0015f, b.center.z); }
        var tape = SetupTape(g, CabinSong, mesh, shell, labels, clips, hub, true);
        g.transform.SetPositionAndRotation(best, fwdRot);
        tape.lockedBy = lk; UdonSharpEditorUtility.CopyProxyToUdon(tape);
        g.GetComponent<VRCPickup>().pickupable = false;   // the lock turns it on (CassetteTape._LockState / _Unlocked)
        var loot = g.GetComponent<DigLoot>(); if (loot == null) loot = g.AddUdonSharpComponent<DigLoot>();
        loot.home = g.transform.position; loot.homeReach = 0.06f;
        UdonSharpEditorUtility.CopyProxyToUdon(loot); EditorUtility.SetDirty(loot);
        all.Add(tape); watched.Add(g);

        // the cabin's boombox: on the table beside the tape if it fits, else on the floor by the table
        var bh = holder.Find("Boombox"); var bg = bh != null ? bh.gameObject : new GameObject("Boombox");
        bg.transform.SetParent(holder, false);
        var box = MakeBoombox(bg, lk, true);
        bg.SetActive(false); Physics.SyncTransforms();
        var bsize = new Vector3(BoomW, BoomH, BoomD);
        Vector3 bpos = Vector3.zero; float bbest = float.MinValue; Quaternion brot = Quaternion.identity;
        var faceRoom = Quaternion.LookRotation(FrontSign < 0 ? toward : -toward, Vector3.up);   // its front away from the green light: toward someone at the table
        var tapeAt = g.transform.position;
        var doorT = cabin.Find("CabinDoor"); var doorAt = doorT != null ? doorT.position : cabin.position;
        foreach (var surf in new[] { "table", "floor" })
            for (float dx = -1.4f; dx <= 1.4f; dx += 0.05f)
                for (float dz = -1.4f; dz <= 1.4f; dz += 0.05f)
                {
                    var q = new Vector3(tapeAt.x + dx, 0, tapeAt.z + dz);
                    if (!Physics.Raycast(new Vector3(q.x, b.max.y + 0.4f, q.z), Vector3.down, out var h, 3f, mask, QueryTriggerInteraction.Ignore)) continue;
                    bool onTable = h.collider.transform.IsChildOf(table) || h.collider.transform == table;
                    if (surf == "table" ? !onTable : (onTable || h.point.y > b.min.y + 0.1f)) continue;
                    foreach (float turn in new[] { 0f, 90f, 180f, 270f })
                    {
                        var r = Quaternion.Euler(0, turn, 0) * faceRoom;
                        var c = h.point + Vector3.up * (bsize.y / 2 + 0.01f);
                        if (Physics.OverlapBox(c, bsize / 2 + new Vector3(0.02f, 0, 0.02f), r, mask, QueryTriggerInteraction.Ignore).Any(col => !(col is TerrainCollider) && !col.transform.IsChildOf(table) && col.transform != table)) continue;
                        if (Vector3.Distance(c, tapeAt) < 0.35f) continue;   // not over the tape
                        if (Physics.OverlapBox(c + Vector3.up * (bsize.y / 2 + 0.6f), new Vector3(bsize.x / 2 + 0.05f, 0.55f, bsize.z / 2 + 0.05f), r, mask, QueryTriggerInteraction.Ignore).Length > 0) continue;   // in the open (not under the table)
                        // flat under all four corners
                        bool flat = true;
                        foreach (var cx in new[] { -1f, 1f }) foreach (var cz in new[] { -1f, 1f })
                        {
                            var corner = h.point + r * new Vector3(cx * bsize.x / 2, 0, cz * bsize.z / 2);
                            if (!Physics.Raycast(corner + Vector3.up * 0.3f, Vector3.down, out var hc, 0.6f, mask, QueryTriggerInteraction.Ignore) || Mathf.Abs(hc.point.y - h.point.y) > 0.012f) flat = false;
                        }
                        if (!flat) continue;
                        var frontDir = r * new Vector3(0, 0, FrontSign); var toDoor = doorAt - h.point; toDoor.y = 0;
                        if (Physics.Raycast(c + frontDir * (bsize.z / 2 + 0.01f), frontDir, 0.6f, mask, QueryTriggerInteraction.Ignore)) continue;   // room in front of the deck
                        float score = -Vector3.Distance(h.point, tapeAt) + 0.6f * Vector3.Dot(frontDir, toDoor.normalized);   // its deck toward the door: you see it as you come in
                        if (score > bbest) { bbest = score; bpos = h.point; brot = r; }
                    }
                }
            // (table spots and floor spots are compared on distance; the table only wins when it has room)
        bg.SetActive(true);
        if (bbest == float.MinValue) { log.Add("cabin: WARNING no room for the boombox: it stands on the floor at the cabin's middle"); bpos = cabin.position; brot = cabin.rotation; }
        bg.transform.SetPositionAndRotation(bpos + Vector3.up * 0.002f, brot);
        var bloot = bg.GetComponent<DigLoot>(); if (bloot == null) bloot = bg.AddUdonSharpComponent<DigLoot>();
        bloot.home = bg.transform.position; bloot.homeReach = 0.08f;
        UdonSharpEditorUtility.CopyProxyToUdon(bloot); EditorUtility.SetDirty(bloot);
        boxes.Add(box);
        lk.unlocks = new UdonSharpBehaviour[] { tape, box }; UdonSharpEditorUtility.CopyProxyToUdon(lk); EditorUtility.SetDirty(lk);
        log.Add($"cabin: boombox at {bpos} ({(Mathf.Abs(bpos.y - b.max.y) < 0.08f ? "on the table" : "on the floor")}, {Vector3.Distance(bpos, tapeAt):F2} m from the tape), locked by the same padlock");
        log.Add($"cabin: \"{Tapes[CabinSong].title}\" on the lake cabin's table at {best} ({Vector3.Distance(best, b.center):F2} m from its middle toward the green light), locked by {lk.name} (unlocked now: {lk.IsUnlocked()})");
    }

    // ================================================================================================================
    // the boombox (Poly Haven "Boombox", CC0: Boombox/boombox.fbx, 1K maps; see Tools~/prep_boombox.md)
    // ================================================================================================================
    const int BoomboxN = 3;
    // the model as imported: 0.724 wide, its body 0.264 high (the handle and antenna above), 0.186 deep; the tape deck's
    // window is 8.5 cm right of the middle (seen from the front) and 11.4 cm up; FrontSign: which local z its front faces
    const float BoomW = 0.724f, BoomH = 0.264f, BoomD = 0.186f, DeckX = 0.085f, DeckY = 0.114f;
    const int FrontSign = 1;
    static readonly List<Boombox> boxes = new List<Boombox>();
    static Mesh boomMesh; static Material[] boomMats; static Mesh quadMesh; static float deckFace; static bool deckMeasured;

    static void BoomboxAssets()
    {
        const string bd = Dir + "Boombox/";
        var mi = AssetImporter.GetAtPath(bd + "boombox.fbx") as ModelImporter;
        if (mi != null && (mi.materialImportMode != ModelImporterMaterialImportMode.None || mi.importAnimation || mi.animationType != ModelImporterAnimationType.None || mi.isReadable))
        { mi.materialImportMode = ModelImporterMaterialImportMode.None; mi.importAnimation = false; mi.animationType = ModelImporterAnimationType.None; mi.isReadable = false; mi.SaveAndReimport(); }
        boomMesh = AssetDatabase.LoadAllAssetsAtPath(bd + "boombox.fbx").OfType<Mesh>().FirstOrDefault();
        if (boomMesh == null) { log.Add("WARNING no boombox mesh"); return; }
        void Tx(string f, bool normal, bool linear)
        {
            var ti = AssetImporter.GetAtPath(bd + f) as TextureImporter; if (ti == null) { log.Add("WARNING no " + f); return; }
            if (ti.maxTextureSize != 1024 || (normal && ti.textureType != TextureImporterType.NormalMap) || (linear && ti.sRGBTexture) || !ti.crunchedCompression || !ti.streamingMipmaps)
            {
                if (normal) ti.textureType = TextureImporterType.NormalMap;
                if (linear) ti.sRGBTexture = false;
                ti.maxTextureSize = 1024; ti.textureCompression = TextureImporterCompression.Compressed; ti.crunchedCompression = true; ti.compressionQuality = 50;
                ti.streamingMipmaps = true; ti.mipmapEnabled = true;
                ti.SaveAndReimport();
            }
        }
        Material M(string key, bool normal)
        {
            Tx(key + "_albedo.jpg", false, false); Tx(key + "_ms.png", false, true); if (normal) Tx(key + "_normal.png", true, true);
            var m = Mat(bd + key + ".mat");
            m.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(bd + key + "_albedo.jpg");
            if (normal) { m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(bd + key + "_normal.png")); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP"); }
            var ms = AssetDatabase.LoadAssetAtPath<Texture2D>(bd + key + "_ms.png");
            m.SetTexture("_MetallicGlossMap", ms); m.EnableKeyword("_METALLICGLOSSMAP"); m.SetFloat("_GlossMapScale", 1f);
            m.SetTexture("_OcclusionMap", ms); m.SetFloat("_OcclusionStrength", 1f); m.EnableKeyword("_PROPFADE_OCCLUSION");
            EditorUtility.SetDirty(m); return m;
        }
        // submesh order follows the FBX's material slots (boombox, boombox_speakers)
        boomMats = new[] { M("boombox", true), M("boombox_speakers", false) };
        quadMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        long tex = 0;
        var storage = typeof(Editor).Assembly.GetType("UnityEditor.TextureUtil")?.GetMethod("GetStorageMemorySizeLong", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        foreach (var f in new[] { "boombox_albedo.jpg", "boombox_ms.png", "boombox_normal.png", "boombox_speakers_albedo.jpg", "boombox_speakers_ms.png" })
        { var t = AssetDatabase.LoadAssetAtPath<Texture2D>(bd + f); if (t != null && storage != null) tex += System.Convert.ToInt64(storage.Invoke(null, new object[] { t })); }
        log.Add($"boombox: mesh {boomMesh.bounds.size} ({boomMesh.subMeshCount} submeshes), 5 maps 1K crunched {tex / 1024f:F0} KB");
    }

    static void Speaker(AudioSource a)
    {
        a.playOnAwake = false; a.loop = false; a.volume = 0.85f; a.priority = 100; a.dopplerLevel = 0f;
        a.spatialBlend = 1f; a.spread = 60f; a.reverbZoneMix = 1f;
        a.minDistance = 10f; a.maxDistance = 60f; a.rolloffMode = AudioRolloffMode.Custom;
        // a boombox carries (Cor 12-03): full within 10 m, then a gentle fall, about half at 18 m, a quarter at 28 m, faint by
        // 50 m, gone at 60 m (x = distance / maxDistance)
        var curve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(10f / 60f, 1f), new Keyframe(18f / 60f, 0.55f), new Keyframe(28f / 60f, 0.27f),
                                       new Keyframe(40f / 60f, 0.11f), new Keyframe(50f / 60f, 0.04f), new Keyframe(1f, 0f));
        for (int k = 0; k < curve.length; k++) curve.SmoothTangents(k, 0);
        a.SetCustomCurve(AudioSourceCurveType.CustomRolloff, curve);
        var sp = R6Ens.Get<VRCSpatialAudioSource>(a.gameObject);
        sp.EnableSpatialization = true; sp.Gain = 0f; sp.Near = 10f; sp.Far = 60f; sp.VolumetricRadius = 0f; sp.UseAudioSourceVolumeCurve = true;
    }

    // a boombox pickup on `g` (made or brought up to date in place); pivot at the middle of its base, its front on local
    // z * FrontSign; locked: not pickupable or usable until `lk` is open, kinematic (DigLoot holds it where it stands)
    static Boombox MakeBoombox(GameObject g, CabinLock lk, bool waits)
    {
        g.layer = PickupLayer;
        var mt = g.transform.Find("model"); var model = mt != null ? mt.gameObject : new GameObject("model");
        model.transform.SetParent(g.transform, false); model.layer = PickupLayer;
        var mb = boomMesh.bounds;
        // the FBX comes in Z-up (x wide, y deep, z high): stood up by -90 about x, so its z is our y and its y our -z
        model.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f); model.transform.localScale = Vector3.one;
        model.transform.localPosition = new Vector3(-mb.center.x, -mb.min.z, mb.center.y);
        R6Ens.Get<MeshFilter>(model).sharedMesh = boomMesh;
        var mr = R6Ens.Get<MeshRenderer>(model); mr.sharedMaterials = boomMats.Take(Mathf.Max(1, boomMesh.subMeshCount)).ToArray(); mr.shadowCastingMode = ShadowCastingMode.On;
        GameObjectUtility.SetStaticEditorFlags(model, 0);
        var bc = R6Ens.Get<BoxCollider>(g); bc.size = new Vector3(BoomW, BoomH, BoomD); bc.center = new Vector3(0, BoomH / 2, 0); bc.isTrigger = false;
        var rb = R6Ens.Get<Rigidbody>(g); rb.mass = 3f; rb.drag = 0.1f; rb.angularDrag = 0.6f; rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative; rb.isKinematic = waits; rb.useGravity = true;
        var pk = R6Ens.Get<VRCPickup>(g); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.proximity = Proximity;
        pk.InteractionText = "Boombox"; pk.UseText = "Eject tape"; pk.pickupable = lk == null;
        R6Ens.Get<VRCObjectSync>(g);
        var a = R6Ens.Get<AudioSource>(g); a.clip = null; Speaker(a);

        // the deck: where a tape goes in, where it comes out, its label in the window, the eject button
        var front = new Vector3(0, 0, FrontSign);
        var deck = new Vector3(FrontSign < 0 ? DeckX : -DeckX, DeckY, FrontSign * BoomD / 2);
        Transform Child(string n) { var t = g.transform.Find(n); if (t == null) { t = new GameObject(n).transform; t.SetParent(g.transform, false); } t.gameObject.layer = PickupLayer; return t; }
        var slot = Child("deck"); slot.localPosition = deck + front * 0.03f;   // (moved onto the measured face below) slot.localRotation = Quaternion.identity;
        var eject = Child("eject"); eject.localPosition = deck + front * 0.14f + Vector3.up * 0.02f;
        eject.localRotation = Quaternion.LookRotation(-front, Vector3.up);   // the tape lies label up, its top toward the deck
        // the front face at the deck window, measured on the mesh (a temporary collider): the label sits on it, 0.6 mm proud
        // (a probe of its own at the origin, laid out as the model is under the boombox: pooled boomboxes are inactive)
        if (!deckMeasured)
        {
            var pg = new GameObject("_boombox_probe"); var pm = new GameObject("m"); pm.transform.SetParent(pg.transform, false);
            pm.transform.localPosition = model.transform.localPosition; pm.transform.localRotation = model.transform.localRotation;
            var probe = pm.AddComponent<MeshCollider>(); probe.sharedMesh = boomMesh; Physics.SyncTransforms();
            if (probe.Raycast(new Ray(deck + front * 0.25f + Vector3.up * 0.012f, -front), out var fh, 0.5f)) { deckFace = fh.point.z - deck.z; deckMeasured = true; }
            else log.Add("boombox: WARNING the deck face was not found on the mesh; label at the box face");
            Object.DestroyImmediate(pg);
            log.Add($"boombox: deck window face {deckFace * 1000:F1} mm from the box face");
        }
        float faceZ = deck.z + deckFace;
        var lab = Child("deck_label"); lab.localPosition = new Vector3(deck.x, deck.y + 0.012f, faceZ) + front * 0.0006f;
        lab.localRotation = Quaternion.LookRotation(-front, Vector3.up); lab.localScale = new Vector3(StripW, StripH, 1f);
        R6Ens.Get<MeshFilter>(lab.gameObject).sharedMesh = quadMesh;
        var lr = R6Ens.Get<MeshRenderer>(lab.gameObject); lr.shadowCastingMode = ShadowCastingMode.Off; lr.enabled = false;
        var oldLc = lab.GetComponent<Collider>(); if (oldLc != null) Object.DestroyImmediate(oldLc);
        var btn = Child("eject_button"); btn.gameObject.layer = 0; btn.localPosition = deck + front * 0.02f; btn.localRotation = Quaternion.identity;
        var btc = R6Ens.Get<BoxCollider>(btn.gameObject); btc.isTrigger = true; btc.size = new Vector3(0.11f, 0.085f, 0.04f); btc.center = Vector3.zero;
        var bb = btn.GetComponent<BoomboxButton>(); if (bb == null) bb = btn.gameObject.AddUdonSharpComponent<BoomboxButton>();

        var box = g.GetComponent<Boombox>(); if (box == null) box = g.AddUdonSharpComponent<Boombox>();
        // its synced state on a child of its own (Manual sync; the boombox sits beside its VRCObjectSync)
        var stt = Child("state"); stt.gameObject.layer = 0;
        var st = stt.GetComponent<BoomboxState>(); if (st == null) st = stt.gameObject.AddUdonSharpComponent<BoomboxState>();
        st.box = box; st.loaded = -1; st.startMs = 0; UdonSharpEditorUtility.CopyProxyToUdon(st); EditorUtility.SetDirty(st);
        box.state = st; box.source = a; box.slot = slot; box.ejectPoint = eject; box.reach = 0.22f; box.pressReach = 0.1f;
        box.deckLabel = lr; box.ejectButton = bb; box.lockedBy = lk;
        UdonSharpEditorUtility.CopyProxyToUdon(box);
        bb.box = box; UdonSharpEditorUtility.CopyProxyToUdon(bb);
        var bub = UdonSharpEditorUtility.GetBackingUdonBehaviour(bb);
        if (bub != null) { bub.interactText = "Eject"; bub.proximity = 2f; EditorUtility.SetDirty(bub); }
        EditorUtility.SetDirty(g);
        return box;
    }

    // ================================================================================================================
    // Ain't We Got Fun: in a copy of a dig box's metal box, standing on the pier deck beside the green light's post
    // (not buried: a DigSite with nothing to dig, scoopsNeeded 0; the same synced lid, contents shown when opened)
    // ================================================================================================================
    static void GreenLight(Transform kit, Mesh mesh, Material shell, Material[] labels, AudioClip[] clips, CassetteHub hub, List<CassetteTape> all, List<GameObject> watched)
    {
        var post = GameObject.Find("GreenLightPost")?.transform; var dock = GameObject.Find("GreenLightDock")?.transform;
        var srcSlot = EditorSceneManager.GetActiveScene().GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true))
            .Where(t => t.name == "CassetteSlot" && !t.IsChildOf(kit)).OrderBy(t => Path(t)).FirstOrDefault();
        if (post == null || dock == null || srcSlot == null) { log.Add("green light: WARNING no GreenLightPost/Dock or no dig box to copy"); return; }
        var srcBox = srcSlot.parent.parent;   // MetalBox (CassetteSlot < Contents < MetalBox)
        var old = kit.Find("GreenLightBox"); if (old != null) Object.DestroyImmediate(old.gameObject);
        var site = new GameObject("GreenLightBox").transform; site.SetParent(kit, false);
        var copy = Object.Instantiate(srcBox.gameObject, site); copy.name = "MetalBox";
        copy.transform.localPosition = Vector3.zero; copy.transform.localRotation = Quaternion.identity;
        var contents = copy.transform.Find("Contents").gameObject; var solid = copy.transform.Find("solid")?.gameObject;
        var lid = copy.GetComponentInChildren<DigBox>(true);
        // its footprint (the box's own meshes, in its space)
        var inv = copy.transform.worldToLocalMatrix; var lo = Vector3.one * 1e9f; var hi = -lo;
        foreach (var mf in copy.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null || mf.transform.IsChildOf(contents.transform)) continue; var b = mf.sharedMesh.bounds;
            for (int c = 0; c < 8; c++) { var p = inv.MultiplyPoint3x4(mf.transform.TransformPoint(new Vector3((c & 1) == 0 ? b.min.x : b.max.x, (c & 2) == 0 ? b.min.y : b.max.y, (c & 4) == 0 ? b.min.z : b.max.z))); lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
        }
        // the pier deck has no colliders: give its sections temporary mesh colliders to find the planks' top
        var temp = new List<MeshCollider>();
        foreach (var mf in dock.GetComponentsInChildren<MeshFilter>()) if (mf.name.StartsWith("modular_wooden_pier") || mf.transform.parent == dock)
            { if (mf.GetComponent<Collider>() == null) { var mc = mf.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; temp.Add(mc); } }
        Physics.SyncTransforms();
        var postPos = post.position; var shore = dock.position - postPos; shore.y = 0; shore.Normalize();   // along the pier toward the shore
        var across = Vector3.Cross(Vector3.up, shore);
        float water = GameObject.Find("Lake") != null ? GameObject.Find("Lake").transform.position.y : -1e9f;
        var postCols = post.GetComponentsInChildren<Renderer>().Select(r => r.bounds).ToList();
        Vector3 best = Vector3.zero; float bestScore = float.MinValue; Quaternion bestRot = Quaternion.identity; int tried = 0;
        var foot = new Vector2((hi.x - lo.x) / 2, (hi.z - lo.z) / 2);
        var mid = new Vector3((hi.x + lo.x) / 2, 0, (hi.z + lo.z) / 2);
        for (float along = 0.35f; along <= 2.5f; along += 0.05f)
            for (float side = -0.6f; side <= 0.6f; side += 0.05f)
                foreach (float turn in new[] { 0f, 90f })
                {
                    tried++;
                    var rot = Quaternion.LookRotation(Quaternion.Euler(0, turn, 0) * shore, Vector3.up);   // the lid's front (+z) toward the shore: someone walking out meets it
                    var c0 = postPos + shore * along + across * side;
                    // all four corners and the middle over planks at one height, above the water
                    float y = float.NaN; bool ok = true;
                    foreach (var off in new[] { Vector2.zero, new Vector2(-1, -1), new Vector2(1, -1), new Vector2(-1, 1), new Vector2(1, 1) })
                    {
                        var q = c0 + rot * (mid + new Vector3(off.x * (foot.x + 0.02f), 0, off.y * (foot.y + 0.02f)));
                        bool hitDeck = false;
                        foreach (var h in Physics.RaycastAll(new Vector3(q.x, postPos.y + 1.5f, q.z), Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                        { if (temp.Contains(h.collider as MeshCollider)) { if (float.IsNaN(y)) y = h.point.y; else if (Mathf.Abs(h.point.y - y) > 0.015f) ok = false; hitDeck = true; } break; }
                        if (!hitDeck) ok = false;
                        if (!ok) break;
                    }
                    if (!ok || float.IsNaN(y) || y < water + 0.05f) continue;
                    var centre = c0 + Vector3.up * (y - c0.y);
                    // clear of the post and anything else standing there
                    var half = new Vector3(foot.x + 0.03f, (hi.y - lo.y) / 2, foot.y + 0.03f);
                    var cc = centre + rot * mid + Vector3.up * (half.y + 0.01f);
                    if (Physics.OverlapBox(cc, half, rot, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore).Any(col => !temp.Contains(col as MeshCollider))) continue;
                    if (postCols.Any(pb => pb.Intersects(new Bounds(cc, half * 2.2f)))) continue;
                    float score = -along - Mathf.Abs(side) * 0.5f;
                    if (score > bestScore) { bestScore = score; best = centre; bestRot = rot; }
                }
        foreach (var mc in temp) Object.DestroyImmediate(mc);
        if (bestScore == float.MinValue) { log.Add($"green light: WARNING no flat clear spot on the pier near the post ({tried} tried): box not placed"); Object.DestroyImmediate(site.gameObject); return; }
        site.SetPositionAndRotation(best - bestRot * new Vector3(0, lo.y, 0) + Vector3.up * 0.002f, bestRot);   // the box's lowest point 2 mm over the planks

        var ds = site.gameObject.AddUdonSharpComponent<DigSite>();
        ds.scoopsNeeded = 0; ds.radius = 0.4f; ds.manager = null;
        ds.shrink = new Transform[0]; ds.shrinkFrom = new Vector3[0]; ds.shrinkTo = new Vector3[0];
        ds.grow = new Transform[0]; ds.growFrom = new Vector3[0]; ds.growTo = new Vector3[0];
        ds.reveal = solid != null ? new[] { solid } : new GameObject[0]; ds.box = lid; ds.contents = contents;
        UdonSharpEditorUtility.CopyProxyToUdon(ds); EditorUtility.SetDirty(ds);
        if (lid != null) { lid.site = ds; UdonSharpEditorUtility.CopyProxyToUdon(lid); EditorUtility.SetDirty(lid); }
        if (solid != null) solid.SetActive(true);
        contents.SetActive(false);
        foreach (var r in copy.GetComponentsInChildren<Renderer>(true)) GameObjectUtility.SetStaticEditorFlags(r.gameObject, 0);
        // its tape: Ain't We Got Fun, the only copy; its note: a blank one like the dig boxes'
        var slot = contents.transform.Find("CassetteSlot");
        var gt = slot.Find("Cassette"); var g = gt != null ? gt.gameObject : new GameObject("Cassette");
        g.transform.SetParent(slot, false);
        all.Add(SetupTape(g, GreenSong, mesh, shell, labels, clips, hub, true));
        g.transform.localPosition = new Vector3(0, TY + 0.0008f + 0.001f, 0); g.transform.localRotation = Quaternion.identity;
        var loot = g.GetComponent<DigLoot>(); if (loot == null) loot = g.AddUdonSharpComponent<DigLoot>();
        loot.home = g.transform.position; loot.homeReach = 0.06f; UdonSharpEditorUtility.CopyProxyToUdon(loot); EditorUtility.SetDirty(loot);
        watched.Add(g);
        var note = contents.transform.Find("Note");
        if (note != null) watched.Add(note.gameObject);
        foreach (var b in copy.GetComponentsInChildren<UdonSharpBehaviour>(true)) UdonSharpEditorUtility.CopyProxyToUdon(b);
        float above = best.y - water;
        log.Add($"green light: metal box (copied from {Path(srcBox)}) on the pier {Vector3.Distance(new Vector3(best.x, 0, best.z), new Vector3(postPos.x, 0, postPos.z)):F2} m from the post at {best}, planks {above:F2} m over the lake, lid toward the shore; \"{Tapes[GreenSong].title}\" inside");
    }

    static string Path(Transform t) { var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }

    // HeldGhost on every tape (solid while not held, lifted out of the ground on drop), all on the ground watch list
    static void Ghosts(List<GameObject> tapes, List<GameObject> watched)
    {
        var watchGo = GameObject.Find("PickupGroundWatch");
        var watch = watchGo != null ? watchGo.GetComponent<HeldGhost>() : null;
        if (watch == null) { log.Add("WARNING no PickupGroundWatch: tapes have no HeldGhost"); return; }
        var list = (watch.all ?? new HeldGhost[0]).Where(x => x != null).ToList(); int before = list.Count, added = 0;
        foreach (var g in tapes)
        {
            var solid = g.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger).ToArray();
            var hg = g.GetComponent<HeldGhost>();
            if (hg == null) { hg = g.AddUdonSharpComponent<HeldGhost>(); added++; }
            hg.solid = solid; hg.terrain = watch.terrain; hg.terrainMask = watch.terrainMask; hg.groundMask = watch.groundMask;
            UdonSharpEditorUtility.CopyProxyToUdon(hg);
            if (watched.Contains(g) && !list.Contains(hg)) list.Add(hg);
        }
        if (list.Count != (watch.all ?? new HeldGhost[0]).Length) { watch.all = list.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch); EditorUtility.SetDirty(watch); }
        log.Add($"HeldGhost: {added} added, ground watch list {before} -> {list.Count}");
    }

    // ================================================================================================================
    // the credits board by the bus: text edited in place
    // ================================================================================================================
    static void Credits()
    {
        var body = GameObject.Find(CampCreditsBoard.Name + "/UI/card_free/body")?.GetComponent<Text>();
        if (body == null) { log.Add("credits: no CreditsBoard/UI/card_free/body"); return; }
        string s = body.text;
        const string oldFont = "Lato (SIL Open Font License)";
        if (s.Contains(oldFont)) s = s.Replace(oldFont, CampCreditsBoard.Font);
        string para = "<b><color=#F1F4F7>" + CreditsHead + "</color></b>\n" + CreditsBody();
        int at = s.IndexOf("<b><color=#F1F4F7>" + CreditsHead);
        if (at >= 0)
        {   // replace our paragraph (up to the next one or the end)
            int end = s.IndexOf("\n\n<b>", at + 1);
            s = s.Substring(0, at) + para + (end >= 0 ? s.Substring(end) : "");
        }
        else
        {   // before the font paragraph, as CampCreditsBoard.FreeText now orders it
            int font = s.IndexOf("<b><color=#F1F4F7>Font</color></b>");
            s = font >= 0 ? s.Substring(0, font) + para + "\n\n" + s.Substring(font) : s + "\n\n" + para;
        }
        if (s != body.text) { body.text = s; EditorUtility.SetDirty(body); log.Add("credits: music paragraph and Caveat added to the credits board"); }
        else log.Add("credits: already there");
    }

    static GameObject Root(string name) => EditorSceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(r => r.name == name);
}
