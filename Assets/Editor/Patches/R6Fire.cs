using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Components;

// Round 6 fire notes (Cor's VR test 12-02 21:32, #26-#32), applied in place to the open scene TestForestVRC.unity.
// Idempotent: run it again and it finds what it made and only fixes up fields. It does not save the scene.
//   #26 quarters split into kindling: a pool of 60 kindling pickups (Woodcutting/Kindling, inactive), a made-here wedge
//       mesh (3 variants, Assets/Campsite/Wood/kindling.asset), each quarter given the pool and its 3 wedge poses
//   #27 kitchen roll: the loose end (flap + pull-to-tear grab point) off; Use on the roll tears a sheet
//   #28 fire starters: a round sawdust-and-wax puck (made-here mesh), collider to match
//   #29 cardboard litter is fuel (kind 7)
//   #30 every fuel renderer wears Campsite/Fuel Char (a char copy of its material), driven by FireManager
//   #31 ash builds over a full fire (Campfire.ashStart / ashFull)
//   #32 red match heads; the drawer shows the matches left (the box model's own matches, one model each)
// New and changed fuel is appended to FireManager's arrays (nothing is removed or reordered).
public static class R6Fire
{
    const string Gen = "Assets/CampfireTent/Generated/";
    const string WoodDir = "Assets/Campsite/Wood/";
    const string CharTexPath = "Assets/CampfireTent/Textures/char_cracks_ms.png";
    const int PoolSize = 60;          // kindling pickups shared by all 64 quarters (3 per quarter: 20 quarters at once)
    const float CharScale = 8f;

    static List<string> log;
    static Shader charShader;
    static Texture2D charTex;
    static readonly Dictionary<Material, Material> charMats = new Dictionary<Material, Material>();

    // FireManager's fuel arrays as lists while we work
    static List<Transform> fuel; static List<int> kind, litterId; static List<WoodPiece> fw; static List<FireTinder> ft;
    static List<VRCPickup> fp; static List<Renderer> fr; static List<Color> fb; static List<float> wet;

    [MenuItem("Campsite/Patches/R6 Fire")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>(); charMats.Clear();
        var mgr = Object.FindObjectOfType<FireManager>(true);
        if (mgr == null) return "[R6Fire] no FireManager in the open scene: nothing done";
        charShader = Shader.Find("Campsite/Fuel Char");
        if (charShader == null) return "[R6Fire] shader Campsite/Fuel Char not found (Assets/CampfireTent/Shaders/FuelChar.shader not imported?): nothing done";
        charTex = CharTexture();

        int n0 = mgr.fuel.Length;
        fuel = mgr.fuel.ToList(); kind = mgr.fuelKind.ToList(); fw = mgr.fuelWood.ToList(); ft = mgr.fuelTinder.ToList();
        fp = mgr.fuelPickup.ToList(); fr = mgr.fuelRend.ToList(); fb = mgr.fuelBase.ToList(); wet = mgr.wetStart.ToList();
        litterId = Enumerable.Repeat(-1, n0).ToList();
        if (mgr.fuelLitter != null) for (int i = 0; i < mgr.fuelLitter.Length && i < n0; i++) litterId[i] = mgr.fuelLitter[i];

        Kindling(mgr);
        Cardboard(mgr);
        Starters();
        TowelRoll();
        Matches();
        Ash();
        int swapped = CharMaterials();

        mgr.fuel = fuel.ToArray(); mgr.fuelKind = kind.ToArray(); mgr.fuelWood = fw.ToArray(); mgr.fuelTinder = ft.ToArray();
        mgr.fuelPickup = fp.ToArray(); mgr.fuelRend = fr.ToArray(); mgr.fuelBase = fb.ToArray(); mgr.wetStart = wet.ToArray();
        mgr.fuelLitter = litterId.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(mgr);
        EditorUtility.SetDirty(mgr);
        log.Add($"fuel {n0} -> {fuel.Count} pieces, {swapped} renderers on Fuel Char ({charMats.Count} char materials)");

        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(mgr.gameObject.scene);
        return "[R6Fire] " + string.Join("; ", log);
    }

    // ---- shared helpers --------------------------------------------------------------------------------------------
    static Texture2D CharTexture()
    {
        var imp = AssetImporter.GetAtPath(CharTexPath) as TextureImporter;
        if (imp != null && (imp.sRGBTexture || imp.wrapMode != TextureWrapMode.Repeat || imp.maxTextureSize != 256))
        { imp.sRGBTexture = false; imp.wrapMode = TextureWrapMode.Repeat; imp.maxTextureSize = 256; imp.SaveAndReimport(); }
        var t = AssetDatabase.LoadAssetAtPath<Texture2D>(CharTexPath);
        if (t == null) log.Add("WARNING no " + CharTexPath + " (char pattern will be missing)");
        return t;
    }

    static int IndexOf(Transform t) => fuel.IndexOf(t);

    // the component, added if missing (GetComponent's editor "fake null" defeats ??)
    static T Get<T>(GameObject g) where T : Component { var c = g.GetComponent<T>(); return c != null ? c : g.AddComponent<T>(); }

    static int AddFuel(Transform t, int k, WoodPiece w, FireTinder tin, Renderer r, Color baseCol, float wetStart, int lid)
    {
        int i = IndexOf(t);
        if (i < 0)
        {
            fuel.Add(t); kind.Add(k); fw.Add(w); ft.Add(tin); fp.Add(t.GetComponent<VRCPickup>()); fr.Add(r); fb.Add(baseCol); wet.Add(wetStart); litterId.Add(lid);
            return fuel.Count - 1;
        }
        kind[i] = k; fw[i] = w; ft[i] = tin; fp[i] = t.GetComponent<VRCPickup>(); fr[i] = r; litterId[i] = lid;
        return i;
    }

