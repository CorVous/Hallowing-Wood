using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

// Cor 12-05 picks: "lighten the rain, and have trees go flat sooner".
// Rain: the scene's RED_SIM rain manager drops from Density 14 to 8 (about 40 % fewer drops), splashes drawn to 5 m
// (was 8) and ripples to 6 m (was 8). The day/night weather multiplier (CampLights) still scales it.
// Trees: the six fir prefabs switch to their flat impostor at 55 % of the screen height (was 40 %: from ~40 m instead of
// ~55 m for a 30 m fir) and to LOD1 at 70 % (was 50 %). The scene's tree instances have no LOD overrides, so the
// prefabs carry it. Idempotent.
public static class R10RainTrees
{
    public static string Apply()
    {
        string rain = "no rain manager";
        foreach (var b in Object.FindObjectsOfType<UdonSharpBehaviour>(true))
        {
            if (b.GetType().Name != "RainParticleManager") continue;
            var t = b.GetType();
            t.GetField("Density").SetValue(b, 8f);
            t.GetField("SplashDrawDistance").SetValue(b, 5f);
            t.GetField("RippleDrawDistance").SetValue(b, 6f);
            // r10b: the profiler put the rain at ~1 ms of CPU whatever its density: its no-ripple capture (players and
            // pickups that stop drops) rendered a 1024 px top-down camera every frame. Now it re-captures when the
            // head has moved 1/64 of the box (Auto, like the ripple capture), at 512 px
            var f = t.GetField("NoRippleCaptureMode"); f.SetValue(b, System.Enum.ToObject(f.FieldType, 0));
            t.GetField("NoRippleCaptureResolution").SetValue(b, 512);
            UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b);
            rain = "rain " + b.name + ": density 8, splashes 5 m, ripples 6 m, no-ripple capture Auto 512";
        }
        int trees = 0;
        for (int v = 1; v <= 6; v++)
        {
            string path = "Assets/Campsite/Generated/fir_v" + v + ".prefab";
            var root = PrefabUtility.LoadPrefabContents(path);
            if (root == null) continue;
            var lg = root.GetComponent<LODGroup>();
            if (lg != null)
            {
                var lods = lg.GetLODs();
                if (lods.Length == 4) { lods[1].screenRelativeTransitionHeight = 0.7f; lods[2].screenRelativeTransitionHeight = 0.55f; lg.SetLODs(lods); trees++; }
            }
            PrefabUtility.SaveAsPrefabAsset(root, path);
            PrefabUtility.UnloadPrefabContents(root);
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        return rain + "; fir prefabs flat sooner: " + trees + "/6";
    }
}
