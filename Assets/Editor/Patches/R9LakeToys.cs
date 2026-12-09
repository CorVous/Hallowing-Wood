using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Round 34 #1 (Cor's VR test 12-04: "I need to have something in the water for people to discover ... scatter a bunch
// of toys in the water"). 16 CC0 toys on the lake (models: Assets/LakeToys/Models, made by Tools~/make_lake_toys.py
// and make_lake_toy_textures.py from Cor's mirror; credits in Assets/LakeToys/CREDITS.md):
//   floating (9): rubber duck x3, beach ball x2, toy sailboat x2, wooden toy boat, ball. Each is a CampFloat like the
//     inner tube and the noodle (owner-only buoyancy from SwimPlayer's depth grid; no bob, drift, tilt or spin, so a
//     toy at rest in the water stops moving and stops sending). They start held still at the surface (DigLoot, as the
//     dig box loot): no physics and no network until first picked up and let go.
//   on the lake bed in wading water (7): sand pail x2, toy spade x2, tin rocket x2, watering can; partly sunk 1 cm in
//     the silt, held still by DigLoot until first picked up.
// Every toy: Pickup layer, Rigidbody, a box (balls: sphere) collider, VRCPickup, VRCObjectSync, HeldGhost (on the
// PickupGroundWatch list), DigLoot; Campsite/Prop Fade materials in Assets/LakeToys/Generated (normal map importer set
// in code). Spots (seeded, the same every run): inside the lake's real outline (CampsiteLayout.LakeE < 0.985, away
// from the river), SwimPlayer's depth grid 0.7-2.4 m for floaters and 0.3-0.85 m for the bed toys, 7 m apart, clear of
// every collider and of anything standing in or over the water (the dock and the pier have no colliders: their
// renderers' bounds are kept clear by 1.2 m).
// Idempotent: the scene root "LakeToys" holding toys means they were made; a run then only re-checks the ground watch
// list and the materials. Delete that root to place them again. Edits the open scene in place, does not save.
public static class R9LakeToys
{
    const string Dir = "Assets/LakeToys/Models/", Gen = "Assets/LakeToys/Generated/", FadeShader = "Campsite/Prop Fade", HolderName = "LakeToys";
    const int PickupLayer = 13, Seed = 3412;
    const float Spacing = 7f;

    class Kind
    {
        public string n, label; public float longest, ratio; public bool floats, ball, lie; public float draft, mass, gloss, metal;
        public int count; public Color col; public string tex, nrm; public int texMax;
        public Mesh mesh; public Quaternion rot; public Material mat;
    }

    static Kind K(string n, string label, float longest, float ratio, bool floats, float draft, int count, Color col, string tex, string nrm, int texMax,
                  float gloss, float metal, float mass, bool ball = false, bool lie = false) =>
        new Kind { n = n, label = label, longest = longest, ratio = ratio, floats = floats, draft = draft, count = count, col = col, tex = tex, nrm = nrm,
                   texMax = texMax, gloss = gloss, metal = metal, mass = mass, ball = ball, lie = lie };

    // longest side and height / longest from Tools~/laketoys_report.json
    static readonly Kind[] Kinds = {
        K("duck", "Rubber duck", 0.12f, 0.9517f, true, 0.035f, 3, Color.white, "lake_duck_albedo.png", "lake_duck_normal.png", 512, 0.55f, 0f, 0.05f),
        K("ball", "Beach ball", 0.40f, 1.0f, true, 0.07f, 2, Color.white, "lake_ball_albedo.png", null, 64, 0.45f, 0f, 0.15f, ball: true),
        K("sailboat", "Toy sailboat", 0.30f, 1.0f, true, 0.025f, 2, Color.white, "lake_sailboat_albedo.png", null, 256, 0.35f, 0f, 0.2f),
        K("woodboat", "Wooden toy boat", 0.35f, 0.1774f, true, 0.02f, 1, new Color(0.62f, 0.43f, 0.26f), null, null, 0, 0.3f, 0f, 0.25f),
        K("volleyball", "Ball", 0.21f, 0.9838f, true, 0.05f, 1, new Color(0.93f, 0.91f, 0.84f), null, null, 0, 0.3f, 0f, 0.27f, ball: true),
        K("bucket", "Sand pail", 0.18f, 1.0f, false, 0f, 2, new Color(0.86f, 0.16f, 0.12f), null, null, 0, 0.5f, 0f, 0.2f),
        K("spade", "Toy spade", 0.32f, 1.0f, false, 0f, 2, new Color(0.16f, 0.42f, 0.86f), null, null, 0, 0.5f, 0f, 0.15f, lie: true),
        K("rocket", "Tin rocket", 0.15f, 1.0f, false, 0f, 2, new Color(0.78f, 0.15f, 0.12f), null, null, 0, 0.6f, 0.4f, 0.1f, lie: true),
        K("can", "Watering can", 0.24f, 0.6975f, false, 0f, 1, new Color(0.22f, 0.58f, 0.30f), null, null, 0, 0.45f, 0.2f, 0.3f) };

