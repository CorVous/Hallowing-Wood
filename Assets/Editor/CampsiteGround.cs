using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Forest floor for the test forest: a terrain blending four Poly Haven ground scans, and instanced
// scanned props (rocks, logs, stumps, branches, ferns, the fire pit), each with its own LOD fade-out.
public static class CampsiteGround
{
    const string Dir = "Assets/Campsite/";
    const string Props = Dir + "Props/";
    const string Ground = Dir + "Ground/";
    const float Size = 600, Bottom = -25, Height = 50;

    static float Clearing(float x, float z) => Mathf.Sqrt(x * x + z * z);

    // ---- terrain ---------------------------------------------------------------------------------
    static TerrainLayer Layer(string name, float tile)
    {
        string path = Dir + "Generated/layer_" + name + ".terrainlayer";
        var l = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
        if (l == null) { l = new TerrainLayer(); AssetDatabase.CreateAsset(l, path); }
        // wet versions: colour darkened where damp, smoothness in alpha (made by tools from the Poly Haven ARM maps)
        l.diffuseTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Ground + name + "_wet_2k.png") ?? AssetDatabase.LoadAssetAtPath<Texture2D>(Ground + name + "_diff_2k.jpg");
        var ni = AssetImporter.GetAtPath(Ground + name + "_nor_gl_2k.jpg") as TextureImporter;
        if (ni != null && ni.textureType != TextureImporterType.NormalMap) { ni.textureType = TextureImporterType.NormalMap; ni.SaveAndReimport(); }
        l.normalMapTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Ground + name + "_nor_gl_2k.jpg");
        l.normalScale = 1f; l.tileSize = new Vector2(tile, tile); l.smoothness = 0.5f; l.metallic = 0;
        EditorUtility.SetDirty(l);
        return l;
    }

    public static void BuildTerrain(System.Func<float, float, float> groundY)
    {
        string path = Dir + "Generated/ForestTerrain.asset";
        var td = AssetDatabase.LoadAssetAtPath<TerrainData>(path);
        if (td == null) { td = new TerrainData(); AssetDatabase.CreateAsset(td, path); }
        td.heightmapResolution = 1025;
        td.size = new Vector3(Size, Height, Size);
        int hr = td.heightmapResolution;
        var h = new float[hr, hr];
        for (int j = 0; j < hr; j++) for (int i = 0; i < hr; i++)
        {
            float x = -Size / 2 + Size * i / (hr - 1), z = -Size / 2 + Size * j / (hr - 1);
            h[j, i] = (groundY(x, z) - Bottom) / Height;
        }
        td.SetHeights(0, 0, h);

        // layers: 0 needle duff, 1 moss, 2 trail dirt, 3 needles over moss
        td.terrainLayers = new[] { Layer("mud_forest", 3.5f), Layer("moss001", 2.5f), Layer("rocky_trail_02", 3f), Layer("forest_leaves_02", 3.5f) };
        td.alphamapResolution = 1024;
        int ar = td.alphamapResolution;
        var a = new float[ar, ar, 4];
        for (int j = 0; j < ar; j++) for (int i = 0; i < ar; i++)
        {
            float x = -Size / 2 + Size * (i + 0.5f) / ar, z = -Size / 2 + Size * (j + 0.5f) / ar;
            float jitter = (Mathf.PerlinNoise(x * 0.25f + 3, z * 0.25f + 9) - 0.5f) * 3f;
            float dTrail = CampsiteLayout.TrailDist(x, z), dRiver = CampsiteLayout.River.Dist(x, z), e = CampsiteLayout.LakeE(x, z);
            float trail = Mathf.Max(1 - Mathf.SmoothStep(0, 1, (CampsiteLayout.CampDist(x, z) - 11 + jitter) / 4), 1 - Mathf.SmoothStep(0, 1, (dTrail - 1.2f + jitter * 0.3f) / 1.0f));
            // rocky banks along the river and around the lake
            trail = Mathf.Max(trail, 1 - Mathf.SmoothStep(0, 1, (dRiver - CampsiteLayout.RiverHalfWidth - 2.5f + jitter * 0.5f) / 2.5f));
            trail = Mathf.Max(trail, 1 - Mathf.SmoothStep(0, 1, (e - 1.04f + jitter * 0.01f) / 0.06f));
            float wet = 1 - Mathf.SmoothStep(0, 1, (Mathf.Min(dRiver - 8, (e - 1.1f) * 60)) / 14);
            float moss = Mathf.SmoothStep(0, 1, (Mathf.PerlinNoise(x * 0.035f + 50, z * 0.035f + 20) - 0.42f) / 0.25f);
            float leaves = Mathf.SmoothStep(0, 1, (Mathf.PerlinNoise(x * 0.09f + 7, z * 0.09f + 70) - 0.5f) / 0.2f) * 0.7f;
            float w0 = 1, w1 = moss * 1.3f + wet * 2.5f, w3 = leaves;
            float rest = 1 - trail;
            float sum = w0 + w1 + w3;
            a[j, i, 0] = rest * w0 / sum; a[j, i, 1] = rest * w1 / sum; a[j, i, 3] = rest * w3 / sum; a[j, i, 2] = trail;
        }
        td.SetAlphamaps(0, 0, a);
        EditorUtility.SetDirty(td);

        var go = Terrain.CreateTerrainGameObject(td);
        go.name = "Terrain";
        go.transform.position = new Vector3(-Size / 2, Bottom, -Size / 2);
        var t = go.GetComponent<Terrain>();
        t.drawInstanced = true;
        t.heightmapPixelError = 4;
        t.basemapDistance = 300;   // the distant base map has no AO, so keep the full shader further out
        t.shadowCastingMode = ShadowCastingMode.Off;
        // Standard terrain: smoothness comes from the wet textures' alpha (glossy where wet)
        var tm = AssetDatabase.LoadAssetAtPath<Material>(Dir + "Generated/terrain_std.mat");
        if (tm == null) { tm = new Material(Shader.Find("Nature/Terrain/Standard")); AssetDatabase.CreateAsset(tm, Dir + "Generated/terrain_std.mat"); }
        tm.shader = Shader.Find("Campsite/Terrain AO");   // Standard terrain + baked ground AO (set after scatter)
        t.materialTemplate = tm;
        Object.DestroyImmediate(go.GetComponent<TerrainCollider>());
    }

    // ---- prop prefabs ------------------------------------------------------------------------------
    public class PropSet { public string asset; public List<GameObject> parts = new List<GameObject>(); }

    // materials are named after the scan's texture set (Poly Haven material name without Blender's ".001")
    static Material PropMat(string asset, bool foliage, string texSet = null)
    {
        texSet = texSet ?? asset;
        if (texSet == "wooden_picnic_table_table") texSet = "wooden_picnic_table_top"; // material and texture names differ in this scan
        string path = Dir + "Generated/prop_" + texSet + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        var sh = Shader.Find(foliage ? "Campsite/Foliage" : "Standard");
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh;
        // foliage: a PNG with the scan's alpha map packed in wins over the JPG (which has no alpha)
        var diff = AssetDatabase.LoadAssetAtPath<Texture2D>(Props + asset + "/" + texSet + "_diff_2k.png") ?? AssetDatabase.LoadAssetAtPath<Texture2D>(Props + asset + "/" + texSet + "_diff_2k.jpg");
        var nrm = AssetDatabase.LoadAssetAtPath<Texture2D>(Props + asset + "/" + texSet + "_nor_gl_2k.jpg");
        m.SetTexture("_MainTex", diff); m.SetTexture("_BumpMap", nrm);
        if (foliage) { m.SetFloat("_Value", 1f); m.SetFloat("_Saturation", 1f); m.SetFloat("_Cutoff", 0.45f); }
        else { m.EnableKeyword("_NORMALMAP"); m.SetFloat("_Glossiness", 0.12f); }
        // forest-floor scans grow moss on their upper faces
        if (!foliage && (asset.StartsWith("rock_moss") || asset.StartsWith("tree_stump") || asset.StartsWith("dead_tree_trunk")))
        {
            m.shader = Shader.Find("Campsite/Mossy Prop");
            m.SetTexture("_MossTex", AssetDatabase.LoadAssetAtPath<Texture2D>(Ground + "moss004_wet_2k.png"));
            m.SetTexture("_MossNormal", AssetDatabase.LoadAssetAtPath<Texture2D>(Ground + "moss004_nor_gl_2k.jpg"));
            m.SetFloat("_MossAmount", asset.StartsWith("rock") ? 0.8f : 0.65f);
        }
        if (texSet.Contains("glass"))
        {
            m.color = new Color(1, 1, 1, 0.35f); m.SetFloat("_Glossiness", 0.9f);
            m.SetFloat("_Mode", 3); m.SetInt("_SrcBlend", (int)BlendMode.One); m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha); m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_ALPHAPREMULTIPLY_ON"); m.renderQueue = (int)RenderQueue.Transparent;
        }
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    [System.Serializable] class PartsJson { public string[] materials; }

    public static PropSet BuildProps(string asset, float h0, float h1, bool foliage, bool shadows)
    {
        var set = new PropSet { asset = asset };
        var mat = PropMat(asset, foliage);
        // per-part material lists from prep_props.py (slot order = submesh order)
        var partMats = new Dictionary<string, Material[]>();
        string jp = Props + asset + "/" + asset + "_parts.json";
        if (File.Exists(jp))
        {
            var txt = File.ReadAllText(jp);
            int at = txt.IndexOf("\"parts\"");
            foreach (System.Text.RegularExpressions.Match mm in System.Text.RegularExpressions.Regex.Matches(txt.Substring(txt.IndexOf("{", at) + 1), @"""([^""]+)"": \{[^}]*?""materials"": \[([^\]]*)\]"))
            {
                var names = System.Text.RegularExpressions.Regex.Matches(mm.Groups[2].Value, @"""([^""]*)""").Cast<System.Text.RegularExpressions.Match>().Select(x => x.Groups[1].Value.Split('.')[0]).ToArray();
                if (names.Length > 0) partMats[mm.Groups[1].Value] = names.Select(n => PropMat(asset, foliage, n)).ToArray();
            }
        }
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(Props + asset + "/" + asset + ".fbx");
        var bases = model.GetComponentsInChildren<MeshFilter>(true).Select(f => f.name).Where(n => n.EndsWith("_LOD0")).Select(n => n.Substring(0, n.Length - 5)).Distinct();
        foreach (var b in bases)
        {
            var root = new GameObject(b);
            var lods = new List<LOD>();
            float[] hs = { h0, h1 };
            for (int li = 0; li < 2; li++)
            {
                var src = model.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(f => f.name == b + "_LOD" + li);
                if (src == null) continue;
                var c = new GameObject(src.name);
                c.transform.SetParent(root.transform, false);
                c.transform.localPosition = src.transform.localPosition; c.transform.localRotation = src.transform.localRotation; c.transform.localScale = src.transform.localScale;
                c.AddComponent<MeshFilter>().sharedMesh = src.sharedMesh;
                var r = c.AddComponent<MeshRenderer>();
                r.sharedMaterials = partMats.TryGetValue(b.Replace("_", "_"), out var pm) && pm.Length == src.sharedMesh.subMeshCount ? pm : Enumerable.Repeat(mat, src.sharedMesh.subMeshCount).ToArray();
                r.shadowCastingMode = shadows && li == 0 ? ShadowCastingMode.On : ShadowCastingMode.Off;
                r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                lods.Add(new LOD(hs[li], new Renderer[] { r }));
            }
            var lg = root.AddComponent<LODGroup>();
            lg.SetLODs(lods.ToArray()); lg.fadeMode = LODFadeMode.CrossFade; lg.animateCrossFading = true; lg.RecalculateBounds();
            set.parts.Add(PrefabUtility.SaveAsPrefabAsset(root, Dir + "Generated/" + b + ".prefab"));
            Object.DestroyImmediate(root);
        }
        return set;
    }

    // ---- camp: Poly Haven scans around the fire (the tent stays a placeholder until Cor's own) -----
    static void DressCamp(System.Func<float, float, float> groundY, Transform root, PropSet stump)
    {
        var c = CampsiteLayout.Camp;
        var table = BuildProps("wooden_picnic_table", 0.02f, 0.006f, false, true);
        var stool = BuildProps("folding_wooden_stool", 0.03f, 0.008f, false, true);
        var lantern = BuildProps("wooden_lantern_01", 0.02f, 0.006f, false, true);
        var axe = BuildProps("wooden_axe", 0.02f, 0.006f, false, true);
        var bucket = BuildProps("wooden_bucket_01", 0.02f, 0.006f, false, true);
        var crate = BuildProps("wooden_crate_01", 0.02f, 0.006f, false, true);
        var barrels = BuildProps("wooden_barrels_01", 0.02f, 0.006f, false, true);
        GameObject At(PropSet set, string part, float dx, float dz, float yaw, float lift = 0, Vector3? tilt = null)
        {
            var prefab = part == null ? set.parts[0] : set.parts.First(p => p.name.EndsWith(part));
            var g = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root);
            float x = c.x + dx, z = c.y + dz;
            g.transform.SetPositionAndRotation(new Vector3(x, groundY(x, z) + lift, z), Quaternion.Euler(0, yaw, 0) * Quaternion.Euler(tilt ?? Vector3.zero));
            return g;
        }
        At(table, null, 5.5f, 4.5f, 25);
        At(lantern, null, 5.2f, 4.3f, 40, 0.76f);                 // on the table top
        foreach (var a in new[] { 200f, 255f, 310f })                 // stools facing the fire
        {
            float r = 2.4f, rad = a * Mathf.Deg2Rad;
            At(stool, null, Mathf.Cos(rad) * r, Mathf.Sin(rad) * r, 90 - a + 180);
        }
        At(stump, null, -3.2f, -4.2f, 10);                            // chopping stump with the axe beside it
        At(axe, null, -2.4f, -3.6f, 70, 0.03f, new Vector3(0, 0, 90));
        At(bucket, null, 1.9f, -1.6f, 0);
        At(crate, null, -4.3f, 5.6f, 30);
        At(barrels, "barrel01", -8.2f, -1.5f, 0);
        At(barrels, "barrel02", -8.9f, -0.6f, 70);
    }

    // ---- scatter -----------------------------------------------------------------------------------
    public static void Scatter(Transform forest, System.Func<float, float, float> groundY)
    {
        var rocksBig = BuildProps("rock_moss_set_01", 0.05f, 0.012f, false, true);
        var rocksSmall = BuildProps("rock_moss_set_02", 0.05f, 0.015f, false, true);
        var stumps = new[] { BuildProps("tree_stump_01", 0.05f, 0.012f, false, true), BuildProps("tree_stump_02", 0.05f, 0.012f, false, true) };
        var logs = BuildProps("dead_tree_trunk_02", 0.04f, 0.01f, false, true);
        var branches = BuildProps("dry_branches_medium_01", 0.04f, 0.015f, false, false);
        var ferns = BuildProps("fern_02", 0.07f, 0.03f, true, false);
        var pit = BuildProps("stone_fire_pit", 0.02f, 0.005f, false, true);

        var trees = new List<Vector2>();
        foreach (Transform t in forest) trees.Add(new Vector2(t.position.x, t.position.z));
        var grid = new Dictionary<(int, int), List<Vector2>>();
        foreach (var t in trees) { var key = ((int)Mathf.Floor(t.x / 4), (int)Mathf.Floor(t.y / 4)); if (!grid.TryGetValue(key, out var l)) grid[key] = l = new List<Vector2>(); l.Add(t); }
        var rng = new System.Random(11);
        float R() => (float)rng.NextDouble();
        Ecology.Build(forest, groundY);
        Ecology.PaintTerrain();
        bool Open(float x, float z, float clear, float treeGap)
        {
            if (Mathf.Abs(x) > 285 || Mathf.Abs(z) > 285) return false;
            if (CampsiteLayout.CampDist(x, z) < clear) return false;
            if (CampsiteLayout.TrailDist(x, z) < 2.2f + clear * 0.05f) return false;
            if (CampsiteLayout.River.Dist(x, z) < CampsiteLayout.RiverHalfWidth + 1.5f) return false;
            float le = CampsiteLayout.LakeE(x, z);
            if (le < 1.06f || (le < 1.5f && groundY(x, z) < CampsiteBuild.LakeLevel + 0.3f)) return false;   // nothing standing in the shallows
            if (clear > 6 && CampsiteBigTree.Inside(x, z, 1f)) return false;
            if (treeGap > 0)
            {
                var p = new Vector2(x, z); int gx = (int)Mathf.Floor(x / 4), gz = (int)Mathf.Floor(z / 4);
                for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++)
                    if (grid.TryGetValue((gx + a, gz + b), out var l)) foreach (var t in l) if ((t - p).sqrMagnitude < treeGap * treeGap) return false;
            }
            return true;
        }
        // no standing trunk within 'gap' of (x, z); the big tree's trunk is far wider
        bool ClearOfTrunks(float x, float z, float gap)
        {
            if (CampsiteBigTree.Inside(x, z, 1.5f)) return false;
            var p = new Vector2(x, z); int gx = (int)Mathf.Floor(x / 4), gz = (int)Mathf.Floor(z / 4);
            for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++)
                if (grid.TryGetValue((gx + a, gz + b), out var l)) foreach (var t in l) if ((t - p).sqrMagnitude < gap * gap) return false;
            return true;
        }
        var root = new GameObject("ForestFloor").transform;
        int n = 0;
        GameObject Put(GameObject prefab, float x, float z, float scale, float sink, float tilt)
        {
            var g = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root);
            g.transform.SetPositionAndRotation(new Vector3(x, groundY(x, z) - sink, z), Quaternion.Euler((R() - 0.5f) * tilt, R() * 360, (R() - 0.5f) * tilt));
            g.transform.localScale = Vector3.one * scale; n++;
            // follow the slope: shared clumps and long logs are flat in their own space, so on a slope the downhill
            // side would float; fern clumps also try four yaws and keep the one that buries least
            if (prefab.name.StartsWith("fern_clump")) CampsiteSeat.SeatBestYaw(g.transform, groundY, g.transform.rotation, CampsiteSeat.TiltFor(prefab.name), sink);
            else CampsiteSeat.Seat(g.transform, groundY, g.transform.rotation, CampsiteSeat.TiltFor(prefab.name), sink);
            return g;
        }
        GameObject Pick(PropSet s) => s.parts[rng.Next(s.parts.Count)];

        // fire pit in the clearing
        Put(pit.parts[0], CampsiteLayout.Camp.x, CampsiteLayout.Camp.y, 1.15f, 0.05f, 0);
        DressCamp(groundY, root, stumps[0]);

        // rock clusters
        for (int c = 0; c < 900; c++)
        {
            float cx = (R() - 0.5f) * 560, cz = (R() - 0.5f) * 560;
            if (!Open(cx, cz, 20, 2.5f)) continue;
            if (R() > 0.25f + Ecology.Gradient(cx, cz).magnitude * 6f) continue;   // rocks show where slopes erode
            int k = 1 + rng.Next(4);
            for (int i = 0; i < k; i++)
            {
                float x = cx + (R() - 0.5f) * 6, z = cz + (R() - 0.5f) * 6;
                if (!Open(x, z, 18, 1.8f)) continue;
                bool big = i == 0 && R() < 0.6f;
                float s = big ? 0.6f + R() * 0.6f : 0.5f + R() * 0.8f;
                Put(Pick(big ? rocksBig : rocksSmall), x, z, s, s * 0.35f, 20);
            }
        }
        // scattered small rocks along the path and clearing edge
        var tp = CampsiteLayout.Trail.pts;
        for (int i = 0; i < 160; i++)
        {
            int k = rng.Next(tp.Count - 1); var d = (tp[k + 1] - tp[k]).normalized; var side = new Vector2(-d.y, d.x) * ((R() < 0.5f ? -1 : 1) * (2.6f + R() * 2.5f));
            float x = tp[k].x + side.x, z = tp[k].y + side.y;
            if (CampsiteLayout.River.Dist(x, z) < CampsiteLayout.RiverHalfWidth + 2 || CampsiteLayout.LakeE(x, z) < 1.06f || CampsiteLayout.TrailDist(x, z) < 2.4f) continue;
            Put(Pick(rocksSmall), x, z, 0.25f + R() * 0.35f, 0.1f, 25);
        }
        // boulders along the river, some standing in the water
        var rp = CampsiteLayout.River.pts;
        for (int i = 0; i < 220; i++)
        {
            int k = rng.Next(rp.Count - 1); var d = (rp[k + 1] - rp[k]).normalized; var side = new Vector2(-d.y, d.x) * ((R() < 0.5f ? -1 : 1) * (CampsiteLayout.RiverHalfWidth - 1.5f + R() * 6f));
            float x = rp[k].x + side.x, z = rp[k].y + side.y;
            if (Mathf.Abs(x) > 290 || Mathf.Abs(z) > 290 || CampsiteLayout.TrailDist(x, z) < 6) continue;
            bool big = R() < 0.35f; float s = big ? 0.5f + R() * 0.5f : 0.4f + R() * 0.8f;
            Put(Pick(big ? rocksBig : rocksSmall), x, z, s, s * 0.3f, 25);
        }
        // stumps: more along the trail (trees cut to clear it), few deep in the forest
        for (int i = 0; i < 2000; i++)
        {
            float x = (R() - 0.5f) * 560, z = (R() - 0.5f) * 560;
            float near = 1 - Mathf.SmoothStep(0, 1, (CampsiteLayout.TrailDist(x, z) - 4) / 25);
            if (R() > 0.12f + near * 0.5f || !Open(x, z, 16, 2f)) continue;
            Put(Pick(stumps[rng.Next(2)]), x, z, 0.8f + R() * 0.5f, 0.08f, 6);
        }
        // fallen logs lie roughly downhill; ferns gather along them
        var logSpots = new List<(Vector2 p, Vector2 dir)>(); int logsFloating = 0; float logsWorst = 0;
        for (int i = 0; i < 1100; i++)
        {
            float x = (R() - 0.5f) * 560, z = (R() - 0.5f) * 560;
            if (!Open(x, z, 16, 2.5f)) continue;
            var down = -Ecology.Gradient(x, z); if (down.sqrMagnitude < 1e-6f) down = new Vector2(1, 0);
            float ang = Mathf.Atan2(down.y, down.x) + (R() - 0.5f) * 1.2f;
            var dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
            var g = Put(Pick(logs), x, z, 0.9f + R() * 0.6f, 0.12f, 4);
            float flip = R() < 0.5f ? 0 : 180; var lean = Quaternion.Euler((R() - 0.5f) * 4, 0, (R() - 0.5f) * 4);
            // the log is ~8 m long but Open() only checked its centre: turn it until no part of it runs into a
            // standing trunk (or the big tree), else drop it
            bool placed = false;
            foreach (float turn in new[] { 0f, 20f, -20f, 40f, -40f, 65f, -65f, 90f })
            {
                g.transform.rotation = Quaternion.Euler(0, -ang * Mathf.Rad2Deg + flip + turn, 0) * lean;
                CampsiteSeat.Seat(g.transform, groundY, g.transform.rotation, CampsiteSeat.TiltFor(g.name), 0.12f);
                if (CampsiteSeat.WorldFootprint(g.transform).All(q => ClearOfTrunks(q.x, q.z, 1.7f))) { placed = true; float a2 = ang - turn * Mathf.Deg2Rad; dir = new Vector2(Mathf.Cos(a2), Mathf.Sin(a2)); break; }
            }
            if (!placed) { Object.DestroyImmediate(g); n--; continue; }
            logSpots.Add((new Vector2(x, z), dir));
            float fl = CampsiteSeat.Float(g.transform, groundY); if (fl > 0.1f) { logsFloating++; logsWorst = Mathf.Max(logsWorst, fl); }
        }
        Debug.Log($"[Campsite] fallen logs: {logSpots.Count}, {logsFloating} with a point more than 10 cm off the ground (worst {logsWorst:F2} m)");
        // branches: dropped by the trees above, so under crowns and near trunks, a few in the open
        for (int i = 0; i < 9000; i++)
        {
            float x, z;
            if (R() < 0.85f && trees.Count > 0)
            {
                var t = trees[rng.Next(trees.Count)]; float a = R() * Mathf.PI * 2, r = 0.8f + Mathf.Pow(R(), 0.7f) * 6.5f;
                x = t.x + Mathf.Cos(a) * r; z = t.y + Mathf.Sin(a) * r;
            }
            else { x = (R() - 0.5f) * 560; z = (R() - 0.5f) * 560; }
            if (Open(x, z, 4, 0.6f)) Put(Pick(branches), x, z, 0.7f + R() * 0.8f, 0.02f, 10);
        }
        // ferns: clumps where it is damp and part-shaded (stream banks, log sides, gaps under the canopy)
        int ferns_placed = 0;
        var clumps = BuildFernClumps(ferns);
        void Clump(float cx, float cz, int count, float radius, float grow = 1f)
        {
            // one shared clump mesh holds ~10 ferns; big patches get a few clumps spread over the radius
            int k = Mathf.Max(1, Mathf.RoundToInt(count / 20f + (radius > 3.5f ? 1 : 0)));
            for (int i = 0; i < k && ferns_placed < 55000; i++)
            {
                float r = (k > 1 ? radius * 0.6f : 0) * Mathf.Sqrt(R()), a = R() * Mathf.PI * 2;
                float x = cx + Mathf.Cos(a) * r, z = cz + Mathf.Sin(a) * r;
                if (!Open(x, z, 13, 1.6f)) continue;
                Put(Pick(clumps), x, z, (0.85f + R() * 0.35f) * grow, 0.05f, 4); ferns_placed += 20;
            }
        }
        // sword ferns line both sides of the trails, 2-4 m out, every few metres
        foreach (var line in new[] { CampsiteLayout.Trail, CampsiteLayout.Spur })
            for (int s = 0; s + 1 < line.pts.Count; s += 3)
            {
                var a = line.pts[s]; var b = line.pts[s + 1]; float len = (b - a).magnitude; var dir = (b - a) / Mathf.Max(len, 1e-3f); var side = new Vector2(-dir.y, dir.x);
                for (float t = 0; t < len; t += 2.6f)
                    foreach (var sg in new[] { -1f, 1f })
                    {
                        if (R() > 0.75f) continue;
                        var at = a + dir * (t + R() * 1.5f) + side * sg * (2.4f + R() * 1.8f);
                        Clump(at.x, at.y, 6 + rng.Next(6), 1.2f);
                    }
            }
        foreach (var (p, dir) in logSpots)
            if (R() < 0.6f) { var side = new Vector2(-dir.y, dir.x) * (R() < 0.5f ? -1.2f : 1.2f); var at = p + dir * ((R() - 0.5f) * 3) + side; Clump(at.x, at.y, 3 + rng.Next(5), 1.8f); }
        for (int i = 0; i < 400000 && ferns_placed < 55000; i++)
        {
            float x = (R() - 0.5f) * 560, z = (R() - 0.5f) * 560;
            float shade = Ecology.Shade(x, z), wet = Ecology.Moisture(x, z);
            float partShade = 1 - Mathf.Abs(shade - 0.55f) * 1.6f;          // deep shade and full sun both thin them out
            float suit = Mathf.Clamp01(wet * 0.75f + partShade * 0.45f + (Mathf.PerlinNoise(x * 0.03f + 9, z * 0.03f + 4) - 0.5f) * 0.6f);
            float edge = 1 - Mathf.Clamp01((CampsiteLayout.TrailDist(x, z) - 6) / 14);   // away from the trails: sparser, bigger
            if (R() > suit * suit * 0.5f * (0.55f + 0.45f * edge)) continue;
            Clump(x, z, 4 + rng.Next(14), 1.5f + R() * 3f, 1.25f - 0.25f * edge);
        }
        // one of each prop beside the LOD line-up, for a close check
        float lx = 1988;
        foreach (var set in new[] { rocksBig, rocksSmall, stumps[0], stumps[1], logs, branches, ferns, pit })
        {
            var g = (GameObject)PrefabUtility.InstantiatePrefab(set.parts[0], root);
            g.transform.position = new Vector3(lx, 0, 40); lx += 3.2f;
        }
        Debug.Log($"[Campsite] floor props placed: {n} (ferns {ferns_placed})");
    }

    // ---- ecology: shade from the crowns, moisture from the river, lake and low ground ----------------
    public static class Ecology
    {
        const float Cell = 2f, Half = 300f; const int N = 300;
        static float[,] shade = new float[N, N];
        static System.Func<float, float, float> gy;

        public static void Build(Transform forest, System.Func<float, float, float> groundY)
        {
            gy = groundY; shade = new float[N, N];
            foreach (Transform t in forest)
            {
                bool edge = t.name.Contains("fir_v1") || t.name.Contains("fir_v2") || t.name.Contains("fir_v3") || t.name.StartsWith("Foreground");
                float rc = (edge ? 7.5f : 6.5f) * t.localScale.x;
                if (t.name == "BigTree") rc = 14 * CampsiteBigTree.Scale;
                int ci = (int)((t.position.x + Half) / Cell), cj = (int)((t.position.z + Half) / Cell), rr = Mathf.CeilToInt(rc / Cell);
                for (int j = cj - rr; j <= cj + rr; j++) for (int i = ci - rr; i <= ci + rr; i++)
                {
                    if (i < 0 || j < 0 || i >= N || j >= N) continue;
                    float dx = (i + 0.5f) * Cell - Half - t.position.x, dz = (j + 0.5f) * Cell - Half - t.position.z;
                    float d = Mathf.Sqrt(dx * dx + dz * dz) / rc;
                    if (d < 1) shade[i, j] += (1 - d * d) * 0.55f;
                }
            }
            for (int j = 0; j < N; j++) for (int i = 0; i < N; i++) shade[i, j] = Mathf.Clamp01(shade[i, j]);
        }

        public static float Shade(float x, float z)
        {
            float fx = (x + Half) / Cell - 0.5f, fz = (z + Half) / Cell - 0.5f;
            int i = Mathf.Clamp((int)fx, 0, N - 2), j = Mathf.Clamp((int)fz, 0, N - 2); float u = Mathf.Clamp01(fx - i), v = Mathf.Clamp01(fz - j);
            return Mathf.Lerp(Mathf.Lerp(shade[i, j], shade[i + 1, j], u), Mathf.Lerp(shade[i, j + 1], shade[i + 1, j + 1], u), v);
        }

        public static Vector2 Gradient(float x, float z) => new Vector2(gy(x + 1, z) - gy(x - 1, z), gy(x, z + 1) - gy(x, z - 1)) * 0.5f;

        public static float Moisture(float x, float z)
        {
            float river = 1 - Mathf.SmoothStep(0, 1, (CampsiteLayout.River.Dist(x, z) - CampsiteLayout.RiverHalfWidth - 1) / 22);
            float lake = 1 - Mathf.SmoothStep(0, 1, (CampsiteLayout.LakeE(x, z) - 1.0f) / 0.45f);
            // hollows hold water: lower than the ground 12 m around
            float here = gy(x, z), around = (gy(x + 12, z) + gy(x - 12, z) + gy(x, z + 12) + gy(x, z - 12)) * 0.25f;
            float hollow = Mathf.Clamp01((around - here) * 0.8f);
            return Mathf.Clamp01(Mathf.Max(river, lake) + hollow * 0.6f);
        }

        // ground layers: 0 needle duff, 1 moss, 2 trail dirt, 3 needles over moss
        public static void PaintTerrain()
        {
            var terrain = Object.FindObjectOfType<Terrain>(); var td = terrain.terrainData;
            int ar = td.alphamapResolution; var a = new float[ar, ar, 4];
            for (int j = 0; j < ar; j++) for (int i = 0; i < ar; i++)
            {
                float x = -Size / 2 + Size * (i + 0.5f) / ar, z = -Size / 2 + Size * (j + 0.5f) / ar;
                float jitter = (Mathf.PerlinNoise(x * 0.25f + 3, z * 0.25f + 9) - 0.5f) * 3f, fine = Mathf.PerlinNoise(x * 0.6f + 1, z * 0.6f + 2);
                float dTrail = CampsiteLayout.TrailDist(x, z), dRiver = CampsiteLayout.River.Dist(x, z), e = CampsiteLayout.LakeE(x, z);
                // trail: bare core, trampled edge that breaks up into duff
                float trail = 1 - Mathf.SmoothStep(0, 1, (dTrail - 1.1f + jitter * 0.25f) / 0.8f);
                float trampled = (1 - Mathf.SmoothStep(0, 1, (dTrail - 2.2f + jitter * 0.6f) / 1.6f)) * (0.35f + fine * 0.5f);
                trail = Mathf.Max(trail, trampled);
                trail = Mathf.Max(trail, 1 - Mathf.SmoothStep(0, 1, (CampsiteLayout.CampDist(x, z) - 11 + jitter) / 4));
                trail = Mathf.Max(trail, 1 - Mathf.SmoothStep(0, 1, (dRiver - CampsiteLayout.RiverHalfWidth - 2.5f + jitter * 0.5f) / 2.5f));
                trail = Mathf.Max(trail, 1 - Mathf.SmoothStep(0, 1, (e - 1.04f + jitter * 0.01f) / 0.06f));
                float sh = Shade(x, z), wet = Moisture(x, z);
                float pn = Mathf.PerlinNoise(x * 0.05f + 50, z * 0.05f + 20), pf = Mathf.PerlinNoise(x * 0.18f + 7, z * 0.18f + 3);
                float needles = 0.15f + sh * 0.7f * (0.5f + pf);                           // litter under the crowns, in drifts
                float moss = 0.35f + wet * 2.5f + sh * 1.6f * pn + 0.4f * pf;              // PNW: moss carpets the damp shade
                float duff = 0.3f + (1 - wet) * 0.4f * (1 - pn);
                // sharpen the mix so layers form patches instead of a muddy average
                needles = needles * needles * needles; moss = moss * moss * moss; duff = duff * duff * duff;
                float rest = 1 - trail, sum = duff + moss + needles;
                a[j, i, 0] = rest * duff / sum; a[j, i, 1] = rest * moss / sum; a[j, i, 3] = rest * needles / sum; a[j, i, 2] = trail;
            }
            td.SetAlphamaps(0, 0, a);
            EditorUtility.SetDirty(td);
        }
    }


    // ---- fern clumps: a few shared clump meshes (8-12 ferns each, LOD0 + LOD1), instanced, instead of single
    // ferns: about a tenth of the objects for the CPU, and the meshes stay shared (no per-patch geometry)
    public static PropSet BuildFernClumps(PropSet ferns, int variants = 6)
    {
        var set = new PropSet { asset = "fern_clump" };
        var rng = new System.Random(21);
        float R() => (float)rng.NextDouble();
        var mat = PropMat("fern_02", true);
        for (int v = 0; v < variants; v++)
        {
            int n = 18 + rng.Next(7); float radius = 2.1f + R() * 0.7f;   // bigger clumps: half the objects for the CPU
            var picks = new List<(GameObject prefab, Matrix4x4 m)>();
            for (int k = 0; k < n; k++)
            {
                float r = radius * Mathf.Sqrt(R()), a = R() * Mathf.PI * 2, centre = 1 - r / radius;
                var pos = new Vector3(Mathf.Cos(a) * r, -0.05f, Mathf.Sin(a) * r);
                var rot = Quaternion.Euler((R() - 0.5f) * 12, R() * 360, (R() - 0.5f) * 12);
                picks.Add((ferns.parts[rng.Next(ferns.parts.Count)], Matrix4x4.TRS(pos, rot, Vector3.one * (1.6f + centre * 1.0f + R() * 0.6f))));
            }
            var root = new GameObject("fern_clump_" + v);
            var lods = new List<LOD>(); float[] hs = { 0.2f, 0.08f };
            for (int li = 0; li < 2; li++)
            {
                var combine = new List<CombineInstance>();
                foreach (var (prefab, m) in picks)
                {
                    var lg = prefab.GetComponent<LODGroup>(); var ls = lg.GetLODs(); if (ls.Length <= li) continue;
                    var r0 = ls[li].renderers[0]; var mf = r0.GetComponent<MeshFilter>();
                    combine.Add(new CombineInstance { mesh = mf.sharedMesh, transform = m * prefab.transform.worldToLocalMatrix * r0.transform.localToWorldMatrix });
                }
                string mp = Dir + "Generated/fern_clump_" + v + "_LOD" + li + ".asset";
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(mp);
                if (mesh == null) { mesh = new Mesh(); AssetDatabase.CreateAsset(mesh, mp); }
                mesh.Clear(); mesh.indexFormat = IndexFormat.UInt32;
                mesh.CombineMeshes(combine.ToArray(), true, true); mesh.RecalculateBounds();
                EditorUtility.SetDirty(mesh);
                var c = new GameObject("LOD" + li); c.transform.SetParent(root.transform, false);
                c.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = c.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off; mr.lightProbeUsage = LightProbeUsage.Off; mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                lods.Add(new LOD(hs[li], new Renderer[] { mr }));
            }
            var g = root.AddComponent<LODGroup>(); g.SetLODs(lods.ToArray()); g.fadeMode = LODFadeMode.CrossFade; g.animateCrossFading = true; g.RecalculateBounds();
            set.parts.Add(PrefabUtility.SaveAsPrefabAsset(root, Dir + "Generated/fern_clump_" + v + ".prefab"));
            Object.DestroyImmediate(root);
        }
        AssetDatabase.SaveAssets();
        return set;
    }
}
