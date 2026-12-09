using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Cor 12-04 (VR playtest): "make sure the fire ring rocks are all the same color, and scatter them throughout the
// forest"; "the rocks don't look like they come from the Pacific Northwest".
//  Look     The fire ring rocks were R9World's whole Poly Haven rocks with their own scan maps: two different rocks
//           (fr_rocks_a, Namaqualand: orange lichen; fr_rocks_b, boulders: brown), so a pile of them had two colours,
//           neither PNW. Now every renderer that draws them (the shack's FireRocks pool and its copies, FireManager.rocks,
//           and with RingsToo the stone rings of the camp, the 15 drive-in sites and the host pad) uses one material,
//           cf_basalt_rock (Campsite/Prop Fade, Light Volumes aware): ambientCG Rock 050 (CC0), a dark grey basalt,
//           1k albedo + normal. The scans' UVs belong to their own maps, so each rock mesh gets a copy with box-projected
//           UVs (each triangle mapped from the side it faces, TileM metres per texture repeat, the same density on every
//           rock whatever its scale): Assets/CampfireTent/Generated/r31_basalt_<mesh>.asset. Same shapes, same colliders.
//  Scatter  Scatter more loose fire ring rocks (copies of the pool's rocks, each a full working pickup), one by one
//           through the forest: on the terrain (the first thing under it, so not on a log or a boulder), not in the
//           river or the lake, Clear metres off every trail, road and footpath, out of the walk-in camp, the big tree's
//           roots and every building and site, on slopes under 32 degrees, nothing within half a metre, Spacing metres
//           apart. Each sits on the ground, turned and tipped to the slope, 2 cm into it, held still (DigLoot) until first
//           picked up. Registered where the pool's rocks are: FireManager.rocks (a ring of them makes a fire ring), the
//           tents' hammer lists (they drive stakes), the ground watch.
// Idempotent: rocks already basalt are left, the scatter is done once (R31Placed/ForestFireRocks). Does not save.
public static class R9FireRocks
{
    const string Tex = "Assets/CampfireTent/Textures/rock050_";
    const string MatPath = "Assets/CampfireTent/Generated/cf_basalt_rock.mat";
    const string MeshPrefix = "r31_basalt_";
    const string MeshDir = "Assets/CampfireTent/Generated/";
    const float TileM = 0.8f;         // metres of rock per texture repeat
    const bool RingsToo = true;       // the stone fire rings get the same rock (false: only the loose pickups)
    public const int Scatter = 40;
    const float Spacing = 14f, Clear = 3.5f;
    static readonly string[] OldMats = { "fr_rocks_a", "fr_rocks_b" };

    public static string Apply()
    {
        R9Place.Begin();
        R9Place.Try("look", Look);
        R9Place.Try("scatter", ScatterRocks);
        R9Place.Register();
        return R9Place.End("R9FireRocks");
    }

