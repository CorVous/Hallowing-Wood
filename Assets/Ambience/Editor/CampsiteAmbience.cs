using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;

// Nature ambience for the campsite world (Cor 12-01: "some nature sounds as well, not just rain sounds"): a forest bed
// (wind in the trees and distant small birds by day; wind alone, bed_wind, at night and in the rain: Cor 12-02 round 3
// #15, birds quiet in the rain and at night), river noise that follows the river, lake
// lapping at the nearest shore (tree frogs there at night), and PNW bird calls at random spots around the listener.
// All CC0 (Assets/Ambience/CREDITS.md). One local U# behaviour (AmbiencePlayer) polls 4 times a second; no sync.
//
// CampsiteAmbience.Setup() builds the "Ambience" root in the open scene, replacing an older one. Call it from
// CampsiteVRC.ExportLocalTest before the scene is saved (after CampsiteWood.Setup()). Day/night comes from
// CampLights.level on LightsKit/DayNightSwitch; that kit is placed later by its own sceneSaving hook, so the player
// finds it by name at runtime when it is not in the scene yet. Menu: Campsite/Ambience/Set up in open scene.
public static class CampsiteAmbience
{
    const string Dir = "Assets/Ambience/";
    const string AudioDir = Dir + "Audio/";
    const string Program = "AmbiencePlayer";
    const string RootName = "Ambience";

    // volumes (AudioSource.volume) and ranges, metres
    const float DayBed = 0.2f, NightBed = 0.16f;
    const float RiverMain = 0.25f, RiverSide = 0.16f, RiverMin = 5f, RiverMax = 70f, RiverReach = 75f;
    const int RiverStep = 2, RiverSideOffset = 14;                     // river points every 2 m; side sources 28 m up/down stream
    const float LakeVol = 0.22f, FrogVol = 0.2f, LakeMin = 3f, LakeMax = 40f, LakeReach = 45f;
    const float BirdMin = 10f, BirdMax = 90f;
    const int BedPriority = 200, WaterPriority = 190, BirdPriority = 210;   // campfire kit uses 100 (loops) / 128 (one-shots)

    // ---------------------------------------------------------------------------------------------------------------
    // import rules, shared with the AssetPostprocessor below: beds stereo, everything 3D mono, all Vorbis compressed in memory

    public static bool ApplyImport(AudioImporter a, string path)
    {
        string n = System.IO.Path.GetFileNameWithoutExtension(path);
        bool bed = n.StartsWith("bed_");
        bool dirty = false;
        if (a.forceToMono != !bed) { a.forceToMono = !bed; dirty = true; }
        if (!a.loadInBackground) { a.loadInBackground = true; dirty = true; }
        var s = a.defaultSampleSettings;
        float q = bed ? 0.5f : 0.45f;
        if (s.loadType != AudioClipLoadType.CompressedInMemory || s.compressionFormat != AudioCompressionFormat.Vorbis || Mathf.Abs(s.quality - q) > 0.001f || !s.preloadAudioData)
        {
            s.loadType = AudioClipLoadType.CompressedInMemory;   // the beds are ~1 min: streaming would add a file stream per source for ~0.5 MB
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.quality = q;
            s.preloadAudioData = true;
            s.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            a.defaultSampleSettings = s;
            dirty = true;
        }
        return dirty;
    }

    static AudioClip Clip(string n)
    {
        string path = AudioDir + n + ".ogg";
        if (AssetImporter.GetAtPath(path) is AudioImporter imp && ApplyImport(imp, path)) imp.SaveAndReimport();
        var c = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        if (c == null) Debug.LogWarning("[Ambience] missing " + path);
        return c;
    }

