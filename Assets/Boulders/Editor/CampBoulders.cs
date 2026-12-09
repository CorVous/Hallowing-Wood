using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Big mossy boulders through the forest (Cor 12-02: "large rocks that match the PNW"; Cor left the picks to Claude).
// Nine Sketchfab photo scans, CC-BY 4.0 (CREDITS), cut down by Campsite/rocks_draft/tools/prep_rocks.py: scanned
// ground patch trimmed, ground at y=0, LODs of 6000/1500/400 triangles, textures at most 2k.
// Prefabs() builds Generated/<name>.prefab (LODGroup + MeshCollider from a readable copy of LOD0). Place() scatters them, singly and in
// small groups, off the trails, roads, river, lake, camp and the big tree's roots, away from trunks and other kits,
// seated on the terrain, and clears the floor props, plant clumps and ground cover under each one.
// CampsiteBuild calls Place() before the big-tree clear and the ground AO bake, so the AO darkens round them and the
// buildings (placed later, at save) treat them as obstacles.
public static class CampBoulders
{
    public const string Dir = "Assets/Boulders/", Gen = Dir + "Generated/";

    public static readonly string[] CREDITS = {
        "\"Boulder\" by Terrie Simmons-Ehrhardt",
        "\"Mossy Beach Boulder Photoscan\" by EFX",
        "\"Large Forest Boulder\" by fifthepoch",
        "\"White mossy stone formation\" by Qzmaj",
        "\"Mossy Rock\" by Moshe Caine",
        "\"Forest Boulder\" by Gaby4545",
        "\"Mossy Forest Rock - Photogrammetry Scan (Retopo)\" by AirSickLowLander",
        "\"190821_cedar_forest_rock_01\" by clementvalla1",
        "\"Mossy Rock\" by Awen Couellan",
    };
    static readonly string[] Names = { "boulder_lichen", "boulder_moss_mound", "boulder_elwha", "boulder_moss_white", "boulder_slab", "boulder_round", "boulder_angular", "boulder_cedar", "boulder_low" };

    [System.Serializable] class MatInfo { public string albedo, normal; }

