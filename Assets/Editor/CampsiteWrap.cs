using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// "Lost in the woods" (Cor 12-02): walking out past a wrap line brings you back in on the opposite side.
//
// The wrap line is |x| or |z| = W (285 m); the terrain runs on to Â±300, so 15 m of real ground lies past every line.
// For the jump to change nothing around the player, the ground within 15 m of the line on one side must equal the
// ground within 15 m of the opposite line:
//   - west band = east band shifted by -P (P = 2W = 570 m) and lifted K = 17.1 m (the map tilts 0.03 down to the east:
//     instead of forcing both edges to one height, which would mean a 17 m climb in 30 m, the jump itself moves the
//     player up or down by K, see CampsiteWrapper.liftX);
//   - north band = south band shifted by +P (no tilt north-south: no lift).
// The east and south sides keep their own ground. The copy is exact within Zone (15 m) of the line on the copied side
// (x <= -270, z >= 270) and eases back to the original ground over the next Blend (30 m) metres inward, except on and
// beside the graded roads (kept as they are inside the blend: their meshes are built from the ungraded ground).
// Corners follow from applying the two copies one after the other.
//
// What the copy erases: the river enters the map through the west band (z ~ -241) and leaves it through the north band
// (x ~ 178). Its channel fades out across the blend (a dry gravel bed rising to the forest floor) and its water ends
// where the bed meets the water level, before the dense edge fog; see RiverHasWater. The park road leaves through the
// east band (z ~ -251) and enters through the south band (x ~ -245): its graded bed is copied with the ground, and its
// asphalt strip is copied as a stub (RoadStubs) into the opposite band, so a walker on the road keeps road underfoot.
//
// Seeing past the terrain edge: the dense edge fog (CampsiteWrapper.ApplyFog, ~10 m visibility at the line, 40 m at
// 60 m in) plus a fog box grown to Â±360 m (the void past Â±300 is fog, not sky).
public static class CampsiteWrap
{
    public const float W = 285f;            // wrap line
    public const float P = 2 * W;           // period, 570 m
    public const float Zone = 15f;          // exact copy this far inside the copied side's line (the terrain ends 15 m past it)
    public const float Blend = 30f;         // ...then back to the own ground over this many metres
    public const float K = 0.03f * P;       // west band minus east band (CampsiteBuild.Tilt: -0.03 x)
    public const float Dz = 0f;             // north band minus south band
    public const float Hysteresis = 1f;
    const float Half = 300f;                // terrain half size (CampsiteGround.Size / 2)
    const string Dir = "Assets/Campsite/";

    // ---- ground --------------------------------------------------------------------------------------------------
    // share of the copy: west side (from the east) and north side (from the south)
    public static float TX(float x, float z) => x >= 0 ? 0f : Weight(x + W, x, z);
    public static float TZ(float x, float z) => z <= 0 ? 0f : Weight(W - z, x, z);

    static float Weight(float a, float x, float z)
    {
        if (a <= Zone) return 1f;
        if (a >= Zone + Blend) return 0f;
        float t = 1f - Mathf.SmoothStep(0f, 1f, (a - Zone) / Blend);
        // graded roads and their banks stay as built inside the blend (fully copied again toward the periodic zone)
        float re = CampsiteRoads.Edge(x, z);
        if (re < 20f)
        {
            float keep = Mathf.SmoothStep(0f, 1f, (re - 9f) / 8f);
            float zoneNear = 1f - Mathf.SmoothStep(0f, 1f, (a - Zone) / 10f);
            t *= keep + (1f - keep) * zoneNear;
        }
        return t;
    }

    static float CopyX(System.Func<float, float, float> g, float x, float z)
    {
        float t = TX(x, z);
        if (t <= 0f) return g(x, z);
        float c = g(x + P, z) + K;
        return t >= 1f ? c : Mathf.Lerp(g(x, z), c, t);
    }

    // the ground made periodic across the wrap lines (g: CampsiteBuild's ground before the wrap)
    public static float Periodic(System.Func<float, float, float> g, float x, float z)
    {
        float t = TZ(x, z);
        if (t <= 0f) return CopyX(g, x, z);
        float c = CopyX(g, x, z - P) + Dz;
        return t >= 1f ? c : Mathf.Lerp(CopyX(g, x, z), c, t);
    }

