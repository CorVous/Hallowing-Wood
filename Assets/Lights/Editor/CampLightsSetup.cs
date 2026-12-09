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
using VRCLightVolumes;
using Object = UnityEngine.Object;

// Night lights for the campsite world's VRChat export (TestForestVRC.unity), all lit by VRC Light Volumes point
// lights (no Unity realtime lights), with an options board at camp (CampLights + CampUIButton on a flat Unity UI
// canvas, Cor 12-03 #7): day / night and rain on / off (synced), plus teleport buttons to the main spots (Cor 12-02
// walkthrough #11 #12 #13); the lamps are always on (Cor 12-03: no lights switch):
// - street lamps (Poly Haven "Street Lamp 01") along the park and campground roads: shuttle stop, turn-off,
//   registration, Loop A junction, trail crossing, Loop A, vault toilet, walk-in turnaround;
// - hurricane lanterns (Poly Haven "Lantern 01") and wooden lanterns (Poly Haven "Wooden Lantern 01", the tent kit's
//   model) as synced pickups in two VRCObjectPools, handed out by lantern crates (Interact) at the walk-in trailhead
//   and at camp; Use while holding turns a lantern on and off (synced);
// - wooden lanterns standing on the picnic tables near camp, and the tent kit's lantern switched from its Unity
//   point light to a Light Volumes one.
// - the green light on a dock across the lake, hung off a dock pile, always lit (#24), with a soft glow card that
//   fades in with distance (Cor 12-03 #3, Shaders/CampGlowCard.shader);
// - the credits board beside the parked shuttle bus (CampCreditsBoard, Cor 12-03 #5).
// Runs from a sceneSaving hook like the campfire, litter and cooking kits. Flags: -noLights (leave it out),
// -startNight (the world starts at night; default day), -startDry (no rain at the start; default raining). The teleport spots are re-aimed at the other kits by AimTeleports() (also
// a menu item), which ExportLocalTest should call once every kit is in. Models/textures: Campsite/lanterns/tools (copies in Tools~).
public static class CampLightsSetup
{
    const string Dir = "Assets/Lights/", Gen = Dir + "Generated/";
    static readonly string[] Programs = { "CampLights", "CampLantern", "CampLanternCrate", "CampButton", "CampUIButton" };   // CampButton: no longer placed, TentManager still names the type
    const int PickupLayer = 13, Foliage = 23;
    const int HurricaneCount = 6, WoodenCount = 4;
    static readonly Color Warm = new Color(1f, 0.72f, 0.42f), Sodium = new Color(1f, 0.8f, 0.55f);

    // street lamp: post base at 0, bulb at 3.264 m (lights_report.json); hurricane: base at 0, glass centre 0.0955 m
    const float LampBulbY = 3.264f, HurricaneLightY = 0.0955f, HurricaneTop = 0.294f, WoodenLightBelowTop = 0.167f;
    // carried lanterns (Cor 12-02 #15: "push out their light a lot further"): a Light Volumes point light reaches
    // size x sqrt(2 pi intensity) / cutoff, and far off it is intensity x size^2 / d^2. Was 420 / 380 at 3 cm; now
    // 1.5x the intensity (the close-up brightness, "a bit" more) and 4.9 cm (x2.67 size^2): twice the reach.
    // Cor 12-02 (#7/#8): softer up close, further out. Far off a light is intensity x size^2 / d^2 and at its source
    // only its intensity, so each light below is given as its far strength F = I x size^2 and a source size: a bigger
    // size at the same F keeps the far light and drops the peak (I = F / size^2), and the fog glow around the source
    // goes soft instead of a hot point (likely what broke into blocks in the fog next to your head).
    // - carried/table lanterns: F 1.51 / 1.37 -> 3.8 / 3.45 (x2.5) at 0.6 m (was 4.9 cm): peak 630 -> 10.6, at 0.3 m
    //   (by your head) -48 %, at 0.5 m about the same, at 1 m x1.9, at 3 m x2.4; reach (with the cutoff 0.12 -> 0.10)
    //   26 -> 49 m (Cor: "light up from much further away")
    // - street lamps: F 5.2 -> 4.4 ("with the fog it's a tiny bit too bright") at 0.5 m (was 0.1 m): peak 520 -> 17.6,
    //   at the head 1.6 m below the bulb -22 %, the ground below -17 %; reach 48 -> 53 m
    // Cor 12-02 round 3 #10 ("the light influence needs to essentially quadruple", "don't have the lights intensity change
    // at all anymore"): the distance boost is gone (CampLights) and every light's far strength F is x4 with its source
    // size x2, so the peak at the source (I = F / size^2) stays where 12-02 #7 softened it while the light is x4 at a
    // distance (x~7 at mid range, where the reach window (1 - d^2/R^2)^2 opens up too). Reach (R = sqrt(2 pi F) / cutoff)
    // doubles at the same cutoff: lamps 53 -> 105 m, lanterns ~48 -> 95 m, the green light 89 -> 177 m.
    // #13 (spawned and placed lanterns looked different): one lantern light for every lantern, carried, table or tent
    // (was hurricane 3.8 / wooden 3.45 / tent 0.34, the tent 10x dimmer), and one glass glow (LanternGlow).
    const float LanternF = 3.6f * 4f, LanternSize = 1.2f, LanternI = LanternF / (LanternSize * LanternSize);
    const float LampF = 4.4f * 4f, LampSize = 1.0f, LampI = LampF / (LampSize * LampSize);
    const float GreenF = 12.5f * 4f, GreenSize = 0.6f;
    static readonly Color LanternGlow = Warm * 2.0f;   // every lantern's lit glass (was hurricane Warm x2.2, wooden (1, .62, .3) x1.6)
    // Light Volumes manager: lights count out to where they fall below this (default 0.35; 0.12 until 12-02 #8); and
    // how many lights in range a pixel takes, in list order (default 4: carried lanterns at camp ran out of slots; 8 until
    // round 3, 12 since the reach doubled). List order = RegistryWeight, highest first: lanterns, then lamps, then the
    // green light, so the lights you carry and sit by are never the ones dropped.
    const float Cutoff = 0.05f;   // Cor 12-02 round 3: reach ~4x (was 0.1, ~2x); costs more lights per pixel
    const int Overdraw = 12;
    const float WeightLantern = 2f, WeightLamp = 1f, WeightGreen = 0f;
    // how far from the viewer the fog shows lamp glow, day and night: the camera's far clip (CampsiteVRC, 260 m)
    const float FogLightReach = 260f;
    // the RED_SIM fog's PointLightsBrightness by day (Cor 12-03: "Light Volumes in the fog at half strength", also set by
    // CampsiteBuild/CampsiteInteract at export); CampLights owns it at runtime and halves it at night (#22)
    const float FogPointLights = 0.5f;

