using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Components;

// Litter for the VRChat test scene: a few hundred pieces of trash along the trails and around camp, picked up by hand
// (LitterManager), and open-top trash cans to carry at a cleanup spot by the spawn (Cor 12-01: no grabbers, no bags).
// Runs from a sceneSaving hook when TestForestVRC.unity is saved
// (after CampsiteWood.Setup()), like the campfire kit. Models and atlas are ours (Assets/Litter/_src~), with
// ambientCG CC0 scans for paper, cardboard, foil and bag plastic.
public static class LitterSetup
{
    const string Dir = "Assets/Litter/";
    static readonly string[] Programs = { "LitterManager", "LitterChunk", "LitterBag", "LitterBagMouth", "LitterPiece" };
    const int Layer = 13;            // Pickup: collides with the world and other pickups, not with players
    const float PieceScale = 2f;      // trash pieces at twice the modelled size (Cor 2026-12-02: easier to see and grab)
    const float CullHeight = 0.012f;  // pieces stop drawing below 1.2% of screen height (a 2x can at about 20 m)
    const int PerChunk = 32, Chunks = 20, Cans = 4;

    // piece, weight, mass
    static readonly (string n, float w, float m)[] Kinds = {
        ("can_red", 7, 0.02f), ("can_green", 5, 0.02f), ("can_blue", 6, 0.02f),
        ("can_crushed_red", 6, 0.02f), ("can_crushed_green", 4, 0.02f), ("can_crushed_blue", 5, 0.02f),
        ("bottle", 9, 0.03f), ("paper_ball", 9, 0.01f), ("news_ball", 5, 0.02f), ("newspaper", 4, 0.05f),
        ("cardboard", 3, 0.1f), ("chip_bag", 7, 0.01f), ("wrapper", 8, 0.005f), ("cup", 7, 0.01f), ("takeout", 4, 0.02f) };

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

    static bool HaveAllPrograms() => Programs.All(n => AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(Dir + "Scripts/" + n + ".asset") != null);

    static Material Mat()
    {
        string path = Dir + "Models/litter.mat";
        void Tex(string p, bool normal, bool linear)
        {
            var imp = AssetImporter.GetAtPath(p) as TextureImporter; if (imp == null) return;
            bool dirty = false;
            if (normal && imp.textureType != TextureImporterType.NormalMap) { imp.textureType = TextureImporterType.NormalMap; dirty = true; }
            if (linear && imp.sRGBTexture) { imp.sRGBTexture = false; dirty = true; }
            if (imp.maxTextureSize != 1024) { imp.maxTextureSize = 1024; dirty = true; }
            if (dirty) imp.SaveAndReimport();
        }
        Tex(Dir + "Models/litter_normal.png", true, false); Tex(Dir + "Models/litter_mask.png", false, true); Tex(Dir + "Models/litter_albedo.png", false, false);
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
        m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Models/litter_albedo.png"));
        m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Models/litter_normal.png")); m.EnableKeyword("_NORMALMAP");
        m.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Models/litter_mask.png")); m.EnableKeyword("_METALLICGLOSSMAP");
        m.SetFloat("_GlossMapScale", 1f); m.SetFloat("_SmoothnessTextureChannel", 0);
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    // Cor 12-02 round 3 #21 ("did we not have any realistic trash cans"): the can's shell is Poly Haven's "Metal Trash
    // Can" (GurJas Studios, CC0; the plain galvanized one with its two handles, no lid), fitted to the old can's size
    // (rim radius 0.18 m, 0.46 m high, origin at the rim top) by mech/r5world/trash/make_can.py, with its own 1024 px
    // PBR maps. The fill heap (can_fill) is still litter.fbx's: it sits inside (inner wall >= 0.173 m, heap <= 0.162 m).
    // Without the model it falls back to the old flat can.
    static Material canMat;
    static GameObject CanShell(Transform parent, Material fallback)
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(Dir + "Models/trash_can.fbx");
        var mf = src != null ? src.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault() : null;
        if (mf == null) return MeshPart("can_shell", parent, fallback, true);
        if (canMat == null)
        {
            foreach (var (f, normal) in new[] { ("trash_can_normal.png", true), ("trash_can_ms.png", false), ("trash_can_albedo.png", false) })
            {
                var ti = AssetImporter.GetAtPath(Dir + "Models/" + f) as TextureImporter; if (ti == null) continue;
                bool dirty = false;
                if (normal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; dirty = true; }
                if (f == "trash_can_ms.png" && ti.sRGBTexture) { ti.sRGBTexture = false; dirty = true; }
                if (ti.maxTextureSize > 1024) { ti.maxTextureSize = 1024; dirty = true; }
                if (dirty) ti.SaveAndReimport();
            }
            string path = Dir + "Models/trash_can.mat";
            canMat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (canMat == null) { canMat = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(canMat, path); }
            canMat.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Models/trash_can_albedo.png"));
            canMat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Models/trash_can_normal.png")); canMat.EnableKeyword("_NORMALMAP");
            canMat.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Models/trash_can_ms.png")); canMat.EnableKeyword("_METALLICGLOSSMAP");
            canMat.SetFloat("_GlossMapScale", 1f); canMat.SetFloat("_SmoothnessTextureChannel", 0);
            canMat.enableInstancing = true;
            EditorUtility.SetDirty(canMat);
        }
        var s = mf.transform;
        var g = new GameObject("can_shell"); g.transform.SetParent(parent, false);
        g.transform.localPosition = s == src.transform ? Vector3.zero : s.localPosition; g.transform.localRotation = s.localRotation; g.transform.localScale = s.localScale;
        g.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
        var r = g.AddComponent<MeshRenderer>(); r.sharedMaterial = canMat; r.shadowCastingMode = ShadowCastingMode.On;
        return g;
    }

