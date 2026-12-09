using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// Cor 12-03: "cabins aren't rendering walls from the inside". The abandoned hut model (BuildingsKit/OldHut) has no back
// (-Z) wall at all, so from inside the bed corner looks straight out into the forest. This mirrors the front gable wall
// (the hut body's triangles in the 0.95-1.45 m z slab that are not roof, i.e. |normal.y| < 0.5) to -Z as "BackWall", with a
// static copy of the door leaf mirrored into its door hole (a shut back door), both with MeshColliders. Works on
// whatever body mesh is on the renderer (R9Huts' two-sided copy keeps it two-sided). Idempotent: BackWall and BackDoor
// are rebuilt. Mesh saved to Assets/Campsite/Generated/r9_OldHut_backwall.asset. Does not save the scene.
public static class R9OldHutWall
{
    const float Mz = -1.1f;   // mirror plane z = -0.55: the front wall (z ~ 1.1) lands on the open back edge (z = -2.2)

    public static string Apply()
    {
        var hut = GameObject.Find("BuildingsKit/OldHut"); if (hut == null) return "no OldHut";
        var body = hut.transform.Find("22_abandoned_hut"); if (body == null) return "no hut body";
        foreach (var n in new[] { "BackWall", "BackDoor" }) { var o = body.Find(n); if (o != null) Object.DestroyImmediate(o.gameObject); }
        var mf = body.GetComponent<MeshFilter>(); var mr = body.GetComponent<MeshRenderer>(); var src = mf.sharedMesh;
        var v = src.vertices; var nrm = src.normals; var uv = src.uv; var tri = src.triangles;
        var map = new Dictionary<int, int>(); /* key: vertex * 4 + mode */ var V = new List<Vector3>(); var N = new List<Vector3>(); var U = new List<Vector2>(); var T = new List<int>();
        int kept = 0;
        // eave height: the top of the left side wall (x ~ -2.0 plane)
        float eave = 0f;
        for (int i = 0; i < tri.Length; i += 3)
        {
            Vector3 a = v[tri[i]], b = v[tri[i + 1]], c = v[tri[i + 2]];
            var fn = Vector3.Cross(b - a, c - a).normalized; float cx = (a.x + b.x + c.x) / 3f;
            if (Mathf.Abs(fn.x) > 0.7f && cx > -2.15f && cx < -1.85f) eave = Mathf.Max(eave, Mathf.Max(a.y, Mathf.Max(b.y, c.y)));
        }
        for (int i = 0; i < tri.Length; i += 3)
        {
            Vector3 a = v[tri[i]], b = v[tri[i + 1]], c = v[tri[i + 2]];
            var fn = Vector3.Cross(b - a, c - a).normalized; float cx = (a.x + b.x + c.x) / 3f;
            int mode = 0;
            // A: the left side wall (full height to the eave, 4.4 m long) turned -90 deg about Y onto the back: (x,z) -> (-z, x)
            if (Mathf.Abs(fn.x) > 0.7f && cx > -2.15f && cx < -1.85f) mode = 1;
            // B: the gable above the eave from the inner door wall (z 1.1-1.2), mirrored to the back
            else if (Mathf.Abs(fn.y) <= 0.5f && a.z >= 0.95f && b.z >= 0.95f && c.z >= 0.95f && a.z <= 1.45f && b.z <= 1.45f && c.z <= 1.45f
                     && a.y >= eave - 0.02f && b.y >= eave - 0.02f && c.y >= eave - 0.02f) mode = 2;
            if (mode == 0) continue;
            var order = mode == 1 ? new[] { tri[i], tri[i + 1], tri[i + 2] } : new[] { tri[i], tri[i + 2], tri[i + 1] };
            foreach (int k in order)
            {
                long key = k * 4L + mode;
                if (!map.TryGetValue((int)key, out int j))
                {
                    j = V.Count; map[(int)key] = j;
                    var p = v[k]; var q = nrm.Length == v.Length ? nrm[k] : Vector3.zero;
                    if (mode == 1) { V.Add(new Vector3(-p.z, p.y, p.x - 0.05f)); N.Add(new Vector3(-q.z, q.y, q.x)); }
                    else { V.Add(new Vector3(p.x, p.y, Mz - p.z)); N.Add(new Vector3(q.x, q.y, -q.z)); }
                    U.Add(uv.Length == v.Length ? uv[k] : Vector2.zero);
                }
                T.Add(j);
            }
            kept++;
        }
        if (kept == 0) return "no front wall triangles found";
        var m = new Mesh { name = "r9_OldHut_backwall" };
        m.SetVertices(V); m.SetNormals(N); m.SetUVs(0, U); m.SetTriangles(T, 0); m.RecalculateBounds(); m.RecalculateTangents();
        const string path = "Assets/Campsite/Generated/r9_OldHut_backwall.asset";
        var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (old != null) AssetDatabase.DeleteAsset(path);   // CopySerialized onto the old asset left the GPU copy stale
        AssetDatabase.CreateAsset(m, path);
        AssetDatabase.SaveAssets();

        var wall = new GameObject("BackWall"); wall.transform.SetParent(body, false); wall.layer = body.gameObject.layer;
        wall.AddComponent<MeshFilter>().sharedMesh = m;
        var wr = wall.AddComponent<MeshRenderer>(); wr.sharedMaterials = mr.sharedMaterials;
        wr.shadowCastingMode = mr.shadowCastingMode; wr.lightProbeUsage = mr.lightProbeUsage; wr.reflectionProbeUsage = mr.reflectionProbeUsage;
        wall.AddComponent<MeshCollider>().sharedMesh = m;
        GameObjectUtility.SetStaticEditorFlags(wall, GameObjectUtility.GetStaticEditorFlags(body.gameObject) & ~(StaticEditorFlags.OccludeeStatic | StaticEditorFlags.OccluderStatic));   // not in the baked occlusion data: as an occludee it would be culled everywhere

        string door = "no back door (a plain wall)";
        EditorSceneManager.MarkSceneDirty(hut.scene);
        return $"[R9OldHutWall] back wall: {kept} front-wall triangles mirrored to -Z ({V.Count} verts); {door}";
    }
}
