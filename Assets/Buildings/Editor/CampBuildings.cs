using System.Collections.Generic;
using System.IO;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Small buildings round the campground (Cor's picks 2026-12-02, all Sketchfab CC-BY 4.0, credited in CREDITS below):
// a ranger cabin by registration, a maintenance shed behind the camp host's pad, a woodshed by the walk-in camp, an outhouse at
// its trailhead parking, an overgrown hut off the loop trail, and the trail information kiosk near the shuttle stop (the
// credits board). Cor 12-02: more huts of different kinds scattered round the loop trail, alternately inside and outside it
// (TrailHuts), later cut to three. Models are prepped outside Unity by Campsite/buildings_draft/tools (prep_buildings.py: units,
// ground patch removed, the outhouse's non-free texture swapped for ambientCG CC0; stage_textures.py: Standard maps).
// Runs from a sceneSaving hook on TestForestVRC like the lights kit; flag -noBuildings leaves it out.
// Each spot is searched near an anchor: off roads and trails, out of the lake, clear of other props, flattest ground.
// Trees and ground cover inside a footprint are removed.
// 12-02 walkthrough (#22, #23): trees go by their real branches as well as by trunk (a low fir 3 m off still poked through
// the caretaker shack), the floor props inside the merged floor cells and the terrain's own plants go too; the shack's
// stray door lying on its roof is dropped; the pier cabin moved with the dock (CampsiteLayout.GreenDockShore) well away
// from the trail, 1.3x so its doorway is ~2 m, and is enterable: a synced swinging door (CabinDoor, Interact), the
// ground under its floor lowered, a step at the door.
// 12-02 VR note #10: the outhouse door opens and shuts too (CabinDoor again, Interact on its handle only), ground inside levelled.
public static class CampBuildings
{
    public const string Dir = "Assets/Buildings/", Gen = Dir + "Generated/";
    const int Foliage = 23;

    public static readonly string[] CREDITS = {
        "\"Superstar Outhouse\" by Invisiprim, CC-BY 4.0 (recoloured)",
        "\"Worn Shed PBR Game-Ready\" by donnichols, CC-BY 4.0",
        "\"Old Wooden Shed\" by donnichols, CC-BY 4.0",
        "\"Scandinavian Log Cabin\" by rivetech, CC-BY 4.0",
        "\"Abandoned Hut\" by Rafael Rodrigues, CC-BY 4.0",
        "\"State Forest Information Kiosk\" by Edward Gonzalez-Tennant, CC-BY 4.0",
        "\"Old forest hut\" by PT34, CC-BY 4.0",
        "\"Caretaker shack\" by Yury Misiyuk, CC-BY 4.0",
        "\"Log Cabin\" by Ciolan-T. Sebastian, CC-BY 4.0",
    };

    // model folder, footprint half-extents are measured; frontYaw turns the model so its front faces local +Z
    class Def { public string name, model; public float frontYaw; public int maxTex = 1024; public float scale = 1f; public string[] drop; }
    static readonly Def[] Defs = {
        new Def { name = "Outhouse", model = "02_superstar_outhouse", frontYaw = -90, maxTex = 512 },
        new Def { name = "RangerCabin", model = "18_scandi_log_cabin", frontYaw = 0 },        // before the shed: the shed lines up beside it
        new Def { name = "MaintenanceShed", model = "06_worn_shed", frontYaw = 0 },
        new Def { name = "Woodshed", model = "07_old_wooden_shed", frontYaw = 0 },
        new Def { name = "OldHut", model = "22_abandoned_hut", frontYaw = 0 },
        new Def { name = "InfoKiosk", model = "30_info_kiosk", frontYaw = 180, maxTex = 1024 },
    };
    // round the loop trail (Cor 12-02: huts and cabins, then "way too many, cut it to like 3"), one of each
    static readonly Def[] HutKinds = {
        new Def { name = "TrailCaretaker", model = "36_caretaker_shack", maxTex = 1024, drop = new[] { "Object_8", "Icosphere" } },   // a door lying flat 0.3 m over the ridge ("what is that plank up there"), a 2 cm stray sphere
        new Def { name = "TrailMossHut", model = "21_old_forest_hut", maxTex = 1024 },
    };
    public const int TrailHutCount = 2;
    // and one by the green-light dock on the lake (Cor: "put one of them by the pier")
    static readonly Def PierCabin = new Def { name = "PierCabin", model = "19_log_cabin", maxTex = 1024, scale = 1.3f };   // its doorway was 1.57 m
    // 19_log_cabin parts (node names): the door leaf with its hinges, and the two door posts (hinge side, latch side)
    static readonly string[] CabinDoorParts = { "Box129_", "Cylinder079", "Cylinder081" };
    const string CabinHingePost = "Object095", CabinLatchPost = "Object099";
    const float CabinFloor = 0.19f;   // floor top over the model's base (model metres, before Def.scale; ray cast 12-02)

    // ---- assets --------------------------------------------------------------------------------------------
    [System.Serializable] class MatJson { public string albedo, normal, ms; public bool transparent, alpha_tex; public float metal, smooth; public float[] color; }

    static Dictionary<string, MatJson> ReadMats(string model)
    {
        // materials.json is a flat {name: {...}} under "materials": parse by hand (JsonUtility has no dictionaries)
        var res = new Dictionary<string, MatJson>();
        var txt = File.ReadAllText(Dir + "Models/" + model + "/materials.json");
        int i = txt.IndexOf("\"materials\""); if (i < 0) return res;
        i = txt.IndexOf('{', i) + 1;
        while (true)
        {
            int q0 = txt.IndexOf('"', i); if (q0 < 0) break;
            int close = txt.IndexOf('}', i); if (close >= 0 && close < q0) break;
            int q1 = txt.IndexOf('"', q0 + 1); string key = txt.Substring(q0 + 1, q1 - q0 - 1);
            int b0 = txt.IndexOf('{', q1), depth = 0, b1 = b0;
            for (; b1 < txt.Length; b1++) { if (txt[b1] == '{') depth++; else if (txt[b1] == '}' && --depth == 0) break; }
            res[key] = JsonUtility.FromJson<MatJson>(txt.Substring(b0, b1 - b0 + 1));
            i = b1 + 1;
        }
        return res;
    }

    // Cor 12-02: keep an eye on VRAM and download size. Caps per building (Def.maxTex, 1024 by default), DXT/BC with
    // crunch (smaller download, same VRAM); set on the default platform with no per-platform overrides.
    static void TexSettings(string path, bool normal, bool linear, int max)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter; if (ti == null) { Debug.LogWarning("[Buildings] no importer for " + path); return; }
        bool change = false;
        if (normal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; change = true; }
        if (linear && ti.sRGBTexture) { ti.sRGBTexture = false; change = true; }
        if (!ti.streamingMipmaps) { ti.streamingMipmaps = true; change = true; }
        var ps = ti.GetDefaultPlatformTextureSettings();
        if (ps.maxTextureSize != max || !ps.crunchedCompression || ps.compressionQuality != 50 || ps.textureCompression != TextureImporterCompression.Compressed)
        {
            ps.maxTextureSize = max; ps.crunchedCompression = true; ps.compressionQuality = 50; ps.textureCompression = TextureImporterCompression.Compressed;
            ti.SetPlatformTextureSettings(ps); ti.maxTextureSize = max; change = true;
        }
        foreach (var plat in new[] { "Standalone", "Android", "iPhone" })
        {
            var o = ti.GetPlatformTextureSettings(plat);
            if (o.overridden) { o.overridden = false; ti.SetPlatformTextureSettings(o); change = true; }
        }
        if (change) ti.SaveAndReimport();
    }

    static Material Mat(Def d, string matName, MatJson j)
    {
        if (!AssetDatabase.IsValidFolder(Gen.TrimEnd('/'))) AssetDatabase.CreateFolder("Assets/Buildings", "Generated");
        string path = Gen + "bld_" + d.model + "_" + string.Concat(matName.Select(c => char.IsLetterOrDigit(c) ? c : '_')) + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
        m.shader = Shader.Find("Standard"); m.enableInstancing = true;
        string md = Dir + "Models/" + d.model + "/";
        var c = j.color != null && j.color.Length >= 3 ? new Color(j.color[0], j.color[1], j.color[2], j.color.Length > 3 ? j.color[3] : 1) : Color.white;
        if (!string.IsNullOrEmpty(j.albedo)) { TexSettings(md + j.albedo, false, false, d.model == "30_info_kiosk" ? 2048 : d.maxTex);   // the credits must stay readable
            m.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(md + j.albedo); m.color = new Color(1, 1, 1, c.a); }
        else { m.mainTexture = null; m.color = c; }
        if (!string.IsNullOrEmpty(j.normal)) { TexSettings(md + j.normal, true, true, d.maxTex); m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(md + j.normal)); m.EnableKeyword("_NORMALMAP"); }
        else { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
        if (!string.IsNullOrEmpty(j.ms))
        {
            TexSettings(md + j.ms, false, true, d.maxTex);
            m.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(md + j.ms)); m.EnableKeyword("_METALLICGLOSSMAP"); m.SetFloat("_GlossMapScale", 1f);
        }
        else { m.SetTexture("_MetallicGlossMap", null); m.DisableKeyword("_METALLICGLOSSMAP"); m.SetFloat("_Metallic", j.metal); m.SetFloat("_Glossiness", j.smooth); }
        m.SetTexture("_OcclusionMap", null);
        if (j.transparent)
        {
            if (string.IsNullOrEmpty(j.albedo) && c.a > 0.95f) m.color = new Color(c.r, c.g, c.b, 0.25f);
            m.SetFloat("_Mode", 3); m.SetInt("_SrcBlend", (int)BlendMode.One); m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha); m.SetInt("_ZWrite", 0);
            m.DisableKeyword("_ALPHATEST_ON"); m.DisableKeyword("_ALPHABLEND_ON"); m.EnableKeyword("_ALPHAPREMULTIPLY_ON");
            m.SetOverrideTag("RenderType", "Transparent"); m.renderQueue = (int)RenderQueue.Transparent; m.SetFloat("_Glossiness", 0.95f);
        }
        else
        {
            m.SetFloat("_Mode", 0); m.SetInt("_SrcBlend", (int)BlendMode.One); m.SetInt("_DstBlend", (int)BlendMode.Zero); m.SetInt("_ZWrite", 1);
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON"); m.DisableKeyword("_ALPHATEST_ON"); m.SetOverrideTag("RenderType", ""); m.renderQueue = -1;
        }
        EditorUtility.SetDirty(m);
        return m;
    }

    // instantiate a building with its materials, colliders and static flags, front along local +Z, base at y 0
    static GameObject Make(Def d, Transform parent)
    {
        string fbx = Dir + "Models/" + d.model + "/" + d.model + ".fbx";
        var mi = AssetImporter.GetAtPath(fbx) as ModelImporter;
        if (mi != null && mi.importAnimation)
        { mi.importAnimation = false; mi.animationType = ModelImporterAnimationType.None; mi.SaveAndReimport(); }
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
        if (model == null) { Debug.LogWarning("[Buildings] missing " + fbx); return null; }
        var mats = ReadMats(d.model);
        var g = new GameObject(d.name);
        g.transform.SetParent(parent, false);
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(model, g.transform);
        inst.transform.localRotation = Quaternion.Euler(0, d.frontYaw, 0);
        inst.transform.localScale = Vector3.one * d.scale;
        if (d.drop != null)
        {
            PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            foreach (var t in inst.GetComponentsInChildren<Transform>(true).Where(t => t != inst.transform && d.drop.Any(n => t.name.StartsWith(n))).ToArray())
                if (t != null) { Debug.Log($"[Buildings] {d.name}: dropped stray part {t.name}"); Object.DestroyImmediate(t.gameObject); }
        }
        foreach (var r in inst.GetComponentsInChildren<MeshRenderer>())
        {
            var sm = r.sharedMaterials;
            for (int i = 0; i < sm.Length; i++)
            {
                string key = sm[i] != null ? sm[i].name : null;
                if (key == null || !mats.ContainsKey(key)) { key = mats.Keys.FirstOrDefault(k => sm[i] != null && sm[i].name.StartsWith(k)); }
                if (key != null) sm[i] = Mat(d, key, mats[key]);
                else sm[i] = Mat(d, "plain", new MatJson { color = new[] { 0.42f, 0.38f, 0.33f, 1f }, smooth = 0.2f });   // a part the source left without a material
            }
            r.sharedMaterials = sm; r.shadowCastingMode = ShadowCastingMode.On;
            var mf = r.GetComponent<MeshFilter>();
            if (mf && mf.sharedMesh && !r.sharedMaterials.All(m => m != null && m.renderQueue == (int)RenderQueue.Transparent))
                r.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
        }
        foreach (var t in g.GetComponentsInChildren<Transform>()) GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
        return g;
    }

    static Bounds LocalBounds(GameObject g)
    {
        var rs = g.GetComponentsInChildren<Renderer>(); var b = new Bounds(g.transform.position, Vector3.zero); bool first = true;
        foreach (var r in rs) foreach (var c in Corners(r.bounds)) { var p = g.transform.InverseTransformPoint(c); if (first) { b = new Bounds(p, Vector3.zero); first = false; } else b.Encapsulate(p); }
        return b;
    }
    static IEnumerable<Vector3> Corners(Bounds b) { for (int k = 0; k < 8; k++) yield return new Vector3((k & 1) == 0 ? b.min.x : b.max.x, (k & 2) == 0 ? b.min.y : b.max.y, (k & 4) == 0 ? b.min.z : b.max.z); }

    // ---- where -------------------------------------------------------------------------------------------------
    static readonly string[] Clearable = { "Forest", "ForestFloor", "CarpetPatches", "GroundCoverTall" };
    static List<Bounds> obstacles;
    static void Obstacles()
    {
        obstacles = new List<Bounds>();
        var skip = Clearable.Select(GameObject.Find).Where(x => x).Select(x => x.transform).ToList();
        var mine = GameObject.Find("BuildingsKit"); if (mine) skip.Add(mine.transform);
        foreach (var r in Object.FindObjectsOfType<Renderer>())
        {
            if (!r.enabled || r.gameObject.layer == Foliage || r is ParticleSystemRenderer || skip.Any(s => r.transform.IsChildOf(s))) continue;
            var b = r.bounds; if (b.size.x > 14 || b.size.z > 14) continue;
            obstacles.Add(b);
        }
    }
    static float ObstacleGap(Vector2 p, Vector2 half, Quaternion rot)
    {
        float best = 1e9f;
        foreach (var b in obstacles)
        {
            // distance from the obstacle's box (in the footprint's frame) to the footprint rectangle
            var c = Quaternion.Inverse(rot) * (new Vector3(b.center.x - p.x, 0, b.center.z - p.y));
            float ex = (Mathf.Abs(b.extents.x * Mathf.Cos(rot.eulerAngles.y * Mathf.Deg2Rad)) + Mathf.Abs(b.extents.z * Mathf.Sin(rot.eulerAngles.y * Mathf.Deg2Rad)));
            float ez = (Mathf.Abs(b.extents.x * Mathf.Sin(rot.eulerAngles.y * Mathf.Deg2Rad)) + Mathf.Abs(b.extents.z * Mathf.Cos(rot.eulerAngles.y * Mathf.Deg2Rad)));
            float dx = Mathf.Max(Mathf.Abs(c.x) - half.x - ex, 0), dz = Mathf.Max(Mathf.Abs(c.z) - half.y - ez, 0);
            best = Mathf.Min(best, Mathf.Sqrt(dx * dx + dz * dz));
        }
        return best;
    }
    static IEnumerable<Vector2> Footprint(Vector2 p, Vector2 half, Quaternion rot, float step = 1f)
    {
        for (float x = -half.x; x <= half.x + 1e-3f; x += Mathf.Max(step, half.x / 3))
            for (float z = -half.y; z <= half.y + 1e-3f; z += Mathf.Max(step, half.y / 3))
            { var w = rot * new Vector3(x, 0, z); yield return new Vector2(p.x + w.x, p.y + w.z); }
    }
    static float G(Vector2 q) => CampsiteBuild.GroundY(q.x, q.y);

    // the best spot within [rMin, rMax] of 'near', its front facing 'faceTo' (or away from it when 'away')
    static (Vector2 at, Quaternion rot, float score) Spot(Def d, Vector2 half, Vector2 near, float rMin, float rMax, Vector2 faceTo, float roadGap, float trailGap, float propGap, bool quiet = false)
    {
        (Vector2, Quaternion, float) best = (near, Quaternion.identity, -1e9f);
        for (float r = rMin; r <= rMax; r += 1f)
            for (int a = 0; a < 36; a++)
            {
                var q = near + new Vector2(Mathf.Cos(a * Mathf.PI / 18), Mathf.Sin(a * Mathf.PI / 18)) * r;
                var f = faceTo - q; if (f.sqrMagnitude < 1e-3f) continue;
                var rot = Quaternion.LookRotation(new Vector3(f.x, 0, f.y));
                float lo = 1e9f, hi = -1e9f; bool bad = false;
                foreach (var s in Footprint(q, half + Vector2.one * 0.5f, rot))
                {
                    if (Mathf.Abs(s.x) > 268 || Mathf.Abs(s.y) > 268) { bad = true; break; }   // the forest ends ~285 m out: open edge (268: room for the pier cabin by the lake's east tip, shore x ~251)
                    if (CampsiteRoads.Edge(s.x, s.y) < roadGap || CampsiteLayout.TrailDist(s.x, s.y) < trailGap) { bad = true; break; }
                    float y = G(s); if (y < CampsiteBuild.LakeLevel + 0.6f) { bad = true; break; }
                    lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
                }
                if (bad || ObstacleGap(q, half, rot) < propGap) continue;
                float score = -(hi - lo) * 6 - (r - rMin) * 0.15f;
                if (score > best.Item3) best = (q, rot, score);
            }
        if (best.Item3 < -1e8f && !quiet) Debug.LogWarning($"[Buildings] {d.name}: no clear spot near {near}");
        return best;
    }

    // the best of a fixed set of candidate centres, all with one facing (rows of buildings squared to a road)
    static (Vector2 at, Quaternion rot, float score) SpotAt(IEnumerable<Vector2> cands, Quaternion rot, Vector2 half, float roadGap, float trailGap, float propGap)
    {
        (Vector2, Quaternion, float) best = (Vector2.zero, rot, -1e9f); int k = 0;
        foreach (var q in cands)
        {
            k++; float lo = 1e9f, hi = -1e9f; bool bad = false;
            foreach (var s in Footprint(q, half + Vector2.one * 0.5f, rot))
            {
                if (Mathf.Abs(s.x) > 268 || Mathf.Abs(s.y) > 268) { bad = true; break; }
                if (CampsiteRoads.Edge(s.x, s.y) < roadGap || CampsiteLayout.TrailDist(s.x, s.y) < trailGap) { bad = true; break; }
                float y = G(s); if (y < CampsiteBuild.LakeLevel + 0.6f) { bad = true; break; }
                lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
            }
            if (bad || ObstacleGap(q, half, rot) < propGap) continue;
            float score = -(hi - lo) * 6 - k * 0.002f;   // flattest; ties to the earlier (preferred) candidate
            if (score > best.Item3) best = (q, rot, score);
        }
        return best;
    }

    // ---- install -----------------------------------------------------------------------------------------------
    public static void Place()
    {
        var old = GameObject.Find("BuildingsKit"); if (old) Object.DestroyImmediate(old);
        var root = new GameObject("BuildingsKit").transform;
        meshVerts.Clear();
        Obstacles();
        var log = new List<string>();
        var camp = CampsiteLayout.Camp;
        var foot = CampsiteLayout.Footpath.pts; var footMid = foot[foot.Count / 2];
        var kiosk = GameObject.Find("Kiosk"); var host = GameObject.Find("Host_table"); var pad = GameObject.Find("shuttle_pad"); var bus = GameObject.Find("ShuttleBus");
        Vector2 XZ(GameObject o, Vector2 dflt) => o ? new Vector2(o.transform.position.x, o.transform.position.z) : dflt;
        Vector2 NearestRoad(Vector2 p) { for (int i = 0; i < 40; i++) { float e = CampsiteRoads.Edge(p.x, p.y); if (e < 0.3f) break; var gx = CampsiteRoads.Edge(p.x + 0.2f, p.y) - CampsiteRoads.Edge(p.x - 0.2f, p.y); var gz = CampsiteRoads.Edge(p.x, p.y + 0.2f) - CampsiteRoads.Edge(p.x, p.y - 0.2f); var gr = new Vector2(gx, gz); if (gr.sqrMagnitude < 1e-8f) break; p -= gr.normalized * Mathf.Min(e, 2f); } return p; }
        Vector2 NearestTrail(Vector2 p) { var best = p; float bd = 1e9f; foreach (var t in CampsiteLayout.Trail.pts) { float dd = (t - p).sqrMagnitude; if (dd < bd) { bd = dd; best = t; } } return best; }

        Vector2 rangerAt = Vector2.zero, rangerHalf = Vector2.zero, rangerAlong = Vector2.right, rangerOut = Vector2.up; Quaternion rangerRot = Quaternion.identity;
        foreach (var d in Defs)
        {
            var g = Make(d, root); if (g == null) continue;
            // the outhouse door is modelled standing open: hang it on a hinge and close it before the footprint is measured
            string doorLog = d.name == "Outhouse" ? OuthouseDoorSetup(g) : null;
            var lb = LocalBounds(g);
            // centre the footprint on the origin, base at y 0
            var inst = g.transform.GetChild(0); inst.localPosition -= new Vector3(lb.center.x, lb.min.y, lb.center.z);
            var half = new Vector2(lb.extents.x, lb.extents.z);
            (Vector2 at, Quaternion rot, float score) s;
            switch (d.name)
            {
                case "InfoKiosk":   // the credits board: a few metres behind the shuttle stop's waiting pad, facing the bus
                    { var p = XZ(pad, XZ(bus, camp)); s = Spot(d, half, p, 3f, 9f, XZ(bus, p), 1.2f, 0.8f, 0.6f); break; }
                case "RangerCabin": // ranger station back from the registration kiosk, squared to the campground road and facing it
                    {                 // (Cor 12-02 round 3 #19: it and the blue shed sat at odd angles to the road and each other)
                        var k = XZ(kiosk, camp); var rp = NearestRoad(k);
                        var n = k - rp; if (n.sqrMagnitude < 0.25f) n = new Vector2(CampsiteRoads.Edge(k.x + 0.5f, k.y) - CampsiteRoads.Edge(k.x - 0.5f, k.y), CampsiteRoads.Edge(k.x, k.y + 0.5f) - CampsiteRoads.Edge(k.x, k.y - 0.5f));
                        n.Normalize(); var t = new Vector2(n.y, -n.x);   // away from the road, and along it
                        var rot = Quaternion.LookRotation(new Vector3(-n.x, 0, -n.y));
                        var cands = new List<Vector2>();
                        for (float back = 14f; back <= 30f; back += 1f) foreach (float off in new[] { 0f, 3f, -3f, 6f, -6f, 9f, -9f, 12f, -12f, 16f, -16f, 20f, -20f })
                            cands.Add(rp + n * (back + half.y) + t * off);
                        s = SpotAt(cands, rot, half, 5f, 2f, 4f);
                        if (s.score < -1e8f) s = Spot(d, half, k, 18f, 30f, rp, 5f, 2f, 4f);
                        rangerAt = s.at; rangerRot = s.rot; rangerHalf = half; rangerAlong = t; rangerOut = n;
                        break;
                    }
                case "MaintenanceShed":   // the blue shed: beside the ranger cabin, same facing, fronts in one line, a few metres apart
                    {
                        var cands = new List<Vector2>();
                        if (rangerHalf.x > 0)
                        {
                            var front = rangerAt - rangerOut * (rangerHalf.y - half.y);   // the shed's front on the cabin's front line
                            for (float gap = 4f; gap <= 12f; gap += 1f) foreach (float side in new[] { 1f, -1f })
                                cands.Add(front + rangerAlong * side * (rangerHalf.x + half.x + gap));
                        }
                        s = SpotAt(cands, rangerRot, half, 3f, 2f, 2f);
                        if (s.score < -1e8f) { var h = XZ(host, camp); s = Spot(d, half, h, 10f, 22f, NearestRoad(h), 3f, 2f, 3f); log.Add("MaintenanceShed: no room beside the ranger cabin, placed behind the host pad"); }
                        break;
                    }
                case "Woodshed":    // at the walk-in camp, toward the woodcutting area, front to the camp
                    { s = Spot(d, half, camp, 12f, 20f, camp, 3f, 1.5f, 2.5f); break; }
                case "Outhouse":    // at the walk-in trailhead, outside the bollards of the turnaround, door to the parking
                    { var ta = CampsiteRoads.Turnaround; s = Spot(d, half, ta, CampsiteRoads.TurnaroundR + 4f, CampsiteRoads.TurnaroundR + 14f, ta, 2.5f, 2f, 2f); break; }
                default:            // OldHut: an overgrown hut a little off the loop trail on the far west side
                    { var t = NearestTrail(new Vector2(-243, -39)); s = Spot(d, half, t, 9f, 20f, t, 6f, 3f, 2f); break; }
            }
            // stand on the lowest ground under the walls, sunk a little: no floating corners
            float lo = Footprint(s.at, half, s.rot, 0.7f).Min(G);
            g.transform.SetPositionAndRotation(new Vector3(s.at.x, lo - 0.05f, s.at.y), s.rot);
            int cleared = Clear(s.at, half, s.rot, lo, lb.size.y);
            if (doorLog != null)
            {
                // no floor in the model: the ground is the floor. Level it inside the walls (the roof overhangs ~0.3 m front
                // and back, ~0.15 m at the sides) and on a 0.95 m apron where the door swings, just under the walls' foot
                var fwd = s.rot * Vector3.forward; float inZ = half.y - 0.3f, apron = 0.95f;
                var c = s.at + new Vector2(fwd.x, fwd.z) * (apron / 2);
                int carved = CarveUnder(c, new Vector2(half.x - 0.15f, inZ + apron / 2), s.rot, lo - 0.03f);   // the leaf's foot is 1 cm over lo
                doorLog += $", {carved} terrain samples levelled inside and in front";
            }
            obstacles.Add(new Bounds(new Vector3(s.at.x, lo, s.at.y), new Vector3(half.x * 2, 4, half.y * 2) + Vector3.one));
            log.Add($"{d.name} at ({s.at.x:F1},{s.at.y:F1}) yaw {s.rot.eulerAngles.y:F0} size {lb.size.x:F1}x{lb.size.y:F1}x{lb.size.z:F1} slope-score {s.score:F2} cleared {cleared}" + (doorLog != null ? "; " + doorLog : ""));
        }
        TrailHuts(root, log);
        Debug.Log("[Buildings] placed:\n" + string.Join("\n", log));
    }

    // huts spread evenly round the map along the closed loop trail, alternately inside and outside the loop, 18-42 m off
    // the path (Cor: across the map, not too far from the trail), front toward the trail; stretches near roads, the camp and other buildings are skipped (it slides on to the next free stretch)
    static void TrailHuts(Transform root, List<string> log)
    {
        var pts = CampsiteLayout.Trail.pts; int n = pts.Count;
        var cum = new float[n + 1]; for (int i = 1; i <= n; i++) cum[i] = cum[i - 1] + (pts[i % n] - pts[i - 1]).magnitude;
        float len = cum[n];
        Vector2 centre = Vector2.zero; foreach (var p in pts) centre += p; centre /= n;
        (Vector2 p, Vector2 t) At(float s)
        {
            s = Mathf.Repeat(s, len); int i = 1; while (i < n && cum[i] < s) i++;
            var a = pts[i - 1]; var b = pts[i % n]; float u = (s - cum[i - 1]) / Mathf.Max(1e-4f, cum[i] - cum[i - 1]);
            return (Vector2.Lerp(a, b, u), (b - a).normalized);
        }
        var placed = new List<Vector2>();
        foreach (Transform c in root) placed.Add(new Vector2(c.position.x, c.position.z));
        // the pier cabin, by the green-light dock (Cor 12-02 #23: both away from the trail; the cabin enterable). Anchored on
        // CampsiteLayout.GreenDockShore, the dock's own spot; the dock itself is the lights kit's (CampLightsSetup.GreenLight).
        {
            var shore = CampsiteLayout.GreenDockShore;
            var dock = GameObject.Find("GreenLightDock");
            if (dock)
            {
                var db = new Bounds(dock.transform.position, Vector3.zero); foreach (var r in dock.GetComponentsInChildren<Renderer>()) db.Encapsulate(r.bounds);
                var dp = new Vector2(dock.transform.position.x, dock.transform.position.z);
                if ((dp - shore).magnitude < 25f) { shore = dp; obstacles.Add(db); }
                else log.Add($"PierCabin: WARNING the GreenLightDock is at ({dp.x:F0},{dp.y:F0}), {(dp - shore).magnitude:F0} m from CampsiteLayout.GreenDockShore: the lights kit still uses its old spot, the cabin goes by GreenDockShore");
            }
            else log.Add("PierCabin: no GreenLightDock in the scene (lights kit not placed yet?), placed by CampsiteLayout.GreenDockShore");
            var g = Make(PierCabin, root);
            if (g != null)
            {
                var door = FaceDoorForward(g);   // door posts, measured before the footprint: turns the cabin so the door faces +Z
                var lb = LocalBounds(g); var inst = g.transform.GetChild(0); inst.localPosition -= new Vector3(lb.center.x, lb.min.y, lb.center.z);
                var half = new Vector2(lb.extents.x, lb.extents.z);
                // off the trail by 24 m+ (the dock's shore is ~41 m from it), front to the dock, dry ground; looser if that fails
                var s = Spot(PierCabin, half, shore, 6f, 18f, shore, 6f, 24f, 2f, quiet: true);
                if (s.score < -1e8f) s = Spot(PierCabin, half, shore, 5f, 22f, shore, 6f, 12f, 2f);
                float lo = Footprint(s.at, half, s.rot, 0.7f).Min(G);
                g.transform.SetPositionAndRotation(new Vector3(s.at.x, lo - 0.05f, s.at.y), s.rot);
                int cleared = Clear(s.at, half, s.rot, lo, lb.size.y);
                float floorY = g.transform.position.y + CabinFloor * PierCabin.scale;
                int carved = CarveUnder(s.at, half - Vector2.one * 0.15f, s.rot, floorY - 0.12f);
                string doorLog = door.ok ? CabinDoorSetup(g, door, floorY) : "no door (parts not found)";
                obstacles.Add(new Bounds(new Vector3(s.at.x, lo, s.at.y), new Vector3(half.x * 2, 4, half.y * 2) + Vector3.one));
                placed.Add(s.at);
                log.Add($"PierCabin at ({s.at.x:F1},{s.at.y:F1}) yaw {s.rot.eulerAngles.y:F0}, {(s.at - shore).magnitude:F0} m from the dock's shore end, {CampsiteLayout.TrailDist(s.at.x, s.at.y):F0} m off the trail, cleared {cleared}, {carved} terrain samples lowered under the floor, {doorLog}");
            }
        }
        int k = 0; float step = len / TrailHutCount;
        var missed = new List<int>();
        for (int pass = 0; pass < 2; pass++)
        foreach (int h in pass == 0 ? Enumerable.Range(0, TrailHutCount).ToList() : missed.ToList())
        {
            var d = HutKinds[h % HutKinds.Length];
            bool inside = h % 2 == 0;
            bool done = false;
            // first pass: slide along its own stretch until free; second pass (the ones that found none): anywhere round
            // the loop, as far as possible from the huts already there
            float from = pass == 0 ? step * (h + 0.5f) : 0, span = pass == 0 ? step * 0.95f : len, minGap = pass == 0 ? 35 : 55;
            for (float tryS = 0; tryS < span && !done; tryS += 6f)
            foreach (bool side in new[] { inside, !inside })              // the other side when this one is lake or slope
            {
                var (p, t) = At(from + tryS);
                if (CampsiteRoads.Edge(p.x, p.y) < 25 || (p - CampsiteLayout.Camp).magnitude < 35 || placed.Any(q => (q - p).magnitude < minGap)) continue;
                var nrm = new Vector2(-t.y, t.x); if (Vector2.Dot(nrm, centre - p) < 0) nrm = -nrm;   // toward the inside
                float off = 18f + Mathf.Abs(Mathf.Sin(h * 12.9898f) * 43758.5453f) % 1f * 24f;   // 18-42 m out, fixed per hut
                var anchor = p + nrm * (side ? off : -off);
                var g = Make(d, root); if (g == null) break;
                g.name = d.name + "_" + (h / HutKinds.Length + 1);
                var lb = LocalBounds(g); var inst = g.transform.GetChild(0); inst.localPosition -= new Vector3(lb.center.x, lb.min.y, lb.center.z);
                var half = new Vector2(lb.extents.x, lb.extents.z);
                var s = Spot(d, half, anchor, 0f, 8f, p, 6f, 8f, 3f, quiet: true);
                if (s.score < -1e8f) { Object.DestroyImmediate(g); continue; }
                float lo = Footprint(s.at, half, s.rot, 0.7f).Min(G);
                g.transform.SetPositionAndRotation(new Vector3(s.at.x, lo - 0.05f, s.at.y), s.rot);
                int cleared = Clear(s.at, half, s.rot, lo, lb.size.y);
                obstacles.Add(new Bounds(new Vector3(s.at.x, lo, s.at.y), new Vector3(half.x * 2, 4, half.y * 2) + Vector3.one));
                placed.Add(s.at); k++;
                log.Add($"{g.name} ({(side ? "inside" : "outside")}) at ({s.at.x:F1},{s.at.y:F1}) trail s={Mathf.Repeat(from + tryS, len):F0}/{len:F0} cleared {cleared}");
                done = true; break;
            }
            if (!done && pass == 0) missed.Add(h);
        }
        log.Add($"trail huts: {k}/{TrailHutCount}");
    }

    // remove what would stand inside or poke through a building (footprint half-extents `half`, walls from baseY up `height`):
    // trees whose trunk is within 1.2 m of the walls or whose LOD0 branches reach inside below the roof (low firs reach
    // ~4 m out); floor props, ferns and clumps by their pivots, also inside the merged floor cells; carpet patches (8 m
    // squares) that overlap it; and the terrain's detail plants under it. The big tree is never touched.
    static readonly Dictionary<Mesh, Vector3[]> meshVerts = new Dictionary<Mesh, Vector3[]>();
    static int Clear(Vector2 at, Vector2 half, Quaternion rot, float baseY, float height)
    {
        int n = 0; var inv = Quaternion.Inverse(rot);
        bool Inside(Vector3 w, float m) { var l = inv * new Vector3(w.x - at.x, 0, w.z - at.y); return Mathf.Abs(l.x) <= half.x + m && Mathf.Abs(l.z) <= half.y + m; }
        float reach = half.magnitude;
        void Kill(List<GameObject> kill) { foreach (var k in kill) if (k != null) Object.DestroyImmediate(k); n += kill.Count; }
        // trees
        var forest = GameObject.Find("Forest");
        if (forest)
        {
            var kill = new List<GameObject>(); float roof = baseY + height + 0.3f;
            foreach (Transform c in forest.transform)
            {
                if (c.name == "BigTree") continue;
                var cp = c.position; float dd = new Vector2(cp.x - at.x, cp.z - at.y).magnitude;
                if (Inside(cp, 1.2f)) { kill.Add(c.gameObject); continue; }
                if (dd > reach + 10f) continue;
                var lg = c.GetComponent<LODGroup>(); if (lg == null) continue;
                bool touch = false;
                foreach (var r in lg.GetLODs()[0].renderers)
                {
                    var mf = r ? r.GetComponent<MeshFilter>() : null; if (mf == null || mf.sharedMesh == null) continue;
                    if (!meshVerts.TryGetValue(mf.sharedMesh, out var vs)) meshVerts[mf.sharedMesh] = vs = mf.sharedMesh.vertices;
                    var m = r.transform.localToWorldMatrix;
                    for (int i = 0; i < vs.Length && !touch; i += 2) { var w = m.MultiplyPoint3x4(vs[i]); if (w.y < roof && Inside(w, 0.25f)) touch = true; }
                    if (touch) break;
                }
                if (touch) kill.Add(c.gameObject);
            }
            Kill(kill);
        }
        // floor props (single, and the LOD0 props kept inside each merged floor cell), ferns, clumps
        foreach (var rn in new[] { "ForestFloor", "GroundCoverTall" })
        {
            var r = GameObject.Find(rn); if (!r) continue;
            float m = rn == "GroundCoverTall" ? 2.5f : 1.2f;   // the 3-plant clumps spread ~2 m
            var kill = new List<GameObject>(); var cells = new HashSet<LODGroup>();
            foreach (Transform c in r.transform)
            {
                if (c.name == "FloorCells")
                {
                    foreach (Transform cell in c)
                        foreach (Transform prop in cell)
                            if (!prop.name.StartsWith("floor_cell_") && Inside(prop.position, m))
                            { kill.Add(prop.gameObject); var lg = cell.GetComponent<LODGroup>(); if (lg) cells.Add(lg); }
                    continue;
                }
                if (Inside(c.position, m)) kill.Add(c.gameObject);
            }
            Kill(kill);
            foreach (var lg in cells)   // drop the destroyed renderers from the cells' LOD0 (LOD1, the merged far mesh, keeps them: walls hide it)
            {
                var ls = lg.GetLODs(); if (ls.Length == 0) continue;
                ls[0].renderers = ls[0].renderers.Where(x => x != null).ToArray(); lg.SetLODs(ls);
            }
        }
        // carpet patches: 8 m squares, any turn
        var patches = GameObject.Find("CarpetPatches");
        if (patches)
        {
            var kill = new List<GameObject>();
            foreach (Transform c in patches.transform) if (Inside(c.position, 4.8f)) kill.Add(c.gameObject);
            Kill(kill);
        }
        n += ClearDetails(at, half + Vector2.one * 0.6f, rot);
        return n;
    }

    // terrain detail plants (moss, ferns, grass drawn by the terrain) inside the rectangle
    static int ClearDetails(Vector2 at, Vector2 half, Quaternion rot)
    {
        var t = Object.FindObjectOfType<Terrain>(); if (t == null) return 0;
        var td = t.terrainData; int res = td.detailResolution; if (res <= 0 || td.detailPrototypes.Length == 0) return 0;
        var inv = Quaternion.Inverse(rot); float r = half.magnitude, size = td.size.x, x0 = t.transform.position.x, z0 = t.transform.position.z;
        int i0 = Mathf.Clamp(Mathf.FloorToInt((at.x - r - x0) / size * res), 0, res - 1), i1 = Mathf.Clamp(Mathf.CeilToInt((at.x + r - x0) / size * res), 0, res - 1);
        int j0 = Mathf.Clamp(Mathf.FloorToInt((at.y - r - z0) / size * res), 0, res - 1), j1 = Mathf.Clamp(Mathf.CeilToInt((at.y + r - z0) / size * res), 0, res - 1);
        int w = i1 - i0 + 1, h = j1 - j0 + 1, n = 0;
        for (int p = 0; p < td.detailPrototypes.Length; p++)
        {
            var map = td.GetDetailLayer(i0, j0, w, h, p); bool any = false;
            for (int j = 0; j < h; j++) for (int i = 0; i < w; i++)
            {
                if (map[j, i] == 0) continue;
                float x = x0 + size * (i0 + i + 0.5f) / res, z = z0 + size * (j0 + j + 0.5f) / res;
                var l = inv * new Vector3(x - at.x, 0, z - at.y);
                if (Mathf.Abs(l.x) <= half.x && Mathf.Abs(l.z) <= half.y) { n += map[j, i]; map[j, i] = 0; any = true; }
            }
            if (any) { td.SetDetailLayer(i0, j0, p, map); EditorUtility.SetDirty(td); }
        }
        return n;
    }

    // lower the terrain inside an enterable building's walls to maxY (on a slope it rose through the floor planks)
    static int CarveUnder(Vector2 at, Vector2 half, Quaternion rot, float maxY)
    {
        var t = Object.FindObjectOfType<Terrain>(); if (t == null) return 0;
        var td = t.terrainData; int res = td.heightmapResolution; var tp = t.transform.position; var sz = td.size;
        var inv = Quaternion.Inverse(rot); float r = half.magnitude;
        int i0 = Mathf.Clamp(Mathf.FloorToInt((at.x - r - tp.x) / sz.x * (res - 1)), 0, res - 1), i1 = Mathf.Clamp(Mathf.CeilToInt((at.x + r - tp.x) / sz.x * (res - 1)), 0, res - 1);
        int j0 = Mathf.Clamp(Mathf.FloorToInt((at.y - r - tp.z) / sz.z * (res - 1)), 0, res - 1), j1 = Mathf.Clamp(Mathf.CeilToInt((at.y + r - tp.z) / sz.z * (res - 1)), 0, res - 1);
        var hs = td.GetHeights(i0, j0, i1 - i0 + 1, j1 - j0 + 1); int n = 0;
        float cap = (maxY - tp.y) / sz.y;
        for (int j = 0; j < hs.GetLength(0); j++) for (int i = 0; i < hs.GetLength(1); i++)
        {
            float x = tp.x + sz.x * (i0 + i) / (res - 1), z = tp.z + sz.z * (j0 + j) / (res - 1);
            var l = inv * new Vector3(x - at.x, 0, z - at.y);
            if (Mathf.Abs(l.x) <= half.x && Mathf.Abs(l.z) <= half.y && hs[j, i] > cap) { hs[j, i] = cap; n++; }
        }
        if (n > 0) { td.SetHeights(i0, j0, hs); EditorUtility.SetDirty(td); }
        return n;
    }

    // ---- the pier cabin's door ------------------------------------------------------------------------------
    class DoorInfo { public bool ok; public List<Transform> parts = new List<Transform>(); public Transform hingePost, latchPost; }

    // find the door leaf and posts, and turn the model (built at the origin, unrotated) so the doorway faces local +Z
    static DoorInfo FaceDoorForward(GameObject g)
    {
        var info = new DoorInfo(); var inst = g.transform.GetChild(0);
        foreach (var t in inst.GetComponentsInChildren<Transform>(true))
        {
            if (CabinDoorParts.Any(p => t.name.StartsWith(p))) { if (t.GetComponent<Renderer>() != null) info.parts.Add(t); }
            else if (t.name.StartsWith(CabinHingePost) && t.GetComponent<Renderer>() != null) info.hingePost = t;
            else if (t.name.StartsWith(CabinLatchPost) && t.GetComponent<Renderer>() != null) info.latchPost = t;
        }
        info.ok = info.parts.Count > 0 && info.hingePost != null && info.latchPost != null;
        if (!info.ok) { Debug.LogWarning($"[Buildings] {g.name}: door parts not found ({info.parts.Count} leaf parts, posts {info.hingePost != null}/{info.latchPost != null})"); return info; }
        var all = new Bounds(); bool first = true;
        foreach (var r in inst.GetComponentsInChildren<Renderer>()) { if (first) { all = r.bounds; first = false; } else all.Encapsulate(r.bounds); }
        Vector3 a = info.hingePost.GetComponent<Renderer>().bounds.center, b = info.latchPost.GetComponent<Renderer>().bounds.center;
        var along = b - a; along.y = 0;
        var outw = new Vector3(along.z, 0, -along.x).normalized;
        var mid = (a + b) / 2; if (Vector3.Dot(outw, mid - all.center) < 0) outw = -outw;
        float yaw = Vector3.SignedAngle(outw, Vector3.forward, Vector3.up);
        inst.rotation = Quaternion.Euler(0, yaw, 0) * inst.rotation;   // the model sits at the origin: turns in place
        return info;
    }

    public const string DoorScript = Dir + "Scripts/CabinDoor";
    public static void ProgramAssets()
    {
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(DoorScript + ".asset") != null) return;
        var pa = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
        pa.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(DoorScript + ".cs");
        AssetDatabase.CreateAsset(pa, DoorScript + ".asset");
        AssetDatabase.SaveAssets();
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync(new UdonSharp.Compiler.UdonSharpCompileOptions { IsEditorBuild = true });
    }

    // the leaf on a pivot at its hinge pins, a box collider round it, CabinDoor (Interact: open / close, synced) starting
    // closed; and a step at the threshold when the floor stands well above the ground outside
    static string CabinDoorSetup(GameObject g, DoorInfo info, float floorY)
    {
        ProgramAssets();
        var inst = g.transform.GetChild(0).gameObject;   // children of a prefab instance cannot be re-parented
        if (PrefabUtility.IsPartOfPrefabInstance(inst)) PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(inst), PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        Vector3 C(Transform t) => t.GetComponent<Renderer>().bounds.center;
        var pins = info.parts.Where(t => t.name.StartsWith("Cylinder079") || t.name.StartsWith("Cylinder081")).ToList();
        var hinge = pins.Count > 0 ? pins.Aggregate(Vector3.zero, (s0, t) => s0 + C(t)) / pins.Count : C(info.hingePost);
        hinge.y = g.transform.position.y;
        var leaf = new Bounds(); bool first = true;
        foreach (var t in info.parts) if (t.name.StartsWith("Box129_")) { var b = t.GetComponent<Renderer>().bounds; if (first) { leaf = b; first = false; } else leaf.Encapsulate(b); }
        var openDir = leaf.center - hinge; openDir.y = 0;
        var closedDir = C(info.latchPost) - hinge; closedDir.y = 0;
        float swing = Vector3.SignedAngle(openDir, closedDir, Vector3.up);   // from the modelled (open) pose to closed, the short way: outward
        var pivot = new GameObject("CabinDoor");
        pivot.transform.SetParent(g.transform, false);
        pivot.transform.SetPositionAndRotation(hinge, Quaternion.FromToRotation(Vector3.right, openDir.normalized));   // leaf along the pivot's +X
        foreach (var t in info.parts)
        {
            t.SetParent(pivot.transform, true);
            foreach (var mc in t.GetComponents<MeshCollider>()) Object.DestroyImmediate(mc);
        }
        // a box round the leaf, from its vertices in the pivot's space
        var lb = new Bounds(); first = true;
        foreach (var mf in pivot.GetComponentsInChildren<MeshFilter>())
        {
            if (mf.sharedMesh == null) continue;
            var m = pivot.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            foreach (var v in mf.sharedMesh.vertices) { var p = m.MultiplyPoint3x4(v); if (first) { lb = new Bounds(p, Vector3.zero); first = false; } else lb.Encapsulate(p); }
        }
        var box = pivot.AddComponent<BoxCollider>(); box.center = lb.center; box.size = Vector3.Max(lb.size, new Vector3(0.05f, 0.05f, 0.05f));
        foreach (var t in pivot.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);   // it moves: no static batching
        float openYaw = pivot.transform.localEulerAngles.y;
        var door = pivot.AddUdonSharpComponent<CabinDoor>();
        door.openYaw = openYaw; door.closedYaw = openYaw + swing;
        pivot.transform.localRotation = Quaternion.Euler(0, door.closedYaw, 0);   // starts closed (also how the scene shows it)
        UdonSharpEditorUtility.CopyProxyToUdon(door);
        var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(door); if (ub != null) ub.interactText = "Door";

        // threshold step: from the ground just outside up toward the floor
        var mid = (C(info.hingePost) + C(info.latchPost)) / 2; var fwd = g.transform.forward;
        var outside = mid + fwd * 0.7f; float gy = G(new Vector2(outside.x, outside.z)), rise = floorY - gy;
        string stepLog = $"floor {rise:F2} m over the ground outside";
        if (rise > 0.12f)
        {
            var step = GameObject.CreatePrimitive(PrimitiveType.Cube); step.name = "DoorStep";
            step.transform.SetParent(g.transform, true);
            float top = gy + rise * 0.5f, bottom = gy - 0.3f;
            step.transform.SetPositionAndRotation(new Vector3(mid.x, (top + bottom) / 2, mid.z) + fwd * 0.42f, g.transform.rotation);
            step.transform.localScale = new Vector3(1.4f, top - bottom, 0.5f);
            step.GetComponent<Renderer>().sharedMaterial = info.hingePost.GetComponent<Renderer>().sharedMaterial;
            GameObjectUtility.SetStaticEditorFlags(step, StaticEditorFlags.BatchingStatic);
            stepLog += $", step top {top - gy:F2} m";
        }
        return $"door: swings {swing:F0} deg, starts closed; {stepLog}";
    }

    // ---- the outhouse door (Cor 12-02 VR note #10: "open and close this outhouse door by clicking on the door handle") ----
    // 02_superstar_outhouse: the leaf ("Cylinder.000_wood_0", 0.84 x 2.08 m, 6 cm thick) is modelled standing open, square
    // out from the jamb on the handle-less side of the doorway (0.86 m clear), its handle ("Cylinder.000_handle_0") at the
    // far end. The pivot goes at the leaf's hinge end, half a thickness (+1 cm) along it and mid-thickness: turned shut,
    // the leaf then lies just outside the door frame. CabinDoor (synced) sits on the pivot with a single small box
    // collider round the handle (sticking out of both faces of the leaf, so it is what a pointer hits, inside and out):
    // Interact only there. The leaf's own box collider is on the leaf, without Udon, and blocks walking through it.
    // Called right after Make(), before the footprint is measured; the model is at the origin, turned by frontYaw.
    static string OuthouseDoorSetup(GameObject g)
    {
        var inst = g.transform.GetChild(0);
        string N(Transform t) => t.name.Replace('.', '_');
        var rends = inst.GetComponentsInChildren<Renderer>(true);
        var leafR = rends.FirstOrDefault(r => N(r.transform).Contains("000_wood"));
        var handleR = rends.FirstOrDefault(r => N(r.transform).Contains("000_handle"));
        var body = rends.Where(r => r != leafR && r != handleR).ToList();
        if (leafR == null || body.Count == 0) { Debug.LogWarning($"[Buildings] {g.name}: door leaf not found (Cylinder.000_wood_0)"); return "no door (leaf not found)"; }
        ProgramAssets();
        if (PrefabUtility.IsPartOfPrefabInstance(inst.gameObject)) PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(inst.gameObject), PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        var leafT = leafR.transform; var handleT = handleR != null ? handleR.transform : null;

        List<Vector3> World(Transform t)
        {
            var mf = t.GetComponent<MeshFilter>(); var res = new List<Vector3>(); if (mf == null || mf.sharedMesh == null) return res;
            var m = t.localToWorldMatrix; foreach (var v in mf.sharedMesh.vertices) res.Add(m.MultiplyPoint3x4(v)); return res;
        }
        var pts = World(leafT); if (pts.Count == 0) return "no door (leaf has no mesh)";
        var bodyB = body[0].bounds; foreach (var r in body) bodyB.Encapsulate(r.bounds);
        // the leaf lies along one of the model's own horizontal axes
        Vector3 ax0 = inst.right, ax1 = inst.forward; ax0.y = 0; ax1.y = 0; ax0.Normalize(); ax1.Normalize();
        float Ext(Vector3 a) => pts.Max(p => Vector3.Dot(p, a)) - pts.Min(p => Vector3.Dot(p, a));
        bool along0 = Ext(ax0) >= Ext(ax1);
        Vector3 lng = along0 ? ax0 : ax1, thin = along0 ? ax1 : ax0;
        float lMin = pts.Min(p => Vector3.Dot(p, lng)), lMax = pts.Max(p => Vector3.Dot(p, lng));
        float tMin = pts.Min(p => Vector3.Dot(p, thin)), tMax = pts.Max(p => Vector3.Dot(p, thin));
        // the hinge end is the one at the doorway, nearer the house
        float bodyL = Vector3.Dot(bodyB.center, lng);
        bool minEnd = Mathf.Abs(lMin - bodyL) < Mathf.Abs(lMax - bodyL);
        Vector3 openDir = minEnd ? lng : -lng;                       // hinge -> far (handle) end, as modelled (open)
        float halfT = (tMax - tMin) / 2, tMid = (tMin + tMax) / 2;
        var hinge = lng * ((minEnd ? lMin : lMax)) + openDir * (halfT + 0.01f) + thin * tMid;
        hinge.y = g.transform.position.y;
        // shut, the leaf lies across the doorway: from the hinge toward the middle of the house front
        var closedDir = thin * Mathf.Sign(Vector3.Dot(bodyB.center, thin) - tMid);
        float swing = Vector3.SignedAngle(openDir, closedDir, Vector3.up);   // +-90

        var pivot = new GameObject("OuthouseDoor");
        pivot.transform.SetParent(inst, true);   // moves with the model when its footprint is centred
        // leaf along the pivot's +X, thickness along Z; a pure yaw (FromToRotation can tip over for an exactly opposite axis)
        pivot.transform.SetPositionAndRotation(hinge, Quaternion.LookRotation(Vector3.Cross(openDir, Vector3.up), Vector3.up));
        foreach (var t in new[] { leafT, handleT })
        {
            if (t == null) continue;
            t.SetParent(pivot.transform, true);
            foreach (var mc in t.GetComponents<MeshCollider>()) Object.DestroyImmediate(mc);
        }
        // the leaf blocks (a box on the leaf itself, in its mesh space, no Udon on it)
        var lmf = leafT.GetComponent<MeshFilter>();
        var lbc = leafT.gameObject.AddComponent<BoxCollider>(); lbc.center = lmf.sharedMesh.bounds.center; lbc.size = Vector3.Max(lmf.sharedMesh.bounds.size, Vector3.one * 0.03f);
        // the handle: the Interact target, on the pivot with the door script, poking 4 cm out of both faces of the leaf
        Bounds PivotBounds(List<Vector3> ws) { var inv = pivot.transform.worldToLocalMatrix; var b = new Bounds(inv.MultiplyPoint3x4(ws[0]), Vector3.zero); foreach (var w in ws) b.Encapsulate(inv.MultiplyPoint3x4(w)); return b; }
        var leafPB = PivotBounds(pts);
        Bounds hb;
        if (handleT != null && World(handleT).Count > 0) hb = PivotBounds(World(handleT));
        else hb = new Bounds(new Vector3(leafPB.max.x - 0.1f, leafPB.center.y, leafPB.center.z), new Vector3(0.04f, 0.25f, 0.04f));   // no handle part: near the far edge at mid height
        float z0 = Mathf.Min(hb.min.z, leafPB.min.z) - 0.04f, z1 = Mathf.Max(hb.max.z, leafPB.max.z) + 0.04f;
        var box = pivot.AddComponent<BoxCollider>();
        box.center = new Vector3(hb.center.x, hb.center.y, (z0 + z1) / 2);
        box.size = new Vector3(hb.size.x + 0.08f, hb.size.y + 0.1f, z1 - z0);
        foreach (var t in pivot.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);   // it moves: no static batching
        float openYaw = pivot.transform.localEulerAngles.y;
        var door = pivot.AddUdonSharpComponent<CabinDoor>();
        door.openYaw = openYaw; door.closedYaw = openYaw + swing;
        pivot.transform.localRotation = Quaternion.Euler(0, door.closedYaw, 0);   // starts shut
        UdonSharpEditorUtility.CopyProxyToUdon(door);
        var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(door); if (ub != null) { ub.interactText = "Door"; ub.proximity = 2f; }
        return $"door: hinged {(handleT != null ? "with" : "WITHOUT")} its handle, swings {swing:F0} deg, starts shut, Interact on a {box.size.x:F2}x{box.size.y:F2}x{box.size.z:F2} m box round the handle";
    }

    [MenuItem("Campsite/Buildings/Place (open scene)")]
    public static void PlaceMenu() { Place(); EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene()); }
}

[InitializeOnLoad]
static class CampBuildingsHook
{
    static CampBuildingsHook()
    {
        EditorSceneManager.sceneSaving += (scene, path) =>
        {
            if (!CampsiteAuto.On) return;   // edit in place: saving never rebuilds (Cor 12-03)
            if (!path.Replace('\\', '/').EndsWith("Campsite/TestForestVRC.unity")) return;
            if (GameObject.Find("BuildingsKit") != null || GameObject.Find("Forest") == null) return;
            if (System.Environment.GetCommandLineArgs().Contains("-noBuildings")) return;
            // the pier cabin stands by the lights kit's dock: make sure that is in first (its own hook then skips)
            if (GameObject.Find("LightsKit") == null && GameObject.Find("Woodcutting") != null && !System.Environment.GetCommandLineArgs().Contains("-noLights"))
                CampLightsSetup.Place();
            CampBuildings.Place();
        };
    }
}