    static GameObject fbx;
    static Transform Src(string n) => fbx.GetComponentsInChildren<Transform>(true).First(t => t.name == n);

    static GameObject MeshPart(string n, Transform parent, Material m, bool shadows)
    {
        var s = Src(n);
        var g = new GameObject(n); g.transform.SetParent(parent, false);
        g.transform.localPosition = s.localPosition; g.transform.localRotation = s.localRotation; g.transform.localScale = s.localScale;
        g.AddComponent<MeshFilter>().sharedMesh = s.GetComponent<MeshFilter>().sharedMesh;
        var r = g.AddComponent<MeshRenderer>(); r.sharedMaterial = m;
        r.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        return g;
    }

    static TerrainCollider terrainCol;
    static bool GroundHit(float x, float z, out Vector3 p, out Vector3 n)
    {
        float gy = CampsiteBuild.GroundY(x, z);
        if (terrainCol != null && terrainCol.Raycast(new Ray(new Vector3(x, gy + 30, z), Vector3.down), out var hit, 80))
        { p = hit.point; n = hit.normal; return true; }
        p = new Vector3(x, gy, z); n = Vector3.up; return true;
    }

    static bool Blocked(Vector3 centre, Vector3 halfExt)
    {
        foreach (var c in Physics.OverlapBox(centre, halfExt, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
            if (!(c is TerrainCollider) && c.gameObject.layer != Layer) return true;
        return false;
    }

    // lowest point of a collider box along n, relative to the transform's position
    static float Lowest(Transform t, BoxCollider bc, Vector3 n)
    {
        float lo = float.MaxValue;
        for (int k = 0; k < 8; k++)
        {
            var c = bc.center + Vector3.Scale(bc.size * 0.5f, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
            lo = Mathf.Min(lo, Vector3.Dot(t.TransformPoint(c) - t.position, n));
        }
        return lo;
    }

    public static void Place()
    {
        if (!HaveAllPrograms())
        {
            ProgramAssets();
            UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync(new UdonSharp.Compiler.UdonSharpCompileOptions { IsEditorBuild = true });
        }
        fbx = AssetDatabase.LoadAssetAtPath<GameObject>(Dir + "Models/litter.fbx");
        if (fbx == null) { Debug.LogError("[Litter] no litter.fbx"); return; }
        var mat = Mat();
        terrainCol = Object.FindObjectOfType<TerrainCollider>();
        Physics.SyncTransforms();
        var root = new GameObject("LitterKit").transform;
        var rnd = new System.Random(77);
        float R() => (float)rnd.NextDouble();
        var c = CampsiteLayout.Camp;

        // ---- where the trash lies: the whole map, mostly along the trails (beside the path, clumped a little),
        // some around camp and some loose in the forest -------------------------------------------------------
        var trail = CampsiteLayout.Trail.pts.Concat(CampsiteLayout.Spur.pts).ToList();   // points 1 m apart: uniform by length
        int total = PerChunk * Chunks;
        var spots = new List<Vector2>();
        Vector2 last = c;
        for (int tries = 0; tries < 80000 && spots.Count < total; tries++)
        {
            Vector2 p; float r = R();
            if (spots.Count > 0 && r < 0.25f) p = last + new Vector2(R() - 0.5f, R() - 0.5f) * 2.4f;          // next to the last one
            else if (r < 0.75f)
            {
                // beside a trail: from its edge out to 4 m, either side
                int k = rnd.Next(trail.Count); var q = trail[k]; var q2 = trail[Mathf.Min(k + 1, trail.Count - 1)];
                var dir = (q2 - q).sqrMagnitude > 1e-4f ? (q2 - q).normalized : Vector2.right;
                var side = new Vector2(-dir.y, dir.x) * (R() < 0.5f ? -1 : 1);
                p = q + side * (1.2f + R() * R() * 3f) + dir * (R() - 0.5f);
            }
            else if (r < 0.83f) { float a = R() * 6.283f, d = 8 + R() * 26; p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * d; }
            else p = new Vector2(-285 + R() * 570, -285 + R() * 570);                                             // anywhere in the forest
            if (Mathf.Abs(p.x) > 290 || Mathf.Abs(p.y) > 290) continue;
            if (CampsiteLayout.CampDist(p.x, p.y) < 8 || CampsiteLayout.LakeE(p.x, p.y) < 1.12f || CampsiteLayout.River.Dist(p.x, p.y) < CampsiteLayout.RiverHalfWidth + 1.5f) continue;
            GroundHit(p.x, p.y, out var gp, out var gn);
            if (gn.y < 0.8f || Blocked(gp + Vector3.up * 0.15f, new Vector3(0.12f, 0.1f, 0.12f))) continue;
            spots.Add(p); last = p;
        }
        System.IO.File.WriteAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../../_litter_spots.txt")),
            string.Join("\n", spots.Select(q => q.x.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " " + q.y.ToString("F1", System.Globalization.CultureInfo.InvariantCulture))));
        int onTrail = spots.Count(q => CampsiteLayout.TrailDist(q.x, q.y) < 6);
        // chunks are neighbourhoods: sort by 30 m cells
        spots = spots.OrderBy(p => Mathf.Floor((p.x + 1000) / 30) * 1000 + Mathf.Floor((p.y + 1000) / 30)).ThenBy(p => p.x).ToList();
        float wsum = Kinds.Sum(k => k.w);

        var mgrGo = new GameObject("LitterManager"); mgrGo.transform.SetParent(root, false);
        var mgr = mgrGo.AddUdonSharpComponent<LitterManager>();
        var trash = new GameObject("Trash").transform; trash.SetParent(root, false);
        var chunks = new List<LitterChunk>();
        int id = 0;
        for (int ch = 0; ch < Chunks; ch++)
        {
            var cg = new GameObject("Chunk_" + ch); cg.transform.SetParent(trash, false);
            var chunk = cg.AddUdonSharpComponent<LitterChunk>();
            var items = new Transform[PerChunk];
            for (int i = 0; i < PerChunk; i++, id++)
            {
                var p2 = id < spots.Count ? spots[id] : c + new Vector2(10 + i * 0.3f, 10);
                float pick = R() * wsum; var kind = Kinds[0];
                foreach (var k in Kinds) { pick -= k.w; if (pick <= 0) { kind = k; break; } }
                var s = Src(kind.n);
                var mesh = s.GetComponent<MeshFilter>().sharedMesh;
                var g = new GameObject("#" + id); g.transform.SetParent(cg.transform, false); g.layer = Layer;
                g.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = g.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat; mr.shadowCastingMode = ShadowCastingMode.Off;
                // no per-object probe data, so every piece of one kind draws in a single instanced batch
                mr.lightProbeUsage = LightProbeUsage.Off; mr.reflectionProbeUsage = ReflectionProbeUsage.Off; mr.allowOcclusionWhenDynamic = true;
                var bc = g.AddComponent<BoxCollider>(); var bs = mesh.bounds.size;
                bc.size = new Vector3(Mathf.Max(bs.x, 0.012f), Mathf.Max(bs.y, 0.012f), Mathf.Max(bs.z, 0.012f)); bc.center = mesh.bounds.center;
                GroundHit(p2.x, p2.y, out var gp, out var gn);
                g.transform.localScale = s.localScale * PieceScale;
                g.transform.rotation = Quaternion.FromToRotation(Vector3.up, gn) * Quaternion.Euler(0, R() * 360, 0) * s.localRotation;
                g.transform.position = gp;
                g.transform.position = gp + gn * (0.002f - Lowest(g.transform, bc, gn));
                var rb = g.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.mass = kind.m * PieceScale; rb.drag = 0.6f; rb.angularDrag = 0.6f;
                rb.interpolation = RigidbodyInterpolation.None;
                var lod = g.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(CullHeight, new Renderer[] { mr }) }); lod.RecalculateBounds();
                // an ordinary VRChat pickup (Cor 12-02): held while gripping; LitterPiece tells the manager
                var pk = g.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.No; pk.InteractionText = "Trash";
                var lpc = g.AddUdonSharpComponent<LitterPiece>(); lpc.manager = mgr; lpc.id = id; UdonSharpEditorUtility.CopyProxyToUdon(lpc);
                items[i] = g.transform;
            }
            chunk.manager = mgr; chunk.baseId = ch * PerChunk; chunk.items = items;
            chunk.st = new byte[PerChunk]; chunk.fall = new byte[PerChunk]; chunk.who = new int[PerChunk];
            chunk.pos = items.Select(t => t.position).ToArray(); chunk.rot = items.Select(t => t.rotation).ToArray();
            UdonSharpEditorUtility.CopyProxyToUdon(chunk);
            chunks.Add(chunk);
        }

        // ---- cleanup spot: trash cans on the ground between camp and the spawn --------------------------
        var cands = new[] { (7.0f, -8.0f), (8.0f, -6.5f), (4.5f, -9.0f), (9.0f, -9.5f), (3.0f, -10.0f), (10.0f, -5.0f) };
        Vector3 station = Vector3.zero; bool found = false;
        foreach (var (dx, dz) in cands)
        {
            GroundHit(c.x + dx, c.y + dz, out var gp, out var gn);
            if (Blocked(gp + Vector3.up * 0.6f, new Vector3(1.2f, 0.5f, 0.9f))) continue;
            station = gp; found = true; break;
        }
        if (!found) GroundHit(c.x + 7, c.y - 8, out station, out _);
        var st = new GameObject("CleanupSpot").transform; st.SetParent(root, false); st.position = station;
        var toCamp = new Vector3(c.x, station.y, c.y) - station; toCamp.y = 0;
        var fwd = toCamp.normalized; var across = Quaternion.LookRotation(fwd) * Vector3.right;   // the row runs across the way to camp

        // trash cans: open top, carried by the rim or a handle; the heap inside rises as it fills
        var bags = new List<LitterBag>();
        for (int i = 0; i < Cans; i++)
        {
            var g = new GameObject("TrashCan_" + i); g.transform.SetParent(st, false); g.layer = Layer;
            var shell = CanShell(g.transform, mat);   // Poly Haven metal can (falls back to litter.fbx's can_shell)
            var fill = MeshPart("can_fill", g.transform, mat, false);
            var bagGr = g.AddUdonSharpComponent<LitterBag>();
            var fl = fill.transform; int upAx = 0; float best = 0;
            for (int k = 0; k < 3; k++) { var e = Vector3.zero; e[k] = 1; float d = Mathf.Abs(Vector3.Dot(fl.localRotation * e, Vector3.up)); if (d > best) { best = d; upAx = k; } }
            var full = fl.localScale; var empty = full; empty[upAx] = full[upAx] * 0.03f;
            bagGr.manager = mgr; bagGr.body = fl; bagGr.fullScale = full; bagGr.emptyScale = empty; bagGr.mouthRadius = 0.165f;
            fl.localScale = empty;
            // the can (top kept below the mouth, so falling trash meets the mouth trigger first) and the mouth trigger
            var bc = g.AddComponent<BoxCollider>(); bc.center = new Vector3(0, -0.27f, 0); bc.size = new Vector3(0.33f, 0.38f, 0.33f);
            var mouth = new GameObject("Mouth"); mouth.transform.SetParent(g.transform, false); mouth.layer = Layer;
            var mc = mouth.AddComponent<BoxCollider>(); mc.isTrigger = true; mc.size = new Vector3(0.32f, 0.12f, 0.32f); mc.center = new Vector3(0, -0.02f, 0);
            var mm = mouth.AddUdonSharpComponent<LitterBagMouth>(); mm.bag = bagGr; UdonSharpEditorUtility.CopyProxyToUdon(mm);
            var rb = g.AddComponent<Rigidbody>(); rb.mass = 1.5f; rb.interpolation = RigidbodyInterpolation.Interpolate;
            var pk = g.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = "Trash can";
            g.AddComponent<VRCObjectSync>();
            var pos = station + across * (-0.6f + i * 0.5f) + fwd * 0.2f;
            g.transform.rotation = Quaternion.identity; g.transform.position = pos;
            Physics.SyncTransforms();
            var lowest = shell.GetComponent<MeshRenderer>().bounds.min.y;
            g.transform.position = pos + Vector3.up * (pos.y - lowest + 0.01f);
            UdonSharpEditorUtility.CopyProxyToUdon(bagGr);
            bags.Add(bagGr);
        }

        mgr.chunks = chunks.ToArray(); mgr.bags = bags.ToArray(); mgr.perChunk = PerChunk; mgr.litterMask = 1 << Layer;
        UdonSharpEditorUtility.CopyProxyToUdon(mgr);

        int tris = 0; foreach (var ch in chunks) foreach (var t in ch.items) tris += t.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3;
        Debug.Log($"[Litter] {id} pieces in {Chunks} chunks ({spots.Count} spots found, {onTrail} within 6 m of a trail, {tris} tris), {Cans} trash cans at {station - new Vector3(c.x, station.y, c.y)} from camp (free spot {found})");
    }
}

[InitializeOnLoad]
static class LitterHook
{
    static LitterHook()
    {
        EditorSceneManager.sceneSaving += (scene, path) =>
        {
            if (!CampsiteAuto.On) return;   // edit in place: saving never rebuilds (Cor 12-03)
            if (!path.Replace('\\', '/').EndsWith("Campsite/TestForestVRC.unity")) return;
            if (GameObject.Find("LitterKit") != null || GameObject.Find("Woodcutting") == null) return;
            if (System.Environment.GetCommandLineArgs().Contains("-noLitter")) return;   // for A/B frame-time tests
            LitterSetup.Place();
        };
    }
}
