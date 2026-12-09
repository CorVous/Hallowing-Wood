using System.Collections.Generic;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// Round 31 river swimming (Cor 12-03: "Can we get the underwater effect for the river as well? And the swimming?"),
// edited in place on the open scene (Assets/Campsite/TestForestVRC.unity). Needs the round 31 SwimPlayer.cs compiled
// first (its river fields). Idempotent: every run re-bakes the same arrays from the scene and writes them again.
// Does not save the scene.
//
// The lake's swimming reads a flat water level and a depth grid. The river's surface slopes downstream, so it gets a
// bake of its own on the scene's SwimPlayer, read from what is in the scene (not from the world generator):
//  - the river ribbon (the MeshFilter "River" on the Water layer, two vertices across per centre line point, level
//    across): the centre line, with the water height at each point;
//  - the stretches that still have triangles (the wrap clipped the water off where the bed rises out of it near the
//    edges): only those get depth;
//  - the terrain under a strip along the centre line, 1.5 m along x 1 m across, out to the ribbon's half width: depth =
//    water height - terrain height, 0 where the bank is above the water;
//  - a coarse 24 m map of the nearest centre line stretch (-1 away from the river), so SwimPlayer's lookup off the
//    river is one array read.
// The river water material is made double-sided, as the lake's is, so its surface shows from under the water (the
// Mochie underwater look, the fog switch and the muffle are SwimPlayer's and work wherever it says the head is under).
public static class R9RiverSwim
{
    const float CellAlong = 1.5f, CellAcross = 1f, HintCell = 24f;
    const int WaterLayer = 4;
    const string RiverMat = "Assets/Campsite/Generated/water_river.mat";
    static readonly List<string> log = new List<string>();

    [MenuItem("Campsite/Patches/R9RiverSwim (swimming + underwater look in the river)")]
    static void Menu() { Apply(); }

