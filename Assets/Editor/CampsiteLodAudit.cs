// LOD audit (12-07 laptop perf, Cor: "find where to keep optimizing for weaker hardware"): for the ground-cover roots,
// per LOD level, which meshes make up the triangles (summed over all cells), and each mesh's own triangle count.
// Read-only: opens the scene, writes Campsite/renders/lodaudit.txt, changes nothing.
// Run: Unity -batchmode -quit -projectPath ... -executeMethod CampsiteLodAudit.Run
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class CampsiteLodAudit
{
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        var sb = new StringBuilder();
        foreach (var rootName in new[] { "CarpetPatches", "ForestFloor", "GroundCoverTall" })
        {
            var root = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == rootName);
            if (root == null) { sb.AppendLine(rootName + ": missing"); continue; }
            var groups = root.GetComponentsInChildren<LODGroup>(true);
            int maxL = groups.Max(g => g.lodCount);
            sb.AppendLine();
            sb.AppendLine(rootName + ": " + groups.Length + " LOD groups");
            for (int li = 0; li < maxL; li++)
            {
                var byMesh = new Dictionary<string, (int n, long tris, int one, string mat, bool shadow)>();
                foreach (var g in groups)
                {
                    var lods = g.GetLODs(); if (li >= lods.Length) continue;
                    foreach (var r in lods[li].renderers)
                    {
                        if (r == null) continue;
                        var mf = r.GetComponent<MeshFilter>(); var m = mf != null ? mf.sharedMesh : null; if (m == null) continue;
                        int t = 0; for (int s = 0; s < m.subMeshCount; s++) t += (int)(m.GetIndexCount(s) / 3);
                        string mat = string.Join("+", r.sharedMaterials.Where(x => x).Select(x => x.name + "(" + x.shader.name.Split('/').Last() + ")"));
                        bool sh = r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off;
                        byMesh[m.name] = byMesh.TryGetValue(m.name, out var v) ? (v.n + 1, v.tris + t, t, mat, sh || v.shadow) : (1, t, t, mat, sh);
                    }
                }
                long total = byMesh.Values.Sum(v => v.tris);
                sb.AppendLine("  L" + li + ": " + (total / 1e6).ToString("F2") + " M tris in the whole world");
                foreach (var kv in byMesh.OrderByDescending(k => k.Value.tris).Take(10))
                    sb.AppendLine("    " + kv.Key + ": x" + kv.Value.n + " at " + kv.Value.one + " tris = " + (kv.Value.tris / 1e6).ToString("F2") + " M  " + kv.Value.mat + (kv.Value.shadow ? " +shadow" : ""));
            }
        }
        System.IO.File.WriteAllText(@"D:\VRChat Worlds\Campsite\renders\lodaudit.txt", sb.ToString());
    }
}
