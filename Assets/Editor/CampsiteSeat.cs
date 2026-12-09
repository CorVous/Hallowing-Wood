using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Seats ground objects on uneven ground. A shared clump mesh (ferns, shrubs, carpet patches) or a long log is flat
// in its own space; placed by its centre height on a slope, the downhill side floats. Seat() finds the object's
// footprint (the lowest vertices, one per 35 cm cell), tilts it toward the best-fit ground plane (up to maxTilt)
// and drops it until no footprint point is above the ground. It returns how deep the most buried point ends up,
// so callers can try another yaw or skip the spot.
public static class CampsiteSeat
{
    static readonly Dictionary<Object, Vector3[]> cache = new Dictionary<Object, Vector3[]>();
    public static void ClearCache() => cache.Clear();

    // footprint points in the root's local space (unscaled)
    public static Vector3[] Footprint(GameObject root)
    {
        var key = (Object)PrefabUtility.GetCorrespondingObjectFromSource(root) ?? root;
        if (cache.TryGetValue(key, out var pts)) return pts;
        var mfs = new List<MeshFilter>();
        var lg = root.GetComponent<LODGroup>();
        if (lg != null && lg.lodCount > 0)
            foreach (var r in lg.GetLODs()[0].renderers) { if (r != null && r.GetComponent<MeshFilter>()) mfs.Add(r.GetComponent<MeshFilter>()); }
        if (mfs.Count == 0) mfs.AddRange(root.GetComponentsInChildren<MeshFilter>(false).Where(m => m.GetComponent<Renderer>() != null && m.GetComponent<Renderer>().enabled
                                                                                                    && m.GetComponent<Renderer>().shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly));
        var w2l = root.transform.worldToLocalMatrix;
        var all = new List<Vector3>();
        // root space without its own scale, so the cache works for every instance scale
        var unscale = Matrix4x4.Scale(root.transform.localScale);
        foreach (var mf in mfs)
        {
            if (mf.sharedMesh == null) continue;
            var m = unscale * w2l * mf.transform.localToWorldMatrix;
            foreach (var v in mf.sharedMesh.vertices) all.Add(m.MultiplyPoint3x4(v));
        }
        if (all.Count == 0) { cache[key] = pts = new Vector3[0]; return pts; }
        float minY = all.Min(p => p.y), maxY = all.Max(p => p.y);
        // long things (fallen trunks, timbers): a trunk is never straight, so the lowest 10% only finds one bend and the
        // rest of the log floated. Take the lowest point of every 35 cm slice along its length instead.
        float ex = all.Max(p => p.x) - all.Min(p => p.x), ez = all.Max(p => p.z) - all.Min(p => p.z);
        if (Mathf.Max(ex, ez) > 2.5f * Mathf.Max(Mathf.Min(ex, ez), 0.01f) && Mathf.Max(ex, ez) > 1f)
        {
            bool alongX = ex >= ez; var slices = new Dictionary<int, Vector3>();
            foreach (var p in all)
            {
                int k = Mathf.FloorToInt((alongX ? p.x : p.z) / 0.35f);
                if (!slices.TryGetValue(k, out var q) || p.y < q.y) slices[k] = p;
            }
            cache[key] = pts = slices.Values.ToArray();
            return pts;
        }
        float band = Mathf.Clamp((maxY - minY) * 0.1f, 0.05f, 0.25f);
        var cells = new Dictionary<(int, int), Vector3>();
        const float C = 0.35f;
        foreach (var p in all)
        {
            if (p.y > minY + band) continue;
            var k = (Mathf.FloorToInt(p.x / C), Mathf.FloorToInt(p.z / C));
            if (!cells.TryGetValue(k, out var q) || p.y < q.y) cells[k] = p;
        }
        pts = cells.Values.ToArray();
        if (pts.Length > 96) { var step = pts.Length / 96f; pts = Enumerable.Range(0, 96).Select(i => pts[(int)(i * step)]).ToArray(); }
        cache[key] = pts;
        return pts;
    }

