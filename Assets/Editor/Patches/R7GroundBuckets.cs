using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-03: holey buckets half-buried in the ground off to the sides of the trail, not pickups. Copies of the tree
// buckets (LoreKit/TreeBuckets, holed body + bail, LOD group) without the nail, sunk 35-60 % of their height at a
// tilt. Rebuilt in LoreKit/GroundBuckets on every run (deterministic), does not save.
public static class R7GroundBuckets
{
    const int Count = 24;

    [MenuItem("Campsite/Patches/R7GroundBuckets")]
    public static string Apply()
    {
        var kit = GameObject.Find("LoreKit"); var tb = GameObject.Find("LoreKit/TreeBuckets");
        if (kit == null || tb == null || tb.transform.childCount == 0) return "[R7GroundBuckets] no tree bucket to copy";
        var old = kit.transform.Find("GroundBuckets"); if (old != null) Object.DestroyImmediate(old.gameObject);
        var root = new GameObject("GroundBuckets").transform; root.SetParent(kit.transform, false);
        var proto = tb.transform.GetChild(0).gameObject;
        var terr = Terrain.activeTerrain; float Gy(float x, float z) => terr.SampleHeight(new Vector3(x, 0, z)) + terr.transform.position.y;
        var pts = CampsiteLayout.Trail.pts; int n = pts.Count;
        var rng = new System.Random(4207); float R() => (float)rng.NextDouble();
        int placed = 0, skipped = 0;
        for (int k = 0; k < Count * 14 && placed < Count; k++)
        {
            int i = (int)(R() * (n - 2)) + 1; i = Mathf.Clamp(i, 1, n - 2);
            var dir = (pts[i + 1] - pts[i - 1]).normalized; var nrm = new Vector2(-dir.y, dir.x) * (R() < 0.5f ? 1 : -1);
            var p2 = pts[i] + nrm * (1.6f + R() * 2.2f) + dir * (R() - 0.5f) * 2f;
            if (CampsiteLayout.TrailDist(p2.x, p2.y) < 1.3f || CampsiteLayout.LakeE(p2.x, p2.y) < 1.15f
                || CampsiteLayout.River.Dist(p2.x, p2.y) < CampsiteLayout.RiverHalfWidth + 1.5f || CampsiteBigTree.Inside(p2.x, p2.y, 1f)
                || CampsiteLayout.CampDist(p2.x, p2.y) < 14f) { skipped++; continue; }
            float y = Gy(p2.x, p2.y);
            // slope: skip steep spots; no trunks/rocks/buildings in the way
            float slope = Mathf.Max(Mathf.Abs(Gy(p2.x + 0.4f, p2.y) - Gy(p2.x - 0.4f, p2.y)), Mathf.Abs(Gy(p2.x, p2.y + 0.4f) - Gy(p2.x, p2.y - 0.4f))) / 0.8f;
            if (slope > 0.6f) { skipped++; continue; }
            bool blocked = false;
            foreach (var c in Physics.OverlapSphere(new Vector3(p2.x, y + 0.3f, p2.y), 0.3f)) if (!(c is TerrainCollider)) { blocked = true; break; }
            if (blocked) { skipped++; continue; }
            bool near = false; foreach (Transform o in root) if ((new Vector2(o.position.x, o.position.z) - p2).magnitude < 6f) near = true;
            if (near) { skipped++; continue; }
            var g = Object.Instantiate(proto, root); g.name = "GroundBucket_" + placed.ToString("00");
            var nail = g.transform.Find("nail"); if (nail != null) Object.DestroyImmediate(nail.gameObject);
            var bail = g.transform.Find("bucket/bail"); var bail1 = g.transform.Find("bucket/bail_lod1");
            float bailX = 200f + R() * 80f; if (bail) bail.localEulerAngles = new Vector3(bailX, 0, 0); if (bail1) bail1.localEulerAngles = new Vector3(bailX, 0, 0);
            float sink = 0.37f * (0.35f + R() * 0.25f), tilt = 8f + R() * 27f;
            g.transform.rotation = Quaternion.Euler(0, R() * 360f, 0) * Quaternion.Euler(tilt, 0, 0);
            g.transform.position = new Vector3(p2.x, y - sink, p2.y);
            GameObjectUtility.SetStaticEditorFlags(g, StaticEditorFlags.BatchingStatic);
            placed++;
        }
        // clear the plants right round each bucket so it reads from the trail: terrain details within 0.9 m, fern clumps and
        // tall cover whose centre is within 1.1 m
        int det = 0, objs = 0; var td = terr.terrainData; var tpos = terr.transform.position; int res = td.detailResolution;
        float sx = td.size.x / res, sz = td.size.z / res;
        foreach (Transform b in root)
        {
            var c = b.position; const float Rd = 0.9f;
            int x0 = Mathf.Clamp(Mathf.FloorToInt((c.x - Rd - tpos.x) / sx), 0, res - 1), x1 = Mathf.Clamp(Mathf.CeilToInt((c.x + Rd - tpos.x) / sx), 0, res - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((c.z - Rd - tpos.z) / sz), 0, res - 1), z1 = Mathf.Clamp(Mathf.CeilToInt((c.z + Rd - tpos.z) / sz), 0, res - 1);
            for (int L = 0; L < td.detailPrototypes.Length; L++)
            {
                var map = td.GetDetailLayer(x0, z0, x1 - x0 + 1, z1 - z0 + 1, L); bool ch = false;
                for (int j = 0; j <= z1 - z0; j++) for (int i2 = 0; i2 <= x1 - x0; i2++)
                {
                    float wx = tpos.x + (x0 + i2 + 0.5f) * sx, wz = tpos.z + (z0 + j + 0.5f) * sz;
                    if (new Vector2(wx - c.x, wz - c.z).magnitude < Rd && map[j, i2] != 0) { det += map[j, i2]; map[j, i2] = 0; ch = true; }
                }
                if (ch) td.SetDetailLayer(x0, z0, L, map);
            }
            foreach (var rootName in new[] { "ForestFloor", "GroundCoverTall" })
            {
                var g = GameObject.Find(rootName); if (g == null) continue;
                var kill = new List<GameObject>();
                foreach (Transform t in g.transform) { if (t.name.StartsWith("FloorCells")) continue; var q = t.position; if (new Vector2(q.x - c.x, q.z - c.z).magnitude < 1.1f) kill.Add(t.gameObject); }
                foreach (var k2 in kill) Object.DestroyImmediate(k2); objs += kill.Count;
            }
        }
        EditorUtility.SetDirty(td);
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        return $"[R7GroundBuckets] cleared {det} detail plants and {objs} clumps round them; {placed} buckets half-buried beside the trail ({skipped} spots rejected)";
    }
}
