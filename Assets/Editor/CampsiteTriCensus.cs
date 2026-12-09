// Triangle census (12-07, Cor: "get full to at least 45"): from a standing spot, which LOD every LODGroup picks for a VR
// eye (vertical FOV, LOD bias) and how many triangles each scene root then draws inside the view, plus the renderers
// without a LODGroup. Read-only: opens the scene, writes Campsite/renders/tricensus.txt, changes nothing.
// Run: Unity -batchmode -projectPath ... -executeMethod CampsiteTriCensus.Run [-tcFov 100] [-tcBias 1]
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class CampsiteTriCensus
{
    public static void Run()
    {
        var args = System.Environment.GetCommandLineArgs();
        string Arg(string n, string d) { int i = System.Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length ? args[i + 1] : d; }
        float fov = float.Parse(Arg("-tcFov", "100"), System.Globalization.CultureInfo.InvariantCulture);
        float bias = float.Parse(Arg("-tcBias", "1"), System.Globalization.CultureInfo.InvariantCulture);
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        var shots = CampsiteBuild.TourShots().ToList();
        var desc = Object.FindObjectOfType<VRC.SDKBase.VRC_SceneDescriptor>();
        if (desc != null && desc.spawns != null && desc.spawns.Length > 0 && desc.spawns[0] != null)
        {
            var sp = desc.spawns[0];
            shots.Insert(0, new CampsiteBuild.TourShot { name = "bus_seat", pos = sp.position + Vector3.up * 1.2f, target = sp.position + Vector3.up * 1.2f + sp.forward * 10f });
        }
        var lodRenderers = new HashSet<Renderer>();
        var groups = Object.FindObjectsOfType<LODGroup>();
        foreach (var g in groups) foreach (var l in g.GetLODs()) foreach (var r in l.renderers) if (r != null) lodRenderers.Add(r);
        var loose = Object.FindObjectsOfType<Renderer>().Where(r => r.enabled && r.gameObject.activeInHierarchy && !lodRenderers.Contains(r) && (r is MeshRenderer || r is SkinnedMeshRenderer)).ToArray();
        var triCache = new Dictionary<Mesh, long>();
        long Tris(Renderer r)
        {
            Mesh m = r is SkinnedMeshRenderer sk ? sk.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
            if (m == null) return 0;
            if (!triCache.TryGetValue(m, out long t)) { t = 0; for (int s = 0; s < m.subMeshCount; s++) t += (long)m.GetIndexCount(s) / 3; triCache[m] = t; }
            return t;
        }
        string RootOf(Transform t) { while (t.parent != null) t = t.parent; return t.name; }
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"vertical fov {fov}, lod bias {bias}; per root: triangles drawn (LOD0 / LOD1 / LOD2+ groups), one eye, frustum culled only");
        var cam = new GameObject("tc").AddComponent<Camera>();
        cam.fieldOfView = fov; cam.aspect = 1f; cam.farClipPlane = 260f; cam.nearClipPlane = 0.05f;
        float tanHalf = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
        foreach (var s in shots.Where(x => x.name == "bus_seat" || x.name == "camp" || x.name.Contains("bus")).Take(3))
        {
            cam.transform.position = s.pos; cam.transform.rotation = Quaternion.LookRotation(s.target - s.pos);
            var planes = GeometryUtility.CalculateFrustumPlanes(cam);
            var byRoot = new Dictionary<string, long[]>();
            void Add(string root, int slot, long t) { if (!byRoot.TryGetValue(root, out var a)) byRoot[root] = a = new long[4]; a[slot] += t; a[3] += t; }
            foreach (var g in groups)
            {
                if (!g.gameObject.activeInHierarchy || !g.enabled) continue;
                var lods = g.GetLODs();
                Vector3 wc = g.transform.TransformPoint(g.localReferencePoint);
                float scale = Mathf.Max(Mathf.Abs(g.transform.lossyScale.x), Mathf.Abs(g.transform.lossyScale.y), Mathf.Abs(g.transform.lossyScale.z));
                float size = g.size * scale;
                float d = Vector3.Distance(cam.transform.position, wc);
                float h = size / (2f * Mathf.Max(d, 0.01f) * tanHalf) * bias;
                int pick = -1;
                for (int i = 0; i < lods.Length; i++) if (h >= lods[i].screenRelativeTransitionHeight) { pick = i; break; }
                if (pick < 0) continue;
                foreach (var r in lods[pick].renderers)
                    if (r != null && r.enabled && r.gameObject.activeInHierarchy && GeometryUtility.TestPlanesAABB(planes, r.bounds))
                        Add(RootOf(r.transform), Mathf.Min(pick, 2), Tris(r));
            }
            foreach (var r in loose)
                if (GeometryUtility.TestPlanesAABB(planes, r.bounds) && Vector3.Distance(cam.transform.position, r.bounds.center) < 260f + r.bounds.extents.magnitude)
                    Add(RootOf(r.transform), 0, Tris(r));
            long total = byRoot.Values.Sum(a => a[3]);
            sb.AppendLine($"\n{s.name} at {s.pos}: {total / 1e6:F2} M triangles");
            foreach (var kv in byRoot.OrderByDescending(k => k.Value[3]).Take(14))
                sb.AppendLine($"  {kv.Key,-28} {kv.Value[3] / 1e6,6:F2} M   ({kv.Value[0] / 1e6:F2} / {kv.Value[1] / 1e6:F2} / {kv.Value[2] / 1e6:F2})");
        }
        // terrain details are not counted (instanced by the terrain itself)
        System.IO.File.WriteAllText("../renders/tricensus.txt", sb.ToString());
        Debug.Log("[TriCensus]\n" + sb);
    }
}

public static class CampsiteForestPeek
{
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        var sb = new System.Text.StringBuilder();
        foreach (var rn in new[] { "Forest", "CarpetPatches" })
        {
            var root = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().First(g => g.name == rn);
            sb.AppendLine($"{rn}: active {root.activeSelf}, children {root.transform.childCount}, LODGroups {root.GetComponentsInChildren<LODGroup>(true).Length}, renderers {root.GetComponentsInChildren<Renderer>(true).Length} (enabled+active {root.GetComponentsInChildren<Renderer>(false).Count(r => r.enabled)})");
            foreach (Transform c in root.transform.Cast<Transform>().Take(6))
            {
                var g = c.GetComponent<LODGroup>();
                sb.AppendLine($"  {c.name} active {c.gameObject.activeSelf} kids {c.childCount} lod {(g != null ? string.Join(",", g.GetLODs().Select(l => l.screenRelativeTransitionHeight.ToString("F3") + ":" + l.renderers.Length)) + " size " + g.size : "-")} rend {(c.GetComponent<Renderer>() != null ? c.GetComponent<Renderer>().GetType().Name : "-")}");
                foreach (Transform cc in c.Cast<Transform>().Take(4)) { var mf = cc.GetComponent<MeshFilter>(); var lg = cc.GetComponent<LODGroup>(); sb.AppendLine($"     {cc.name} kids {cc.childCount} mesh {(mf && mf.sharedMesh ? mf.sharedMesh.name + " " + mf.sharedMesh.vertexCount : "-")} lod {(lg ? lg.GetLODs().Length + " size " + lg.size : "-")}"); }
            }
        }
        Debug.Log("[Peek]\n" + sb);
        System.IO.File.WriteAllText("../renders/peek.txt", sb.ToString());
    }
}
