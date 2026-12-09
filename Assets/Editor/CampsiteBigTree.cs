using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// The big tree (Cor 12-02: twice as big). Its bark mesh holds six buttress roots that reach far past the trunk,
// so a radius check alone either leaves ferns and logs poking out of the roots or clears a bare disc. Place()
// scales and sinks it so no sunk root tip shows above the terrain; Measure() rasterizes the bark that stands
// above the ground (trunk and roots, up to LowBand) into 0.5 m cells; Inside() asks those cells; Clear() removes
// generated floor objects and terrain details that would end up inside the trunk or roots.
public static class CampsiteBigTree
{
    public const float Scale = 2f;
    // crown radius of fir_big at scale 1 is ~14.5 m (cards 10-30 m up); other trees keep clear of the crown
    public const float CanopyR = 14.5f * Scale;
    public static float TreeClear => CanopyR + 6f;
    const float Cell = 0.5f, LowBand = 6f;

    static HashSet<(int, int)> cells;
    static float reach;   // farthest occupied cell from the tree centre
    static Vector2 centre;

    public static void Place(Transform big, System.Func<float, float, float> groundY)
    {
        var bt = CampsiteLayout.BigTree;
        big.localScale = Vector3.one * Scale;
        big.SetPositionAndRotation(new Vector3(bt.x, groundY(bt.x, bt.y) - 0.3f * Scale, bt.y), Quaternion.Euler(0, 40, 0));
        // the roots are swept below the tree's origin and sink into the ground; on a slope the downhill tips can
        // come out above the terrain and float: lower the tree until every point under its origin is buried
        float worst = 0;
        foreach (var p in BarkPoints(big)) { var w = p.world; if (p.local.y < 0) worst = Mathf.Max(worst, w.y - groundY(w.x, w.z)); }
        if (worst > 0) big.position -= Vector3.up * Mathf.Min(worst + 0.05f, 3f * Scale);
        Debug.Log($"[Campsite] big tree x{Scale}: sunk {Mathf.Max(0, worst):F2} m extra so no root tip floats");
        Measure(big, groundY);
    }

    struct BarkPt { public Vector3 local, world; }
    static IEnumerable<BarkPt> BarkPoints(Transform big)
    {
        foreach (var (vs, tri) in Bark(big))
            foreach (int i in tri.Distinct())
                yield return new BarkPt { world = vs[i], local = big.InverseTransformPoint(vs[i]) };
    }
    // world-space vertices and bark triangles of LOD0. The tree LODs are merged into one mesh with submeshes
    // (bark, foliage, core), so the bark is found by material name, or by renderer name on unmerged trees.
    static IEnumerable<(Vector3[] vs, int[] tri)> Bark(Transform big)
    {
        var lg = big.GetComponent<LODGroup>();
        var rs = lg != null && lg.lodCount > 0 ? lg.GetLODs()[0].renderers : big.GetComponentsInChildren<Renderer>();
        foreach (var r in rs)
        {
            var mf = r != null ? r.GetComponent<MeshFilter>() : null; if (mf == null || mf.sharedMesh == null) continue;
            var m = mf.sharedMesh; Vector3[] vs = null;
            for (int i = 0; i < m.subMeshCount; i++)
            {
                var mat = i < r.sharedMaterials.Length ? r.sharedMaterials[i] : null;
                if (!(r.name.Contains("bark") || (mat != null && mat.name.Contains("bark")))) continue;
                if (vs == null) vs = m.vertices.Select(v => mf.transform.TransformPoint(v)).ToArray();
                yield return (vs, m.GetTriangles(i));
            }
        }
    }

