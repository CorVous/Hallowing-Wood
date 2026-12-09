using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;

// Footsteps kit (Assets/Foley): a FootstepPlayer with a baked 2 m surface map and a pool of 3D sources.
// Sounds: Benjamin Kirk, Forest Floor Foley Vol. 1 - free to use, NOT redistributable, so Assets/Foley/Audio is
// gitignored and filled by Campsite/tools/foley_fetch.py (from the LAN mirror). Without the audio the kit is skipped
// with a warning, so a fresh clone still builds.
public static class CampsiteFoley
{
    const string Dir = "Assets/Foley/";
    const string AudioDir = Dir + "Audio/";
    const string Program = "FootstepPlayer";
    const string RootName = "Footsteps";
    const float Cell = 2f;
    const int PoolSize = 10;

    public static bool ApplyImport(AudioImporter a)
    {
        bool dirty = false;
        if (!a.forceToMono) { a.forceToMono = true; dirty = true; }
        var s = a.defaultSampleSettings;
        if (s.loadType != AudioClipLoadType.DecompressOnLoad || s.compressionFormat != AudioCompressionFormat.Vorbis || Mathf.Abs(s.quality - 0.4f) > 0.001f)
        {
            s.loadType = AudioClipLoadType.DecompressOnLoad;   // short one-shots: decoded once, no per-play decode
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.quality = 0.4f;
            s.preloadAudioData = true;
            s.sampleRateSetting = AudioSampleRateSetting.OverrideSampleRate;
            s.sampleRateOverride = 32000;
            a.defaultSampleSettings = s;
            dirty = true;
        }
        return dirty;
    }

    static AudioClip[] Clips(string surface)
    {
        var list = AssetDatabase.FindAssets("step_" + surface + "_ t:AudioClip", new[] { AudioDir.TrimEnd('/') })
            .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p).ToList();
        foreach (var p in list) if (AssetImporter.GetAtPath(p) is AudioImporter imp && ApplyImport(imp)) imp.SaveAndReimport();
        return list.Select(AssetDatabase.LoadAssetAtPath<AudioClip>).Where(c => c != null).ToArray();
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

    static AudioSource Source(Transform parent, string name)
    {
        var g = new GameObject(name); g.transform.SetParent(parent, false);
        var a = g.AddComponent<AudioSource>();
        a.playOnAwake = false; a.loop = false; a.priority = 160; a.dopplerLevel = 0f;
        a.spatialBlend = 1f; a.minDistance = 1.5f; a.maxDistance = 20f; a.rolloffMode = AudioRolloffMode.Logarithmic;
        var sp = g.AddComponent<VRCSpatialAudioSource>();
        sp.EnableSpatialization = true; sp.Gain = 0f; sp.Near = 1.5f; sp.Far = 20f; sp.VolumetricRadius = 0f;
        sp.UseAudioSourceVolumeCurve = false;
        return a;
    }

    // The upload scene without a full re-export: the kit is added (or replaced) and the scene saved, so CampTour,
    // spawns and the VRCWorld blueprintId stay as they are. -executeMethod CampsiteFoley.AddToUploadScene
    public static void AddToUploadScene()
    {
        var scene = EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity", OpenSceneMode.Single);
        Setup();
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log("[Foley] saved into " + scene.path);
    }

