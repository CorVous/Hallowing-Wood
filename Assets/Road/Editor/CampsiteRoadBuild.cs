using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Road meshes for CampsiteRoads: strips that follow the graded ground, a short skirt down each edge, patches
// for the junctions and the turnaround (curb-return fillets, lying just under the strips). One material (Campsite/Road) paints lines, crosswalk and stop bar.
// Called from CampsiteBuild.BuildScene after the terrain exists.
public static class CampsiteRoadBuild
{
    public const string Dir = "Assets/Road/";
    public const string Gen = Dir + "Generated/";
    const float Above = 0.02f;   // pavement top above the graded surface
    const float Skirt = 0.28f;   // how far the edge skirt drops

    static float Surface(float x, float z) => CampsiteRoads.SurfaceY(x, z, CampsiteBuild.PreRoadY);

    public static Material RoadMat()
    {
        System.IO.Directory.CreateDirectory(Gen);
        foreach (var t in new[] { "asphalt_02_nor_gl_2k.jpg" })
        {
            var ti = AssetImporter.GetAtPath(Dir + "Textures/" + t) as TextureImporter;
            if (ti != null && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); }
        }
        string path = Gen + "road.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Campsite/Road")); AssetDatabase.CreateAsset(m, path); }
        m.shader = Shader.Find("Campsite/Road");
        m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Textures/asphalt_02_diff_2k.jpg"));
        m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Textures/asphalt_02_nor_gl_2k.jpg"));
        var camp = CampsiteRoads.Camp; var park = CampsiteRoads.Park;
        // crosswalk where the campground road crosses the trail; stop bar just clear of the park road
        int si = Enumerable.Range(0, camp.line.pts.Count).First(i => park.line.Dist(camp.line.pts[i].x, camp.line.pts[i].y) > park.half + 2.5f);
        m.SetFloat("_CrossAlong", CrossAlong()); m.SetFloat("_StopAlong", camp.s[si]);
        m.enableInstancing = false;
        EditorUtility.SetDirty(m);
        return m;
    }

    // metres along the campground road where it crosses the trail, or -100 when it doesn't
    public static float CrossAlong()
    {
        var camp = CampsiteRoads.Camp;
        int xi = Enumerable.Range(0, camp.line.pts.Count).OrderBy(i => CampsiteLayout.Trail.Dist(camp.line.pts[i].x, camp.line.pts[i].y)).First();
        if (CampsiteLayout.Trail.Dist(camp.line.pts[xi].x, camp.line.pts[xi].y) > 3f) return -100;   // no crossing (the road ends before the trail since 12-02)
        return camp.s[xi];
    }

    public static Transform Build()
    {
        var root = new GameObject("Roads").transform;
        var mat = RoadMat();
        var R = CampsiteRoads.Roads;
        // which samples each road keeps (CampsiteRoads.Keeps: a road stops at the road it joins and the campground road at
        // the turnaround's rim; the junction patch fills the joint)
        int meshNo = 0;
        for (int r = 0; r < R.Length; r++)
        {
            var road = R[r]; var pts = road.line.pts; int n = pts.Count;
            bool[] keep = new bool[n];
            for (int i = 0; i < n; i++) keep[i] = CampsiteRoads.Keeps(r, i);
            // runs of kept samples, cut into ~80 m chunks (culling); a closed untrimmed loop wraps around
            var idx = new List<int>();
            void Flush()
            {
                // a run that was cut short (trimmed) dives its end row just under the junction patch: no step at the joint
                if (idx.Count >= 2)
                {
                    int a = idx[0], b = idx[idx.Count - 1];
                    bool diveA = !road.closed && a > 0 && !keep[a - 1], diveB = !road.closed && b < n - 1 && !keep[b + 1];
                    Strip(root, mat, road, r, idx, "road_" + road.name + "_" + (meshNo++), diveA, diveB);
                }
                idx.Clear();
            }
            for (int i = 0; i < n; i++)
            {
                if (!keep[i]) { Flush(); continue; }
                idx.Add(i);
                if (idx.Count >= 80) { int last = idx[idx.Count - 1]; Flush(); idx.Add(last); }
            }
            if (road.closed && keep.All(k => k)) idx.Add(0);
            Flush();
        }
        foreach (var j in CampsiteRoads.Junctions)
            Patch(root, mat, j);
        GameObjectUtility.SetStaticEditorFlags(root.gameObject, StaticEditorFlags.BatchingStatic);
        CampsiteRoadProps.Build(root, CampsiteBuild.GroundY);
        return root;
    }

    static void Strip(Transform root, Material mat, CampsiteRoads.Road road, int roadId, List<int> idx, string name, bool diveFirst = false, bool diveLast = false)
    {
        var pts = road.line.pts; float hw = road.half;
        // across: skirt, edge (skirt copy), edge, half, centre, half, edge, edge (skirt copy), skirt
        float[] lat = { -hw, -hw, -hw, -hw * 0.5f, 0, hw * 0.5f, hw, hw, hw };
        float[] drop = { Skirt, 0, 0, 0, 0, 0, 0, 0, Skirt };
        int W = lat.Length;
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var col = new List<Color>(); var tri = new List<int>();
        for (int k = 0; k < idx.Count; k++)
        {
            int i = idx[k]; var p = pts[i]; var right = CampsiteRoads.Right(CampsiteRoads.Dir(road, i));
            float along = road.s[i]; if (k > 0 && idx[k] < idx[k - 1]) along = road.Length + (pts[0] - pts[pts.Count - 1]).magnitude; // loop wrap
            int mode = along <= road.paintUntil ? road.paint : 0;
            // where a junction patch carries the pavement on past an edge (the mouth of a side road, a fillet), that
            // side has no dirt edge, no white edge line and no skirt: vertex alpha 0 from the half-lane vertex out
            bool openL = CampsiteRoads.JunctionField(p.x - right.x * (hw + 0.7f), p.y - right.y * (hw + 0.7f)) < -0.15f;
            bool openR = CampsiteRoads.JunctionField(p.x + right.x * (hw + 0.7f), p.y + right.y * (hw + 0.7f)) < -0.15f;
            if (roadId == 1)
            {   // the registration pull-off lane (under this strip) carries the pavement on past the inbound edge
                var reg = CampsiteRoads.RegLane; var pr = p + right * (hw + 0.7f);
                if (reg.line.Dist(pr.x, pr.y) < reg.half - 0.1f) openR = true;
            }
            float dive = (k == 0 && diveFirst) || (k == idx.Count - 1 && diveLast) ? road.lift + 0.012f : 0;
            for (int j = 0; j < W; j++)
            {
                var q = p + right * lat[j];
                bool open = j <= 3 ? openL : j >= 5 && openR;
                float dj = open ? 0 : drop[j];
                v.Add(new Vector3(q.x, Surface(q.x, q.y) + road.lift + Above - dj - dive, q.y));
                uv.Add(new Vector2(lat[j], along));
                col.Add(new Color(mode / 4f, hw / 8f, roadId / 8f, open ? 0 : 1));
            }
            if (k == 0) continue;
            int b0 = (k - 1) * W, b1 = k * W;
            for (int j = 0; j < W - 1; j++)
            {
                if (j == 1 || j == W - 3) continue;   // no face between an edge and its skirt copy
                tri.AddRange(new[] { b0 + j, b1 + j, b1 + j + 1, b0 + j, b1 + j + 1, b0 + j + 1 });
            }
        }
        var m = new Mesh { name = name };
        m.indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        m.SetVertices(v); m.SetUVs(0, uv); m.SetColors(col); m.SetTriangles(tri, 0);
        m.RecalculateNormals();
        // the skirts take the edge's normal so the edge does not shade dark
        var nr = m.normals;
        for (int k = 0; k < idx.Count; k++) { int b = k * W; nr[b] = nr[b + 1] = nr[b + 2]; nr[b + W - 1] = nr[b + W - 2] = nr[b + W - 3]; }
        m.normals = nr;
        WorldTangents(m); m.RecalculateBounds();
        Save(root, mat, m, name);
    }

    // the shader samples the asphalt in world space (x, z) so strips, junction patches and the turnaround join with
    // no seam: tangent along world +X, bitangent along +Z (w = -1 in Unity's convention)
    static void WorldTangents(Mesh m)
    {
        var nr = m.normals; var t = new Vector4[nr.Length];
        for (int i = 0; i < nr.Length; i++)
        {
            var x = Vector3.right - nr[i] * nr[i].x;
            x = x.sqrMagnitude > 1e-6f ? x.normalized : Vector3.right;
            t[i] = new Vector4(x.x, x.y, x.z, -1);
        }
        m.tangents = t;
    }

    // a junction or the turnaround: marching squares (0.5 m) over the junction's closed field, cut at its cap circle;
    // a skirt down the real paved edge (not down the cuts, which lie under road strips). uv.x = H - metres to the
    // edge with half width H, so the shader's dirt edge runs round the boundary as along a road; vertex colour as a
    // road with no paint and id 7. The asphalt itself is in world space (shader), so there is no radial spin.
    static void Patch(Transform root, Material mat, CampsiteRoads.Junction J)
    {
        const float H = 8f, S = 0.5f;
        float win = J.cap + 0.6f;
        int n = Mathf.CeilToInt(2 * win / S) + 1; float x0 = J.c.x - win, z0 = J.c.y - win;
        var g = new float[n * n];
        for (int iz = 0; iz < n; iz++) for (int ix = 0; ix < n; ix++) g[iz * n + ix] = J.Patch(x0 + ix * S, z0 + iz * S, out _);
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var col = new List<Color>(); var tri = new List<int>();
        var ids = new Dictionary<long, int>();
        var cc = new Color(0, H / 8f, 7 / 8f, 1);
        int Vert(Vector2 q)
        {
            float f = J.At(J.F, q.x, q.y);
            v.Add(new Vector3(q.x, Surface(q.x, q.y) + Above + J.lift, q.y));
            uv.Add(new Vector2(H - Mathf.Clamp(-f, 0, H), q.x * 0.6f + q.y * 0.8f)); col.Add(cc);
            return v.Count - 1;
        }
        int Node(int ix, int iz)
        {
            long key = (long)(iz * n + ix) * 4;
            if (!ids.TryGetValue(key, out int id)) ids[key] = id = Vert(new Vector2(x0 + ix * S, z0 + iz * S));
            return id;
        }
        // the zero crossing on the grid edge between two neighbouring nodes (keyed by the lower node and the axis)
        int Cross(int ax, int az, int bx, int bz)
        {
            int lo = Mathf.Min(az * n + ax, bz * n + bx); long key = (long)lo * 4 + (ax != bx ? 1 : 2);
            if (ids.TryGetValue(key, out int id)) return id;
            float ga = g[az * n + ax], gb = g[bz * n + bx], t = Mathf.Clamp01(ga / (ga - gb));
            var pa = new Vector2(x0 + ax * S, z0 + az * S); var pb = new Vector2(x0 + bx * S, z0 + bz * S);
            ids[key] = id = Vert(Vector2.Lerp(pa, pb, t));
            return id;
        }
        var edges = new List<(int a, int b, bool skirt)>();   // boundary segments, the inside on their left (CCW from above)
        var cx = new[] { 0, 1, 1, 0 }; var cz = new[] { 0, 0, 1, 1 };
        for (int iz = 0; iz < n - 1; iz++) for (int ix = 0; ix < n - 1; ix++)
        {
            int inside = 0;
            for (int c = 0; c < 4; c++) if (g[(iz + cz[c]) * n + ix + cx[c]] < 0) inside++;
            if (inside == 0) continue;
            // the cell's inside polygon: the corners inside, plus a vertex where a side crosses zero, in CCW order
            var poly = new List<(int id, bool cross)>();
            for (int c = 0; c < 4; c++)
            {
                int ax = ix + cx[c], az = iz + cz[c], bx = ix + cx[(c + 1) % 4], bz = iz + cz[(c + 1) % 4];
                bool ain = g[az * n + ax] < 0, bin = g[bz * n + bx] < 0;
                if (ain) poly.Add((Node(ax, az), false));
                if (ain != bin) poly.Add((Cross(ax, az, bx, bz), true));
            }
            if (poly.Count < 3) continue;
            for (int k = 1; k + 1 < poly.Count; k++) tri.AddRange(new[] { poly[0].id, poly[k + 1].id, poly[k].id });   // clockwise from above
            if (inside == 4) continue;
            for (int k = 0; k < poly.Count; k++)
            {
                var a = poly[k]; var b = poly[(k + 1) % poly.Count];
                if (!a.cross || !b.cross) continue;
                var mid = (new Vector2(v[a.id].x, v[a.id].z) + new Vector2(v[b.id].x, v[b.id].z)) / 2;
                J.Patch(mid.x, mid.y, out bool isEdge);
                edges.Add((a.id, b.id, isEdge));
            }
        }
        int top = v.Count;
        var m = new Mesh { name = J.name };
        m.indexFormat = IndexFormat.UInt32;
        m.SetVertices(v); m.SetUVs(0, uv); m.SetColors(col); m.SetTriangles(tri, 0);
        m.RecalculateNormals();
        var nr = new List<Vector3>(m.normals);
        // skirts down the paved edge: own copies of the edge vertices (top and dropped) with the top's normal
        int skirts = 0;
        foreach (var (a, b, skirt) in edges)
        {
            if (!skirt) continue;
            int s0 = v.Count; skirts++;
            foreach (int id in new[] { a, b }) { v.Add(v[id]); uv.Add(uv[id]); col.Add(cc); nr.Add(nr[id]); }
            foreach (int id in new[] { a, b }) { v.Add(v[id] - Vector3.up * Skirt); uv.Add(uv[id]); col.Add(cc); nr.Add(nr[id]); }
            tri.AddRange(new[] { s0, s0 + 1, s0 + 3, s0, s0 + 3, s0 + 2 });   // faces out (to the right of a->b)
        }
        m.SetVertices(v); m.SetUVs(0, uv); m.SetColors(col); m.SetNormals(nr); m.SetTriangles(tri, 0);
        WorldTangents(m); m.RecalculateBounds();
        Debug.Log($"[Road] {J.name}: {top} verts, {tri.Count / 3} tris, {skirts} edge segments");
        Save(root, mat, m, J.name);
    }

    static void Save(Transform root, Material mat, Mesh m, string name)
    {
        string path = Gen + name + ".asset";
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(m, path);
        var g = new GameObject(name); g.transform.SetParent(root, false);
        g.AddComponent<MeshFilter>().sharedMesh = m;
        var mr = g.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat; mr.shadowCastingMode = ShadowCastingMode.Off;
        g.AddComponent<MeshCollider>().sharedMesh = m;   // players walk on the road, not the terrain under it
        GameObjectUtility.SetStaticEditorFlags(g, StaticEditorFlags.BatchingStatic);
    }
}
