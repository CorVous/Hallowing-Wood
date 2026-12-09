using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Life-size stand-ins for the items on Cor's Points Board and Food lists that have no CC0 scan yet.
// Points items: plain primitives in flat colours, one root per item named "PH_<item>", in a row by the tent.
// Food on the picnic table: packaged things on Blender-made stand-ins (Cooking/Models/food/pantry) or scans; the
// cookable food as FOOD_<kind> spot markers that the cooking kit turns into CookFoods (CookTableFood).
public static class CampsitePlaceholders
{
    const string Dir = "Assets/Campsite/Generated/";
    static Transform parent;

    static Material Col(string name, Color c, float smooth = 0.2f)
    {
        string path = Dir + "ph_" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
        m.color = c; m.SetFloat("_Glossiness", smooth); m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    // the same flat stand-in shape, but wearing a real CC0 material (ambientCG, Assets/Campsite/Scans/materials)
    static Material ColTex(string name, Color tint, float smooth, string acg, float tile)
    {
        var m = Col(name, tint, smooth);
        string d = "Assets/Campsite/Scans/materials/" + acg + "_2K-JPG_";
        m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(d + "Color.jpg"));
        var ti = AssetImporter.GetAtPath(d + "NormalGL.jpg") as TextureImporter;
        if (ti != null && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); }
        m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(d + "NormalGL.jpg")); m.EnableKeyword("_NORMALMAP");
        m.mainTextureScale = new Vector2(tile, tile);
        EditorUtility.SetDirty(m);
        return m;
    }

    static GameObject Part(Transform item, PrimitiveType t, Vector3 pos, Vector3 scale, Material m, Vector3 euler = default)
    {
        var g = GameObject.CreatePrimitive(t);
        Object.DestroyImmediate(g.GetComponent<Collider>());
        g.transform.SetParent(item, false);
        g.transform.localPosition = pos; g.transform.localScale = scale; g.transform.localEulerAngles = euler;
        var r = g.GetComponent<MeshRenderer>(); r.sharedMaterial = m;
        r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return g;
    }

    static Transform Item(string name, Vector3 pos, float yaw)
    {
        var g = new GameObject("PH_" + name).transform;
        g.SetParent(parent, false); g.position = pos; g.rotation = Quaternion.Euler(0, yaw, 0);
        return g;
    }

    static Mesh torus;
    static Mesh Torus()
    {
        if (torus != null) return torus;
        const string path = Dir + "ph_torus.asset";
        torus = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (torus != null && torus.uv.Length > 0) return torus;
        if (torus != null) AssetDatabase.DeleteAsset(path);
        int seg = 32, side = 12; float R = 1f, r = 0.35f;
        var v = new List<Vector3>(); var n = new List<Vector3>(); var tri = new List<int>(); var uv = new List<Vector2>();
        for (int i = 0; i <= seg; i++)
            for (int j = 0; j <= side; j++)
            {
                float a = i * Mathf.PI * 2 / seg, b = j * Mathf.PI * 2 / side;
                var c = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                var d = c * Mathf.Cos(b) + Vector3.up * Mathf.Sin(b);
                v.Add(c * R + d * r); n.Add(d); uv.Add(new Vector2((float)i / seg * 4, (float)j / side));
                if (i < seg && j < side)
                {
                    int k = i * (side + 1) + j;
                    tri.AddRange(new[] { k, k + 1, k + side + 1, k + 1, k + side + 2, k + side + 1 });
                }
            }
        torus = new Mesh { name = "ph_torus" }; torus.SetVertices(v); torus.SetNormals(n); torus.SetUVs(0, uv); torus.RecalculateTangents(); torus.SetTriangles(tri, 0); torus.RecalculateBounds();
        AssetDatabase.CreateAsset(torus, path);
        return torus;
    }


    // ---- the pool noodle (Cor 12-02 round 3 #22: "could use a bit of work on the texturing") -------------------------
    // A real noodle is an extruded closed-cell polyethylene foam tube: a fluted "star" profile with a hole down the middle,
    // a soft sheen and a fine bumpy cell surface. Before it was a Unity cylinder wearing ambientCG Foam002 (an open-cell
    // sponge) stretched 7:1 along its 1.5 m. Now: its own mesh (10 flutes, 6.5 cm across, 2.2 cm hole) with UVs in
    // metres, and a procedural closed-cell texture pair (1.5 mm cells, a little longer along the extrusion) tiled every
    // 6 cm, the albedo near white so the material tint gives the colour.
    const float NoodleLen = 1.5f, NoodleR = 0.0325f, NoodleFlute = 0.0028f, NoodleHole = 0.011f, NoodleTile = 0.06f;
    const int NoodleFlutes = 10;
    static float NoodleRadius(float a) => NoodleR - NoodleFlute * 0.5f * (1 - Mathf.Cos(NoodleFlutes * a));

    static Mesh NoodleMesh()
    {
        const string path = Dir + "ph_noodle.asset";
        var m = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (m == null) { m = new Mesh(); AssetDatabase.CreateAsset(m, path); }
        m.Clear(); m.name = "ph_noodle";
        var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
        const int seg = 120, holeSeg = 24; float hx = NoodleLen / 2;
        // the tube runs along local X; y/z is the profile
        Vector3 P(float a, float r, float x) => new Vector3(x, Mathf.Sin(a) * r, Mathf.Cos(a) * r);
        void Wall(int count, System.Func<int, (Vector3 p0, Vector3 nrm, float u)> at, bool flip)
        {
            int b = v.Count;
            for (int i = 0; i <= count; i++)
            {
                var (p0, nrm, u) = at(i);
                v.Add(new Vector3(-hx, p0.y, p0.z)); n.Add(nrm); uv.Add(new Vector2(u, 0));
                v.Add(new Vector3(hx, p0.y, p0.z)); n.Add(nrm); uv.Add(new Vector2(u, NoodleLen));
            }
            for (int i = 0; i < count; i++)
            {
                int k = b + i * 2;
                if (flip) tri.AddRange(new[] { k, k + 2, k + 1, k + 1, k + 2, k + 3 });   // Unity: clockwise seen from the front
                else tri.AddRange(new[] { k, k + 1, k + 2, k + 1, k + 3, k + 2 });
            }
        }
        // outer fluted wall: u = arc length in metres
        var arc = new float[seg + 1];
        for (int i = 1; i <= seg; i++) { float a0 = (i - 1) * Mathf.PI * 2 / seg, a1 = i * Mathf.PI * 2 / seg; arc[i] = arc[i - 1] + (P(a1, NoodleRadius(a1), 0) - P(a0, NoodleRadius(a0), 0)).magnitude; }
        Wall(seg, i =>
        {
            float a = i * Mathf.PI * 2 / seg, e = 0.001f;
            var p0 = P(a, NoodleRadius(a), 0); var tg = P(a + e, NoodleRadius(a + e), 0) - P(a - e, NoodleRadius(a - e), 0);
            var nrm = Vector3.Cross(Vector3.right, tg).normalized; if (Vector3.Dot(nrm, p0) < 0) nrm = -nrm;
            return (p0, nrm, arc[i]);
        }, false);
        // the hole: a plain round bore, normals pointing in
        Wall(holeSeg, i => { float a = i * Mathf.PI * 2 / holeSeg; var p0 = P(a, NoodleHole, 0); return (p0, -p0.normalized, a * NoodleHole); }, true);
        // the two cut ends: an annulus each, flat UVs in metres
        foreach (float sx in new[] { -1f, 1f })
        {
            int b = v.Count;
            for (int i = 0; i <= seg; i++)
            {
                float a = i * Mathf.PI * 2 / seg; var po = P(a, NoodleRadius(a), sx * hx); var pi = P(a, NoodleHole, sx * hx);
                v.Add(po); n.Add(Vector3.right * sx); uv.Add(new Vector2(po.y, po.z));
                v.Add(pi); n.Add(Vector3.right * sx); uv.Add(new Vector2(pi.y, pi.z));
            }
            for (int i = 0; i < seg; i++)
            {
                int k = b + i * 2;
                if (sx > 0) tri.AddRange(new[] { k, k + 1, k + 2, k + 1, k + 3, k + 2 });
                else tri.AddRange(new[] { k, k + 2, k + 1, k + 1, k + 2, k + 3 });
            }
        }
        m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(tri, 0); m.RecalculateTangents(); m.RecalculateBounds();
        EditorUtility.SetDirty(m);
        return m;
    }

    // closed-cell foam: a tileable jittered-grid Voronoi; each cell a shallow dome, thin crevices between cells, a slight
    // per-cell brightness change. Written once as PNGs (512 px, 1.5 mm cells over 6 cm); the normal map imported as one.
    static Material NoodleMat(Color tint)
    {
        string albPath = Dir + "ph_noodle_foam_albedo.png", nrmPath = Dir + "ph_noodle_foam_normal.png";
        if (!File.Exists(albPath) || !File.Exists(nrmPath))
        {
            const int S = 512, G = 40; float cell = (float)S / G, stretch = 1.35f;   // cells 1.35x longer along v (the extrusion)
            var rnd = new System.Random(22);
            var pts = new Vector2[G * G]; var shade = new float[G * G];
            for (int i = 0; i < pts.Length; i++) { pts[i] = new Vector2((float)rnd.NextDouble() * 0.8f + 0.1f, (float)rnd.NextDouble() * 0.8f + 0.1f); shade[i] = (float)rnd.NextDouble(); }
            var h = new float[S * S]; var alb = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    int cx = (int)(x / cell), cy = (int)(y / cell); float f1 = 1e9f, f2 = 1e9f; int best = 0;
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            int gx = cx + dx, gy = cy + dy, wx = ((gx % G) + G) % G, wy = ((gy % G) + G) % G;
                            var fp = new Vector2((gx + pts[wy * G + wx].x) * cell, (gy + pts[wy * G + wx].y) * cell);
                            float ddx = fp.x - x, ddy = (fp.y - y) / stretch, d = Mathf.Sqrt(ddx * ddx + ddy * ddy);
                            if (d < f1) { f2 = f1; f1 = d; best = wy * G + wx; } else if (d < f2) f2 = d;
                        }
                    float edge = Mathf.Clamp01((f2 - f1) / (cell * 0.22f));            // 0 on a cell wall
                    float dome = 1 - Mathf.Clamp01(f1 / (cell * 0.75f));
                    h[y * S + x] = 0.65f * Mathf.SmoothStep(0, 1, edge) + 0.35f * dome * dome;
                    float g = 0.86f + 0.1f * Mathf.SmoothStep(0, 1, edge) + 0.04f * shade[best];
                    byte b = (byte)Mathf.RoundToInt(255 * Mathf.Clamp01(g)); alb[y * S + x] = new Color32(b, b, b, 255);
                }
            var nrm = new Color32[S * S]; const float strength = 3.2f;
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float hl = h[y * S + (x + S - 1) % S], hr = h[y * S + (x + 1) % S], hd = h[((y + S - 1) % S) * S + x], hu = h[((y + 1) % S) * S + x];
                    var nv = new Vector3((hl - hr) * strength, (hd - hu) * strength, 1).normalized;   // OpenGL (+Y up) tangent space
                    nrm[y * S + x] = new Color32((byte)(127.5f + 127.5f * nv.x), (byte)(127.5f + 127.5f * nv.y), (byte)(127.5f + 127.5f * nv.z), 255);
                }
            void Save(string path, Color32[] px)
            {
                var t = new Texture2D(S, S, TextureFormat.RGBA32, false); t.SetPixels32(px); t.Apply();
                File.WriteAllBytes(path, t.EncodeToPNG()); Object.DestroyImmediate(t);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            }
            Save(albPath, alb); Save(nrmPath, nrm);
        }
        foreach (var (path, normal) in new[] { (albPath, false), (nrmPath, true) })
        {
            var ti = AssetImporter.GetAtPath(path) as TextureImporter; if (ti == null) continue;
            bool dirty = false;
            if (normal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; dirty = true; }
            if (ti.maxTextureSize != 512) { ti.maxTextureSize = 512; dirty = true; }
            if (ti.wrapMode != TextureWrapMode.Repeat) { ti.wrapMode = TextureWrapMode.Repeat; dirty = true; }
            if (dirty) ti.SaveAndReimport();
        }
        var m = Col("noodle", tint, 0.42f);   // closed-cell PE: a soft sheen, not the matte of a sponge
        m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(albPath));
        m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(nrmPath)); m.EnableKeyword("_NORMALMAP"); m.SetFloat("_BumpScale", 0.8f);
        m.mainTextureScale = Vector2.one / NoodleTile; m.mainTextureOffset = Vector2.zero;
        EditorUtility.SetDirty(m);
        return m;
    }

    // KIRI Engine Fruit and Veg. scans (CC0; the pack page asks that the pack itself not be resold or re-shared as-is)
    const string Kiri = "Assets/Campsite/Kiri/";
    static Material KiriMat(string scan)
    {
        string path = Dir + "kiri_" + scan + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
        var nrm = AssetImporter.GetAtPath(Kiri + scan + "_normal.png") as TextureImporter;
        if (nrm != null && nrm.textureType != TextureImporterType.NormalMap) { nrm.textureType = TextureImporterType.NormalMap; nrm.SaveAndReimport(); }
        m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(Kiri + scan + "_albedo.jpg"));
        m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Kiri + scan + "_normal.png")); m.EnableKeyword("_NORMALMAP");
        m.SetTexture("_OcclusionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Kiri + scan + "_ao.png"));
        m.SetFloat("_Glossiness", 0.25f); m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    // one scan, scaled so its longest side is `size` metres, resting on the item's floor
    static void Scan(Transform item, string scan, Vector3 pos, float size, Vector3 euler)
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(Kiri + scan + ".fbx");
        if (src == null) { Debug.LogWarning("[Campsite] missing scan " + scan); return; }
        var g = (GameObject)Object.Instantiate(src, item, false); g.name = scan;
        var mat = KiriMat(scan);
        foreach (var r in g.GetComponentsInChildren<MeshRenderer>())
        { r.sharedMaterial = mat; r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off; }
        foreach (var c in g.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
        g.transform.localEulerAngles = euler;
        var b = new Bounds(); bool any = false;
        foreach (var r in g.GetComponentsInChildren<Renderer>()) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
        float k = size / Mathf.Max(b.size.x, b.size.y, b.size.z, 1e-4f);
        g.transform.localScale *= k;
        b = new Bounds(); any = false;
        foreach (var r in g.GetComponentsInChildren<Renderer>()) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
        var floor = item.TransformPoint(pos);
        g.transform.position += floor - new Vector3(b.center.x, b.min.y, b.center.z);
    }


    // a real CC0 scan from Assets/Campsite/Scans/<name>/<name>.fbx (tools/gltf_to_fbx.py), textures matched by
    // material name (<material>_diff_2k.jpg / *_Color.jpg), scaled so its longest side is `size` metres, resting on the item's floor
    static void Real(Transform item, string name, Vector3 pos, float size, Vector3 euler)
    {
        string dir = "Assets/Campsite/Scans/" + name + "/";
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(dir + name + ".fbx");
        if (src == null) { Debug.LogWarning("[Campsite] missing scan " + name); return; }
        var g = (GameObject)Object.Instantiate(src, item, false); g.name = name;
        var files = System.IO.Directory.GetFiles(dir);
        string Find(string mat, string kind)
        {
            string a = dir + mat + "_" + kind + "_2k.jpg"; if (System.IO.File.Exists(a)) return a;
            var f = files.FirstOrDefault(x => x.EndsWith(kind == "diff" ? "_Color.jpg" : "_NormalGL.jpg")) ?? files.FirstOrDefault(x => x.EndsWith("_" + kind + "_2k.jpg"));
            return f?.Replace("\\", "/");
        }
        foreach (var r in g.GetComponentsInChildren<MeshRenderer>())
        {
            var mats = r.sharedMaterials.Select(m0 =>
            {
                string mn = m0 != null ? m0.name.Split(' ')[0] : name;
                string path = "Assets/Campsite/Generated/scan_" + mn + ".mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
                var d = Find(mn, "diff"); var nrm = Find(mn, "nor_gl");
                if (d != null) m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(d));
                if (nrm != null)
                {
                    var ti = AssetImporter.GetAtPath(nrm) as TextureImporter;
                    if (ti != null && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); }
                    m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(nrm)); m.EnableKeyword("_NORMALMAP");
                }
                m.SetFloat("_Glossiness", 0.3f); m.enableInstancing = true; EditorUtility.SetDirty(m);
                return m;
            }).ToArray();
            r.sharedMaterials = mats; r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }
        foreach (var c in g.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
        g.transform.localEulerAngles = euler;
        Bounds b = default; bool any = false;
        foreach (var r in g.GetComponentsInChildren<Renderer>()) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
        g.transform.localScale *= size / Mathf.Max(b.size.x, b.size.y, b.size.z, 1e-4f);
        any = false;
        foreach (var r in g.GetComponentsInChildren<Renderer>()) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
        g.transform.position += item.TransformPoint(pos) - new Vector3(b.center.x, b.min.y, b.center.z);
    }

    // ---- picnic-table food helpers -------------------------------------------------------------------------------------
    const string PantryDir = "Assets/Cooking/Models/food/pantry/";
    static Material pantryMat;
    // a packaged stand-in made in Blender (pantry_<name>.fbx), longest side `size` m, standing on the item's floor
    static void Pantry(Transform item, string name, float size)
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(PantryDir + "pantry_" + name + ".fbx");
        if (src == null) { Debug.LogWarning("[Campsite] missing pantry model " + name); return; }
        if (pantryMat == null)
        {
            pantryMat = Col("pantry", Color.white, 0.4f);
            pantryMat.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(PantryDir + "pantry_albedo.png"));
            EditorUtility.SetDirty(pantryMat);
        }
        var g = (GameObject)Object.Instantiate(src, item, false); g.name = name;
        foreach (var c in g.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
        foreach (var r in g.GetComponentsInChildren<MeshRenderer>())
        { r.sharedMaterials = r.sharedMaterials.Select(_ => pantryMat).ToArray(); r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off; }
        Bounds b = default; bool any = false;
        foreach (var r in g.GetComponentsInChildren<Renderer>()) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
        g.transform.localScale *= size / Mathf.Max(b.size.x, b.size.y, b.size.z, 1e-4f);
        any = false;
        foreach (var r in g.GetComponentsInChildren<Renderer>()) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
        g.transform.position += item.position - new Vector3(b.center.x, b.min.y, b.center.z);
    }

    static Transform Marker(Vector3 pos) { var m = new GameObject("spot").transform; m.SetParent(parent, false); m.position = pos; m.rotation = Quaternion.Euler(0, 25, 0); return m; }

    // FOOD_<kind>: one child Spot per piece at `local` offsets in `at`'s frame, turned by `turn` degrees each, scale = size
    static void Spots(string kind, Transform at, Vector3[] local, float size, float turn = 0f) => Spots(kind, at, local, new[] { size }, turn);
    static void Spots(string kind, Transform at, Vector3[] local, float[] size, float turn = 0f)
    {
        var m = new GameObject("FOOD_" + kind).transform; m.SetParent(parent, false);
        m.SetPositionAndRotation(at.position, at.rotation);
        for (int i = 0; i < local.Length; i++)
        {
            var s = new GameObject("Spot" + i).transform; s.SetParent(m, false);
            s.localPosition = local[i]; s.localRotation = Quaternion.Euler(0, i * turn, 0); s.localScale = Vector3.one * size[i % size.Length];
        }
        if (at.name == "spot") Object.DestroyImmediate(at.gameObject);
    }

    public static void Build(Vector2 camp, System.Func<float, float, float> groundY)
    {
        parent = new GameObject("Placeholders").transform;
        Vector3 G(float dx, float dz, float lift = 0) { float x = camp.x + dx, z = camp.y + dz; return new Vector3(x, groundY(x, z) + lift, z); }

        var rubber = ColTex("rubber", new Color(0.5f, 0.5f, 0.52f), 0.35f, "Rubber004", 2f);
        var noodle = NoodleMat(new Color(0.42f, 0.95f, 0.18f));   // bright lime foam
        var red = ColTex("red", new Color(1f, 0.25f, 0.2f), 0.4f, "PaintedMetal009", 1f);
        var coal = Col("coal", new Color(0.12f, 0.12f, 0.12f), 0.1f);
        var bagPaper = ColTex("bag_paper", Color.white, 0.1f, "Cardboard001", 1f);
        var wood = Col("firewood", new Color(0.38f, 0.26f, 0.16f), 0.05f);
        var woodEnd = Col("firewood_end", new Color(0.72f, 0.58f, 0.4f), 0.05f);
        var metal = Col("metal", new Color(0.5f, 0.52f, 0.55f), 0.6f);
        var white = Col("white", new Color(0.92f, 0.92f, 0.9f), 0.7f);
        var black = Col("black", new Color(0.06f, 0.06f, 0.06f), 0.2f);

        // ---- Points Board: in a row on the dirt by the tent --------------------------------------------
        var tube = Item("innertube", G(-9f, 6f, 0.15f), 25);
        var tm = new GameObject("tube"); tm.transform.SetParent(tube, false); tm.transform.localScale = Vector3.one * 0.45f;
        tm.AddComponent<MeshFilter>().sharedMesh = Torus(); tm.AddComponent<MeshRenderer>().sharedMaterial = rubber;

        var nood = Item("pool_noodle", G(-7.8f, 6.5f, NoodleR), 20);
        {   // its own fluted, hollow foam tube lying on the dirt (along the item's local x, as the old cylinder)
            var ng = new GameObject("noodle"); ng.transform.SetParent(nood, false);
            ng.AddComponent<MeshFilter>().sharedMesh = NoodleMesh();
            var nr = ng.AddComponent<MeshRenderer>(); nr.sharedMaterial = noodle;
            nr.lightProbeUsage = LightProbeUsage.Off; nr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        var fs = Item("fire_starter", G(-6.9f, 6.2f, 0.02f), 10);
        Part(fs, PrimitiveType.Cube, Vector3.zero, new Vector3(0.14f, 0.04f, 0.09f), red);

        var cb = Item("coal", G(-6.3f, 6.6f, 0.0f), -15);
        Part(cb, PrimitiveType.Cube, new Vector3(0, 0.25f, 0), new Vector3(0.36f, 0.5f, 0.14f), bagPaper);
        for (int i = 0; i < 6; i++) Part(cb, PrimitiveType.Sphere, new Vector3(0.28f + (i % 3) * 0.06f, 0.025f, (i / 3) * 0.06f), Vector3.one * 0.05f, coal);

        var wagon = Item("wagon", G(-4.9f, 6.9f, 0f), 30);
        Part(wagon, PrimitiveType.Cube, new Vector3(0, 0.3f, 0), new Vector3(0.9f, 0.2f, 0.5f), red);
        foreach (var (x, z) in new[] { (-0.33f, -0.27f), (0.33f, -0.27f), (-0.33f, 0.27f), (0.33f, 0.27f) })
            Part(wagon, PrimitiveType.Cylinder, new Vector3(x, 0.12f, z), new Vector3(0.24f, 0.02f, 0.24f), rubber, new Vector3(90, 0, 0));
        Part(wagon, PrimitiveType.Cylinder, new Vector3(0.75f, 0.35f, 0), new Vector3(0.025f, 0.35f, 0.025f), black, new Vector3(0, 0, 60));


        var fw = Item("firewood", G(-3.2f, 7.2f, 0f), 5);
        int[] rows = { 4, 3, 2 };
        for (int r = 0; r < rows.Length; r++)
            for (int i = 0; i < rows[r]; i++)
            {
                float x = (i - (rows[r] - 1) / 2f) * 0.13f, y = 0.065f + r * 0.11f;
                Part(fw, PrimitiveType.Cylinder, new Vector3(x, y, 0), new Vector3(0.12f, 0.24f, 0.12f), wood, new Vector3(90, 0, 0));
                Part(fw, PrimitiveType.Cylinder, new Vector3(x, y, 0.241f), new Vector3(0.115f, 0.002f, 0.115f), woodEnd, new Vector3(90, 0, 0));
            }

        var wb = Item("whiteboard", G(-1.6f, 7.8f, 0f), 180 + 20); wb.name = "SCAN_whiteboard";   // Poly Haven standing chalkboard as the board
        Real(wb, "standing_chalkboard_01", Vector3.zero, 1.6f, new Vector3(-90, 0, 0));
        // more Points Board items that have real scans (Poly Haven): the pan and the speaker, by the tent
        var pan = Item("pan", G(-0.4f, 7.3f, 0f), 40); pan.name = "SCAN_pan"; Real(pan, "brass_pan_01", Vector3.zero, 0.42f, Vector3.zero);
        var spk = Item("speaker", G(0.6f, 7.6f, 0f), 200); spk.name = "SCAN_speaker"; Real(spk, "boombox", Vector3.zero, 0.45f, Vector3.zero);

        // ---- Food: on the picnic table (table centre at camp + (5.5, 4.5), top ~0.76 m) ------------------
        float top = 0.77f;
        var tableC = new Vector2(5.5f, 4.5f);
        // the table stands at yaw 25 with its long side along its local z: rows run along that side
        var tableRot = Quaternion.Euler(0, 25, 0);
        Vector3 T(float along, float across, float lift = 0)
        {
            var o = tableRot * new Vector3(across, 0, along);
            return new Vector3(camp.x + tableC.x + o.x, groundY(camp.x + tableC.x, camp.y + tableC.y) + top + lift, camp.y + tableC.y + o.z);
        }
        // Packaged things are plain pickups (CampsiteInteract.FoodPickups) on stand-ins made in Blender (Cooking/Models/food/
        // pantry, one label atlas, see _src~/make_cut_food.py). The cookable food (Cor 12-02 #10: one food system) is not
        // built here: each FOOD_<kind> marker holds one Spot per piece (position, yaw, localScale.x = size in metres) and
        // CookingInstall (CookTableFood.PlaceTable) builds a CookFood on each when the VRChat scene is saved. The kitchen
        // things are FOOD_ markers too (one Spot each): ricecooker (its panel toward the spot's -x, a bench), ricespoon (its
        // bowl toward the spot's +x), board and plate (Cor 12-02 #13/#14); the carton and the tray become dishes there.
        float x0 = -0.95f;
        float Next(float w) { float c = x0 + w / 2; x0 += w + 0.05f; return c; }
        const float Face = 115;   // labels toward a bench
        // row along the table's long side: the rice cooker and its spoon (Cor 12-02 #13: a rice cooker, not the sack),
        // packaged things, the egg carton, the cutting board and a plate (#14)
        Spots("ricecooker", Marker(T(Next(0.27f), -0.2f)), new[] { Vector3.zero }, 0.26f);
        Spots("ricespoon", Marker(T(Next(0.07f), -0.2f)), new[] { Vector3.zero }, 0.2f);
        var i2 = Item("sriracha", T(Next(0.07f), -0.2f), Face); Pantry(i2, "chili_sauce", 0.203f);
        var i3 = Item("bbq_sauce", T(Next(0.08f), -0.2f), Face); Pantry(i3, "bbq_sauce", 0.209f);
        var i4 = Item("mayo", T(Next(0.1f), -0.2f), Face); Pantry(i4, "mayo", 0.132f);
        var i5 = Item("veggie_broth", T(Next(0.2f), -0.2f), 25); i5.name = "SCAN_pantry_broth"; Real(i5, "long_life_food", Vector3.zero, 0.26f, Vector3.zero);   // Poly Haven cans + carton
        var i6 = Item("top_ramen", T(Next(0.13f), -0.2f), 25); Pantry(i6, "ramen", 0.1414f);
        var i7 = Item("egg_carton", T(Next(0.12f), -0.2f), 25); Pantry(i7, "carton", 0.156f);
        // the eggs stand in the carton's cups (cup centres x -0.05/0/0.05, z +-0.026, floor 4 mm up; Cor 12-02 #12)
        Spots("egg", i7, new[] { -0.05f, 0f, 0.05f }.SelectMany(x => new[] { new Vector3(x, 0.004f, -0.026f), new Vector3(x, 0.004f, 0.026f) }).ToArray(), 0.058f);
        Spots("board", Marker(T(Next(0.36f), -0.17f)), new[] { Vector3.zero }, 0.36f);
        Spots("plate", Marker(T(Next(0.26f), -0.2f)), new[] { Vector3.zero }, 0.25f);
        // second row: the cookables (and the buns, a plain pickup)
        x0 = -0.95f;
        var j1 = Item("chicken_tray", T(Next(0.2f), 0.15f), 25); Pantry(j1, "tray", 0.28f);
        Spots("chicken", j1, new[] { new Vector3(0, 0.006f, -0.046f), new Vector3(0.004f, 0.006f, 0.046f) }, 0.148f);
        Spots("patty", Marker(T(Next(0.12f), 0.15f)), new[] { new Vector3(0, 0, 0), new Vector3(0.004f, 0.0135f, -0.003f), new Vector3(-0.003f, 0.027f, 0.002f) }, 0.108f, 40f);
        // seven bread slices in a loose stack, not the loaf (Cor 12-02 #16); CookTableFood rests each on the one below
        Spots("breadslice", Marker(T(Next(0.14f), 0.15f)), Enumerable.Range(0, 7).Select(k => new Vector3(((k * 3) % 7 - 3) * 0.001f, 0, ((k * 2) % 5 - 2) * 0.0012f)).ToArray(), 0.115f, 7f);
        var j3b = Item("hamburger_buns", T(Next(0.22f), 0.15f), 25); j3b.name = "SCAN_buns"; Real(j3b, "hamburger_buns", Vector3.zero, 0.22f, Vector3.zero);
        Spots("corn", Marker(T(Next(0.2f), 0.15f)), new[] { new Vector3(0, 0, -0.05f), new Vector3(0.01f, 0, 0), new Vector3(-0.005f, 0, 0.05f) }, 0.18f);
        Spots("lettuce", Marker(T(Next(0.2f), 0.15f)), new[] { Vector3.zero }, 0.19f);
        Spots("tomato", Marker(T(Next(0.16f), 0.15f)), new[] { new Vector3(0, 0, -0.05f), new Vector3(0.03f, 0, 0), new Vector3(0, 0, 0.05f) }, 0.065f, 70f);
        Spots("potato", Marker(T(Next(0.2f), 0.15f)), new[] { new Vector3(-0.01f, 0, -0.065f), new Vector3(0.02f, 0, 0f), new Vector3(-0.015f, 0, 0.065f) }, new[] { 0.1f, 0.09f, 0.085f }, 50f);
        Spots("mushroom", Marker(T(Next(0.18f), 0.15f)), new[] { new Vector3(0, 0, -0.06f), new Vector3(0.04f, 0, -0.02f), new Vector3(0, 0, 0.02f), new Vector3(0.04f, 0, 0.06f) }, new[] { 0.05f, 0.056f, 0.062f, 0.068f }, 83f);
        foreach (var r in parent.GetComponentsInChildren<Transform>()) GameObjectUtility.SetStaticEditorFlags(r.gameObject, StaticEditorFlags.BatchingStatic);
        Debug.Log($"[Campsite] placeholders: {parent.childCount} items");
    }
}
