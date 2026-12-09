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

// Round 7 digging (Cor 12-03: "put a mound of dirt under each hanging bucket? and with the shovel, if you shovel it
// (colliding into it and dumping the dirt several times, use this for uncovering the key too, but no mound for that one)
// it'll uncover a metal box with a cassette and a note inside? leave the note blank ... hang a bucket on the side of the
// non-lake and non-road cabins as well, with mounds and boxes under them"; later: "make sure the boxes are closed, and
// it just takes 'using' to open"; "does the mound get smaller, and the key one get indented land?").
// Edits the open scene in place after R7Lore (does not need R7Lore to run again; if R7Lore ever runs again, run this
// after it). Idempotent: LoreKit/DigSites and LoreKit/CabinBuckets are deleted and built again the same way
// (deterministic); the fairy ring's pit (LoreKit/FairyRing/R7DigPit) likewise; components are got-or-added. Does not save.
//  1 a DigSite (U#, synced scoop count) per dig: load the shovel inside the zone, dump the load outside it = one scoop;
//    4 scoops dig it out. FireShovel.sites lists every site (all FireShovels in the scene).
//  2 a soil mound (made-here mesh, the fire bucket's soil material, collider on Environment so the shovel digs into it)
//    on the ground under each tree bucket (LoreKit/TreeBuckets/HungBucket_NN), shrinking each scoop; under it a closed
//    olive metal box (made-here mesh) that shows through as the mound sinks; a dark soil patch grows round it
//  3 the box: Use on its lid opens it (DigBox -> DigSite.OpenBox, synced, stays open); inside an empty "CassetteSlot"
//    transform and a blank folded paper "Note" (pickup: VRCObjectSync, HeldGhost, on the PickupGroundWatch list)
//  4 a copy of a tree bucket on a nail on a side wall of every cabin that is not the lake cabin and stands more than
//    15 m from any road, with a mound + box under it. The wall is probed with 30 rays (temporary MeshColliders on the
//    building's visible parts during the probe): round logs and plank gaps pass (15 cm about the median depth, two
//    misses allowed), glass, windows and the door do not; where no wall will do, the bucket hangs on a short post
//  5 the fairy ring: FairyDig replaced by a DigSite with no mound: each scoop makes a deeper, wider pit (a bowl drawn
//    before the terrain + a depth-only disc over its mouth that hides the terrain there + a soil rim); the key lies on
//    the pit's floor on the last scoop (held still there by DigLoot until it is first picked up)
public static class R7Dig
{
    const int PickupLayer = 13, EnvLayer = 11, Scoops = 4;
    const string Gen = "Assets/Lore/Generated/", CfGen = "Assets/CampfireTent/Generated/", ScriptDir = "Assets/Lore/Scripts/";
    const string FadeShader = "Campsite/Prop Fade", MaskShader = "Campsite/Dig Mask";
    const float Proximity = 4f;
    // tree bucket model facts (R7Lore)
    const float BucketRim = 0.349f, OuterR = 0.172f, PivotY = 0.3255f;
    // the box (metres): length along x, width along z, body height, lid, walls, floor, how far it sits in the ground
    const float BL = 0.32f, BW = 0.18f, BH = 0.12f, LidH = 0.025f, Wall = 0.008f, Floor = 0.02f, Sink = 0.008f;
    const float NoteW = 0.10f, NoteL = 0.14f;
    // the fairy ring's pit at the first and the last scoop: top radius, depth
    const float PitR0 = 0.2f, PitD0 = 0.07f, PitR1 = 0.34f, PitD1 = 0.24f;
    const int PitQueue = 1880, MaskQueue = 1890, PitLootQueue = 1885;   // Campsite/Terrain AO draws at 1900
    const float CabinRoadMin = 15f;
    static readonly string[] NotCabins = { "PierCabin", "Outhouse", "InfoKiosk" };

    static readonly List<string> log = new List<string>();
    static readonly List<DigSite> sites = new List<DigSite>();
    static readonly List<HeldGhost> ghosts = new List<HeldGhost>();
    static readonly List<Vector3> clearAt = new List<Vector3>();
    static FireManager mgr; static Terrain terr; static Transform kitT;
    static Mesh mMound, mPit, mRim, mMask, mBody, mLid, mNote, mDisc;
    static Material matSoil, matHole, matPit, matMask, matBox, matPaper, matBrassPit;
    static AudioClip clipOpen;

    [MenuItem("Campsite/Patches/R7Dig (dig sites: mounds, boxes, cabin buckets, fairy ring pit)")]
    static void Menu() { Apply(); }

    public static string Apply()
    {
        log.Clear(); sites.Clear(); ghosts.Clear(); clearAt.Clear();
        ProgramAssetsCheck();
        terr = Terrain.activeTerrain; if (terr == null) terr = Object.FindObjectOfType<Terrain>();
        var kit = FindPath("LoreKit");
        if (terr == null || kit == null) return Done("WARNING no terrain or no LoreKit (run R7Lore first): nothing done");
        kitT = kit.transform;
        if (!LoadAssets()) return Done("missing assets: nothing placed");
        mgr = Object.FindObjectOfType<FireManager>(true);
        if (mgr == null) log.Add("WARNING no FireManager: no dirt puffs or dig sound at the sites");
        var root = Fresh(kitT, "DigSites");
        Physics.SyncTransforms();
        Step("tree mounds", () => TreeMounds(root));
        Step("cabin buckets", () => CabinBuckets(root));
        Step("fairy ring", Ring);
        Step("clear plants", ClearPlants);
        Step("shovels", Shovels);
        Step("held ghosts", Ghosts);
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        return Done(null);
    }

    static string Done(string last)
    {
        if (last != null) log.Add(last);
        string s = "[R7Dig] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static void Step(string what, System.Action a)
    {
        try { a(); Physics.SyncTransforms(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); }
    }

    static void ProgramAssetsCheck()
    {
        foreach (var n in new[] { "DigSite", "DigBox", "DigLoot" })
            if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(ScriptDir + n + ".asset") == null)
                log.Add("WARNING no program asset " + ScriptDir + n + ".asset (make it and compile before this patch)");
    }

    // ================================================================================================================
    // helpers
    // ================================================================================================================
    static GameObject FindPath(string path)
    {
        var parts = path.Split('/');
        foreach (var r in EditorSceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (r.name != parts[0]) continue;
            var t = r.transform;
            for (int i = 1; i < parts.Length && t != null; i++) t = t.Find(parts[i]);
            if (t != null) return t.gameObject;
        }
        return null;
    }

    static Transform Fresh(Transform parent, string name)
    {
        for (int i = parent.childCount - 1; i >= 0; i--) if (parent.GetChild(i).name == name) Object.DestroyImmediate(parent.GetChild(i).gameObject);
        var t = new GameObject(name).transform; t.SetParent(parent, false);
        return t;
    }

    static GameObject Model(Transform parent, string name, Mesh mesh, Vector3 pos, Quaternion rot, Vector3 scale, ShadowCastingMode shadows, Material mat)
    {
        var g = new GameObject(name); g.layer = parent.gameObject.layer;
        g.transform.SetParent(parent, false); g.transform.localPosition = pos; g.transform.localRotation = rot; g.transform.localScale = scale;
        g.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = g.AddComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = shadows; r.receiveShadows = true;
        return g;
    }

    static float Hash01(float x, float z, int salt)
    {
        float h = Mathf.Sin(x * 12.9898f + z * 78.233f + salt * 37.719f) * 43758.5453f;
        return h - Mathf.Floor(h);
    }

    static float G(float x, float z) => terr.SampleHeight(new Vector3(x, 0, z)) + terr.transform.position.y;
    static float G(Vector3 p) => G(p.x, p.z);

