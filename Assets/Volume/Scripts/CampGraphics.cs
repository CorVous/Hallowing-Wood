using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDK3.Rendering;
using VRC.SDKBase;

// Each player's own graphics settings, local only, saved in PlayerData ("camp.gfx": mode, post) and restored on join.
//  Full         the world as built
//  Balanced     shorter cull distances for foliage, trees and items, fog 1.5x, lighter volumetric fog and rain
//  Performance  shorter still, Unity's exponential fog (driven by CampsiteWrapper) in place of the volumetric one
//  Balanced and Performance also drop sun shadows, shorten Light Volumes reach and use thinner far ferns.
//  Post-processing on / off: the global post-processing volumes
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CampGraphics : UdonSharpBehaviour
{
    public const string SaveKey = "camp.gfx";
    public const int Full = 0, Balanced = 1, Performance = 2;
    public int foliageLayer = 23;
    public float balancedFoliage = 80f, performanceFoliage = 60f;
    public int treeLayer = 24;
    public float balancedTrees = 110f, performanceTrees = 150f;

    public GameObject[] post;          // global post-processing volumes
    public GameObject[] rain;          // rain managers and their objects
    public GameObject[] fog;           // the volumetric fog manager
    public UdonSharpBehaviour fogManager;
    public CampLights lights;
    public CampsiteWrapper wrapper;   // drives Performance's fog density (lake basin, wrap edges) and the edge fog
    public float balancedFog = 1.5f;                     // Balanced thickens the fog by this much
    public float performanceFogDensity = 0.06f;
    public int itemLayer = 13;                           // loose items and props (Pickup layer) drawn only this close
    public float balancedItems = 50f, performanceItems = 40f;
    public float balancedFroxels = 0.35f, balancedFogLights = 15f;   // volumetric fog resolution, its lantern-glow range
    public float balancedRain = 0.6f;                   // rain (drops, splashes, its sound) times this
    public float performanceRain = 0.5f;
    public Light sun;                                   // its shadows off
    public GameObject[] aoVolume;                       // the ambient occlusion's own volume (bloom etc. stay)
    // Balanced/Performance raise the Light Volumes cutoff (shorter reach, fewer lights per pixel); always-on lights grow
    // their source size by the same factor so their reach holds.
    public VRCLightVolumes.LightVolumeManager lvManager;
    public float balancedLightCutoff = 0.1f, performanceLightCutoff = 0.2f;
    float baseCutoff = -1f; float[] baseSizes;
    float baseFroxels = -1f, baseFogLights = -1f; LightShadows baseShadows; bool sunRead;
    float baseBottom = -1f;
    // the fern clumps' far LOD meshes: Full draws its own, Balanced and Performance a thinner one (index i: the same fern)
    public MeshFilter[] farFerns;
    public Mesh[] farFernFull, farFernThin;
    int fernState = -1;
    // 12-20: the terrain's small ground plants cost 0.7 to 1.1 ms and Udon cannot set a terrain's detail distance.
    // So there are two terrain drawers over the same terrain data: the full one, and a lite one whose own detail
    // distance is set in the scene. Balanced and Performance switch to the lite one. The ground's collider sits on
    // a third object (TerrainGround) that is always on.
    public GameObject terrainFull, terrainLite;

    [Header("Board")]
    public Image[] modePills;          // index = mode
    public Text[] modeTexts;
    public Image postPill;
    public Text postText;
    public Color onColor = Color.green, offColor = Color.gray, onInk = Color.white, offInk = Color.white;

    const float BalFoliage = 30f, BalTrees = 45f, BalItems = 15f, BalFar = 60f, PerfTrees = 45f, FullItems = 20f, FullFog = 1.5f;
    // 12-20 Cor: Performance aims at 4 ms in the editor. Nearer than Balanced (0.5 to 0.65 ms at spawn and the camp),
    // and the rain keeps its drops but drops the ripple and splash captures (0.15 ms).
    const float PerfFoliage = 24f, PerfFar = 45f, PerfItems = 12f;   // Performance: its plain fog (density 0.06) leaves under 3% at 60 m
    int mode = Full; bool postOn = true, restored;

    void Start() { Apply(); }

    public void _Full() { Set(Full); }
    public void _Balanced() { Set(Balanced); }
    public void _Performance() { Set(Performance); }
    public void _Post() { postOn = !postOn; Apply(); Save(); }

    void Set(int m) { mode = m; Apply(); Save(); }

    void LightReach()
    {
        if (lvManager == null) { GameObject g = GameObject.Find("Light Volume Manager"); if (g != null) lvManager = g.GetComponent<VRCLightVolumes.LightVolumeManager>(); }
        if (lvManager == null) return;
        if (baseCutoff < 0f) baseCutoff = lvManager.LightsBrightnessCutoff;
        float cut = mode == Full ? baseCutoff : (mode == Balanced ? balancedLightCutoff : performanceLightCutoff);
        float k = cut / baseCutoff;
        if (lights != null && lights.lights != null && lights.alwaysOn != null)
        {
            if (baseSizes == null) { baseSizes = new float[lights.lights.Length]; for (int i = 0; i < baseSizes.Length; i++) baseSizes[i] = lights.lights[i] != null ? lights.lights[i].LightSourceSize : 0f; }
            for (int i = 0; i < lights.lights.Length && i < lights.alwaysOn.Length; i++)
                if (lights.alwaysOn[i] && lights.lights[i] != null) lights.lights[i].SetLightSourceSize(baseSizes[i] * k);
        }
        if (lvManager.LightsBrightnessCutoff != cut) { lvManager.LightsBrightnessCutoff = cut; lvManager.RequestUpdateVolumes(); }
    }

    void Apply()
    {
        VRCCameraSettings cam = VRCCameraSettings.ScreenCamera;
        if (cam != null)
        {
            float[] d = cam.LayerCullDistances;
            if (d == null || d.Length < 32) d = new float[32];
            // 12-20: Balanced draws much nearer (Cor: 5 ms in Balanced, visual cuts allowed). Its thicker fog hides the
            // cut: pictures at 6 spots showed no visible difference from the old 80 / 110 / 50 m. Constants, so the
            // scene's saved balancedFoliage / balancedTrees / balancedItems no longer apply.
            // 12-20 Cor: Full fog is now as thick as in Balanced, so Full takes the same limits (items a little
            // farther). Lantern and lamp meshes sit on their own layer (25, Lights) that no mode limits.
            d[foliageLayer] = mode == Performance ? PerfFoliage : BalFoliage;
            d[treeLayer] = mode == Performance ? PerfTrees : BalTrees;
            d[itemLayer] = mode == Full ? FullItems : (mode == Balanced ? BalItems : PerfItems);
            d[25] = 0f;
            // 12-20: roads, wood piles, camp kit and boulders sit on layers with no limit, so about 430 of them were drawn
            // 110 to 190 m away inside Balanced's fog (1.6 ms at the second bridge). Terrain, water and the fog volume
            // are not affected by this (checked in pictures).
            float far = mode == Performance ? PerfFar : BalFar;
            d[0] = far; d[11] = far; d[17] = far;
            cam.LayerCullDistances = d;
        }
        FogScale(mode == Balanced ? balancedFog : (mode == Full ? FullFog : 1f));
        if (fogManager != null)
        {
            if (baseFroxels < 0f) { object a = fogManager.GetProgramVariable("FroxelsPerDegree"); object b = fogManager.GetProgramVariable("LightRenderDistance"); baseFroxels = a != null ? (float)a : 0.5f; baseFogLights = b != null ? (float)b : 25f; }
            fogManager.SetProgramVariable("FroxelsPerDegree", mode == Full ? baseFroxels : balancedFroxels);
            fogManager.SetProgramVariable("LightRenderDistance", mode == Full ? baseFogLights : balancedFogLights);
            fogManager.SendCustomEvent("MarkFogSettingsDirty");
        }
        if (lights != null) lights.SetRainCaptures(mode != Performance);
        if (lights != null) lights.SetRainScale(mode == Full ? 1f : mode == Balanced ? balancedRain : performanceRain);
        LightReach();
        if (sun != null)
        {
            if (!sunRead) { sunRead = true; baseShadows = sun.shadows; }
            sun.shadows = mode == Full ? baseShadows : LightShadows.None;
        }
        if (terrainFull != null && terrainLite != null)
        {
            bool lite = mode != Full;
            if (terrainLite.activeSelf != lite && lite) terrainLite.SetActive(true);    // the new one on first: never a frame with no ground
            if (terrainFull.activeSelf == lite) terrainFull.SetActive(!lite);
            if (terrainLite.activeSelf != lite) terrainLite.SetActive(lite);
        }
        int fs = mode == Full ? 0 : 1;
        if (fs != fernState && farFerns != null && farFernFull != null && farFernThin != null)
        {
            fernState = fs;
            Mesh[] src = fs == 0 ? farFernFull : farFernThin;
            int n = Mathf.Min(farFerns.Length, src.Length);
            for (int i = 0; i < n; i++) { MeshFilter f = farFerns[i]; if (f != null) f.sharedMesh = src[i]; }
        }
        VRCShader.SetGlobalFloat(VRCShader.PropertyToID("_UdonCampWind"), 1f);   // the foliage breeze, every mode
        bool weather = mode != Performance;
        // Performance: Unity's fog in place of the volumetric one, and no depth texture for it
        if (!weather && fogManager != null)
        {
            object bc = fogManager.GetProgramVariable("BottomColor");
            if (bc != null) RenderSettings.fogColor = wrapper != null ? wrapper._PerfFogColor((Color)bc) : (Color)bc;
        }
        RenderSettings.fogMode = FogMode.ExponentialSquared;   // matched to the volumetric fog, see CampsiteWrapper
        RenderSettings.fogDensity = performanceFogDensity * 0.583f;
        RenderSettings.fog = !weather;
        if (wrapper != null) { wrapper.performance = !weather; wrapper.perfBase = performanceFogDensity; wrapper._Snap(); }
        if (!weather && cam != null) cam.DepthTextureMode = DepthTextureMode.None;
        Show(rain, true);   // rain in every mode (its drops need no depth texture)
        Show(fog, weather);
        Show(post, postOn);
        Show(aoVolume, false);   // 12-20 Cor: no ambient occlusion in any mode (was on in Full with post on)
        for (int i = 0; modePills != null && i < modePills.Length; i++)
        {
            if (modePills[i] != null) modePills[i].color = i == mode ? onColor : offColor;
            if (modeTexts != null && i < modeTexts.Length && modeTexts[i] != null) modeTexts[i].color = i == mode ? onInk : offInk;
        }
        if (postPill != null) postPill.color = postOn ? onColor : offColor;
        if (postText != null) { postText.text = postOn ? "On" : "Off"; postText.color = postOn ? onInk : offInk; }
    }

    // both fog layers: the bottom one from its value at load, the top one through CampLights (it writes it on day / night)
    void FogScale(float s)
    {
        if (fogManager == null) return;
        if (baseBottom < 0f) { object ob = fogManager.GetProgramVariable("BottomDensity"); baseBottom = ob != null ? (float)ob : 0.03f; }
        fogManager.SetProgramVariable("BottomDensity", baseBottom * s);
        if (lights != null) { lights.fogScale = s; object ot = fogManager.GetProgramVariable("TopDensity"); if (ot != null) fogManager.SetProgramVariable("TopDensity", lights.fogTopDensityDay * s); }
        fogManager.SendCustomEvent("MarkFogSettingsDirty");
        if (wrapper != null) wrapper._Refog();
    }

    void Show(GameObject[] gs, bool on)
    {
        if (gs == null) return;
        for (int i = 0; i < gs.Length; i++) if (gs[i] != null && gs[i].activeSelf != on) gs[i].SetActive(on);
    }

    void Save()
    {
        if (!restored) return;
        PlayerData.SetBytes(SaveKey, new byte[] { (byte)mode, (byte)(postOn ? 1 : 0) });
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (player == null || !player.isLocal) return;
        restored = true;
        byte[] b;
        if (!PlayerData.TryGetBytes(player, SaveKey, out b) || b == null || b.Length < 2) return;
        mode = Mathf.Clamp(b[0], 0, 2); postOn = b[1] != 0;
        Apply();
    }
}