    // ground: height at (x, z). baseRot: the object's own rotation before the slope tilt (yaw, small random lean).
    // sink: how far the highest footprint point goes under. Returns the depth of the most buried footprint point.
    public static float Seat(Transform t, System.Func<float, float, float> ground, Quaternion baseRot, float maxTilt, float sink = 0.02f)
    {
        var fp = Footprint(t.gameObject);
        var pos = t.position;
        if (fp.Length == 0) { t.SetPositionAndRotation(new Vector3(pos.x, ground(pos.x, pos.z) - sink, pos.z), baseRot); return 0; }
        var s = t.localScale;
        Vector3 W(Quaternion r, Vector3 p) => r * Vector3.Scale(p, s);
        // best-fit plane h = a*dx + b*dz + c under the footprint
        Quaternion rot = baseRot;
        if (maxTilt > 0 && fp.Length >= 3)
        {
            double sxx = 0, sxz = 0, szz = 0, sxh = 0, szh = 0, sh = 0, sx = 0, sz = 0; int n = fp.Length;
            foreach (var p in fp)
            {
                var o = W(baseRot, p); float h = ground(pos.x + o.x, pos.z + o.z);
                sxx += o.x * o.x; sxz += o.x * o.z; szz += o.z * o.z; sxh += o.x * h; szh += o.z * h; sx += o.x; sz += o.z; sh += h;
            }
            // centre the sums
            double mx = sx / n, mz = sz / n, mh = sh / n;
            double cxx = sxx - n * mx * mx, cxz = sxz - n * mx * mz, czz = szz - n * mz * mz, cxh = sxh - n * mx * mh, czh = szh - n * mz * mh;
            double det = cxx * czz - cxz * cxz;
            if (det > 1e-6)
            {
                float a = (float)((cxh * czz - czh * cxz) / det), b = (float)((czh * cxx - cxh * cxz) / det);
                var nrm = new Vector3(-a, 1, -b).normalized;
                float ang = Vector3.Angle(Vector3.up, nrm);
                var tilt = Quaternion.FromToRotation(Vector3.up, nrm);
                if (ang > maxTilt) tilt = Quaternion.Slerp(Quaternion.identity, tilt, maxTilt / ang);
                rot = tilt * baseRot;
            }
        }
        // drop until every footprint point is at or under the ground; the footprint moves a little with the tilt
        float y = float.MaxValue; var hs = new float[fp.Length]; var os = new Vector3[fp.Length];
        for (int i = 0; i < fp.Length; i++)
        {
            os[i] = W(rot, fp[i]); hs[i] = ground(pos.x + os[i].x, pos.z + os[i].z);
            y = Mathf.Min(y, hs[i] - os[i].y);
        }
        y -= sink;
        float buried = 0;
        for (int i = 0; i < fp.Length; i++) buried = Mathf.Max(buried, hs[i] - (y + os[i].y));
        t.SetPositionAndRotation(new Vector3(pos.x, y, pos.z), rot);
        return buried;
    }

    // tries a few yaws (turning the object a quarter at a time) and keeps the one that buries least
    public static float SeatBestYaw(Transform t, System.Func<float, float, float> ground, Quaternion baseRot, float maxTilt, float sink = 0.02f, int tries = 4)
    {
        float best = float.MaxValue; Quaternion bestRot = baseRot;
        var pos = t.position;
        for (int i = 0; i < tries; i++)
        {
            var r = Quaternion.Euler(0, 360f / tries * i, 0) * baseRot;
            t.position = pos;
            float b = Seat(t, ground, r, maxTilt, sink);
            if (b < best - 1e-3f) { best = b; bestRot = r; }
            if (b < 0.1f) break;
        }
        t.position = pos;
        return Seat(t, ground, bestRot, maxTilt, sink);
    }

    // footprint points of a placed object in world space
    public static IEnumerable<Vector3> WorldFootprint(Transform t)
    {
        var m = Matrix4x4.TRS(t.position, t.rotation, t.lossyScale);
        return Footprint(t.gameObject).Select(p => m.MultiplyPoint3x4(p));
    }

    // worst floating footprint point of a placed object, measured against a ground function
    public static float Float(Transform t, System.Func<float, float, float> ground)
    {
        var fp = Footprint(t.gameObject); float worst = float.MinValue;
        var m = Matrix4x4.TRS(t.position, t.rotation, t.lossyScale);
        foreach (var p in fp) { var w = m.MultiplyPoint3x4(p); worst = Mathf.Max(worst, w.y - ground(w.x, w.z)); }
        return fp.Length == 0 ? 0 : worst;
    }

