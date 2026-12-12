using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 12-08 laptop perf.
// Run: Unity -batchmode -quit -projectPath ... -executeMethod R12FogNoiseR8.Run
public static class R12FogNoiseR8
{
    public const string Path = "Assets/Campsite/Generated/Noise_R8.asset";

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        var tex = AssetDatabase.LoadAssetAtPath<Texture>(Path);
        if (tex == null) { Debug.LogError("[R12FogNoiseR8] no " + Path + " (run CampsiteNoiseR8.Run first)"); return; }
        int n = 0;
        foreach (var mgr in Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b.GetType().Name == "VolumetricFogManager"))
        {
            var so = new SerializedObject(mgr);
            var p = so.FindProperty("NoiseTexture"); if (p == null) continue;
            p.objectReferenceValue = tex; so.ApplyModifiedPropertiesWithoutUndo();
            CampsiteBuild.SetUdon(mgr, "NoiseTexture", tex);
            n++;
        }
        EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        Debug.Log("[R12FogNoiseR8] " + n + " fog managers now use " + Path);
    }
}
