using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Lush PNW forest floor, cheaply:
// - a ground-cover carpet as terrain details (moss tufts, celandine, periwinkle, grass tufts, low sprigs, bark debris):
//   GPU-instanced by the terrain, drawn only within DetailDistance of the camera, densest where it is damp and shaded;
// - taller plants as shared LOD clumps placed once (shrubs standing in for salal and huckleberry, nettles by water).
// All Poly Haven scans (CC0), decimated by tools/prep_props.py; alpha maps packed into *_diff_2k.png.
public static class CampsiteGroundCover
{
    const string Dir = "Assets/Campsite/";
    const string Props = Dir + "Props/";
    const float DetailDistance = 32f;
    const float Grow = 1.2f;   // every ground plant a bit bigger (Cor, 11-30)

    static GameObject DetailPrefab(GameObject lodPrefab)
    {
        // terrain details want one mesh + one material: take LOD0 of the prop prefab
        var r0 = lodPrefab.GetComponentsInChildren<MeshRenderer>(true).OrderBy(r => r.name.EndsWith("_LOD1") ? 0 : 1).First();   // the lighter LOD: there are many
        var go = new GameObject("detail_" + lodPrefab.name);
        // bake the FBX node's rotation/scale (Blender Z-up) into a copy of the mesh: details ignore child transforms
        var src = r0.GetComponent<MeshFilter>().sharedMesh;
        var m4 = lodPrefab.transform.worldToLocalMatrix * r0.transform.localToWorldMatrix;
        var mesh = Object.Instantiate(src); mesh.name = "detail_" + lodPrefab.name;
        mesh.vertices = src.vertices.Select(v => m4.MultiplyPoint3x4(v)).ToArray();
        mesh.normals = src.normals.Select(n => m4.MultiplyVector(n).normalized).ToArray();
        if (src.tangents.Length > 0) mesh.tangents = src.tangents.Select(t => { var d = m4.MultiplyVector(new Vector3(t.x, t.y, t.z)).normalized; return new Vector4(d.x, d.y, d.z, t.w); }).ToArray();
        mesh.RecalculateBounds();
        string mp = Dir + "Generated/detail_" + lodPrefab.name + ".asset";
        mesh = StoreMesh(mesh, mp);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterials = r0.sharedMaterials;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        foreach (var m in r0.sharedMaterials) if (m != null) { m.enableInstancing = true; EditorUtility.SetDirty(m); }
        var p = SavePrefab(go, Dir + "Generated/detail_" + lodPrefab.name + ".prefab");
        Object.DestroyImmediate(go);
        return p;
    }


    // Save a generated prefab and hand back a freshly imported copy: in an open editor the object SaveAsPrefabAsset
    // returns could keep a dead mesh reference ("Mesh is missing" on every terrain detail, and the VRChat build packed
    // it that way), while a reimport resolves it from disk
    static GameObject SavePrefab(GameObject go, string path)
    {
        PrefabUtility.SaveAsPrefabAsset(go, path);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        return AssetDatabase.LoadAssetAtPath<GameObject>(path);
    }

    // Write a generated mesh into its asset, keeping the asset (and its GUID) when it exists: deleting and recreating
    // it broke the references of prefabs already loaded in an open editor ("Mesh is missing" on the terrain details,
    // 12-01 in-editor build), while a fresh batch process happened to survive it.
    static Mesh StoreMesh(Mesh mesh, string path)
    {
        CampsiteBuild.Slim(mesh);
        var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (old == null) { AssetDatabase.CreateAsset(mesh, path); return mesh; }
        string name = mesh.name;
        EditorUtility.CopySerialized(mesh, old); old.name = name; CampsiteBuild.Slim(old);
        Object.DestroyImmediate(mesh);
        return old;
    }