    static bool IsCopied(float x, float z) => x <= -W + Zone || z >= W - Zone;

    // ---- trees ---------------------------------------------------------------------------------------------------
    // Poisson trees stop at Â±280. Fill the east and south strips out to the terrain edge (spacing checked across the
    // wrap too), then make the copied bands' trees copies of their sources (same prefab, turn and size), so the trees
    // around a player do not change at the jump. Called right after the forest is placed.
    public static int Trees(Transform forest, System.Func<float, float, float> gy)
    {
        const float R = 6.8f;   // the forest's Poisson spacing
        var trees = forest.Cast<Transform>().Where(t => t.name.StartsWith("fir_v")).ToList();
        var prefabOf = new Dictionary<string, GameObject>();
        foreach (var t in trees)
            if (!prefabOf.ContainsKey(t.name)) { var p = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject); if (p) prefabOf[t.name] = p; }
        var inner = new[] { "fir_v4", "fir_v5", "fir_v6" }.Where(prefabOf.ContainsKey).Select(n => prefabOf[n]).ToArray();
        if (inner.Length == 0) inner = prefabOf.Values.ToArray();
        if (inner.Length == 0) { Debug.LogWarning("[Campsite] wrap: no fir prefabs under Forest"); return 0; }

        int removed = 0;
        foreach (var t in trees.Where(t => IsCopied(t.position.x, t.position.z)).ToArray()) { trees.Remove(t); Object.DestroyImmediate(t.gameObject); removed++; }