    static Vector3 Normal(Vector3 p)
    {
        var td = terr.terrainData; var tp = terr.transform.position;
        return td.GetInterpolatedNormal((p.x - tp.x) / td.size.x, (p.z - tp.z) / td.size.z);
    }

    static Vector3 Flat(Vector3 v) { v.y = 0; return v.normalized; }

    static bool Under(Transform t, Transform root) { for (var p = t; p != null; p = p.parent) if (p == root) return true; return false; }

    // something standing: not the terrain, not ground cover (cleared round the sites), not our own lore pieces
    static bool Solid(Collider c)
    {
        if (c == null || c is TerrainCollider) return false;
        if (Under(c.transform, kitT)) return false;
        for (var p = c.transform; p != null; p = p.parent)
            if (p.parent == null && (p.name == "ForestFloor" || p.name == "GroundCoverTall" || p.name == "CarpetPatches")) return false;
        return true;
    }

    // the box's footprint (and a little round it) is free of anything standing
    static bool BoxClear(Vector3 c, Vector3 fwd)
    {
        float gy = G(c);
        return !Physics.OverlapBox(new Vector3(c.x, gy + 0.1f, c.z), new Vector3(BL * 0.5f + 0.04f, 0.08f, BW * 0.5f + 0.04f), Quaternion.LookRotation(fwd), ~(1 << PickupLayer), QueryTriggerInteraction.Ignore).Any(Solid);
    }

    // ================================================================================================================
    // assets: made-here meshes and materials (Assets/Lore/Generated)
    // ================================================================================================================
    static Material MatAsset(string name, string shader)
    {
        string path = Gen + name + ".mat";
        var sh = Shader.Find(shader);
        if (sh == null) { log.Add($"WARNING shader {shader} not found: {name} uses {FadeShader}"); sh = Shader.Find(FadeShader); }
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        if (m.shader != sh) m.shader = sh;
        return m;
    }