    // detail prototypes from our own groundcover.fbx (tools/make_groundcover.py): moss mounds and oxalis patches
    static GameObject OwnDetail(string node, Material mat)
    {
        var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(Dir + "Wood/groundcover.fbx");
        var src = fbx.GetComponentsInChildren<MeshFilter>(true).First(f => f.name == node);
        var m4 = fbx.transform.worldToLocalMatrix * src.transform.localToWorldMatrix;
        var mesh = Object.Instantiate(src.sharedMesh); mesh.name = "detail_" + node;
        mesh.vertices = src.sharedMesh.vertices.Select(v => m4.MultiplyPoint3x4(v)).ToArray();
        mesh.normals = src.sharedMesh.normals.Select(n => m4.MultiplyVector(n).normalized).ToArray();
        mesh.RecalculateBounds(); mesh.RecalculateTangents();
        string mp = Dir + "Generated/detail_" + node + ".asset"; mesh = StoreMesh(mesh, mp);
        var go = new GameObject("detail_" + node);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat; mr.shadowCastingMode = ShadowCastingMode.Off;
        var p = SavePrefab(go, Dir + "Generated/detail_" + node + ".prefab"); Object.DestroyImmediate(go);
        return p;
    }

    static Material CoverMat(string name, string shader, string tex, System.Action<Material> setup)
    {
        string path = Dir + "Generated/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find(shader)); AssetDatabase.CreateAsset(m, path); }
        m.shader = Shader.Find(shader); m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(tex)); setup(m);
        m.enableInstancing = true; EditorUtility.SetDirty(m); return m;
    }

    class Layer { public string name; public List<int> protos = new List<int>(); public System.Func<float, float, float> density; }

    static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t); }

    public static void Build(Terrain terrain, Transform forest, System.Func<float, float, float> groundY)
    {
        var td = terrain.terrainData;
        var protos = new List<DetailPrototype>();
        var layers = new List<Layer>();
        void Add(string asset, bool foliage, float minS, float maxS, System.Func<float, float, float> density)
        {
            var set = CampsiteGround.BuildProps(asset, 0.05f, 0.02f, foliage, false);
            var layer = new Layer { name = asset, density = density };
            foreach (var part in set.parts)
            {
                layer.protos.Add(protos.Count);
                protos.Add(new DetailPrototype
                {
                    usePrototypeMesh = true, prototype = DetailPrefab(part), renderMode = DetailRenderMode.VertexLit, useInstancing = true,
                    minWidth = minS * Grow, maxWidth = maxS * Grow, minHeight = minS * Grow, maxHeight = maxS * Grow, noiseSpread = 0.3f,
                    healthyColor = Color.white, dryColor = Color.white, alignToGround = 0.6f, positionJitter = 1f,
                });
            }
            layers.Add(layer);
        }

        // where things grow: shade under crowns, moisture by water and in hollows, never on trails, camp, water
        float Open(float x, float z)
        {
            float dTrail = CampsiteLayout.TrailDist(x, z), dRiver = CampsiteLayout.River.Dist(x, z), e = CampsiteLayout.LakeE(x, z);
            float ok = Smooth(1.2f, 2.0f, dTrail) * Smooth(12f, 16f, CampsiteLayout.CampDist(x, z));   // Cor 12-02 #20: a little more bare trail
            ok *= Smooth(CampsiteLayout.RiverHalfWidth + 0.5f, CampsiteLayout.RiverHalfWidth + 2f, dRiver) * Smooth(1.04f, 1.1f, e);
            if (e < 1.5f && groundY(x, z) < CampsiteBuild.LakeLevel + 0.3f) ok = 0;   // nothing growing in the shallows
            return ok;
        }
        float Edge(float x, float z) { float dt = CampsiteLayout.TrailDist(x, z); return 1 - Smooth(2f, 9f, dt); }
        float S(float x, float z) => CampsiteGround.Ecology.Shade(x, z);
        float W(float x, float z) => CampsiteGround.Ecology.Moisture(x, z);
        float N(float x, float z, float f, float o) => Mathf.PerlinNoise(x * f + o, z * f + o * 1.7f);

        void AddOwn(string[] nodes, Material mat, float minS, float maxS, System.Func<float, float, float> density)
        {
            var layer = new Layer { name = nodes[0], density = density };
            foreach (var nd in nodes)
            {
                layer.protos.Add(protos.Count);
                protos.Add(new DetailPrototype { usePrototypeMesh = true, prototype = OwnDetail(nd, mat), renderMode = DetailRenderMode.VertexLit, useInstancing = true,
                    minWidth = minS * Grow, maxWidth = maxS * Grow, minHeight = minS * 0.8f * Grow, maxHeight = maxS * 1.2f * Grow, noiseSpread = 0.3f, healthyColor = Color.white, dryColor = Color.white, alignToGround = 1f, positionJitter = 1f });
            }
            layers.Add(layer);
        }
        foreach (var nm in new[] { "moss003", "moss004", "moss001" })
        {
            var ti = AssetImporter.GetAtPath(Dir + "Ground/" + nm + "_nor_gl_2k.jpg") as TextureImporter;
            if (ti != null && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); }
        }
        var mossMat = CoverMat("cover_moss_mound", "Standard", Dir + "Ground/moss003_wet_2k.png", m => { m.SetFloat("_Glossiness", 0.2f); m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Ground/moss003_nor_gl_2k.jpg")); m.EnableKeyword("_NORMALMAP"); });
        // Cor 12-02 #1 "clovers don't have a realistic texture": the leaflet is cut from Poly Haven's sorrel scan now
        // (tools/oxalis_texture.py: colour + normal, darker and less saturated, shaped to fit the kite quads); mips keep
        // the cut's coverage so far patches don't thin out, and the normal map's importer is set here
        var oxLeaf = AssetImporter.GetAtPath(Dir + "Wood/oxalis_leaf.png") as TextureImporter;
        if (oxLeaf != null && (!oxLeaf.mipMapsPreserveCoverage || oxLeaf.alphaTestReferenceValue != 0.5f || oxLeaf.maxTextureSize != 256))
        { oxLeaf.mipMapsPreserveCoverage = true; oxLeaf.alphaTestReferenceValue = 0.5f; oxLeaf.maxTextureSize = 256; oxLeaf.SaveAndReimport(); }
        var oxNor = AssetImporter.GetAtPath(Dir + "Wood/oxalis_leaf_nor.png") as TextureImporter;
        if (oxNor != null && (oxNor.textureType != TextureImporterType.NormalMap || oxNor.maxTextureSize != 256)) { oxNor.textureType = TextureImporterType.NormalMap; oxNor.maxTextureSize = 256; oxNor.SaveAndReimport(); }
        var oxMat = CoverMat("cover_oxalis", "Campsite/Foliage", Dir + "Wood/oxalis_leaf.png", m => { m.SetFloat("_Cutoff", 0.5f); m.SetFloat("_Value", 1f); m.SetFloat("_Saturation", 1f); m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Wood/oxalis_leaf_nor.png")); });
        // thick moss cushions around tree bases and in the damp shade; oxalis mats where it's damp under the canopy
        AddOwn(new[] { "moss_mound_a", "moss_mound_b", "moss_mound_c" }, mossMat, 0.8f, 1.6f, (x, z) => (0.15f + 0.9f * W(x, z) + 0.7f * S(x, z)) * Smooth(0.35f, 0.6f, N(x, z, 0.06f, 61)));
        AddOwn(new[] { "oxalis_patch_a", "oxalis_patch_b", "oxalis_patch_c" }, oxMat, 0.9f, 1.4f, (x, z) => (0.4f + 2.6f * S(x, z) * (0.4f + W(x, z))) * Smooth(0.3f, 0.6f, N(x, z, 0.035f, 71)));

        // instances per detail cell (cells are about 0.6 m across)
        Add("moss_01", true, 12f, 22f, (x, z) => (0.5f + 1.5f * W(x, z) + 1f * S(x, z)) * Smooth(0.3f, 0.6f, N(x, z, 0.08f, 3)));
        Add("celandine_01", true, 1.0f, 1.6f, (x, z) => (0.3f + 1.5f * W(x, z) + 0.5f * S(x, z)) * Smooth(0.35f, 0.65f, N(x, z, 0.05f, 11)));
        Add("periwinkle_plant", false, 0.9f, 1.4f, (x, z) => 1.8f * S(x, z) * Smooth(0.4f, 0.65f, N(x, z, 0.04f, 23)));
        Add("grass_medium_02", true, 0.9f, 1.5f, (x, z) => (0.1f + 1.6f * (1 - S(x, z))) * Smooth(0.45f, 0.7f, N(x, z, 0.06f, 31)));
        Add("shrub_03", true, 1.0f, 1.8f, (x, z) => 0.3f * S(x, z) * Smooth(0.4f, 0.7f, N(x, z, 0.07f, 41)));
        Add("bark_debris_01", false, 0.8f, 1.3f, (x, z) => 0.35f * S(x, z));

        // Cor 12-02 #2 "there's still a few branches on the ground": the bark_debris_01 pieces are 0.4-0.6 m strips
        // (2:1 to 4.4:1, up to ~0.95 m long at the detail scale) that read as sticks you could burn. Their layer is still
        // scattered below (so every random draw after it, the other layers, the carpet patches and the tall clumps stay
        // where they were) but never goes on the terrain.
        var keep = Enumerable.Range(0, protos.Count).Where(p => !protos[p].prototype.name.Contains("bark_debris")).ToArray();
        td.detailPrototypes = keep.Select(p => protos[p]).ToArray();
        td.SetDetailScatterMode(DetailScatterMode.InstanceCountMode);
        int res = 1024; td.SetDetailResolution(res, 32);
        float size = td.size.x, x0 = terrain.transform.position.x, z0 = terrain.transform.position.z;
        var rnd = new System.Random(77);
        var maps = protos.Select(_ => new int[res, res]).ToArray();
        long total = 0;
        for (int j = 0; j < res; j++)
            for (int i = 0; i < res; i++)
            {
                float x = x0 + size * (i + 0.5f) / res, z = z0 + size * (j + 0.5f) / res;
                float open = Open(x, z);
                if (open <= 0.01f) continue;
                foreach (var l in layers)
                {
                    float ee = Edge(x, z); float d = l.density(x, z) * open * (1 + 1.5f * ee) * (0.65f + 0.35f * ee);   // trails are lined with green
                    int n = (int)d + ((float)rnd.NextDouble() < d - (int)d ? 1 : 0);
                    for (int k = 0; k < n; k++) { maps[l.protos[rnd.Next(l.protos.Count)]][j, i]++; total++; }
                }
            }
        long barkDropped = 0; foreach (int p in Enumerable.Range(0, protos.Count).Except(keep)) foreach (int c in maps[p]) barkDropped += c;
        total -= barkDropped;
        for (int k = 0; k < keep.Length; k++) td.SetDetailLayer(0, 0, k, maps[keep[k]]);
        Debug.Log($"[Campsite] ground cover: bark debris (stick-like) removed, {barkDropped} instances in {protos.Count - keep.Length} detail meshes");
        terrain.detailObjectDistance = DetailDistance; terrain.detailObjectDensity = 1f;
        EditorUtility.SetDirty(td);
        Debug.Log($"[Campsite] ground cover: {keep.Length} detail meshes, {total} instances");

        // ---- carpet patches: VRChat thins terrain details on its own, so near the trails and camp the low cover is
        // also baked into shared 4 m patch meshes (8 variants, GPU instanced, LOD0 full / LOD1 thinned / culled),
        // which render the same at every quality level.
        var patchRoot = new GameObject("CarpetPatches").transform;
        GameObject[] PrefabsOf(string layer) => layers.First(l => l.name == layer).protos.Select(i => protos[i].prototype).ToArray();
        var families = new[] {
            new { name = "shade", items = new (string layer, int count, float minS, float maxS)[] { ("oxalis_patch_a", 136, 0.9f, 1.4f), ("moss_mound_a", 16, 0.8f, 1.6f), ("celandine_01", 24, 1.0f, 1.6f), ("periwinkle_plant", 16, 0.9f, 1.4f) } },
            new { name = "open",  items = new (string layer, int count, float minS, float maxS)[] { ("grass_medium_02", 72, 0.9f, 1.5f), ("celandine_01", 40, 1.0f, 1.6f), ("oxalis_patch_a", 40, 0.9f, 1.3f), ("moss_mound_a", 8, 0.8f, 1.4f) } } };
        var patchSets = new Dictionary<string, List<GameObject>>();
        var prng = new System.Random(91);
        float PR() => (float)prng.NextDouble();
        const float P = 8f;   // 8 m patches: a quarter of the objects
        foreach (var fam in families)
        {
            var list = new List<GameObject>();
            for (int v = 0; v < 4; v++)
            {
                var picks = new List<(GameObject pf, Matrix4x4 m)>();
                foreach (var it in fam.items)
                {
                    var pfs = PrefabsOf(it.layer);
                    for (int k = 0; k < it.count; k++)
                    {
                        var pos = new Vector3((PR() - 0.5f) * P, -0.02f, (PR() - 0.5f) * P);
                        float sc = Mathf.Lerp(it.minS, it.maxS, PR()) * Grow;
                        picks.Add((pfs[prng.Next(pfs.Length)], Matrix4x4.TRS(pos, Quaternion.Euler(0, PR() * 360, 0), Vector3.one * sc)));
                    }
                }
                var go = new GameObject("carpet_" + fam.name + "_" + v);
                var lods = new List<LOD>();
                for (int li = 0; li < 3; li++)
                {
                    // group by material: one submesh each
                    var byMat = new Dictionary<Material, List<CombineInstance>>();
                    for (int k = 0; k < picks.Count; k++)
                    {
                        // LOD1 half the leaves, LOD2 a quarter (12-01 CPU/VR pass: a full shade patch is ~66k tris and
                        // ~150 of them sat in LOD0 at once, ~10M tris a frame)
                        if (li > 0 && (k % (li == 1 ? 2 : 4)) != 0 && !picks[k].pf.name.Contains("moss_mound")) continue;
                        var mr = picks[k].pf.GetComponent<MeshRenderer>();
                        var pm = AssetDatabase.LoadAssetAtPath<Mesh>(Dir + "Generated/" + picks[k].pf.name + ".asset") ?? picks[k].pf.GetComponent<MeshFilter>().sharedMesh;
                        if (pm == null || mr == null || mr.sharedMaterial == null) { Debug.LogWarning("[Campsite] carpet: no mesh for " + picks[k].pf.name); continue; }
                        if (!byMat.TryGetValue(mr.sharedMaterial, out var l)) byMat[mr.sharedMaterial] = l = new List<CombineInstance>();
                        l.Add(new CombineInstance { mesh = pm, transform = picks[k].m });
                    }
                    var subs = new List<CombineInstance>(); var mats = new List<Material>();
                    foreach (var kv in byMat)
                    {
                        var sub = new Mesh { indexFormat = IndexFormat.UInt32 }; sub.CombineMeshes(kv.Value.ToArray(), true, true);
                        subs.Add(new CombineInstance { mesh = sub, transform = Matrix4x4.identity }); mats.Add(kv.Key);
                    }
                    string mp = Dir + "Generated/carpet_" + fam.name + "_" + v + "_LOD" + li + ".asset";
                    var mesh = new Mesh { name = "carpet_" + fam.name + "_" + v + "_LOD" + li, indexFormat = IndexFormat.UInt32 };
                    mesh.CombineMeshes(subs.ToArray(), false, false); mesh.RecalculateBounds();
                    mesh = StoreMesh(mesh, mp);
                    var c = new GameObject("LOD" + li); c.transform.SetParent(go.transform, false);
                    c.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var r = c.AddComponent<MeshRenderer>(); r.sharedMaterials = mats.ToArray();
                    r.shadowCastingMode = ShadowCastingMode.Off; r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    lods.Add(new LOD(li == 0 ? 0.36f : li == 1 ? 0.15f : 0.07f, new Renderer[] { r }));
                }
                var lg = go.AddComponent<LODGroup>(); lg.SetLODs(lods.ToArray()); lg.fadeMode = LODFadeMode.CrossFade; lg.animateCrossFading = true; lg.RecalculateBounds();   // 12-02 #26: fade, not pop
                list.Add(SavePrefab(go, Dir + "Generated/carpet_" + fam.name + "_" + v + ".prefab"));
                Object.DestroyImmediate(go);
            }
            patchSets[fam.name] = list;
        }
        int patches = 0;
        for (float pz = z0 + P / 2; pz < z0 + size; pz += P)
            for (float px = x0 + P / 2; px < x0 + size; px += P)
            {
                float x = px + (PR() - 0.5f) * 2f, z = pz + (PR() - 0.5f) * 2f;
                bool near = CampsiteLayout.TrailDist(x, z) < 45 || CampsiteLayout.CampDist(x, z) < 70;
                if (!near || Open(x, z) < 0.6f) continue;
                if (CampsiteRoads.Edge(x, z) < 4.5f) continue;   // 8 m patches would spill onto road meshes
                float sh = S(x, z), w = W(x, z);
                float want = Mathf.Max((0.55f + 0.6f * Mathf.Max(sh, w)) * Smooth(0.15f, 0.4f, N(x, z, 0.04f, 81)), 0.9f * Edge(x, z));
                if (PR() > want) continue;
                var set = patchSets[sh > 0.45f || w > 0.5f ? "shade" : "open"];
                var g = (GameObject)PrefabUtility.InstantiatePrefab(set[prng.Next(set.Count)], patchRoot);
                float gy = groundY(x, z);
                var nrm = new Vector3(groundY(x - 1, z) - groundY(x + 1, z), 2f, groundY(x, z - 1) - groundY(x, z + 1)).normalized;
                g.transform.SetPositionAndRotation(new Vector3(x, gy, z), Quaternion.FromToRotation(Vector3.up, nrm) * Quaternion.Euler(0, PR() * 360, 0));
                CampsiteSeat.Seat(g.transform, groundY, Quaternion.Euler(0, g.transform.eulerAngles.y, 0), 35, 0.02f);   // follows the curve under the 8 m patch
                // Cor 12-02 #20: the 8 m patch was only tested at its centre, so its plants spilled right across the trail.
                // Keep its whole square ~1.1 m off the trail's centre line: slide it away from the trail (up to 3 m), else drop it.
                if (!KeepOffTrail(g.transform, P / 2, 1.1f, 3f)) { Object.DestroyImmediate(g); continue; }
                g.transform.position = new Vector3(g.transform.position.x, groundY(g.transform.position.x, g.transform.position.z), g.transform.position.z);
                CampsiteSeat.Seat(g.transform, groundY, Quaternion.Euler(0, g.transform.eulerAngles.y, 0), 35, 0.02f);
                patches++;
            }
        Debug.Log($"[Campsite] carpet patches: {patches}");

        // taller plants: shared LOD clumps, placed once
        var root = new GameObject("GroundCoverTall").transform;
        var shrubs = CampsiteGround.BuildProps("shrub_02", 0.06f, 0.025f, true, true);
        var nettles = CampsiteGround.BuildProps("nettle_plant", 0.03f, 0.012f, true, false);
        var leafy = CampsiteGround.BuildProps("shrub_04", 0.05f, 0.02f, true, false);        // low leafy shrubs (huckleberry-like)
        var saplings = CampsiteGround.BuildProps("fir_sapling", 0.05f, 0.02f, true, true);   // young firs in the gaps
        // group each kind into shared 3-plant clumps (4 variants per kind): a third of the objects, still instanced
        GameObject[] Clumps(CampsiteGround.PropSet set, string name, float smin, float smax, bool shadows)
        {
            var outp = new GameObject[4]; var crng = new System.Random(name.GetHashCode());
            float CR() => (float)crng.NextDouble();
            for (int v = 0; v < 4; v++)
            {
                var picks = new List<(GameObject pf, Matrix4x4 m)>();
                for (int k = 0; k < 3; k++)
                {
                    float a = CR() * 6.283f, d = k == 0 ? 0 : 0.9f + CR() * 1.1f;
                    picks.Add((set.parts[crng.Next(set.parts.Count)], Matrix4x4.TRS(new Vector3(Mathf.Cos(a) * d, 0, Mathf.Sin(a) * d), Quaternion.Euler(0, CR() * 360, 0), Vector3.one * Mathf.Lerp(smin, smax, CR()) * Grow)));
                }
                var go = new GameObject(name + "_clump_" + v); var lods = new List<LOD>();
                for (int li = 0; li < 2; li++)
                {
                    var byMat = new Dictionary<Material, List<CombineInstance>>();
                    foreach (var (pf, m) in picks)
                    {
                        var ls = pf.GetComponent<LODGroup>().GetLODs(); if (ls.Length <= li) continue;
                        foreach (var rr in ls[li].renderers)
                        {
                            var mf = rr.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
                            for (int sm = 0; sm < mf.sharedMesh.subMeshCount; sm++)
                            {
                                var mat = rr.sharedMaterials[Mathf.Min(sm, rr.sharedMaterials.Length - 1)];
                                if (!byMat.TryGetValue(mat, out var l)) byMat[mat] = l = new List<CombineInstance>();
                                l.Add(new CombineInstance { mesh = mf.sharedMesh, subMeshIndex = sm, transform = m * pf.transform.worldToLocalMatrix * rr.transform.localToWorldMatrix });
                            }
                        }
                    }
                    var subs = new List<CombineInstance>(); var mats = new List<Material>();
                    foreach (var kv in byMat) { var sub = new Mesh { indexFormat = IndexFormat.UInt32 }; sub.CombineMeshes(kv.Value.ToArray(), true, true); subs.Add(new CombineInstance { mesh = sub }); mats.Add(kv.Key); }
                    var mesh = new Mesh { name = go.name + "_LOD" + li, indexFormat = IndexFormat.UInt32 }; mesh.CombineMeshes(subs.ToArray(), false, false); mesh.RecalculateBounds();
                    string mp = Dir + "Generated/" + go.name + "_LOD" + li + ".asset"; mesh = StoreMesh(mesh, mp);
                    var c = new GameObject("LOD" + li); c.transform.SetParent(go.transform, false);
                    c.AddComponent<MeshFilter>().sharedMesh = mesh; var r = c.AddComponent<MeshRenderer>(); r.sharedMaterials = mats.ToArray();
                    r.shadowCastingMode = ShadowCastingMode.Off; r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    lods.Add(new LOD(li == 0 ? 0.08f : 0.02f, new Renderer[] { r }));
                }
                var lg = go.AddComponent<LODGroup>(); lg.SetLODs(lods.ToArray()); lg.fadeMode = LODFadeMode.CrossFade; lg.animateCrossFading = true; lg.RecalculateBounds();   // 12-02 #26: fade, not pop
                outp[v] = SavePrefab(go, Dir + "Generated/" + go.name + ".prefab"); Object.DestroyImmediate(go);
            }
            return outp;
        }
        var kinds = new[] { Clumps(nettles, "nettle", 2.6f, 4.2f, false), Clumps(shrubs, "salal", 0.6f, 1.1f, false), Clumps(leafy, "leafy", 2.2f, 3.8f, false), Clumps(saplings, "sapling", 0.8f, 1.7f, false) };
        int placed = 0, nSap = 0;
        for (int t = 0; t < 300000 && placed < 1900; t++)
        {
            float x = x0 + (float)rnd.NextDouble() * size, z = z0 + (float)rnd.NextDouble() * size;
            float open = Open(x, z); if (open < 0.5f) continue;
            if (CampsiteTrailRut.CentreDist(x, z) < 3.4f) continue;   // 3-plant clumps reach ~2 m (Cor 12-02 #20: clear the trail a bit more)
            float pick = (float)rnd.NextDouble();
            int kind = pick < 0.3f ? 0 : pick < 0.6f ? 1 : pick < 0.9f ? 2 : 3;   // 0 nettle, 1 salal-ish, 2 leafy, 3 sapling
            float sh = S(x, z), w = W(x, z);
            float want = kind == 0 ? w * 0.9f
                       : kind == 3 ? (1 - sh) * 0.9f                                   // saplings where light gets through
                       : (0.25f + 0.75f * sh) * Smooth(0.45f, 0.65f, N(x, z, 0.03f, 51 + kind));
            float ed = Edge(x, z);
            want *= (1 + 1.5f * ed) * (0.6f + 0.4f * ed);   // sparser away from the trails
            if ((float)rnd.NextDouble() > want * 0.8f) continue;
            var set = kinds[kind];
            var g = (GameObject)PrefabUtility.InstantiatePrefab(set[rnd.Next(set.Length)], root);
            g.transform.SetPositionAndRotation(new Vector3(x, groundY(x, z) - 0.04f, z), Quaternion.Euler(0, (float)rnd.NextDouble() * 360, 0));
            g.transform.localScale = Vector3.one * (1.2f - 0.2f * ed);   // ...and bigger there
            CampsiteSeat.SeatBestYaw(g.transform, groundY, g.transform.rotation, kind == 3 ? 6 : 20, 0.04f);   // the 3 plants each touch the ground on slopes
            placed++; if (kind == 3) nSap++;
        }
        Debug.Log($"[Campsite] ground cover tall: {placed} clumps ({nSap} saplings)");
    }

    // slide a square patch (half-size h, its transform's local XZ) away from the nearest trail centre line until every
    // point of it is at least `clear` off; false when that takes more than `maxMove` metres (12-02)
    static bool KeepOffTrail(Transform t, float h, float clear, float maxMove)
    {
        float Worst()
        {
            float w = 1e9f;
            for (float u = -h; u <= h + 1e-3f; u += h / 4) for (float v = -h; v <= h + 1e-3f; v += h / 4)
            { var q = t.TransformPoint(new Vector3(u, 0, v)); w = Mathf.Min(w, CampsiteTrailRut.CentreDist(q.x, q.z)); }
            return w;
        }
        { var c0 = t.position; if (CampsiteTrailRut.CentreDist(c0.x, c0.z) > h * 1.42f + clear + 0.2f) return true; }   // far enough whatever its turn
        float moved = 0;
        for (int it = 0; it < 4; it++)
        {
            float w = Worst(); if (w >= clear) return true;
            var c = t.position; float d0 = CampsiteTrailRut.CentreDist(c.x, c.z);
            // away from the trail: the centre distance's gradient
            var g = new Vector2(CampsiteTrailRut.CentreDist(c.x + 0.5f, c.z) - CampsiteTrailRut.CentreDist(c.x - 0.5f, c.z), CampsiteTrailRut.CentreDist(c.x, c.z + 0.5f) - CampsiteTrailRut.CentreDist(c.x, c.z - 0.5f));
            if (g.sqrMagnitude < 1e-6f || d0 > 30) return false;
            float step = clear - w + 0.2f; moved += step; if (moved > maxMove) return false;
            g.Normalize(); t.position = new Vector3(c.x + g.x * step, c.y, c.z + g.y * step);
        }
        return Worst() >= clear;
    }
}
