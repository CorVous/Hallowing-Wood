// 12-19: terrain detail patch size. Each (patch, detail prototype) pair is its own draw, in the colour pass and again in
// the depth pass: 38 prototypes on 18.75 m patches made about 500 batches at spawn. Larger patches hold the same
// plants in fewer draws. SetDetailResolution clears the layers, so they are read first and written back.
using UnityEditor;
using UnityEngine;

public static class CampPerfTerrain
{
    public static string SetPatch(int perPatch)
    {
        var t = Terrain.activeTerrain; var d = t.terrainData; int res = d.detailResolution, n = d.detailPrototypes.Length;
        if (d.detailResolutionPerPatch == perPatch) return "already " + perPatch;
        var layers = new int[n][,]; long before = 0;
        for (int i = 0; i < n; i++) { layers[i] = d.GetDetailLayer(0, 0, res, res, i); foreach (int v in layers[i]) before += v; }
        Undo.RegisterCompleteObjectUndo(d, "detail patch size");
        d.SetDetailResolution(res, perPatch);
        long after = 0;
        for (int i = 0; i < n; i++) { d.SetDetailLayer(0, 0, i, layers[i]); foreach (int v in d.GetDetailLayer(0, 0, res, res, i)) after += v; }
        EditorUtility.SetDirty(d); AssetDatabase.SaveAssets(); t.Flush();
        return "patch " + perPatch + " res " + d.detailResolution + ", " + n + " layers, detail sum " + before + " -> " + after;
    }
}
