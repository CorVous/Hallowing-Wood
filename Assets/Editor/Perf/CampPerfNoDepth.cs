using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// 12-19: ground-hugging cover leaves the camera depth texture (see the header of the *NoDepth shaders).
public static class CampPerfNoDepth
{
    [MenuItem("Campsite/Perf/Ground cover out of the depth pass")]
    public static string Apply() { return Set(true); }
    [MenuItem("Campsite/Perf/Ground cover back in the depth pass")]
    public static string Revert() { return Set(false); }

    static string Set(bool on)
    {
        var mats = new HashSet<Material>();
        var cp = GameObject.Find("CarpetPatches");
        if (cp != null) foreach (var r in cp.GetComponentsInChildren<MeshRenderer>(true)) foreach (var m in r.sharedMaterials) if (m) mats.Add(m);
        var t = Terrain.activeTerrain;
        if (t != null) foreach (var p in t.terrainData.detailPrototypes) if (p.prototype) foreach (var r in p.prototype.GetComponentsInChildren<MeshRenderer>(true)) foreach (var m in r.sharedMaterials) if (m) mats.Add(m);
        var sb = new System.Text.StringBuilder();
        foreach (var m in mats)
        {
            string n = m.shader.name;
            string want = on ? (n.EndsWith(" No Depth") ? n : n + " No Depth") : n.Replace(" No Depth", "");
            if (want == n) continue;
            var s = Shader.Find(want);
            if (s == null) { sb.Append("no shader " + want + "\n"); continue; }
            int q = m.renderQueue; var kw = m.shaderKeywords;
            m.shader = s; m.renderQueue = q; m.shaderKeywords = kw;
            EditorUtility.SetDirty(m);
            sb.Append(m.name + " -> " + want + "\n");
        }
        AssetDatabase.SaveAssets();
        return sb.ToString();
    }
}
