using System;
using System.IO;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDK3.Editor.Builder;
using VRC.SDKBase.Editor;
using VRC.Editor;

// Local VRChat test of the test forest (no upload): a copy of the scene with a VRC world descriptor, a terrain
// collider, the CampTour script walking the player through the review viewpoints, exported to a .vrcw.
// Run: Unity -batchmode -executeMethod CampsiteVRC.ExportLocalTest   (result in Campsite/_vrc_build.txt)
public static class CampsiteVRC
{
    const string Scene = "Assets/Campsite/TestForest.unity", VrcScene = "Assets/Campsite/TestForestVRC.unity";
    const string WorldPrefab = "Packages/com.vrchat.worlds/Samples/UdonExampleScene/Prefabs/VRCWorld.prefab";
    static readonly string Result = Path.GetFullPath(Path.Combine(Application.dataPath, "../../_vrc_build.txt"));

    public static void ProgramAssets()
    {
        foreach (var n in new[] { "CampTour", "WoodPiece", "Axe", "AxeBlade", "FogDepthTest", "CampsiteWrapper" })
        {
            string asset = "Assets/Campsite/Scripts/" + n + ".asset";
            if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(asset) != null) continue;
            var pa = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
            pa.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Campsite/Scripts/" + n + ".cs");
            AssetDatabase.CreateAsset(pa, asset);
            AssetDatabase.SaveAssets();
        }
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync(new UdonSharp.Compiler.UdonSharpCompileOptions { IsEditorBuild = true });
    }

    // local .vrcw of the scene open in the editor, as it is (saved first); for testing from Cor's open editor over MCP
    // Test (Cor 12-01, "is culling baked?"): Umbra occlusion with the solid things as blockers (terrain, bus,
    // buildings, bridges, rocks, logs, stumps). Tree cards and plants are see-through, so they are only occludees.
    public static bool ForUpload;   // set from an open editor (no command line), e.g. over MCP
    // test only: 20 heavy dummy avatars + LoadTour (Assets/LoadTest), saved to TestForestLoad.unity, never the upload scene
    public static bool AvatarLoad;   // or -avatarLoad on the command line

    public static void BakeOcclusion()
    {
        var t0 = DateTime.Now;
        string[] solid = { "rock_moss", "tree_stump", "dead_tree_trunk", "Bus", "bus", "kiosk", "toilet", "Kiosk", "Toilet", "pier" };
        int occluders = 0, occludees = 0;
        foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>(true))
        {
            if (!(r is MeshRenderer) || r.GetComponentInParent<VRC.Udon.UdonBehaviour>() != null) continue;   // pickups move
            var flags = GameObjectUtility.GetStaticEditorFlags(r.gameObject) | StaticEditorFlags.OccludeeStatic;
            string path = r.transform.name + "/" + (r.transform.parent ? r.transform.parent.name : "");
            bool isSolid = solid.Any(s => path.Contains(s)) && !(r.sharedMaterials.Any(m => m && m.renderQueue >= 2450));
            if (isSolid) { flags |= StaticEditorFlags.OccluderStatic; occluders++; }
            GameObjectUtility.SetStaticEditorFlags(r.gameObject, flags); occludees++;
        }
        var terrain = UnityEngine.Object.FindObjectOfType<Terrain>();
        if (terrain) GameObjectUtility.SetStaticEditorFlags(terrain.gameObject, GameObjectUtility.GetStaticEditorFlags(terrain.gameObject) | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
        StaticOcclusionCulling.smallestOccluder = 3f; StaticOcclusionCulling.smallestHole = 0.25f; StaticOcclusionCulling.backfaceThreshold = 100;
        bool ok = StaticOcclusionCulling.Compute();
        EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
        Debug.Log("[Campsite] occlusion bake ok=" + ok + " occluders=" + occluders + " occludees=" + occludees + " in " + (DateTime.Now - t0).TotalSeconds.ToString("F0") + " s");
    }

    // 12-07: the SDK's own upload fires IVRCSDKBuildRequestedCallback, where VRC Light Volumes writes its shader stripping
    // config (the scene's unused light features compiled out of every LV shader); RunExportSceneResource skips those
    // callbacks, so local test builds compiled every feature in and measured slower than the uploaded world. Same step here.
    static void LVStrip(bool begin)
    {
        var t = System.Type.GetType("VRCLightVolumes.LightVolumeShaderFeatureConfig, red.sim.LightVolumes.Editor")
             ?? AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("VRCLightVolumes.LightVolumeShaderFeatureConfig")).FirstOrDefault(x => x != null);
        if (t == null) { Debug.LogWarning("[Campsite] LV shader feature config not found"); return; }
        const System.Reflection.BindingFlags f = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        if (begin) { var ok = t.GetMethod("PrepareBuild", f).Invoke(null, new object[] { false, true }); Debug.Log("[Campsite] LV shader stripping prepared: " + ok + " | " + File.ReadAllText("Packages/red.sim.lightvolumes/Shaders/LightVolumesBuildConfig.cginc")); }
        else t.GetMethod("FinishBuild", f).Invoke(null, null);
    }

    public static string BuildOpenScene()
    {
        EditorSceneManager.SaveOpenScenes();
        EditorPrefs.DeleteKey("lastVRCPath");
        VRC_SdkBuilder.shouldBuildUnityPackage = false;
        VRC_SdkBuilder.PreBuildBehaviourPackaging();
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        typeof(VRC_SdkBuilder).GetMethod("SetCurrentBuilder", flags).MakeGenericMethod(typeof(ISDKWorldBuilder)).Invoke(null, null);
        typeof(VRC_SdkBuilder).GetMethod("ClearCallbacks", flags)?.Invoke(null, null);
        LVStrip(true);
        bool exported; try { exported = VRC_SdkBuilder.RunExportSceneResource(); } finally { LVStrip(false); }
        if (!exported) return "export returned false";
        string path = UnityEngine.Networking.UnityWebRequest.UnEscapeURL(EditorPrefs.GetString("lastVRCPath"));
        File.WriteAllText(Result, "OK\n" + path + "\n");
        return "built " + path;
    }

    public static void ExportLocalTest()
    {
        try
        {
            CampsiteAuto.On = true;   // the only time the kit hooks run
            bool load = AvatarLoad || Environment.GetCommandLineArgs().Contains("-avatarLoad");
            string outScene = load ? CampsiteAvatarLoad.LoadScene : VrcScene;
            if (load && (ForUpload || Environment.GetCommandLineArgs().Contains("-forUpload"))) throw new Exception("-avatarLoad is test only, never with -forUpload");
            ProgramAssets();
            EditorSceneManager.OpenScene(Scene, OpenSceneMode.Single);
            var scene = EditorSceneManager.GetActiveScene();
            // test-only C# scripts and objects VRChat would strip anyway
            foreach (var n in new[] { "Main Camera", "LodLineup" }) { var g = GameObject.Find(n); if (g) UnityEngine.Object.DestroyImmediate(g); }
            foreach (var t in new[] { "ShotRunner", "ForceLod" })
                foreach (var b in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b != null && b.GetType().Name == t).ToArray())
                    UnityEngine.Object.DestroyImmediate(b);
            // ground to stand on
            var terrain = UnityEngine.Object.FindObjectOfType<Terrain>();
            if (terrain && !terrain.GetComponent<TerrainCollider>()) terrain.gameObject.AddComponent<TerrainCollider>().terrainData = terrain.terrainData;

            var cp = CampsiteLayout.Camp;
            var spawnPos = new Vector3(cp.x + 6, CampsiteBuild.GroundY(cp.x + 6, cp.y - 11) + 0.1f, cp.y - 11);
            var world = UnityEngine.Object.FindObjectOfType<VRCSceneDescriptor>()?.gameObject
                        ?? (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(WorldPrefab));
            world.transform.SetPositionAndRotation(spawnPos, Quaternion.identity);
            var rc = new GameObject("ReferenceCamera"); var cam = rc.AddComponent<Camera>();
            cam.enabled = false; cam.nearClipPlane = 0.05f; cam.farClipPlane = Environment.GetCommandLineArgs().Contains("-far1000") ? 1000f : 260f;   // the fog hides everything past ~220 m cam.clearFlags = CameraClearFlags.Skybox;
            var desc = world.GetComponent<VRCSceneDescriptor>(); if (desc) desc.ReferenceCamera = rc;
            bool Flag(string f) => Environment.GetCommandLineArgs().Contains(f);
            if (!Flag("-noPost")) CampsitePost.AddLayer(cam);
            else foreach (var v in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b != null && b.GetType().Name == "PostProcessVolume").ToArray()) UnityEngine.Object.DestroyImmediate(v.gameObject);
            if (Flag("-noProxies"))   // shadows are off: the trees' shadow-only meshes are dead weight
                foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>(true).Where(r => r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly).ToArray()) UnityEngine.Object.DestroyImmediate(r.gameObject);
            if (Flag("-fogLite"))     // coarser froxel grid: the fog is thick enough to hide it
                foreach (var m in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b != null && b.GetType().Name == "VolumetricFogManager"))
                {
                    var so = new SerializedObject(m);
                    void Set(string f, System.Action<SerializedProperty> a) { var p = so.FindProperty(f); if (p != null) a(p); }
                    Set("FroxelsPerDegree", p => p.floatValue = 0.33f); Set("DepthSlices", p => p.intValue = 64); Set("SamplesPerFroxel", p => p.intValue = 4); Set("AnalyticalLights", p => p.boolValue = false); if (Flag("-fogLite2")) { Set("PointLights", p => p.boolValue = false); Set("UnityDirectionalLights", p => p.boolValue = false); Set("BicubicFroxelFilter", p => p.boolValue = false); Set("LightVolumes", p => p.boolValue = false); }
                    so.ApplyModifiedPropertiesWithoutUndo();
                    CampsiteBuild.SetUdon(m, "FroxelsPerDegree", 0.33f); CampsiteBuild.SetUdon(m, "DepthSlices", 64); CampsiteBuild.SetUdon(m, "SamplesPerFroxel", 4); CampsiteBuild.SetUdon(m, "AnalyticalLights", false); if (Flag("-fogLite2")) { CampsiteBuild.SetUdon(m, "PointLights", false); CampsiteBuild.SetUdon(m, "UnityDirectionalLights", false); CampsiteBuild.SetUdon(m, "BicubicFroxelFilter", false); CampsiteBuild.SetUdon(m, "LightVolumes", false); }
                }
            foreach (var (flag, root) in new[] { ("-noRoad", "Roads"), ("-noTall", "GroundCoverTall"), ("-noPatches", "CarpetPatches"), ("-noForest", "Forest"), ("-noFloor", "ForestFloor") })   // test: cost of each layer
                if (Flag(flag)) { var g = GameObject.Find(root); if (g) UnityEngine.Object.DestroyImmediate(g); }
            if (Flag("-noFloor"))
            {
                var fo = GameObject.Find("Forest");
                if (fo) foreach (var lg in fo.GetComponentsInChildren<LODGroup>(true).Where(l => !l.name.StartsWith("fir_") && !l.name.StartsWith("Foreground") && l.name != "BigTree").ToArray()) UnityEngine.Object.DestroyImmediate(lg.gameObject);
            }
            // forest options for Cor (test flags): low plants to 22 m, needle wind off, carpet patches thin sooner
            if (Flag("-detail22")) { var t = UnityEngine.Object.FindObjectOfType<Terrain>(); if (t) t.detailObjectDistance = 22; }
            if (Flag("-noWind"))
                foreach (var m in UnityEngine.Object.FindObjectsOfType<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m && m.IsKeywordEnabled("_VERTEX_MANIPULATION_ON")).Distinct().ToArray())
                { m.DisableKeyword("_VERTEX_MANIPULATION_ON"); m.SetInt("_WindToggle", 0); EditorUtility.SetDirty(m); }   // the next Build sets it back
            if (Flag("-patchSooner"))
            {
                var pr = GameObject.Find("CarpetPatches");
                if (pr) foreach (var lg in pr.GetComponentsInChildren<LODGroup>(true))
                { var ls = lg.GetLODs(); if (ls.Length > 1) { ls[0].screenRelativeTransitionHeight *= 1.6f; lg.SetLODs(ls); } }
            }
            if (Flag("-impCloser"))   // Cor 12-01: impostors from ~40 m instead of ~55 m
            {
                var fo = GameObject.Find("Forest");
                if (fo) foreach (var lg in fo.GetComponentsInChildren<LODGroup>(true))
                {
                    var ls = lg.GetLODs(); if (ls.Length != 4) continue;
                    ls[1].screenRelativeTransitionHeight = 0.62f; ls[2].screenRelativeTransitionHeight = 0.55f; lg.SetLODs(ls);
                }
            }
            if (Flag("-rainNear"))   // rain drawn to 13 m around the player instead of 18 m (about half the drops)
                foreach (var m in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b != null && b.GetType().Name == "RainParticleManager"))
                {
                    var so = new SerializedObject(m); var p = so.FindProperty("DrawDistance"); if (p != null) p.floatValue = 13f; so.ApplyModifiedPropertiesWithoutUndo();
                    CampsiteBuild.SetUdon(m, "DrawDistance", 13f);
                }
            if (Flag("-rainLite"))   // RED_SIM's own lite drop programs, on a copy of the rain material (kept in the gitignored RED_SIM folder)
                foreach (var m in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b != null && b.GetType().Name == "RainParticleManager"))
                {
                    var so = new SerializedObject(m); var p = so.FindProperty("RainMaterial");
                    if (p == null || !(p.objectReferenceValue is Material src)) continue;
                    const string litePath = "Assets/RED_SIM/GPU Rain/Materials/Rain Lite (Campsite).mat";
                    AssetDatabase.DeleteAsset(litePath);
                    var lite = new Material(src); lite.SetFloat("_LiteMode", 1); lite.EnableKeyword("RAIN_LITE");
                    AssetDatabase.CreateAsset(lite, litePath);
                    p.objectReferenceValue = lite; so.ApplyModifiedPropertiesWithoutUndo();
                    CampsiteBuild.SetUdon(m, "RainMaterial", lite);
                }
            // Mochie tree material fixes, set on every export so an A/B run with -noEarlyClip / -grabOn does not linger
            foreach (var m in UnityEngine.Object.FindObjectsOfType<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m && m.HasProperty("_CampsiteEarlyClip")).Distinct().ToArray())
            {
                m.SetInt("_CampsiteEarlyClip", m.IsKeywordEnabled("_ALPHATEST_ON") && !Flag("-noEarlyClip") ? 1 : 0);
                m.SetShaderPassEnabled("GrabPass", Flag("-grabOn"));
                EditorUtility.SetDirty(m);
            }
            if (Flag("-fogBilinear"))   // RED_SIM fog: one bilinear froxel fetch instead of the 4-fetch B-spline
                foreach (var m in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b != null && b.GetType().Name == "VolumetricFogManager"))
                {
                    var so = new SerializedObject(m); var p = so.FindProperty("BicubicFroxelFilter"); if (p != null) p.boolValue = false; so.ApplyModifiedPropertiesWithoutUndo();
                    CampsiteBuild.SetUdon(m, "BicubicFroxelFilter", false);
                }
            {   // terrain details whose prefab lost its mesh (stale in an open editor) would silently drop out of the build
                var tr = UnityEngine.Object.FindObjectOfType<Terrain>();
                if (tr && tr.terrainData.detailPrototypes.Any(p => !p.Validate()))
                {
                    foreach (var p in tr.terrainData.detailPrototypes) if (p.prototype) AssetDatabase.ImportAsset(AssetDatabase.GetAssetPath(p.prototype), ImportAssetOptions.ForceUpdate);
                    tr.terrainData.RefreshPrototypes();
                    Debug.Log("[Campsite] terrain details re-imported, invalid now: " + tr.terrainData.detailPrototypes.Count(p => !p.Validate()));
                }
            }
            if (Flag("-noDetails")) { var t = UnityEngine.Object.FindObjectOfType<Terrain>(); if (t) t.drawTreesAndFoliage = false; }
            if (Flag("-noFog"))
                foreach (var g in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b != null && b.GetType().Name == "VolumetricFogManager").Select(b => b.transform.root.gameObject).Distinct().ToArray()) UnityEngine.Object.DestroyImmediate(g);
            if (Flag("-noRain"))
                foreach (var m in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b != null && b.GetType().Name == "RainParticleManager").Select(b => b.transform.root.gameObject).Distinct().ToArray()) UnityEngine.Object.DestroyImmediate(m);

            // -forUpload: the scene for Cor to Build & Publish from the VRChat SDK panel (no test tour, no local build)
            bool upload = ForUpload || Environment.GetCommandLineArgs().Contains("-forUpload");
            // tour: the forest viewpoints of the review shots, at foot height, facing their targets
            var shots = upload || load || Flag("-fogAvatarTest") ? new CampsiteBuild.TourShot[0] : CampsiteBuild.TourShots();
            if (!upload) {
            var tourGo = new GameObject("CampTour");
            var tour = tourGo.AddUdonSharpComponent<CampTour>();
            tour.spots = shots.Select(s => s.pos - new Vector3(0, 1.6f, 0)).ToArray();
            tour.facing = shots.Select(s => { var f = s.target - s.pos; f.y = 0; return Quaternion.LookRotation(f.sqrMagnitude > 1e-4f ? f : Vector3.forward); }).ToArray();
            UdonSharpEditorUtility.CopyProxyToUdon(tour);
            File.WriteAllText(Result + ".tour", string.Join("\n", shots.Select((s, i) => i + "\t" + s.name)));
            }

            if (Environment.GetCommandLineArgs().Contains("-noShadows"))   // test: overcast without sun shadows
                foreach (var l in UnityEngine.Object.FindObjectsOfType<Light>()) if (l.type == LightType.Directional) l.shadows = LightShadows.None;
            CampsiteWood.Setup();   // pickup firewood, sticks, cones, the axe, chopping blocks
            CampsiteAmbience.Setup();   // nature sounds: forest beds, river, lake, bird calls (Assets/Ambience)
            CampsiteSwim.Setup();       // swimming in the lake's deep water, underwater look and splashes (Assets/Swim)
            CampsiteFoley.Setup();      // footsteps for nearby players on forest floor, trail, road, moss and wood (Assets/Foley)
            if (!Environment.GetCommandLineArgs().Contains("-campSpawn")) CampsiteRoadSeats.Setup(world);   // arrive by shuttle: spawn standing in the bus by a seat (-padSpawn: on the stop pad)
            if (Flag("-fogAvatarTest")) FogAvatarTest(world);
            if (load) CampsiteAvatarLoad.Setup(world);
            {   // spawns set on the VRCWorld prefab instance are lost on save unless recorded as overrides
                var sd = world.GetComponent<VRCSceneDescriptor>();
                if (sd && PrefabUtility.IsPartOfPrefabInstance(sd)) PrefabUtility.RecordPrefabInstancePropertyModifications(sd);
            }
            EditorSceneManager.SaveScene(scene, outScene);
            EditorSceneManager.OpenScene(outScene, OpenSceneMode.Single);
            CampsiteInteract.Apply();   // food pickups, held pickups stop colliding (after every kit is in)
            CampsiteSwim.Muffle();      // under-water low-pass + duck on every non-water sound (after every kit is in)
            if (GameObject.Find("LightsKit") != null) CampLightsSetup.AimTeleports();   // teleport spots, once every kit they point at is in
            if (GameObject.Find("ShuttleBus") != null) CampCreditsBoard.Place();   // credits sign by the bus (Cor 12-03 #5), once every kit is in
            CampsiteTreeSeat.SinkOpenScene();   // tree roots onto the final terrain (lake banks)
            CampsiteTreeColliders.Apply();      // trunk capsules (Cor 12-02 round 3 #16), after the roots are sunk
            CampsiteLodFade.ApplyAll();         // every LOD group fades (after all kits are in)
            CampsiteMaterials.Apply();          // flat stand-ins wear CC0 mirror PBR sets (after all kits are in)
            CampsiteLvMaterials.Apply();        // every lit material reads VRC Light Volumes (after LodFade + mirror materials)
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
            if (Environment.GetCommandLineArgs().Contains("-lightVolume")) CampsiteLightVolume.Bake(EditorSceneManager.GetActiveScene());
            if (Environment.GetCommandLineArgs().Contains("-occlusion")) BakeOcclusion();

            if (!UpdateLayers.AreLayersSetup()) UpdateLayers.SetupEditorLayers();
            if (!UpdateLayers.IsCollisionLayerMatrixSetup()) UpdateLayers.SetupCollisionLayerMatrix();
            EnvConfig.ConfigurePlayerSettings();
            EditorPrefs.SetBool("VRC.SDKBase_StripAllShaders", false);
            if (upload)
            {
                EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
                File.WriteAllText(Result, "UPLOAD READY\n" + VrcScene + "\n");
                Debug.Log("[Campsite] upload scene ready: " + VrcScene);
                return;
            }
            EditorPrefs.DeleteKey("lastVRCPath");
            VRC_SdkBuilder.shouldBuildUnityPackage = false;
            VRC_SdkBuilder.PreBuildBehaviourPackaging();
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            typeof(VRC_SdkBuilder).GetMethod("SetCurrentBuilder", flags).MakeGenericMethod(typeof(ISDKWorldBuilder)).Invoke(null, null);
            typeof(VRC_SdkBuilder).GetMethod("ClearCallbacks", flags)?.Invoke(null, null);
            LVStrip(true);
            bool exported; try { exported = VRC_SdkBuilder.RunExportSceneResource(); } finally { LVStrip(false); }
            if (!exported) throw new Exception("RunExportSceneResource returned false");
            string path = UnityEngine.Networking.UnityWebRequest.UnEscapeURL(EditorPrefs.GetString("lastVRCPath"));
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) throw new Exception("No .vrcw produced (lastVRCPath='" + path + "')");
            File.WriteAllText(Result, "OK\n" + path + "\n");
            Debug.Log("[Campsite] exported " + path);
        }
        catch (Exception e)
        {
            File.WriteAllText(Result, "FAIL " + e.Message + "\n");
            Debug.LogError("[Campsite] export failed: " + e);
        }
        finally { CampsiteAuto.On = false; }
    }

    // -fogAvatarTest: two spawn points 24 m apart in the camp clearing, facing each other, a grey control cube beside
    // each, a red Unlit/Color cube (not in the depth texture) on the other side, and FogDepthTest flipping the fog's depth guard every 20 s.
    static void FogAvatarTest(GameObject world)
    {
        var c = CampsiteLayout.Camp; var pts = new Transform[2];
        const string umPath = "Assets/Campsite/Generated/fogtest_unlit.mat";
        var um = AssetDatabase.LoadAssetAtPath<Material>(umPath);
        if (um == null) { um = new Material(Shader.Find("Unlit/Color")); um.color = new Color(0.85f, 0.2f, 0.15f); AssetDatabase.CreateAsset(um, umPath); }
        for (int i = 0; i < 2; i++)
        {
            float x = c.x + (i == 0 ? -12f : 12f), z = c.y - 4f;
            var g = new GameObject("FogTestSpawn" + i); g.transform.position = new Vector3(x, CampsiteBuild.GroundY(x, z) + 0.1f, z);
            g.transform.rotation = Quaternion.LookRotation(i == 0 ? Vector3.right : Vector3.left); pts[i] = g.transform;
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube); cube.name = "FogTestCube" + i;
            cube.transform.position = g.transform.position + new Vector3(0, 0.9f, 1.6f); cube.transform.localScale = new Vector3(0.6f, 1.8f, 0.6f);
            var unlit = GameObject.CreatePrimitive(PrimitiveType.Cube); unlit.name = "FogTestUnlit" + i;   // no ShadowCaster pass: not in the depth texture, like the avatars Cor saw
            unlit.transform.position = g.transform.position + new Vector3(0, 0.9f, -1.6f); unlit.transform.localScale = new Vector3(0.6f, 1.8f, 0.6f);
            unlit.GetComponent<Renderer>().sharedMaterial = um;
        }
        var d = world.GetComponent<VRCSceneDescriptor>(); d.spawns = pts; d.spawnOrder = VRC.SDKBase.VRC_SceneDescriptor.SpawnOrder.Sequential;
        var t = new GameObject("FogDepthTest").AddUdonSharpComponent<FogDepthTest>(); t.spots = pts;
        UdonSharpEditorUtility.CopyProxyToUdon(t);
        Debug.Log("[Campsite] fog avatar test set up");
    }
}
