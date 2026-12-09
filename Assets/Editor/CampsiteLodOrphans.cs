// Check (12-07): renderers under the ground-cover roots that no LODGroup controls (they would draw at every distance),
// and per root how many renderers sit in each LOD level. Read-only; logs [LodOrphans].
// Run: Unity -batchmode -quit -projectPath ... -executeMethod CampsiteLodOrphans.Run
using System.Collections.Generic;
using System.Linq;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class CampsiteLodOrphans
{
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        foreach (var rootName in new[] { "CarpetPatches", "ForestFloor", "GroundCoverTall" })
        {
            var root = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == rootName);
            if (root == null) continue;
            var inLod = new HashSet<Renderer>();
            foreach (var g in root.GetComponentsInChildren<LODGroup>(true)) foreach (var l in g.GetLODs()) foreach (var r in l.renderers) if (r) inLod.Add(r);
            var all = root.GetComponentsInChildren<Renderer>(true);
            var orph = all.Where(r => !inLod.Contains(r)).ToList();
            Debug.Log("[LodOrphans] " + rootName + ": " + all.Length + " renderers, " + orph.Count + " in no LOD group; e.g. " +
                string.Join(", ", orph.Take(8).Select(r => r.transform.parent?.name + "/" + r.name + " (" + r.GetComponent<MeshFilter>()?.sharedMesh?.name + ")")));
        }
    }
}
