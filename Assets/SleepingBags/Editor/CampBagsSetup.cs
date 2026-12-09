using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Sleeping bags for the campsite world's VRChat export (TestForestVRC.unity): "Sleeping bag" by Tactical_Beard
// (Sketchfab, CC-BY 4.0) in several shell colours, as synced pickups with gravity in one VRCObjectPool, handed out by
// bag pile (Interact, BagCrate) beside the lantern crates at camp (12-02 round 3: one pile only, the trailhead one is gone).
// Runs from a sceneSaving hook like the lights kit (after it, so it can stand beside its crates). Flag: -noBags.
// Model and textures: Campsite/bags_draft/tools (copies in Tools~).
public static class CampBagsSetup
{
    const string Dir = "Assets/SleepingBags/", Gen = Dir + "Generated/";
    const int PickupLayer = 13, Foliage = 23;
    // shell colours. One texture set serves them all (VRAM and download size): the model's shell is its own submesh
    // with a grey shell in the shared albedo, tinted by _Color; the plaid lining submesh is one shared material.
    // Values from Tools~/bag_textures.py (tints.txt); green is the model's original shell.
    public static readonly string[] Variants = { "green", "navy", "red", "mustard", "brown", "grey" };
    static readonly Color[] Tints = { new Color(0.127f, 0.167f, 0.025f), new Color(0.168f, 0.238f, 0.419f), new Color(0.595f, 0.142f, 0.113f),
                                      new Color(0.322f, 0.229f, 0.052f), new Color(0.345f, 0.215f, 0.118f), new Color(0.229f, 0.237f, 0.245f) };
    const int PerVariant = 2;