    static void Folder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int s = path.LastIndexOf('/');
        Folder(path.Substring(0, s));
        AssetDatabase.CreateFolder(path.Substring(0, s), path.Substring(s + 1));
    }

    // a mesh saved as (or inside) an asset: the named one if it is there, else a new one added
    static Mesh MeshAsset(string path, string name)
    {
        var all = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().ToArray();
        var m = all.FirstOrDefault(x => x.name == name);
        if (m != null) { m.Clear(); return m; }
        m = new Mesh { name = name };
        if (AssetDatabase.LoadMainAssetAtPath(path) == null) AssetDatabase.CreateAsset(m, path);
        else AssetDatabase.AddObjectToAsset(m, path);
        return m;
    }

    static Material MatAsset(string path, Shader sh)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh;
        return m;
    }

    // the Fuel Char copy of a material (keeps its albedo, tiling, normal map, colour and smoothness)
    static Material CharOf(Material src)
    {
        if (src == null) return null;
        if (src.shader == charShader) return src;
        if (charMats.TryGetValue(src, out var have)) return have;
        var m = MatAsset(Gen + "char_" + src.name + ".mat", charShader);
        var tex = src.HasProperty("_MainTex") ? src.GetTexture("_MainTex") : null;
        m.SetTexture("_MainTex", tex);
        if (src.HasProperty("_MainTex")) { m.SetTextureScale("_MainTex", src.GetTextureScale("_MainTex")); m.SetTextureOffset("_MainTex", src.GetTextureOffset("_MainTex")); }
        var nor = src.HasProperty("_BumpMap") ? src.GetTexture("_BumpMap") : null;
        if (nor != null && src.IsKeywordEnabled("_NORMALMAP"))
        {
            m.SetTexture("_BumpMap", nor); m.SetFloat("_BumpScale", src.HasProperty("_BumpScale") ? src.GetFloat("_BumpScale") : 1f); m.EnableKeyword("_NORMALMAP");
        }
        else { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
        m.SetColor("_Color", src.HasProperty("_Color") ? src.GetColor("_Color") : Color.white);
        float gl = src.HasProperty("_Glossiness") ? src.GetFloat("_Glossiness") : 0.15f;
        if (src.IsKeywordEnabled("_METALLICGLOSSMAP") && src.HasProperty("_GlossMapScale")) gl = src.GetFloat("_GlossMapScale") * 0.5f;
        m.SetFloat("_Glossiness", gl);
        m.SetTexture("_CharTex", charTex); m.SetFloat("_CharScale", CharScale);
        m.SetFloat("_Char", 0f); m.SetFloat("_Ember", 0f); m.SetColor("_EmberColor", new Color(3.2f, 0.75f, 0.12f, 1f));
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return charMats[src] = m;
    }

    static int CharMaterials()
    {
        int n = 0;
        foreach (var r in fr.Distinct())
        {
            if (r == null) continue;
            var ms = r.sharedMaterials;
            bool changed = false;
            for (int k = 0; k < ms.Length; k++)
            {
                var c = CharOf(ms[k]);
                if (c != null && c != ms[k]) { ms[k] = c; changed = true; }
            }
            if (changed) { r.sharedMaterials = ms; EditorUtility.SetDirty(r); }
            if (ms.Length > 0 && ms.All(x => x != null && x.shader == charShader)) n++;
        }
        return n;
    }

    static void Proxy(UdonSharpBehaviour b) { UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b); }

    // quads and fans with the winding picked from an outward hint (Unity: the front face is clockwise)
    class MeshB
    {
        public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
        public readonly List<Vector2> uv = new List<Vector2>();
        public readonly List<int>[] sub;
        public MeshB(int subs) { sub = new List<int>[subs]; for (int i = 0; i < subs; i++) sub[i] = new List<int>(); }
        int V(Vector3 p, Vector3 nr, Vector2 t) { v.Add(p); n.Add(nr); uv.Add(t); return v.Count - 1; }
        // a triangle; normals: given per vertex (smooth) or null for flat
        public void Tri(int s, Vector3 a, Vector3 b, Vector3 c, Vector2 ta, Vector2 tb, Vector2 tc, Vector3 outward, Vector3[] nrm = null)
        {
            var f = Vector3.Cross(b - a, c - a);
            if (Vector3.Dot(f, outward) < 0) { var x = b; b = c; c = x; var y = tb; tb = tc; tc = y; if (nrm != null) { var z = nrm[1]; nrm[1] = nrm[2]; nrm[2] = z; } f = -f; }
            var fn = f.normalized;
            sub[s].Add(V(a, nrm != null ? nrm[0] : fn, ta)); sub[s].Add(V(b, nrm != null ? nrm[1] : fn, tb)); sub[s].Add(V(c, nrm != null ? nrm[2] : fn, tc));
        }
        public void Quad(int s, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ta, Vector2 tb, Vector2 tc, Vector2 td, Vector3 outward, Vector3[] nrm = null)
        {
            Tri(s, a, b, c, ta, tb, tc, outward, nrm != null ? new[] { nrm[0], nrm[1], nrm[2] } : null);
            Tri(s, a, c, d, ta, tc, td, outward, nrm != null ? new[] { nrm[0], nrm[2], nrm[3] } : null);
        }
        public void To(Mesh m)
        {
            m.Clear();
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv);
            m.subMeshCount = sub.Length;
            for (int i = 0; i < sub.Length; i++) m.SetTriangles(sub[i], i);
            m.RecalculateTangents(); m.RecalculateBounds();
            EditorUtility.SetDirty(m);
        }
    }

    // ---- #26 kindling --------------------------------------------------------------------------------------------
    // The firewood round (Assets/Campsite/Wood/firewood.fbx, tools/make_wood.py): its origin is one end, on the axis; the
    // quarters are 90 degree wedges around that axis. The pieces of a set all share the round's pose, so a quarter's
    // three kindling wedges are posed in the quarter's own space: along the axis, at the quarter's middle angle -30, 0, +30.
    static Vector3[] RootVerts(WoodPiece w)
    {
        var mf = w.GetComponentInChildren<MeshFilter>(true);
        if (mf == null || mf.sharedMesh == null) return new Vector3[0];
        var toRoot = w.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
        return mf.sharedMesh.vertices.Select(p => toRoot.MultiplyPoint3x4(p)).ToArray();
    }

    static void Kindling(FireManager mgr)
    {
        var all = Object.FindObjectsOfType<WoodPiece>(true);
        var quarters = all.Where(w => w.name.StartsWith("log_quarter_")).ToArray();
        var stick = all.FirstOrDefault(w => w.name.StartsWith("stick"));
        if (quarters.Length == 0 || stick == null) { log.Add("WARNING kindling: no quarters or no stick to copy from, skipped"); return; }
        // geometry of one set's quarters, in a quarter's own space
        var set = quarters[0].transform.parent;
        var q = new Vector3[4][];
        for (int k = 0; k < 4; k++)
        {
            var w = set != null ? set.GetComponentsInChildren<WoodPiece>(true).FirstOrDefault(x => x.name == "log_quarter_" + k) : null;
            q[k] = w != null ? RootVerts(w) : new Vector3[0];
            if (q[k].Length == 0) { log.Add("WARNING kindling: can't read log_quarter_" + k + "'s mesh, skipped"); return; }
        }
        var round = q.SelectMany(x => x).ToArray();
        Vector3 mean = round.Aggregate(Vector3.zero, (a, b) => a + b) / round.Length;
        Vector3 A = mean.normalized;
        float L = round.Max(p => Vector3.Dot(p, A));
        Vector3 Flat(Vector3 p) => p - A * Vector3.Dot(p, A);
        var radial = round.Select(p => Flat(p).magnitude).OrderBy(x => x).ToArray();
        float R = radial[(int)(radial.Length * 0.9f)];
        Vector3 c0 = Flat(q[0].Aggregate(Vector3.zero, (a, b) => a + b) / q[0].Length);
        Vector3 U = c0.normalized, V = Vector3.Cross(A, U);
        var frame = Quaternion.LookRotation(A, V);   // local z along the axis, local x toward quarter 0's middle
        var poses = new Quaternion[4][];
        for (int k = 0; k < 4; k++)
        {
            Vector3 ck = Flat(q[k].Aggregate(Vector3.zero, (a, b) => a + b) / q[k].Length);
            float th = Mathf.Atan2(Vector3.Dot(ck, V), Vector3.Dot(ck, U)) * Mathf.Rad2Deg;
            poses[k] = new[] { frame * Quaternion.Euler(0, 0, th - 30f), frame * Quaternion.Euler(0, 0, th), frame * Quaternion.Euler(0, 0, th + 30f) };
        }

        // the wedge meshes
        string mpath = WoodDir + "kindling.asset";
        var meshes = new Mesh[3];
        for (int vi = 0; vi < 3; vi++) { meshes[vi] = MeshAsset(mpath, "kindling_" + vi); KindlingMesh(vi, R, L).To(meshes[vi]); }

        // materials: the stick's bark and the quarter's end grain and split faces, as Fuel Char
        var qr = quarters[0].GetComponentInChildren<MeshRenderer>(true);
        var qm = qr.sharedMaterials;   // bark, end, split (CampsiteWood.MatsFor), maybe char copies already
        var mats = new[] { CharOf(qm[0]), CharOf(qm.Length > 1 ? qm[1] : qm[0]), CharOf(qm.Length > 2 ? qm[2] : qm[0]) };

        // the pool
        var wc = GameObject.Find("Woodcutting");
        Transform poolT = wc != null ? wc.transform.Find("Kindling") : null;
        if (poolT == null)
        {
            poolT = new GameObject("Kindling").transform;
            if (wc != null) poolT.SetParent(wc.transform, false);
        }
        var pileMark = GameObject.Find("CampWoodpile");
        Vector3 park = pileMark != null ? pileMark.transform.position + Vector3.up * 0.3f : quarters[0].transform.position;
        var stickPk = stick.GetComponent<VRCPickup>(); var stickGhost = stick.GetComponent<HeldGhost>(); var stickRb = stick.GetComponent<Rigidbody>();
        var pool = new List<WoodPiece>(); var ghosts = new List<HeldGhost>();
        int made = 0;
        for (int i = 0; i < PoolSize; i++)
        {
            string nm = "kindling_" + i;
            var t = poolT.Find(nm);
            GameObject g;
            if (t == null)
            {
                g = new GameObject(nm); g.transform.SetParent(poolT, false); made++;
                g.transform.SetPositionAndRotation(park + new Vector3(0.02f * (i % 10), 0.02f * (i / 10), 0f), Quaternion.Euler(0, 0, 90));
            }
            else g = t.gameObject;
            g.layer = stick.gameObject.layer;
            var meshT = g.transform.Find("mesh");
            if (meshT == null) { meshT = new GameObject("mesh").transform; meshT.SetParent(g.transform, false); }
            meshT.gameObject.layer = g.layer;
            meshT.localPosition = Vector3.zero; meshT.localRotation = Quaternion.identity; meshT.localScale = Vector3.one;
            var mf = Get<MeshFilter>(meshT.gameObject);
            mf.sharedMesh = meshes[i % 3];
            var mr = Get<MeshRenderer>(meshT.gameObject);
            mr.sharedMaterials = mats; mr.shadowCastingMode = ShadowCastingMode.On;
            var col = Get<MeshCollider>(g);
            col.sharedMesh = meshes[i % 3]; col.convex = true;
            var rb = Get<Rigidbody>(g);
            rb.mass = 0.35f; rb.drag = stickRb != null ? stickRb.drag : 0.05f; rb.angularDrag = stickRb != null ? stickRb.angularDrag : 0.3f;
            rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative; rb.isKinematic = true;
            var pk = g.GetComponent<VRCPickup>();
            if (pk == null) { pk = g.AddComponent<VRCPickup>(); if (stickPk != null) EditorUtility.CopySerialized(stickPk, pk); }
            pk.InteractionText = "Kindling";
            var wp = g.GetComponent<WoodPiece>();
            if (wp == null) wp = g.AddUdonSharpComponent<WoodPiece>();
            wp.choppable = false; wp.splitInto = new WoodPiece[0]; wp.kindling = new WoodPiece[0]; wp.restOffset = new Vector3[0]; wp.restRotation = new Quaternion[0];
            wp.fire = mgr;
            if (t == null) { wp.isLive = false; wp.isSplit = false; }
            Proxy(wp);
            var hg = g.GetComponent<HeldGhost>();
            if (hg == null) hg = g.AddUdonSharpComponent<HeldGhost>();
            hg.solid = new Collider[] { col };
            if (stickGhost != null) { hg.terrain = stickGhost.terrain; hg.terrainMask = stickGhost.terrainMask; hg.groundMask = stickGhost.groundMask; }
            Proxy(hg);
            if (t == null) g.SetActive(false);
            pool.Add(wp); ghosts.Add(hg);
            AddFuel(g.transform, 3, wp, null, mr, Color.white, 0.1f, -1);   // split from inside a log: dry
        }
        var poolArr = pool.ToArray();
        int nq = 0;
        foreach (var w in quarters)
        {
            int k = w.name[w.name.Length - 1] - '0';
            if (k < 0 || k > 3) continue;
            w.kindling = poolArr; w.restOffset = new[] { Vector3.zero, Vector3.zero, Vector3.zero }; w.restRotation = poses[k];
            Proxy(w); nq++;
        }
        // the fell-through watchdog checks the kindling too
        var watch = GameObject.Find("PickupGroundWatch")?.GetComponent<HeldGhost>();
        int added = 0;
        if (watch != null)
        {
            var list = (watch.all ?? new HeldGhost[0]).ToList();
            foreach (var hg in ghosts) if (!list.Contains(hg)) { list.Add(hg); added++; }
            watch.all = list.ToArray(); Proxy(watch);
        }
        log.Add($"#26 kindling: pool of {PoolSize} ({made} new) under Woodcutting/Kindling, wedge R {R:F3} L {L:F3}, {nq} quarters split into 3 each, watchdog +{added}");
    }

    // a 30 degree wedge from near the pith out to the bark, local +x its middle, local z along the length (0..L).
    // Materials as the firewood: 0 bark (outer arc), 1 end grain (both ends), 2 split wood (the two sides, the pith edge).
    // UVs follow tools/make_wood.py: bark u = angle / pi, v = z / 0.345; split (t, rho / 0.47); ends polar on wood_end.png.
    static MeshB KindlingMesh(int variant, float R, float L)
    {
        const float Half = 15f * Mathf.Deg2Rad, BarkTile = 0.345f, WoodUV = 0.40f, BarkUV = 0.47f, TBark = 0.012f;
        float FB = 1f - TBark / R, f0 = 0.11f + 0.03f * variant;
        var rnd = new System.Random(260 + variant);
        float ph = (float)rnd.NextDouble() * 6.28f, tw = 0.015f + 0.01f * variant;
        const int NA = 4, NZ = 6;
        float[] F = { f0, 0.5f, FB, 1f };
        float RhoUV(float f) => f <= FB ? WoodUV * f / FB : WoodUV + (BarkUV - WoodUV) * (f - FB) / (1 - FB);
        float Side(int s, float t) => s * Half + tw * Mathf.Sin(t * 7.1f + ph + s);   // the split planes wander a little
        float Rad(float a, float t) => R * (1f + 0.03f * Mathf.Sin(3f * a * 12f + ph + t * 4f) + 0.012f * (0.5f - t));
        float Z(float x, float t) => Mathf.Lerp(0.004f + 0.012f * (x / R - 0.5f), L - 0.004f + 0.02f * (x / R - 0.5f), t);
        Vector3 P(float a, float f, float t) { float r = Rad(a, t) * f; float x = Mathf.Cos(a) * r, y = Mathf.Sin(a) * r; return new Vector3(x, y, Z(x, t)); }
        float Ang(int i, float t) => Mathf.Lerp(Side(-1, t), Side(1, t), i / (float)NA);
        var b = new MeshB(3);
        Vector3 centre(float t) => new Vector3(0.6f * R, 0f, Z(0.6f * R, t));
        float rot = variant * 1.9f;
        // bark
        for (int i = 0; i < NA; i++)
            for (int j = 0; j < NZ; j++)
            {
                float t0 = j / (float)NZ, t1 = (j + 1) / (float)NZ;
                float a00 = Ang(i, t0), a10 = Ang(i + 1, t0), a11 = Ang(i + 1, t1), a01 = Ang(i, t1);
                Vector3 p0 = P(a00, 1, t0), p1 = P(a10, 1, t0), p2 = P(a11, 1, t1), p3 = P(a01, 1, t1);
                Vector3 N(float a) => new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                b.Quad(0, p0, p1, p2, p3,
                    new Vector2((a00 + rot) / Mathf.PI, p0.z / BarkTile), new Vector2((a10 + rot) / Mathf.PI, p1.z / BarkTile),
                    new Vector2((a11 + rot) / Mathf.PI, p2.z / BarkTile), new Vector2((a01 + rot) / Mathf.PI, p3.z / BarkTile),
                    (p0 + p2) * 0.5f - centre(0.5f * (t0 + t1)), new[] { N(a00), N(a10), N(a11), N(a01) });
            }
        // the two split sides
        foreach (int s in new[] { -1, 1 })
            for (int k = 0; k < F.Length - 1; k++)
                for (int j = 0; j < NZ; j++)
                {
                    float t0 = j / (float)NZ, t1 = (j + 1) / (float)NZ;
                    Vector3 p0 = P(Side(s, t0), F[k], t0), p1 = P(Side(s, t0), F[k + 1], t0), p2 = P(Side(s, t1), F[k + 1], t1), p3 = P(Side(s, t1), F[k], t1);
                    b.Quad(2, p0, p1, p2, p3,
                        new Vector2(t0, RhoUV(F[k]) / BarkUV), new Vector2(t0, RhoUV(F[k + 1]) / BarkUV), new Vector2(t1, RhoUV(F[k + 1]) / BarkUV), new Vector2(t1, RhoUV(F[k]) / BarkUV),
                        (p0 + p2) * 0.5f - centre(0.5f * (t0 + t1)));
                }
        // the broken pith edge (split wood)
        for (int j = 0; j < NZ; j++)
        {
            float t0 = j / (float)NZ, t1 = (j + 1) / (float)NZ;
            Vector3 p0 = P(Side(-1, t0), f0, t0), p1 = P(Side(1, t0), f0, t0), p2 = P(Side(1, t1), f0, t1), p3 = P(Side(-1, t1), f0, t1);
            float v0 = RhoUV(f0) / BarkUV;
            b.Quad(2, p0, p1, p2, p3, new Vector2(t0, v0 - 0.02f), new Vector2(t0, v0 + 0.02f), new Vector2(t1, v0 + 0.02f), new Vector2(t1, v0 - 0.02f),
                (p0 + p2) * 0.5f - centre(0.5f * (t0 + t1)));
        }
        // the two ends: a fan round the cross-section's outline, end grain mapped polar
        foreach (float t in new[] { 0f, 1f })
        {
            var ring = new List<(float a, float f)>();
            ring.Add((Side(-1, t), f0));
            for (int k = 1; k < F.Length; k++) ring.Add((Side(-1, t), F[k]));
            for (int i = 1; i < NA; i++) ring.Add((Ang(i, t), 1f));
            for (int k = F.Length - 1; k >= 0; k--) ring.Add((Side(1, t), F[k]));
            float ac = 0.5f * (Side(-1, t) + Side(1, t)), fc = 0.5f * (f0 + 1f);
            Vector3 pc = P(ac, fc, t);
            Vector2 Euv(float a, float f) => new Vector2(0.5f + RhoUV(f) * Mathf.Cos(a + rot), 0.5f + RhoUV(f) * Mathf.Sin(a + rot) * (t == 0f ? -1f : 1f));
            Vector3 outward = new Vector3(0, 0, t == 0f ? -1f : 1f);
            for (int i = 0; i < ring.Count; i++)
            {
                var r0 = ring[i]; var r1 = ring[(i + 1) % ring.Count];
                b.Tri(1, pc, P(r0.a, r0.f, t), P(r1.a, r1.f, t), Euv(ac, fc), Euv(r0.a, r0.f), Euv(r1.a, r1.f), outward);
            }
        }
        return b;
    }

    // ---- #29 cardboard litter ------------------------------------------------------------------------------------
    static void Cardboard(FireManager mgr)
    {
        var lm = Object.FindObjectOfType<LitterManager>(true);
        if (lm == null || lm.chunks == null) { log.Add("WARNING #29: no LitterManager, no cardboard fuel"); return; }
        mgr.litter = lm;
        int n = 0;
        for (int c = 0; c < lm.chunks.Length; c++)
        {
            var ch = lm.chunks[c];
            if (ch == null || ch.items == null) continue;
            for (int i = 0; i < ch.items.Length; i++)
            {
                var it = ch.items[i]; if (it == null) continue;
                var mf = it.GetComponent<MeshFilter>(); var r = it.GetComponent<MeshRenderer>();
                if (mf == null || r == null || mf.sharedMesh == null || !mf.sharedMesh.name.StartsWith("cardboard")) continue;
                AddFuel(it, 7, null, null, r, Color.white, 0.2f, c * lm.perChunk + i);   // LitterManager.Item(id): chunks[id / perChunk].items[id % perChunk]
                n++;
            }
        }
        log.Add($"#29 cardboard: {n} litter pieces are tinder (kind 7: power 14 for 45 s, two pine cones' worth)");
    }

    // ---- #28 round fire starters ---------------------------------------------------------------------------------
    static void Starters()
    {
        var starters = Object.FindObjectsOfType<FireTinder>(true).Where(t => t.name.StartsWith("fire_starter")).ToArray();
        if (starters.Length == 0) { log.Add("WARNING #28: no fire starters"); return; }
        Folder("Assets/CampfireTent/Generated");
        var mesh = MeshAsset(Gen + "cf_starter_puck.asset", "cf_starter_puck");
        PuckMesh(0.032f, 0.024f, 0.004f).To(mesh);
        // pressed sawdust and wax: the old starter's strand-board texture, much finer, on a waxy tan
        var old = AssetDatabase.LoadAssetAtPath<Material>(Gen + "cf_k_starter.mat");
        var mat = MatAsset(Gen + "cf_k_starter_puck.mat", Shader.Find("Campsite/Prop Fade"));
        if (old != null) mat.SetTexture("_MainTex", old.mainTexture);
        mat.SetTextureScale("_MainTex", Vector2.one * 1.3f);
        mat.SetColor("_Color", Color.white); mat.SetFloat("_Glossiness", 0.32f); mat.enableInstancing = true;
        EditorUtility.SetDirty(mat);
        var puckCol = new Color(0.88f, 0.7f, 0.48f);   // FireManager tints the fuel with this (its property block owns _Color)
        foreach (var s in starters)
        {
            var g = s.mesh != null ? s.mesh : s.transform.Find("mesh")?.gameObject;
            if (g == null) continue;
            g.transform.localPosition = Vector3.zero; g.transform.localRotation = Quaternion.identity; g.transform.localScale = Vector3.one;
            g.GetComponent<MeshFilter>().sharedMesh = mesh;
            var r = g.GetComponent<MeshRenderer>(); r.sharedMaterials = new[] { CharOf(mat) };
            var bc = s.GetComponent<BoxCollider>();
            if (bc != null) { bc.center = Vector3.zero; bc.size = new Vector3(0.064f, 0.024f, 0.064f); }
            int i = IndexOf(s.transform);
            if (i >= 0) fb[i] = puckCol;
            else AddFuel(s.transform, 0, null, s, r, puckCol, 0f, -1);
        }
        log.Add($"#28 fire starters: {starters.Length} now round pucks (6.4 cm x 2.4 cm)");
    }

    // a squat cylinder with a rounded edge; caps planar, side wrapped (one texel scale all over)
    static MeshB PuckMesh(float r, float h, float bevel)
    {
        const int Seg = 28;
        var b = new MeshB(1);
        float y0 = -h * 0.5f, y1 = h * 0.5f, d = 2 * r;
        // profile from the bottom centre round the edge to the top centre: (radius, y, normal)
        var prof = new List<(float rr, float y, Vector2 n)>();
        prof.Add((r - bevel, y0, new Vector2(0, -1)));
        for (int k = 1; k < 4; k++) { float a = -Mathf.PI * 0.5f + k * Mathf.PI * 0.5f / 4; prof.Add((r - bevel + bevel * Mathf.Cos(a), y0 + bevel + bevel * Mathf.Sin(a), new Vector2(Mathf.Cos(a), Mathf.Sin(a)))); }
        prof.Add((r, y0 + bevel, new Vector2(1, 0)));
        prof.Add((r, y1 - bevel, new Vector2(1, 0)));
        for (int k = 1; k < 4; k++) { float a = k * Mathf.PI * 0.5f / 4; prof.Add((r - bevel + bevel * Mathf.Cos(a), y1 - bevel + bevel * Mathf.Sin(a), new Vector2(Mathf.Cos(a), Mathf.Sin(a)))); }
        prof.Add((r - bevel, y1, new Vector2(0, 1)));
        // the slightly domed, pressed top and the flat bottom
        Vector3 At(float a, float rr, float y) => new Vector3(Mathf.Cos(a) * rr, y, Mathf.Sin(a) * rr);
        for (int i = 0; i < Seg; i++)
        {
            float a0 = i * 2 * Mathf.PI / Seg, a1 = (i + 1) * 2 * Mathf.PI / Seg;
            // caps
            foreach (var (y, sgn) in new[] { (y0, -1f), (y1, 1f) })
            {
                float yc = sgn > 0 ? y + 0.0015f : y;   // the pressed top is a little domed, the bottom flat
                var c = new Vector3(0, yc, 0); var p0 = At(a0, r - bevel, y); var p1 = At(a1, r - bevel, y);
                Vector2 U(Vector3 p) => new Vector2(p.x / d + 0.5f, p.z / d + 0.5f);
                b.Tri(0, c, p0, p1, U(c), U(p0), U(p1), new Vector3(0, sgn, 0), new[] { new Vector3(0, sgn, 0), new Vector3(0, sgn, 0), new Vector3(0, sgn, 0) });
            }
            // side and bevels
            for (int k = 0; k < prof.Count - 1; k++)
            {
                var pa = prof[k]; var pb = prof[k + 1];
                Vector3 q00 = At(a0, pa.rr, pa.y), q10 = At(a1, pa.rr, pa.y), q11 = At(a1, pb.rr, pb.y), q01 = At(a0, pb.rr, pb.y);
                Vector3 N(float a, Vector2 n) => new Vector3(Mathf.Cos(a) * n.x, n.y, Mathf.Sin(a) * n.x).normalized;
                float u0 = a0 * r / d, u1 = a1 * r / d;
                b.Quad(0, q00, q10, q11, q01,
                    new Vector2(u0, (pa.y - y0) / d), new Vector2(u1, (pa.y - y0) / d), new Vector2(u1, (pb.y - y0) / d), new Vector2(u0, (pb.y - y0) / d),
                    N(0.5f * (a0 + a1), new Vector2(0.5f * (pa.n.x + pb.n.x), 0.5f * (pa.n.y + pb.n.y))),
                    new[] { N(a0, pa.n), N(a1, pa.n), N(a1, pb.n), N(a0, pb.n) });
            }
        }
        return b;
    }

    // ---- #27 kitchen roll ----------------------------------------------------------------------------------------
    static void TowelRoll()
    {
        var roll = Object.FindObjectOfType<FireTowelRoll>(true);
        if (roll == null) { log.Add("WARNING #27: no kitchen roll"); return; }
        GameObject end = roll.endGrab != null ? roll.endGrab.gameObject : null;
        if (end == null) { var e = roll.transform.parent != null ? roll.transform.parent.Find("towel_end") : null; if (e != null) end = e.gameObject; }
        if (end != null) end.SetActive(false);
        roll.endGrab = null; roll.endFlap = null; roll.endSheet = null;
        Proxy(roll);
        var pk = roll.GetComponent<VRCPickup>();
        if (pk != null) { pk.InteractionText = "Kitchen roll"; pk.UseText = "Tear off a sheet"; EditorUtility.SetDirty(pk); }
        log.Add("#27 kitchen roll: loose end and its flap off" + (end != null ? "" : " (none found)") + ", Use tears a sheet");
    }

    // ---- #32 matches ---------------------------------------------------------------------------------------------
    static readonly Color RedHead = new Color(0.78f, 0.1f, 0.07f);

    static int stickSub = -1;

    // 12-08: the drawer's match count on its own (R6Fire.Apply does the whole round). Saves the scene.
    // Run: Unity -batchmode -quit -projectPath ... -executeMethod R6Fire.RunMatches
    public static void RunMatches()
    {
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        log = new List<string>();
        Matches();
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        Debug.Log("[R6Fire] " + string.Join("; ", log));
    }

    static void Matches()
    {
        // 12-08: every matchbox (37 in the scene: camp, huts, cabins), not just the first one found
        var boxes = Object.FindObjectsOfType<FireMatchbox>(true);
        if (boxes.Length == 0) { log.Add("WARNING #32: no matchbox"); return; }
        int before = log.Count;
        foreach (var box in boxes) Matches(box);
        var lines = log.Skip(before).ToList(); log.RemoveRange(before, lines.Count);
        log.Add($"#32 {boxes.Length} matchboxes: " + string.Join(" | ", lines.GroupBy(x => x).Select(g => g.Count() + "x " + g.Key)));
    }

    static void Matches(FireMatchbox box)
    {
        var strip = AssetDatabase.LoadAssetAtPath<Material>(Gen + "cf_k_strike_strip.mat");
        var red = MatAsset(Gen + "cf_k_match_head_red.mat", Shader.Find("Campsite/Prop Fade"));
        if (strip != null) { red.SetTexture("_MainTex", strip.mainTexture); red.SetTextureScale("_MainTex", strip.mainTextureScale); }
        red.SetColor("_Color", RedHead); red.SetFloat("_Glossiness", 0.3f); red.enableInstancing = true;
        EditorUtility.SetDirty(red);
        int nm = 0;
        foreach (var m in box.matches)
        {
            if (m == null) continue;
            m.freshHead = RedHead; m.spentHead = new Color(0.05f, 0.045f, 0.04f);
            if (m.headRend != null) { m.headRend.sharedMaterial = red; EditorUtility.SetDirty(m.headRend); }
            Proxy(m); nm++;
        }
        // the box model: its own 11 drawn matches come out of the body mesh and become one small model each
        var src = AssetDatabase.LoadAllAssetsAtPath("Assets/CampfireTent/Models/kit_matchbox.fbx").OfType<Mesh>().FirstOrDefault(x => x.name == "kit_matchbox");
        var modelR = box.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(r => r.transform.parent == box.transform && r.GetComponent<MeshFilter>() != null &&
                         r.GetComponent<MeshFilter>().sharedMesh != null && (r.GetComponent<MeshFilter>().sharedMesh.name == "kit_matchbox" || r.GetComponent<MeshFilter>().sharedMesh.name == "cf_matchbox_body"));
        if (src == null || modelR == null || src.vertexCount == 0) { log.Add($"#32 matches: {nm} red heads; WARNING box model not found/readable, no count shown"); return; }
        var slots = SplitMatchbox(src, out Mesh body);
        if (slots == null) { log.Add($"#32 matches: {nm} red heads; WARNING could not find the drawn matches in the box model"); return; }
        modelR.GetComponent<MeshFilter>().sharedMesh = body;
        var bm = modelR.sharedMaterials;   // cardboard, cardboard inner, strike strip, wood light
        var wood = stickSub >= 0 && stickSub < bm.Length ? bm[stickSub] : bm[bm.Length - 1];
        int use = Mathf.Min(slots.Length, box.matches.Length);
        var shown = new List<GameObject>();
        for (int i = 0; i < slots.Length; i++)
        {
            string name = "in_box_" + i;
            var t = modelR.transform.Find(name);
            if (i >= use) { if (t != null) Object.DestroyImmediate(t.gameObject); continue; }
            GameObject g = t != null ? t.gameObject : new GameObject(name);
            g.transform.SetParent(modelR.transform, false);
            g.transform.localPosition = Vector3.zero; g.transform.localRotation = Quaternion.identity; g.transform.localScale = Vector3.one;
            g.layer = modelR.gameObject.layer;
            var mf = Get<MeshFilter>(g); mf.sharedMesh = slots[i];
            var mr = Get<MeshRenderer>(g); mr.sharedMaterials = new[] { wood, red };
            mr.shadowCastingMode = ShadowCastingMode.Off;
            shown.Add(g);
        }
        box.inBox = shown.ToArray();
        int left = box.matches.Count(m => m != null && m.stowed);
        for (int i = 0; i < shown.Count; i++) shown[i].SetActive(i < left);
        Proxy(box);
        log.Add($"#32 matches: {nm} red heads, drawer shows {shown.Count} matches ({left} in the box now), fewer as they pop out");
    }

    // The box model's matches: sticks are thin islands of the wood submesh (3), heads small islands of the strike-strip
    // submesh (2). Returns one mesh per match (submeshes: stick, head), ordered across the drawer, and the box without them.
    static Mesh[] SplitMatchbox(Mesh src, out Mesh body)
    {
        body = null;
        if (src.subMeshCount < 4) return null;
        var v = src.vertices; var nrm = src.normals; var uv = src.uv; var tan = src.tangents;
        // islands: triangles joined by shared corners (welded by position)
        List<int[]> Islands(int[] tris)
        {
            var key = new Dictionary<Vector3Int, int>(); var parent = new Dictionary<int, int>();
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            int Id(int vi) { var p = v[vi]; var k = new Vector3Int(Mathf.RoundToInt(p.x * 1e5f), Mathf.RoundToInt(p.y * 1e5f), Mathf.RoundToInt(p.z * 1e5f)); if (!key.TryGetValue(k, out int id)) { id = key.Count; key[k] = id; parent[id] = id; } return id; }
            for (int t = 0; t < tris.Length; t += 3)
            {
                int a = Find(Id(tris[t])), b = Find(Id(tris[t + 1])), c = Find(Id(tris[t + 2]));
                parent[b] = a; parent[Find(c)] = Find(a);
            }
            var groups = new Dictionary<int, List<int>>();
            for (int t = 0; t < tris.Length; t += 3)
            {
                int r = Find(Id(tris[t]));
                if (!groups.TryGetValue(r, out var l)) groups[r] = l = new List<int>();
                l.Add(tris[t]); l.Add(tris[t + 1]); l.Add(tris[t + 2]);
            }
            return groups.Values.Select(l => l.ToArray()).ToList();
        }
        Bounds B(int[] tris) { var b = new Bounds(v[tris[0]], Vector3.zero); foreach (var i in tris) b.Encapsulate(v[i]); return b; }
        float Mid(Bounds b) { var s = new[] { b.size.x, b.size.y, b.size.z }.OrderBy(x => x).ToArray(); return s[1]; }
        float Max(Bounds b) => Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
        // 12-08: the drawn sticks are in submesh 1 (cardboard inner), not 3 (the first try looked only in 3 and found none):
        // look in every submesh but the strike strip's, and remember which one held them (their material)
        var stripI = Islands(src.GetTriangles(2));
        List<int[]> sticks = new List<int[]>(); stickSub = -1;
        for (int s = 0; s < src.subMeshCount && sticks.Count == 0; s++)
        {
            if (s == 2) continue;
            sticks = Islands(src.GetTriangles(s)).Where(t => Mid(B(t)) < 0.004f && Max(B(t)) > 0.03f).ToList();
            if (sticks.Count > 0) stickSub = s;
        }
        var heads = stripI.Where(t => Max(B(t)) < 0.012f).ToList();
        if (sticks.Count == 0 || heads.Count == 0) return null;
        // pair each head with the stick it touches
        var pairs = new List<(int[] s, int[] h, Vector3 c)>();
        var free = new List<int[]>(sticks);
        foreach (var h in heads)
        {
            var hb = B(h);
            var best = free.OrderBy(s => B(s).SqrDistance(hb.center)).FirstOrDefault();
            if (best == null) break;
            free.Remove(best);
            pairs.Add((best, h, hb.center));
        }
        // across the drawer: the axis the heads spread along most
        var hc = pairs.Select(p => p.c).ToArray();
        var spread = new Vector3(hc.Max(c => c.x) - hc.Min(c => c.x), hc.Max(c => c.y) - hc.Min(c => c.y), hc.Max(c => c.z) - hc.Min(c => c.z));
        int ax = spread.x >= spread.y && spread.x >= spread.z ? 0 : (spread.y >= spread.z ? 1 : 2);
        pairs = pairs.OrderBy(p => p.c[ax]).ToList();
        string path = Gen + "cf_matchbox_parts.asset";
        Folder("Assets/CampfireTent/Generated");
        // the body: everything but the drawn matches
        var drop = new HashSet<(int, int, int)>();
        void Mark(int[] tris) { for (int t = 0; t < tris.Length; t += 3) drop.Add((tris[t], tris[t + 1], tris[t + 2])); }
        foreach (var p in pairs) { Mark(p.s); Mark(p.h); }
        body = MeshAsset(path, "cf_matchbox_body");
        body.vertices = v; if (nrm.Length == v.Length) body.normals = nrm; if (uv.Length == v.Length) body.uv = uv; if (tan.Length == v.Length) body.tangents = tan;
        body.subMeshCount = src.subMeshCount;
        for (int s = 0; s < src.subMeshCount; s++)
        {
            var tris = src.GetTriangles(s); var keep = new List<int>();
            for (int t = 0; t < tris.Length; t += 3) if (!drop.Contains((tris[t], tris[t + 1], tris[t + 2]))) { keep.Add(tris[t]); keep.Add(tris[t + 1]); keep.Add(tris[t + 2]); }
            body.SetTriangles(keep, s);
        }
        body.RecalculateBounds(); EditorUtility.SetDirty(body);
        var res = new Mesh[pairs.Count];
        for (int i = 0; i < pairs.Count; i++)
        {
            var m = MeshAsset(path, "cf_inbox_match_" + i);
            var map = new Dictionary<int, int>(); var nv = new List<Vector3>(); var nn = new List<Vector3>(); var nu = new List<Vector2>(); var nt = new List<Vector4>();
            List<int> Re(int[] tris)
            {
                var o = new List<int>();
                foreach (var vi in tris)
                {
                    if (!map.TryGetValue(vi, out int ni)) { ni = nv.Count; map[vi] = ni; nv.Add(v[vi]); if (nrm.Length == v.Length) nn.Add(nrm[vi]); if (uv.Length == v.Length) nu.Add(uv[vi]); if (tan.Length == v.Length) nt.Add(tan[vi]); }
                    o.Add(ni);
                }
                return o;
            }
            var st = Re(pairs[i].s); var ht = Re(pairs[i].h);
            m.SetVertices(nv); if (nn.Count == nv.Count) m.SetNormals(nn); if (nu.Count == nv.Count) m.SetUVs(0, nu); if (nt.Count == nv.Count) m.SetTangents(nt);
            m.subMeshCount = 2; m.SetTriangles(st, 0); m.SetTriangles(ht, 1);
            m.RecalculateBounds(); EditorUtility.SetDirty(m);
            res[i] = m;
        }
        return res;
    }

    // ---- #31 ash -------------------------------------------------------------------------------------------------
    static void Ash()
    {
        int n = 0;
        foreach (var c in Object.FindObjectsOfType<Campfire>(true)) { c.ashStart = 180f; c.ashFull = 2100f; Proxy(c); n++; }
        log.Add($"#31 ash: {n} fire sites build ash from 3 min to 35 min of a good fire (was 75 s to 10 min)");
    }
}
