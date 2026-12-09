using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-02 round 3 #16: "the trees need collision". One static capsule per forest tree trunk (fir_v*, the camp's
// Foreground_A/B and the big tree), on the Environment layer so players stop at the bark. The trunk radius comes from
// the tree's own LOD0 bark mesh: the bark triangles are sliced at 2.0 and 2.5 m above the tree origin (above the
// root flares, below the first branches of the low-branched edge firs) and, per 22.5 degree sector round the axis,
// the nearest cut is the trunk surface; the median of those is the radius (fir_v1-6 ~0.85-1.05 m, fir_big ~2 m
// before its x2). Post pass for the final scene, after the roots are sunk: idempotent (replaces its own children).
public static class CampsiteTreeColliders
{
    public const string ChildName = "trunk_collider";
    const int EnvironmentLayer = 11;          // VRChat "Environment": collides with players and props
    static readonly float[] SliceAt = { 2.0f, 2.5f };
    const float Bottom = -3f, Top = 8f;       // tree-local metres: buried below the deepest sink, far over a jump

    [MenuItem("Campsite/Tree trunk colliders (open scene)")]
    public static void Apply()
    {
        var forest = GameObject.Find("Forest");
        if (forest == null) { Debug.LogWarning("[Campsite] tree colliders: no Forest in the open scene"); return; }
        var cache = new Dictionary<Mesh, (Vector2 c, float r)>();
        int n = 0, skipped = 0; float rMin = float.MaxValue, rMax = 0;
        foreach (Transform t in forest.transform)
        {
            if (t.position.x > 1000 || t.GetComponent<LODGroup>() == null) continue;
            if (!(t.name.StartsWith("fir_v") || t.name.StartsWith("Foreground") || t.name == "BigTree")) continue;
            for (int i = t.childCount - 1; i >= 0; i--) if (t.GetChild(i).name == ChildName) Object.DestroyImmediate(t.GetChild(i).gameObject);
            if (!Trunk(t, cache, out var c, out float r)) { skipped++; continue; }
            var g = new GameObject(ChildName) { layer = EnvironmentLayer };
            g.transform.SetParent(t, false);
            var cap = g.AddComponent<CapsuleCollider>();
            cap.direction = 1; cap.radius = r; cap.height = Top - Bottom;
            cap.center = new Vector3(c.x, (Top + Bottom) / 2, c.y);
            n++; float rw = r * t.lossyScale.x; rMin = Mathf.Min(rMin, rw); rMax = Mathf.Max(rMax, rw);
        }
        if (n > 0) EditorSceneManager.MarkSceneDirty(forest.scene);
        Debug.Log($"[Campsite] tree colliders: {n} trunk capsules (radius {rMin:F2}-{rMax:F2} m world), {skipped} trees without a bark mesh skipped");
    }

    // trunk axis and radius in the tree's unscaled local space, from its LOD0 bark submesh
    static bool Trunk(Transform t, Dictionary<Mesh, (Vector2, float)> cache, out Vector2 centre, out float radius)
    {
        centre = Vector2.zero; radius = 0;
        var lods = t.GetComponent<LODGroup>().GetLODs(); if (lods.Length == 0) return false;
        foreach (var r in lods[0].renderers)
        {
            var mf = r != null ? r.GetComponent<MeshFilter>() : null; if (mf == null || mf.sharedMesh == null) continue;
            if (cache.TryGetValue(mf.sharedMesh, out var hit)) { (centre, radius) = hit; return radius > 0; }
            var m = mf.sharedMesh;
            var toLocal = t.worldToLocalMatrix * mf.transform.localToWorldMatrix;   // renderer -> tree local (unscaled; the collider scales with the tree)
            Vector3[] vs = null; var tris = new List<int>();
            for (int i = 0; i < m.subMeshCount; i++)
            {
                var mat = i < r.sharedMaterials.Length ? r.sharedMaterials[i] : null;
                if (!(r.name.Contains("bark") || (mat != null && mat.name.Contains("bark")))) continue;
                tris.AddRange(m.GetTriangles(i));
            }
            if (tris.Count == 0) continue;
            vs = m.vertices.Select(v => toLocal.MultiplyPoint3x4(v)).ToArray();
            var radii = new List<float>(); var cs = new List<Vector2>();
            foreach (float h in SliceAt)
            {
                var pts = Slice(vs, tris, h);
                if (pts.Count < 8) continue;
                var c = Vector2.zero;
                for (int it = 0; it < 4; it++) { var sm = SectorMins(pts, c); c = sm.Aggregate(Vector2.zero, (a, p) => a + p.p) / sm.Count; }
                var mins = SectorMins(pts, c);
                radii.AddRange(mins.Select(p => p.d)); cs.Add(c);
            }
            if (radii.Count == 0) { cache[m] = (Vector2.zero, 0); continue; }
            radii.Sort();
            centre = cs.Aggregate(Vector2.zero, (a, p) => a + p) / cs.Count;
            radius = Mathf.Clamp(radii[radii.Count / 2], 0.2f, 3f);
            cache[m] = (centre, radius);
            return true;
        }
        return false;
    }

    // where the bark triangles cross the horizontal plane y = h (x, z of each crossing edge), within 8 m of the axis
    static List<Vector2> Slice(Vector3[] vs, List<int> tris, float h)
    {
        var pts = new List<Vector2>();
        for (int i = 0; i + 2 < tris.Count; i += 3)
            for (int e = 0; e < 3; e++)
            {
                var u = vs[tris[i + e]]; var v = vs[tris[i + (e + 1) % 3]];
                if ((u.y - h) * (v.y - h) >= 0) continue;
                float s = (h - u.y) / (v.y - u.y);
                var p = new Vector2(u.x + (v.x - u.x) * s, u.z + (v.z - u.z) * s);
                if (p.sqrMagnitude < 64) pts.Add(p);
            }
        return pts;
    }

    // the nearest crossing in each of 16 sectors round c: the trunk surface (branches and roots only add farther cuts)
    static List<(Vector2 p, float d)> SectorMins(List<Vector2> pts, Vector2 c)
    {
        const int S = 16; var best = new (Vector2 p, float d)?[S];
        foreach (var p in pts)
        {
            var q = p - c; float d = q.magnitude;
            int s = ((int)((Mathf.Atan2(q.y, q.x) + Mathf.PI) / (2 * Mathf.PI) * S)) % S;
            if (best[s] == null || d < best[s].Value.d) best[s] = (p, d);
        }
        return best.Where(b => b != null).Select(b => b.Value).ToList();
    }
}
