using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 12-08, after R11FarFerns (Cor: "i think your far fern change is fine for balanced"). The thinned far ferns become a
// Balanced/Performance look only. The scene keeps R11FarFerns' third fern level, but those renderers now carry the clump's
// own LOD1 mesh (so Full looks as it did before R11FarFerns), and CampGraphics swaps them to the thinned
// fern_clump_<v>_LOD2 meshes on Balanced and Performance (CampGraphics.farFerns / farFernFull / farFernThin).
// Idempotent. Saves the scene.
// Run: Unity -batchmode -quit -projectPath ... -executeMethod R11FarFernModes.Run
public static class R11FarFernModes
{
    const string Dir = "Assets/Campsite/Generated/";

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        string r = Apply();
        EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        Debug.Log("[R11FarFernModes] " + r);
    }

    public static string Apply()
    {
        var full = new Dictionary<Mesh, Mesh>(); var thin = new Dictionary<Mesh, Mesh>();   // either mesh -> its full / thin one
        for (int v = 0; v < 16; v++)
        {
            var m1 = AssetDatabase.LoadAssetAtPath<Mesh>(Dir + "fern_clump_" + v + "_LOD1.asset");
            var m2 = AssetDatabase.LoadAssetAtPath<Mesh>(Dir + "fern_clump_" + v + "_LOD2.asset");
            if (m1 == null || m2 == null) continue;
            full[m1] = m1; full[m2] = m1; thin[m1] = m2; thin[m2] = m2;
        }
        var root = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == "ForestFloor");
        var gfx = Object.FindObjectOfType<CampGraphics>(true);
        if (root == null || gfx == null) return "no ForestFloor or CampGraphics";
        var filters = new List<MeshFilter>();
        foreach (var g in root.GetComponentsInChildren<LODGroup>(true))
        {
            var lods = g.GetLODs();
            if (lods.Length != 3) continue;
            foreach (var r in lods[2].renderers)
            {
                var f = r != null ? r.GetComponent<MeshFilter>() : null;
                if (f == null || f.sharedMesh == null || r.name != "LOD2" || !full.ContainsKey(f.sharedMesh)) continue;
                filters.Add(f);
            }
        }
        gfx.farFerns = filters.ToArray();
        gfx.farFernThin = filters.Select(f => thin[f.sharedMesh]).ToArray();
        gfx.farFernFull = filters.Select(f => full[f.sharedMesh]).ToArray();
        foreach (var f in filters) { f.sharedMesh = full[f.sharedMesh]; EditorUtility.SetDirty(f); }
        EditorUtility.SetDirty(gfx);
        UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(gfx);
        EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        return filters.Count + " far fern renderers: Full shows the clump's LOD1 mesh, Balanced/Performance the thinned one";
    }
}