    static AudioClip[] Clips(string prefix) =>
        AssetDatabase.FindAssets("t:AudioClip", new[] { AudioDir.TrimEnd('/') })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => System.IO.Path.GetFileName(p).StartsWith(prefix))
            .OrderBy(p => p)
            .Select(p => Clip(System.IO.Path.GetFileNameWithoutExtension(p)))
            .Where(c => c != null).ToArray();

    // ---------------------------------------------------------------------------------------------------------------

    public static void ProgramAssets()
    {
        string asset = Dir + "Scripts/" + Program + ".asset";
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(asset) != null) return;
        var pa = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
        pa.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(Dir + "Scripts/" + Program + ".cs");
        AssetDatabase.CreateAsset(pa, asset);
        AssetDatabase.SaveAssets();
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync(new UdonSharp.Compiler.UdonSharpCompileOptions { IsEditorBuild = true });
    }

    // volume falls as min/d past the min distance (like Logarithmic) but eases to silence at the max distance
    static AnimationCurve Rolloff(float min, float max)
    {
        var keys = new List<Keyframe>();
        float x0 = min / max;
        keys.Add(new Keyframe(0, 1));
        foreach (var x in new[] { x0, 0.08f, 0.12f, 0.18f, 0.25f, 0.35f, 0.5f, 0.65f, 0.8f, 0.9f, 1f })
        {
            if (x < x0) continue;
            float v = Mathf.Min(1f, x0 / Mathf.Max(x, 1e-4f)) * (1f - Mathf.SmoothStep(0f, 1f, (x - 0.55f) / 0.45f));
            if (keys.All(k => Mathf.Abs(k.time - x) > 1e-4f)) keys.Add(new Keyframe(x, v));
        }
        var c = new AnimationCurve(keys.OrderBy(k => k.time).ToArray());
        for (int i = 0; i < c.length; i++) c.SmoothTangents(i, 0);
        return c;
    }

    static AudioSource Source(Transform parent, string name, AudioClip clip, bool loop, float volume, bool threeD, float min, float max, float volumetric, int priority)
    {
        var g = new GameObject(name); g.transform.SetParent(parent, false);
        var a = g.AddComponent<AudioSource>();
        a.clip = clip; a.loop = loop; a.playOnAwake = false; a.volume = volume; a.priority = priority;
        a.dopplerLevel = 0f; a.reverbZoneMix = 1f;
        if (threeD)
        {
            a.spatialBlend = 1f; a.spread = 90f;
            a.minDistance = min; a.maxDistance = max;
            a.rolloffMode = AudioRolloffMode.Custom;
            a.SetCustomCurve(AudioSourceCurveType.CustomRolloff, Rolloff(min, max));
        }
        else a.spatialBlend = 0f;
        // VRChat adds a spatial audio source with its own defaults (inverse-square to Far 40 m, world gain) to sources
        // that have none: set it here so our curve, range and level are what plays
        var sp = g.AddComponent<VRCSpatialAudioSource>();
        sp.EnableSpatialization = threeD;
        sp.Gain = 0f;
        sp.Near = threeD ? min : 0f;
        sp.Far = threeD ? max : 40f;
        sp.VolumetricRadius = volumetric;
        sp.UseAudioSourceVolumeCurve = true;
        return a;
    }

    // ---------------------------------------------------------------------------------------------------------------

    [MenuItem("Campsite/Ambience/Set up in open scene")]
    public static void Setup()
    {
        ProgramAssets();
        var scene = EditorSceneManager.GetActiveScene();
        foreach (var old in scene.GetRootGameObjects().Where(g => g.name == RootName).ToArray()) Object.DestroyImmediate(old);
        var root = new GameObject(RootName).transform;

        var beds = new GameObject("Beds").transform; beds.SetParent(root, false);
        var dayBed = Source(beds, "DayBed", Clip("bed_day"), true, 0f, false, 0, 0, 0, BedPriority);
        // bed_wind: bed_night low-passed at 1.5 kHz (4 x 12 dB/oct, filtered over three copies and the middle one kept so
        // the loop seam stays clean), which takes out the small birds that recording has (CREDITS.md)
        var nightBed = Source(beds, "WindBed", Clip("bed_wind"), true, 0f, false, 0, 0, 0, BedPriority);

        // ---- river: points every 2 m at the water, a grid of the nearest point -----------------------------------
        var rp = CampsiteLayout.River.pts;
        var river = new List<Vector3>();
        for (int i = 0; i < rp.Count; i += RiverStep) if (CampsiteWrap.RiverHasWater(i)) river.Add(new Vector3(rp[i].x, CampsiteBuild.RiverWater(i) + 0.3f, rp[i].y));
        var rg = NearestGrid(river, 8f, RiverReach + 12f, out float rgx, out float rgz, out int rgw, out int rgh);

        var riverRoot = new GameObject("River").transform; riverRoot.SetParent(root, false);
        var riverClip = Clip("river");
        var riverSrc = new[] {
            Source(riverRoot, "River_near", riverClip, true, 0f, true, RiverMin, RiverMax, CampsiteLayout.RiverHalfWidth, WaterPriority),
            Source(riverRoot, "River_up", riverClip, true, 0f, true, RiverMin, RiverMax, CampsiteLayout.RiverHalfWidth, WaterPriority),
            Source(riverRoot, "River_down", riverClip, true, 0f, true, RiverMin, RiverMax, CampsiteLayout.RiverHalfWidth, WaterPriority) };
        foreach (var s in riverSrc) s.transform.position = river[0];

        // ---- lake: shore points (water cells with a dry neighbour, 2 m sampling, thinned to ~3 m), grid of the nearest
        float L = CampsiteBuild.LakeLevel;
        var lc = CampsiteLayout.LakeCenter;
        const float span = 150f, st = 2f;
        int ns = Mathf.CeilToInt(2 * span / st) + 1;
        var wet = new bool[ns, ns];
        for (int a = 0; a < ns; a++) for (int b = 0; b < ns; b++)
        {
            float x = lc.x - span + a * st, z = lc.y - span + b * st;
            wet[a, b] = CampsiteLayout.LakeE(x, z) < 1.15f && CampsiteBuild.GroundY(x, z) < L;
        }
        var shore = new List<Vector3>(); var taken = new HashSet<(int, int)>();
        for (int a = 1; a < ns - 1; a++) for (int b = 1; b < ns - 1; b++)
        {
            if (!wet[a, b] || (wet[a - 1, b] && wet[a + 1, b] && wet[a, b - 1] && wet[a, b + 1])) continue;
            float x = lc.x - span + a * st, z = lc.y - span + b * st;
            if (!taken.Add(((int)Mathf.Floor(x / 3f), (int)Mathf.Floor(z / 3f)))) continue;
            shore.Add(new Vector3(x, L + 0.2f, z));
        }
        var sg = NearestGrid(shore, 4f, LakeReach + 8f, out float sgx, out float sgz, out int sgw, out int sgh);

        var lakeRoot = new GameObject("Lake").transform; lakeRoot.SetParent(root, false);
        var lake = Source(lakeRoot, "LakeLapping", Clip("lake"), true, 0f, true, LakeMin, LakeMax, 2f, WaterPriority);
        var frogs = Source(lakeRoot, "LakeFrogs", Clip("frogs"), true, 0f, true, LakeMin * 2, LakeMax * 1.5f, 6f, WaterPriority);
        if (shore.Count > 0) { lake.transform.position = shore[0]; frogs.transform.position = shore[0]; }

        // ---- bird calls --------------------------------------------------------------------------------------------
        var birdRoot = new GameObject("Birds").transform; birdRoot.SetParent(root, false);
        var dayCalls = Clips("call_"); var nightCalls = Clips("night_");
        var pool = new[] {
            Source(birdRoot, "Bird_0", null, false, 0.4f, true, BirdMin, BirdMax, 0f, BirdPriority),
            Source(birdRoot, "Bird_1", null, false, 0.4f, true, BirdMin, BirdMax, 0f, BirdPriority) };

        // ---- the player -----------------------------------------------------------------------------------------
        var amb = root.gameObject.AddUdonSharpComponent<AmbiencePlayer>();
        amb.pollSeconds = 0.25f;
        amb.dayBed = dayBed; amb.nightBed = nightBed; amb.dayBedVolume = DayBed; amb.nightBedVolume = NightBed;
        amb.riverPts = river.ToArray(); amb.riverGrid = rg; amb.riverGridX = rgx; amb.riverGridZ = rgz; amb.riverCell = 8f;
        amb.riverGridW = rgw; amb.riverGridH = rgh;
        amb.riverSources = riverSrc; amb.riverOffsets = new[] { 0, -RiverSideOffset, RiverSideOffset };
        amb.riverVolumes = new[] { RiverMain, RiverSide, RiverSide }; amb.riverReach = RiverReach;
        amb.shorePts = shore.ToArray(); amb.shoreGrid = sg; amb.shoreGridX = sgx; amb.shoreGridZ = sgz; amb.shoreCell = 4f;
        amb.shoreGridW = sgw; amb.shoreGridH = sgh;
        amb.lakeSource = lake; amb.frogSource = frogs; amb.lakeVolume = LakeVol; amb.frogVolume = FrogVol; amb.lakeReach = LakeReach;
        amb.birdPool = pool; amb.dayCalls = dayCalls; amb.nightCalls = nightCalls;
        var lights = Object.FindObjectsOfType<MonoBehaviour>(true).FirstOrDefault(b => b != null && b.GetType().Name == "CampLights");
        amb.dayNight = lights != null ? lights.GetComponent<VRC.Udon.UdonBehaviour>() : null;
        amb.dayNightObject = "DayNightSwitch";
        UdonSharpEditorUtility.CopyProxyToUdon(amb);

        EditorSceneManager.MarkSceneDirty(scene);
        int rgOn = rg.Count(v => v >= 0), sgOn = sg.Count(v => v >= 0);
        Debug.Log($"[Ambience] set up: {river.Count} river points (grid {rgw}x{rgh}, {rgOn} cells in reach), {shore.Count} shore points " +
                  $"(grid {sgw}x{sgh}, {sgOn} in reach), {dayCalls.Length} day calls, {nightCalls.Length} night calls, " +
                  $"beds {(dayBed.clip && nightBed.clip ? "ok" : "MISSING")}, day/night {(amb.dayNight ? "linked" : "found by name at runtime")}");
    }

    // a grid over the points' bounds (plus reach) holding, per cell, the index of the point nearest the cell's centre,
    // or -1 when that point is farther than reach
    static int[] NearestGrid(List<Vector3> pts, float cell, float reach, out float x0, out float z0, out int w, out int h)
    {
        if (pts.Count == 0) { x0 = z0 = 0; w = h = 1; return new[] { -1 }; }
        float minX = pts.Min(p => p.x) - reach, maxX = pts.Max(p => p.x) + reach;
        float minZ = pts.Min(p => p.z) - reach, maxZ = pts.Max(p => p.z) + reach;
        x0 = Mathf.Floor(minX / cell) * cell; z0 = Mathf.Floor(minZ / cell) * cell;
        w = Mathf.CeilToInt((maxX - x0) / cell); h = Mathf.CeilToInt((maxZ - z0) / cell);
        var g = new int[w * h];
        float r2 = reach * reach;
        for (int b = 0; b < h; b++) for (int a = 0; a < w; a++)
        {
            float cx = x0 + (a + 0.5f) * cell, cz = z0 + (b + 0.5f) * cell, best = float.MaxValue; int bi = -1;
            for (int i = 0; i < pts.Count; i++)
            {
                float dx = pts[i].x - cx, dz = pts[i].z - cz, d = dx * dx + dz * dz;
                if (d < best) { best = d; bi = i; }
            }
            g[b * w + a] = best <= r2 ? bi : -1;
        }
        return g;
    }
}

// import rules for Assets/Ambience/Audio (see CampsiteAmbience.ApplyImport)
public class AmbienceImport : AssetPostprocessor
{
    void OnPreprocessAudio()
    {
        if (!assetPath.Contains("/Ambience/Audio/")) return;
        CampsiteAmbience.ApplyImport((AudioImporter)assetImporter, assetPath);
    }
}
