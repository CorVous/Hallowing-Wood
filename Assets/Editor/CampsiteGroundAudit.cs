using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Reports objects that float above or sink into the terrain. For each "item" (a direct child of a kit root,
// or a lone renderer), it compares the bottom of its renderer bounds with the terrain under it.
// Batch: -executeMethod CampsiteGroundAudit.Run [-auditScene Assets/...unity]  -> Campsite/_ground_audit.txt
public static class CampsiteGroundAudit
{
    static readonly string[] Skip = { "Forest", "GroundCoverTall", "CarpetPatches", "LodLineup", "Water", "Sky", "Sun", "Weather" };

    public static void Run()
    {
        var args = System.Environment.GetCommandLineArgs();
        int i = System.Array.IndexOf(args, "-auditScene");
        string scene = i >= 0 ? args[i + 1] : "Assets/Campsite/TestForestVRC.unity";
        EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);
        var txt = Report();
        File.WriteAllText(Path.GetFullPath(Path.Combine(Application.dataPath, "../../_ground_audit.txt")), scene + "\n" + txt);
        Debug.Log(txt);
    }

    public static string Report(float tol = 0.06f)
    {
        var t = Terrain.activeTerrain ?? Object.FindObjectOfType<Terrain>();
        var sb = new StringBuilder();
        float TY(Vector3 p) => t.SampleHeight(p) + t.transform.position.y;
        // terrain vs the generator's formula
        float worst = 0; Vector3 wp = default;
        for (float x = -280; x <= 280; x += 7) for (float z = -280; z <= 280; z += 7)
        {
            float d = TY(new Vector3(x, 0, z)) - CampsiteBuild.GroundY(x, z);
            if (Mathf.Abs(d) > Mathf.Abs(worst)) { worst = d; wp = new Vector3(x, 0, z); }
        }
        sb.AppendLine($"terrain minus GroundY: worst {worst:F3} m at {wp}");

        // every object's footprint (its lowest vertices): how far its worst point floats over the terrain
        CampsiteSeat.ClearCache();
        foreach (var root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (Skip.Contains(root.name) && root.name != "GroundCoverTall" && root.name != "CarpetPatches" || root.GetComponent<Terrain>()) continue;
            var items = new List<Transform>();
            foreach (Transform c in root.transform)
            {
                if (c.position.x > 1000) continue;
                if (c.GetComponent<Renderer>() == null && c.GetComponent<LODGroup>() == null && c.childCount > 0 && c.GetComponentsInChildren<LODGroup>().Length > 1)
                    foreach (Transform cc in c) items.Add(cc);
                else if (c.name == "RoadProps") foreach (Transform cc in c) items.Add(cc);
                else items.Add(c);
            }
            var rows = new List<(float f, string line)>();
            foreach (var it in items)
            {
                if (!it.gameObject.activeInHierarchy) continue;
                var rs = it.GetComponentsInChildren<Renderer>(false); if (rs.Length == 0) continue;
                var b0 = rs[0].bounds; foreach (var r in rs) b0.Encapsulate(r.bounds);
                if (b0.size.y > 6) continue;
                float f = CampsiteSeat.Float(it, (x, z) => TY(new Vector3(x, 0, z)));
                rows.Add((f, $"  float {f,6:F2}  h {b0.size.y:F2}  at {it.position.x:F1},{it.position.z:F1}  {AnimationUtility.CalculateTransformPath(it, null)}"));
            }
            if (rows.Count == 0) continue;
            sb.AppendLine($"{root.name}: {rows.Count} items, {rows.Count(r => r.f > 0.1f)} float > 0.1 m, {rows.Count(r => r.f > 0.3f)} > 0.3 m, max {rows.Max(r => r.f):F2}");
            foreach (var r in rows.OrderByDescending(r => r.f).Take(8)) sb.AppendLine(r.line);
        }
        return sb.ToString();
    }
}