    // ============================================================================================================ look
    static Material Basalt()
    {
        foreach (var (kind, normal) in new[] { ("albedo", false), ("normal", true) })
        {
            var ti = AssetImporter.GetAtPath(Tex + kind + ".jpg") as TextureImporter;
            if (ti == null) { R9Place.log.Add($"WARNING {Tex}{kind}.jpg missing"); return null; }
            bool ch = false;
            if (normal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ch = true; }
            if (ti.maxTextureSize != 1024) { ti.maxTextureSize = 1024; ch = true; }
            if (!ti.mipmapEnabled) { ti.mipmapEnabled = true; ch = true; }
            if (ch) ti.SaveAndReimport();
        }
        var shader = Shader.Find("Campsite/Prop Fade");
        if (shader == null) { R9Place.log.Add("WARNING shader Campsite/Prop Fade missing"); return null; }
        var m = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, MatPath); }
        m.shader = shader;
        m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(Tex + "albedo.jpg")); m.color = Color.white;
        m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Tex + "normal.jpg")); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP");
        m.SetFloat("_Glossiness", 0.18f); m.SetFloat("_Metallic", 0f);
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    static void Look()
    {
        var mat = Basalt(); if (mat == null) return;
        var fm = Object.FindObjectOfType<FireManager>(true);
        if (fm != null) R9Place.Pull(fm);
        var pickupRoots = new HashSet<Transform>();
        if (fm != null && fm.rocks != null) foreach (var r in fm.rocks) if (r != null) pickupRoots.Add(r);
        var pool = Object.FindObjectsOfType<VRCObjectPool>(true).FirstOrDefault(p => p.name == "FireRocks");
        if (pool != null && pool.Pool != null) foreach (var g in pool.Pool) if (g != null) pickupRoots.Add(g.transform);
        bool IsPickupRock(Transform t) { for (var p = t; p != null; p = p.parent) if (pickupRoots.Contains(p)) return true; return false; }

        // the renderers that draw the old rock materials (or ours, from a run that was cut short)
        var rs = new List<MeshRenderer>();
        foreach (var r in Object.FindObjectsOfType<MeshRenderer>(true))
        {
            var ms = r.sharedMaterials;
            if (!ms.Any(m => m != null && OldMats.Contains(m.name))) continue;
            if (!RingsToo && !IsPickupRock(r.transform)) continue;
            rs.Add(r);
        }
        int already = Object.FindObjectsOfType<MeshRenderer>(true).Count(r => r.sharedMaterial == mat);
        // one box-mapped copy per rock mesh, at the average scale it is drawn at
        var byMesh = new Dictionary<Mesh, List<MeshRenderer>>();
        foreach (var r in rs)
        {
            var mf = r.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
            if (!byMesh.TryGetValue(mf.sharedMesh, out var l)) byMesh[mf.sharedMesh] = l = new List<MeshRenderer>();
            l.Add(r);
        }
        int made = 0, reused = 0, pickups = 0, rings = 0;
        foreach (var kv in byMesh)
        {
            var src = kv.Key;
            float sc = kv.Value.Average(r => { var s = r.transform.lossyScale; return (Mathf.Abs(s.x) + Mathf.Abs(s.y) + Mathf.Abs(s.z)) / 3f; });
            string path = MeshDir + MeshPrefix + src.name + ".asset";
            var bm = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (bm == null) { bm = BoxMapped(src, sc / TileM); bm.name = MeshPrefix + src.name; AssetDatabase.CreateAsset(bm, path); made++; }
            else reused++;
            foreach (var r in kv.Value)
            {
                var mf = r.GetComponent<MeshFilter>();
                mf.sharedMesh = bm; EditorUtility.SetDirty(mf);
                r.sharedMaterials = Enumerable.Repeat(mat, bm.subMeshCount).ToArray(); EditorUtility.SetDirty(r);
                if (IsPickupRock(r.transform)) pickups++; else rings++;
            }
        }
        AssetDatabase.SaveAssets();
        R9Place.log.Add($"look: {pickups} loose rock renderers and {rings} ring renderers now basalt ({byMesh.Count} meshes: {made} box-mapped, {reused} reused); {already} were basalt already; rings {(RingsToo ? "included" : "left as they were")}");
    }

    // a copy of `src` whose UV0 is box-projected: each triangle from the axis its face points along (uv = position x
    // uvPerUnit, a different offset per axis so the sides don't repeat each other); normals kept, tangents remade
    static Mesh BoxMapped(Mesh src, float uvPerUnit)
    {
        var v = src.vertices; var n = src.normals; bool hasN = n != null && n.Length == v.Length;
        var outV = new List<Vector3>(); var outN = new List<Vector3>(); var outU = new List<Vector2>();
        var key = new Dictionary<(int, int), int>();
        var subs = new List<List<int>>();
        Vector2[] off = { new Vector2(0.37f, 0.11f), new Vector2(0.73f, 0.59f), new Vector2(0.19f, 0.83f) };
        for (int s = 0; s < src.subMeshCount; s++)
        {
            var t = src.GetTriangles(s); var o = new List<int>(t.Length);
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                var fn = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
                float ax = Mathf.Abs(fn.x), ay = Mathf.Abs(fn.y), az = Mathf.Abs(fn.z);
                int axis = ax >= ay && ax >= az ? 0 : (ay >= az ? 1 : 2);
                int side = axis * 2 + (fn[axis] >= 0 ? 1 : 0);
                for (int k = 0; k < 3; k++)
                {
                    int vi = t[i + k];
                    if (!key.TryGetValue((vi, side), out int ni))
                    {
                        ni = outV.Count; key[(vi, side)] = ni;
                        var p = v[vi];
                        Vector2 uv = axis == 0 ? new Vector2(p.z, p.y) : axis == 1 ? new Vector2(p.x, p.z) : new Vector2(p.x, p.y);
                        if ((side & 1) == 0) uv.x = -uv.x;   // the far sides not mirrored
                        outV.Add(p); outN.Add(hasN ? n[vi] : Vector3.up); outU.Add(uv * uvPerUnit + off[axis]);
                    }
                    o.Add(ni);
                }
            }
            subs.Add(o);
        }
        var m = new Mesh();
        if (outV.Count > 65000) m.indexFormat = IndexFormat.UInt32;
        m.SetVertices(outV); m.SetNormals(outN); m.SetUVs(0, outU);
        m.subMeshCount = subs.Count;
        for (int s = 0; s < subs.Count; s++) m.SetTriangles(subs[s], s);
        if (!hasN) m.RecalculateNormals();
        m.RecalculateBounds(); m.RecalculateTangents();
        return m;
    }

    // ============================================================================================================ scatter
    static void ScatterRocks()
    {
        var log = R9Place.log;
        var holder = R9Place.Holder("ForestFireRocks", out bool fresh);
        if (!fresh) { log.Add($"scatter: {holder.childCount} rocks already in the forest ({R9Place.PathOf(holder)}): left as they are"); return; }
        var fm = Object.FindObjectOfType<FireManager>(true);
        if (fm == null) { log.Add("scatter: WARNING no FireManager"); return; }
        R9Place.Pull(fm);
        // the pool's rocks to copy, one of each shape first
        var srcs = (fm.rocks ?? new Transform[0]).Where(t => t != null && t.GetComponent<VRCPickup>() != null && t.GetComponentInChildren<MeshFilter>(true) != null).Select(t => t.gameObject).ToList();
        if (srcs.Count == 0) { log.Add("scatter: WARNING FireManager.rocks has no rock pickups to copy"); return; }
        srcs = srcs.GroupBy(g => g.GetComponentInChildren<MeshFilter>(true).sharedMesh).SelectMany(gr => gr.Select((g, i) => (g, i))).OrderBy(x => x.i).Select(x => x.g).ToList();

        var t = R9Place.Terr(); var tp = t.transform.position; var size = t.terrainData.size;
        const float Margin = 45f;   // the wrap bands at the terrain's edge
        // what to keep away from: buildings, the road props (sites, signs, the bus), staged things, the lore kit
        var keepOut = new List<Bounds>();
        var bk = R9Place.Root("BuildingsKit");   // whole buildings, 4 m round them
        if (bk != null) foreach (Transform c in bk.transform) if (R9Place.RBounds(c, out var b)) { b.Expand(8f); keepOut.Add(b); }
        foreach (var rootName in new[] { "StageCamp", "LoreKit", "Placeholders" })   // holders spread over the map: each thing on its own
        {
            var r = R9Place.Root(rootName); if (r == null) continue;
            foreach (var mr in r.GetComponentsInChildren<MeshRenderer>(true)) { var b = mr.bounds; if (b.size.magnitude > 60f) continue; b.Expand(3f); keepOut.Add(b); }
        }
        var rp = R9Place.Find("Roads/RoadProps");
        if (rp != null) foreach (Transform c in rp) if (R9Place.RBounds(c, out var b)) { b.Expand(4f); keepOut.Add(b); }
        bool Out(Vector3 p) { foreach (var b in keepOut) { if (p.x > b.min.x && p.x < b.max.x && p.z > b.min.z && p.z < b.max.z) return true; } return false; }

        var rng = new System.Random(3112);
        var placed = new List<Vector3>(); var why = new Dictionary<string, int>();
        void No(string k) { why[k] = why.TryGetValue(k, out int n) ? n + 1 : 1; }
        int tries = 0;
        while (placed.Count < Scatter && tries < 20000)
        {
            tries++;
            float x = tp.x + Margin + (float)rng.NextDouble() * (size.x - 2 * Margin), z = tp.z + Margin + (float)rng.NextDouble() * (size.z - 2 * Margin);
            if (placed.Any(q => (q.x - x) * (q.x - x) + (q.z - z) * (q.z - z) < Spacing * Spacing)) { No("spacing"); continue; }
            if (R9Place.InWater(x, z)) { No("water"); continue; }
            if (CampsiteLayout.TrailDist(x, z) < Clear || CampsiteRoads.Edge(x, z) < Clear) { No("trail/road"); continue; }
            if (CampsiteLayout.CampDist(x, z) < 24f) { No("walk-in camp"); continue; }
            if (CampsiteBigTree.Inside(x, z, 2f)) { No("big tree"); continue; }
            var p = new Vector3(x, R9Place.TY(x, z), z);
            if (Out(p)) { No("building/site"); continue; }
            var nrm = R9Place.TNormal(x, z);
            if (nrm.y < 0.85f) { No("steep"); continue; }
            if (!R9Place.TerrainFirst(x, z)) { No("not on the terrain (log, boulder, deck)"); continue; }
            if (Physics.OverlapSphere(p + Vector3.up * 0.45f, 0.5f, ~0, QueryTriggerInteraction.Ignore).Any(c => !(c is TerrainCollider))) { No("something within 0.5 m"); continue; }

            var src = srcs[placed.Count % srcs.Count];
            var g = R9Place.CloneOne(src, holder, $"fire_rock_forest_{placed.Count + 1:00}");
            g.SetActive(true);
            var tilt = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, nrm), 0.7f);
            g.transform.rotation = tilt * Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
            g.transform.position = p + Vector3.up * 0.5f;
            R9Place.SeatOnTerrain(g.transform, 0.02f);
            var rb = g.GetComponent<Rigidbody>(); if (rb != null) { rb.position = g.transform.position; rb.rotation = g.transform.rotation; }
            R9Place.Pin(g);
            placed.Add(g.transform.position);
        }
        var b0 = placed.Count > 0 ? new Bounds(placed[0], Vector3.zero) : new Bounds();
        foreach (var q in placed) b0.Encapsulate(q);
        log.Add($"scatter: {placed.Count} of {Scatter} rocks placed ({srcs.Count} pool rocks copied in turn) after {tries} tries, spread x {b0.min.x:F0}..{b0.max.x:F0}, z {b0.min.z:F0}..{b0.max.z:F0}"
                + "; turned down: " + string.Join(", ", why.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + " " + kv.Value)));
        if (placed.Count < Scatter) log.Add($"scatter: WARNING only {placed.Count} spots found");
    }
}