    static List<string> log;

    [MenuItem("Campsite/Patches/R9LakeToys (r34: CC0 toys floating on and sunk in the lake)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        if (Shader.Find(FadeShader) == null) return "[R9LakeToys] shader " + FadeShader + " missing: nothing done";
        var swim = Object.FindObjectOfType<SwimPlayer>(true);
        if (swim == null) return "[R9LakeToys] no SwimPlayer in the scene (the lake's depth grid): nothing done";
        R9Place.Pull(swim);
        if (swim.depth == null || swim.gridW < 2) return "[R9LakeToys] SwimPlayer has no depth grid: nothing done";
        var watch = GameObject.Find(CampsiteInteract.WatchName)?.GetComponent<HeldGhost>();
        if (watch != null) R9Place.Pull(watch); else log.Add("WARNING no PickupGroundWatch: toys not on the ground watch");

        Assets();
        var ok = Kinds.Where(k => k.mesh != null && k.mat != null).ToList();
        log.Add("models: " + string.Join(", ", Kinds.Select(k => k.n + (k.mesh != null && k.mat != null ? "" : " MISSING"))));

        var scene = EditorSceneManager.GetActiveScene();
        var holder = scene.GetRootGameObjects().FirstOrDefault(r => r.name == HolderName);
        if (holder == null) holder = new GameObject(HolderName);
        var made = new List<GameObject>();
        if (holder.transform.childCount > 0) log.Add($"{HolderName} already holds {holder.transform.childCount} toys: not placed again (delete it to redo)");
        else made = Place(holder.transform, ok, swim, watch);

        // the ground watch: every toy's HeldGhost
        if (watch != null)
        {
            var list = (watch.all ?? new HeldGhost[0]).Where(h => h != null).ToList(); int before = list.Count;
            foreach (var h in holder.GetComponentsInChildren<HeldGhost>(true)) if (h != watch && !list.Contains(h)) list.Add(h);
            if (list.Count != before) { watch.all = list.ToArray(); R9Place.Push(watch); }
            log.Add($"PickupGroundWatch.all {before} -> {list.Count}");
        }
        log.Add($"totals: {holder.transform.childCount} lake toys; VRCPickup {Object.FindObjectsOfType<VRCPickup>(true).Length}, VRCObjectSync {Object.FindObjectsOfType<VRCObjectSync>(true).Length}");
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(scene);
        var s = "[R9LakeToys] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    // ================================================================================================================ assets
    static void Assets()
    {
        if (!AssetDatabase.IsValidFolder("Assets/LakeToys/Generated")) AssetDatabase.CreateFolder("Assets/LakeToys", "Generated");
        var sh = Shader.Find(FadeShader);
        foreach (var k in Kinds)
        {
            string fbx = Dir + "lake_" + k.n + ".fbx";
            if (AssetImporter.GetAtPath(fbx) == null) AssetDatabase.ImportAsset(fbx, ImportAssetOptions.ForceSynchronousImport);
            var mi = AssetImporter.GetAtPath(fbx) as ModelImporter;
            if (mi == null) { log.Add("WARNING no " + fbx); continue; }
            if (mi.materialImportMode != ModelImporterMaterialImportMode.None || mi.importAnimation || mi.animationType != ModelImporterAnimationType.None || mi.isReadable)
            { mi.materialImportMode = ModelImporterMaterialImportMode.None; mi.importAnimation = false; mi.animationType = ModelImporterAnimationType.None; mi.isReadable = false; mi.SaveAndReimport(); }
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            var mf = go != null ? go.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(m => m.sharedMesh != null) : null;
            if (mf == null) { log.Add("WARNING no mesh in " + fbx); continue; }
            k.mesh = mf.sharedMesh;
            k.rot = Quaternion.Inverse(go.transform.rotation) * mf.transform.rotation;
            string mp = Gen + "lake_" + k.n + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(mp);
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, mp); }
            m.shader = sh; m.enableInstancing = true; m.color = k.col;
            m.mainTexture = k.tex != null ? Tex(Dir + k.tex, false, k.texMax) : null;
            var nrm = k.nrm != null ? Tex(Dir + k.nrm, true, 256) : null;
            if (nrm != null) { m.SetTexture("_BumpMap", nrm); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP"); }
            else { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
            m.SetTexture("_MetallicGlossMap", null); m.DisableKeyword("_METALLICGLOSSMAP");
            m.SetFloat("_Glossiness", k.gloss); m.SetFloat("_Metallic", k.metal);
            m.SetTexture("_OcclusionMap", null); m.DisableKeyword("_PROPFADE_OCCLUSION"); m.DisableKeyword("_DETAIL_MULX2");
            EditorUtility.SetDirty(m);
            k.mat = m;
        }
    }

    // importer settings in code (normal maps as NormalMap; palettes unfiltered-ish: small, no blur across swatches)
    static Texture2D Tex(string path, bool normal, int max)
    {
        if (AssetImporter.GetAtPath(path) == null) AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) { log.Add("WARNING no texture " + path); return null; }
        bool dirty = false, palette = max <= 64;
        var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        if (ti.textureType != type) { ti.textureType = type; dirty = true; }
        if (!normal && !ti.sRGBTexture) { ti.sRGBTexture = true; dirty = true; }
        if (ti.maxTextureSize != max) { ti.maxTextureSize = max; dirty = true; }
        if (ti.mipmapEnabled == palette) { ti.mipmapEnabled = !palette; dirty = true; }
        var fm = palette ? FilterMode.Point : FilterMode.Bilinear;
        if (ti.filterMode != fm) { ti.filterMode = fm; dirty = true; }
        if (!palette && !ti.streamingMipmaps) { ti.streamingMipmaps = true; dirty = true; }
        if (ti.textureCompression != TextureImporterCompression.Compressed) { ti.textureCompression = TextureImporterCompression.Compressed; dirty = true; }
        if (dirty) ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Bounds MeshBounds(Mesh mesh, Quaternion rot)
    {
        var mb = mesh.bounds; Bounds b = default;
        for (int c = 0; c < 8; c++)
        {
            var p = rot * (mb.center + Vector3.Scale(mb.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1)));
            if (c == 0) b = new Bounds(p, Vector3.zero); else b.Encapsulate(p);
        }
        return b;
    }

    // ================================================================================================================ toys
    // one toy: the root's origin at the bottom centre, upright as modelled (the FBX's own turn unless its height is well
    // off the expected one: then the +-90 x turn that matches), real size
    static GameObject Toy(Kind k, Transform parent, string name, HeldGhost watch, SwimPlayer swim)
    {
        var g = new GameObject(name); g.layer = PickupLayer; g.transform.SetParent(parent, false);
        Quaternion best = k.rot; float err0 = Err(k, k.rot), bestErr = err0;
        if (err0 > 0.1f)
            foreach (var fix in new[] { Quaternion.Euler(-90, 0, 0), Quaternion.Euler(90, 0, 0) })
            { float e = Err(k, fix * k.rot); if (e < bestErr - 1e-4f) { bestErr = e; best = fix * k.rot; } }
        if (best != k.rot) log.Add($"note {k.n}: the FBX's own turn stands it {err0:F2} off; turned {Quaternion.Angle(best, k.rot):F0} deg");
        var mb = MeshBounds(k.mesh, best);
        float s = k.longest / Mathf.Max(mb.size.x, mb.size.y, mb.size.z);
        var model = new GameObject("model"); model.layer = PickupLayer; model.transform.SetParent(g.transform, false);
        model.transform.localRotation = best; model.transform.localScale = Vector3.one * s;
        model.transform.localPosition = -new Vector3(mb.center.x, mb.min.y, mb.center.z) * s;
        model.AddComponent<MeshFilter>().sharedMesh = k.mesh;
        var r = model.AddComponent<MeshRenderer>(); r.sharedMaterial = k.mat;
        r.shadowCastingMode = ShadowCastingMode.On; r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
        var size = mb.size * s; var centre = new Vector3(0f, size.y * 0.5f, 0f);
        Collider col;
        if (k.ball) { var sc = g.AddComponent<SphereCollider>(); sc.center = centre; sc.radius = Mathf.Max(size.x, size.y, size.z) * 0.5f; col = sc; }
        else { var bc = g.AddComponent<BoxCollider>(); bc.center = centre; bc.size = size; col = bc; }
        var rb = g.AddComponent<Rigidbody>(); rb.mass = k.mass; rb.drag = 0.1f; rb.angularDrag = 0.6f; rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative; rb.isKinematic = true; rb.useGravity = true;
        var pk = g.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = k.label; pk.UseText = ""; pk.proximity = 2f;
        pk.orientation = VRC.SDKBase.VRC_Pickup.PickupOrientation.Any;
        var os = g.AddComponent<VRCObjectSync>(); os.AllowCollisionOwnershipTransfer = false;
        var hg = g.AddUdonSharpComponent<HeldGhost>(); hg.solid = new[] { col };
        if (watch != null) { hg.terrain = watch.terrain; hg.terrainMask = watch.terrainMask; hg.groundMask = watch.groundMask; }
        R9Place.Push(hg);
        if (k.floats)
        {
            var f = g.AddUdonSharpComponent<CampFloat>();
            f.swim = swim;
            f.floatCenter = new Vector3(0f, k.draft, 0f);     // its waterline: the bottom sits `draft` under the surface
            f.halfThick = Mathf.Max(k.draft, 0.02f);
            f.outerRadius = k.longest * 0.5f;
            f.rideFree = 0f; f.rideSeated = 0f;
            f.band = 2f * f.halfThick + 0.1f;
            f.damping = 4f; f.waterDrag = 0.9f;
            f.bobAmp = 0f; f.bobPeriod = 3f; f.tiltDeg = 0f; f.spinDeg = 0f; f.driftAccel = 0f;   // at rest it stops (and stops sending)
            f.keepDepth = 0.3f; f.shorePush = 0.35f;
            f.righting = 10f; f.rightingDamp = 3f;
            f.keep = 0; f.levelAxis = Vector3.right;
            f.seatEnter = null; f.seatExit = null;
            if (watch != null) f.groundMask = watch.groundMask;
            R9Place.Push(f);
        }
        GameObjectUtility.SetStaticEditorFlags(g, 0); GameObjectUtility.SetStaticEditorFlags(model, 0);
        return g;
    }

    static float Err(Kind k, Quaternion q)
    {
        var b = MeshBounds(k.mesh, q); float l = Mathf.Max(b.size.x, b.size.y, b.size.z);
        return l < 1e-6f ? 9f : Mathf.Abs(b.size.y / l - k.ratio);
    }

    // ================================================================================================================ spots
    static List<GameObject> Place(Transform holder, List<Kind> kinds, SwimPlayer swim, HeldGhost watch)
    {
        var made = new List<GameObject>();
        float wl = swim.waterLevel;
        float x0 = swim.gridX, z0 = swim.gridZ, x1 = x0 + swim.cell * (swim.gridW - 1), z1 = z0 + swim.cell * (swim.gridH - 1);
        // things standing in or over the water with no collider (the dock, the pier): their renderer bounds, near the lake
        var standing = Object.FindObjectsOfType<MeshRenderer>(false)
            .Where(r => r.enabled && !r.transform.IsChildOf(holder))
            .Select(r => r.bounds)
            .Where(b => b.max.y > wl - 0.3f && b.min.y < wl + 3f && b.size.x < 40f && b.size.z < 40f
                        && b.max.x > x0 - 2 && b.min.x < x1 + 2 && b.max.z > z0 - 2 && b.min.z < z1 + 2)
            .ToList();
        log.Add($"lake: water {wl:F2}, grid {swim.gridW}x{swim.gridH} cells of {swim.cell} m, {standing.Count} renderers standing in/over the water kept clear");
        Physics.SyncTransforms();
        var rng = new System.Random(Seed);
        var taken = new List<Vector2>();
        int n = 0;
        foreach (var k in kinds)
            for (int c = 0; c < k.count; c++)
            {
                float dMin = k.floats ? 0.7f : 0.3f, dMax = k.floats ? 2.4f : 0.85f;
                Vector2 spot = default; float depth = 0f; bool found = false;
                for (int tries = 0; tries < 6000 && !found; tries++)
                {
                    float x = Mathf.Lerp(x0, x1, (float)rng.NextDouble()), z = Mathf.Lerp(z0, z1, (float)rng.NextDouble());
                    if (CampsiteLayout.LakeE(x, z) > 0.985f) continue;                                   // inside the lake's real outline
                    if (CampsiteLayout.River.Dist(x, z) < CampsiteLayout.RiverHalfWidth + 4f) continue;
                    float d = swim.DepthAt(new Vector3(x, wl, z));
                    if (d < dMin || d > dMax) continue;
                    // the depth must hold for the toy's whole footprint (no step under it)
                    float r0 = k.longest * 0.6f + 0.2f;
                    if (Mathf.Abs(swim.DepthAt(new Vector3(x + r0, wl, z)) - d) > 0.35f || Mathf.Abs(swim.DepthAt(new Vector3(x - r0, wl, z)) - d) > 0.35f
                        || Mathf.Abs(swim.DepthAt(new Vector3(x, wl, z + r0)) - d) > 0.35f || Mathf.Abs(swim.DepthAt(new Vector3(x, wl, z - r0)) - d) > 0.35f) continue;
                    var p2 = new Vector2(x, z);
                    if (taken.Any(t => (t - p2).sqrMagnitude < Spacing * Spacing)) continue;
                    // clear of colliders from the bed to 2.5 m over the water, and of renderers standing in the water
                    float bed = wl - d;
                    var hitCols = Physics.OverlapCapsule(new Vector3(x, bed + 0.35f, z), new Vector3(x, wl + 2.5f, z), 0.9f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore);
                    if (hitCols.Any(h => !(h is TerrainCollider))) continue;
                    var probe = new Bounds(new Vector3(x, wl + 1f, z), new Vector3(2.4f, 4f, 2.4f));
                    if (standing.Any(b => b.Intersects(probe))) continue;
                    spot = p2; depth = d; found = true;
                }
                n++;
                if (!found) { log.Add($"WARNING {k.n} {c + 1}: no free spot ({(k.floats ? "floating" : "bed")}, depth {dMin}-{dMax} m)"); continue; }
                taken.Add(spot);
                var g = Toy(k, holder, $"LakeToy {k.n} {c + 1}", watch, swim);
                float yaw = (float)rng.NextDouble() * 360f;
                if (k.floats)
                {
                    g.transform.SetPositionAndRotation(new Vector3(spot.x, wl - k.draft, spot.y), Quaternion.Euler(0f, yaw, 0f));
                }
                else
                {
                    var q = Quaternion.Euler(0f, yaw, 0f);
                    if (k.lie) q = q * Quaternion.Euler(90f, 0f, 0f);   // on its back: the long axis level, the thin side down (the spade blade flat)
                    g.transform.SetPositionAndRotation(new Vector3(spot.x, R9Place.TY(spot.x, spot.y) + 0.5f, spot.y), q);
                    R9Place.SeatOnTerrain(g.transform, 0.01f);
                }
                R9Place.Pin(g, 0.08f);
                made.Add(g);
                float under = wl - R9Place.TY(spot.x, spot.y);
                log.Add($"{g.name}: ({spot.x:F1}, {g.transform.position.y:F2}, {spot.y:F1}), water {depth:F2} m deep (terrain says {under:F2})" + (k.floats ? ", floating" : ", on the bed"));
            }
        log.Add($"placed {made.Count} of {n} toys");
        return made;
    }
}
