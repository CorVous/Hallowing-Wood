using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Components;

// Swimming in the lake (Cor 12-02). CampsiteSwim.Setup() builds the "Swim" root in the open scene, replacing an older
// one: the SwimPlayer behaviour (Assets/Swim/Scripts) with the lake's water depth baked on a 1.5 m grid, the
// underwater screen effect, the swim sounds. It also turns the lake's Mochie water double-sided so its surface shows
// from below. Called from CampsiteVRC.ExportLocalTest after CampsiteAmbience.Setup(). Menu: Campsite/Swim/Set up in open scene.
//
// Underwater look: Mochie's own "Underwater Visuals" shader (in the Mochie package already in the project, MIT): screen
// tint, depth fog, a light blur, caustics on everything under the water (it skips the water surface by Mochie's
// stencil). It reuses the caustics array the lake water already loads, so it adds no texture memory. PC only: the
// shader draws nothing on Quest/Android.
// Sounds: Assets/Swim/Audio, cut from Freesound CC0 recordings (Assets/Swim/CREDITS.md).
public static class CampsiteSwim
{
    const string Dir = "Assets/Swim/";
    const string AudioDir = Dir + "Audio/";
    const string Program = "SwimPlayer";
    const string RootName = "Swim";
    const float Cell = 1.5f;
    const string MochieMat = "Assets/Mochie/Unity/Prefabs/Materials/Underwater Mat.mat";
    const string LakeMat = "Assets/Campsite/Generated/water_lake.mat";

    // the lake's underwater colour: a dark green-brown PNW lake, matched to the lake water's own depth fog
    static readonly Color FogTint = new Color(0.05f, 0.10f, 0.085f, 1f);
    static readonly Color ScreenTint = new Color(0.78f, 0.92f, 0.86f, 1f);