    public static void Measure(Transform big, System.Func<float, float, float> groundY)
    {
        cells = new HashSet<(int, int)>(); centre = new Vector2(big.position.x, big.position.z); reach = 0;
        foreach (var (vs, tri) in Bark(big))
        {
            for (int i = 0; i < tri.Length; i += 3)
            {
                Vector3 a = vs[tri[i]], b = vs[tri[i + 1]], c = vs[tri[i + 2]];
                // a triangle counts when part of it is above the ground and not higher than the low band
                float ha = a.y - groundY(a.x, a.z), hb = b.y - groundY(b.x, b.z), hc = c.y - groundY(c.x, c.z);
                if (Mathf.Max(ha, Mathf.Max(hb, hc)) < -0.02f || Mathf.Min(ha, Mathf.Min(hb, hc)) > LowBand * Scale) continue;
                Raster(new Vector2(a.x, a.z), new Vector2(b.x, b.z), new Vector2(c.x, c.z));
            }
        }
        // the trunk is a hollow tube: its walls project to a ring, so fill the disc inside it (radius = the trunk
        // between the buttresses, 1.5-3 m up at scale 1)
        var radii = BarkPoints(big).Where(p => p.local.y > 1.5f && p.local.y < 3f).Select(p => new Vector2(p.local.x, p.local.z).magnitude * Scale).OrderBy(r => r).ToList();
        float trunkR = radii.Count > 0 ? radii[radii.Count / 10] : 2f * Scale;
        for (float x = -trunkR; x <= trunkR; x += Cell * 0.5f) for (float z = -trunkR; z <= trunkR; z += Cell * 0.5f)
            if (x * x + z * z <= trunkR * trunkR) cells.Add((Mathf.FloorToInt((centre.x + x) / Cell), Mathf.FloorToInt((centre.y + z) / Cell)));
        Debug.Log($"[Campsite] big tree trunk radius {trunkR:F1} m");
        foreach (var k in cells) reach = Mathf.Max(reach, (new Vector2((k.Item1 + 0.5f) * Cell, (k.Item2 + 0.5f) * Cell) - centre).magnitude);
        Debug.Log($"[Campsite] big tree footprint: {cells.Count} cells of {Cell} m, reach {reach:F1} m");
    }

