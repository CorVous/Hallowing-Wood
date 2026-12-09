using System.Reflection;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

// 12-07 (Cor: "make the flashlight half as bright"): every shack flashlight's beam at half of R6Shack's intensity.
// Idempotent (always half of the R6Shack value, read from its constants).
public static class R10TorchHalf
{
    public static string Apply()
    {
        var t = typeof(R6Shack);
        float f = (float)t.GetField("TorchF", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static).GetValue(null);
        float s = (float)t.GetField("TorchSize", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static).GetValue(null);
        float half = f / (s * s) * 0.5f;
        int n = 0;
        foreach (var fl in Object.FindObjectsOfType<ShackFlashlight>(true))
        {
            fl.intensity = half; UdonSharpEditorUtility.CopyProxyToUdon(fl); EditorUtility.SetDirty(fl);
            if (fl.beamLight != null) { fl.beamLight.Intensity = half; EditorUtility.SetDirty(fl.beamLight); UdonSharpEditorUtility.CopyProxyToUdon(fl.beamLight); }
            n++;
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        return $"torches: {n} at intensity {half:F1} (half of {half * 2:F1})";
    }
}
