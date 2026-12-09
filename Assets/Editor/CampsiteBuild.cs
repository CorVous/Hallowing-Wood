using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Profiling;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Builds the fir prefabs (LOD0-2 + impostor, instanced materials), the test forest scene, and renders
// review shots with render stats. Run: Unity -batchmode -executeMethod CampsiteBuild.BuildAndRender
public static class CampsiteBuild
{
    const string Dir = "Assets/Campsite/";
    const string Trees = Dir + "Trees/";
    static readonly string RenderDir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../renders/unity"));
    static readonly string[] Variants = { "fir_v1", "fir_v2", "fir_v3", "fir_v4", "fir_v5", "fir_v6" }; // 1-3 low-branched edge trees, 4-6 high-crowned interior trees

    static GameObject bigTree;
    // -mochieTrees on the command line: needles, bark and core on Mochie Standard instead of the Campsite shaders
    const int FoliageLayer = 23;
    const float RainDensity = 14f;   // drops per cubic metre; the Rain prefab ships at 24
    static bool MochieTrees => System.Environment.GetCommandLineArgs().Contains("-mochieTrees");

    static Material MochieMat(string name, Texture2D albedo, Texture2D normal, Color tint, bool cutout)
    {
        return Mat(name, "Mochie/Standard (LOD Fade)", m =>
        {
            m.SetTexture("_MainTex", albedo); m.SetTexture("_NormalMap", normal); m.SetColor("_Color", tint);
            m.SetInt("_BlendMode", cutout ? 1 : 0); m.SetFloat("_Cutoff", 0.4f);
            m.SetInt("_Culling", cutout ? 0 : 2);
            if (m.HasProperty("_Roughness")) m.SetFloat("_Roughness", 0.85f);
            m.SetInt("_ReflectionsToggle", 0); m.SetInt("_SpecularHighlightsToggle", 0);
            m.SetInt("_Subsurface", cutout ? 1 : 0);
            m.SetColor("_ScatterCol", new Color(0.3f, 0.4f, 0.16f)); m.SetFloat("_ScatterIntensity", 0.45f); m.SetFloat("_ScatterAmbient", 0f); m.SetFloat("_ScatterPow", 3f);
            if (cutout)
            {   // gentle sway from Mochie's built-in wind (world-space noise, so neighbouring trees move differently)
                m.SetInt("_VertexManipulationToggle", 1); m.SetInt("_WindToggle", 1); m.SetInt("_WindLayers", 2);
                m.SetFloat("_WindStrength", 0.12f); m.SetVector("_WindDirection", new Vector4(1f, 0.15f, 0.6f, 0));
                m.SetTexture("_WindNoiseTex", AssetDatabase.LoadAssetAtPath<Texture2D>("Packages/com.mochie.shaders/Unity/Textures/NoiseTex.png"));
            }
            Mochie.StandardEditor.SetBlendMode(m);
            // no SSR here, so Mochie's "_StandardGrab" screen copy is wasted every frame: its editor turns the pass off,
            // but materials made by script never went through the editor
            m.SetShaderPassEnabled("GrabPass", false);
            m.SetInt("_CampsiteEarlyClip", cutout && !System.Environment.GetCommandLineArgs().Contains("-noEarlyClip") ? 1 : 0);
            foreach (var k in m.shaderKeywords) m.DisableKeyword(k);
            if (cutout) m.EnableKeyword("_ALPHATEST_ON");
            if (normal) m.EnableKeyword("_NORMALMAP_ON");
            if (cutout) m.EnableKeyword("_SUBSURFACE_ON");
            if (cutout) m.EnableKeyword("_VERTEX_MANIPULATION_ON");
        });
    }

    [System.Serializable] class ImpMeta { public int frames; public float width_m, height_m, tree_height, radius; }

    public static void BuildAndRender()
    {
        Build();
        RenderShots();
    }

    [MenuItem("Campsite/Build test forest")]
    public static void Build()
    {
        AssetDatabase.Refresh();
        // compile the Udon programs first: copying inspector values into an UdonBehaviour needs its program
        CampsiteVRC.ProgramAssets();
        Directory.CreateDirectory(Dir + "Generated");
        var prefabs = Variants.Select(BuildTree).ToArray();
        bigTree = BuildTree("fir_big");
        BuildScene(prefabs);
        AssetDatabase.SaveAssets();
    }