    // re-seat the ground cover and forest floor of the open scene on its terrain (after a terrain change);
    // menu: Campsite > Re-seat ground objects on the terrain
    [MenuItem("Campsite/Re-seat ground objects on the terrain")]
    public static void ReseatOpenScene()
    {
        var terrain = Terrain.activeTerrain ?? Object.FindObjectOfType<Terrain>();
        if (terrain == null) { Debug.LogWarning("[Seat] no terrain"); return; }
        float G(float x, float z) => terrain.SampleHeight(new Vector3(x, 0, z)) + terrain.transform.position.y;
        ClearCache();
        int n = 0;
        foreach (var rootName in new[] { "ForestFloor", "GroundCoverTall", "CarpetPatches" })
        {
            var root = GameObject.Find(rootName); if (root == null) continue;
            foreach (Transform c in root.transform)
            {
                if (c.position.x > 1000) continue;   // the LOD line-up
                Undo.RecordObject(c, "Re-seat");
                float tilt = rootName == "CarpetPatches" ? 35 : TiltFor(c.name);
                Seat(c, G, Quaternion.Euler(0, c.eulerAngles.y, 0), tilt, SinkFor(c.name));
                n++;
            }
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        Debug.Log("[Seat] re-seated " + n + " objects");
    }

    // fallen logs that run into a standing trunk in an already built scene: turn them clear, or remove them.
    // The generator does the same check (CampsiteGround.Scatter); this fixes scenes built before it.
    public static int ClearLogsFromTrunks(UnityEngine.SceneManagement.Scene scene, float gap = 1.7f)
    {
        var roots = scene.GetRootGameObjects();
        var forest = roots.FirstOrDefault(g => g.name == "Forest"); var floor = roots.FirstOrDefault(g => g.name == "ForestFloor");
        var terrain = roots.Select(g => g.GetComponentInChildren<Terrain>()).FirstOrDefault(t => t != null);
        if (forest == null || floor == null || terrain == null) { Debug.LogWarning("[Seat] logs: scene has no Forest/ForestFloor/Terrain"); return -1; }
        float G(float x, float z) => terrain.SampleHeight(new Vector3(x, 0, z)) + terrain.transform.position.y;
        var trees = forest.transform.Cast<Transform>().Where(t => t.position.x < 1000).Select(t => new Vector2(t.position.x, t.position.z)).ToList();
        bool Clear(Vector3 q) => !CampsiteBigTree.Inside(q.x, q.z, 1.5f) && trees.All(t => (t - new Vector2(q.x, q.z)).sqrMagnitude >= gap * gap);
        int turned = 0, removed = 0;
        foreach (var log in floor.transform.Cast<Transform>().Where(t => t.name.StartsWith("dead_tree_trunk")).ToArray())
        {
            if (WorldFootprint(log).All(Clear)) continue;
            var yaw = log.eulerAngles.y; bool ok = false;
            foreach (float turn in new[] { 20f, -20f, 40f, -40f, 65f, -65f, 90f })
            {
                Seat(log, G, Quaternion.Euler(0, yaw + turn, 0), TiltFor(log.name), 0.12f);
                if (WorldFootprint(log).All(Clear)) { ok = true; break; }
            }
            if (ok) turned++; else { Object.DestroyImmediate(log.gameObject); removed++; }
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log($"[Seat] logs clear of trunks: {turned} turned, {removed} removed");
        return turned * 1000 + removed;
    }

    // how far each kind of floor object may lean with the slope: plants stay fairly upright, logs and rocks follow it
    public static float TiltFor(string name)
    {
        if (name.Contains("sapling")) return 6;
        if (name.Contains("trunk") || name.Contains("log") || name.Contains("branch")) return 30;
        if (name.Contains("rock") || name.Contains("stump")) return 15;
        return 20;   // ferns, shrubs, nettles
    }
    public static float SinkFor(string name) => name.Contains("rock") ? 0.12f : name.Contains("stump") ? 0.1f : 0.03f;
}
