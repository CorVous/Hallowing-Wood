using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-04 (09:28 video, 17:27): "smooth out the collision on all the bridges, it's very bumpy". Each footbridge
// (Bridges/Bridge_k) walked on its own render mesh's MeshCollider: every plank edge and gap. Now each gets a smooth
// walking surface of its own (R33Deck: a strip following the deck's arch, heights read off the old collider down the
// centre line and smoothed, plus a wall 1.1 m high along each side where the railings are), and the old collider is
// switched off. Idempotent (R33Deck is rebuilt; the old collider is re-enabled while measuring). Does not save.
public static class R9BridgeSmooth
{
    const string Gen = "Assets/Campsite/Generated/";
    static List<string> log;

    [MenuItem("Campsite/Patches/R9BridgeSmooth (smooth walking surface on the footbridges)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        var root = GameObject.Find("Bridges");
        if (root == null) return "[R9BridgeSmooth] no Bridges";
        foreach (Transform b in root.transform) Bridge(b);
        EditorSceneManager.MarkSceneDirty(root.scene);
        var s = "[R9BridgeSmooth] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static void Bridge(Transform b)
    {
        var old = b.GetComponent<MeshCollider>();
        if (old == null) { log.Add(b.name + ": no MeshCollider, skipped"); return; }
        var prev = b.Find("R33Deck"); if (prev != null) Object.DestroyImmediate(prev.gameObject);
        old.enabled = true;
        Physics.SyncTransforms();
        var mf = b.GetComponent<MeshFilter>(); var mb = mf.sharedMesh.bounds;   // local: long axis z, base y 0
        Vector3 fwd = b.TransformDirection(Vector3.forward); fwd.y = 0; fwd.Normalize();
        Vector3 right = new Vector3(fwd.z, 0, -fwd.x);
        Vector3 c0 = b.TransformPoint(new Vector3(mb.center.x, 0, mb.center.z));
        float len = Vector3.Scale(mb.size, b.lossyScale).z;
        float top = b.TransformPoint(new Vector3(0, mb.max.y, 0)).y + 2f;

        float Hit(Vector3 xz, out bool ok)
        {
            var o = new Vector3(xz.x, top, xz.z);
            ok = old.Raycast(new Ray(o, Vector3.down), out var h, 30f);
            return ok ? h.point.y : 0f;
        }
        // the deck's half width: out from the centre line until the surface jumps (a rail) or ends
        var halves = new List<float>();
        foreach (float f in new[] { -0.3f, -0.15f, 0f, 0.15f, 0.3f })
        {
            var p = c0 + fwd * (len * f);
            float yc = Hit(p, out bool okc); if (!okc) continue;
            foreach (float side in new[] { -1f, 1f })
            {
                float good = 0f; int bad = 0;
                for (float w = 0.05f; w < 3.2f; w += 0.05f)
                {
                    float y = Hit(p + right * side * w, out bool ok);
                    if (ok && Mathf.Abs(y - yc) <= 0.15f) { good = w; bad = 0; }
                    else if (++bad >= 4) break;   // a rail or the edge, not one plank gap
                }
                halves.Add(good);
            }
        }
        halves.Sort();
        float half = halves.Count > 0 ? halves[halves.Count / 2] : 1.5f;
        half = Mathf.Clamp(half, 0.8f, 2.4f);
        // heights down the centre line (the planks' tops: the highest of three across)
        int n = 60;
        var ts = new List<float>(); var hs = new List<float>();
        for (int i = 0; i <= n; i++)
        {
            float t = -len / 2 + len * i / n;
            var p = c0 + fwd * t;
            float best = float.MinValue;
            foreach (float x in new[] { -half * 0.5f, 0f, half * 0.5f }) { float y = Hit(p + right * x, out bool ok); if (ok) best = Mathf.Max(best, y); }
            if (best > float.MinValue) { ts.Add(t); hs.Add(best); }
        }
        if (ts.Count < 6) { log.Add(b.name + ": WARNING only " + ts.Count + " deck samples: left as it is"); return; }
        // smooth: a least-squares quartic through the deck heights (the arch, pitched when the banks differ)
        int D = 5; var A = new double[D, D + 1]; float tmid = (ts[0] + ts[ts.Count - 1]) / 2f, tsc = Mathf.Max(1f, (ts[ts.Count - 1] - ts[0]) / 2f);
        for (int i = 0; i < ts.Count; i++)
        {
            double x = (ts[i] - tmid) / tsc; var pw = new double[2 * D]; pw[0] = 1; for (int k = 1; k < 2 * D; k++) pw[k] = pw[k - 1] * x;
            for (int r = 0; r < D; r++) { for (int c = 0; c < D; c++) A[r, c] += pw[r + c]; A[r, D] += pw[r] * hs[i]; }
        }
        for (int c = 0; c < D; c++)
        {
            int piv = c; for (int r = c + 1; r < D; r++) if (System.Math.Abs(A[r, c]) > System.Math.Abs(A[piv, c])) piv = r;
            for (int k = 0; k <= D; k++) { var tmp = A[c, k]; A[c, k] = A[piv, k]; A[piv, k] = tmp; }
            for (int r = 0; r < D; r++) { if (r == c) continue; double f = A[r, c] / A[c, c]; for (int k = c; k <= D; k++) A[r, k] -= f * A[c, k]; }
        }
        var coef = new double[D]; for (int r = 0; r < D; r++) coef[r] = A[r, D] / A[r, r];
        var sm = new float[hs.Count];
        for (int i = 0; i < hs.Count; i++) { double x = (ts[i] - tmid) / tsc, y = 0, pw = 1; for (int k = 0; k < D; k++) { y += coef[k] * pw; pw *= x; } sm[i] = (float)y; }
        float maxBump = 0, above = 0, below = 0;
        for (int i = 0; i < hs.Count; i++) { maxBump = Mathf.Max(maxBump, Mathf.Abs(hs[i] - sm[i])); above = Mathf.Max(above, sm[i] - hs[i]); below = Mathf.Max(below, hs[i] - sm[i]); }
        log.Add($"{b.name}: deck heights " + string.Join(" ", hs.Select(h => h.ToString("F2"))) + " | smooth over planks by up to " + (above * 100).ToString("F0") + " cm, under by up to " + (below * 100).ToString("F0") + " cm");
        // the mesh, built in world space then put into the bridge's local space
        var v = new List<Vector3>(); var tri = new List<int>();
        const float wallH = 1.1f;
        for (int i = 0; i < ts.Count; i++)
        {
            var p = c0 + fwd * ts[i]; p.y = sm[i];
            v.Add(p - right * half); v.Add(p + right * half);
            v.Add(p - right * half + Vector3.up * wallH); v.Add(p + right * half + Vector3.up * wallH);
        }
        for (int i = 0; i < ts.Count - 1; i++)
        {
            int a = i * 4, c = (i + 1) * 4;
            // deck (up), both windings for the walls so either side blocks
            tri.AddRange(new[] { a, c, a + 1, a + 1, c, c + 1 });
            tri.AddRange(new[] { a, a + 2, c, c, a + 2, c + 2 }); tri.AddRange(new[] { a, c, a + 2, c, c + 2, a + 2 });
            tri.AddRange(new[] { a + 1, c + 1, a + 3, c + 1, c + 3, a + 3 }); tri.AddRange(new[] { a + 1, a + 3, c + 1, c + 1, a + 3, c + 3 });
        }
        // the deck must face up: fix the winding if the first triangle's normal points down
        var n0 = Vector3.Cross(v[tri[1]] - v[tri[0]], v[tri[2]] - v[tri[0]]);
        if (n0.y < 0) for (int i = 0; i < ts.Count - 1; i++) { int k = i * 30; int tmp = tri[k + 1]; tri[k + 1] = tri[k + 2]; tri[k + 2] = tmp; tmp = tri[k + 4]; tri[k + 4] = tri[k + 5]; tri[k + 5] = tmp; }
        var go = new GameObject("R33Deck"); go.layer = b.gameObject.layer;
        go.transform.SetParent(b, false);
        var m = new Mesh { name = "r33_deck_" + b.name };
        m.SetVertices(v.Select(p => b.InverseTransformPoint(p)).ToList()); m.SetTriangles(tri, 0); m.RecalculateNormals(); m.RecalculateBounds();
        string path = Gen + "r33_deck_" + b.name + ".asset";
        if (AssetDatabase.LoadAssetAtPath<Mesh>(path) != null) AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(m, path);
        go.AddComponent<MeshCollider>().sharedMesh = m;
        GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(b.gameObject) & ~(StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.BatchingStatic));
        old.enabled = false;
        log.Add($"{b.name}: smooth deck {ts.Count} samples over {len:F1} m, {half * 2:F2} m wide, rails 1.1 m; planks were up to {maxBump * 100:F0} cm off the smooth line; old collider off");
    }
}
