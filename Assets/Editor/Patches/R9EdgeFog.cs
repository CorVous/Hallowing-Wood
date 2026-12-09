using System.Collections.Generic;
using System.IO;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// Round 31 edge white-out (Cor 12-03: "The fog gets decently dense at the edge, but I can still see past it. Could you
// make it so thick that I can't see anything at all? Like, can't even see a foot ahead."), edited in place on the open
// scene. Needs the round 31 CampsiteWrapper.cs compiled first (its edge fields) and Tools/redsim_fog_edgefog.py run on
// the RED_SIM resolve shader (the band itself is drawn there; see that script). Idempotent; does not save the scene.
//  - CampsiteWrapper: the band on, its numbers kept if already set (ramp 24 m, 12 /m at the line, brightness 1), and its
//    fallback colour (used only if the fog has no medium) = the fog's Bottom colour in linear.
//  - Checks the shader patch is in and says so.
public static class R9EdgeFog
{
    const string Resolve = "Assets/RED_SIM/VRCLV Fog/Shaders/Froxel/VRCLVFogFroxelResolve.shader";
    static readonly List<string> log = new List<string>();

    [MenuItem("Campsite/Patches/R9EdgeFog (white-out band at the wrap lines)")]
    static void Menu() { Apply(); }

    public static string Apply()
    {
        log.Clear();
        var scene = EditorSceneManager.GetActiveScene();
        var w = Object.FindObjectOfType<CampsiteWrapper>(true);
        if (w == null) return Done("FAILED no CampsiteWrapper in the scene");

        w.edgeOn = true;
        if (w.edgeRamp <= 0f) w.edgeRamp = 24f;
        if (w.edgeSigma <= 0f) w.edgeSigma = 12f;
        if (w.edgeBright <= 0f) w.edgeBright = 1f;

        // the fallback colour: the fog manager's Bottom colour (linear, as the shader's medium colours are)
        MonoBehaviour mgr = null;
        foreach (var b in Object.FindObjectsOfType<MonoBehaviour>(true))
            if (b != null && b.GetType().Name == "VolumetricFogManager") { mgr = b; break; }
        if (mgr != null)
        {
            var prop = new SerializedObject(mgr).FindProperty("BottomColor");
            if (prop != null && prop.propertyType == SerializedPropertyType.Color) { w.edgeColor = prop.colorValue.linear; w.edgeColor.a = 1f; }
            else log.Add("WARNING fog manager has no BottomColor: fallback colour left as it was");
        }
        else log.Add("WARNING no VolumetricFogManager: the band has no fog to draw in");

        UdonSharpEditorUtility.CopyProxyToUdon(w);
        EditorUtility.SetDirty(w);
        log.Add($"CampsiteWrapper: band on, line {w.line:F0} m, ramp {w.edgeRamp:F0} m, {w.edgeSigma:F1} /m at the line, brightness {w.edgeBright:F2}, fallback colour {w.edgeColor}");
        log.Add($"existing near-line thickening kept: {w.fogNearVis:F0} m visibility at the line, {w.fogBandVis:F0} m at {w.fogBand:F0} m in");

        string path = Path.Combine(Path.GetDirectoryName(Application.dataPath), Resolve);
        if (!File.Exists(path)) log.Add("WARNING RED_SIM fog resolve shader not found: " + Resolve);
        else if (!File.ReadAllText(path).Contains("CAMPSITE_EDGE_FOG")) log.Add("WARNING the fog shader has no CAMPSITE_EDGE_FOG yet: run Tools/redsim_fog_edgefog.py (after redsim_fog_depthguard.py), then reimport the shader");
        else log.Add("fog shader has CAMPSITE_EDGE_FOG");

        EditorSceneManager.MarkSceneDirty(scene);
        return Done(null);
    }

    static string Done(string last)
    {
        if (last != null) log.Add(last);
        string s = "[R9EdgeFog] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }
}
