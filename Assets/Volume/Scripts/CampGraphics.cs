using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDK3.Rendering;
using VRC.SDKBase;

// Each player's own graphics settings (Cor 12-07: "make post processing its own toggle, then have a Balanced,
// performance and ... mode"). One in the scene (VolumeKit/CampGraphics, board VolumeKit/GraphicsBoard, made by
// R10Graphics). Local only: nothing is synced, every player sees their own choice; saved in PlayerData
// ("camp.gfx": mode, post) and put back on join.
//  Full         the world as built
//  Balanced     ground cover, rocks and logs (the Foliage layer) drawn to 70 m only (the fog hides most past that)
//  Performance  the Foliage layer to 35 m, lighter rain (12-08: Cor wants rain kept), no volumetric fog
//  Performance swaps the volumetric fog for Unity's own exponential fog (per pixel in each material, no depth pass), in
//  the volumetric fog's current colour (Cor 12-07); CampsiteWrapper sets its density from the eye (lake basin, edges)
//  Balanced also thickens the fog 1.5x (hides the cut-off); the foliage breeze (_UdonCampWind) runs in every mode
//  Post-processing on / off: the global post-processing volumes (ambient occlusion, bloom, colour grading)
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CampGraphics : UdonSharpBehaviour
{
    public const string SaveKey = "camp.gfx";
    public const int Full = 0, Balanced = 1, Performance = 2;
    public int foliageLayer = 23;
    public float balancedFoliage = 80f, performanceFoliage = 60f;   // 12-07: under ~3% shows through the fog at the cut (Cor: hide the pop-in)
    // 12-07 (Cor: the bus area stays heavy on Balanced): trees (their own layer, R10TreeLayer) stop being drawn this far
    // out; inside Balanced's thicker fog nothing is visible that far anyway
    public int treeLayer = 24;
    public float balancedTrees = 110f, performanceTrees = 150f;

    public GameObject[] post;          // global post-processing volumes
    public GameObject[] rain;          // rain managers and their objects
    public GameObject[] fog;           // the volumetric fog manager
    // 12-07 (Cor: "make the fog heavier for balanced to hide the pop in more"): Balanced thickens the fog by this much
    public UdonSharpBehaviour fogManager;
    public CampLights lights;
    public CampsiteWrapper wrapper;   // 12-11: drives Performance's fog density (lake basin, wrap edges) and the edge fog
    public float balancedFog = 1.5f;
    public float performanceFogDensity = 0.06f;
    // 12-07 (Cor picked all five): Balanced (and Performance) also
    public int itemLayer = 13;                           // loose items and props (Pickup layer) drawn only this close
    public float balancedItems = 50f, performanceItems = 40f;
    public float balancedFroxels = 0.35f, balancedFogLights = 15f;   // volumetric fog resolution, its lantern-glow range
    public float balancedRain = 0.6f;                   // rain (drops, splashes, its sound) times this
    public float performanceRain = 0.5f;                // 12-08 (Cor: keep rain on in Performance): the same, lighter
    public Light sun;                                   // its shadows off
    public GameObject[] aoVolume;                       // the ambient occlusion's own volume (bloom etc. stay)
    // 12-07 VR GPU: Light Volumes lights reach until they fall below the manager's cutoff (Full 0.05: lamps ~200 m, so every
    // pixel near camp takes up to 12 lights). Balanced/Performance raise the cutoff (shorter reach, fewer lights per pixel);
    // the green light grows its source size by the same factor so its reach, and its look from across the lake, hold.
    public VRCLightVolumes.LightVolumeManager lvManager;
    public float balancedLightCutoff = 0.1f, performanceLightCutoff = 0.2f;
    float baseCutoff = -1f; float[] baseSizes;
    float baseFroxels = -1f, baseFogLights = -1f; LightShadows baseShadows; bool sunRead;   // Unity exponential fog, about the volumetric bottom layer's
    float baseBottom = -1f;
    // 12-08 (Cor: "far fern change is fine for balanced"): the ForestFloor fern clumps' far level (R11FarFerns). Full draws
    // the clump's own far mesh there, as before; Balanced and Performance draw the one with every other frond (grown to the
    // same leaf area). Filled by R11FarFernModes; index i of each array is the same fern.
    public MeshFilter[] farFerns;
    public Mesh[] farFernFull, farFernThin;
    int fernState = -1;

    [Header("Board")]
    public Image[] modePills;          // index = mode
    public Text[] modeTexts;
    public Image postPill;
    public Text postText;
    public Color onColor = Color.green, offColor = Color.gray, onInk = Color.white, offInk = Color.white;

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
            d[foliageLayer] = mode == Full ? 0f : (mode == Balanced ? balancedFoliage : performanceFoliage);
            d[treeLayer] = mode == Full ? 0f : (mode == Balanced ? balancedTrees : performanceTrees);
            d[itemLayer] = mode == Full ? 0f : (mode == Balanced ? balancedItems : performanceItems);
            cam.LayerCullDistances = d;
        }
        FogScale(mode == Balanced ? balancedFog : 1f);
        if (fogManager != null)
        {
            if (baseFroxels < 0f) { object a = fogManager.GetProgramVariable("FroxelsPerDegree"); object b = fogManager.GetProgramVariable("LightRenderDistance"); baseFroxels = a != null ? (float)a : 0.5f; baseFogLights = b != null ? (float)b : 25f; }
            fogManager.SetProgramVariable("FroxelsPerDegree", mode == Full ? baseFroxels : balancedFroxels);
            fogManager.SetProgramVariable("LightRenderDistance", mode == Full ? baseFogLights : balancedFogLights);
            fogManager.SendCustomEvent("MarkFogSettingsDirty");
        }
        if (lights != null) lights.SetRainScale(mode == Full ? 1f : mode == Balanced ? balancedRain : performanceRain);
        LightReach();
        if (sun != null)
        {
            if (!sunRead) { sunRead = true; baseShadows = sun.shadows; }
            sun.shadows = mode == Full ? baseShadows : LightShadows.None;
        }
        int fs = mode == Full ? 0 : 1;
        if (fs != fernState && farFerns != null && farFernFull != null && farFernThin != null)
        {
            fernState = fs;
            Mesh[] src = fs == 0 ? farFernFull : farFernThin;
            int n = Mathf.Min(farFerns.Length, src.Length);
            for (int i = 0; i < n; i++) { MeshFilter f = farFerns[i]; if (f != null) f.sharedMesh = src[i]; }
        }
        VRCShader.SetGlobalFloat(VRCShader.PropertyToID("_UdonCampWind"), 1f);   // 12-08: the foliage breeze in every mode (vertex-only, cheap)
        bool weather = mode != Performance;
        // Performance: Unity's fog in place of the volumetric one, and no depth texture for it
        if (!weather && fogManager != null)
        {
            object bc = fogManager.GetProgramVariable("BottomColor");
            if (bc != null) RenderSettings.fogColor = (Color)bc;
        }
        RenderSettings.fogMode = FogMode.Exponential;
        RenderSettings.fogDensity = performanceFogDensity;
        RenderSettings.fog = !weather;
        if (wrapper != null) { wrapper.performance = !weather; wrapper.perfBase = performanceFogDensity; wrapper._Snap(); }
        if (!weather && cam != null) cam.DepthTextureMode = DepthTextureMode.None;
        Show(rain, true);   // 12-08: rain in every mode (its drops need no depth texture)
        Show(fog, weather);
        Show(post, postOn);
        Show(aoVolume, postOn && mode == Full);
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