    static Material Mat(string name, string shader, System.Action<Material> setup)
    {
        string path = Dir + "Generated/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find(shader)); AssetDatabase.CreateAsset(m, path); }
        m.shader = Shader.Find(shader);
        setup(m);
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    static Texture2D Tex(string file) => AssetDatabase.LoadAssetAtPath<Texture2D>(Trees + file);

    static Material foliage, bark, core;
    const bool SunShadows = false;   // matches sun.shadows in BuildScene (overcast, shadows off)

    static GameObject BuildTree(string v)
    {
        if (MochieTrees)
        {
            foliage = MochieMat("fir_foliage_mochie", Tex("fir_albedo.png"), Tex("fir_normal.png"), new Color(0.52f, 0.55f, 0.47f), cutout: true);
            bark = MochieMat("fir_bark_mochie", Tex("fir_tree_01_bark_diff_2k.png"), Tex("fir_tree_01_bark_nor_gl_2k.png"), Color.white, cutout: false);
            core = MochieMat("fir_core_mochie", null, null, new Color(0.045f, 0.07f, 0.032f), cutout: false);
        }
        else
        {
            foliage = Mat("fir_foliage", "Campsite/Foliage", m => { m.SetTexture("_MainTex", Tex("fir_albedo.png")); m.SetTexture("_BumpMap", Tex("fir_normal.png")); m.SetFloat("_Value", 0.85f); });
            bark = Mat("fir_bark", "Campsite/Bark", m => { m.SetTexture("_MainTex", Tex("fir_tree_01_bark_diff_2k.png")); m.SetTexture("_BumpMap", Tex("fir_tree_01_bark_nor_gl_2k.png")); });
            core = Mat("fir_core", "Campsite/Core", m => m.SetColor("_Color", new Color(0.045f, 0.07f, 0.032f)));
        }
        var imp = Mat(v + "_impostor", "Campsite/Impostor", m => { m.SetTexture("_MainTex", Tex(v + "_imp_albedo.png")); m.SetTexture("_BumpMap", Tex(v + "_imp_normal.png")); m.SetFloat("_Value", 1.3f); });

        var meta = JsonUtility.FromJson<ImpMeta>(File.ReadAllText(Trees + v + "_impostor.json"));
        string meshPath = Dir + "Generated/" + v + "_impostor_quad.asset";
        var quad = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
        if (quad == null) { quad = new Mesh(); AssetDatabase.CreateAsset(quad, meshPath); }
        quad.Clear();
        float w = meta.width_m / 2, h = meta.height_m;
        quad.vertices = new[] { new Vector3(-w, 0, 0), new Vector3(w, 0, 0), new Vector3(w, h, 0), new Vector3(-w, h, 0) };
        quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
        quad.normals = Enumerable.Repeat(Vector3.back, 4).ToArray();
        quad.tangents = Enumerable.Repeat(new Vector4(1, 0, 0, -1), 4).ToArray();
        quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        quad.bounds = new Bounds(new Vector3(0, h / 2, 0), new Vector3(2 * w, h, 2 * w));
        EditorUtility.SetDirty(quad);

        var root = new GameObject(v);
        var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Trees + v + ".fbx"));
        model.transform.SetParent(root.transform, false);
        PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        foreach (var auto in model.GetComponentsInChildren<LODGroup>()) Object.DestroyImmediate(auto); // Unity's own _LODn group
        var lods = new List<Renderer>[4];
        for (int i = 0; i < 4; i++) lods[i] = new List<Renderer>();
        foreach (var r in model.GetComponentsInChildren<MeshRenderer>())
        {
            string n = r.name;
            r.sharedMaterial = n.Contains("_cards") ? foliage : n.Contains("_bark") ? bark : core;
            int lod = n.EndsWith("LOD1") ? 1 : n.EndsWith("LOD2") ? 2 : 0;
            r.shadowCastingMode = ShadowCastingMode.Off; // shadows come from the LOD2 proxy below
            r.lightProbeUsage = LightProbeUsage.Off;
            r.lightProbeUsage = LightProbeUsage.BlendProbes;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            lods[lod].Add(r);
        }
        // shadow proxy: copies of the LOD2 meshes, shadow-only, outside the LOD group (so every tree inside the
        // shadow distance casts a cheap shadow whatever LOD it shows). The sun casts no shadows now (overcast), so
        // they would only be culled every frame for nothing: build them only when SunShadows is on.
        if (SunShadows)
        {
            var proxy = new GameObject(v + "_shadow_proxy").transform;
            proxy.SetParent(root.transform, false);
            foreach (var r in lods[2])
            {
                var c = Object.Instantiate(r.gameObject, proxy);
                c.name = r.name + "_shadow";
                c.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation); c.transform.localScale = r.transform.lossyScale;
                var cr = c.GetComponent<MeshRenderer>();
                cr.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            }
        }
        // one renderer per LOD: cards, bark and core merged into one mesh with a submesh per material. Same draw
        // calls (instancing works per submesh) but a third of the renderers for the CPU to cull and fade.
        for (int li = 0; li < 3; li++)
        {
            var byMat = lods[li].GroupBy(r => r.sharedMaterial).ToArray();
            var parts = new List<CombineInstance>();
            foreach (var g in byMat)
            {
                var one = new Mesh { indexFormat = IndexFormat.UInt32 };
                one.CombineMeshes(g.Select(r => new CombineInstance { mesh = r.GetComponent<MeshFilter>().sharedMesh, transform = root.transform.worldToLocalMatrix * r.transform.localToWorldMatrix }).ToArray(), true, true);
                parts.Add(new CombineInstance { mesh = one, transform = Matrix4x4.identity });
            }
            string mp = Dir + "Generated/" + v + "_LOD" + li + "_merged.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(mp);
            if (mesh == null) { mesh = new Mesh(); AssetDatabase.CreateAsset(mesh, mp); }
            mesh.Clear(); mesh.indexFormat = IndexFormat.UInt32;
            mesh.CombineMeshes(parts.ToArray(), false, false); mesh.RecalculateBounds();
            foreach (var pc in parts) Object.DestroyImmediate(pc.mesh);
            EditorUtility.SetDirty(mesh);   // no Slim: compressed card UVs/alpha lost the needles (12-02)
            var go = new GameObject(v + "_LOD" + li);
            go.transform.SetParent(root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = byMat.Select(g => g.Key).ToArray();
            mr.shadowCastingMode = ShadowCastingMode.Off; mr.lightProbeUsage = LightProbeUsage.BlendProbes; mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            lods[li] = new List<Renderer> { mr };
        }
        Object.DestroyImmediate(model);
        var impGo = new GameObject(v + "_impostor");
        impGo.transform.SetParent(root.transform, false);
        impGo.AddComponent<MeshFilter>().sharedMesh = quad;
        var ir = impGo.AddComponent<MeshRenderer>();
        ir.sharedMaterial = imp; ir.shadowCastingMode = ShadowCastingMode.Off; ir.reflectionProbeUsage = ReflectionProbeUsage.Off;
        lods[3].Add(ir);

        var lg = root.AddComponent<LODGroup>();
        float[] h0 = { 0.9f, 0.5f, 0.4f, 0.01f };  // impostor from ~55 m for a 30 m tree: the fog hides the flattening
        lg.SetLODs(Enumerable.Range(0, 4).Select(i => new LOD(h0[i], lods[i].ToArray()) { fadeTransitionWidth = 0.12f }).ToArray());
        lg.fadeMode = LODFadeMode.CrossFade;
        lg.animateCrossFading = true; // only trees switching right now use the dithered variant
        lg.RecalculateBounds();

        var prefab = PrefabUtility.SaveAsPrefabAsset(root, Dir + "Generated/" + v + ".prefab");
        Object.DestroyImmediate(root);
        return prefab;
    }

    // ---- scene ---------------------------------------------------------------------------------
    // west (left on Cor's map) high, falling east toward the lake, which sits in an extra dip
    static float Tilt(float x, float z)
    {
        float slope = -x * 0.03f;                                   // about 18 m across the 600 m map
        float e = CampsiteLayout.LakeE(x, z);
        float dip = -5f * (1 - Mathf.SmoothStep(0, 1, (e - 0.6f) / 1.8f));
        return slope + dip;
    }

    static float BaseY(float x, float z) => Tilt(x, z) +
        (Mathf.PerlinNoise(x * 0.012f + 31, z * 0.012f + 7) - 0.5f) * 6f + (Mathf.PerlinNoise(x * 0.05f, z * 0.05f) - 0.5f) * 0.8f;

    public static float LakeLevel => BaseY(CampsiteLayout.LakeCenter.x, CampsiteLayout.LakeCenter.y) - 0.3f;
    public static float RiverWater(int i) { var p = CampsiteLayout.River.pts[i]; return BaseY(p.x, p.y) - 0.9f; }

    // the ground before the roads are graded in: base terrain with the camp flattened
    public static float PreRoadY(float x, float z)
    {
        float y = BaseY(x, z);
        var c = CampsiteLayout.Camp;
        return Mathf.Lerp(BaseY(c.x, c.y), y, Mathf.SmoothStep(0, 1, (CampsiteLayout.CampDist(x, z) - 12) / 25));
    }

    // [wrap] the ground everyone reads: GroundRaw made periodic in the last metres of each side (CampsiteWrap: the west
    // band copies the east one 17.1 m higher, the north band copies the south one), then the trail rut on top
    public static float GroundY(float x, float z) => CampsiteWrap.Periodic(groundRaw, x, z) - CampsiteTrailRut.Depth(x, z);
    static readonly System.Func<float, float, float> groundRaw = GroundRaw;   // [wrap] one delegate, not one per call

    static float GroundRaw(float x, float z)   // [wrap] was GroundY (minus the rut, now added after the wrap)
    {
        float y = PreRoadY(x, z);
        // roads, pads and site areas graded flat across, banks easing back over 7 m; the terrain dips 6 cm
        // under pavement so the road mesh (CampsiteRoadBuild) never has terrain poking through it
        float re = CampsiteRoads.Edge(x, z, out int ri);
        if (ri >= 0 && re < 8.5f)
        {
            float h = CampsiteRoads.SurfaceY(x, z, PreRoadY);
            if (CampsiteRoads.IsPavement(ri)) h -= 0.06f * (1 - Mathf.SmoothStep(0, 1, (re + 0.5f) / 0.6f));
            y = Mathf.Lerp(h, y, Mathf.SmoothStep(0, 1, (re - 0.8f) / 7f));
        }
        // river channel: bed 1.2 m under the water, banks rising 0.45 m per metre
        float dr = CampsiteLayout.River.Dist(x, z, out int ni);
        if (ni >= 0 && dr < 16)
        {
            float w = RiverWater(ni);
            float target = w - 1.2f + Mathf.Max(0, dr - (CampsiteLayout.RiverHalfWidth - 1.5f)) * 0.45f;
            y = Mathf.Lerp(y, Mathf.Min(y, target), 1 - Mathf.SmoothStep(0, 1, (dr - 11) / 5));
        }
        // lake basin under a flat water level
        float e = CampsiteLayout.LakeE(x, z);
        if (e < 1.35f)
        {
            float L = LakeLevel;
            float bank = CampsiteLayout.LakeBank(x, z);
            float target = e < 0.95f ? L - 0.4f - 2.4f * Mathf.SmoothStep(0, 1, (0.95f - e) / 0.6f) : L - 0.4f + (e - 0.95f) * bank;
            y = Mathf.Lerp(y, Mathf.Min(y, target), 1 - Mathf.SmoothStep(0, 1, (e - 1.15f) / 0.2f));
            // ...and a low shore berm past the waterline: where the land outside is naturally under the water level (the
            // east side), the lake would spill past its outline onto the water sheet's square edge (12-02 top-down).
            // Ramp the berm smoothly up from the lakebed across e = (es - 0.10)..es so it never forms a vertical cliff
            // right at the waterline (which rasterized into 0.58 m stair-steps along the east shore).
            float es = 0.95f + 0.4f / bank;
            if (e > es - 0.10f)
            {
                float berm = L - 0.02f + (e - es) * bank * 0.5f;
                float bermW = Mathf.SmoothStep(0, 1, (e - (es - 0.10f)) / 0.10f) * (1 - Mathf.SmoothStep(0, 1, (e - 1.2f) / 0.15f));
                y = Mathf.Max(y, Mathf.Lerp(y, berm, bermW));
            }
            // where the trail runs through the lake, keep it a shallow wade 15 cm under the water
            float dt = CampsiteLayout.TrailDist(x, z);
            if (dt < 5) y = Mathf.Max(y, Mathf.Lerp(L - 0.15f, y, Mathf.SmoothStep(0, 1, (dt - 1.6f) / 3f)));
        }
        return y;   // [wrap] the worn trail rut (Cor 12-02 walkthrough #20) is subtracted in GroundY, after the wrap
    }

    static Material Std(string name, Color c, float smooth = 0.05f)
    {
        return Mat(name, "Standard", m => { m.color = c; m.SetFloat("_Glossiness", smooth); });
    }

    static GameObject Prim(PrimitiveType t, string name, Vector3 pos, Vector3 scale, Quaternion rot, Material m, Transform parent)
    {
        var g = GameObject.CreatePrimitive(t); g.name = name;
        Object.DestroyImmediate(g.GetComponent<Collider>());
        g.transform.SetParent(parent); g.transform.SetPositionAndRotation(pos, rot); g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = m;
        GameObjectUtility.SetStaticEditorFlags(g, StaticEditorFlags.BatchingStatic);
        return g;
    }

    static void BuildScene(GameObject[] prefabs)
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        CampsiteSeat.ClearCache();   // footprints of the clump meshes rebuilt below
        CampsiteTreeSeat.ClearCache();   // tree root points, from the tree meshes rebuilt this run
        // ground: terrain with four scanned layers
        CampsiteGround.BuildTerrain(GroundY);

        // campsite props (static batched)
        var camp = new GameObject("Campsite").transform;
        var stone = Std("stone", new Color(0.33f, 0.32f, 0.3f), 0.15f);
        var log = Std("log", new Color(0.3f, 0.2f, 0.12f));
        var ash = Std("ash", new Color(0.06f, 0.055f, 0.05f));
        // (the plain orange prism tent that stood here is gone: Cor 12-03 round 5 #4; the real tent is the CampfireTent kit)
        var cp = CampsiteLayout.Camp;
        camp.position = new Vector3(cp.x, GroundY(cp.x, cp.y), cp.y);

        BuildWater();
        BuildBridges();
        CampsiteRoadBuild.Build();   // park road, campground road, loop A, junctions (Assets/Road)

        // forest: Poisson disc, clearing around the fire, a path to the north
        var forest = new GameObject("Forest").transform;
        var rng = new System.Random(7);
        var pts = Poisson(rng, 560, System.Environment.GetCommandLineArgs().Contains("-treesWider") ? 7.3f : 6.8f, 30);   // -treesWider: test option for Cor   // ~20% fewer trees, each a bit bigger (frame time)
        var edgeTrees = prefabs.Take(3).ToArray(); var innerTrees = prefabs.Skip(3).ToArray();
        var bridgesAt = CampsiteLayout.Bridges().Select(b => b.pos).ToList();
        var keepClear = ShotList(Vector3.zero).Where(sh => sh.pos.y < 100 && sh.pos.x < 1000).Select(sh => new Vector2(sh.pos.x, sh.pos.z)).ToList();
        int count = 0;
        foreach (var p in pts)
        {
            float x = p.x - 280, z = p.y - 280;
            float dc = CampsiteLayout.CampDist(x, z), dt = CampsiteLayout.TrailDist(x, z), dr = CampsiteLayout.River.Dist(x, z), e = CampsiteLayout.LakeE(x, z);
            if (dc < 22 || dt < 2.8f || CampsiteRoads.Edge(x, z) < 4.5f || dr < CampsiteLayout.RiverHalfWidth + 4 || e < 1.12f || CampsiteLayout.BigTreeDist(x, z) < CampsiteBigTree.TreeClear) continue;   // big tree: keep out of its crown
            var here = new Vector2(x, z);
            if (bridgesAt.Any(b => (b - here).magnitude < 16) || keepClear.Any(k => (k - here).magnitude < 6)) continue;
            // low-branched firs where there is light (camp, river, lake), but never hanging over the trail
            bool edge = (dc < 45 || dr < 16 || e < 1.35f) && dt > 7;
            PlaceTree(edge ? edgeTrees : innerTrees, rng, forest, x, z, ref count);
        }
        // foreground trees at the camp edge, and the big tree
        PlaceTree(edgeTrees, rng, forest, cp.x + 19, cp.y + 9, ref count, "Foreground_A");
        PlaceTree(edgeTrees, rng, forest, cp.x - 18, cp.y - 12, ref count, "Foreground_B");
        var big = (GameObject)PrefabUtility.InstantiatePrefab(bigTree, forest);
        big.name = "BigTree";
        CampsiteBigTree.Place(big.transform, GroundY);   // x2 (Cor 12-02), sunk so no root tip floats, footprint measured
        count += CampsiteWrap.Trees(forest, GroundY);   // [wrap] trees out to the terrain edge, the copied bands' trees copied too
        Debug.Log("[Campsite] tree roots: " + CampsiteTreeSeat.Audit(GroundY));

        BuildWeather();

        // forest floor: rocks, logs, stumps, branches, ferns, the fire pit
        CampsiteGround.Scatter(forest, GroundY);
        CampsiteGroundCover.Build(Object.FindObjectOfType<Terrain>(), forest, GroundY);   // moss, low plants, shrubs
        // vegetation on its own layer (23 "Foliage"): the rain's surface capture renders Default/Water/Environment,
        // so it no longer re-renders tens of thousands of plants each time it refreshes; drops land on the ground
        foreach (var n in new[] { "Forest", "ForestFloor", "GroundCoverTall", "CarpetPatches" })
        {
            var g = GameObject.Find(n); if (g == null) continue;
            foreach (var t in g.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = FoliageLayer;
        }
        CampsitePlaceholders.Build(CampsiteLayout.Camp, GroundY);   // stand-ins for Cor's points / food items
        // baked ground AO under every tree and prop
        var terrainC = Object.FindObjectOfType<Terrain>();
        CampBoulders.Place(GroundY);   // big mossy boulder scans (Assets/Boulders), seated, floor cleared under them
        CampsiteBigTree.Clear(terrainC);   // nothing inside the big tree's trunk or roots, no trees in its crown
        var aoTex = CampsiteGroundAO.Bake(terrainC, scene.GetRootGameObjects().Select(g => g.transform).ToArray(), GroundY);
        terrainC.materialTemplate.SetTexture("_GroundAO", aoTex); terrainC.materialTemplate.SetFloat("_GroundAOAlbedo", 0.85f); EditorUtility.SetDirty(terrainC.materialTemplate);
        CampsiteTrailRut.Apply(terrainC);   // the rut's packed-dirt band for the terrain shader
        MergeFloorCells();   // after the AO bake, which reads the single props
        CampsiteWrap.Build();   // [wrap] periodic splat + plants in the edge bands, river water ends, road stubs, fog box, CampsiteWrapper

        // LOD line-up far away for side-by-side checks
        var lineup = new GameObject("LodLineup").transform; lineup.position = new Vector3(2000, 0, 0);
        for (int i = 0; i < 4; i++)
        {
            var t = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[0], lineup);
            t.transform.localPosition = new Vector3((i - 1.5f) * 22, 0, 0);
            t.name = "lineup_LOD" + i;
        }
        var lineGround = Prim(PrimitiveType.Plane, "lineup_ground", new Vector3(2000, 0, 0), new Vector3(30, 1, 30), Quaternion.identity, Std("ground", new Color(0.2f, 0.155f, 0.105f)), lineup);

        // light and atmosphere
        // overcast rain light: Poly Haven overcast_soil_puresky (CC0) as the sky and ambient, a soft weak sun
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional; sun.color = new Color(0.80f, 0.84f, 0.88f); sun.intensity = 0.75f;   // Cor 12-01: overcast grey, soft, so avatars sit in the same light as the forest
        sun.shadows = LightShadows.None;   // overcast: shadows were faint and cost ~1 ms sun.shadowStrength = 0.55f; sun.shadowBias = 0.05f; sun.shadowNormalBias = 0.3f;
        sun.transform.rotation = Quaternion.Euler(75, -140, 0);   // overcast light comes mostly from above
        RenderSettings.sun = sun;
        var skyTex = AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Sky/overcast_soil_puresky_2k.hdr");
        var skyMat = Mat("sky_overcast", "Skybox/Panoramic", m => { m.SetTexture("_MainTex", skyTex); m.SetFloat("_Exposure", 1.0f); m.SetFloat("_Mapping", 1); m.SetFloat("_ImageType", 0); });
        RenderSettings.skybox = skyTex != null ? skyMat : AssetDatabase.GetBuiltinExtraResource<Material>("Default-Skybox.mat");
        // explicit trilight ambient (the bright overcast HDR gave a flat grey wash) and weaker sky reflections
        RenderSettings.ambientMode = AmbientMode.Trilight; RenderSettings.ambientSkyColor = new Color(0.58f, 0.61f, 0.65f); RenderSettings.ambientEquatorColor = new Color(0.38f, 0.40f, 0.38f);   // more of the light from the sky dome, less from the sun RenderSettings.ambientGroundColor = new Color(0.14f, 0.13f, 0.11f);
        RenderSettings.reflectionIntensity = 0.45f;
        RenderSettings.fog = false;   // Cor 12-01: RED_SIM's volumetric fog does all the fog
        CampsitePost.Setup();
        DynamicGI.UpdateEnvironment();

        // VRChat world descriptor (+ pipeline manager): the SDK's build hooks refuse any player build without one
        var wp = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.vrchat.worlds/Samples/UdonExampleScene/Prefabs/VRCWorld.prefab");
        if (wp != null)
        {
            var world = (GameObject)PrefabUtility.InstantiatePrefab(wp);
            var sp = CampsiteLayout.Camp + new Vector2(6, -11);
            world.transform.SetPositionAndRotation(new Vector3(sp.x, GroundY(sp.x, sp.y) + 0.1f, sp.y), Quaternion.identity);
        }
        var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
        var mc = camGo.AddComponent<Camera>(); mc.nearClipPlane = 0.1f; mc.farClipPlane = 1200; mc.allowMSAA = true;
        var runner = camGo.AddComponent<ShotRunner>();
        var fg = GameObject.Find("Foreground_A").transform.position;
        runner.shots = ShotList(fg).Select(x => new ShotRunner.Shot { name = x.name, pos = x.pos, target = x.target, fov = x.fov }).ToArray();
        // the line-up trees are forced to one LOD each at runtime
        foreach (var lg in lineup.GetComponentsInChildren<LODGroup>()) lg.gameObject.AddComponent<ForceLod>().lod = int.Parse(lg.name.Substring(lg.name.Length - 1));

        CampsiteLodFade.ApplyAll();   // fade, not pop: cross-fade on every LOD group, opaque Standard props onto Campsite/Prop Fade
        Debug.Log($"[Campsite] trees placed: {count}");
        EditorSceneManager.SaveScene(scene, Dir + "TestForest.unity");
    }

    // ---- water, bridges, fog ----------------------------------------------------------------------
    // Mochie's Water shader (MIT, v1.78): grab-pass refraction, depth fog, caustics, foam at the edges.
    // Keywords mirror Mochie's WaterEditor.SetKeywords for the settings used here.
    static Material WaterMat(string name, Vector2 scroll0, Vector2 scroll1, bool alongUV = false)
    {
        const string T = "Packages/com.mochie.shaders/Unity/Textures/";
        return Mat(name, "Mochie/Water", m =>
        {
            Texture2D Tx(string f) => AssetDatabase.LoadAssetAtPath<Texture2D>(T + f);
            m.SetTexture("_NormalMap0", Tx("Normal 1.png")); m.SetTexture("_NormalMap1", Tx("Normal 2.png"));
            m.SetTexture("_CausticsTexArray", AssetDatabase.LoadAssetAtPath<Texture2DArray>(T + "Caustics Array.asset"));
            m.SetTexture("_CausticsDistortionTex", Tx("Normal 3.png"));
            m.SetTexture("_BlendNoise", Tx("Blend Noise.png")); m.SetTexture("_NoiseTex", Tx("NoiseTex.png"));
            m.SetTexture("_FoamNoiseTex", Tx("NoiseTex.png")); m.SetTexture("_TANoiseTex", Tx("tanoise.png"));
            m.SetColor("_Color", new Color(0.85f, 0.92f, 0.88f, 1));
            m.SetColor("_FogTint", new Color(0.07f, 0.11f, 0.08f, 1)); m.SetFloat("_FogPower", 4);
            m.SetColor("_FogTint2", new Color(0.03f, 0.05f, 0.035f, 1)); m.SetFloat("_FogPower2", 2.5f);
            m.SetFloat("_NormalStr0", 0.25f); m.SetFloat("_NormalStr1", 0.2f);
            // Mochie's default samples in world XZ, so every scroll ran due south whatever the river did (Cor 12-02 #25:
            // "it should be flowing in a direction"); the river ribbon's own UVs run downstream (V = metres along / 12)
            m.SetInt("_TexCoordSpace", alongUV ? 0 : 1); m.SetFloat("_GlobalTexCoordScaleUV", 1f);
            m.SetVector("_NormalMapScroll0", scroll0); m.SetVector("_NormalMapScroll1", scroll1);
            if (!alongUV)
            {
                m.SetVector("_FoamTexScroll", new Vector4(0.005f, -0.004f, 0f, 0f));
                m.SetVector("_FoamNoiseTexScroll", new Vector4(-0.004f, 0.005f, 0f, 0f));
                m.SetVector("_MainTexScroll", Vector4.zero);
            }
            m.SetFloat("_FoamStrength", 0.35f); m.SetFloat("_CausticsOpacity", 0.6f);
            m.SetInt("_TransparencyMode", 2); m.SetInt("_DepthEffects", 1); m.SetInt("_Reflections", 1); m.SetInt("_Specular", 1);
            m.SetInt("_VertOffsetMode", 0); m.SetInt("_CausticsToggle", 3); m.SetInt("_NormalMapMode", 0); m.SetInt("_SSR", 0);
            m.SetInt("_FlowToggle", 0); m.SetInt("_Normal1Toggle", 1); m.SetInt("_FogToggle", 1); m.SetInt("_FoamToggle", 1); m.SetInt("_EdgeFadeToggle", 1);
            // grab-pass mode
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)BlendMode.One); m.SetInt("_DstBlend", (int)BlendMode.Zero); m.SetInt("_ZWrite", 0);
            m.SetShaderPassEnabled("GrabPass", true); m.SetShaderPassEnabled("ShadowCaster", false);
            m.DisableKeyword("_OPAQUE_MODE_ON"); m.DisableKeyword("_PREMUL_MODE_ON");
            m.renderQueue = (int)RenderQueue.Transparent - 1;   // 2999: draw water before Rain (3000) so GrabPass/Blend One Zero never overwrites rain drops & ripples
            foreach (var k in new[] { "_REFLECTIONS_ON", "_SPECULAR_ON", "_DEPTH_EFFECTS_ON", "_CAUSTICS_FLIPBOOK_ON", "_NORMALMAP_1_ON", "_DEPTHFOG_ON", "_FOAM_ON", "_EDGEFADE_ON" }) m.EnableKeyword(k);
            foreach (var k in new[] { "_FLOW_ON", "_NOISE_TEXTURE_ON", "_GERSTNER_WAVES_ON", "_VORONOI_ON", "_REFLECTIONS_MANUAL_ON", "_REFLECTIONS_MIRROR_ON", "_SCREENSPACE_REFLECTIONS_ON", "_EMISSION_ON" }) m.DisableKeyword(k);
        });
    }

    static void BuildWater()
    {
        var root = new GameObject("Water").transform;
        // river: a ribbon along the centre line at the local water height
        var rp = CampsiteLayout.River.pts;
        var v = new List<Vector3>(); var tri = new List<int>(); var uv = new List<Vector2>(); float along = 0;
        float hw = CampsiteLayout.RiverHalfWidth + 2.5f;
        for (int i = 0; i < rp.Count; i++)
        {
            var d = (rp[Mathf.Min(i + 1, rp.Count - 1)] - rp[Mathf.Max(i - 1, 0)]).normalized;
            var n = new Vector2(-d.y, d.x) * hw;
            float w = RiverWater(i);
            v.Add(new Vector3(rp[i].x + n.x, w, rp[i].y + n.y)); v.Add(new Vector3(rp[i].x - n.x, w, rp[i].y - n.y));
            if (i > 0) along += (rp[i] - rp[i - 1]).magnitude;
            uv.Add(new Vector2(0, along / 12f)); uv.Add(new Vector2(hw * 2 / 12f, along / 12f));
            if (i > 0) { int a = (i - 1) * 2; tri.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 }); }
        }
        var rm = new Mesh { indexFormat = IndexFormat.UInt32 }; rm.SetVertices(v); rm.SetUVs(0, uv); rm.SetTriangles(tri, 0); rm.RecalculateNormals(); rm.RecalculateTangents(); rm.RecalculateBounds();
        AssetDatabase.CreateAsset(rm, Dir + "Generated/river.asset");
        var rgo = new GameObject("River") { layer = 4 }; rgo.transform.SetParent(root);
        rgo.AddComponent<MeshFilter>().sharedMesh = rm; var rr = rgo.AddComponent<MeshRenderer>(); rr.sharedMaterial = WaterMat("water_river", new Vector2(0, -0.55f), new Vector2(0.04f, -0.85f), alongUV: true); rr.shadowCastingMode = ShadowCastingMode.Off;   // normals drift ~0.7 and ~1 m/s downstream
        // lake: a flat sheet on a 4 m grid, every cell that reaches inside LakeE 1.15 (the shore runs under the terrain
        // a few metres in; the old ellipse sheet also stopped at 1.15)
        var lm = new Mesh(); var lv = new List<Vector3>(); var lt = new List<int>(); var vid = new Dictionary<(int, int), int>();
        const float cell = 4f; var lc = CampsiteLayout.LakeCenter;
        int Vid(int i, int j) { if (!vid.TryGetValue((i, j), out int k)) { k = lv.Count; vid[(i, j)] = k; lv.Add(new Vector3(i * cell, 0, j * cell)); } return k; }
        for (int i = -60; i < 60; i++) for (int j = -60; j < 60; j++)
        {
            float x = lc.x + i * cell, z = lc.y + j * cell;
            if (Mathf.Min(Mathf.Min(CampsiteLayout.LakeE(x, z), CampsiteLayout.LakeE(x + cell, z)), Mathf.Min(CampsiteLayout.LakeE(x, z + cell), CampsiteLayout.LakeE(x + cell, z + cell))) > 1.15f) continue;
            int a = Vid(i, j), b = Vid(i + 1, j), c = Vid(i + 1, j + 1), d = Vid(i, j + 1);
            lt.AddRange(new[] { a, d, c, a, c, b });
        }
        lm.SetVertices(lv); lm.SetUVs(0, lv.Select(p => new Vector2(p.x, p.z) / 12f).ToList()); lm.SetTriangles(lt, 0); lm.RecalculateNormals(); lm.RecalculateTangents(); lm.RecalculateBounds();
        AssetDatabase.CreateAsset(lm, Dir + "Generated/lake.asset");
        var lgo = new GameObject("Lake") { layer = 4 }; lgo.transform.SetParent(root);
        lgo.transform.position = new Vector3(CampsiteLayout.LakeCenter.x, LakeLevel, CampsiteLayout.LakeCenter.y);
        lgo.AddComponent<MeshFilter>().sharedMesh = lm; var lr = lgo.AddComponent<MeshRenderer>(); lr.sharedMaterial = WaterMat("water_lake", new Vector2(0.008f, 0.005f), new Vector2(-0.007f, -0.006f)); lr.shadowCastingMode = ShadowCastingMode.Off;
        GameObjectUtility.SetStaticEditorFlags(rgo, StaticEditorFlags.BatchingStatic); GameObjectUtility.SetStaticEditorFlags(lgo, StaticEditorFlags.BatchingStatic);
    }

    // Footbridges: OS3A "Bridge01" (Polygonal Mind, avatar-garden pack, CC0; Cor's pick 12-01 from the CC0 mirror),
    // one 3k-tri arched mesh per crossing, stretched to the span. Replaced ~90 Poly Haven pier pieces per bridge.
    const string BridgeDir = "Assets/Campsite/Bridge/";
    static void BuildBridges()
    {
        var mesh = BridgeMesh(out var mats);
        var root = new GameObject("Bridges").transform;
        int k = 0;
        foreach (var (p, d) in CampsiteLayout.Bridges())
        {
            float half = CampsiteLayout.RiverHalfWidth + 6;
            float span = half * 2 + 1;
            // Cor 12-02 #21 "slightly too high on this side": the arch's deck starts BridgeDeckIn of its length in from
            // each end, BridgeDeckY of its height above its lowest point (posts), so the old base at the lower bank
            // left a ~0.5 m step on the low side. Now the deck's first plank sits on the ground at each end (averaged
            // across its width), the bridge pitched to match when the banks differ.
            float sy = 0.65f, sz = span / BridgeLength;
            float deckIn = BridgeDeckIn * span, deckY = BridgeDeckY * BridgeHeight * sy, run = span - 2 * deckIn;
            var side = new Vector2(-d.y, d.x);
            float Bank(Vector2 at) { float s0 = 0; for (int i = -1; i <= 1; i++) { var q = at + side * (1.4f * i); s0 += GroundY(q.x, q.y); } return s0 / 3; }
            float yA = Bank(p - d * (run / 2)) + 0.02f, yB = Bank(p + d * (run / 2)) + 0.02f;
            float pitch = Mathf.Clamp(Mathf.Atan2(yB - yA, run) * Mathf.Rad2Deg, -8f, 8f);
            float cy = (yA + yB) / 2 - deckY * Mathf.Cos(pitch * Mathf.Deg2Rad);
            var b = new GameObject("Bridge_" + (++k));
            b.transform.SetParent(root);
            b.transform.SetPositionAndRotation(new Vector3(p.x, cy, p.y), Quaternion.LookRotation(new Vector3(d.x, 0, d.y)) * Quaternion.Euler(-pitch, 0, 0));
            b.transform.localScale = new Vector3(0.42f, sy, sz / Mathf.Cos(pitch * Mathf.Deg2Rad));   // ~4.6 m wide, arch ~2.5 m high
            Debug.Log($"[Campsite] bridge {k}: banks {yA:F2} / {yB:F2}, pitch {pitch:F1} deg, deck end {deckY:F2} m over the base");
            b.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = b.AddComponent<MeshRenderer>(); mr.sharedMaterials = mats;
            mr.shadowCastingMode = ShadowCastingMode.Off; mr.lightProbeUsage = LightProbeUsage.BlendProbes; mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            b.AddComponent<MeshCollider>().sharedMesh = mesh;   // walkable deck
            GameObjectUtility.SetStaticEditorFlags(b, StaticEditorFlags.BatchingStatic);
        }
    }

    static float BridgeLength = 30f, BridgeHeight = 3.84f;
    // measured on os3a_bridge01 (12-02, Blender ray casts down the centre line): no deck in the first/last 1.5 of 30.07 m,
    // the deck's end planks 1.08 above the mesh's lowest point (posts) of 3.84
    const float BridgeDeckIn = 1.5f / 30.07f, BridgeDeckY = 1.08f / 3.84f;
    // The FBX node is rotated (Blender Z-up); bake it so the mesh is Y-up with the long axis on +Z, base at y = 0
    static Mesh BridgeMesh(out Material[] mats)
    {
        var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(BridgeDir + "os3a_bridge01.fbx");
        var mf = fbx.GetComponentInChildren<MeshFilter>(); var src = mf.sharedMesh;
        var m4 = Matrix4x4.Rotate(mf.transform.rotation);   // the asset root is the mesh node itself, rotated -90 X
        var parts = Enumerable.Range(0, src.subMeshCount).Select(i => new CombineInstance { mesh = src, subMeshIndex = i, transform = m4 }).ToArray();
        string mp = Dir + "Generated/bridge_os3a.asset";
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(mp);
        if (mesh == null) { mesh = new Mesh(); AssetDatabase.CreateAsset(mesh, mp); }
        mesh.Clear(); mesh.CombineMeshes(parts, false, true); mesh.RecalculateBounds();
        var bnd = mesh.bounds; BridgeLength = bnd.size.z; BridgeHeight = bnd.size.y;
        mesh.vertices = mesh.vertices.Select(v => new Vector3(v.x - bnd.center.x, v.y - bnd.min.y, v.z - bnd.center.z)).ToArray();
        mesh.RecalculateBounds(); EditorUtility.SetDirty(mesh);
        foreach (var set in new[] { "Wooden_Structures", "Trunk_Atlas" })
        {
            var ti = (TextureImporter)AssetImporter.GetAtPath(BridgeDir + set + "_Normal.png");
            if (ti != null && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); }
        }
        Material M(string name, string set) => Mat(name, "Standard", m =>
        {
            m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(BridgeDir + set + "_Albedo.png"));
            m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(BridgeDir + set + "_Normal.png")); m.EnableKeyword("_NORMALMAP");
            m.SetFloat("_Glossiness", 0.15f); m.SetFloat("_Metallic", 0f);
        });
        var wood = M("bridge_wood", "Wooden_Structures"); var trunk = M("bridge_trunk", "Trunk_Atlas");
        mats = mf.GetComponent<MeshRenderer>().sharedMaterials.Select(m => m != null && m.name.StartsWith("Trunk") ? trunk : wood).ToArray();
        return mesh;
    }

    // Replace the LOD groups under `parent` by one: per LOD level, all their renderers merged into a mesh with a submesh
    // per material (in `parent` space). For static clusters like a bridge, seen as one thing anyway.
    static void MergeLods(Transform parent, string name) => MergeLods(parent.GetComponentsInChildren<LODGroup>(), parent, name, 0.12f, 0.015f);

    // keepLod0: LOD0 stays the props' own renderers (shared, instanced meshes: no new geometry in the build), only the
    // lower LODs are merged. 12-02: merging LOD0 too had grown the build's meshes by ~700 MB (Cor: watch VRAM/size).
    static void MergeLods(LODGroup[] groups, Transform parent, string name, float h0, float h1, bool keepLod0 = false)
    {
        if (groups.Length == 0) return;
        int levels = groups.Max(g => g.lodCount);
        var w2l = parent.worldToLocalMatrix;
        var lods = new List<LOD>();
        for (int li = 0; li < levels; li++)
        {
            if (li == 0 && keepLod0)
            {
                var keep = new List<Renderer>();
                foreach (var g in groups)
                {
                    if (PrefabUtility.IsPartOfPrefabInstance(g.gameObject)) PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(g.gameObject), PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                    keep.AddRange(g.GetLODs()[0].renderers.Where(r => r != null));
                }
                lods.Add(new LOD(h0, keep.ToArray()));
                continue;
            }
            var byMat = new Dictionary<Material, List<CombineInstance>>();
            foreach (var g in groups)
            {
                var ls = g.GetLODs(); if (ls.Length <= li) continue;
                foreach (var r in ls[li].renderers.OfType<MeshRenderer>())
                {
                    var mf = r.GetComponent<MeshFilter>(); if (!mf || !mf.sharedMesh) continue;
                    for (int sm = 0; sm < mf.sharedMesh.subMeshCount; sm++)
                    {
                        var mat = r.sharedMaterials[Mathf.Min(sm, r.sharedMaterials.Length - 1)];
                        if (!byMat.TryGetValue(mat, out var l)) byMat[mat] = l = new List<CombineInstance>();
                        l.Add(new CombineInstance { mesh = mf.sharedMesh, subMeshIndex = sm, transform = w2l * r.transform.localToWorldMatrix });
                    }
                }
            }
            var subs = new List<CombineInstance>();
            foreach (var kv in byMat) { var one = new Mesh { indexFormat = IndexFormat.UInt32 }; one.CombineMeshes(kv.Value.ToArray(), true, true); subs.Add(new CombineInstance { mesh = one, transform = Matrix4x4.identity }); }
            string mp = Dir + "Generated/" + name + "_LOD" + li + ".asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(mp);
            if (mesh == null) { mesh = new Mesh(); AssetDatabase.CreateAsset(mesh, mp); }
            mesh.Clear(); mesh.indexFormat = IndexFormat.UInt32; mesh.CombineMeshes(subs.ToArray(), false, false); mesh.RecalculateBounds();
            foreach (var c in subs) Object.DestroyImmediate(c.mesh);
            Slim(mesh);
            var go = new GameObject(name + "_LOD" + li); go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterials = byMat.Keys.ToArray();
            mr.shadowCastingMode = ShadowCastingMode.Off; mr.lightProbeUsage = LightProbeUsage.BlendProbes; mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            lods.Add(new LOD(li == 0 ? h0 : h1, new Renderer[] { mr }));
        }
        foreach (var g in groups)
        {
            if (!keepLod0) { Object.DestroyImmediate(g.gameObject); continue; }
            var lod0 = new HashSet<Renderer>(g.GetLODs()[0].renderers);
            foreach (var r in g.GetComponentsInChildren<Renderer>(true).Where(r => !lod0.Contains(r)).ToArray()) Object.DestroyImmediate(r.gameObject);
            g.transform.SetParent(parent, true);
            Object.DestroyImmediate(g);
        }
        var lg = parent.gameObject.AddComponent<LODGroup>(); lg.SetLODs(lods.ToArray()); lg.fadeMode = LODFadeMode.CrossFade; lg.animateCrossFading = true; lg.RecalculateBounds();
    }

    // Smaller generated meshes in the build: 16-bit indices when they fit, and Unity's mesh compression (quantized
    // positions/normals/UVs on build), the same as an imported model set to Medium.
    public static void Slim(Mesh mesh)
    {
        if (mesh.vertexCount < 65000 && mesh.indexFormat == IndexFormat.UInt32)
        {
            var tris = Enumerable.Range(0, mesh.subMeshCount).Select(i => mesh.GetTriangles(i)).ToArray();
            mesh.indexFormat = IndexFormat.UInt16;
            mesh.subMeshCount = tris.Length;   // changing the index format drops to one submesh: put them all back
            for (int i = 0; i < tris.Length; i++) mesh.SetTriangles(tris[i], i, false);
        }
        MeshUtility.SetMeshCompression(mesh, ModelImporterMeshCompression.Medium);
        EditorUtility.SetDirty(mesh);
    }

    // 12-01 CPU pass: the forest floor's small scattered props (8.5k dry branches, rocks, stumps, fallen trunks) were
    // ~10k LOD groups, each culled and LOD-picked every frame. Merge them per 24 m cell into one LOD group (LOD0 and
    // LOD1 meshes with a submesh per material). Switch distances match the old per-prop ones (~40 m to LOD1, ~120 m
    // culled, before VRChat's LOD bias). Fern clumps stay single: they are GPU-instanced and much bigger.
    static void MergeFloorCells()
    {
        var floor = GameObject.Find("ForestFloor"); if (floor == null) return;
        // stale merged meshes from earlier builds (LOD0 cells, the pier bridges) are not in the build, but keep the folder lean
        foreach (var g in AssetDatabase.FindAssets("t:Mesh", new[] { Dir + "Generated" }).Select(AssetDatabase.GUIDToAssetPath)
                     .Where(pth => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(pth), @"^(floor_cell_.*_LOD0|bridge_\d+_LOD\d)\.asset$")).ToArray())
            AssetDatabase.DeleteAsset(g);
        string[] kinds = { "dry_branches", "rock_moss", "tree_stump", "dead_tree_trunk" };
        const float C = 24f;
        // Cor 12-03: no decorative dry branches on the floor: they read as sticks you can burn. They are still placed (so the
        // scatter's random sequence, and every fern and rock after them, stays where it was) and removed here; real
        // burnable sticks are scattered by CampsiteWood instead.
        int decoBranches = 0;
        foreach (var g in floor.GetComponentsInChildren<LODGroup>().Where(g => g.name.StartsWith("dry_branches")).ToArray()) { Object.DestroyImmediate(g.gameObject); decoBranches++; }
        Debug.Log($"[Campsite] decorative branches removed: {decoBranches}");
        var groups = floor.GetComponentsInChildren<LODGroup>().Where(g => kinds.Any(k => g.name.StartsWith(k))).ToArray();
        // Cor 12-02 #3 "these rocks don't have a proper collision": the scattered mossy rocks, stumps and fallen logs had
        // no collider at all (players walked into them). Each gets a static mesh collider from its LOD1 mesh (400 tris
        // a rock, 500 a stump, 800 a log), on a child at the LOD1 node's pose; the cell merge below keeps it (it only
        // drops renderer objects), and it ends on the cell's Foliage layer, which collides with players and pickups.
        int floorCols = 0;
        foreach (var g in groups)
        {
            if (PrefabUtility.IsPartOfPrefabInstance(g.gameObject)) PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(g.gameObject), PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            var ls = g.GetLODs();
            var lr = ls.Length > 1 && ls[1].renderers.Length > 0 && ls[1].renderers[0] != null ? ls[1].renderers[0] : ls.Length > 0 && ls[0].renderers.Length > 0 ? ls[0].renderers[0] : null;
            var mf = lr != null ? lr.GetComponent<MeshFilter>() : null; if (mf == null || mf.sharedMesh == null) continue;
            var cg = new GameObject("collider"); cg.transform.SetParent(lr.transform.parent, false);
            cg.transform.localPosition = lr.transform.localPosition; cg.transform.localRotation = lr.transform.localRotation; cg.transform.localScale = lr.transform.localScale;
            cg.AddComponent<MeshCollider>().sharedMesh = ColliderMesh(mf.sharedMesh, Dir + "Generated/");
            cg.isStatic = true; floorCols++;
        }
        Debug.Log($"[Campsite] floor colliders: {floorCols} rocks, stumps and logs given a mesh collider");
        var root = new GameObject("FloorCells").transform; root.SetParent(floor.transform, false);
        int cells = 0;
        foreach (var cell in groups.GroupBy(g => (Mathf.FloorToInt(g.transform.position.x / C), Mathf.FloorToInt(g.transform.position.z / C))))
        {
            var ctr = cell.Aggregate(Vector3.zero, (acc, g) => acc + g.transform.position) / cell.Count();
            var go = new GameObject($"floor_cell_{cell.Key.Item1}_{cell.Key.Item2}"); go.transform.SetParent(root, false); go.transform.position = ctr;
            // h = size / (2 d tan(30 deg)) for the group's size; LODGroup size is set by RecalculateBounds, estimate it
            var b = new Bounds(ctr, Vector3.zero); foreach (var g in cell) foreach (var r in g.GetComponentsInChildren<Renderer>()) b.Encapsulate(r.bounds);
            float size = Mathf.Max(b.size.x, b.size.y, b.size.z), k2 = 2f * Mathf.Tan(30f * Mathf.Deg2Rad);
            MergeLods(cell.ToArray(), go.transform, go.name, Mathf.Min(0.9f, size / (k2 * 40f)), Mathf.Min(0.5f, size / (k2 * 120f)), keepLod0: true);
            cells++;
        }
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = FoliageLayer;
        Debug.Log($"[Campsite] floor cells: {groups.Length} props merged into {cells} cells");
    }

    // A readable copy of a mesh for a MeshCollider: positions and one triangle list, nothing else. The prop FBXs import
    // non-readable, and a MeshCollider on a non-readable mesh only works when Unity can cook it at build time, so the
    // copy keeps collision independent of how the scene's transforms end up (12-02, Cor #3). One asset per source mesh,
    // kept (and its GUID) when it exists, like the other generated meshes.
    static readonly Dictionary<Mesh, Mesh> colliderMeshes = new Dictionary<Mesh, Mesh>();
    public static Mesh ColliderMesh(Mesh src, string folder)
    {
        if (colliderMeshes.TryGetValue(src, out var done) && done != null) return done;
        var made = MakeColliderMesh(src, folder); colliderMeshes[src] = made; return made;
    }
    static Mesh MakeColliderMesh(Mesh src, string folder)
    {
        string path = folder + "col_" + src.name + ".asset";
        var mesh = new Mesh { name = "col_" + src.name };
        var vs = src.vertices; mesh.indexFormat = vs.Length < 65000 ? IndexFormat.UInt16 : IndexFormat.UInt32;
        mesh.vertices = vs;
        var tris = new List<int>(); for (int i = 0; i < src.subMeshCount; i++) tris.AddRange(src.GetTriangles(i));
        mesh.SetTriangles(tris, 0); mesh.RecalculateBounds();
        var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (old == null) { AssetDatabase.CreateAsset(mesh, path); return mesh; }
        EditorUtility.CopySerialized(mesh, old); old.name = mesh.name; Object.DestroyImmediate(mesh); EditorUtility.SetDirty(old);
        return old;
    }

    // RED_SIM VRCLV Volumetric Fog over Cor's fog zone, and GPU Rain everywhere (paid assets, not in git)
    static void BuildWeather()
    {
        var fogPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/RED_SIM/VRCLV Fog/Volumetric Fog.prefab");
        if (fogPrefab != null)
        {
            var fog = (GameObject)PrefabUtility.InstantiatePrefab(fogPrefab);
            // the whole map: the dense bottom layer sits at lake level, and the lake is the lowest ground, so the
            // lake stays very thick while the higher west side gets the thinner upper layer as a haze
            fog.transform.SetPositionAndRotation(new Vector3(0, 15, 0), Quaternion.identity);
            fog.transform.localScale = new Vector3(640, 100, 640);
            // the prefab can carry more than one VolumetricFogManager component (U# proxy plus a stale copy);
            // set every one, since the build copies the proxy into the UdonBehaviour
            foreach (var mgr in fog.GetComponentsInChildren<MonoBehaviour>(true).Where(b => b.GetType().Name == "VolumetricFogManager"))
            {
                var so = new SerializedObject(mgr);
                void Set(string f, System.Action<SerializedProperty> a) { var p = so.FindProperty(f); if (p != null) a(p); else Debug.Log("[Campsite] fog field missing " + f); }
                Set("Atmosphere", p => p.boolValue = true);
                Set("AtmosphereLayers", p => p.intValue = 1);
                Set("BottomColor", p => p.colorValue = new Color(0.6f, 0.61f, 0.6f));
                Set("BottomDensity", p => p.floatValue = 0.03f);
                Set("BetweenHeight", p => p.floatValue = LakeLevel + 4f);
                Set("BetweenFade", p => p.floatValue = 6f);
                Set("TopColor", p => p.colorValue = new Color(0.66f, 0.67f, 0.66f));
                Set("TopDensity", p => p.floatValue = 0.011f);
                Set("TopHeight", p => p.floatValue = LakeLevel + 45f);
                Set("TopFade", p => p.floatValue = 12f);
                Set("Noise", p => p.boolValue = true);
                Set("NoiseAtmosphere", p => p.boolValue = true);
                Set("PointLightsBrightness", p => p.floatValue = 0.5f);   // Light Volumes in the fog at half strength (Cor 12-03)
                Set("LightRenderDistance", p => p.floatValue = 260f);    // matches ReferenceCamera.farClipPlane & CampLights.FogLightReach
                var noiseR8 = AssetDatabase.LoadAssetAtPath<Texture>(R12FogNoiseR8.Path);   // 12-08: 8-bit copy of the fog noise (R12FogNoiseR8)
                if (noiseR8 != null) Set("NoiseTexture", p => p.objectReferenceValue = noiseR8);
                so.ApplyModifiedPropertiesWithoutUndo();
                TryCopyProxyToUdon(mgr);
                // U#'s proxy copy fails on these prefabs, so also write the values straight into the UdonBehaviour
                SetUdon(mgr, "Atmosphere", true); SetUdon(mgr, "AtmosphereLayers", 1);
                SetUdon(mgr, "BottomColor", new Color(0.6f, 0.61f, 0.6f)); SetUdon(mgr, "BottomDensity", 0.03f);
                SetUdon(mgr, "BetweenHeight", LakeLevel + 4f); SetUdon(mgr, "BetweenFade", 6f);
                SetUdon(mgr, "TopColor", new Color(0.66f, 0.67f, 0.66f)); SetUdon(mgr, "TopDensity", 0.011f);
                SetUdon(mgr, "TopHeight", LakeLevel + 45f); SetUdon(mgr, "TopFade", 12f);
                SetUdon(mgr, "Noise", true); SetUdon(mgr, "NoiseAtmosphere", true); SetUdon(mgr, "PointLightsBrightness", 0.5f);
                SetUdon(mgr, "LightRenderDistance", 260f);
                if (noiseR8 != null) SetUdon(mgr, "NoiseTexture", noiseR8);
            }

        }
        else Debug.Log("[Campsite] RED_SIM fog not installed, skipping");

        var rainPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/RED_SIM/GPU Rain/Rain.prefab");
        if (rainPrefab != null)
        {
            var rain = (GameObject)PrefabUtility.InstantiatePrefab(rainPrefab);
            rain.transform.position = Vector3.zero;
            var mgr = rain.GetComponentsInChildren<MonoBehaviour>(true).FirstOrDefault(b => b.GetType().Name == "RainParticleManager");
            if (mgr != null)
            {
                var so = new SerializedObject(mgr); var p = so.FindProperty("SoundEnabled"); if (p != null) p.boolValue = true;
                // lighter rain (frame time): fewer drops; splashes 10 m and ripples 8 m (Cor 12-01 wanted them further out, ~+0.1 ms)
                foreach (var (f, v) in new[] { ("Density", RainDensity), ("SplashDrawDistance", 10f), ("RippleDrawDistance", 8f) }) { var q = so.FindProperty(f); if (q != null) q.floatValue = v; }
                so.ApplyModifiedPropertiesWithoutUndo(); TryCopyProxyToUdon(mgr);
                SetUdon(mgr, "Density", RainDensity); SetUdon(mgr, "SplashDrawDistance", 10f); SetUdon(mgr, "RippleDrawDistance", 8f);
            }
        }
        else Debug.Log("[Campsite] RED_SIM rain not installed, skipping");
    }

    public static void SetUdon<T>(MonoBehaviour proxy, string name, T value)
    {
        var ub = proxy.GetComponents<VRC.Udon.UdonBehaviour>().FirstOrDefault();
        if (ub == null) { Debug.Log("[Campsite] no UdonBehaviour next to " + proxy.GetType().Name); return; }
        if (!ub.publicVariables.TrySetVariableValue(name, value))
            ub.publicVariables.TryAddVariable(new VRC.Udon.Common.UdonVariable<T>(name, value));
        EditorUtility.SetDirty(ub);
    }

    // UdonSharp keeps the inspector values on a proxy; push them into the UdonBehaviour (reflection, so this file
    // also compiles without UdonSharp)
    static void TryCopyProxyToUdon(MonoBehaviour b)
    {
        var t = System.Type.GetType("UdonSharpEditor.UdonSharpEditorUtility, UdonSharp.Editor");
        var m = t?.GetMethods().FirstOrDefault(x => x.Name == "CopyProxyToUdon" && x.GetParameters().Length == 1);
        if (m != null) { try { m.Invoke(null, new object[] { b }); } catch (System.Exception e) { Debug.Log("[Campsite] CopyProxyToUdon: " + (e.InnerException ?? e)); } }
    }

    static void PlaceTree(GameObject[] prefabs, System.Random rng, Transform parent, float x, float z, ref int count, string name = null)
    {
        var t = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[rng.Next(prefabs.Length)], parent);
        float s = 0.84f + (float)rng.NextDouble() * 0.46f;
        t.transform.SetPositionAndRotation(new Vector3(x, GroundY(x, z) - 0.15f, z), Quaternion.Euler(0, (float)rng.NextDouble() * 360, 0));
        t.transform.localScale = Vector3.one * s;
        CampsiteTreeSeat.SinkTree(t.transform, GroundY);   // 12-02 VR note #12: every root flare touches the ground (lake banks)
        if (name != null) t.name = name;
        count++;
    }

    static List<Vector2> Poisson(System.Random rng, float size, float r, int k)
    {
        float cell = r / Mathf.Sqrt(2); int gn = Mathf.CeilToInt(size / cell);
        var grid = new int[gn * gn]; for (int i = 0; i < grid.Length; i++) grid[i] = -1;
        var pts = new List<Vector2>(); var active = new List<int>();
        void Add(Vector2 p) { pts.Add(p); active.Add(pts.Count - 1); grid[(int)(p.y / cell) * gn + (int)(p.x / cell)] = pts.Count - 1; }
        Add(new Vector2(size / 2 + 20, size / 2));
        while (active.Count > 0)
        {
            int ai = rng.Next(active.Count); var c = pts[active[ai]]; bool found = false;
            for (int t = 0; t < k; t++)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2, rr = r * (1 + (float)rng.NextDouble());
                var p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rr;
                if (p.x < 0 || p.y < 0 || p.x >= size || p.y >= size) continue;
                int gx = (int)(p.x / cell), gy = (int)(p.y / cell); bool ok = true;
                for (int y = Mathf.Max(0, gy - 2); y <= Mathf.Min(gn - 1, gy + 2) && ok; y++)
                    for (int x = Mathf.Max(0, gx - 2); x <= Mathf.Min(gn - 1, gx + 2); x++)
                    {
                        int q = grid[y * gn + x];
                        if (q >= 0 && (pts[q] - p).sqrMagnitude < r * r) { ok = false; break; }
                    }
                if (ok) { Add(p); found = true; break; }
            }
            if (!found) active.RemoveAt(ai);
        }
        return pts;
    }

    // ---- shots ---------------------------------------------------------------------------------
    struct Shot { public string name; public Vector3 pos, target; public float fov; }

    public struct TourShot { public string name; public Vector3 pos, target; }
    // the forest viewpoints of the review shots (no map, high or line-up views), for the VRChat local-test tour
    public static TourShot[] TourShots() => ShotList(Vector3.zero)
        .Where(s => s.fov > 0 && s.pos.y < GroundY(s.pos.x, s.pos.z) + 5 && s.pos.x < 1000)
        .Select(s => new TourShot { name = s.name, pos = s.pos, target = s.target }).ToArray();

    static Vector3 At(Vector2 p, float h) => new Vector3(p.x, GroundY(p.x, p.y) + h, p.y);
    static Vector2 TrailAt(Vector2 near) { CampsiteLayout.Trail.Dist(near.x, near.y, out int i); return CampsiteLayout.Trail.pts[Mathf.Max(0, i)]; }

    static List<Shot> ShotList(Vector3 fgA)
    {
        var br = CampsiteLayout.Bridges();
        var shots = new List<Shot>
        {
            new Shot { name = "map", pos = new Vector3(0, 420, 0), target = new Vector3(0, 0, 0), fov = -170 },
            new Shot { name = "overview", pos = new Vector3(-280, 110, -270), target = new Vector3(-30, 0, 10), fov = 60 },
            new Shot { name = "slope_view", pos = new Vector3(-285, 55, -110), target = new Vector3(150, -12, 20), fov = 60 },
            new Shot { name = "camp_close", pos = At(CampsiteLayout.Camp + new Vector2(-2.5f, -4.5f), 1.6f), target = At(CampsiteLayout.Camp + new Vector2(3.5f, 3f), 0.5f), fov = 70 },
            new Shot { name = "camp", pos = At(CampsiteLayout.Camp + new Vector2(6, -11), 1.7f), target = At(CampsiteLayout.Camp + new Vector2(-4, 6), 1.0f), fov = 70 },
        };
        for (int i = 0; i < br.Count; i++)
        {
            var (p, d) = br[i];
            var stand = p - d * 19 + new Vector2(-d.y, d.x) * 1.5f;
            var w = CampsiteBuild.RiverWater(0);
            var sideStand = p + new Vector2(-d.y, d.x) * 16 - d * 4;
            shots.Add(new Shot { name = "bridge_" + (i + 1) + "_side", pos = At(sideStand, 1.7f), target = new Vector3(p.x, GroundY(sideStand.x, sideStand.y), p.y), fov = 70 });
            shots.Add(new Shot { name = "bridge_" + (i + 1), pos = At(stand, 1.7f), target = new Vector3(p.x, GroundY(stand.x, stand.y) + 0.8f, p.y) + new Vector3(d.x, 0, d.y) * 6, fov = 70 });
        }
        var bt = CampsiteLayout.BigTree;
        var bStand = bt + new Vector2(14, -12) * CampsiteBigTree.Scale;
        shots.Add(new Shot { name = "big_tree", pos = At(bStand, 1.7f), target = At(bt, 26f * CampsiteBigTree.Scale), fov = 80 });
        shots.Add(new Shot { name = "big_tree_base", pos = At(bt + new Vector2(7, -6) * CampsiteBigTree.Scale * 1.6f, 1.7f), target = At(bt, 6f * CampsiteBigTree.Scale), fov = 80 });
        var lakeStand = CampsiteLayout.LakeCenter + new Vector2(-CampsiteLayout.LakeRadius.x * 1.12f, 8);
        shots.Add(new Shot { name = "lake_shore", pos = At(lakeStand, 1.7f), target = new Vector3(CampsiteLayout.LakeCenter.x, LakeLevel + 2, CampsiteLayout.LakeCenter.y), fov = 70 });
        // the trail walking into the lake
        var tp = CampsiteLayout.Trail.pts;
        for (int i = 1; i < tp.Count - 20; i++)
            if (CampsiteLayout.LakeE(tp[i].x, tp[i].y) < 1.0f && CampsiteLayout.LakeE(tp[i - 1].x, tp[i - 1].y) >= 1.0f)
            {
                var st = tp[Mathf.Max(0, i - 10)];
                shots.Add(new Shot { name = "flooded_trail", pos = At(st, 1.7f), target = new Vector3(tp[i + 18].x, LakeLevel + 0.6f, tp[i + 18].y), fov = 70 });
                shots.Add(new Shot { name = "flooded_trail_wade", pos = new Vector3(tp[i + 12].x, LakeLevel + 1.5f, tp[i + 12].y), target = new Vector3(tp[i + 30].x, LakeLevel + 0.4f, tp[i + 30].y), fov = 70 });
                break;
            }
        var fogStand = TrailAt(new Vector2(210, 7));
        shots.Add(new Shot { name = "fog_trail", pos = At(fogStand, 1.7f), target = At(TrailAt(new Vector2(186, 49)), 1.5f), fov = 70 });
        shots.Add(new Shot { name = "fog_edge", pos = At(TrailAt(new Vector2(-4, 35)), 1.7f), target = At(new Vector2(60, 60), 4f), fov = 70 });
        shots.Add(new Shot { name = "crossing", pos = At(TrailAt(new Vector2(-56, -39)), 1.7f), target = At(TrailAt(new Vector2(-4, 35)), 1.5f), fov = 70 });
        shots.AddRange(new List<Shot> {
        new Shot { name = "props_lineup", pos = new Vector3(1999, 2.2f, 31), target = new Vector3(1999, 0.4f, 40), fov = 60 },
        new Shot { name = "lineup_south", pos = new Vector3(2000, 14, -95), target = new Vector3(2000, 14, 0), fov = 40 },
        new Shot { name = "lineup_east", pos = new Vector3(2000 + 95 * 0.6f, 14, -95 * 0.8f), target = new Vector3(2000, 14, 0), fov = 40 },
        });
        return shots;
    }

    public static void BuildPlayer()
    {
        PlayerSettings.colorSpace = ColorSpace.Linear;
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 1920; PlayerSettings.defaultScreenHeight = 1080;
        PlayerSettings.resizableWindow = false;
        QualitySettings.shadowDistance = 70; QualitySettings.shadowCascades = 2;
        QualitySettings.shadowResolution = ShadowResolution.VeryHigh; QualitySettings.lodBias = 1f; QualitySettings.antiAliasing = 4;
        var r = BuildPipeline.BuildPlayer(new[] { Dir + "TestForest.unity" }, Path.GetFullPath(Path.Combine(Application.dataPath, "../../build/TestForest.exe")),
            BuildTarget.StandaloneWindows64, BuildOptions.Development);
        Debug.Log("[Campsite] player build " + r.summary.result + " " + r.summary.totalErrors + " errors");
    }

    public static void BuildAll() { Build(); BuildPlayer(); }

    [MenuItem("Campsite/Render shots")]
    public static void RenderShots()
    {
        EditorSceneManager.OpenScene(Dir + "TestForest.unity");
        QualitySettings.shadowDistance = 90; QualitySettings.shadowCascades = 4;
        QualitySettings.shadowResolution = ShadowResolution.VeryHigh; QualitySettings.shadowProjection = ShadowProjection.StableFit;
        QualitySettings.lodBias = 1f; QualitySettings.antiAliasing = 4; QualitySettings.maximumLODLevel = 0;
        DynamicGI.UpdateEnvironment();
        Directory.CreateDirectory(RenderDir);

        var fgA = GameObject.Find("Foreground_A").transform.position;
        var shots = ShotList(fgA);
        var lineup = GameObject.Find("LodLineup");
        for (int i = 0; i < 4; i++) GameObject.Find("lineup_LOD" + i).GetComponent<LODGroup>().ForceLOD(i);
        Object.DestroyImmediate(GameObject.Find("Main Camera"));

        var camGo = new GameObject("ShotCam"); var cam = camGo.AddComponent<Camera>();
        cam.nearClipPlane = 0.1f; cam.farClipPlane = 1200; cam.clearFlags = CameraClearFlags.Skybox; cam.allowMSAA = true;
        var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt;
        var recs = new[] { "Batches Count", "Draw Calls Count", "SetPass Calls Count", "Triangles Count", "Vertices Count", "Shadow Casters Count" }
            .Select(n => (n, ProfilerRecorder.StartNew(ProfilerCategory.Render, n))).ToArray();
        var groups = Object.FindObjectsOfType<LODGroup>();
        var sb = new StringBuilder("{\n");
        foreach (var s in shots)
        {
            cam.transform.position = s.pos; cam.transform.LookAt(s.target); cam.fieldOfView = s.fov;
            cam.Render(); cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0); tex.Apply();
            File.WriteAllBytes(Path.Combine(RenderDir, s.name + ".png"), tex.EncodeToPNG());
            RenderTexture.active = null;
            // LOD census for this camera (same rule as LODGroup: screen-relative height of the group's size)
            var lodCount = new int[5]; long tris = 0;
            var planes = GeometryUtility.CalculateFrustumPlanes(cam);
            foreach (var g in groups)
            {
                if (g.transform.parent != null && g.transform.parent.name == "LodLineup" && !s.name.StartsWith("lineup")) continue;
                if (g.transform.parent != null && g.transform.parent.name == "Forest" && s.name.StartsWith("lineup")) continue;
                var lods = g.GetLODs();
                var b = new Bounds(g.transform.TransformPoint(g.localReferencePoint), Vector3.one * g.size * g.transform.lossyScale.x);
                if (!GeometryUtility.TestPlanesAABB(planes, b)) continue;
                float dist = Vector3.Distance(cam.transform.position, b.center);
                float h = g.size * g.transform.lossyScale.x / (2 * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad)) * QualitySettings.lodBias;
                int li = 4;
                for (int i = 0; i < lods.Length; i++) if (h >= lods[i].screenRelativeTransitionHeight) { li = i; break; }
                if (s.name.StartsWith("lineup")) li = int.Parse(g.name.Substring(g.name.Length - 1));
                lodCount[li]++;
                if (li < 4) foreach (var r in lods[li].renderers) { var mf = r.GetComponent<MeshFilter>(); if (mf && mf.sharedMesh) tris += mf.sharedMesh.triangles.Length / 3; }
            }
            sb.Append($"  \"{s.name}\": {{ \"lod0\": {lodCount[0]}, \"lod1\": {lodCount[1]}, \"lod2\": {lodCount[2]}, \"impostor\": {lodCount[3]}, \"culled_by_size\": {lodCount[4]}, \"tree_tris\": {tris}");
            foreach (var (n, r) in recs) sb.Append($", \"{n}\": {r.LastValue}");
            sb.Append($", \"stats_batches\": {UnityStats.batches}, \"stats_drawcalls\": {UnityStats.drawCalls}, \"stats_setpass\": {UnityStats.setPassCalls}, \"stats_tris\": {UnityStats.triangles}, \"stats_shadowcasters\": {UnityStats.shadowCasters}, \"stats_instanced\": {UnityStats.instancedBatches} }},\n");
            Debug.Log("[Campsite] shot " + s.name);
        }
        sb.Append($"  \"trees_total\": {groups.Length - 4}\n}}\n");
        File.WriteAllText(Path.Combine(RenderDir, "stats.json"), sb.ToString());
        foreach (var (n, r) in recs) r.Dispose();
        Object.DestroyImmediate(camGo);
    }
}
