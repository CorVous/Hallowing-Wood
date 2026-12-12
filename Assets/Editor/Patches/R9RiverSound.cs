using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-04: "get the river sounds to sound a bit more realistic? It feels like I'm hearing it from a single point when
// I'm next to it".
public static class R9RiverSound
{
    public static string Apply()
    {
        var ap = Object.FindObjectOfType<AmbiencePlayer>(true); if (ap == null) return "[R9RiverSound] no AmbiencePlayer";
        var near = ap.riverSources?.FirstOrDefault(a => a != null && a.name == "River_near") ?? ap.riverSources?[0];
        if (near == null) return "[R9RiverSound] no river source";
        var root = near.transform.parent;
        string[] names = { "River_near", "River_up_near", "River_down_near", "River_up", "River_down" };
        int[] offs = { 0, -5, 5, -14, 14 };
        float[] vols = { 0.22f, 0.15f, 0.15f, 0.12f, 0.12f };
        var src = new AudioSource[names.Length];
        for (int k = 0; k < names.Length; k++)
        {
            var t = root.Find(names[k]);
            if (t == null) { var g = Object.Instantiate(near.gameObject, root); g.name = names[k]; t = g.transform; }
            src[k] = t.GetComponent<AudioSource>();
        }
        ap.riverSources = src; ap.riverOffsets = offs; ap.riverVolumes = vols;
        UdonSharpEditorUtility.CopyProxyToUdon(ap); EditorUtility.SetDirty(ap);
        EditorSceneManager.MarkSceneDirty(ap.gameObject.scene);
        return $"[R9RiverSound] river sources: {string.Join(", ", names.Select((n, k) => n + " " + offs[k] * 2 + " m @" + vols[k]))}";
    }
}