    public static void ProgramAssets()
    {
        foreach (var n in Programs)
        {
            string asset = Dir + "Scripts/" + n + ".asset";
            if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(asset) != null) continue;
            var pa = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
            pa.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(Dir + "Scripts/" + n + ".cs");
            AssetDatabase.CreateAsset(pa, asset);
        }
        AssetDatabase.SaveAssets();
    }

    // ---- materials ---------------------------------------------------------------------------------------------
    static Material Mat(string name)
    {
        if (!AssetDatabase.IsValidFolder(Dir + "Generated")) AssetDatabase.CreateFolder("Assets/Lights", "Generated");
        string path = Gen + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
        m.shader = Shader.Find("Standard"); m.enableInstancing = true;
        return m;
    }
    static Texture2D Tex(string f) => AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Textures/" + f);

    static Material Pbr(string name, string key)
    {
        var ni = AssetImporter.GetAtPath(Dir + "Textures/" + key + "_normal.jpg") as TextureImporter;
        if (ni != null && ni.textureType != TextureImporterType.NormalMap) { ni.textureType = TextureImporterType.NormalMap; ni.SaveAndReimport(); }
        var mi = AssetImporter.GetAtPath(Dir + "Textures/" + key + "_ms.png") as TextureImporter;
        if (mi != null && mi.sRGBTexture) { mi.sRGBTexture = false; mi.SaveAndReimport(); }
        var m = Mat(name);
        m.color = Color.white;
        m.mainTexture = Tex(key + "_albedo.jpg");
        m.SetTexture("_BumpMap", Tex(key + "_normal.jpg")); m.EnableKeyword("_NORMALMAP");
        var ms = Tex(key + "_ms.png");
        m.SetTexture("_MetallicGlossMap", ms); m.EnableKeyword("_METALLICGLOSSMAP"); m.SetFloat("_GlossMapScale", 0.9f);
        m.SetTexture("_OcclusionMap", ms); m.SetFloat("_OcclusionStrength", 1f);
        EditorUtility.SetDirty(m);
        return m;
    }

    // glass: see-through, glowing warm when lit (emission), plain when not
    static Material Glass(string name, Color tint, Color glow)
    {
        var m = Mat(name);
        m.color = tint; m.SetFloat("_Glossiness", 0.9f); m.SetFloat("_Metallic", 0f);
        m.SetFloat("_Mode", 3); m.SetOverrideTag("RenderType", "Transparent");
        m.SetInt("_SrcBlend", (int)BlendMode.One); m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha); m.SetInt("_ZWrite", 0);
        m.DisableKeyword("_ALPHATEST_ON"); m.DisableKeyword("_ALPHABLEND_ON"); m.EnableKeyword("_ALPHAPREMULTIPLY_ON");
        m.renderQueue = (int)RenderQueue.Transparent;
        if (glow.maxColorComponent > 0) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", glow); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; }
        else { m.DisableKeyword("_EMISSION"); m.SetColor("_EmissionColor", Color.black); }
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material Solid(string name, Color c, Color glow)
    {
        var m = Mat(name);
        m.color = c; m.SetFloat("_Glossiness", 0.6f);
        if (glow.maxColorComponent > 0) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", glow); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; }
        else { m.DisableKeyword("_EMISSION"); m.SetColor("_EmissionColor", Color.black); }
        EditorUtility.SetDirty(m);
        return m;
    }

    // ---- helpers -----------------------------------------------------------------------------------------------
    static Mesh ModelMesh(string file) => AssetDatabase.LoadAllAssetsAtPath(Dir + "Models/" + file + ".fbx").OfType<Mesh>().FirstOrDefault();
    static Mesh KitMesh(string file) => AssetDatabase.LoadAllAssetsAtPath("Assets/CampfireTent/Models/" + file + ".fbx").OfType<Mesh>().FirstOrDefault();

    static void ImportSettings()
    {
        foreach (var f in new[] { "light_hurricane", "light_streetlamp" })
        {
            var mi = AssetImporter.GetAtPath(Dir + "Models/" + f + ".fbx") as ModelImporter;
            if (mi == null) continue;
            bool dirty = false;
            if (!mi.bakeAxisConversion) { mi.bakeAxisConversion = true; dirty = true; }
            if (mi.materialImportMode != ModelImporterMaterialImportMode.None) { mi.materialImportMode = ModelImporterMaterialImportMode.None; dirty = true; }
            if (mi.importCameras || mi.importLights) { mi.importCameras = false; mi.importLights = false; dirty = true; }
            if (mi.importAnimation) { mi.importAnimation = false; dirty = true; }
            if (dirty) mi.SaveAndReimport();
        }
    }

    static GameObject Model(Transform parent, Mesh mesh, Material[] mats, int layer)
    {
        var g = new GameObject(mesh.name); g.transform.SetParent(parent, false); g.layer = layer;
        g.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = g.AddComponent<MeshRenderer>(); r.sharedMaterials = mats;
        if (mats.Length != mesh.subMeshCount) Debug.LogWarning($"[Lights] {mesh.name}: {mesh.subMeshCount} submeshes, {mats.Length} materials");
        return g;
    }

    // a VRC Light Volumes point light; dynamic ones follow their transform (carried lanterns)
    static readonly List<PointLightVolumeInstance> allLights = new List<PointLightVolumeInstance>();
    static readonly List<float> allBase = new List<float>();
    static readonly List<bool> allOn = new List<bool>();             // per light: not on the lights switch
    // `master`: CampLights sets its Intensity (lamps, tent lantern, green light); lanterns drive their own (CampLantern)
    static GameObject PointLight(Transform parent, Vector3 local, Color color, float intensity, float size, bool dynamic, float weight, bool always = false, bool master = true)
    {
        var g = new GameObject("light"); g.transform.SetParent(parent, false); g.transform.localPosition = local; g.layer = parent.gameObject.layer;
        var pl = UdonSharpUndo.AddComponent<PointLightVolumeInstance>(g);
        pl.LightType = 0; pl.Color = color; pl.Intensity = intensity; pl.LightSourceSize = size; pl.IsDynamic = dynamic;
        pl.ShadingStrength = 1f; pl.Shadows = false;
        pl.RegistryWeight = weight;   // manager list order (see Overdraw)
        var util = typeof(LightVolumeTools).Assembly.GetType("VRCLightVolumes.PointLightVolumeEditorUtility");
        util?.GetMethod("Sync", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?.Invoke(null, new object[] { pl, false, false, false });
        if (master) { allLights.Add(pl); allBase.Add(intensity); allOn.Add(always); }
        return g;
    }

    static GameObject Pickup(string name, Transform parent, Vector3 pos, Quaternion rot, Vector3 boxSize, Vector3 boxCentre, float mass, string label)
    {
        var g = new GameObject(name); g.transform.SetParent(parent, false); g.transform.SetPositionAndRotation(pos, rot); g.layer = PickupLayer;
        var bc = g.AddComponent<BoxCollider>(); bc.size = boxSize; bc.center = boxCentre;
        var rb = g.AddComponent<Rigidbody>(); rb.mass = mass; rb.drag = 0.1f; rb.angularDrag = 0.6f; rb.interpolation = RigidbodyInterpolation.Interpolate;
        var pk = g.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = label; pk.UseText = "Light / put out";
        g.AddComponent<VRCObjectSync>();
        return g;
    }

    // ---- where things go: obstacles near a point -----------------------------------------------------------------
    static List<Bounds> obstacles;
    static void Obstacles(Transform mine)
    {
        obstacles = new List<Bounds>();
        foreach (var r in Object.FindObjectsOfType<Renderer>())
        {
            if (!r.enabled || r.gameObject.layer == Foliage || r is ParticleSystemRenderer || r.transform.IsChildOf(mine)) continue;
            var b = r.bounds; if (b.size.x > 12 || b.size.z > 12) continue;
            obstacles.Add(b);
        }
        foreach (var c in Object.FindObjectsOfType<Collider>())
        {
            if (c is TerrainCollider || c.isTrigger || c.gameObject.layer == Foliage || c.transform.IsChildOf(mine)) continue;
            var b = c.bounds; if (b.size.x > 12 || b.size.z > 12) continue;
            obstacles.Add(b);
        }
    }
    static bool Clear(Vector2 p, float r)
    {
        foreach (var b in obstacles)
        {
            float dx = Mathf.Max(b.min.x - p.x, 0, p.x - b.max.x), dz = Mathf.Max(b.min.z - p.y, 0, p.y - b.max.z);
            if (dx * dx + dz * dz < r * r) return false;
        }
        return true;
    }
    static float Ground(Vector2 p)
    {
        var t = Terrain.activeTerrain;
        float y = t != null ? t.SampleHeight(new Vector3(p.x, 0, p.y)) + t.transform.position.y : CampsiteBuild.GroundY(p.x, p.y);
        // stand on whatever is there (road, pad), not under it
        if (Physics.Raycast(new Vector3(p.x, y + 3, p.y), Vector3.down, out var hit, 6f, ~(1 << Foliage | 1 << PickupLayer), QueryTriggerInteraction.Ignore)) y = Mathf.Max(y, hit.point.y);
        return y;
    }

    // ---- install -----------------------------------------------------------------------------------------------
    public static void Place()
    {
        if (Programs.Any(n => AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(Dir + "Scripts/" + n + ".asset") == null)) ProgramAssets();
        if (GameObject.Find("CampfireKit") == null && GameObject.Find("Woodcutting") != null) CampfireSetup.Place();   // the tent lantern comes with it
        ImportSettings();
        Mesh hurricane = ModelMesh("light_hurricane"), lamp = ModelMesh("light_streetlamp"), wooden = KitMesh("kit_lantern");
        if (hurricane == null || lamp == null) { Debug.LogError("[Lights] models missing"); return; }

        var mBrass = Pbr("light_hurricane", "hurricane_lantern");
        var mLamp = Pbr("light_streetlamp", "street_lamp");
        var mHGlassOn = Glass("light_hurricane_glass_on", new Color(1f, 0.86f, 0.62f, 0.4f), LanternGlow);
        var mHGlassOff = Glass("light_hurricane_glass_off", new Color(0.75f, 0.78f, 0.75f, 0.18f), Color.black);
        var mSGlassOn = Glass("light_streetlamp_glass_on", new Color(1f, 0.9f, 0.7f, 0.45f), Sodium * 1.6f);
        var mSGlassOff = Glass("light_streetlamp_glass_off", new Color(0.7f, 0.72f, 0.7f, 0.25f), Color.black);
        var mBulbOn = Solid("light_streetlamp_bulb_on", new Color(1f, 0.95f, 0.85f), Sodium * 4f);
        var mBulbOff = Solid("light_streetlamp_bulb_off", new Color(0.85f, 0.85f, 0.8f), Color.black);
        // wooden lantern: the tent kit's own materials when lit; an unlit glass of ours
        var mWood = AssetDatabase.LoadAssetAtPath<Material>("Assets/CampfireTent/Generated/cf_k_lantern.mat");
        // our own copy of the tent kit's lit glass: its emission fades with the night level at runtime
        var mWGlassOn = Glass("light_wooden_glass_on", new Color(1f, 0.85f, 0.6f, 0.35f), LanternGlow);
        var mWGlassOff = Glass("light_wooden_glass_off", new Color(0.8f, 0.75f, 0.65f, 0.25f), Color.black);
        // the same glass for the switched wooden lanterns (tables, tent): its emission fades with the lights switch,
        // while the carried lanterns' glass stays lit
        var mWGlassSw = Glass("light_wooden_glass_switched", new Color(1f, 0.85f, 0.6f, 0.35f), LanternGlow);
        bool haveWooden = wooden != null && mWood != null && mWGlassOn != null;
        if (!haveWooden) Debug.LogWarning("[Lights] tent kit lantern model/materials missing: no wooden lanterns");

        allLights.Clear(); allBase.Clear(); allOn.Clear();
        var root = new GameObject("LightsKit").transform;
        // the camp options board (CampLights, synced: day / night, rain); moved beside the camp crates below
        var switchGo = new GameObject("DayNightSwitch"); switchGo.transform.SetParent(root, false);
        var master = switchGo.AddUdonSharpComponent<CampLights>();
        var args0 = System.Environment.GetCommandLineArgs();
        master.night = args0.Contains("-startNight");   // the world starts in daylight
        master.fromLevel = master.night ? 1f : 0f; master.level = master.fromLevel;
        master.lightsOn = true; master.lightLevel = 1f;   // always on, day or night (Cor 12-03: "lamps just stay on")
        master.raining = !args0.Contains("-startDry");     // raining, as the world always was
        master.rainFrom = master.raining ? 1f : 0f; master.rainLevel = master.rainFrom;
        SkyEnds(master);
        Rain(master);
        // only the switched lights' glass and bulbs fade (street lamps, table and tent lanterns)
        var glow = new[] { mSGlassOn, mBulbOn, mWGlassSw };
        master.glowMats = glow; master.glowBase = glow.Select(m => m.GetColor("_EmissionColor")).ToArray();
        // material sets: 0 hurricane (body, glass), 1 street lamp (body, glass, bulb), 2 wooden (body, glass),
        // 3 wooden on the lights switch (body, switched glass)
        master.kindSize = new[] { 2, 3, 2, 2 };
        master.kindOn = new[] { mBrass, mHGlassOn, mLamp, mSGlassOn, mBulbOn, haveWooden ? mWood : mBrass, haveWooden ? mWGlassOn : mHGlassOn, haveWooden ? mWood : mBrass, haveWooden ? mWGlassSw : mHGlassOn };
        master.kindOff = new[] { mBrass, mHGlassOff, mLamp, mSGlassOff, mBulbOff, haveWooden ? mWood : mBrass, mWGlassOff, haveWooden ? mWood : mBrass, mWGlassOff };
        var lampLights = new List<GameObject>();
        var lanterns = new List<CampLantern>();
        Obstacles(root);

        // ---- street lamps ----------------------------------------------------------------------------------------
        var lampsRoot = new GameObject("StreetLamps").transform; lampsRoot.SetParent(root, false);
        var spots = LampSpots();
        int lampN = 0;
        foreach (var (at, along, name) in spots)
        {
            // nudge along the road until the post is clear of signs, posts and furniture
            Vector2 p = at; bool ok = false;
            foreach (float k in new[] { 0f, 1.5f, -1.5f, 3f, -3f, 4.5f, -4.5f, 6f, -6f })
            {
                var q = at + along * k;
                if (Clear(q, 0.9f) && CampsiteRoads.Edge(q.x, q.y) > 0.6f) { p = q; ok = true; break; }
            }
            if (!ok) { Debug.LogWarning("[Lights] no clear spot for lamp " + name); continue; }
            var g = new GameObject("Lamp_" + name); g.transform.SetParent(lampsRoot, false);
            g.transform.SetPositionAndRotation(new Vector3(p.x, Ground(p) - 0.03f, p.y), Quaternion.LookRotation(new Vector3(along.x, 0, along.y)));
            var model = Model(g.transform, lamp, new[] { mLamp, mSGlassOn, mBulbOn }, 0);
            GameObjectUtility.SetStaticEditorFlags(model, StaticEditorFlags.BatchingStatic);
            var col = g.AddComponent<CapsuleCollider>(); col.radius = 0.14f; col.height = 3.9f; col.center = new Vector3(0, 1.95f, 0);
            lampLights.Add(PointLight(g.transform, new Vector3(0, LampBulbY, 0), Sodium, LampI, LampSize, false, WeightLamp));
            obstacles.Add(new Bounds(g.transform.position + Vector3.up * 2, new Vector3(0.7f, 4, 0.7f)));
            lampN++;
        }

        // ---- lantern pools -----------------------------------------------------------------------------------------
        var hPool = Pool(root, "HurricaneLanterns", HurricaneCount, i =>
        {
            var g = Pickup("HurricaneLantern" + i, null, Vector3.zero, Quaternion.identity, new Vector3(0.12f, HurricaneTop, 0.1f), new Vector3(0, HurricaneTop / 2, 0), 1.1f, "Hurricane lantern");
            var model = Model(g.transform, hurricane, new[] { mBrass, mHGlassOn }, PickupLayer);
            return Lantern(g, model.GetComponent<Renderer>(), PointLight(g.transform, new Vector3(0, HurricaneLightY, 0), Warm, LanternI, LanternSize, true, WeightLantern, master: false), 0, master, lanterns, false);
        });
        VRCObjectPool wPool = null;
        if (haveWooden)
            wPool = Pool(root, "WoodenLanterns", WoodenCount, i => WoodenLantern("WoodenLantern" + i, wooden, mWood, mWGlassOn, master, lanterns, false));

        // ---- crates: the walk-in trailhead and camp ------------------------------------------------------------------
        var crate = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Campsite/Generated/wooden_crate_01.prefab");
        var ta = CampsiteRoads.Turnaround; var foot = TrailheadFoot();
        var toTa = (ta - foot).normalized; var side = CampsiteRoads.Right(toTa);
        // one lantern station only, at camp (Cor 12-02 round 3: "two copies of sleeping bag and lantern stations")
        var camp = CampsiteLayout.Camp;
        var campEnd = CampsiteLayout.Footpath.pts[CampsiteLayout.Footpath.pts.Count - 1];
        var campAt = FreeSpot(campEnd, camp: true);
        CrateSpot(root, "Camp", campAt, (camp - campAt).normalized, crate, hPool, wPool, hurricane, wooden, new[] { mBrass, mHGlassOff }, new[] { mWood, mWGlassOff });

        // ---- wooden lanterns standing on the picnic tables near camp ----------------------------------------------
        int placed = 0;
        if (haveWooden)
        {
            var tables = Object.FindObjectsOfType<Renderer>().Where(r => r.name.Contains("wooden_picnic_table") && CampsiteLayout.CampDist(r.bounds.center.x, r.bounds.center.z) < 25)
                                .Select(r => { var x = r.transform; while (x.parent != null && x.parent.name.Contains("picnic")) x = x.parent; return x; })
                                .Distinct().OrderBy(x => CampsiteLayout.CampDist(x.position.x, x.position.z)).ToList();
            for (int i = tables.Count - 1; i > 0; i--)   // one lantern per table: drop parts of a table already listed
                if (tables.Take(i).Any(o => (o.position - tables[i].position).magnitude < 2.5f)) tables.RemoveAt(i);
            tables = tables.Take(3).ToList();
            foreach (var t in tables)
            {
                var b = t.GetComponentsInChildren<Renderer>().Select(r => r.bounds).Aggregate((a, c) => { a.Encapsulate(c); return a; });
                // the top: highest hit straight down near the middle
                var c0 = b.center + (t.right * 0.25f);
                if (!Physics.Raycast(new Vector3(c0.x, b.max.y + 0.5f, c0.z), Vector3.down, out var hit, b.size.y + 1f, ~(1 << Foliage | 1 << PickupLayer), QueryTriggerInteraction.Ignore)) continue;
                var top = hit.point.y > b.min.y + 0.5f ? hit.point : new Vector3(c0.x, b.min.y + 0.76f, c0.z);
                var g = WoodenLantern("TableLantern" + placed, wooden, mWood, mWGlassSw, master, lanterns, true);
                g.transform.SetParent(root, false);
                g.transform.SetPositionAndRotation(top + Vector3.up * (-wooden.bounds.min.y + 0.005f), Quaternion.Euler(0, 30 * placed, 0));
                placed++;
            }
        }

        // ---- the green light at the end of a dock across the lake (Cor 12-02: The Great Gatsby) -----------------
        // always lit (Cor 12-02 #24): not on the lights switch, its glass keeps its glow
        GreenLight(root, hurricane, mBrass);

        // ---- the tent kit's lantern: Light Volumes point light instead of its Unity realtime light ---------------
        var tentLantern = GameObject.Find("tent_lantern");
        if (tentLantern != null)
        {
            foreach (var l in tentLantern.GetComponentsInChildren<Light>(true)) Object.DestroyImmediate(l.gameObject);
            foreach (var l in tentLantern.GetComponentsInChildren<PointLightVolumeInstance>(true)) Object.DestroyImmediate(l.gameObject);   // a re-run
            lampLights.Add(PointLight(tentLantern.transform, new Vector3(0, -WoodenLightBelowTop, 0), Warm, LanternI, LanternSize, true, WeightLantern));   // the same light as every lantern (#13)
            var tr = tentLantern.GetComponentsInChildren<Renderer>().FirstOrDefault(r => r.sharedMaterials.Length == 2);
            if (tr != null && haveWooden) tr.sharedMaterials = new[] { tr.sharedMaterials[0], mWGlassSw };
        }

        master.lampLights = lampLights.ToArray();
        master.lights = allLights.ToArray(); master.baseIntensity = allBase.ToArray();
        master.alwaysOn = allOn.ToArray();
        LogSpacing(lampsRoot);
        master.lanterns = lanterns.ToArray();
        Switch(switchGo, campAt, camp, master, root);
        CampCreditsBoard.Place();   // beside the parked shuttle bus (Cor 12-03 #5); again at export once every kit is in
        UdonSharpEditorUtility.CopyProxyToUdon(master);
        foreach (var l in lanterns) UdonSharpEditorUtility.CopyProxyToUdon(l);

        // register every point light with the scene's Light Volumes manager (created if the scene has none)
        var setup = typeof(LightVolumeTools).Assembly.GetType("VRCLightVolumes.LightVolumeSceneSetup");
        var onboard = setup?.GetMethod("OnboardHierarchy", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        var args = new object[] { root.gameObject, null, false };
        onboard?.Invoke(null, args);
        if (tentLantern != null) { var a2 = new object[] { tentLantern, null, false }; onboard?.Invoke(null, a2); }
        var manager = args[1] as LightVolumeManager ?? Object.FindObjectOfType<LightVolumeManager>();
        // reach: a light counts out to where it falls below this brightness (default 0.35); lower = lamps reach farther
        if (manager != null) { manager.LightsBrightnessCutoff = Cutoff; manager.AdditiveMaxOverdraw = Overdraw; UdonSharpEditorUtility.CopyProxyToUdon(manager); }
        int registered = manager != null && manager.PointLightVolumeInstances != null ? manager.PointLightVolumeInstances.Count(x => x != null) : 0;
        Debug.Log($"[Lights] placed: {lampN}/{spots.Count} street lamps, {HurricaneCount} hurricane + {(haveWooden ? WoodenCount : 0)} wooden in pools, {placed} on tables, tent lantern {(tentLantern != null ? "switched" : "missing")}; manager {(manager != null ? manager.name : "NONE")} with {registered} point lights; {allLights.Count} lights, starts at {(master.night ? "night" : "day")}");
    }

    // day = the scene as built (sun, trilight ambient, sky, reflections, RED_SIM fog colours); night = moonlit, dark but walkable (with ACES the first two tries read near black: ground ~3/255 vs ~41 by day)
    // Cor 12-02 #15 ("night should probably be a lot darker"): the 42c5097 night (ground ~1/4 of day) scaled by 0.3 on
    // sun, ambient and fog colour, so the ground reads ~1/13 of day (ACES's toe and sRGB are both near linear down
    // there); the sky only by 0.4, so the moonlit cloud and the treeline silhouettes still read.
    static void SkyEnds(CampLights m)
    {
        var sun = RenderSettings.sun != null ? RenderSettings.sun : Object.FindObjectsOfType<Light>().FirstOrDefault(l => l.type == LightType.Directional && l.enabled);
        m.sun = sun;
        if (sun != null) { m.sunDay = sun.color; m.sunDayIntensity = sun.intensity; }
        m.sunNight = new Color(0.55f, 0.63f, 0.85f); m.sunNightIntensity = 0.12f;
        m.ambSkyDay = RenderSettings.ambientSkyColor; m.ambEquatorDay = RenderSettings.ambientEquatorColor; m.ambGroundDay = RenderSettings.ambientGroundColor;
        m.ambSkyNight = new Color(0.096f, 0.111f, 0.15f); m.ambEquatorNight = new Color(0.057f, 0.066f, 0.087f); m.ambGroundNight = new Color(0.021f, 0.021f, 0.024f);
        m.reflectDay = RenderSettings.reflectionIntensity; m.reflectNight = 0.015f;
        var sky = RenderSettings.skybox;
        if (sky != null && sky.HasProperty("_Exposure") && sky.HasProperty("_Tint"))
        {
            m.sky = sky; m.skyExposureDay = sky.GetFloat("_Exposure"); m.skyExposureNight = 0.072f;
            m.skyTintDay = sky.GetColor("_Tint"); m.skyTintNight = new Color(0.42f, 0.5f, 0.72f);
        }
        var fog = Object.FindObjectsOfType<MonoBehaviour>(true).FirstOrDefault(b => b != null && b.GetType().Name == "VolumetricFogManager");
        if (fog is UdonSharpBehaviour usb)
        {
            m.fog = UdonSharpEditorUtility.GetBackingUdonBehaviour(usb);
            var t = fog.GetType();
            m.fogBottomDay = (Color)t.GetField("BottomColor").GetValue(fog); m.fogTopDay = (Color)t.GetField("TopColor").GetValue(fog);
            m.fogLightDistanceDay = FogLightReach;   // was the scene's 25 m by day: no lamp glow past 25 m until night (Cor 12-02 #6)
            m.fogLightDistanceNight = FogLightReach;
            m.fogTopDensityDay = (float)t.GetField("TopDensity").GetValue(fog);
            // Cor 12-03 #22 ("when it is dark, make it so that the light volume brightness on the fog is reduced, rather than
            // there being reduced fog"): night keeps the day's fog (12-02 round 3 #14 had halved it, 0.011 -> 0.0055) and the
            // lights in it dim instead: point lights 0.5 -> 0.25 (the forest layer's lamp glow per metre = density x brightness
            // stays where the thinned night had it, 0.011 x 0.25 = 0.0055 x 0.5; over the lake's 0.03 layer it halves), the
            // fog's base light (ambient probe; no regular volumes here) 1 -> 0.4
            m.fogTopDensityNight = m.fogTopDensityDay;
            m.fogPointLightsDay = FogPointLights; m.fogPointLightsNight = FogPointLights * 0.5f;
            var vb = t.GetField("LightVolumesBrightness");
            m.fogVolumesDay = vb != null ? (float)vb.GetValue(fog) : 1f; m.fogVolumesNight = m.fogVolumesDay * 0.4f;
            m.fogBottomNight = new Color(0.045f, 0.051f, 0.069f); m.fogTopNight = new Color(0.048f, 0.054f, 0.072f);
        }
        Debug.Log($"[Lights] day ends: sun {(sun != null ? sun.name + " " + sun.intensity : "NONE")}, sky {(m.sky != null ? m.sky.name : "NONE")}, fog {(m.fog != null ? "found" : "NONE")}");
    }

    // A small dock across the lake from the lake viewpoint on the west shore (the forest's "lake_shore" tour spot), at
    // CampsiteLayout.GreenDockShore (Cor 12-02: the lake's east tip, ~180 m off along the lake): Poly Haven
    // modular_wooden_pier sections from the shore out over the water, and the hurricane lantern behind green glass with
    // a strong green light hung off the last pile (fixed intensity since 12-02 round 3).
    public const float GreenAngle = 112f;   // degrees round the lake ellipse from east, counter-clockwise (north = 90)
    static (GameObject light, Material glass) GreenLight(Transform root, Mesh lantern, Material brass)
    {
        var lc = CampsiteLayout.LakeCenter; var lr = CampsiteLayout.LakeRadius;
        var view = lc + new Vector2(-lr.x * 1.12f, 8);                 // the lake_shore viewpoint
        var target = CampsiteLayout.GreenDockShore;   // the dock spot, shared with the pier cabin (CampBuildings)
        var toView = (view - target).normalized;
        float water = CampsiteBuild.LakeLevel;
        // shore: walk from well inland toward the viewer until the ground drops under the water, inside the lake's outline
        // (12-02 export: behind the east tip the land outside the basin lies below the water level, a dry hollow, and the
        // walk stopped there, 25 m inland in the forest)
        Vector2 shore = target;
        for (float t = -25; t < 60; t += 0.25f) { var q = target + toView * t; if (CampsiteLayout.LakeE(q.x, q.y) < 1.1f && CampsiteBuild.GroundY(q.x, q.y) < water + 0.1f) { shore = q - toView * 0.25f; break; } }
        // run the dock straight out from the bank (Cor 12-02: aimed at the viewpoint it sat at a strange angle on the
        // irregular shore): into the water = -grad(LakeDist), 1 m central differences, turned a fifth toward the viewer
        float LD(Vector2 q) => CampsiteLayout.LakeDist(q.x, q.y);
        var outN = -new Vector2(LD(shore + Vector2.right) - LD(shore - Vector2.right), LD(shore + Vector2.up) - LD(shore - Vector2.up)).normalized;
        var outDir = (outN * 0.8f + toView * 0.2f).normalized;
        var section = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Campsite/Generated/modular_wooden_pier_section_02.prefab");
        if (section == null) { Debug.LogWarning("[Lights] no pier prefab: no green light"); return (null, null); }
        // measure an instance (its mesh child is turned 90 degrees): footprint, and the deck = top of the plank submesh
        var probe = (GameObject)PrefabUtility.InstantiatePrefab(section);
        probe.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        var r0 = probe.GetComponentsInChildren<MeshRenderer>().First(r => !r.name.Contains("LOD1"));
        var wb = r0.bounds; float deckY = wb.max.y;
        int pi = System.Array.FindIndex(r0.sharedMaterials, m => m != null && m.name.Contains("plank"));
        var mesh = r0.GetComponent<MeshFilter>().sharedMesh;
        if (pi >= 0 && pi < mesh.subMeshCount)
        {
            var sb = mesh.GetSubMesh(pi).bounds; deckY = -1e9f;
            for (int c = 0; c < 8; c++) deckY = Mathf.Max(deckY, r0.transform.TransformPoint(new Vector3((c & 1) == 0 ? sb.min.x : sb.max.x, (c & 2) == 0 ? sb.min.y : sb.max.y, (c & 4) == 0 ? sb.min.z : sb.max.z)).y);
        }
        Object.DestroyImmediate(probe);
        bool alongX = wb.size.x > wb.size.z; float len = (alongX ? wb.size.x : wb.size.z) * 0.98f;
        float deckTop = water + 0.55f;
        var dock = new GameObject("GreenLightDock").transform; dock.SetParent(root, false);
        dock.SetPositionAndRotation(new Vector3(shore.x, deckTop, shore.y), Quaternion.LookRotation(new Vector3(outDir.x, 0, outDir.y)));
        const int n = 5;                                               // ~17 m: one on land, the rest over the water
        for (int i = 0; i < n; i++)
        {
            var g = (GameObject)PrefabUtility.InstantiatePrefab(section, dock);
            g.transform.localRotation = Quaternion.Euler(0, alongX ? 90 : 0, 0);
            g.transform.localPosition = new Vector3(0, -deckY, len * (i - 0.5f)) - g.transform.localRotation * new Vector3(wb.center.x, 0, wb.center.z);
            foreach (var r in g.GetComponentsInChildren<Renderer>()) if (r.GetComponent<Collider>() == null && !r.name.Contains("LOD1")) r.gameObject.AddComponent<MeshCollider>();   // walkable
        }
        // the lantern hangs off one of the dock's own piles (Cor 12-02 #24: the old post stood past the end of the
        // last section, over the water): find the piles of the last section by scanning its deck from above (the piles
        // poke up through the planks), take the one farthest out, bolt a timber post to its outer face with an arm
        // reaching out past the deck edge, and hang the lantern from the arm's end on a hook, over the water.
        Physics.SyncTransforms();
        var last = dock.GetChild(n - 1);
        var hits = new List<Vector3>();   // dock-local tops
        for (float x = -2f; x <= 2f; x += 0.04f)
            for (float z = len * (n - 2) - 0.3f; z <= len * (n - 1) + 0.5f; z += 0.04f)
            {
                var o = dock.TransformPoint(new Vector3(x, 3f, z));
                float top = -1e9f;   // RaycastAll is unordered: the highest hit on this section
                foreach (var h in Physics.RaycastAll(o, Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore))
                    if (h.collider.transform.IsChildOf(last)) top = Mathf.Max(top, dock.InverseTransformPoint(h.point).y);
                if (top > -1e8f) hits.Add(new Vector3(x, top, z));
            }
        float deck = 0f, edge = 1.1f;
        if (hits.Count > 20)
        {
            var ys = hits.Select(h => h.y).OrderBy(y => y).ToList(); deck = ys[ys.Count / 2];
            edge = hits.Where(h => Mathf.Abs(h.y - deck) < 0.05f).Select(h => Mathf.Abs(h.x)).DefaultIfEmpty(1.1f).Max();
        }
        var tops = hits.Where(h => h.y > deck + 0.06f && h.y < deck + 1.5f).ToList();
        bool onPile = tops.Count > 0;
        Vector3 pile; float pileHalf = 0.12f;
        if (onPile)
        {
            var far = tops.OrderByDescending(h => h.z).First();
            var cl = tops.Where(h => new Vector2(h.x - far.x, h.z - far.z).magnitude < 0.3f).ToList();
            pile = new Vector3(cl.Average(h => h.x), cl.Max(h => h.y), cl.Average(h => h.z));
            pileHalf = Mathf.Clamp(Mathf.Max(cl.Max(h => h.x) - cl.Min(h => h.x), cl.Max(h => h.z) - cl.Min(h => h.z)) / 2 + 0.02f, 0.06f, 0.2f);
        }
        else pile = new Vector3(edge - 0.2f, deck, len * (n - 1) - 0.4f);   // no pile found: the outer corner of the deck
        float side = pile.x < -0.05f ? -1f : 1f;
        var wood = AssetDatabase.LoadAssetAtPath<Material>("Assets/Road/Generated/road_wood.mat");
        var metal = AssetDatabase.LoadAssetAtPath<Material>("Assets/Road/Generated/road_metal.mat");
        var post = new GameObject("GreenLightPost").transform; post.SetParent(dock, false);
        post.localPosition = new Vector3(pile.x, deck, pile.z);
        void Piece(string pn, Vector3 at, Vector3 size, Quaternion rot, Material m)
        {
            var c = GameObject.CreatePrimitive(PrimitiveType.Cube); c.name = pn; Object.DestroyImmediate(c.GetComponent<Collider>());
            c.transform.SetParent(post, false); c.transform.localPosition = at; c.transform.localRotation = rot; c.transform.localScale = size;
            if (m != null) c.GetComponent<Renderer>().sharedMaterial = m;
        }
        // post-local: x outward (side), y up from the deck, origin on the pile's axis at deck height
        float postX = side * (pileHalf + 0.05f);
        bool inDeck = Mathf.Abs(pile.x) + pileHalf + 0.1f < edge;   // the post stands on the planks: start it there
        float bottom = inDeck ? -0.01f : -0.45f, topY = 1.95f;
        Piece("post", new Vector3(postX, (bottom + topY) / 2, 0), new Vector3(0.1f, topY - bottom, 0.1f), Quaternion.identity, wood);
        float strapY = onPile ? Mathf.Max(pile.y - deck - 0.07f, 0.04f) : 0.1f;
        Piece("strap", new Vector3(postX / 2, strapY, 0), new Vector3(Mathf.Abs(postX) + pileHalf + 0.07f, 0.05f, pileHalf * 2 + 0.03f), Quaternion.identity, metal);
        Piece("strap_hi", new Vector3(postX, 1.0f, 0), new Vector3(0.12f, 0.04f, 0.12f), Quaternion.identity, metal);
        float reach = Mathf.Max(edge + 0.45f - Mathf.Abs(pile.x) - Mathf.Abs(postX), 0.5f);   // the arm's end past the deck edge
        float armY = topY - 0.1f;
        Piece("arm", new Vector3(postX + side * reach / 2, armY, 0), new Vector3(reach + 0.05f, 0.07f, 0.07f), Quaternion.identity, wood);
        var b0 = new Vector3(postX, armY - 0.45f, 0); var b1 = new Vector3(postX + side * 0.38f, armY - 0.03f, 0);
        Piece("brace", (b0 + b1) / 2, new Vector3(0.05f, (b1 - b0).magnitude, 0.05f), Quaternion.FromToRotation(Vector3.up, b1 - b0), wood);
        float hookX = postX + side * (reach - 0.08f), hookTop = armY - 0.035f;
        Piece("hook", new Vector3(hookX, hookTop - 0.04f, 0), new Vector3(0.012f, 0.08f, 0.012f), Quaternion.identity, metal);
        // the glass at x10 (Cor 12-03 #3: x150 flooded everything green up close and its tiny HDR spot shimmered); what
        // reads 185 m across the lake fog is the glow card added below, which fades in from 15 to 60 m
        var greenGlass = Glass("light_green_glass_on", new Color(0.35f, 1f, 0.5f, 0.5f), new Color(0.15f, 1f, 0.35f) * 10f);
        var lamp = Model(post, lantern, new[] { brass, greenGlass }, 0);
        const float ls = 1.3f;
        float lampBase = hookTop - 0.08f - HurricaneTop * ls;
        lamp.transform.localPosition = new Vector3(hookX, lampBase, 0); lamp.transform.localScale = Vector3.one * ls;
        // fixed since round 3 (no distance boost): x4 like every light; the glow card is what reads across the lake (12-03)
        var light = PointLight(post, new Vector3(hookX, lampBase + HurricaneLightY * ls, 0), new Color(0.2f, 1f, 0.4f), GreenF / (GreenSize * GreenSize), GreenSize, false, WeightGreen, always: true);
        GlowCard(post, light.transform.localPosition);
        // where the dock teleport lands: on the planks of the last section but one, facing out to the lantern
        var stand = new GameObject("stand").transform; stand.SetParent(dock, false);
        stand.localPosition = new Vector3(0, deck + 0.02f, len * (n - 2.5f)); stand.localRotation = Quaternion.identity;
        Debug.Log($"[Lights] green light: dock at {dock.position} (shore {shore}, water {water:F2}, deck {deckY:F2} in a {wb.size} section), heading {outDir} (shore normal {outN}); "
                  + $"{(onPile ? $"hung off the pile at dock-local {pile} (half {pileHalf:F2})" : "NO PILE FOUND, post on the deck corner")}, {hits.Count} scan hits, deck {deck:F2}, edge {edge:F2}, arm {reach:F2} m; "
                  + $"lantern at {light.transform.position}, {Vector2.Distance(view, new Vector2(light.transform.position.x, light.transform.position.z)):F0} m from the lake viewpoint");
        return (light, greenGlass);
    }

    // the green light's far glow (Cor 12-03 #3, #18): a Quad with Campsite/Glow Card (camera-facing, additive, no depth
    // write, soft radial, fades in with camera distance 15 -> 60 m, brightens x2.5 by 160 m, never shrinks below 5 mrad or
    // 6 pixels across, drawn after the volumetric fog), centred on the light
    static void GlowCard(Transform parent, Vector3 local)
    {
        var sh = Shader.Find("Campsite/Glow Card");
        if (sh == null) { Debug.LogWarning("[Lights] no Campsite/Glow Card shader: green light without its far glow"); return; }
        string path = Gen + "light_green_glow.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh; m.enableInstancing = true;
        m.SetColor("_Color", new Color(0.15f, 1f, 0.35f) * 2.5f);
        m.SetFloat("_Size", 0.6f); m.SetFloat("_MinAngle", 0.005f); m.SetFloat("_FadeNear", 15f); m.SetFloat("_FadeFar", 60f);
        m.SetFloat("_Falloff", 3f); m.SetFloat("_PullIn", 0.3f);
        // Cor 12-03 #18 ("make the green light a special case and boost the brightness of it significantly from far away"):
        // drawn after the fog now (it was under it: 185 m of lake fog left ~0.4 % of it), never under 6 px across, and x2.5
        // brighter from 60 to 160 m out (calm up close: still hidden inside 15 m, x1 at 60 m)
        m.SetFloat("_MinPixels", 6f); m.SetFloat("_BoostNear", 60f); m.SetFloat("_BoostFar", 160f); m.SetFloat("_Boost", 2.5f); m.SetFloat("_Haze", 0f);
        m.renderQueue = -1;   // the shader's own queue (Transparent+150, after the RED_SIM fog's Transparent+100)
        EditorUtility.SetDirty(m);
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad); q.name = "glow"; Object.DestroyImmediate(q.GetComponent<Collider>());
        q.transform.SetParent(parent, false); q.transform.localPosition = local; q.transform.localRotation = Quaternion.identity; q.transform.localScale = Vector3.one;
        var r = q.GetComponent<MeshRenderer>(); r.sharedMaterial = m;
        r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        GameObjectUtility.SetStaticEditorFlags(q, 0);   // its vertex shader needs the object's own centre: no static batching
    }

    // lamp spacing along the roads: each lamp's nearest neighbour (Cor: lit at least that far)
    static void LogSpacing(Transform lamps)
    {
        var ps = lamps.Cast<Transform>().Select(t => t.position).ToList();
        var nn = ps.Select(p => ps.Where(q => q != p).Select(q => Vector3.Distance(p, q)).DefaultIfEmpty(0).Min()).ToList();
        Debug.Log($"[Lights] lamp spacing: nearest neighbour {nn.Min():F0}-{nn.Max():F0} m, median {nn.OrderBy(x => x).ElementAt(nn.Count / 2):F0} m");
    }

    static VRCObjectPool Pool(Transform root, string name, int n, System.Func<int, GameObject> make)
    {
        var pg = new GameObject(name); pg.transform.SetParent(root, false);
        var pool = pg.AddComponent<VRCObjectPool>();
        var objs = new GameObject[n];
        for (int i = 0; i < n; i++)
        {
            objs[i] = make(i);
            objs[i].transform.SetParent(pg.transform, false);
            objs[i].transform.localPosition = new Vector3(i * 0.3f, -50f, 0);   // parked out of sight until spawned
        }
        pool.Pool = objs;
        return pool;
    }

    static GameObject Lantern(GameObject g, Renderer body, GameObject light, int kind, CampLights master, List<CampLantern> list, bool followSwitch)
    {
        var l = g.AddUdonSharpComponent<CampLantern>();
        l.master = master; l.lightObject = light; l.pointLight = light.GetComponent<PointLightVolumeInstance>(); l.body = body; l.kind = kind;
        l.baseIntensity = LanternI; l.fadeSeconds = 0.6f;   // Cor 12-02 round 3 #12/#13: one light for every lantern, fading on and off
        l.lit = followSwitch;   // table lanterns lit (on the board's switch); carried ones start out (Cor 12-02 #8), their Use lights them
        l.followSwitch = followSwitch;
        list.Add(l);
        return g;
    }

    // wooden lantern: pivot at the top of its handle ring (the tent kit's model), so the box hangs below it
    // table: stands on a picnic table, on the board's lights switch (kind 3); otherwise carried, its own Use only
    static GameObject WoodenLantern(string name, Mesh mesh, Material wood, Material glass, CampLights master, List<CampLantern> list, bool table)
    {
        var b = mesh.bounds;
        var g = Pickup(name, null, Vector3.zero, Quaternion.identity, new Vector3(Mathf.Max(b.size.x, 0.06f), b.size.y, Mathf.Max(b.size.z, 0.06f)), b.center, 0.7f, "Wooden lantern");
        var model = Model(g.transform, mesh, new[] { wood, glass }, PickupLayer);
        return Lantern(g, model.GetComponent<Renderer>(), PointLight(g.transform, new Vector3(0, -WoodenLightBelowTop, 0), Warm, LanternI, LanternSize, true, WeightLantern, master: false), table ? 3 : 2, master, list, table);
    }

    // two crates side by side, each with a display lantern on its lid and Interact handing out one of its pool
    static void CrateSpot(Transform root, string name, Vector2 at, Vector2 facing, GameObject cratePrefab, VRCObjectPool hPool, VRCObjectPool wPool,
                          Mesh hurricane, Mesh wooden, Material[] hMats, Material[] wMats)
    {
        var spot = new GameObject("Crates_" + name).transform; spot.SetParent(root, false);
        var fwd = new Vector3(facing.x, 0, facing.y).normalized; var right = Vector3.Cross(Vector3.up, fwd);
        spot.SetPositionAndRotation(new Vector3(at.x, Ground(at), at.y), Quaternion.LookRotation(fwd));
        for (int k = 0; k < 2; k++)
        {
            var pool = k == 0 ? hPool : wPool; if (pool == null) continue;
            var c = new GameObject(k == 0 ? "HurricaneCrate" : "WoodenCrate"); c.transform.SetParent(spot, false);
            c.transform.localPosition = new Vector3(k == 0 ? -0.45f : 0.45f, 0, 0); c.transform.localRotation = Quaternion.Euler(0, k == 0 ? -4 : 7, 0);
            float h = 0.45f;
            if (cratePrefab != null)
            {
                var m = (GameObject)PrefabUtility.InstantiatePrefab(cratePrefab, c.transform);
                m.transform.localPosition = Vector3.zero; m.transform.localRotation = Quaternion.identity;
                var rs = m.GetComponentsInChildren<Renderer>();
                if (rs.Length > 0) { var bb = rs[0].bounds; foreach (var r in rs) bb.Encapsulate(r.bounds); h = bb.max.y - c.transform.position.y; }
                CampsiteSeat.Seat(c.transform, CampsiteBuild.GroundY, c.transform.rotation, 4, 0.01f);
            }
            else
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube); cube.transform.SetParent(c.transform, false);
                cube.transform.localPosition = new Vector3(0, 0.22f, 0); cube.transform.localScale = new Vector3(0.6f, 0.45f, 0.45f);
            }
            var box = c.AddComponent<BoxCollider>(); box.center = new Vector3(0, h / 2 + 0.05f, 0); box.size = new Vector3(0.7f, h + 0.1f, 0.6f);
            // the display lantern on the lid (not a pickup), and where a new one appears: beside it
            var disp = new GameObject("display"); disp.transform.SetParent(c.transform, false);
            var dm = Model(disp.transform, k == 0 ? hurricane : wooden, k == 0 ? hMats : wMats, 0);
            disp.transform.localPosition = new Vector3(-0.13f, h + (k == 0 ? 0.005f : -wooden.bounds.min.y + 0.005f), -0.05f);
            disp.transform.localRotation = Quaternion.Euler(0, 25, 0);
            var sp = new GameObject("spawnAt").transform; sp.SetParent(c.transform, false);
            sp.localPosition = new Vector3(0.14f, h + (k == 0 ? 0.03f : -wooden.bounds.min.y + 0.03f), 0.02f);
            var cr = c.AddUdonSharpComponent<CampLanternCrate>();
            cr.pool = pool; cr.spawnAt = sp;
            UdonSharpEditorUtility.CopyProxyToUdon(cr);
            var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(cr);
            ub.interactText = k == 0 ? "Take a hurricane lantern" : "Take a wooden lantern"; ub.proximity = 2.5f;
            obstacles.Add(new Bounds(c.transform.position, new Vector3(0.8f, 1, 0.8f)));
        }
    }

    // ---- the camp options board (Cor 12-02 #11 #12 #13; flat UI since 12-03 #7) -------------------------------------
    // A sign on two posts beside the camp crates, facing the camp; its face is a flat world-space Unity UI canvas
    // (CampUI, 1.2 x 0.9 m, dark cards, Lato). Left card: Night and Rain toggle rows (pill switches; for everyone,
    // CampLights); right card: seven teleport rows (local). Each row is one uGUI Button whose onClick calls
    // UdonBehaviour.SendCustomEvent("_Click") on its CampUIButton (persistent listener), clicked with the VRChat laser.
    // No lights row (lamps always on, Cor 12-03), no phantom-pusher row, no eyebrow labels. Layout in canvas mm from
    // the top-left, mirrored by Tools~/board_mockup.py.
    const float FaceW = 1.2f, FaceH = 0.9f, FaceCY = 1.35f;
    public static readonly string[] TeleportNames = { "Bus stop", "Campfire", "Cooking table", "Cleanup spot", "Green-light dock", "Trail cabin", "River bridge" };

    static void Switch(GameObject g, Vector2 crates, Vector2 camp, CampLights master, Transform root)
    {
        var dir = (camp - crates).normalized; var side = CampsiteRoads.Right(dir);
        Vector2 at = crates + side * 2.2f;
        foreach (var q in new[] { crates + side * 2.2f, crates - side * 2.2f, crates + side * 3f, crates - side * 3f, crates - dir * 1.8f, crates + side * 3.8f, crates - side * 3.8f })
            if (Clear(q, 0.8f)) { at = q; break; }
        g.transform.SetPositionAndRotation(new Vector3(at.x, Ground(at), at.y), Quaternion.LookRotation(new Vector3(-dir.x, 0, -dir.y)));
        foreach (var c in g.GetComponents<Collider>()) Object.DestroyImmediate(c);   // a re-run: the old post's collider
        var wood = AssetDatabase.LoadAssetAtPath<Material>("Assets/Road/Generated/road_wood.mat");
        GameObject Part(string n, Transform parent, Vector3 pos, Vector3 size, Material m)
        {
            var c = GameObject.CreatePrimitive(PrimitiveType.Cube); c.name = n; Object.DestroyImmediate(c.GetComponent<Collider>());
            c.transform.SetParent(parent, false); c.transform.localPosition = pos; c.transform.localScale = size;
            if (m != null) c.GetComponent<Renderer>().sharedMaterial = m;
            return c;
        }
        var board = new GameObject("Board").transform; board.SetParent(g.transform, false);
        Part("post_l", board, new Vector3(-0.66f, 0.9f, 0.03f), new Vector3(0.08f, 1.8f, 0.08f), wood);
        Part("post_r", board, new Vector3(0.66f, 0.9f, 0.03f), new Vector3(0.08f, 1.8f, 0.08f), wood);
        Part("board", board, new Vector3(0, FaceCY, 0), new Vector3(1.3f, 0.98f, 0.04f), wood);
        Part("roof", board, new Vector3(0, FaceCY + 0.52f, -0.01f), new Vector3(1.46f, 0.04f, 0.16f), wood);
        var col = board.gameObject.AddComponent<BoxCollider>(); col.center = new Vector3(0, 0.95f, 0.045f); col.size = new Vector3(1.45f, 1.9f, 0.09f);   // solid to walk into; its front (z 0) stays behind the UI's own collider (z -22..-18 mm) so the laser hits the UI

        // the face: a world-space canvas just in front of the board (the canvas is seen from its -Z side, as a quad)
        var ui = CampUI.Canvas(board, "UI", FaceW * 1000, FaceH * 1000, true);
        ui.localPosition = new Vector3(0, FaceCY, -0.0225f);
        var cv = ui.transform;
        CampUI.Rounded(cv, "bg", 0, 0, 1200, 900, CampUI.Bg, 40);
        var left = CampUI.Rounded(cv, "card_switches", 24, 24, 520, 852, CampUI.Card, 28).transform;
        var right = CampUI.Rounded(cv, "card_teleports", 568, 24, 608, 852, CampUI.Card, 28).transform;

        CampUIButton Bind(Button b, string ev, Transform target)
        {
            var cb = b.gameObject.AddUdonSharpComponent<CampUIButton>();
            cb.master = master; cb.eventName = ev; cb.target = target;
            UdonSharpEditorUtility.CopyProxyToUdon(cb);
            var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(cb);
            UnityEventTools.AddStringPersistentListener(b.onClick, ub.SendCustomEvent, "_Click");
            return cb;
        }
        // a toggle row: label, a muted line under it, the pill on the right (track + knob, on and off copies shown by CampUIButton)
        CampUIButton Toggle(string n, float y, string label, string sub, Color onColor, string ev, bool on)
        {
            var b = CampUI.RowButton(left, n, 12, y, 496, 220, CampUI.Card, CampUI.RowHover, CampUI.RowPress, 20);
            var r = b.transform;
            CampUI.Label(r, "label", 32, 40, 280, 76, label, 60, CampUI.Ink, true);
            CampUI.Label(r, "sub", 32, 122, 280, 72, sub, 27, CampUI.Muted, false, TextAnchor.UpperLeft, 1.05f);
            var onTrack = CampUI.Rounded(r, "pill_on", 322, 66, 150, 88, onColor, 44).gameObject;
            CampUI.Rounded(onTrack.transform, "knob", 68, 6, 76, 76, CampUI.Knob, 38);
            var offTrack = CampUI.Rounded(r, "pill_off", 322, 66, 150, 88, CampUI.PillOff, 44).gameObject;
            CampUI.Rounded(offTrack.transform, "knob", 6, 6, 76, 76, CampUI.Knob, 38);
            var cb = Bind(b, ev, null);
            cb.showWhenOn = new[] { onTrack }; cb.showWhenOff = new[] { offTrack }; cb.on = on;
            onTrack.SetActive(on); offTrack.SetActive(!on);
            UdonSharpEditorUtility.CopyProxyToUdon(cb);
            return cb;
        }
        master.dayButton = Toggle("Night", 12, "Night", "For everyone here, fades over a minute", CampUI.Night, "_ToggleNight", master.night);
        CampUI.Rect(left, "divider", 32, 244, 456, 2, CampUI.Divider);
        master.rainButton = Toggle("Rain", 256, "Rain", "For everyone here, fades over a minute", CampUI.Rain, "_ToggleRain", master.raining);
        CampUI.Label(left, "note", 32, 720, 456, 110, "Street lamps and lanterns stay lit day and night.", 27, CampUI.Muted, false, TextAnchor.LowerLeft, 1.05f);

        // teleports: the targets sit under LightsKit/TeleportSpots, aimed at the other kits by AimTeleports
        var spots = new GameObject("TeleportSpots").transform; spots.SetParent(root, false);
        for (int i = 0; i < TeleportNames.Length; i++)
        {
            var t = new GameObject(TeleportNames[i]).transform; t.SetParent(spots, false);
            var b = CampUI.RowButton(right, "Teleport_" + i, 12, 12 + i * 118, 584, 110, CampUI.Row, CampUI.RowHover, CampUI.RowPress, 20);
            CampUI.Label(b.transform, "label", 28, 0, 360, 110, TeleportNames[i], 44, CampUI.Ink, true);
            var go = CampUI.Rounded(b.transform, "go", 386, 23, 170, 64, CampUI.Go, 32).transform;
            CampUI.Label(go, "text", 0, 0, 170, 64, "Teleport", 28, Color.white, true, TextAnchor.MiddleCenter);
            Bind(b, "", t);
        }
        obstacles.Add(new Bounds(g.transform.position + Vector3.up, new Vector3(1.6f, 2, 1.6f)));
        AimTeleports();
    }

    // ---- teleport targets ----------------------------------------------------------------------------------------
    // Where each teleport lands, from what is in the open scene (fallbacks from the layout when a kit is not in yet).
    // Run at the end of Place and again once every kit is in (ExportLocalTest, after the scene is saved and reopened).
    [MenuItem("Campsite/Lights/Aim teleports (open scene)")]
    public static void AimTeleportsMenu() { AimTeleports(); EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene()); }

    public static void AimTeleports()
    {
        var kit = GameObject.Find("LightsKit");
        var spots = kit != null ? kit.transform.Find("TeleportSpots") : null;
        if (spots == null) { Debug.LogWarning("[Lights] teleports: no LightsKit/TeleportSpots"); return; }
        Obstacles(spots);
        Physics.SyncTransforms();
        var log = new List<string>();
        var camp = CampsiteLayout.Camp;
        void Set(string n, Vector3 pos, Quaternion rot, string how)
        {
            var t = spots.Find(n); if (t == null) return;
            t.SetPositionAndRotation(pos, rot);
            log.Add($"{n} {how} {pos:F1}");
        }
        Bounds Box(GameObject go) { var rs = go.GetComponentsInChildren<Renderer>(); var b = new Bounds(go.transform.position, Vector3.zero); foreach (var r in rs) b.Encapsulate(r.bounds); return b; }

        // bus stop: the world's first spawn point (the shuttle stop pad), else the shuttle lamp
        var desc = Object.FindObjectOfType<VRC.SDK3.Components.VRCSceneDescriptor>();
        var sp = desc != null && desc.spawns != null ? desc.spawns.FirstOrDefault(t => t != null) : null;
        if (sp == null) { var bs = GameObject.Find("BusSpawns"); if (bs != null && bs.transform.childCount > 0) sp = bs.transform.GetChild(0); }
        if (sp != null) Set("Bus stop", sp.position + Vector3.up * 0.02f, Quaternion.Euler(0, sp.eulerAngles.y, 0), "spawn");
        else { var l = GameObject.Find("Lamp_Shuttle"); var c = l != null ? l.transform.position : new Vector3(CampsiteRoads.Turnaround.x, 0, CampsiteRoads.Turnaround.y); var s = StandNear(c, 1.5f, 6f, camp); Set("Bus stop", s.pos, s.rot, l != null ? "shuttle lamp" : "FALLBACK turnaround"); }

        // campfire: a few steps from the pit
        var fire = Object.FindObjectOfType<FireManager>(true);
        var pit = fire != null ? fire.pitPos : new Vector3(camp.x, Ground(camp), camp.y);
        { var s = StandNear(pit, 2.5f, 6f, new Vector2(spots.parent.position.x, spots.parent.position.z)); Set("Campfire", s.pos, s.rot, fire != null ? "fire pit" : "FALLBACK camp"); }

        // cooking table: beside the table
        var ck = GameObject.Find("CookingKit"); var tt = ck != null ? ck.transform.Find("Table") : null; var table = tt != null ? tt.gameObject : null;
        if (table != null) { var b = Box(table); var s = StandNear(b.center, Mathf.Max(b.extents.x, b.extents.z) + 0.5f, 6f, new Vector2(pit.x, pit.z)); Set("Cooking table", s.pos, s.rot, "table"); }
        else { var s = StandNear(pit, 4f, 9f, camp + Vector2.one * 4); Set("Cooking table", s.pos, s.rot, "FALLBACK near the fire"); }

        // cleanup spot: by the grabbers and bags
        var clean = GameObject.Find("CleanupSpot");
        if (clean != null) { var s = StandNear(clean.transform.position, 1.2f, 6f, camp); Set("Cleanup spot", s.pos, s.rot, "litter kit"); }
        else { var c = new Vector3(CampsiteRoads.Turnaround.x, 0, CampsiteRoads.Turnaround.y); var s = StandNear(c, CampsiteRoads.TurnaroundR + 1f, 12f, camp); Set("Cleanup spot", s.pos, s.rot, "FALLBACK turnaround"); }

        // green-light dock: on the planks, facing out to the lantern
        var stand = kit.transform.Find("GreenLightDock/stand");
        if (stand != null) Set("Green-light dock", stand.transform.position, stand.transform.rotation, "dock");
        else { var lc = CampsiteLayout.LakeCenter; var v = lc + new Vector2(-CampsiteLayout.LakeRadius.x * 1.12f, 8); var s = StandNear(new Vector3(v.x, 0, v.y), 0f, 4f, v, lc); Set("Green-light dock", s.pos, s.rot, "FALLBACK lake viewpoint"); }

        // trail cabin: a trail hut of the buildings kit, from the trail side
        var bk = GameObject.Find("BuildingsKit");
        var hut = bk != null ? bk.transform.Cast<Transform>().Where(t => t.name.StartsWith("Trail")).OrderBy(t => t.name).FirstOrDefault() : null;
        if (hut != null)
        {
            var b = Box(hut.gameObject); var c2 = new Vector2(b.center.x, b.center.z);
            var tp = CampsiteLayout.Trail.pts.OrderBy(q => (q - c2).sqrMagnitude).First();
            var s = StandNear(b.center, Mathf.Max(b.extents.x, b.extents.z) + 0.8f, 10f, tp); Set("Trail cabin", s.pos, s.rot, hut.name);
        }
        else { var tp = CampsiteLayout.Trail.pts[5]; var s = StandNear(new Vector3(tp.x, 0, tp.y), 0f, 4f, tp); Set("Trail cabin", s.pos, s.rot, "FALLBACK trail"); }

        // river bridge: on the deck of the footbridge nearest camp, along the trail; else on the trail before it
        var brs = CampsiteLayout.Bridges();
        if (brs.Count > 0)
        {
            var br = brs.OrderBy(x => (x.pos - camp).sqrMagnitude).First();
            float gy = Ground(br.pos);
            int mask = ~(1 << Foliage | 1 << PickupLayer | 1 << 4);
            var deckHit = Physics.RaycastAll(new Vector3(br.pos.x, gy + 12f, br.pos.y), Vector3.down, 24f, mask, QueryTriggerInteraction.Ignore)
                                 .Where(h => !(h.collider is TerrainCollider) && h.point.y < gy + 8f && h.point.y > gy - 6f)
                                 .OrderByDescending(h => h.point.y).Select(h => (RaycastHit?)h).FirstOrDefault();
            var along = new Vector3(br.dir.x, 0, br.dir.y);
            if (deckHit.HasValue) Set("River bridge", deckHit.Value.point + Vector3.up * 0.02f, Quaternion.LookRotation(along), "bridge deck");
            else { var q = br.pos - br.dir * (CampsiteLayout.RiverHalfWidth + 5f); Set("River bridge", new Vector3(q.x, Ground(q) + 0.02f, q.y), Quaternion.LookRotation(along), "trail before the bridge (no deck hit)"); }
        }
        Debug.Log("[Lights] teleports: " + string.Join("; ", log));
    }

    // a clear, dry, gentle spot r0..r1 from c (scored: near, flat, toward `prefer`), facing c (or `face` when given)
    static (Vector3 pos, Quaternion rot) StandNear(Vector3 c, float r0, float r1, Vector2 prefer, Vector2? face = null)
    {
        var c2 = new Vector2(c.x, c.z);
        Vector2 best = c2 + ((prefer - c2).sqrMagnitude > 1e-4f ? (prefer - c2).normalized : Vector2.right) * r0; float bs = -1e9f;
        for (float r = r0; r <= r1 + 1e-3f; r += 0.5f)
            for (int a = 0; a < (r < 1e-3f ? 1 : 24); a++)
            {
                var q = c2 + new Vector2(Mathf.Cos(a * Mathf.PI / 12), Mathf.Sin(a * Mathf.PI / 12)) * r;
                if (!Clear(q, 0.45f)) continue;
                if (CampsiteLayout.LakeE(q.x, q.y) < 1.03f || CampsiteLayout.River.Dist(q.x, q.y) < CampsiteLayout.RiverHalfWidth + 1.5f) continue;
                float slope = Mathf.Abs(Ground(q + Vector2.right * 0.5f) - Ground(q - Vector2.right * 0.5f)) + Mathf.Abs(Ground(q + Vector2.up * 0.5f) - Ground(q - Vector2.up * 0.5f));
                if (slope > 0.7f) continue;
                float score = -r - slope * 6f - (q - prefer).magnitude * 0.15f;
                if (score > bs) { bs = score; best = q; }
            }
        if (bs < -1e8f) Debug.LogWarning($"[Lights] teleports: no clear spot near {c}, using {best}");
        float y = Ground(best);
        var to = face.HasValue ? new Vector3(face.Value.x - best.x, 0, face.Value.y - best.y) : new Vector3(c.x - best.x, 0, c.z - best.y);
        if (face.HasValue && to.sqrMagnitude < 1e-4f) to = new Vector3(c.x - best.x, 0, c.z - best.y);
        return (new Vector3(best.x, y + 0.02f, best.y), Quaternion.LookRotation(to.sqrMagnitude > 1e-4f ? to : Vector3.forward));
    }

    // ---- rain (Cor 12-02 #12): RED_SIM GPU Rain's managers (by name: paid package, not in git) and the fire kit's
    static void Rain(CampLights m)
    {
        var ubs = new List<VRC.Udon.UdonBehaviour>();
        foreach (var b in Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b != null && b.GetType().Name == "RainParticleManager"))
        {
            VRC.Udon.UdonBehaviour ub = b is UdonSharpBehaviour usb ? UdonSharpEditorUtility.GetBackingUdonBehaviour(usb) : null;
            if (ub == null) ub = b.GetComponent<VRC.Udon.UdonBehaviour>();
            if (ub != null && !ubs.Contains(ub)) ubs.Add(ub);
        }
        m.rainManagers = ubs.ToArray();
        foreach (var b in Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b != null && b.GetType().Name == "RainParticleManager")) RainSettings(b, m);
        var fire = Object.FindObjectOfType<FireManager>(true);
        m.fire = fire; m.fireRainFull = fire != null && fire.rain > 0f ? fire.rain : 1f;
        Debug.Log($"[Lights] rain: {ubs.Count} RED_SIM rain manager(s), fire manager {(fire != null ? "found, rain " + fire.rain.ToString("F1") : "NONE")}; starts {(m.raining ? "raining" : "dry")}");
    }

    // Cor 12-03 #20 ("rain collides with physics objects / grabbables"). GPU Rain finds where drops land from a top-down
    // depth capture: a camera renders the manager's Surface Layers (prefab: Default, Water, Environment, so tables, the
    // tent, buildings, the bus, rocks and the ground already stop it; drops there make ripples) into a height map around
    // the head, refreshed when the head has moved ~0.6 m. Its second capture, "No Ripples" (stops drops, no rings), was
    // off in the prefab, and pickups are on VRChat's Pickup layer, so the rain fell through everything you can hold.
    // Now: No Ripples on, the Pickup layer, refreshed every frame (things move in your hands while you stand still), at
    // the main capture's resolution and height so the two share one height map (RED_SIM merges them: one extra camera
    // render of the pickups near you per frame, no extra texture). Not captured: players (an avatar re-render per frame
    // is too dear), the Foliage layer (trees and ground cover: rain keeps falling under the canopy, and 5k objects), and
    // anything transparent that writes no depth (lantern glass, the water: the lake has its own fix, RainLake).
    const int RainNoRippleLayers = 1 << PickupLayer;
    const int RainNoRippleEveryFrame = 1;   // RainCaptureMode.EveryFrame (Auto 0, SingleBake 2)
    static void RainSettings(MonoBehaviour b, CampLights m)
    {
        var so = new SerializedObject(b);
        SerializedProperty P(string f) { var p = so.FindProperty(f); if (p == null) Debug.LogWarning("[Lights] rain field missing " + f); return p; }
        int res = P("RippleCaptureResolution")?.intValue ?? 1024;
        float extra = P("RippleCaptureExtraHeight")?.floatValue ?? 10f;
        var p1 = P("NoRippleCapture"); if (p1 != null) p1.boolValue = true;
        var p2 = P("NoRippleSurfaceLayers"); if (p2 != null) p2.intValue = RainNoRippleLayers;
        var p3 = P("NoRippleCaptureMode"); if (p3 != null) p3.intValue = RainNoRippleEveryFrame;
        var p4 = P("NoRippleCaptureResolution"); if (p4 != null) p4.intValue = res;
        var p5 = P("NoRippleCaptureExtraHeight"); if (p5 != null) p5.floatValue = extra;
        var p6 = P("NoRippleTargetOverride"); if (p6 != null) p6.objectReferenceValue = null;
        // Keep Water (layer 4) out of the depth-only rain capture: Mochie Water & Underwater Visuals run a GrabPass,
        // which fails to allocate a color RT on a depth-only target. Lake rain collision is handled by RainLake below.
        var pSurf = P("SurfaceLayers");
        int surface = pSurf != null ? pSurf.intValue : 0;
        if (surface == 0) surface = (1 << 0) | (1 << 11);
        surface &= ~(1 << 4);
        if (pSurf != null) pSurf.intValue = surface;
        m.rainMat = P("RainMaterial")?.objectReferenceValue as Material;
        var resolve = P("SurfaceDepthResolveMaterial")?.objectReferenceValue as Material;
        so.ApplyModifiedPropertiesWithoutUndo();
        if (b is UdonSharpBehaviour usb) { try { UdonSharpEditorUtility.CopyProxyToUdon(usb); } catch (System.Exception e) { Debug.Log("[Lights] rain CopyProxyToUdon: " + e.Message); } }
        // U#'s proxy copy fails on RED_SIM's prefabs (CampsiteBuild.BuildWeather): also write the UdonBehaviour's own
        // variables (U# keeps an enum as Int32 and a LayerMask as LayerMask)
        CampsiteBuild.SetUdon(b, "SurfaceLayers", (LayerMask)surface);
        CampsiteBuild.SetUdon(b, "NoRippleCapture", true);
        CampsiteBuild.SetUdon(b, "NoRippleSurfaceLayers", (LayerMask)RainNoRippleLayers);
        CampsiteBuild.SetUdon(b, "NoRippleCaptureMode", RainNoRippleEveryFrame);
        CampsiteBuild.SetUdon(b, "NoRippleCaptureResolution", res);
        CampsiteBuild.SetUdon(b, "NoRippleCaptureExtraHeight", extra);
        EditorUtility.SetDirty(b);
        RainLake(resolve);
        Debug.Log($"[Lights] rain capture: ripple layers {surface} (0 = RED_SIM's default), no-ripple layers {RainNoRippleLayers} every frame at {res} px, +{extra} m; material {(m.rainMat != null ? m.rainMat.name : "NONE")}");
    }

    // Cor 12-03 #17 ("make it so that the rain collides with the water surface as well"): the lake's water is a transparent
    // sheet with no depth, so the rain's capture saw the lake bed and the drops fell through the water. The patched resolve
    // shader (Tools/redsim_rain_lake.py) ends a capture ray at the lake level where the ground it found is deeper, inside
    // this mask: one texel per cell of CampsiteBuild's water sheet (4 m cells, i and j -60..59 round LakeCenter, a cell
    // is water when any corner has LakeE <= 1.15), so dry hollows below the lake level elsewhere keep their ground. There
    // the surface is flat water: drops end on it with ripples and splashes. Set on the resolve material (the RED_SIM asset,
    // gitignored) on every export; the mask itself is ours (Generated/rain_lake_mask.asset, 120 x 120 R8, 14 KB).
    const float LakeCell = 4f; const int LakeCells = 120;
    static void RainLake(Material resolve)
    {
        if (resolve == null) { Debug.LogWarning("[Lights] rain: no surface resolve material, rain still falls through the lake"); return; }
        if (!resolve.HasProperty("_CampRainLake")) { Debug.LogWarning("[Lights] rain: resolve shader not patched (run Tools/redsim_rain_lake.py), rain still falls through the lake"); return; }
        var lc = CampsiteLayout.LakeCenter;
        var px = new Color32[LakeCells * LakeCells]; int wet = 0;
        for (int j = 0; j < LakeCells; j++)
            for (int i = 0; i < LakeCells; i++)
            {
                float x = lc.x + (i - LakeCells / 2) * LakeCell, z = lc.y + (j - LakeCells / 2) * LakeCell;
                float e = Mathf.Min(Mathf.Min(CampsiteLayout.LakeE(x, z), CampsiteLayout.LakeE(x + LakeCell, z)), Mathf.Min(CampsiteLayout.LakeE(x, z + LakeCell), CampsiteLayout.LakeE(x + LakeCell, z + LakeCell)));
                bool w = e <= 1.15f; if (w) wet++;
                px[j * LakeCells + i] = w ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 255);
            }
        string path = Gen + "rain_lake_mask.asset";
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (tex != null && (tex.width != LakeCells || tex.height != LakeCells || tex.format != TextureFormat.R8)) { AssetDatabase.DeleteAsset(path); tex = null; }
        bool fresh = tex == null;
        if (fresh) tex = new Texture2D(LakeCells, LakeCells, TextureFormat.R8, false, true);
        tex.name = "rain_lake_mask"; tex.filterMode = FilterMode.Point; tex.wrapMode = TextureWrapMode.Clamp; tex.anisoLevel = 0;
        tex.SetPixels32(px); tex.Apply(false, false);
        if (fresh) AssetDatabase.CreateAsset(tex, path); else EditorUtility.SetDirty(tex);
        AssetDatabase.SaveAssetIfDirty(tex);
        float x0 = lc.x - LakeCells / 2 * LakeCell, z0 = lc.y - LakeCells / 2 * LakeCell, inv = 1f / (LakeCells * LakeCell);
        resolve.SetTexture("_CampRainLakeMask", tex);
        resolve.SetVector("_CampRainLakeRect", new Vector4(x0, z0, inv, inv));
        resolve.SetVector("_CampRainLake", new Vector4(CampsiteBuild.LakeLevel, 1f, 0f, 0f));
        EditorUtility.SetDirty(resolve);
        Debug.Log($"[Lights] rain lake: level {CampsiteBuild.LakeLevel:F3}, {wet} of {LakeCells * LakeCells} mask cells water, mask from ({x0}, {z0}) {LakeCells * LakeCell} m square");
    }

    // crates: clear, level ground off the pavement and the path, near `near` (at camp also a little toward the camp centre)
    static Vector2 FreeSpot(Vector2 near, bool camp)
    {
        Vector2 best = near; float bestScore = -1e9f;
        for (int a = 0; a < 24; a++)
            for (float r = 0f; r <= 5f; r += 1f)
            {
                var q = near + new Vector2(Mathf.Cos(a * Mathf.PI / 12), Mathf.Sin(a * Mathf.PI / 12)) * r;
                if (!Clear(q, 1.0f) || CampsiteLayout.TrailDist(q.x, q.y) < 1.3f || CampsiteRoads.Edge(q.x, q.y) < 1.5f) continue;
                if ((q - CampsiteRoads.Turnaround).magnitude < CampsiteRoads.TurnaroundR + 1.6f) continue;   // outside the bollards
                float slope = Mathf.Abs(Ground(q + Vector2.right * 0.5f) - Ground(q - Vector2.right * 0.5f)) + Mathf.Abs(Ground(q + Vector2.up * 0.5f) - Ground(q - Vector2.up * 0.5f));
                float score = -r - slope * 8 - (camp ? (q - CampsiteLayout.Camp).magnitude * 0.2f : 0);
                if (score > bestScore) { bestScore = score; best = q; }
            }
        if (bestScore < -1e8f) Debug.LogWarning("[Lights] no clear crate spot near " + near);
        return best;
    }

    // where the walk-in footpath leaves the parking turnaround's edge. Since 3453f9a the footpath starts at the
    // turnaround's centre, so pts[0] gave a zero direction and the Trailhead lamp (and crate spot) had nowhere to go.
    static Vector2 TrailheadFoot()
    {
        var ta = CampsiteRoads.Turnaround;
        foreach (var q in CampsiteLayout.Footpath.pts) if ((q - ta).magnitude > CampsiteRoads.TurnaroundR + 1f) return q;
        return CampsiteLayout.Footpath.pts[CampsiteLayout.Footpath.pts.Count - 1];
    }

    // the Shuttle lamp: just outside the turnaround's rim (past the bollards) off the bus's front end, so it lights the bus
    // and the ground you step out onto; the Trailhead lamp stands at the bus's other end, by the footpath. The bus is the
    // scene's ShuttleBus (CampsiteRoadProps, front = its +Z), else the spot CampsiteRoadProps parks it on.
    static (Vector2 at, Vector2 along, string name) ShuttleLampSpot()
    {
        var ta = CampsiteRoads.Turnaround; float tr = CampsiteRoads.TurnaroundR;
        Vector2 busAt, busFwd;
        var bus = GameObject.Find("ShuttleBus");
        if (bus != null)
        {
            var bp = bus.transform.position; var bf = bus.transform.forward;
            busAt = new Vector2(bp.x, bp.z); busFwd = new Vector2(bf.x, bf.z).normalized;
        }
        else
        {   // CampsiteRoadProps: across the circle on the trail side, `outDir` toward where the footpath leaves it
            var outDir = (TrailheadFoot() - ta).normalized;
            busFwd = new Vector2(-outDir.y, outDir.x); busAt = ta + outDir * 2.6f - busFwd * 1.5f;
            Debug.LogWarning("[Lights] no ShuttleBus in the scene: Shuttle lamp placed from the road layout");
        }
        var front = busAt + busFwd * 5.5f;                       // the bus is ~12 m long
        var d = (front - ta).sqrMagnitude > 1e-4f ? (front - ta).normalized : busFwd;
        var at = ta + d * (tr + 1.6f);                            // bollards at tr + 0.5
        Debug.Log($"[Lights] Shuttle lamp: bus at {busAt}, heading {busFwd}, lamp at {at}");
        return (at, new Vector2(-d.y, d.x), "Shuttle");           // nudged along the rim if something is in the way
    }

    // street lamp spots: (position, road direction there, name)
    static List<(Vector2 at, Vector2 along, string name)> LampSpots()
    {
        var list = new List<(Vector2, Vector2, string)>();
        var camp = CampsiteRoads.Camp; var park = CampsiteRoads.Park; var loop = CampsiteRoads.LoopA; float hw = camp.half;
        Vector2 D(CampsiteRoads.Road r, float a) => CampsiteRoads.Dir(r, CampsiteRoads.IndexAt(r, a));
        void Side(CampsiteRoads.Road r, float a, int side, float off, string name)
        {
            var d = D(r, a); list.Add((CampsiteRoads.At(r, a) + CampsiteRoads.Right(d) * side * (r.half + off), d, name));
        }
        // the shuttle: beside the bus, which waits in the walk-in turnaround since 2378f2f (Cor 12-02 round 3 #17; the
        // lamp stood at the old stop on the park road, where only the sign and pad are left)
        float bd;
        list.Add(ShuttleLampSpot());
        Side(camp, 9, -1, 1.6f, "TurnOff");
        Side(camp, CampsiteRoads.KioskAlong + 7, 1, 3.8f, "Registration");
        float stubAt = 0; bd = 1e9f; var s0 = CampsiteRoads.Stub.line.pts[0];
        for (int i = 0; i < camp.line.pts.Count; i++) { float d = (camp.line.pts[i] - s0).magnitude; if (d < bd) { bd = d; stubAt = camp.s[i]; } }
        Side(camp, stubAt, 1, 1.6f, "LoopJunction");
        float cross = CampsiteRoadBuild.CrossAlong();
        // since 12-02 (3453f9a) the road ends at the walk-in parking before the trail (CrossAlong -100): no crossing lamp,
        // which landed at the road's start on the park road junction and was dropped; Midway then halves the rest of the road
        Side(camp, (stubAt + (cross >= 0 ? cross : camp.Length)) / 2, -1, 1.6f, "Midway");
        if (cross >= 0) Side(camp, cross + 5, 1, 1.6f, "TrailCrossing");
        Side(loop, loop.Length * 0.3f, -1, 1.2f, "LoopA_1");
        Side(loop, loop.Length * 0.72f, -1, 1.2f, "LoopA_2");
        var toilet = CampsiteRoads.ToiletA; var tf = (CampsiteRoads.Stub.line.pts[1] - toilet).normalized;
        list.Add((toilet + tf * 3.2f + CampsiteRoads.Right(tf) * 2.2f, CampsiteRoads.Right(tf), "Toilet"));
        var ta = CampsiteRoads.Turnaround; var foot = TrailheadFoot(); var toTa = (ta - foot).normalized;
        list.Add((foot - CampsiteRoads.Right(toTa) * 1.4f - toTa * 0.8f, CampsiteRoads.Right(toTa), "Trailhead"));
        return list;
    }
}

[InitializeOnLoad]
static class CampLightsHook
{
    static CampLightsHook()
    {
        EditorSceneManager.sceneSaving += (scene, path) =>
        {
            if (!CampsiteAuto.On) return;   // edit in place: saving never rebuilds (Cor 12-03)
            if (!path.Replace('\\', '/').EndsWith("Campsite/TestForestVRC.unity")) return;
            if (GameObject.Find("Woodcutting") == null) return;
            // already in: re-aim the teleports at whatever kits came in since (a later save sees them all)
            if (GameObject.Find("LightsKit") != null) { CampLightsSetup.AimTeleports(); if (GameObject.Find(CampCreditsBoard.Name) == null) CampCreditsBoard.Place(); return; }
            if (System.Environment.GetCommandLineArgs().Contains("-noLights")) return;
            CampLightsSetup.Place();
        };
    }
}