    static void Raster(Vector2 a, Vector2 b, Vector2 c)
    {
        int x0 = Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) / Cell), x1 = Mathf.FloorToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) / Cell);
        int z0 = Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)) / Cell), z1 = Mathf.FloorToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y)) / Cell);
        for (int i = x0; i <= x1; i++) for (int j = z0; j <= z1; j++)
        {
            // cell overlaps the triangle: test the cell centre and corners, plus the vertices falling in the cell
            bool hit = false;
            for (int s = 0; s < 5 && !hit; s++)
            {
                var p = new Vector2((i + (s == 0 ? 0.5f : s % 2)) * Cell, (j + (s == 0 ? 0.5f : s / 3)) * Cell);
                hit = InTri(p, a, b, c);
            }
            if (!hit) foreach (var v in new[] { a, b, c }) if (Mathf.FloorToInt(v.x / Cell) == i && Mathf.FloorToInt(v.y / Cell) == j) { hit = true; break; }
            if (hit) cells.Add((i, j));
        }
    }
    static bool InTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
        float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
        float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
        bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
        return !(neg && pos);
    }

    static bool Ready()
    {
        if (cells != null) return true;
        // scenes built before this: measure the big tree that is in the open scene
        var big = GameObject.Find("BigTree");
        if (big == null) return false;
        var terrain = Object.FindObjectOfType<Terrain>();
        if (terrain == null) return false;
        Measure(big.transform, (x, z) => terrain.SampleHeight(new Vector3(x, 0, z)) + terrain.transform.position.y);
        return true;
    }
    public static void Reset() => cells = null;

    // is (x, z) within 'margin' metres of the trunk or a root that shows above the ground?
    public static bool Inside(float x, float z, float margin)
    {
        if (!Ready()) return CampsiteLayout.BigTreeDist(x, z) < 6 * Scale + margin;
        if ((new Vector2(x, z) - centre).magnitude > reach + margin + Cell) return false;
        int r = Mathf.CeilToInt(margin / Cell), ci = Mathf.FloorToInt(x / Cell), cj = Mathf.FloorToInt(z / Cell);
        for (int i = -r; i <= r; i++) for (int j = -r; j <= r; j++)
        {
            if (!cells.Contains((ci + i, cj + j))) continue;
            float dx = Mathf.Max(0, Mathf.Abs(i) - 1) * Cell, dz = Mathf.Max(0, Mathf.Abs(j) - 1) * Cell;
            if (dx * dx + dz * dz <= margin * margin) return true;
        }
        return false;
    }

    // remove generated floor objects, plant clumps, patches and trees that would stand inside the trunk or roots
    // (or, for trees, inside the crown), and terrain details on the roots. Run before the ground AO bake and the
    // floor cell merge. Other roots (kits from other threads) are only reported.
    public static void Clear(Terrain terrain)
    {
        if (!Ready()) { Debug.LogWarning("[Campsite] big tree: none in the scene, nothing cleared"); return; }
        var counts = new Dictionary<string, int>();
        void Count(string k) { counts.TryGetValue(k, out var n); counts[k] = n + 1; }
        foreach (var rootName in new[] { "ForestFloor", "GroundCoverTall", "CarpetPatches" })
        {
            var root = GameObject.Find(rootName); if (root == null) continue;
            foreach (var t in root.transform.Cast<Transform>().ToArray())
            {
                if ((new Vector2(t.position.x, t.position.z) - centre).magnitude > reach + 12) continue;
                var pts = CampsiteSeat.WorldFootprint(t).ToArray();
                if (pts.Length == 0) pts = new[] { t.position };
                float ex = Mathf.Max(pts.Max(p => p.x) - pts.Min(p => p.x), pts.Max(p => p.z) - pts.Min(p => p.z));
                int inside = pts.Count(p => Inside(p.x, p.z, 0.3f));
                // small things go if any of them is in a root; wide patches only when a good part of them is
                if (inside > 0 && (ex < 2.5f || inside > pts.Length * 0.2f)) { Object.DestroyImmediate(t.gameObject); Count(rootName); }
            }
        }
        var forest = GameObject.Find("Forest");
        if (forest != null)
            foreach (var t in forest.transform.Cast<Transform>().ToArray())
                if (t.name != "BigTree" && t.position.x < 1000 && ((new Vector2(t.position.x, t.position.z) - centre).magnitude < TreeClear || Inside(t.position.x, t.position.z, 2f)))
                { Object.DestroyImmediate(t.gameObject); Count("trees"); }
        // anything else on the footprint is someone else's kit: report it, don't touch it
        foreach (var g in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (new[] { "Forest", "ForestFloor", "GroundCoverTall", "CarpetPatches" }.Contains(g.name) || g.GetComponent<Terrain>() != null) continue;
            foreach (var r in g.GetComponentsInChildren<Renderer>())
            {
                var p = r.bounds.center;
                if (r.bounds.size.x < 60 && r.bounds.size.z < 60 && Inside(p.x, p.z, 0.3f)) Debug.LogWarning($"[Campsite] big tree: {g.name}/{r.name} stands in its roots (left alone)");
            }
        }
        if (terrain != null) counts["detail cells"] = ClearDetails(terrain);
        Debug.Log("[Campsite] big tree cleared: " + string.Join(", ", counts.Select(kv => kv.Key + " " + kv.Value)));
    }

    static int ClearDetails(Terrain terrain)
    {
        var td = terrain.terrainData; int res = td.detailResolution, n = 0;
        var tp = terrain.transform.position; var size = td.size;
        int I(float w, float o, float s) => Mathf.FloorToInt((w - o) / s * res);
        int x0 = Mathf.Clamp(I(centre.x - reach - 1, tp.x, size.x), 0, res - 1), x1 = Mathf.Clamp(I(centre.x + reach + 1, tp.x, size.x), 0, res - 1);
        int z0 = Mathf.Clamp(I(centre.y - reach - 1, tp.z, size.z), 0, res - 1), z1 = Mathf.Clamp(I(centre.y + reach + 1, tp.z, size.z), 0, res - 1);
        int w = x1 - x0 + 1, h = z1 - z0 + 1;
        var mask = new bool[h, w];
        for (int j = 0; j < h; j++) for (int i = 0; i < w; i++)
        {
            float x = tp.x + (x0 + i + 0.5f) / res * size.x, z = tp.z + (z0 + j + 0.5f) / res * size.z;
            mask[j, i] = Inside(x, z, 0.2f);
        }
        for (int l = 0; l < td.detailPrototypes.Length; l++)
        {
            var map = td.GetDetailLayer(x0, z0, w, h, l); bool changed = false;
            for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) if (mask[j, i] && map[j, i] != 0) { map[j, i] = 0; changed = true; n++; }
            if (changed) td.SetDetailLayer(x0, z0, l, map);
        }
        return n;
    }
}