    public static void ProgramAsset()
    {
        string asset = Dir + "Scripts/BagCrate.asset";
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(asset) != null) return;
        var pa = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
        pa.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(Dir + "Scripts/BagCrate.cs");
        AssetDatabase.CreateAsset(pa, asset);
        AssetDatabase.SaveAssets();
    }

    static Texture2D Tex(string f) => AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Textures/" + f);

    static Material Mat(string v, Color tint)
    {
        if (!AssetDatabase.IsValidFolder(Dir + "Generated")) AssetDatabase.CreateFolder("Assets/SleepingBags", "Generated");
        string path = Gen + "bag_" + v + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
        m.shader = Shader.Find("Standard"); m.enableInstancing = true;
        m.SetTexture("_MainTex", Tex("bag_albedo.png")); m.color = tint;
        var n = Tex("bag_normal.png");
        if (n != null) { m.SetTexture("_BumpMap", n); m.EnableKeyword("_NORMALMAP"); }
        var ms = Tex("bag_ms.png");
        if (ms != null) { m.SetTexture("_MetallicGlossMap", ms); m.EnableKeyword("_METALLICGLOSSMAP"); m.SetFloat("_GlossMapScale", 1f); }
        else { m.SetFloat("_Metallic", 0f); m.SetFloat("_Glossiness", 0.15f); }
        EditorUtility.SetDirty(m);
        return m;
    }

    static void ImportSettings()
    {
        var mi = AssetImporter.GetAtPath(Dir + "Models/sleeping_bag.fbx") as ModelImporter;
        if (mi != null)
        {
            bool dirty = false;
            if (!mi.bakeAxisConversion) { mi.bakeAxisConversion = true; dirty = true; }
            if (mi.materialImportMode != ModelImporterMaterialImportMode.None) { mi.materialImportMode = ModelImporterMaterialImportMode.None; dirty = true; }
            if (mi.importCameras || mi.importLights || mi.importAnimation) { mi.importCameras = false; mi.importLights = false; mi.importAnimation = false; dirty = true; }
            if (dirty) mi.SaveAndReimport();
        }
        // small props: 1K is plenty (sources are 2K)
        foreach (var f in new[] { "bag_albedo.png", "bag_normal.png", "bag_ms.png" })
        {
            var ti = AssetImporter.GetAtPath(Dir + "Textures/" + f) as TextureImporter;
            if (ti == null) continue;
            bool dirty = false;
            if (ti.maxTextureSize != 1024) { ti.maxTextureSize = 1024; dirty = true; }
            if (f == "bag_normal.png" && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; dirty = true; }
            if (f == "bag_ms.png" && ti.sRGBTexture) { ti.sRGBTexture = false; dirty = true; }
            if (dirty) ti.SaveAndReimport();
        }
    }

    static GameObject Model(Transform parent, Mesh mesh, Material[] mats, int layer)
    {
        var g = new GameObject("model"); g.transform.SetParent(parent, false); g.layer = layer;
        g.AddComponent<MeshFilter>().sharedMesh = mesh;
        g.AddComponent<MeshRenderer>().sharedMaterials = mats;
        if (mats.Length != mesh.subMeshCount) Debug.LogWarning($"[Bags] {mesh.name}: {mesh.subMeshCount} submeshes, {mats.Length} materials");
        return g;
    }

    // one bag: pivot at the bottom centre of the model, box collider round the mesh (at least 6 cm thick)
    static GameObject Bag(string name, Mesh mesh, Material[] mats)
    {
        var b = mesh.bounds;
        var g = new GameObject(name); g.layer = PickupLayer;
        var model = Model(g.transform, mesh, mats, PickupLayer);
        model.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);
        var bc = g.AddComponent<BoxCollider>();
        bc.size = new Vector3(b.size.x, Mathf.Max(b.size.y, 0.06f), b.size.z); bc.center = new Vector3(0, bc.size.y / 2, 0);
        var rb = g.AddComponent<Rigidbody>(); rb.mass = 1.4f; rb.drag = 0.6f; rb.angularDrag = 2f; rb.useGravity = true;
        rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        var pk = g.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.No; pk.InteractionText = "Sleeping bag";
        pk.orientation = VRC.SDKBase.VRC_Pickup.PickupOrientation.Any;
        g.AddComponent<VRCObjectSync>();
        var r = model.GetComponent<MeshRenderer>(); r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
        return g;
    }

    // ---- where things go -----------------------------------------------------------------------------------------
    static List<Bounds> obstacles;
    static void Obstacles(Transform mine)
    {
        obstacles = new List<Bounds>();
        foreach (var r in Object.FindObjectsOfType<Renderer>())
        {
            if (!r.enabled || r.gameObject.layer == Foliage || r is ParticleSystemRenderer || r.transform.IsChildOf(mine)) continue;
            var b = r.bounds; if (b.size.x > 12 || b.size.z > 12 || b.max.y < -20) continue;
            obstacles.Add(b);
        }
    }
    static bool Clear(Vector2 p, Vector2 fwd, float halfLen, float halfWid)
    {
        var side = new Vector2(fwd.y, -fwd.x);
        for (float a = -halfLen; a <= halfLen + 0.01f; a += 0.5f)
            for (float s = -halfWid; s <= halfWid + 0.01f; s += halfWid)
            {
                var q = p + fwd * a + side * s;
                foreach (var b in obstacles)
                    if (q.x > b.min.x - 0.25f && q.x < b.max.x + 0.25f && q.y > b.min.z - 0.25f && q.y < b.max.z + 0.25f) return false;
            }
        return true;
    }
    static float Ground(Vector2 p)
    {
        var t = Terrain.activeTerrain;
        float y = t != null ? t.SampleHeight(new Vector3(p.x, 0, p.y)) + t.transform.position.y : CampsiteBuild.GroundY(p.x, p.y);
        if (Physics.Raycast(new Vector3(p.x, y + 3, p.y), Vector3.down, out var hit, 6f, ~(1 << Foliage | 1 << PickupLayer), QueryTriggerInteraction.Ignore)) y = Mathf.Max(y, hit.point.y);
        return y;
    }

    // a free spot for a 2.3 x 1.1 m pile near `near`, long side across `facing`; off paths and pavement
    static Vector2 Spot(Vector2 near, Vector2 facing)
    {
        var along = new Vector2(facing.y, -facing.x);
        Vector2 best = near; float bestScore = -1e9f;
        for (int a = 0; a < 24; a++)
            for (float r = 1.5f; r <= 7f; r += 0.75f)
            {
                var q = near + new Vector2(Mathf.Cos(a * Mathf.PI / 12), Mathf.Sin(a * Mathf.PI / 12)) * r;
                if (!Clear(q, along, 1.25f, 0.6f) || CampsiteLayout.TrailDist(q.x, q.y) < 1.5f || CampsiteRoads.Edge(q.x, q.y) < 1.5f) continue;
                if ((q - CampsiteRoads.Turnaround).magnitude < CampsiteRoads.TurnaroundR + 1.6f) continue;
                float slope = Mathf.Abs(Ground(q + along * 1.1f) - Ground(q - along * 1.1f)) + Mathf.Abs(Ground(q + facing * 0.5f) - Ground(q - facing * 0.5f));
                float score = -r - slope * 10;
                if (score > bestScore) { bestScore = score; best = q; }
            }
        if (bestScore < -1e8f) Debug.LogWarning("[Bags] no clear pile spot near " + near);
        return best;
    }

    // ---- install -----------------------------------------------------------------------------------------------
    public static void Place()
    {
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(Dir + "Scripts/BagCrate.asset") == null) ProgramAsset();
        ImportSettings();
        var mesh = AssetDatabase.LoadAllAssetsAtPath(Dir + "Models/sleeping_bag.fbx").OfType<Mesh>().FirstOrDefault();
        if (mesh == null) { Debug.LogError("[Bags] model missing"); return; }
        var lining = Mat("lining", Color.white);
        // which submesh is the shell: the bigger one (283 of 378 faces); FBX material order is not kept reliably
        int shellSub = mesh.subMeshCount > 1 && mesh.GetSubMesh(1).indexCount > mesh.GetSubMesh(0).indexCount ? 1 : 0;
        var mats = Variants.Select((v, i) => shellSub == 1 ? new[] { lining, Mat(v, Tints[i]) } : new[] { Mat(v, Tints[i]), lining }).ToArray();
        AssetDatabase.SaveAssets();

        var root = new GameObject("BagsKit").transform;
        Obstacles(root);

        // the pool: PerVariant bags of each colour, parked out of sight until spawned
        var pg = new GameObject("SleepingBags"); pg.transform.SetParent(root, false);
        var pool = pg.AddComponent<VRCObjectPool>();
        var objs = new List<GameObject>();
        for (int k = 0; k < PerVariant; k++)
            for (int v = 0; v < Variants.Length; v++)
            {
                var g = Bag("Bag_" + Variants[v] + "_" + k, mesh, mats[v]);
                g.transform.SetParent(pg.transform, false);
                g.transform.localPosition = new Vector3(objs.Count * 2.5f, -50f, 0);
                objs.Add(g);
            }
        pool.Pool = objs.ToArray();

        // one pile beside the camp lantern crates (or near camp when the lights kit is left out). Cor 12-02 round 3 #20:
        // "two copies of sleeping bag and lantern stations, bring that down to one": the walk-in trailhead pile is gone.
        var spots = new List<(string name, Vector2 near, Vector2 facing)>();
        foreach (var (n, fallback, look) in new[] { ("Camp", CampsiteLayout.Camp + new Vector2(6, -6), CampsiteLayout.Camp) })
        {
            var crates = GameObject.Find("Crates_" + n);
            Vector2 near = crates != null ? new Vector2(crates.transform.position.x, crates.transform.position.z) : fallback;
            var f = (look - near); f = f.sqrMagnitude > 0.01f ? f.normalized : Vector2.up;
            spots.Add((n, near, f));
        }
        int pileN = 0;
        foreach (var (n, near, facing) in spots)
        {
            var at = Spot(near, facing);
            Pile(root, "BagPile_" + n, at, facing, mesh, mats, pool, pileN++);
        }
        Debug.Log($"[Bags] {objs.Count} bags ({Variants.Length} colours) in the pool, {pileN} piles");
    }

    // terrain detail plants (ferns, grass) poke through a pallet: clear them in the footprint (world box round it)
    static void ClearDetails(Transform t, float hx, float hz)
    {
        var ter = Terrain.activeTerrain; if (ter == null) return;
        var td = ter.terrainData; var o = ter.transform.position;
        Vector3 a = t.TransformPoint(new Vector3(-hx, 0, -hz)), b = t.TransformPoint(new Vector3(hx, 0, hz)), c = t.TransformPoint(new Vector3(-hx, 0, hz)), d = t.TransformPoint(new Vector3(hx, 0, -hz));
        float minX = Mathf.Min(a.x, b.x, c.x, d.x), maxX = Mathf.Max(a.x, b.x, c.x, d.x), minZ = Mathf.Min(a.z, b.z, c.z, d.z), maxZ = Mathf.Max(a.z, b.z, c.z, d.z);
        int x0 = Mathf.Clamp(Mathf.FloorToInt((minX - o.x) / td.size.x * td.detailWidth), 0, td.detailWidth - 1), x1 = Mathf.Clamp(Mathf.CeilToInt((maxX - o.x) / td.size.x * td.detailWidth), 0, td.detailWidth - 1);
        int z0 = Mathf.Clamp(Mathf.FloorToInt((minZ - o.z) / td.size.z * td.detailHeight), 0, td.detailHeight - 1), z1 = Mathf.Clamp(Mathf.CeilToInt((maxZ - o.z) / td.size.z * td.detailHeight), 0, td.detailHeight - 1);
        int w = x1 - x0 + 1, h = z1 - z0 + 1, n = 0;
        var inv = Quaternion.Inverse(t.rotation);
        for (int l = 0; l < td.detailPrototypes.Length; l++)
        {
            var m = td.GetDetailLayer(x0, z0, w, h, l); bool dirty = false;
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    if (m[j, i] == 0) continue;
                    var wp = new Vector3(o.x + (x0 + i + 0.5f) / td.detailWidth * td.size.x, 0, o.z + (z0 + j + 0.5f) / td.detailHeight * td.size.z);
                    var lp = inv * (wp - new Vector3(t.position.x, 0, t.position.z));
                    if (Mathf.Abs(lp.x) > hx || Mathf.Abs(lp.z) > hz) continue;
                    n += m[j, i]; m[j, i] = 0; dirty = true;
                }
            if (dirty) td.SetDetailLayer(x0, z0, l, m);
        }
        Debug.Log($"[Bags] {t.name}: cleared {n} detail plants");
    }

    // a low timber pallet with three bags laid flat on it (static, for show), and Interact handing out one of the pool
    static void Pile(Transform root, string name, Vector2 at, Vector2 facing, Mesh mesh, Material[][] mats, VRCObjectPool pool, int seed)
    {
        var b = mesh.bounds;
        bool longX = b.size.x >= b.size.z;
        float len = longX ? b.size.x : b.size.z, wid = longX ? b.size.z : b.size.x;
        var g = new GameObject(name); g.transform.SetParent(root, false);
        // the pallet's long side runs across `facing`; the bag model turned so its long side matches
        var fwd = new Vector3(facing.x, 0, facing.y);
        g.transform.SetPositionAndRotation(new Vector3(at.x, Ground(at), at.y), Quaternion.LookRotation(fwd));
        CampsiteSeat.Seat(g.transform, CampsiteBuild.GroundY, g.transform.rotation, 4, 0.01f);
        var wood = AssetDatabase.LoadAssetAtPath<Material>("Assets/Road/Generated/road_wood.mat");
        float pw = len + 0.2f, pd = wid + 0.2f, ph = 0.14f;
        void Part(string n, Vector3 pos, Vector3 size)
        {
            var c = GameObject.CreatePrimitive(PrimitiveType.Cube); c.name = n; Object.DestroyImmediate(c.GetComponent<Collider>());
            c.transform.SetParent(g.transform, false); c.transform.localPosition = pos; c.transform.localScale = size;
            if (wood != null) c.GetComponent<Renderer>().sharedMaterial = wood;
            GameObjectUtility.SetStaticEditorFlags(c, StaticEditorFlags.BatchingStatic);
        }
        for (int i = 0; i < 3; i++) Part("runner" + i, new Vector3((i - 1) * (pw / 2 - 0.06f), 0.05f, 0), new Vector3(0.09f, 0.1f, pd));
        for (int i = 0; i < 5; i++) Part("slat" + i, new Vector3(0, 0.12f, (i - 2) * (pd / 2 - 0.06f) / 2), new Vector3(pw, 0.03f, 0.12f));
        Quaternion modelRot = Quaternion.Euler(0, longX ? 0 : 90, 0);
        float y = ph; var rnd = new System.Random(seed * 7 + 3);
        for (int i = 0; i < 3; i++)
        {
            var d = new GameObject("display" + i); d.transform.SetParent(g.transform, false);
            var m = Model(d.transform, mesh, mats[(seed * 2 + i) % mats.Length], 0);
            m.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);
            d.transform.localPosition = new Vector3((float)(rnd.NextDouble() - 0.5) * 0.08f, y, (float)(rnd.NextDouble() - 0.5) * 0.06f);
            d.transform.localRotation = modelRot * Quaternion.Euler(0, (float)(rnd.NextDouble() - 0.5) * 6f + (i == 1 ? 180 : 0), 0);
            GameObjectUtility.SetStaticEditorFlags(m, StaticEditorFlags.BatchingStatic);
            y += Mathf.Max(b.size.y * 0.8f, 0.04f);
        }
        var box = g.AddComponent<BoxCollider>(); box.center = new Vector3(0, y / 2, 0); box.size = new Vector3(pw, y, pd);
        ClearDetails(g.transform, pw / 2 + 0.4f, pd / 2 + 0.4f);
        var sp = new GameObject("spawnAt").transform; sp.SetParent(g.transform, false);
        sp.localPosition = new Vector3(0, y + 0.08f, 0); sp.localRotation = modelRot;
        var cr = g.AddUdonSharpComponent<BagCrate>();
        cr.pool = pool; cr.spawnAt = sp;
        UdonSharpEditorUtility.CopyProxyToUdon(cr);
        var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(cr);
        ub.interactText = "Take a sleeping bag"; ub.proximity = 2.5f;
        obstacles.Add(new Bounds(g.transform.position, new Vector3(pw + 0.4f, 1, pw + 0.4f)));
    }
}

[InitializeOnLoad]
static class CampBagsHook
{
    static CampBagsHook()
    {
        EditorSceneManager.sceneSaving += (scene, path) =>
        {
            if (!CampsiteAuto.On) return;   // edit in place: saving never rebuilds (Cor 12-03)
            if (!path.Replace('\\', '/').EndsWith("Campsite/TestForestVRC.unity")) return;
            if (GameObject.Find("BagsKit") != null || GameObject.Find("Woodcutting") == null) return;
            if (System.Environment.GetCommandLineArgs().Contains("-noBags")) return;
            // the piles stand beside the lantern crates: build the lights kit first if its hook has not run yet
            // (its own hook then finds LightsKit and skips)
            if (GameObject.Find("LightsKit") == null && !System.Environment.GetCommandLineArgs().Contains("-noLights")) CampLightsSetup.Place();
            CampBagsSetup.Place();
        };
    }
}