        const float C = 8f;
        var hash = new Dictionary<(int, int), List<Vector2>>();
        (int, int) Key(Vector2 p) => (Mathf.FloorToInt(p.x / C), Mathf.FloorToInt(p.y / C));
        void Put(Vector2 p) { var k = Key(p); if (!hash.TryGetValue(k, out var l)) hash[k] = l = new List<Vector2>(); l.Add(p); }
        bool Near(Vector2 p, float r)
        {
            var k = Key(p);
            for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++)
                if (hash.TryGetValue((k.Item1 + a, k.Item2 + b), out var l))
                    foreach (var q in l) if ((q - p).sqrMagnitude < r * r) return true;
            return false;
        }
        foreach (var t in trees) Put(new Vector2(t.position.x, t.position.z));

        var rng = new System.Random(285);
        int added = 0;
        var offs = new[] { Vector2.zero, new Vector2(-P, 0), new Vector2(0, P), new Vector2(-P, P) };   // the spot itself and its images across the lines
        for (int k = 0; k < 60000; k++)
        {
            float x, z;
            if (rng.NextDouble() < 0.5) { x = 278f + (float)rng.NextDouble() * 22f; z = -Half + (float)rng.NextDouble() * 2 * Half; }
            else { x = -Half + (float)rng.NextDouble() * 2 * Half; z = -Half + (float)rng.NextDouble() * 22f; }
            if (IsCopied(x, z) || x > Half - 0.5f || z < -Half + 0.5f) continue;
            var p = new Vector2(x, z);
            if (offs.Any(o => Near(p + o, R))) continue;
            if (CampsiteLayout.TrailDist(x, z) < 2.8f || CampsiteRoads.Edge(x, z) < 4.5f || CampsiteLayout.River.Dist(x, z) < CampsiteLayout.RiverHalfWidth + 4
                || CampsiteLayout.LakeE(x, z) < 1.12f) continue;
            var g = Place(forest, inner[rng.Next(inner.Length)], x, z, Quaternion.Euler(0, (float)rng.NextDouble() * 360, 0), Vector3.one * (0.84f + (float)rng.NextDouble() * 0.46f), gy);
            trees.Add(g.transform); Put(p); added++;
        }

        int copies = 0, skipped = 0;
        foreach (var t in trees.ToArray())
        {
            float x = t.position.x, z = t.position.z;
            bool sx = x >= W - Zone, sz = z <= -W + Zone;
            if (!sx && !sz) continue;
            var prefab = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject); if (!prefab) continue;
            var dests = new List<Vector2>();
            if (sx) dests.Add(new Vector2(x - P, z));
            if (sz) dests.Add(new Vector2(x, z + P));
            if (sx && sz) dests.Add(new Vector2(x - P, z + P));
            foreach (var d in dests)
            {
                if (Near(d, 4.5f)) { skipped++; continue; }   // a real tree just inside the copied band's inner edge
                Place(forest, prefab, d.x, d.y, t.rotation, t.localScale, gy).name = t.name;
                copies++;
            }
        }
        Debug.Log($"[Campsite] wrap trees: {removed} removed from the copied bands, {added} added out to the edge, {copies} copies ({skipped} skipped beside real trees)");
        return added + copies - removed;
    }

    static GameObject Place(Transform parent, GameObject prefab, float x, float z, Quaternion rot, Vector3 scale, System.Func<float, float, float> gy)
    {
        var g = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        g.transform.SetPositionAndRotation(new Vector3(x, gy(x, z) - 0.15f, z), rot);
        g.transform.localScale = scale;
        CampsiteTreeSeat.SinkTree(g.transform, gy);
        return g;
    }

    // ---- after the scene is dressed ------------------------------------------------------------------------------
    public static void Build()
    {
        var terrain = Object.FindObjectOfType<Terrain>();
        if (terrain)
        {
            PeriodicSplat(terrain);
            PeriodicDetails(terrain);
        }
        ClipRiver();
        RoadStubs();
        FogBox();
        PlaceWrapper();
        foreach (var st in Object.FindObjectsOfType<VRC.SDK3.Components.VRCStation>(true))
        {
            var p = st.transform.position;
            if (Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.z)) > W - 25) Debug.LogWarning("[Campsite] wrap: a station within 25 m of a wrap line: " + st.name);
        }
    }

    static float X0(Terrain t) => t.transform.position.x;
    static float Z0(Terrain t) => t.transform.position.z;

    static float Bilinear(float[,,] a, int res, float fi, float fj, int l)
    {
        fi = Mathf.Clamp(fi, 0, res - 1.001f); fj = Mathf.Clamp(fj, 0, res - 1.001f);
        int i = (int)fi, j = (int)fj; float u = fi - i, v = fj - j;
        return Mathf.Lerp(Mathf.Lerp(a[j, i, l], a[j, i + 1, l], u), Mathf.Lerp(a[j + 1, i, l], a[j + 1, i + 1, l], u), v);
    }

    // ground textures: the same copy as the heights (the west band from the east one, then the north from the south)
    static void PeriodicSplat(Terrain terrain)
    {
        var td = terrain.terrainData;
        int res = td.alphamapResolution, L = td.alphamapLayers; float size = td.size.x, x0 = X0(terrain), z0 = Z0(terrain);
        float Fi(float x) => (x - x0) / size * res - 0.5f;
        var a = td.GetAlphamaps(0, 0, res, res);
        for (int pass = 0; pass < 2; pass++)
        {
            var src = (float[,,])a.Clone();
            int n = 0;
            for (int j = 0; j < res; j++) for (int i = 0; i < res; i++)
            {
                float x = x0 + size * (i + 0.5f) / res, z = z0 + size * (j + 0.5f) / res;
                float t = pass == 0 ? TX(x, z) : TZ(x, z);
                if (t <= 0f) continue;
                float sx = Mirror(pass == 0 ? x + P : x), sz = Mirror(pass == 0 ? z : z - P);
                for (int l = 0; l < L; l++) a[j, i, l] = Mathf.Lerp(src[j, i, l], Bilinear(src, res, Fi(sx), Fi(sz), l), t);
                n++;
            }
        }
        td.SetAlphamaps(0, 0, a);
        EditorUtility.SetDirty(td);
    }

    // the blend zone's source lies up to 30 m past the terrain's end, where there is no paint: read it mirrored back
    // across the edge (continuous there; the copy's share falls off the deeper it reads)
    static float Mirror(float v) => v > Half ? 2 * Half - v : v < -Half ? -2 * Half - v : v;

    static float Hash01(int i, int j) { unchecked { uint h = (uint)(i * 73856093) ^ (uint)(j * 19349663); h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15; return (h & 0xffffff) / 16777216f; } }

    // terrain plants: each texel takes the source texel's counts with probability = the copy's share
    static void PeriodicDetails(Terrain terrain)
    {
        var td = terrain.terrainData;
        int res = td.detailResolution, layers = td.detailPrototypes.Length; if (res <= 0 || layers == 0) return;
        float size = td.size.x, x0 = X0(terrain), z0 = Z0(terrain);
        var maps = Enumerable.Range(0, layers).Select(l => td.GetDetailLayer(0, 0, res, res, l)).ToArray();
        int Idx(float x) => Mathf.Clamp(Mathf.RoundToInt((x - x0) / size * res - 0.5f), 0, res - 1);
        for (int pass = 0; pass < 2; pass++)
        {
            var src = maps.Select(m => (int[,])m.Clone()).ToArray();
            for (int j = 0; j < res; j++) for (int i = 0; i < res; i++)
            {
                float x = x0 + size * (i + 0.5f) / res, z = z0 + size * (j + 0.5f) / res;
                float t = pass == 0 ? TX(x, z) : TZ(x, z);
                if (t <= 0f || Hash01(i + pass * 7919, j) >= t) continue;
                int si = pass == 0 ? Idx(Mirror(x + P)) : i, sj = pass == 0 ? j : Idx(Mirror(z - P));
                for (int l = 0; l < layers; l++) maps[l][j, i] = src[l][sj, si];
            }
        }
        for (int l = 0; l < layers; l++) td.SetDetailLayer(0, 0, l, maps[l]);
        EditorUtility.SetDirty(td);
    }

    // ---- river: its water ends where the copy has lifted the bed to the water level ------------------------------
    static bool[] riverWet;
    // true where CampsiteBuild's river ribbon still carries water (for Ambience: no river sound past the water's end)
    public static bool RiverHasWater(int i)
    {
        if (riverWet == null || riverWet.Length != CampsiteLayout.River.pts.Count) riverWet = RiverWet();
        return i >= 0 && i < riverWet.Length && riverWet[i];
    }

    static bool[] RiverWet()
    {
        var rp = CampsiteLayout.River.pts; int n = rp.Count; var ok = new bool[n];
        bool Inner(int i) => TX(rp[i].x, rp[i].y) <= 0f && TZ(rp[i].x, rp[i].y) <= 0f && Mathf.Abs(rp[i].x) < Half && Mathf.Abs(rp[i].y) < Half;
        bool Wet(int i)
        {
            if (Inner(i)) return true;
            if (Mathf.Abs(rp[i].x) >= Half || Mathf.Abs(rp[i].y) >= Half || TX(rp[i].x, rp[i].y) > 0.9f || TZ(rp[i].x, rp[i].y) > 0.9f) return false;
            return CampsiteBuild.GroundY(rp[i].x, rp[i].y) < CampsiteBuild.RiverWater(i) - 0.05f;
        }
        int a = -1, b = -1;
        for (int i = 0; i < n; i++) if (Inner(i)) { if (a < 0) a = i; b = i; }
        if (a < 0) return ok;
        for (int i = a; i <= b; i++) ok[i] = true;
        for (int i = a - 1; i >= 0 && Wet(i); i--) ok[i] = true;
        for (int i = b + 1; i < n && Wet(i); i++) ok[i] = true;
        return ok;
    }

    static void ClipRiver()
    {
        riverWet = null;
        var go = GameObject.Find("Water/River"); var mf = go ? go.GetComponent<MeshFilter>() : null;
        if (!mf || !mf.sharedMesh) { Debug.Log("[Campsite] wrap: no river ribbon"); return; }
        var mesh = mf.sharedMesh; int n = CampsiteLayout.River.pts.Count;
        if (mesh.vertexCount != n * 2) { Debug.LogWarning("[Campsite] wrap: river ribbon layout changed, not clipped"); return; }
        var tri = new List<int>(); int first = -1, last = -1;
        for (int i = 1; i < n; i++)
        {
            if (!RiverHasWater(i - 1) || !RiverHasWater(i)) continue;
            int k = (i - 1) * 2; tri.AddRange(new[] { k, k + 2, k + 1, k + 1, k + 2, k + 3 });
            if (first < 0) first = i - 1; last = i;
        }
        mesh.SetTriangles(tri, 0); mesh.RecalculateBounds(); EditorUtility.SetDirty(mesh);
        var rp = CampsiteLayout.River.pts;
        Debug.Log($"[Campsite] wrap: river water from {(first >= 0 ? rp[first].ToString() : "-")} to {(last >= 0 ? rp[last].ToString() : "-")} ({n} samples)");
    }

    // ---- roads: the asphalt within 15 m of the east and south lines, copied into the opposite bands ---------------
    static void RoadStubs()
    {
        foreach (var old in Object.FindObjectsOfType<Transform>(true).Where(t => t && t.parent == null && t.name == "WrapRoadStubs").ToArray()) Object.DestroyImmediate(old.gameObject);
        var roads = GameObject.Find("Roads"); if (!roads) return;
        var root = new GameObject("WrapRoadStubs").transform;
        // source test (centroid), offset
        var shifts = new (System.Func<Vector3, bool> src, Vector3 off)[] {
            (c => c.x >= W - Zone && c.x <= Half && c.z > -W + Zone && c.z < W - Zone && c.z >= -Half, new Vector3(-P, K, 0)),
            (c => c.z <= -W + Zone && c.z >= -Half && c.x > -W + Zone && c.x < W - Zone, new Vector3(0, Dz, P)),
            (c => c.x >= W - Zone && c.x <= Half && c.z <= -W + Zone && c.z >= -Half, new Vector3(-P, K + Dz, P)) };
        int made = 0, tris = 0;
        foreach (var mf in roads.GetComponentsInChildren<MeshFilter>(true))
        {
            var mr = mf.GetComponent<MeshRenderer>(); var mesh = mf.sharedMesh;
            if (!mr || !mesh || !mesh.isReadable) continue;
            if (!mr.sharedMaterials.Any(m => m && m.shader && m.shader.name == "Campsite/Road")) continue;
            var l2w = mf.transform.localToWorldMatrix;
            var wv = mesh.vertices.Select(v => l2w.MultiplyPoint3x4(v)).ToArray();
            if (!wv.Any(v => Mathf.Abs(v.x) > W - Zone - 2 || Mathf.Abs(v.z) > W - Zone - 2)) continue;
            foreach (var (src, off) in shifts)
            {
                var subs = new List<int[]>(); bool any = false;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    var t = mesh.GetTriangles(s); var keep = new List<int>();
                    for (int q = 0; q < t.Length; q += 3)
                        if (src((wv[t[q]] + wv[t[q + 1]] + wv[t[q + 2]]) / 3f)) keep.AddRange(new[] { t[q], t[q + 1], t[q + 2] });
                    subs.Add(keep.ToArray()); any |= keep.Count > 0;
                }
                if (!any) continue;
                var copy = CopyMesh(mesh, l2w, off, subs, "wrap_road_" + made);
                var g = new GameObject("wrap_" + mf.name); g.transform.SetParent(root, false); g.layer = mf.gameObject.layer;
                g.AddComponent<MeshFilter>().sharedMesh = copy;
                var r = g.AddComponent<MeshRenderer>(); r.sharedMaterials = mr.sharedMaterials;
                r.shadowCastingMode = ShadowCastingMode.Off; r.lightProbeUsage = mr.lightProbeUsage; r.reflectionProbeUsage = mr.reflectionProbeUsage;
                g.AddComponent<MeshCollider>().sharedMesh = copy;   // players walk on the road, as on the real one
                GameObjectUtility.SetStaticEditorFlags(g, StaticEditorFlags.BatchingStatic);
                made++; tris += subs.Sum(x => x.Length) / 3;
            }
        }
        for (int i = made; i < made + 64; i++) if (AssetDatabase.LoadAssetAtPath<Mesh>(Dir + "Generated/wrap_road_" + i + ".asset") != null) AssetDatabase.DeleteAsset(Dir + "Generated/wrap_road_" + i + ".asset");
        Debug.Log($"[Campsite] wrap: {made} road stub meshes, {tris} triangles");
    }

    static Mesh CopyMesh(Mesh src, Matrix4x4 l2w, Vector3 off, List<int[]> subs, string name)
    {
        var used = new SortedSet<int>(subs.SelectMany(s => s)); var map = new Dictionary<int, int>(); int k = 0;
        foreach (int u in used) map[u] = k++;
        var idx = used.ToArray();
        var path = Dir + "Generated/" + name + ".asset";
        var m = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (m == null) { m = new Mesh(); AssetDatabase.CreateAsset(m, path); }
        m.Clear(); m.indexFormat = idx.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        var v = src.vertices; m.vertices = idx.Select(i => l2w.MultiplyPoint3x4(v[i]) + off).ToArray();
        var nrm = src.normals; if (nrm.Length == v.Length) m.normals = idx.Select(i => l2w.MultiplyVector(nrm[i]).normalized).ToArray();
        var tan = src.tangents; if (tan.Length == v.Length) m.tangents = idx.Select(i => { var t3 = l2w.MultiplyVector(new Vector3(tan[i].x, tan[i].y, tan[i].z)).normalized; return new Vector4(t3.x, t3.y, t3.z, tan[i].w); }).ToArray();
        var col = src.colors; if (col.Length == v.Length) m.colors = idx.Select(i => col[i]).ToArray();
        for (int ch = 0; ch < 4; ch++)
        {
            var uv = new List<Vector4>(); src.GetUVs(ch, uv);
            if (uv.Count == v.Length) m.SetUVs(ch, idx.Select(i => uv[i]).ToList());
        }
        m.subMeshCount = subs.Count;
        for (int s = 0; s < subs.Count; s++) m.SetTriangles(subs[s].Select(i => map[i]).ToArray(), s);
        m.RecalculateBounds(); EditorUtility.SetDirty(m);
        return m;
    }

    // ---- fog box: past the terrain's end on every side, so the void beyond it is fog, not sky ---------------------
    static void FogBox()
    {
        const float want = 2 * (Half + 60f);
        var done = new HashSet<Transform>();
        foreach (var mgr in Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b != null && b.GetType().Name == "VolumetricFogManager"))
        {
            var so = new SerializedObject(mgr); var fv = so.FindProperty("FogVolume");
            var box = fv != null && fv.objectReferenceValue is Transform t ? t : mgr.transform;
            if (!done.Add(box)) continue;
            var ls = box.lossyScale; var s = box.localScale;
            if (ls.x < want) s.x *= want / Mathf.Max(ls.x, 1e-3f);
            if (ls.z < want) s.z *= want / Mathf.Max(ls.z, 1e-3f);
            box.localScale = s; EditorUtility.SetDirty(box);
            Debug.Log($"[Campsite] wrap: fog box {box.name} now {box.lossyScale}");
        }
    }

    // ---- the runtime wrapper (U#, local only) -------------------------------------------------------------------
    static void PlaceWrapper()
    {
        const string asset = Dir + "Scripts/CampsiteWrapper.asset";
        foreach (var old in Object.FindObjectsOfType<Transform>(true).Where(t => t && t.parent == null && t.name == "CampsiteWrapper").ToArray()) Object.DestroyImmediate(old.gameObject);
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(asset) == null) { Debug.LogWarning("[Campsite] wrap: " + asset + " missing (add CampsiteWrapper to CampsiteVRC.ProgramAssets), no wrapper placed"); return; }
        var go = new GameObject("CampsiteWrapper");
        var w = go.AddUdonSharpComponent<CampsiteWrapper>();
        w.line = W; w.hysteresis = Hysteresis; w.period = P; w.liftX = K; w.liftZ = Dz;
        var mgr = Object.FindObjectsOfType<MonoBehaviour>(true).FirstOrDefault(b => b != null && b.GetType().Name == "VolumetricFogManager");
        w.fog = mgr ? mgr.GetComponents<VRC.Udon.UdonBehaviour>().FirstOrDefault() : null;
        if (w.fog == null) Debug.Log("[Campsite] wrap: no RED_SIM fog, the wrapper only wraps");
        UdonSharpEditorUtility.CopyProxyToUdon(w);
    }
}