    // ---- prefabs ----------------------------------------------------------------------------------------------
    static Texture2D Tex(string path, bool normal)
    {
        if (!File.Exists(path)) return null;
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        if (imp != null)
        {
            bool dirty = false;
            if (normal && imp.textureType != TextureImporterType.NormalMap) { imp.textureType = TextureImporterType.NormalMap; dirty = true; }
            // Cor 12-02: watch VRAM and download size. Rocks are 2-6 m: 1k is plenty. DXT1 albedo, crunched for the
            // download; BC5 normals (crunch smears them)
            if (imp.maxTextureSize != 1024) { imp.maxTextureSize = 1024; dirty = true; }
            if (imp.textureCompression != TextureImporterCompression.Compressed) { imp.textureCompression = TextureImporterCompression.Compressed; dirty = true; }
            if (imp.crunchedCompression != !normal) { imp.crunchedCompression = !normal; imp.compressionQuality = 60; dirty = true; }
            if (dirty) imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Material Mat(string name, string folder, string albedo, string normal)
    {
        string path = Gen + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
        m.shader = Shader.Find("Standard");
        m.SetTexture("_MainTex", albedo != null ? Tex(folder + albedo, false) : null);
        var nt = normal != null ? Tex(folder + normal, true) : null;
        m.SetTexture("_BumpMap", nt); if (nt) m.EnableKeyword("_NORMALMAP"); else m.DisableKeyword("_NORMALMAP");
        m.SetFloat("_Glossiness", 0.12f); m.SetFloat("_Metallic", 0);
        // photo scans carry their own light: take some of the baked brightness out so they sit with the forest
        m.color = new Color(0.82f, 0.84f, 0.82f);
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    public static GameObject[] Prefabs()
    {
        Directory.CreateDirectory(Gen);
        var res = new List<GameObject>();
        foreach (var n in Names)
        {
            string folder = Dir + "Models/" + n + "/", fbx = folder + n + ".fbx";
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            if (model == null) { Debug.LogWarning("[Boulders] missing " + fbx); continue; }
            // material name -> textures, from the prep script's json
            var json = File.ReadAllText(folder + n + ".json");
            var mats = new Dictionary<string, Material>();
            var mm = System.Text.RegularExpressions.Regex.Match(json, "\"materials\":\\s*\\{(.*)\\}\\s*\\}", System.Text.RegularExpressions.RegexOptions.Singleline);
            foreach (System.Text.RegularExpressions.Match e in System.Text.RegularExpressions.Regex.Matches(mm.Groups[1].Value, "\"([^\"]+)\":\\s*\\{([^}]*)\\}"))
            {
                string Get(string k) { var x = System.Text.RegularExpressions.Regex.Match(e.Groups[2].Value, "\"" + k + "\":\\s*\"([^\"]+)\""); return x.Success ? x.Groups[1].Value : null; }
                mats[e.Groups[1].Value] = Mat(n + "_" + mats.Count, folder, Get("albedo"), Get("normal"));
            }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(model);
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            go.name = n;
            foreach (var auto in go.GetComponentsInChildren<LODGroup>()) Object.DestroyImmediate(auto);
            var lods = new List<Renderer>[3]; for (int i = 0; i < 3; i++) lods[i] = new List<Renderer>();
            Mesh colMesh = null; GameObject colAt = null;
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>())
            {
                int lod = r.name.EndsWith("LOD2") ? 2 : r.name.EndsWith("LOD1") ? 1 : 0;
                r.sharedMaterials = r.sharedMaterials.Select(m => m != null && mats.TryGetValue(m.name, out var mm2) ? mm2 : mats.Values.FirstOrDefault() ?? m).ToArray();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // sun shadows are off (overcast)
                lods[lod].Add(r);
                if (lod == 0 && colMesh == null) { colMesh = r.GetComponent<MeshFilter>().sharedMesh; colAt = r.gameObject; }
            }
            var lg = go.AddComponent<LODGroup>();
            lg.SetLODs(new[] { new LOD(0.25f, lods[0].ToArray()), new LOD(0.07f, lods[1].ToArray()), new LOD(0.012f, lods[2].ToArray()) });
            lg.RecalculateBounds();
            // Cor 12-02 #3 "these rocks don't have a proper collision": the collider was the LOD1 mesh (1500 tris), a few
            // cm off the surface you see up close, and the FBX mesh is non-readable. Now a readable copy of LOD0 (the
            // 6000-tri surface you touch), on the LOD0 node itself so it sits exactly where the rock is drawn.
            if (colMesh != null)
            {
                var c = colAt.AddComponent<MeshCollider>(); c.sharedMesh = CampsiteBuild.ColliderMesh(colMesh, Gen);   // walk on / bump into
            }
            else Debug.LogWarning("[Boulders] " + n + ": no LOD0 mesh, no collider");
            foreach (var t in go.GetComponentsInChildren<Transform>()) t.gameObject.isStatic = true;
            var p = PrefabUtility.SaveAsPrefabAsset(go, Gen + n + ".prefab");
            Object.DestroyImmediate(go);
            res.Add(p);
        }
        return res.ToArray();
    }

    // ---- scatter ----------------------------------------------------------------------------------------------
    // never breaks the forest build: a failure here only leaves the boulders out
    public static void Place(System.Func<float, float, float> groundY, int seed = 23)
    {
        try { PlaceAll(groundY, seed); }
        catch (System.Exception e) { Debug.LogError("[Boulders] placement failed, forest built without them: " + e); }
    }
    static void PlaceAll(System.Func<float, float, float> groundY, int seed)
    {
        var old = GameObject.Find("Boulders"); if (old) Object.DestroyImmediate(old);
        var prefabs = Prefabs(); if (prefabs.Length == 0) return;
        // half the widest side, from the prep script's measured size (prefab assets have no scene bounds)
        var radius = prefabs.ToDictionary(p => p, p =>
        {
            var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Dir + "Models/" + p.name + "/" + p.name + ".json"), @"""size"":\s*\[([0-9.]+),\s*([0-9.]+)");
            return m.Success ? Mathf.Max(float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), float.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)) / 2 : 2f;
        });
        var root = new GameObject("Boulders").transform;
        var rng = new System.Random(seed); float R() => (float)rng.NextDouble();
        var forest = GameObject.Find("Forest");
        var trunks = forest ? forest.transform.Cast<Transform>().Where(t => t.name != "BigTree" && t.position.x < 1000).Select(t => new Vector2(t.position.x, t.position.z)).ToList() : new List<Vector2>();
        var grid = new Dictionary<(int, int), List<Vector2>>();
        foreach (var t in trunks) { var k = ((int)Mathf.Floor(t.x / 8), (int)Mathf.Floor(t.y / 8)); if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<Vector2>(); l.Add(t); }
        bool NearTrunk(Vector2 p, float gap)
        {
            int gx = (int)Mathf.Floor(p.x / 8), gz = (int)Mathf.Floor(p.y / 8);
            for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++)
                if (grid.TryGetValue((gx + a, gz + b), out var l) && l.Any(t => (t - p).sqrMagnitude < gap * gap)) return true;
            return false;
        }
        // anything already standing that is not forest or ground cover: kits, camp props, signs, lamps, buildings
        var skip = new[] { "Forest", "ForestFloor", "CarpetPatches", "GroundCoverTall", "Boulders" }.Select(GameObject.Find).Where(x => x).Select(x => x.transform).ToList();
        var kit = Object.FindObjectsOfType<Renderer>().Where(r => r.enabled && !(r is ParticleSystemRenderer) && !skip.Any(s => r.transform.IsChildOf(s)) && r.bounds.size.x < 30 && r.bounds.size.z < 30 && r.bounds.center.x < 1000).Select(r => r.bounds).ToList();
        bool Ok(Vector2 p, float r)
        {
            if (Mathf.Abs(p.x) > 260 || Mathf.Abs(p.y) > 260) return false;
            if (CampsiteLayout.CampDist(p.x, p.y) < 32 + r) return false;
            if (CampsiteLayout.TrailDist(p.x, p.y) < r + 2.5f || CampsiteRoads.Edge(p.x, p.y) < r + 3f) return false;
            if (CampsiteLayout.River.Dist(p.x, p.y) < CampsiteLayout.RiverHalfWidth + r + 1f || CampsiteLayout.LakeE(p.x, p.y) < 1.08f) return false;
            if (CampsiteLayout.Bridges().Any(b => (b.pos - p).magnitude < 14 + r)) return false;
            if (CampsiteBigTree.Inside(p.x, p.y, r + 1.5f)) return false;
            if (NearTrunk(p, r * 0.7f + 1.3f)) return false;
            if (kit.Any(b => Mathf.Max(Mathf.Abs(b.center.x - p.x) - b.extents.x, Mathf.Abs(b.center.z - p.y) - b.extents.z) < r + 3f)) return false;
            if (root.Cast<Transform>().Any(t => (new Vector2(t.position.x, t.position.z) - p).magnitude < r + radius[PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject) ?? prefabs[0]] * t.localScale.x + 1.2f)) return false;
            return true;
        }
        int placed = 0, groups = 0;
        GameObject Put(GameObject pf, Vector2 p, float s)
        {
            float r = radius[pf] * s;
            if (!Ok(p, r)) return null;
            var g = (GameObject)PrefabUtility.InstantiatePrefab(pf, root);
            g.transform.position = new Vector3(p.x, groundY(p.x, p.y), p.y); g.transform.localScale = Vector3.one * s;
            CampsiteSeat.Seat(g.transform, groundY, Quaternion.Euler(0, R() * 360, 0), 10f, 0.06f * s);
            placed++;
            return g;
        }
        // groups near trails (seen from the walk) and singles deeper in; every prefab used about evenly
        for (int tries = 0; tries < 6000 && placed < 70; tries++)
        {
            var p = new Vector2((R() - 0.5f) * 520, (R() - 0.5f) * 520);
            float td = CampsiteLayout.TrailDist(p.x, p.y);
            if (td > 45 && R() < 0.6f) continue;   // most of them where people walk
            var pf = prefabs[placed % prefabs.Length];
            float s = 0.75f + R() * 0.6f;
            var g = Put(pf, p, s); if (g == null) continue;
            if (R() < 0.35f)   // a group: one or two smaller ones leaning on the first
            {
                int extra = 1 + (R() < 0.4f ? 1 : 0); groups++;
                for (int k = 0; k < extra; k++)
                {
                    var pf2 = prefabs[rng.Next(prefabs.Length)]; float s2 = s * (0.45f + R() * 0.3f);
                    float a = R() * Mathf.PI * 2, d = radius[pf] * s * 0.9f + radius[pf2] * s2 * 0.6f;
                    Put(pf2, p + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * d, s2);
                }
            }
        }
        foreach (var t in root.GetComponentsInChildren<Transform>()) t.gameObject.isStatic = true;
        int cleared = ClearUnder(root);
        Debug.Log($"[Boulders] placed {placed} ({groups} groups) of {prefabs.Length} scans; cleared {cleared} floor objects and plant cells under them");
    }

    // floor props, plant clumps, carpet patches and terrain details under the boulders
    static int ClearUnder(Transform root)
    {
        var rocks = root.Cast<Transform>().Select(t =>
        {
            var b = t.GetComponent<LODGroup>().GetLODs()[0].renderers.Select(r => r.bounds).Aggregate((a, b2) => { a.Encapsulate(b2); return a; });
            return (c: new Vector2(b.center.x, b.center.z), r: Mathf.Min(b.extents.x, b.extents.z) * 0.85f);
        }).ToList();
        bool Under(Vector3 q, float pad) => rocks.Any(k => (new Vector2(q.x, q.z) - k.c).magnitude < k.r + pad);
        int n = 0;
        foreach (var rn in new[] { "ForestFloor", "GroundCoverTall", "CarpetPatches" })
        {
            var g = GameObject.Find(rn); if (!g) continue;
            foreach (var t in g.transform.Cast<Transform>().ToArray())
                if (Under(t.position, rn == "CarpetPatches" ? -1.5f : 0.2f)) { Object.DestroyImmediate(t.gameObject); n++; }
        }
        var terrain = Object.FindObjectOfType<Terrain>();
        if (terrain)
        {
            var td = terrain.terrainData; int res = td.detailResolution; var tp = terrain.transform.position; var size = td.size;
            foreach (var k in rocks)
            {
                int x0 = Mathf.Clamp(Mathf.FloorToInt((k.c.x - k.r - tp.x) / size.x * res), 0, res - 1), x1 = Mathf.Clamp(Mathf.CeilToInt((k.c.x + k.r - tp.x) / size.x * res), 0, res - 1);
                int z0 = Mathf.Clamp(Mathf.FloorToInt((k.c.y - k.r - tp.z) / size.z * res), 0, res - 1), z1 = Mathf.Clamp(Mathf.CeilToInt((k.c.y + k.r - tp.z) / size.z * res), 0, res - 1);
                int w = x1 - x0 + 1, h = z1 - z0 + 1;
                for (int l = 0; l < td.detailPrototypes.Length; l++)
                {
                    var map = td.GetDetailLayer(x0, z0, w, h, l); bool ch = false;
                    for (int j = 0; j < h; j++) for (int i = 0; i < w; i++)
                    {
                        float x = tp.x + (x0 + i + 0.5f) / res * size.x, z = tp.z + (z0 + j + 0.5f) / res * size.z;
                        if (map[j, i] != 0 && (new Vector2(x, z) - k.c).magnitude < k.r) { map[j, i] = 0; ch = true; n++; }
                    }
                    if (ch) td.SetDetailLayer(x0, z0, l, map);
                }
            }
        }
        return n;
    }

    [MenuItem("Campsite/Boulders/Place (open scene, before the floor merge)")]
    public static void PlaceMenu()
    {
        var terrain = Object.FindObjectOfType<Terrain>();
        Place((x, z) => terrain.SampleHeight(new Vector3(x, 0, z)) + terrain.transform.position.y);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
    }
}
