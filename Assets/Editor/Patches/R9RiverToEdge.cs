using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-04 20:07Z: "The river should go across the map btw, not end randomly." The river's water stopped where the wrap
// copy (CampsiteWrap: the west and north bands copy the east and south ground) had filled its channel in, 20-50 m short
// of the wrap lines, so it ended in plain forest before the edge fog. Now, in place:
//  - terrain: along the whole river line the channel is cut again with CampsiteBuild's own rule (bed 1.2 m under the
//    local water, banks rising 0.45 m a metre, fading out 11-16 m from the centre line); only ever lowers (min), so the
//    inner river is unchanged and a second run changes nothing;
//  - water: the river ribbon (Water/River, Generated/river.asset: two vertices a metre along the line) gets its
//    triangles back out to a little past both wrap lines (|x|, |z| <= W + 8), so it runs into the white-out at both ends.
// Trees and ground cover already keep clear of the whole line (they test River.Dist everywhere). Past the line the
// wrap moves you to the far side, where there is no river: that happens inside the dense edge fog. Does not save.
public static class R9RiverToEdge
{
    public static string Apply()
    {
        var log = new List<string>();
        var river = CampsiteLayout.River; var rp = river.pts;
        float lim = CampsiteWrap.W + 8f;
        // ---- terrain
        var ter = Terrain.activeTerrains.OrderByDescending(t => t.terrainData.size.x).FirstOrDefault();
        if (ter == null) return "[R9RiverToEdge] no terrain";
        var td = ter.terrainData; int res = td.heightmapResolution; var size = td.size; var o = ter.transform.position;
        var h = td.GetHeights(0, 0, res, res);
        int changed = 0; float maxCut = 0f;
        for (int r = 0; r < res; r++)
            for (int c = 0; c < res; c++)
            {
                float x = o.x + c / (float)(res - 1) * size.x, z = o.z + r / (float)(res - 1) * size.z;
                if (Mathf.Abs(x) > lim + 16 || Mathf.Abs(z) > lim + 16) continue;
                float dr = river.Dist(x, z, out int ni);
                if (ni < 0 || dr >= 16f) continue;
                float y = o.y + h[r, c] * size.y;
                float w = CampsiteBuild.RiverWater(ni);
                float target = w - 1.2f + Mathf.Max(0, dr - (CampsiteLayout.RiverHalfWidth - 1.5f)) * 0.45f;
                float ny = Mathf.Lerp(y, Mathf.Min(y, target), 1 - Mathf.SmoothStep(0, 1, (dr - 11) / 5));
                if (ny < y - 0.005f) { h[r, c] = (ny - o.y) / size.y; changed++; maxCut = Mathf.Max(maxCut, y - ny); }
            }
        if (changed > 0) { Undo.RegisterCompleteObjectUndo(td, "river"); td.SetHeights(0, 0, h); EditorUtility.SetDirty(td); }
        log.Add($"terrain: {changed} height samples lowered along the river (deepest cut {maxCut:F2} m), {res}x{res} map");

        // ---- water ribbon
        var go = GameObject.Find("Water/River"); var mf = go ? go.GetComponent<MeshFilter>() : null;
        if (mf == null || mf.sharedMesh == null) { log.Add("WARNING no Water/River ribbon"); return Done(log); }
        var mesh = mf.sharedMesh; int n = rp.Count;
        if (mesh.vertexCount != n * 2) { log.Add($"WARNING river ribbon has {mesh.vertexCount} vertices, expected {n * 2}: not changed"); return Done(log); }
        bool In(int i) => Mathf.Abs(rp[i].x) <= lim && Mathf.Abs(rp[i].y) <= lim;
        int before = mesh.GetTriangles(0).Length / 6;
        var tri = new List<int>(); int first = -1, last = -1;
        for (int i = 1; i < n; i++)
        {
            if (!In(i - 1) || !In(i)) continue;
            int k = (i - 1) * 2; tri.AddRange(new[] { k, k + 2, k + 1, k + 1, k + 2, k + 3 });
            if (first < 0) first = i - 1; last = i;
        }
        mesh.SetTriangles(tri, 0); mesh.RecalculateBounds(); EditorUtility.SetDirty(mesh); AssetDatabase.SaveAssets();
        log.Add($"water: ribbon {before} -> {tri.Count / 6} segments, from {rp[first]} to {rp[last]}");
        // the water must sit over the new bed at both ends: report the shallowest spot past the old ends
        float minDepth = 99f; Vector2 at = Vector2.zero;
        for (int i = first; i <= last; i += 5) { float g = ter.SampleHeight(new Vector3(rp[i].x, 0, rp[i].y)) + o.y; float d = CampsiteBuild.RiverWater(i) - g; if (d < minDepth) { minDepth = d; at = rp[i]; } }
        log.Add($"check: shallowest water over the bed along the line {minDepth:F2} m at {at}");
        EditorSceneManager.MarkSceneDirty(go.scene);
        return Done(log);
    }

    static string Done(List<string> log) { var s = "[R9RiverToEdge] " + string.Join("\n  ", log); Debug.Log(s); return s; }
}
