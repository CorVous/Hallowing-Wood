using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// r33 food round: runs the patches in order (mech/r33food/NOTES.md). RunAll() edits the open scene and does not save;
// RunBatch() is for -batchmode -executeMethod R9R33Food.RunBatch: it opens Assets/Campsite/TestForestVRC.unity if it is
// not the active scene, runs RunAll, saves the scene and writes the log to mech/r33food/R9R33Food_log.txt.
public static class R9R33Food
{
    const string ScenePath = "Assets/Campsite/TestForestVRC.unity";
    const string LogPath = "D:/VRChat Worlds/Campsite/mech/r33food/R9R33Food_log.txt";

    [MenuItem("Campsite/Patches/R9R33Food (r33: grabbable shack items, fork + spoon, rice ball, full spoons)")]
    static void Menu() { Debug.Log(RunAll()); }

    public static string RunAll()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(R9Grabbable.Apply());
        sb.AppendLine(R9Utensils.Apply());
        sb.AppendLine(R9PoolCounts.Apply());
        sb.AppendLine(R9RiceShapes.Apply());
        sb.AppendLine(R9Grabbable.Apply());   // the forks and spoons checked too
        sb.AppendLine(R9PoolDeps.Apply());
        sb.AppendLine(R9KitchenIdx.Apply());
        var s = sb.ToString();
        try { File.WriteAllText(LogPath, s); } catch (System.Exception e) { Debug.LogWarning("[R9R33Food] log: " + e.Message); }
        return s;
    }

    public static void RunBatch()
    {
        var sc = EditorSceneManager.GetActiveScene();
        if (sc.path != ScenePath) sc = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        Debug.Log(RunAll());
        EditorSceneManager.MarkSceneDirty(sc);
        EditorSceneManager.SaveScene(sc);
        Debug.Log("[R9R33Food] saved " + sc.path);
    }
}