    public static string Apply()
    {
        log.Clear();
        var scene = EditorSceneManager.GetActiveScene();
        var sp = Object.FindObjectOfType<SwimPlayer>(true);
        if (sp == null) return Done("FAILED no SwimPlayer in the scene");

        MeshFilter river = null;
        foreach (var mf in Object.FindObjectsOfType<MeshFilter>(true))
            if (mf.name == "River" && mf.gameObject.layer == WaterLayer && mf.sharedMesh != null) { river = mf; break; }
        if (river == null) return Done("FAILED no river ribbon (MeshFilter 'River' on the Water layer)");
        var terrains = Object.FindObjectsOfType<Terrain>(true);
        if (terrains.Length == 0) return Done("FAILED no terrain");

        // ---- the centre line from the ribbon --------------------------------------------------------------------
        var mesh = river.sharedMesh;
        var v = mesh.vertices;
        if (v.Length < 4 || v.Length % 2 != 0) return Done("FAILED river ribbon has " + v.Length + " vertices, expected pairs across");
        int n = v.Length / 2;
        var m = river.transform.localToWorldMatrix;
        var pts = new Vector3[n];
        float half = 0f, tilt = 0f;
        for (int i = 0; i < n; i++)
        {
            Vector3 a = m.MultiplyPoint3x4(v[2 * i]), b = m.MultiplyPoint3x4(v[2 * i + 1]);
            pts[i] = (a + b) * 0.5f;
            half += new Vector2(a.x - b.x, a.z - b.z).magnitude * 0.5f;
            tilt = Mathf.Max(tilt, Mathf.Abs(a.y - b.y));
        }
        half /= n;
        if (tilt > 0.05f) log.Add($"WARNING the ribbon is not level across (up to {tilt:F2} m): the centre height is used");

        // stretches with water: any triangle using pair j and pair j + 1
        var wet = new bool[n - 1];
        var tri = mesh.triangles;
        for (int t = 0; t + 2 < tri.Length; t += 3)
        {
            int lo = Mathf.Min(tri[t], Mathf.Min(tri[t + 1], tri[t + 2])) / 2;
            if (lo >= 0 && lo < n - 1) wet[lo] = true;
        }
        int wetCount = 0; foreach (var w in wet) if (w) wetCount++;
        if (wetCount == 0) return Done("FAILED the river ribbon has no triangles");

        var along = new float[n];
        for (int i = 1; i < n; i++) along[i] = along[i - 1] + new Vector2(pts[i].x - pts[i - 1].x, pts[i].z - pts[i - 1].z).magnitude;
        float total = along[n - 1];

        // ---- depth on the strip -----------------------------------------------------------------------------------
        int rows = Mathf.CeilToInt(total / CellAlong) + 1;
        int cols = Mathf.RoundToInt(2f * half / CellAcross) + 1;
        float across0 = -(cols - 1) * CellAcross * 0.5f;   // centred, so the lookup's (across + half) / cell lines up
        float riverHalf = -across0;
        var depth = new float[rows * cols];
        int swimCells = 0, wadeCells = 0, noGround = 0, j = 0;
        float maxD = 0f, wetLen = 0f;
        for (int j2 = 0; j2 < n - 1; j2++) if (wet[j2]) wetLen += along[j2 + 1] - along[j2];
        float swimAt = sp.riverSwimDepth > 0f ? sp.riverSwimDepth : 1f;
        for (int r = 0; r < rows; r++)
        {
            float s = Mathf.Min(r * CellAlong, total);
            while (j < n - 2 && along[j + 1] <= s) j++;
            if (!wet[j]) continue;
            float len = along[j + 1] - along[j];
            if (len < 1e-3f) continue;
            float t = Mathf.Clamp01((s - along[j]) / len);
            Vector3 c = Vector3.Lerp(pts[j], pts[j + 1], t);
            float dx = (pts[j + 1].x - pts[j].x) / len, dz = (pts[j + 1].z - pts[j].z) / len;
            Vector2 side = new Vector2(-dz, dx);   // the same side vector SwimPlayer.RiverAt measures across with
            for (int k = 0; k < cols; k++)
            {
                float a = across0 + k * CellAcross;
                float x = c.x + side.x * a, z = c.z + side.y * a;
                float g = GroundAt(terrains, x, z);
                if (float.IsNaN(g)) { noGround++; continue; }
                float d = Mathf.Max(0f, c.y - g);
                d = Mathf.Round(d * 100f) / 100f;
                depth[r * cols + k] = d;
                maxD = Mathf.Max(maxD, d);
                if (d > swimAt) swimCells++; else if (d > 0f) wadeCells++;
            }
        }

        // ---- coarse map: the nearest wet stretch, -1 away from the river ------------------------------------------
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        foreach (var p in pts) { minX = Mathf.Min(minX, p.x); minZ = Mathf.Min(minZ, p.z); maxX = Mathf.Max(maxX, p.x); maxZ = Mathf.Max(maxZ, p.z); }
        float pad = riverHalf + HintCell;
        float hx0 = Mathf.Floor((minX - pad) / HintCell) * HintCell, hz0 = Mathf.Floor((minZ - pad) / HintCell) * HintCell;
        int hw = Mathf.CeilToInt((maxX + pad - hx0) / HintCell), hh = Mathf.CeilToInt((maxZ + pad - hz0) / HintCell);
        var hint = new int[hw * hh];
        float reach = riverHalf + HintCell * 0.71f + 0.5f;   // any point of the cell within the ribbon's half width
        int near = 0;
        for (int iz = 0; iz < hh; iz++) for (int ix = 0; ix < hw; ix++)
        {
            float cx = hx0 + (ix + 0.5f) * HintCell, cz = hz0 + (iz + 0.5f) * HintCell;
            int best = -1; float bestD = reach;
            for (int k = 0; k < n - 1; k++)
            {
                if (!wet[k]) continue;
                float d = SegDist(cx, cz, pts[k], pts[k + 1]);
                if (d < bestD) { bestD = d; best = k; }
            }
            hint[iz * hw + ix] = best;
            if (best >= 0) near++;
        }

        // ---- onto the SwimPlayer ------------------------------------------------------------------------------------
        sp.riverPts = pts; sp.riverAlong = along;
        sp.riverDepth = depth; sp.riverRows = rows; sp.riverCols = cols;
        sp.riverHalf = riverHalf; sp.riverCellAlong = CellAlong; sp.riverCellAcross = CellAcross;
        sp.riverHint = hint; sp.hintX = hx0; sp.hintZ = hz0; sp.hintCell = HintCell; sp.hintW = hw; sp.hintH = hh;
        if (sp.riverSwimDepth <= 0f) sp.riverSwimDepth = 1f;
        if (sp.riverLeaveDepth <= 0f) sp.riverLeaveDepth = 0.8f;
        UdonSharpEditorUtility.CopyProxyToUdon(sp);
        EditorUtility.SetDirty(sp);
        log.Add($"river: {n} centre points, {wetCount}/{n - 1} stretches with water ({wetLen:F0} of {total:F0} m), surface {pts[0].y:F2} -> {pts[n - 1].y:F2} m, half width {riverHalf:F2} m");
        log.Add($"strip {rows}x{cols} = {rows * cols} floats: {swimCells} swim cells (> {swimAt:F2} m), {wadeCells} wading cells, deepest {maxD:F2} m" + (noGround > 0 ? $", {noGround} cells off the terrain" : ""));
        log.Add($"hint map {hw}x{hh} at {HintCell} m from ({hx0:F0}, {hz0:F0}), {near} cells near the river");
        if (maxD <= swimAt) log.Add($"WARNING nowhere in the river is deeper than riverSwimDepth {swimAt:F2}: no river swimming (lower SwimPlayer.riverSwimDepth)");

        // ---- the river's surface seen from below ---------------------------------------------------------------
        var mat = AssetDatabase.LoadAssetAtPath<Material>(RiverMat);
        if (mat == null) mat = river.GetComponent<MeshRenderer>() != null ? river.GetComponent<MeshRenderer>().sharedMaterial : null;
        if (mat != null && mat.HasProperty("_CullMode"))
        {
            int was = mat.GetInt("_CullMode");
            if (was != (int)CullMode.Off) { mat.SetInt("_CullMode", (int)CullMode.Off); EditorUtility.SetDirty(mat); }
            log.Add($"river water {mat.name}: double-sided (cull was {was})");
        }
        else log.Add("WARNING river water material not found or has no _CullMode: its surface will not show from below");

        EditorSceneManager.MarkSceneDirty(scene);
        return Done(null);
    }

    static string Done(string last)
    {
        if (last != null) log.Add(last);
        string s = "[R9RiverSwim] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    // terrain height at (x, z), NaN off every terrain
    static float GroundAt(Terrain[] terrains, float x, float z)
    {
        foreach (var t in terrains)
        {
            if (t == null || t.terrainData == null) continue;
            Vector3 o = t.GetPosition(), size = t.terrainData.size;
            if (x < o.x || z < o.z || x > o.x + size.x || z > o.z + size.z) continue;
            return t.SampleHeight(new Vector3(x, 0f, z)) + o.y;
        }
        return float.NaN;
    }

    static float SegDist(float x, float z, Vector3 a, Vector3 b)
    {
        float ax = b.x - a.x, az = b.z - a.z, len2 = ax * ax + az * az;
        float t = len2 > 1e-6f ? Mathf.Clamp01(((x - a.x) * ax + (z - a.z) * az) / len2) : 0f;
        float qx = a.x + ax * t - x, qz = a.z + az * t - z;
        return Mathf.Sqrt(qx * qx + qz * qz);
    }
}