    static Material Fade(string name, Texture alb, Texture nrm, Color tint, float metal, float smooth, int queue = -1)
    {
        var m = MatAsset(name, FadeShader);
        m.SetTexture("_MainTex", alb); m.color = tint;
        if (nrm != null) { m.SetTexture("_BumpMap", nrm); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP"); }
        else { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
        m.SetFloat("_Metallic", metal); m.SetFloat("_Glossiness", smooth);
        m.DisableKeyword("_EMISSION"); m.SetColor("_EmissionColor", Color.black);
        m.enableInstancing = true; m.renderQueue = queue;
        EditorUtility.SetDirty(m);
        return m;
    }

    static bool LoadAssets()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Lore/Generated")) AssetDatabase.CreateFolder("Assets/Lore", "Generated");
        matSoil = AssetDatabase.LoadAssetAtPath<Material>(CfGen + "cf_bucket_dirt.mat");
        var steel = AssetDatabase.LoadAssetAtPath<Material>(CfGen + "cf_k_steel_dark.mat");
        matHole = AssetDatabase.LoadAssetAtPath<Material>(Gen + "lore_hole_dirt.mat");
        var brass = AssetDatabase.LoadAssetAtPath<Material>(Gen + "lore_brass.mat");
        mDisc = AssetDatabase.LoadAssetAtPath<Mesh>(CfGen + "cf_disc.asset");
        clipOpen = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Lore/Audio/lock_open.ogg");
        if (matSoil == null || matHole == null || mDisc == null) { log.Add("WARNING cf_bucket_dirt.mat, lore_hole_dirt.mat or cf_disc.asset missing"); return false; }
        var soilTex = matSoil.GetTexture("_MainTex"); var soilNrm = matSoil.GetTexture("_BumpMap");
        // the pit's walls: the hole soil, drawn before the terrain
        matPit = Fade("lore_pit_soil", soilTex, soilNrm, new Color(0.34f, 0.29f, 0.26f), 0f, 0.05f, PitQueue);
        matMask = MatAsset("lore_dig_mask", MaskShader); matMask.renderQueue = MaskQueue; matMask.enableInstancing = true; EditorUtility.SetDirty(matMask);
        // an olive painted steel box (the fire kit's dark steel texture, tinted)
        matBox = Fade("lore_dig_box", steel != null ? steel.GetTexture("_MainTex") : null, null, new Color(0.34f, 0.37f, 0.24f), 0.45f, 0.32f);
        matPaper = Fade("lore_note_paper", null, null, new Color(0.92f, 0.9f, 0.84f), 0f, 0.07f);
        // the key's brass, drawn before the pit's mask so it shows at the pit's bottom
        if (brass != null)
        {
            matBrassPit = AssetDatabase.LoadAssetAtPath<Material>(Gen + "lore_brass_pit.mat");
            if (matBrassPit == null) { matBrassPit = new Material(brass); AssetDatabase.CreateAsset(matBrassPit, Gen + "lore_brass_pit.mat"); }
            else matBrassPit.CopyPropertiesFromMaterial(brass);
            matBrassPit.renderQueue = PitLootQueue; EditorUtility.SetDirty(matBrassPit);
        }
        mMound = MeshAsset("lore_dig_mound", BuildMound);
        mPit = MeshAsset("lore_dig_pit", BuildPit);
        mRim = MeshAsset("lore_dig_rim", BuildRim);
        mMask = MeshAsset("lore_dig_mask", BuildMask);
        mBody = MeshAsset("lore_dig_box_body", BuildBody);
        mLid = MeshAsset("lore_dig_box_lid", BuildLid);
        mNote = MeshAsset("lore_note_paper", BuildNote);
        AssetDatabase.SaveAssets();
        return true;
    }

    static Mesh MeshAsset(string name, System.Action<MB> build)
    {
        string path = Gen + name + ".asset";
        var m = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        bool isNew = m == null;
        if (isNew) m = new Mesh();
        var b = new MB(); build(b); b.To(m); m.name = name;
        if (isNew) AssetDatabase.CreateAsset(m, path); else EditorUtility.SetDirty(m);
        return m;
    }

    // a small mesh builder: triangles are wound to face `hint`; smooth (shared) or flat (per face) normals
    class MB
    {
        public readonly List<Vector3> v = new List<Vector3>(); public readonly List<Vector2> uv = new List<Vector2>(); public readonly List<int> t = new List<int>();
        public bool flat;
        public int V(Vector3 p, Vector2 u) { v.Add(p); uv.Add(u); return v.Count - 1; }
        public void Tri(int a, int b, int c, Vector3 hint)
        {
            var n = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
            if (Vector3.Dot(n, hint) < 0) { int k = b; b = c; c = k; }
            t.Add(a); t.Add(b); t.Add(c);
        }
        public void Quad(int a, int b, int c, int d, Vector3 hint) { Tri(a, b, c, hint); Tri(a, c, d, hint); }
        // a flat face (its own 4 vertices): centre, outward normal, half extents along u and v, uv tiles per metre
        public void Face(Vector3 c, Vector3 n, Vector3 u, Vector3 w, float hu, float hw, float tile = 3f)
        {
            int a = V(c - u * hu - w * hw, new Vector2(-hu, -hw) * tile), b = V(c - u * hu + w * hw, new Vector2(-hu, hw) * tile);
            int cc = V(c + u * hu + w * hw, new Vector2(hu, hw) * tile), d = V(c + u * hu - w * hw, new Vector2(hu, -hw) * tile);
            Quad(a, b, cc, d, n);
        }
        // an axis-aligned box's faces, outward (or inward), leaving out the top and/or the bottom
        public void Box(Vector3 min, Vector3 max, bool inward = false, bool top = true, bool bottom = true)
        {
            var c = (min + max) * 0.5f; var h = (max - min) * 0.5f; float s = inward ? -1f : 1f;
            Face(c + Vector3.right * h.x, Vector3.right * s, Vector3.forward, Vector3.up, h.z, h.y);
            Face(c - Vector3.right * h.x, -Vector3.right * s, Vector3.forward, Vector3.up, h.z, h.y);
            Face(c + Vector3.forward * h.z, Vector3.forward * s, Vector3.right, Vector3.up, h.x, h.y);
            Face(c - Vector3.forward * h.z, -Vector3.forward * s, Vector3.right, Vector3.up, h.x, h.y);
            if (top) Face(c + Vector3.up * h.y, Vector3.up * s, Vector3.right, Vector3.forward, h.x, h.z);
            if (bottom) Face(c - Vector3.up * h.y, -Vector3.up * s, Vector3.right, Vector3.forward, h.x, h.z);
        }
        public void To(Mesh m)
        {
            m.Clear();
            m.indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
        }
    }

    // a soil mound: 1 m across (radius 0.5), 1 high at the top, a lumpy dome, a skirt sinking 0.3 under its edge
    static void BuildMound(MB b)
    {
        const int S = 28, R = 9;
        int c = b.V(new Vector3(0, 1, 0), new Vector2(0.5f, 0.5f));
        var rings = new int[R + 1, S];
        for (int j = 1; j <= R + 1; j++)
            for (int i = 0; i < S; i++)
            {
                float a = i * Mathf.PI * 2f / S, ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                float rr, y;
                if (j <= R)
                {
                    float f = j / (float)R; rr = 0.5f * f;
                    y = j == R ? 0f : Mathf.Pow(1f - f * f, 1.3f) + (Mathf.PerlinNoise(ca * 1.7f + 3.1f + f, sa * 1.7f + 5.3f + f) - 0.5f) * 0.14f * f * f;
                    rr *= 1f + (Mathf.PerlinNoise(ca * 1.3f + 7f, sa * 1.3f + 1f) - 0.5f) * 0.12f;
                }
                else { rr = 0.53f; y = -0.3f; }
                var p = new Vector3(ca * rr, y, sa * rr);
                rings[j - 1, i] = b.V(p, new Vector2(p.x + 0.5f, p.z + 0.5f));
            }
        for (int i = 0; i < S; i++) b.Tri(c, rings[0, i], rings[0, (i + 1) % S], Vector3.up);
        for (int j = 0; j < R; j++)
            for (int i = 0; i < S; i++)
            {
                int i2 = (i + 1) % S; var o = b.v[rings[j, i]]; var hint = j < R - 1 ? Vector3.up : new Vector3(o.x, 0.3f, o.z);
                b.Quad(rings[j, i], rings[j + 1, i], rings[j + 1, i2], rings[j, i2], hint);
            }
    }

    // a dug pit, facing in: top radius 1 at y 0 (a clean edge: the mask disc covers it), depth 1, floor radius 0.65
    static void BuildPit(MB b)
    {
        const int S = 24, T = 6;
        var g = new int[T + 1, S + 1];
        for (int k = 0; k <= T; k++)
            for (int i = 0; i <= S; i++)
            {
                float t = k / (float)T, a = i * Mathf.PI * 2f / S, ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                float r = 1f - 0.35f * Mathf.Pow(t, 1.5f) + (Mathf.PerlinNoise(ca * 1.5f + 2f + t * 2f, sa * 1.5f + 9f) - 0.5f) * 0.16f * 4f * t * (1f - t);
                g[k, i] = b.V(new Vector3(ca * r, -t, sa * r), new Vector2(i / (float)S * 5f, t * 1.6f));
            }
        for (int k = 0; k < T; k++)
            for (int i = 0; i < S; i++)
            {
                var p = b.v[g[k, i]];
                b.Quad(g[k, i], g[k + 1, i], g[k + 1, i + 1], g[k, i + 1], new Vector3(-p.x, 0.15f, -p.z));
            }
        // the floor, its own vertices (planar uv)
        int c = b.V(new Vector3(0, -1, 0), new Vector2(0.5f, 0.5f));
        var f = new int[S];
        for (int i = 0; i < S; i++) { var p = b.v[g[T, i]]; f[i] = b.V(p, new Vector2(p.x * 0.6f + 0.5f, p.z * 0.6f + 0.5f)); }
        for (int i = 0; i < S; i++) b.Tri(c, f[i], f[(i + 1) % S], Vector3.up);
    }

    // the soil thrown up round the pit's mouth: a lumpy ring, radius 0.9 to 1.55, 1 high, its edges under the ground
    static void BuildRim(MB b)
    {
        const int S = 32;
        float[] rs = { 0.9f, 0.98f, 1.1f, 1.28f, 1.55f }, ys = { -0.6f, 0.55f, 1f, 0.5f, -0.5f };
        var g = new int[rs.Length, S];
        for (int k = 0; k < rs.Length; k++)
            for (int i = 0; i < S; i++)
            {
                float a = i * Mathf.PI * 2f / S, ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                float lump = 0.55f + 0.9f * Mathf.PerlinNoise(ca * 1.8f + 4f, sa * 1.8f + 2f);
                float y = ys[k] > 0 ? ys[k] * lump : ys[k];
                float r = rs[k] + (k > 1 ? (Mathf.PerlinNoise(ca * 2.2f + 8f, sa * 2.2f) - 0.5f) * 0.18f : 0f);
                var p = new Vector3(ca * r, y, sa * r);
                g[k, i] = b.V(p, new Vector2(p.x * 0.5f + 0.5f, p.z * 0.5f + 0.5f));
            }
        for (int k = 0; k < rs.Length - 1; k++)
            for (int i = 0; i < S; i++) b.Quad(g[k, i], g[k + 1, i], g[k + 1, (i + 1) % S], g[k, (i + 1) % S], Vector3.up);
    }

    static void BuildMask(MB b)
    {
        const int S = 32;
        int c = b.V(Vector3.zero, new Vector2(0.5f, 0.5f));
        var r = new int[S];
        for (int i = 0; i < S; i++) { float a = i * Mathf.PI * 2f / S; r[i] = b.V(new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)), Vector2.zero); }
        for (int i = 0; i < S; i++) b.Tri(c, r[i], r[(i + 1) % S], Vector3.up);
    }

    // the box body, origin at its bottom middle: an open steel box, walls 8 mm, a 2 cm floor, a latch plate on the front
    // (+z) and a grip on each end
    static void BuildBody(MB b)
    {
        float hx = BL * 0.5f, hz = BW * 0.5f;
        b.Box(new Vector3(-hx, 0, -hz), new Vector3(hx, BH, hz), false, top: false, bottom: true);
        b.Box(new Vector3(-hx + Wall, Floor, -hz + Wall), new Vector3(hx - Wall, BH, hz - Wall), true, top: false, bottom: true);
        // the wall tops
        b.Face(new Vector3(0, BH, hz - Wall * 0.5f), Vector3.up, Vector3.right, Vector3.forward, hx, Wall * 0.5f);
        b.Face(new Vector3(0, BH, -hz + Wall * 0.5f), Vector3.up, Vector3.right, Vector3.forward, hx, Wall * 0.5f);
        b.Face(new Vector3(hx - Wall * 0.5f, BH, 0), Vector3.up, Vector3.right, Vector3.forward, Wall * 0.5f, hz - Wall);
        b.Face(new Vector3(-hx + Wall * 0.5f, BH, 0), Vector3.up, Vector3.right, Vector3.forward, Wall * 0.5f, hz - Wall);
        b.Box(new Vector3(-0.02f, BH - 0.045f, hz), new Vector3(0.02f, BH - 0.006f, hz + 0.007f), false, true, true);
        b.Box(new Vector3(hx, BH - 0.04f, -0.04f), new Vector3(hx + 0.012f, BH - 0.026f, 0.04f));
        b.Box(new Vector3(-hx - 0.012f, BH - 0.04f, -0.04f), new Vector3(-hx, BH - 0.026f, 0.04f));
    }

    // the lid, origin on its hinge line (the back top edge of the body, 4 mm behind it): a slab overlapping the body by
    // 4 mm all round, a carrying handle on top, the hinge knuckle along the back
    static void BuildLid(MB b)
    {
        float hx = BL * 0.5f + 0.004f, d = BW + 0.008f;
        b.Box(new Vector3(-hx, 0, 0), new Vector3(hx, LidH, d));
        float mz = d * 0.5f;
        b.Box(new Vector3(-0.055f, LidH, mz - 0.007f), new Vector3(-0.045f, LidH + 0.014f, mz + 0.007f));
        b.Box(new Vector3(0.045f, LidH, mz - 0.007f), new Vector3(0.055f, LidH + 0.014f, mz + 0.007f));
        b.Box(new Vector3(-0.055f, LidH + 0.014f, mz - 0.007f), new Vector3(0.055f, LidH + 0.022f, mz + 0.007f));
        b.Box(new Vector3(-hx + 0.02f, -0.006f, -0.006f), new Vector3(hx - 0.02f, 0.008f, 0.004f));
    }

    // a sheet of paper folded once and opened again: 10 x 14 cm, a soft ridge along the fold, both sides (uv 0..1 on the
    // top side, ready for a texture with writing)
    static void BuildNote(MB b)
    {
        float hw = NoteW * 0.5f, hl = NoteL * 0.5f;
        float[] zs = { -hl, -hl * 0.5f, 0f, hl * 0.5f, hl }, ys = { 0.0015f, 0.0005f, 0.004f, 0.0005f, 0.002f };
        for (int side = 0; side < 2; side++)
        {
            var hint = side == 0 ? Vector3.up : Vector3.down; float off = side == 0 ? 0.0004f : 0f;
            var g = new int[zs.Length, 2];
            for (int k = 0; k < zs.Length; k++)
                for (int i = 0; i < 2; i++)
                {
                    float x = i == 0 ? -hw : hw;
                    g[k, i] = b.V(new Vector3(x, ys[k] + off, zs[k]), new Vector2(side == 0 ? i : 1 - i, (zs[k] + hl) / NoteL));
                }
            for (int k = 0; k < zs.Length - 1; k++) b.Quad(g[k, 0], g[k + 1, 0], g[k + 1, 1], g[k, 1], hint);
        }
    }

    // ================================================================================================================
    // a mound site with the box under it
    // ================================================================================================================
    static DigSite MoundSite(Transform root, string name, Vector3 c, Vector3 dir)
    {
        float gy = G(c);
        var up = Vector3.Slerp(Vector3.up, Normal(c), 0.75f).normalized;
        var fwd = Vector3.ProjectOnPlane(dir, up).normalized;
        var site = new GameObject(name).transform; site.SetParent(root, false);
        site.SetPositionAndRotation(new Vector3(c.x, gy, c.z), Quaternion.LookRotation(fwd, up));
        float h1 = Hash01(c.x, c.z, 3), h2 = Hash01(c.x, c.z, 5), h3 = Hash01(c.x, c.z, 7);
        // the mound: 0.92-1.0 m across, 22-25 cm high (the closed box, 14.5 cm, stays under it), its skirt 6-7 cm into the ground; a collider the shovel digs into
        float W = 0.92f + 0.08f * h1, H = 0.22f + 0.03f * h2;
        var full = new Vector3(W, H, W);
        var mound = Model(site, "mound", mMound, new Vector3(0, -0.012f, 0), Quaternion.Euler(0, h3 * 360f, 0), full, ShadowCastingMode.On, matSoil);
        mound.layer = EnvLayer;
        mound.AddComponent<MeshCollider>().sharedMesh = mMound;
        // the dug patch round the box (dark soil), growing from the first scoop
        var hole = Model(site, "hole", mDisc, new Vector3(0, 0.006f, 0), Quaternion.Euler(0, h2 * 360f, 0), new Vector3(0.45f, 1f, 0.45f), ShadowCastingMode.Off, matHole);
        hole.SetActive(false);
        Box(site, out var db, out var solid, out var contents, out var note);
        var ds = site.gameObject.AddUdonSharpComponent<DigSite>();
        ds.manager = mgr; ds.radius = 0.62f; ds.below = 0.5f; ds.above = 1.5f; ds.scoopsNeeded = Scoops;
        ds.shrink = new[] { mound.transform }; ds.shrinkFrom = new[] { full }; ds.shrinkTo = new[] { new Vector3(W * 0.5f, H * 0.12f, W * 0.5f) };
        ds.grow = new[] { hole.transform }; ds.growFrom = new[] { new Vector3(0.45f, 1f, 0.45f) }; ds.growTo = new[] { new Vector3(0.82f, 1f, 0.82f) };
        ds.reveal = new[] { solid }; ds.box = db; ds.contents = contents;
        UdonSharpEditorUtility.CopyProxyToUdon(ds); EditorUtility.SetDirty(ds);
        db.site = ds; UdonSharpEditorUtility.CopyProxyToUdon(db); EditorUtility.SetDirty(db);
        // cull the small site (mound, patch, box) at a distance; the note is a pickup and stays out of it
        var rs = new List<Renderer>();
        foreach (var r in site.GetComponentsInChildren<Renderer>(true)) if (!Under(r.transform, note.transform)) rs.Add(r);
        var lg = site.gameObject.AddComponent<LODGroup>();
        lg.SetLODs(new[] { new LOD(0.012f, rs.ToArray()) }); lg.fadeMode = LODFadeMode.None; lg.RecalculateBounds();
        sites.Add(ds); clearAt.Add(site.position);
        return ds;
    }

    // the closed metal box: body, lid (DigBox on its hinge), walls that turn solid once dug out, the contents (hidden
    // until it is opened): an empty CassetteSlot and the blank Note pickup
    static void Box(Transform site, out DigBox db, out GameObject solid, out GameObject contents, out HeldGhost note)
    {
        var box = new GameObject("MetalBox").transform; box.SetParent(site, false); box.localPosition = new Vector3(0, -Sink, 0);
        Model(box, "body", mBody, Vector3.zero, Quaternion.identity, Vector3.one, ShadowCastingMode.On, matBox);
        var sg = new GameObject("solid"); sg.layer = EnvLayer; sg.transform.SetParent(box, false); solid = sg;
        void Col(Vector3 c, Vector3 s) { var bc = sg.AddComponent<BoxCollider>(); bc.center = c; bc.size = s; }
        Col(new Vector3(0, Floor * 0.5f, 0), new Vector3(BL, Floor, BW));
        Col(new Vector3(0, BH * 0.5f, BW * 0.5f - Wall * 0.5f), new Vector3(BL, BH, Wall));
        Col(new Vector3(0, BH * 0.5f, -BW * 0.5f + Wall * 0.5f), new Vector3(BL, BH, Wall));
        Col(new Vector3(BL * 0.5f - Wall * 0.5f, BH * 0.5f, 0), new Vector3(Wall, BH, BW));
        Col(new Vector3(-BL * 0.5f + Wall * 0.5f, BH * 0.5f, 0), new Vector3(Wall, BH, BW));
        solid.SetActive(false);
        // the lid on its hinge (the back top edge); its collider is what Use/Interact hits
        var hinge = new GameObject("lid").transform; hinge.SetParent(box, false); hinge.localPosition = new Vector3(0, BH, -BW * 0.5f - 0.004f);
        Model(hinge, "mesh", mLid, Vector3.zero, Quaternion.identity, Vector3.one, ShadowCastingMode.On, matBox);
        var lc = hinge.gameObject.AddComponent<BoxCollider>();
        lc.center = new Vector3(0, LidH * 0.5f + 0.01f, BW * 0.5f + 0.004f); lc.size = new Vector3(BL + 0.05f, LidH + 0.05f, BW + 0.05f);
        lc.enabled = false;
        var snd = box.gameObject.AddComponent<AudioSource>();
        snd.playOnAwake = false; snd.loop = false; snd.spatialBlend = 1f; snd.rolloffMode = AudioRolloffMode.Linear; snd.minDistance = 1f; snd.maxDistance = 10f; snd.dopplerLevel = 0f; snd.volume = 1f;
        db = hinge.gameObject.AddUdonSharpComponent<DigBox>();
        db.lidCollider = lc; db.openAngle = -108f; db.sound = snd; db.openClip = clipOpen;
        var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(db);
        if (ub != null) { ub.interactText = "Open"; ub.proximity = 2.5f; EditorUtility.SetDirty(ub); }
        // contents, on the inside floor: the cassette's place on the left, the note on the right
        contents = new GameObject("Contents"); contents.transform.SetParent(box, false); contents.transform.localPosition = new Vector3(0, Floor, 0);
        var slot = new GameObject("CassetteSlot").transform; slot.SetParent(contents.transform, false); slot.localPosition = new Vector3(-0.072f, 0.001f, 0f);
        var ng = new GameObject("Note"); ng.layer = PickupLayer; ng.transform.SetParent(contents.transform, false);
        ng.transform.localPosition = new Vector3(0.075f, 0.002f, 0.002f); ng.transform.localRotation = Quaternion.Euler(0, 4f, 0);
        var paper = Model(ng.transform, "paper", mNote, Vector3.zero, Quaternion.identity, Vector3.one, ShadowCastingMode.Off, matPaper);
        paper.layer = PickupLayer;
        var nbc = ng.AddComponent<BoxCollider>(); nbc.center = new Vector3(0, 0.0025f, 0); nbc.size = new Vector3(NoteW, 0.005f, NoteL);
        var rb = ng.AddComponent<Rigidbody>(); rb.mass = 0.02f; rb.drag = 1.5f; rb.angularDrag = 1.5f; rb.interpolation = RigidbodyInterpolation.Interpolate;
        var pk = ng.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = "Note"; pk.UseText = ""; pk.proximity = Proximity;
        ng.AddComponent<VRCObjectSync>();
        note = ng.AddUdonSharpComponent<HeldGhost>(); note.solid = new Collider[] { nbc };
        ghosts.Add(note);
        contents.SetActive(false);
    }

    // ================================================================================================================
    // 2 mounds under the tree buckets
    // ================================================================================================================
    static void TreeMounds(Transform root)
    {
        var tb = kitT.Find("TreeBuckets");
        if (tb == null) { log.Add("2 WARNING no LoreKit/TreeBuckets: no tree mounds"); return; }
        int made = 0, pushed = 0; var notes = new List<string>();
        foreach (Transform hb in tb)
        {
            if (!hb.name.StartsWith("HungBucket_")) continue;
            var dir = Flat(hb.forward);
            // the bark under the nail: the nail's inner end is 2 cm in it
            var nail = hb.Find("nail");
            var bark = nail != null ? nail.position - nail.up * nail.lossyScale.y + dir * 0.02f : hb.position - dir * (OuterR + 0.015f);
            bark.y = 0;
            Vector3 spot = Vector3.zero; bool ok = false;
            for (float o = 0.47f; o <= 1.1f && !ok; o += 0.08f)
            {
                var c = bark + dir * o;
                if (CampsiteLayout.TrailDist(c.x, c.z) < 0.9f) break;
                if (BoxClear(c, dir)) { spot = c; ok = true; if (o > 0.5f) pushed++; }
            }
            if (!ok) { notes.Add(hb.name + ": no clear ground under it"); continue; }
            MoundSite(root, "Dig_" + hb.name, spot, dir);
            made++;
        }
        log.Add($"2 mounds + boxes under the tree buckets: {made} ({pushed} moved out past a root or rock){(notes.Count > 0 ? "; " + string.Join("; ", notes) : "")}");
    }

    // ================================================================================================================
    // 4 buckets on the cabins away from the roads (and the lake)
    // ================================================================================================================
    static bool SkipPart(Transform t, Transform g)
    {
        for (var p = t; p != null && p != g; p = p.parent)
            if (p.name == "R6Furnishings" || p.name == "R6Deck" || p.name == "R6Step" || p.name == "Supply" || p.name == "R7Buckets" || p.name == "R7Lock") return true;
        return false;
    }

    // metres from the nearest road edge; the road lines and Edge() answer ~96-99 when nothing is within ~20 m
    static float RoadDist(float x, float z)
    {
        float m = CampsiteRoads.Edge(x, z);
        foreach (var r in CampsiteRoads.Roads) m = Mathf.Min(m, r.line.Dist(x, z) - r.half);
        return m;
    }
    static string RoadText(float d) => d >= 90f ? "over 20 m from a road" : $"{d:F0} m from a road";

    static Mesh cubeMesh;
    static Material matPost;

    static void CabinBuckets(Transform root)
    {
        var bk = FindPath("BuildingsKit"); var tb = kitT.Find("TreeBuckets");
        Transform proto = null;
        if (tb != null) foreach (Transform t in tb) if (t.name.StartsWith("HungBucket_") && t.Find("nail") != null) { proto = t; break; }
        if (bk == null || proto == null) { log.Add("4 WARNING no BuildingsKit or no tree bucket to copy: no cabin buckets"); return; }
        cubeMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        matPost = AssetDatabase.LoadAssetAtPath<Material>(CfGen + "cf_k_bucket.mat"); if (matPost == null) matPost = matSoil;
        var box = Fresh(kitT, "CabinBuckets");
        var hung = new List<string>(); var near = new List<string>(); var failed = new List<string>();
        foreach (Transform g in bk.transform)
        {
            if (NotCabins.Contains(g.name)) continue;
            // the building's own visible parts (an inactive or disabled renderer reports empty bounds at the origin)
            var rs = g.GetComponentsInChildren<Renderer>(false).Where(r => r.enabled && !SkipPart(r.transform, g) && r.GetComponentInParent<CabinDoor>() == null
                                                                           && r.bounds.size.sqrMagnitude > 1e-4f && Flat2(r.bounds.center - g.position) < 25f).ToList();
            if (rs.Count == 0) { failed.Add(g.name + ": no visible parts"); continue; }
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
            float road = RoadDist(b.center.x, b.center.z);
            if (road <= CabinRoadMin) { near.Add($"{g.name} {road:F0} m"); continue; }
            // temporary mesh colliders on every visible part without a collider, so the rays see the whole wall
            var temp = new List<Component>();
            try
            {
                foreach (var r in rs)
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null || r.GetComponent<Collider>() != null) continue;
                    var mc = r.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; temp.Add(mc);
                }
                Physics.SyncTransforms();
                if (HangOnCabin(g, b, rs, proto, box, root, out string where)) hung.Add($"{g.name} ({RoadText(road)}; {where})");
                else failed.Add($"{g.name} ({RoadText(road)}): {where}");
            }
            finally { foreach (var c in temp) if (c != null) Object.DestroyImmediate(c); Physics.SyncTransforms(); }
        }
        log.Add($"4 cabin buckets: {hung.Count} hung with a mound + box under each: {string.Join(", ", hung)}" +
                $"; next to a road (<= {CabinRoadMin} m, skipped): {(near.Count > 0 ? string.Join(", ", near) : "none")}; not cabins: {string.Join(", ", NotCabins)}" +
                (failed.Count > 0 ? "; NOT HUNG: " + string.Join("; ", failed) : ""));
    }

    static float Flat2(Vector3 v) => new Vector2(v.x, v.z).magnitude;

    static bool FirstHit(Vector3 o, Vector3 d, float dist, out RaycastHit hit)
    {
        foreach (var h in Physics.RaycastAll(o, d, dist, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
        { if (!Solid(h.collider)) continue; hit = h; return true; }
        hit = default; return false;
    }

    // a hit on window glass (a part, or a sub-mesh of one, whose material is glass): it does not count as wall
    static bool Glass(RaycastHit h)
    {
        var r = h.collider.GetComponent<Renderer>(); if (r == null) return false;
        var mats = r.sharedMaterials; int s = -1;
        var mc = h.collider as MeshCollider;
        if (mc != null && mc.sharedMesh != null && mc.sharedMesh.subMeshCount > 1 && h.triangleIndex >= 0)
            for (int i = 0; i < mc.sharedMesh.subMeshCount; i++) { var sd = mc.sharedMesh.GetSubMesh(i); if (h.triangleIndex * 3 >= sd.indexStart && h.triangleIndex * 3 < sd.indexStart + sd.indexCount) { s = i; break; } }
        bool G1(Material m) => m != null && (m.name.ToLowerInvariant().Contains("glass") || m.name.ToLowerInvariant().Contains("window"));
        if (s >= 0) return s < mats.Length && G1(mats[s]);
        return mats.Length == 1 && G1(mats[0]) || r.name.ToLowerInvariant().Contains("glass");
    }

    static float Median(List<float> xs) { var s = xs.OrderBy(x => x).ToList(); return s.Count == 0 ? 0f : s[s.Count / 2]; }

    static bool HangOnCabin(Transform g, Bounds b, List<Renderer> parts, Transform proto, Transform holderBox, Transform siteRoot, out string where)
    {
        where = "";
        bool Mine(Collider x) => x != null && Under(x.transform, g) && !SkipPart(x.transform, g) && x.GetComponentInParent<CabinDoor>() == null;
        var door = g.GetComponentInChildren<CabinDoor>(true);
        var c = b.center;
        var normals = new List<Vector3>(); var names = new List<string>();
        Vector3 doorPos = c;
        if (door != null)
        {
            var dbc = door.GetComponent<BoxCollider>(); doorPos = dbc != null ? door.transform.TransformPoint(dbc.center) : door.transform.position;
            var dd = Flat(doorPos - c);
            var side = Vector3.Cross(Vector3.up, dd).normalized;
            normals.Add(side); normals.Add(-side); normals.Add(-dd); names.Add("side"); names.Add("side"); names.Add("back");
        }
        else { var inst = g.childCount > 0 ? g.GetChild(0) : g; foreach (var v in new[] { inst.right, -inst.right, -inst.forward, inst.forward }) { normals.Add(Flat(v)); names.Add("side"); } }
        var bail = proto.Find("bucket/bail"); var bmf = bail != null ? bail.GetComponent<MeshFilter>() : null;
        float reachIn = (bmf != null && bmf.sharedMesh != null ? bmf.sharedMesh.bounds.max.y : 0.224f) - 0.008f;
        float sinPhi = Mathf.Clamp((OuterR + 0.003f) / reachIn, 0.574f, 0.951f), cosPhi = Mathf.Sqrt(1f - sinPhi * sinPhi);
        float ext = b.extents.magnitude + 2f;
        int tried = 0; var whys = new Dictionary<string, int>();
        void Why(string w) { whys[w] = whys.TryGetValue(w, out var k) ? k + 1 : 1; }
        for (int ni = 0; ni < normals.Count; ni++)
        {
            var n = normals[ni]; var t = Vector3.Cross(Vector3.up, n).normalized;
            float halfT = Mathf.Abs(t.x) * b.extents.x + Mathf.Abs(t.z) * b.extents.z;
            var offs = new List<float> { 0f };
            for (float o = 0.3f; o <= halfT - 0.35f; o += 0.3f) { offs.Add(o); offs.Add(-o); }
            foreach (float o in offs)
            {
                var P = c + t * o; P.y = 0;
                if (door != null && Flat2(P - doorPos) < 1.3f) { Why("near the door"); continue; }
                // the wall here: the first of the building's surfaces facing out, 0.8-2.4 m over the ground outside
                float gOut = G(P + n * (Mathf.Abs(n.x) * b.extents.x + Mathf.Abs(n.z) * b.extents.z + 1f));
                RaycastHit w0 = default; bool found = false;
                for (float hy = 0.8f; hy <= 2.41f && !found; hy += 0.2f)
                    if (FirstHit(new Vector3(P.x, gOut + hy, P.z) + n * ext, -n, ext * 2f, out var h) && Mine(h.collider) && !Glass(h) && Vector3.Dot(h.normal, n) > 0.4f) { w0 = h; found = true; }
                if (!found) { Why("no wall facing out"); continue; }
                float gf = G(w0.point + n * 0.3f);
                foreach (float hb in new[] { 2.0f, 1.9f, 1.8f, 1.7f, 1.6f })
                {
                    tried++;
                    float bottom = gf + hb, nailY = bottom + PivotY + reachIn * cosPhi - 0.0045f;
                    // 5 x 6 rays over the bucket's back and the nail: round logs and plank gaps allowed (15 cm about the
                    // median), at most two misses or deep hits (a window, a gap)
                    var ds = new List<float>(); int bad = 0; float dNail = float.NaN;
                    foreach (float hy in new[] { bottom + 0.03f, bottom + 0.15f, bottom + 0.27f, nailY - 0.04f, nailY, nailY + 0.05f })
                        foreach (float l in new[] { -0.2f, -0.1f, 0f, 0.1f, 0.2f })
                        {
                            if (FirstHit(new Vector3(P.x, hy, P.z) + t * l + n * ext, -n, ext * 2f, out var h) && Mine(h.collider) && !Glass(h) && Vector3.Dot(h.normal, n) > 0.2f)
                            { float d = Vector3.Dot(h.point - c, n); ds.Add(d); if (l == 0f && hy == nailY) dNail = d; }
                            else bad++;
                        }
                    if (bad > 2) { Why("window, edge or gap"); continue; }
                    float med = Median(ds);
                    var inl = ds.Where(d => Mathf.Abs(d - med) <= 0.15f).ToList();
                    if (ds.Count - inl.Count + bad > 2) { Why("window or recess"); continue; }
                    float dMax = inl.Max();
                    if (float.IsNaN(dNail) || Mathf.Abs(dNail - med) > 0.15f) dNail = med;
                    var wallPt = new Vector3(c.x, 0, c.z) + n * dMax + t * o;
                    if (TryHang(g.name, wallPt, n, bottom, dMax - dNail, reachIn, sinPhi, cosPhi, proto, holderBox, siteRoot, out string why))
                    { where = $"{names[ni]} wall, bucket bottom {hb:F1} m up, {o:+0.0;-0.0} m along it, wall relief {inl.Max() - inl.Min():F2} m"; return true; }
                    Why(why);
                }
            }
        }
        // no wall will do: a short post beside a side wall, the bucket on its nail
        for (int ni = 0; ni < normals.Count; ni++)
        {
            var n = normals[ni]; var t = Vector3.Cross(Vector3.up, n).normalized;
            float halfN = Mathf.Abs(n.x) * b.extents.x + Mathf.Abs(n.z) * b.extents.z;
            float halfT = Mathf.Abs(t.x) * b.extents.x + Mathf.Abs(t.z) * b.extents.z;
            foreach (float o in new[] { 0f, 0.6f, -0.6f, 1.2f, -1.2f })
            {
                if (Mathf.Abs(o) > halfT) continue;
                foreach (float out_ in new[] { 0.5f, 0.8f, 1.1f })
                {
                    var pc = new Vector3(c.x, 0, c.z) + t * o + n * (halfN + out_);
                    if (door != null && Flat2(pc - doorPos) < 1.5f) continue;
                    float gp = G(pc);
                    if (CampsiteLayout.TrailDist(pc.x, pc.z) < 1.2f) continue;
                    if (FirstHit(new Vector3(pc.x, gp + 2.6f, pc.z), Vector3.down, 3f, out _)) continue;   // eaves, deck, steps over or under it
                    if (Physics.OverlapBox(new Vector3(pc.x, gp + 1.4f, pc.z), new Vector3(0.12f, 1.25f, 0.12f), Quaternion.LookRotation(n), ~(1 << PickupLayer), QueryTriggerInteraction.Ignore).Any(Solid)) continue;
                    // the post: 10 cm square, 2.7 m out of the ground, 30 cm in it
                    var post = Model(holderBox, "Post_" + g.name, cubeMesh, Vector3.zero, Quaternion.identity, Vector3.one, ShadowCastingMode.On, matPost);
                    post.transform.SetPositionAndRotation(new Vector3(pc.x, gp + 1.2f, pc.z), Quaternion.LookRotation(n));
                    post.transform.localScale = new Vector3(0.1f, 3.0f, 0.1f);
                    post.layer = EnvLayer; post.AddComponent<BoxCollider>();
                    GameObjectUtility.SetStaticEditorFlags(post, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);
                    Physics.SyncTransforms();
                    var face = pc + n * 0.05f; face.y = 0;
                    if (TryHang(g.name, face, n, gp + 1.9f, 0f, reachIn, sinPhi, cosPhi, proto, holderBox, siteRoot, out string why, post.GetComponent<Collider>()))
                    { where = $"on a post {out_:F1} m off the {names[ni]} wall (no wall spot: {string.Join(", ", whys.Select(kv => kv.Key + " x" + kv.Value))})"; return true; }
                    Object.DestroyImmediate(post); Why("post: " + why);
                }
            }
        }
        where = $"{tried} wall spots tried: {string.Join(", ", whys.Select(kv => kv.Key + " x" + kv.Value))}";
        return false;
    }

    // hang a copy of a tree bucket with its back 1.5 cm off the surface at wallPt (facing n), its bottom at `bottom`; the
    // nail goes `nailIn` metres deeper than that surface at its height; a mound + box on open ground in front
    static bool TryHang(string name, Vector3 wallPt, Vector3 n, float bottom, float nailIn, float reachIn, float sinPhi, float cosPhi,
                        Transform proto, Transform holderBox, Transform siteRoot, out string why, Collider ignore = null)
    {
        why = "";
        var holderPos = wallPt + n * (OuterR + 0.015f); holderPos.y = bottom;
        var rot = Quaternion.LookRotation(n, Vector3.up);
        if (Physics.OverlapBox(holderPos + Vector3.up * (BucketRim * 0.5f + 0.17f), new Vector3(OuterR + 0.03f, BucketRim * 0.5f + 0.15f, OuterR), rot, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore).Any(x => Solid(x) && x != ignore))
        { why = "something in the bucket's way"; return false; }
        Vector3 mc = Vector3.zero; bool mOk = false;
        for (float mo = 0.5f; mo <= 1.0f && !mOk; mo += 0.1f)
        {
            var q = wallPt + n * mo;
            if (CampsiteLayout.TrailDist(q.x, q.z) < 0.9f) break;
            if (FirstHit(new Vector3(q.x, G(q) + 1.2f, q.z), Vector3.down, 3f, out _)) continue;   // something built or standing there
            if (!BoxClear(q, n)) continue;
            mc = q; mOk = true;
        }
        if (!mOk) { why = "no open ground for the mound"; return false; }
        var copy = Object.Instantiate(proto.gameObject, holderBox); copy.name = "CabinBucket_" + name;
        copy.transform.SetPositionAndRotation(holderPos, rot);
        float phi = Mathf.Asin(sinPhi) * Mathf.Rad2Deg;
        foreach (var bn in new[] { "bucket/bail", "bucket/bail_lod1" }) { var bt = copy.transform.Find(bn); if (bt != null) bt.localRotation = Quaternion.Euler(-phi, 0, 0); }
        var nail = copy.transform.Find("nail");
        if (nail != null)
        {
            float wallZ = -(OuterR + 0.015f) - Mathf.Max(0f, nailIn);
            float inner = wallZ - 0.02f, outer = -reachIn * sinPhi + 0.018f;
            nail.localRotation = Quaternion.Euler(90f, 0, 0);
            nail.localPosition = new Vector3(0, PivotY + reachIn * cosPhi - 0.0045f, (inner + outer) * 0.5f);
            nail.localScale = new Vector3(0.009f, (outer - inner) * 0.5f, 0.009f);
        }
        var lg = copy.GetComponent<LODGroup>(); if (lg != null) lg.RecalculateBounds();
        MoundSite(siteRoot, "Dig_CabinBucket_" + name, mc, n);
        return true;
    }
    // ================================================================================================================
    // 5 the fairy ring: no mound, a pit that deepens each scoop, the key on its floor
    // ================================================================================================================
    static void Ring()
    {
        var ring = kitT.Find("FairyRing");
        if (ring == null) { log.Add("5 WARNING no LoreKit/FairyRing"); return; }
        var fd = ring.GetComponent<FairyDig>();
        bool hadFd = fd != null;
        if (fd != null) UdonSharpEditorUtility.DestroyImmediate(fd);
        var oldHole = ring.Find("hole"); if (oldHole != null) oldHole.gameObject.SetActive(false);
        var pile = ring.Find("pile"); var key = ring.Find("CabinKey");
        var centre = ring.position;
        // the pit's mouth just over the highest ground under it (the mask must sit over the terrain all round)
        float top = G(centre);
        for (int i = 0; i < 16; i++) { float a = i * Mathf.PI / 8f; top = Mathf.Max(top, G(centre.x + Mathf.Cos(a) * (PitR1 + 0.04f), centre.z + Mathf.Sin(a) * (PitR1 + 0.04f))); }
        top += 0.003f;
        var pit = Fresh(ring, "R7DigPit"); pit.position = new Vector3(centre.x, top, centre.z); pit.rotation = Quaternion.identity;
        var bowl = Model(pit, "bowl", mPit, Vector3.zero, Quaternion.identity, new Vector3(PitR0, PitD0, PitR0), ShadowCastingMode.Off, matPit);
        var mask = Model(pit, "mask", mMask, Vector3.zero, Quaternion.identity, new Vector3(PitR0 * 0.985f, 1f, PitR0 * 0.985f), ShadowCastingMode.Off, matMask);
        mask.GetComponent<MeshRenderer>().receiveShadows = false;
        mask.GetComponent<MeshRenderer>().lightProbeUsage = LightProbeUsage.Off; mask.GetComponent<MeshRenderer>().reflectionProbeUsage = ReflectionProbeUsage.Off;
        var rim = Model(pit, "rim", mRim, Vector3.zero, Quaternion.Euler(0, 23f, 0), new Vector3(PitR0, 0.035f, PitR0), ShadowCastingMode.On, matSoil);
        // a floor the key rests on (under the terrain: the ground watch then leaves it where it lies)
        var floor = new GameObject("floor"); floor.layer = EnvLayer; floor.transform.SetParent(pit, false); floor.transform.localPosition = new Vector3(0, -PitD1 - 0.01f, 0);
        var fbc = floor.AddComponent<BoxCollider>(); fbc.size = new Vector3(0.42f, 0.02f, 0.42f);
        foreach (var go in new[] { bowl, mask, rim, floor }) go.SetActive(false);
        // the spoil pile: out of the pit's way, beside it, growing each scoop
        var pileFull = new Vector3(0.62f, 0.15f, 0.62f);
        if (pile != null)
        {
            var pp = centre + ring.rotation * new Vector3(0.82f, 0, 0.26f);
            pile.position = new Vector3(pp.x, G(pp) - 0.01f, pp.z);
            pile.localScale = pileFull * 0.35f; pile.gameObject.SetActive(false);
        }
        // the key on the pit's floor, held still there until first picked up
        if (key != null)
        {
            var km = key.GetComponentInChildren<MeshFilter>(true);
            float minY = km != null && km.sharedMesh != null ? km.sharedMesh.bounds.min.y * km.transform.localScale.y : 0f;
            key.SetPositionAndRotation(new Vector3(centre.x + 0.02f, top - PitD1 + 0.004f - minY, centre.z - 0.01f), Quaternion.Euler(0, 70f, 0));
            if (km != null && matBrassPit != null) km.GetComponent<MeshRenderer>().sharedMaterial = matBrassPit;
            var rb = key.GetComponent<Rigidbody>(); if (rb != null) rb.isKinematic = true;
            var loot = key.GetComponent<DigLoot>(); if (loot == null) loot = key.gameObject.AddUdonSharpComponent<DigLoot>();
            loot.home = key.position; loot.homeReach = 0.06f;
            UdonSharpEditorUtility.CopyProxyToUdon(loot); EditorUtility.SetDirty(loot);
            key.gameObject.SetActive(false);
        }
        else log.Add("5 WARNING no CabinKey in the ring");
        var ds = ring.GetComponent<DigSite>(); if (ds == null) ds = ring.gameObject.AddUdonSharpComponent<DigSite>();
        ds.manager = mgr; ds.radius = 1.25f; ds.below = 0.6f; ds.above = 1.7f; ds.scoopsNeeded = Scoops;
        ds.shrink = new Transform[0]; ds.shrinkFrom = new Vector3[0]; ds.shrinkTo = new Vector3[0];
        var gr = new List<Transform> { bowl.transform, mask.transform, rim.transform }; var gf = new List<Vector3> { new Vector3(PitR0, PitD0, PitR0), new Vector3(PitR0 * 0.985f, 1f, PitR0 * 0.985f), new Vector3(PitR0, 0.035f, PitR0) };
        var gt = new List<Vector3> { new Vector3(PitR1, PitD1, PitR1), new Vector3(PitR1 * 0.985f, 1f, PitR1 * 0.985f), new Vector3(PitR1, 0.055f, PitR1) };
        if (pile != null) { gr.Add(pile); gf.Add(pileFull * 0.35f); gt.Add(pileFull); }
        ds.grow = gr.ToArray(); ds.growFrom = gf.ToArray(); ds.growTo = gt.ToArray();
        ds.reveal = key != null ? new[] { key.gameObject, floor } : new[] { floor };
        ds.box = null; ds.contents = null;
        UdonSharpEditorUtility.CopyProxyToUdon(ds); EditorUtility.SetDirty(ds);
        sites.Add(ds);
        log.Add($"5 fairy ring: {(hadFd ? "FairyDig replaced by" : "")} a DigSite ({Scoops} scoops, inside r 1.25 m, no mound); pit {PitR0 * 2:F2} m wide x {PitD0:F2} deep at the first scoop to {PitR1 * 2:F2} x {PitD1:F2} at the last, mouth {top - G(centre):F3} m over the middle's ground; spoil pile moved beside it; key on the pit floor (DigLoot, kinematic until picked up)");
    }

    // ================================================================================================================
    // plants under the mounds, the shovels, the held ghosts
    // ================================================================================================================
    static void ClearPlants()
    {
        int det = 0, objs = 0; var td = terr.terrainData; var tpos = terr.transform.position; int res = td.detailResolution;
        float sx = td.size.x / res, sz = td.size.z / res;
        foreach (var c in clearAt)
        {
            const float Rd = 0.7f;
            int x0 = Mathf.Clamp(Mathf.FloorToInt((c.x - Rd - tpos.x) / sx), 0, res - 1), x1 = Mathf.Clamp(Mathf.CeilToInt((c.x + Rd - tpos.x) / sx), 0, res - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((c.z - Rd - tpos.z) / sz), 0, res - 1), z1 = Mathf.Clamp(Mathf.CeilToInt((c.z + Rd - tpos.z) / sz), 0, res - 1);
            for (int L = 0; L < td.detailPrototypes.Length; L++)
            {
                var map = td.GetDetailLayer(x0, z0, x1 - x0 + 1, z1 - z0 + 1, L); bool ch = false;
                for (int j = 0; j <= z1 - z0; j++) for (int i = 0; i <= x1 - x0; i++)
                {
                    float wx = tpos.x + (x0 + i + 0.5f) * sx, wz = tpos.z + (z0 + j + 0.5f) * sz;
                    if (new Vector2(wx - c.x, wz - c.z).magnitude < Rd && map[j, i] != 0) { det += map[j, i]; map[j, i] = 0; ch = true; }
                }
                if (ch) td.SetDetailLayer(x0, z0, L, map);
            }
            foreach (var rootName in new[] { "ForestFloor", "GroundCoverTall", "CarpetPatches" })
            {
                var gg = GameObject.Find(rootName); if (gg == null) continue;
                var kill = new List<GameObject>();
                foreach (Transform t in gg.transform) { if (t.name.StartsWith("FloorCells")) continue; var q = t.position; if (new Vector2(q.x - c.x, q.z - c.z).magnitude < 0.8f) kill.Add(t.gameObject); }
                foreach (var k in kill) Object.DestroyImmediate(k); objs += kill.Count;
            }
        }
        EditorUtility.SetDirty(td);
        log.Add($"plants: {det} terrain detail instances and {objs} ground-cover pieces cleared under {clearAt.Count} mounds");
    }

    static void Shovels()
    {
        var all = Object.FindObjectsOfType<FireShovel>(true);
        foreach (var fs in all)
        {
            fs.sites = sites.ToArray(); fs.fairy = null;
            UdonSharpEditorUtility.CopyProxyToUdon(fs); EditorUtility.SetDirty(fs);
        }
        log.Add($"1 {sites.Count} dig sites ({Scoops} scoops each: load inside, dump outside) on {all.Length} shovel(s)");
    }

    static void Ghosts()
    {
        var watchGo = GameObject.Find(CampsiteInteract.WatchName);
        var watch = watchGo != null ? watchGo.GetComponent<HeldGhost>() : null;
        if (watch == null) { log.Add("held ghosts: WARNING no PickupGroundWatch"); return; }
        var terrainCol = watch.terrain;
        if (terrainCol == null) terrainCol = terr.GetComponent<TerrainCollider>();
        var list = (watch.all ?? new HeldGhost[0]).Where(h => h != null).ToList();
        int before = watch.all != null ? watch.all.Length : 0, added = 0;
        foreach (var hg in ghosts)
        {
            hg.terrain = terrainCol; hg.terrainMask = watch.terrainMask; hg.groundMask = watch.groundMask;
            UdonSharpEditorUtility.CopyProxyToUdon(hg); EditorUtility.SetDirty(hg);
            if (!list.Contains(hg)) { list.Add(hg); added++; }
        }
        watch.all = list.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch); EditorUtility.SetDirty(watch);
        log.Add($"3 notes: {ghosts.Count} blank notes (HeldGhost), watch list {before} -> {watch.all.Length} ({added} added, stale entries dropped)");
    }
}