    [MenuItem("Campsite/Foley/Set up footsteps in open scene")]
    public static void Setup()
    {
        var scene = EditorSceneManager.GetActiveScene();
        foreach (var old in scene.GetRootGameObjects().Where(g => g.name == RootName).ToArray()) Object.DestroyImmediate(old);
        var forest = Clips("forest");
        if (forest.Length == 0) { Debug.LogWarning("[Foley] no footstep audio in " + AudioDir + " (run Campsite/tools/foley_fetch.py); footsteps skipped"); return; }
        ProgramAssets();

        var terrain = Object.FindObjectsOfType<Terrain>().OrderByDescending(t => t.terrainData.size.x).FirstOrDefault();
        if (terrain == null) { Debug.LogWarning("[Foley] no terrain; footsteps skipped"); return; }
        var td = terrain.terrainData;
        Vector3 o = terrain.transform.position, size = td.size;
        int w = Mathf.CeilToInt(size.x / Cell), h = Mathf.CeilToInt(size.z / Cell);
        int ar = td.alphamapResolution;
        var alpha = td.GetAlphamaps(0, 0, ar, ar);
        int layers = td.alphamapLayers;
        int trailLayer = -1, mossLayer = -1;
        for (int i = 0; i < layers; i++)
        {
            string n = td.terrainLayers[i] ? td.terrainLayers[i].name : "";
            if (n.Contains("trail")) trailLayer = i;
            if (n.Contains("moss")) mossLayer = i;
        }
        var map = new byte[w * h];
        var counts = new int[6];
        for (int b = 0; b < h; b++) for (int a = 0; a < w; a++)
        {
            float x = o.x + (a + 0.5f) * Cell, z = o.z + (b + 0.5f) * Cell;
            byte s = (byte)FootstepPlayer.Forest;
            int ai = Mathf.Clamp((int)((x - o.x) / size.x * ar), 0, ar - 1), aj = Mathf.Clamp((int)((z - o.z) / size.z * ar), 0, ar - 1);
            int best = 0; float bw = -1;
            for (int l = 0; l < layers; l++) if (alpha[aj, ai, l] > bw) { bw = alpha[aj, ai, l]; best = l; }
            if (best == trailLayer) s = (byte)FootstepPlayer.Trail;
            else if (mossLayer >= 0 && alpha[aj, ai, mossLayer] > 0.8f) s = (byte)FootstepPlayer.Grass;   // deep moss only: the soft grass takes
            if (CampsiteRoads.Edge(x, z) < 0f) s = (byte)FootstepPlayer.Gravel;
            if (CampsiteLayout.LakeE(x, z) < 0.99f || CampsiteLayout.River.Dist(x, z) < CampsiteLayout.RiverHalfWidth - 0.5f) s = (byte)FootstepPlayer.None;
            map[b * w + a] = s;
            counts[s == FootstepPlayer.None ? 5 : s]++;
        }

        var root = new GameObject(RootName).transform;
        var pool = new AudioSource[PoolSize];
        for (int i = 0; i < PoolSize; i++) pool[i] = Source(root, "Step_" + i);
        var fp = root.gameObject.AddUdonSharpComponent<FootstepPlayer>();
        fp.surface = map; fp.gridX = o.x; fp.gridZ = o.z; fp.cell = Cell; fp.gridW = w; fp.gridH = h;
        fp.terrainCollider = terrain.GetComponent<TerrainCollider>();
        fp.forest = forest; fp.trail = Clips("trail"); fp.gravel = Clips("gravel"); fp.grass = Clips("grass");
        fp.wood = Clips("wood"); fp.pinecone = Clips("cone");
        fp.pool = pool;
        UdonSharpEditorUtility.CopyProxyToUdon(fp);
        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log($"[Foley] footsteps: map {w}x{h} at {Cell} m, cells forest {counts[0]} trail {counts[1]} gravel {counts[2]} " +
                  $"moss {counts[3]} water {counts[5]}; clips forest {fp.forest.Length} trail {fp.trail.Length} gravel {fp.gravel.Length} " +
                  $"grass {fp.grass.Length} wood {fp.wood.Length} cone {fp.pinecone.Length}; terrain collider {(fp.terrainCollider ? "yes" : "NO")}");
    }
}

public class FoleyAudioImport : AssetPostprocessor
{
    void OnPreprocessAudio()
    {
        if (!assetPath.Contains("/Foley/Audio/")) return;
        CampsiteFoley.ApplyImport((AudioImporter)assetImporter);
    }
}