    public static bool ApplyImport(AudioImporter a, string path)
    {
        bool dirty = false;
        if (!a.forceToMono) { a.forceToMono = true; dirty = true; }
        if (!a.loadInBackground) { a.loadInBackground = true; dirty = true; }
        var s = a.defaultSampleSettings;
        if (s.loadType != AudioClipLoadType.CompressedInMemory || s.compressionFormat != AudioCompressionFormat.Vorbis || Mathf.Abs(s.quality - 0.45f) > 0.001f || !s.preloadAudioData)
        {
            s.loadType = AudioClipLoadType.CompressedInMemory;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.quality = 0.45f;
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
        if (c == null) Debug.LogWarning("[Swim] missing " + path);
        return c;
    }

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

    static AudioSource Source(Transform parent, string name, AudioClip clip, bool loop, float volume, bool threeD, float min, float max)
    {
        var g = new GameObject(name); g.transform.SetParent(parent, false);
        var a = g.AddComponent<AudioSource>();
        a.clip = clip; a.loop = loop; a.playOnAwake = false; a.volume = volume; a.priority = 120;
        a.dopplerLevel = 0f;
        a.spatialBlend = threeD ? 1f : 0f;
        if (threeD) { a.minDistance = min; a.maxDistance = max; a.rolloffMode = AudioRolloffMode.Logarithmic; }
        var sp = g.AddComponent<VRCSpatialAudioSource>();
        sp.EnableSpatialization = threeD;
        sp.Gain = 0f;
        sp.Near = threeD ? min : 0f;
        sp.Far = threeD ? max : 40f;
        sp.VolumetricRadius = 0f;
        sp.UseAudioSourceVolumeCurve = !threeD;
        return a;
    }

    static Material UnderwaterMaterial()
    {
        string path = Dir + "Generated/underwater.mat";
        if (!AssetDatabase.IsValidFolder(Dir + "Generated")) AssetDatabase.CreateFolder(Dir.TrimEnd('/'), "Generated");
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            if (!AssetDatabase.CopyAsset(MochieMat, path)) { m = new Material(Shader.Find("Mochie/Underwater Visuals")); AssetDatabase.CreateAsset(m, path); }
            m = AssetDatabase.LoadAssetAtPath<Material>(path);
        }
        m.shader = Shader.Find("Mochie/Underwater Visuals");
        const string T = "Assets/Mochie/Unity/Textures/";
        m.SetTexture("_CausticsTexArray", AssetDatabase.LoadAssetAtPath<Texture2DArray>(T + "Caustics Array.asset"));   // shared with the lake water
        m.SetTexture("_CausticsDistortionTex", AssetDatabase.LoadAssetAtPath<Texture2D>(T + "Normal 3.png"));
        m.SetInt("_RenderMode", 0);
        m.SetInt("_DoFToggle", 1); m.SetInt("_DepthToggle", 1); m.SetInt("_HQBlur", 0);
        m.SetFloat("_BlurStr", 1.0f); m.SetFloat("_Radius", 1.5f); m.SetFloat("_Fade", 1.25f);
        m.SetColor("_Color", ScreenTint);
        m.SetInt("_CausticsToggle", 1); m.SetInt("_CausticsMode", 2);
        m.SetFloat("_CausticsOpacity", 0.35f); m.SetFloat("_CausticsScale", 8f);
        m.SetFloat("_CausticsRange", 10f); m.SetFloat("_CausticsFade", 8f);
        m.SetInt("_CausticsRotateWithLight", 1);
        m.SetColor("_CausticsColor", new Color(0.85f, 0.95f, 0.8f, 1f));
        m.SetInt("_FogToggle", 1); m.SetColor("_FogTint", FogTint);
        m.SetFloat("_FogOpacity", 0.9f); m.SetFloat("_FogRadius", 2.5f); m.SetFloat("_FogFade", 6f);
        // what Mochie's inspector does on save (UnderwaterEditor.ApplyMaterialSettings + the [Toggle] keywords)
        foreach (var k in new[] { "DOF_ENABLED", "DEPTH_ENABLED", "CAUSTICS_ENABLED", "FOG_ENABLED", "_CAUSTICS_FLIPBOOK_ON" }) m.EnableKeyword(k);
        foreach (var k in new[] { "HIGH_QUALITY_BLUR", "_CAUSTICS_VORONOI_ON", "_CAUSTICS_TEXTURE_ON" }) m.DisableKeyword(k);
        m.SetShaderPassEnabled("Always", true);
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    // batch: add (or redo) the swim kit in the saved upload scene without a full re-export, so its other contents
    // and the VRCWorld blueprintId stay as they are. -executeMethod CampsiteSwim.AddToUploadScene
    public static void AddToUploadScene()
    {
        var scene = EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity", OpenSceneMode.Single);
        Setup();
        Muffle();
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log("[Swim] saved into " + scene.path);
    }

    // Under-water muffle (Cor 12-02): every AudioSource in the scene except the water's own (river, lake lapping) and the
    // swim kit's gets a low-pass filter and a reverb filter used only as a gain (room/reflections/reverb off, dry level
    // set by SwimPlayer), both disabled, so above the water they cost nothing. Run after every kit is in (the lights kit
    // arrives by its own sceneSaving hook): CampsiteVRC.ExportLocalTest calls it next to CampsiteInteract.Apply().
    // Idempotent. Menu: Campsite/Swim/Muffle sources in open scene.
    [MenuItem("Campsite/Swim/Muffle sources in open scene")]
    public static void Muffle()
    {
        var sp = Object.FindObjectsOfType<SwimPlayer>(true).FirstOrDefault();
        if (sp == null) { Debug.LogWarning("[Swim] muffle: no SwimPlayer in the scene (run Setup first)"); return; }
        var lows = new System.Collections.Generic.List<AudioLowPassFilter>();
        var ducks = new System.Collections.Generic.List<AudioReverbFilter>();
        int water = 0;
        foreach (var a in Object.FindObjectsOfType<AudioSource>(true))
        {
            var g = a.gameObject;
            if (g.transform.root == sp.transform.root) continue;          // the swim kit's own sounds
            if (IsWater(g.transform)) { water++; continue; }
            var lp = g.GetComponent<AudioLowPassFilter>(); if (lp == null) lp = g.AddComponent<AudioLowPassFilter>();
            lp.cutoffFrequency = 650f; lp.lowpassResonanceQ = 1f; lp.enabled = false;
            var rv = g.GetComponent<AudioReverbFilter>(); if (rv == null) rv = g.AddComponent<AudioReverbFilter>();
            rv.reverbPreset = AudioReverbPreset.User;
            rv.room = -10000f; rv.roomHF = -10000f; rv.roomLF = 0f; rv.reflectionsLevel = -10000f; rv.reverbLevel = -10000f;
            rv.dryLevel = -900f; rv.enabled = false;
            lows.Add(lp); ducks.Add(rv);
        }
        sp.muffleLowPass = lows.ToArray(); sp.muffleDuck = ducks.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(sp);
        EditorSceneManager.MarkSceneDirty(sp.gameObject.scene);
        Debug.Log($"[Swim] muffle: {lows.Count} sources get an under-water low-pass and duck, {water} water sources left clear");
    }

    // the river and the lake lapping (Assets/Ambience) stay clear under water
    static bool IsWater(Transform t)
    {
        for (; t != null; t = t.parent)
        {
            var n = t.name;
            if (n == "River" || n.StartsWith("River_") || n == "LakeLapping") return true;
        }
        return false;
    }

    [MenuItem("Campsite/Swim/Set up in open scene")]
    public static void Setup()
    {
        ProgramAssets();
        var scene = EditorSceneManager.GetActiveScene();
        foreach (var old in scene.GetRootGameObjects().Where(g => g.name == RootName).ToArray()) Object.DestroyImmediate(old);
        var root = new GameObject(RootName).transform;

        // ---- the lake's depth on a grid, cropped to the water ------------------------------------------------------
        float L = CampsiteBuild.LakeLevel;
        var lc = CampsiteLayout.LakeCenter;
        const float span = 160f;
        int ns = Mathf.CeilToInt(2 * span / Cell) + 1;
        var full = new float[ns, ns];
        int a0 = ns, a1 = -1, b0 = ns, b1 = -1;
        for (int a = 0; a < ns; a++) for (int b = 0; b < ns; b++)
        {
            float x = lc.x - span + a * Cell, z = lc.y - span + b * Cell;
            if (CampsiteLayout.LakeE(x, z) >= 1.15f) continue;   // past the water sheet
            float d = L - CampsiteBuild.GroundY(x, z);
            if (d <= 0f) continue;
            full[a, b] = d;
            a0 = Mathf.Min(a0, a); a1 = Mathf.Max(a1, a); b0 = Mathf.Min(b0, b); b1 = Mathf.Max(b1, b);
        }
        if (a1 < 0) { Debug.LogError("[Swim] no lake water found"); return; }
        a0 = Mathf.Max(0, a0 - 2); b0 = Mathf.Max(0, b0 - 2); a1 = Mathf.Min(ns - 1, a1 + 2); b1 = Mathf.Min(ns - 1, b1 + 2);
        int w = a1 - a0 + 1, h = b1 - b0 + 1;
        var depth = new float[w * h];
        float maxD = 0f; int swimCells = 0, wadeCells = 0;
        for (int b = 0; b < h; b++) for (int a = 0; a < w; a++)
        {
            float d = full[a0 + a, b0 + b];
            depth[b * w + a] = Mathf.Round(d * 100f) / 100f;
            maxD = Mathf.Max(maxD, d);
            if (d > 1.1f) swimCells++; else if (d > 0f) wadeCells++;
        }

        // ---- underwater screen effect: Mochie's cube, drawn around the camera (its vertex shader places it) -------
        var fx = new GameObject("UnderwaterFx") { layer = 4 }; fx.transform.SetParent(root, false);
        fx.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        var fr = fx.AddComponent<MeshRenderer>();
        fr.sharedMaterial = UnderwaterMaterial();
        fr.shadowCastingMode = ShadowCastingMode.Off; fr.receiveShadows = false;
        fr.lightProbeUsage = LightProbeUsage.Off; fr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        fx.transform.localScale = Vector3.one * 50f;   // as Mochie's prefab: big enough never to be culled
        fx.SetActive(false);

        // ---- sounds --------------------------------------------------------------------------------------------
        var snd = new GameObject("Sounds").transform; snd.SetParent(root, false);
        var under = Source(snd, "UnderwaterLoop", Clip("underwater_loop"), true, 0f, false, 0, 0);
        var swim = Source(snd, "SwimLoop", Clip("swim_loop"), true, 0f, false, 0, 0);
        var pool = new[] { Source(snd, "Splash_0", null, false, 1f, true, 2f, 35f), Source(snd, "Splash_1", null, false, 1f, true, 2f, 35f),
                           Source(snd, "Splash_2", null, false, 1f, true, 2f, 35f) };

        // ---- the behaviour -------------------------------------------------------------------------------------
        var sp = root.gameObject.AddUdonSharpComponent<SwimPlayer>();
        sp.waterLevel = L;
        sp.depth = depth; sp.gridX = lc.x - span + a0 * Cell; sp.gridZ = lc.y - span + b0 * Cell; sp.cell = Cell; sp.gridW = w; sp.gridH = h;
        sp.underwaterFx = fx; sp.underwaterLoop = under; sp.swimLoop = swim;
        sp.splashPool = pool;
        sp.splashIn = new[] { Clip("splash_in_1"), Clip("splash_in_2"), Clip("splash_in_3") }.Where(c => c != null).ToArray();
        sp.splashOut = Clip("splash_out");
        UdonSharpEditorUtility.CopyProxyToUdon(sp);

        // ---- the lake's water surface, seen from below --------------------------------------------------------------
        var lake = AssetDatabase.LoadAssetAtPath<Material>(LakeMat);
        if (lake != null && lake.HasProperty("_CullMode")) { lake.SetInt("_CullMode", (int)CullMode.Off); EditorUtility.SetDirty(lake); }
        else Debug.LogWarning("[Swim] lake water material not found: " + LakeMat);

        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log($"[Swim] set up: water level {L:F3}, depth grid {w}x{h} at {Cell} m ({w * h} floats), {swimCells} swim cells (>1.1 m), " +
                  $"{wadeCells} wading cells, deepest {maxD:F2} m, {sp.splashIn.Length} splash-ins, lake water double-sided {(lake != null ? "yes" : "NO")}");
    }
}

// import rules for Assets/Swim/Audio (see CampsiteSwim.ApplyImport)
public class SwimAudioImport : AssetPostprocessor
{
    void OnPreprocessAudio()
    {
        if (!assetPath.Contains("/Swim/Audio/")) return;
        CampsiteSwim.ApplyImport((AudioImporter)assetImporter, assetPath);
    }
}
