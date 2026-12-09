using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Round 19: the lake log cabin's wood (BuildingsKit/PierCabin, model 19_log_cabin), applied IN PLACE to the open scene.
// Cor 12-03: "can you also work on the log cabin log textures? the cut ends look odd, and the whole thing could probably use
// a material touch up". What was odd: every log is one capped cylinder whose UVs run 0..1 round it and 0..1 along it, so
//   - the round cut ends (the corner notches, and the logs cut at the door and windows) had no UVs of their own: the side's
//     mapping smeared into pinwheel streaks across each disc;
//   - the stylised "Dellis American Oak" picture was stretched along every log by its length (a 3.4 m log and a 0.5 m stub
//     each got one copy: 1:5.6 on the long logs), and its flat orange-brown went olive under the forest's green light;
//   - the door, frames and beams ("Dark Stained Oak", Wood077 at 1 tile per face) read near black, and the roof boards
//     ("Old planks", 4 planks across the picture) had the picture's planks running ACROSS each 14 cm board.
// What this does (idempotent: each run rebuilds the same meshes into the same asset and re-sets the same materials):
//   - every model mesh of the cabin (under PierCabin, from 19_log_cabin.fbx or this patch's mesh asset) with the log, trim
//     or roof material gets a copy (name + "_r19", all in Assets/Campsite/Generated/r9_piercabin_meshes.asset) swapped into
//     its MeshFilter: a plain mesh swap (the MeshColliders keep the original meshes: same shape);
//   - round meshes (the logs; the trim-wood ridge log too, when its caps are real polygon discs): principal axis by PCA; triangles whose face normal is within 32 degrees of the axis are the
//     end caps -> submesh 1 with a planar UV per end, centred on that end, its rim at radius 0.46 (where the end texture's
//     rim is), a random turn per end; the rest -> submesh 0, u = angle round the log (seam vertices doubled), v = distance
//     along it / (2 x circumference) (the grain stretched 2:1 along the log, like real log grain; one repeat ~1.2 m), random
//     offsets per log so no two logs line up;
//   - flat pieces (the gable boards, door, frames, beams, roof boards): box UVs in metres on their own principal axes
//     (grain along the longest side), a random offset each;
//   - materials (Campsite/Prop Fade, so Light Volumes light them): cabin_log (Poly Haven rough_wood, graded warmer: a
//     weathered, bark-stripped log; normal + smoothness maps), cabin_log_end (ambientCG TreeEnd003 warped to a centred disc:
//     rings, drying checks, darker weathered rim), cabin_trim (the log wood stained dark brown, for the old near-black oak),
//     cabin_roof (the log wood greyer: roof boards weather most). Textures by mech/r19cabin/tools/cabin_textures.py.
// The lore pieces (padlock, hasp, buckets, lanterns, furniture, tape) are not model meshes and are never touched; the glass,
// steel and lamp materials and the floor ("Old planks 2 5", reads fine) stay as they are. It does not save the scene.
public static class R9CabinLogs
{
    const string Dir = "Assets/Buildings/CabinLogs/", Gen = "Assets/Buildings/Generated/bld_19_log_cabin_";
    const string Fbx = "Assets/Buildings/Models/19_log_cabin/19_log_cabin.fbx", MeshAsset = "Assets/Campsite/Generated/r9_piercabin_meshes.asset";
    const string Fade = "Campsite/Prop Fade", Suffix = "_r19";
    const float Disc = 0.46f;             // UV radius of the end texture's rim
    const float EndCos = 0.85f;           // |face normal . log axis| above this = an end cap
    static List<string> log;

    enum Kind { None, Log, Trim, Roof }

    [MenuItem("Campsite/Patches/R9CabinLogs (log cabin: end grain, weathered logs, trim and roof)")]
    public static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        if (Shader.Find(Fade) == null) return "[R9CabinLogs] shader " + Fade + " missing: nothing done";
        var cabin = GameObject.Find("BuildingsKit/PierCabin");
        if (cabin == null) return "[R9CabinLogs] no BuildingsKit/PierCabin in the open scene: nothing done";
        AssetDatabase.Refresh();

        // ---- textures (importers set in code: normal maps as NormalMap, the smoothness map linear)
        var alb = Tex(Dir + "cabin_log.png", false, true);
        var nrm = Tex(Dir + "cabin_log_nor.png", true, false);
        var ms = Tex(Dir + "cabin_log_ms.png", false, false);
        var endAlb = Tex(Dir + "cabin_log_end.png", false, true);
        var endNrm = Tex(Dir + "cabin_log_end_nor.png", true, false);
        if (alb == null || nrm == null || ms == null || endAlb == null || endNrm == null)
            return "[R9CabinLogs] textures missing in " + Dir + " (copy mech/r19cabin/A/Assets/Buildings/CabinLogs first): nothing done";

        // ---- materials
        var oldLog = AssetDatabase.LoadAssetAtPath<Material>(Gen + "Dellis_American_Oak_Tar_2_118.mat");
        var oldTrim = AssetDatabase.LoadAssetAtPath<Material>(Gen + "Dark_Stained_Oak_3D_Procedural_Cabana_32.mat");
        var oldRoof = AssetDatabase.LoadAssetAtPath<Material>(Gen + "Old_planks_2_5_0.mat");
        var logM = Mat("cabin_log", alb, nrm, 1f, ms, 0.6f, 0f, Color.white);
        var endM = Mat("cabin_log_end", endAlb, endNrm, 1f, null, 0f, 0.08f, Color.white);
        var trimM = Mat("cabin_trim", alb, nrm, 1f, ms, 0.7f, 0f, new Color(0.55f, 0.42f, 0.33f));
        var roofM = Mat("cabin_roof", alb, nrm, 1f, ms, 0.5f, 0f, new Color(0.80f, 0.78f, 0.76f));

        // ---- the cabin's model meshes
        var fbxMeshes = AssetDatabase.LoadAllAssetsAtPath(Fbx).OfType<Mesh>().GroupBy(m => m.name).ToDictionary(g => g.Key, g => g.First());
        int logs = 0, ends = 0, trimLogs = 0, flats = 0, trims = 0, roofs = 0, skipped = 0, kept = 0;
        var done = new Dictionary<Mesh, Mesh>();
        foreach (var mr in cabin.GetComponentsInChildren<MeshRenderer>(true))
        {
            var mf = mr.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
            var m0 = mr.sharedMaterials.Length > 0 ? mr.sharedMaterials[0] : null;
            Kind kind = m0 == null ? Kind.None
                : (m0 == oldLog || m0 == logM) ? Kind.Log
                : (m0 == oldTrim || m0 == trimM) ? Kind.Trim
                : (m0 == oldRoof || m0 == roofM) ? Kind.Roof : Kind.None;
            if (kind == Kind.None) continue;
            string mp = AssetDatabase.GetAssetPath(mf.sharedMesh);
            if (mp != Fbx && mp != MeshAsset) { kept++; continue; }           // not a model mesh (lore, furniture): leave it
            Mesh src = mf.sharedMesh;
            if (mp == MeshAsset)
            {
                string on = src.name.EndsWith(Suffix) ? src.name.Substring(0, src.name.Length - Suffix.Length) : src.name;
                if (!fbxMeshes.TryGetValue(on, out src)) { log.Add("WARNING no FBX mesh " + on + " for " + mr.name); skipped++; continue; }
            }
            Undo.RecordObject(mf, "R9CabinLogs"); Undo.RecordObject(mr, "R9CabinLogs");
            if (!done.TryGetValue(src, out var dst))
            {
                var r = Remap(src, mr.transform.localToWorldMatrix, kind);
                if (r == null) { skipped++; continue; }
                dst = r; done[src] = dst;
            }
            mf.sharedMesh = dst;
            bool round = dst.subMeshCount == 2;
            if (kind == Kind.Log) { if (round) { logs++; ends += 2; } else flats++; }
            else if (kind == Kind.Trim) { trims++; if (round) { trimLogs++; ends += 2; } } else roofs++;
            var body = kind == Kind.Log ? logM : kind == Kind.Trim ? trimM : roofM;
            mr.sharedMaterials = round ? new[] { body, endM } : new[] { body };
            EditorUtility.SetDirty(mf); EditorUtility.SetDirty(mr);
        }
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(cabin.scene);
        log.Insert(0, $"{logs} logs re-mapped with end-grain caps (cabin_log + cabin_log_end), {flats} flat log-wood pieces, {trims} trim/door pieces (cabin_trim; {trimLogs} of them round, with end grain), {roofs} roof boards (cabin_roof), {done.Count} meshes in {MeshAsset}");
        if (skipped > 0) log.Add($"{skipped} skipped");
        if (kept > 0) log.Add($"{kept} non-model renderers with those materials left alone");
        return "[R9CabinLogs] " + string.Join("; ", log);
    }

    // ================================================================================================= assets
    static Texture2D Tex(string path, bool normal, bool srgb)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) return null;
        bool dirty = false;
        var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        if (ti.textureType != type) { ti.textureType = type; dirty = true; }
        if (!normal && ti.sRGBTexture != srgb) { ti.sRGBTexture = srgb; dirty = true; }
        if (ti.maxTextureSize != 1024) { ti.maxTextureSize = 1024; dirty = true; }
        if (ti.wrapMode != TextureWrapMode.Repeat) { ti.wrapMode = TextureWrapMode.Repeat; dirty = true; }
        if (!ti.mipmapEnabled) { ti.mipmapEnabled = true; dirty = true; }
        if (ti.anisoLevel < 4) { ti.anisoLevel = 4; dirty = true; }     // logs are seen at grazing angles along the walls
        if (dirty) ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Material Mat(string name, Texture2D alb, Texture2D nrm, float bump, Texture2D ms, float glossScale, float smooth, Color tint)
    {
        string path = Dir + name + ".mat";
        var sh = Shader.Find(Fade);
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        if (m.shader != sh) m.shader = sh;
        m.SetTexture("_MainTex", alb); m.SetTextureScale("_MainTex", Vector2.one); m.SetTextureOffset("_MainTex", Vector2.zero);
        m.SetColor("_Color", tint);
        m.SetTexture("_BumpMap", nrm); m.SetFloat("_BumpScale", bump); m.EnableKeyword("_NORMALMAP");
        m.SetFloat("_Metallic", 0f); m.SetFloat("_Glossiness", smooth);
        if (ms != null) { m.SetTexture("_MetallicGlossMap", ms); m.SetFloat("_GlossMapScale", glossScale); m.EnableKeyword("_METALLICGLOSSMAP"); }
        else { m.SetTexture("_MetallicGlossMap", null); m.DisableKeyword("_METALLICGLOSSMAP"); }
        m.SetFloat("_SmoothnessTextureChannel", 0f); m.DisableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
        m.DisableKeyword("_ALPHATEST_ON"); m.DisableKeyword("_DETAIL_MULX2"); m.DisableKeyword("_EMISSION"); m.DisableKeyword("_PROPFADE_OCCLUSION");
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    // a mesh by name inside the patch's multi-mesh asset (made on first use), cleared for refilling (keeps its identity)
    static Mesh MeshIn(string name)
    {
        var m = AssetDatabase.LoadAllAssetsAtPath(MeshAsset).OfType<Mesh>().FirstOrDefault(x => x.name == name);
        if (m != null) { m.Clear(); return m; }
        m = new Mesh { name = name };
        if (AssetDatabase.LoadMainAssetAtPath(MeshAsset) == null) AssetDatabase.CreateAsset(m, MeshAsset);
        else AssetDatabase.AddObjectToAsset(m, MeshAsset);
        return m;
    }

    // ================================================================================================= UVs
    static Mesh Remap(Mesh src, Matrix4x4 toWorld, Kind kind)
    {
        var v = src.vertices; var n = src.normals;
        if (v.Length == 0) { log.Add("WARNING could not read " + src.name); return null; }
        var tris = new List<int>();
        for (int s = 0; s < src.subMeshCount; s++) tris.AddRange(src.GetTriangles(s));
        if (tris.Count < 3) return null;
        var col = src.colors;
        var extra = new List<Vector4>[3];
        for (int c = 1; c <= 3; c++) { var l = new List<Vector4>(); src.GetUVs(c, l); if (l.Count == v.Length) extra[c - 1] = l; }

        Pca(v, out var ctr, out var ax0, out var ax1, out var ax2, out var e0, out var e1, out var e2);
        var rng = new System.Random(Hash(src.name));
        float ou = (float)rng.NextDouble(), ov = (float)rng.NextDouble(), turn = (float)(rng.NextDouble() * 2 * Mathf.PI);
        bool round = (kind == Kind.Log || kind == Kind.Trim) && e1 > 0 && e0 / e1 > 0.5f && e2 > 4f * e1;

        // new vertices: (source vertex, group) -> index; groups: 0/1 body (1 = wrapped past the seam), 2/3 the two ends,
        // 4.. box faces
        var map = new Dictionary<long, int>();
        var nv = new List<Vector3>(); var nn = new List<Vector3>(); var nuv = new List<Vector2>(); var nc = new List<Color>();
        var nx = new[] { new List<Vector4>(), new List<Vector4>(), new List<Vector4>() };
        var body = new List<int>(); var endT = new List<int>();
        int Vert(int i, int group, Vector2 uv)
        {
            long key = ((long)i << 4) | (uint)group;
            if (map.TryGetValue(key, out int k)) return k;
            k = nv.Count; map[key] = k;
            nv.Add(v[i]); if (n.Length == v.Length) nn.Add(n[i]); nuv.Add(uv);
            if (col.Length == v.Length) nc.Add(col[i]);
            for (int c = 0; c < 3; c++) if (extra[c] != null) nx[c].Add(extra[c][i]);
            return k;
        }

        if (round)
        {
            // radius (90th percentile of the distance from the axis) and the world scale across / along the log
            var rs = v.Select(p => { var d = p - ctr; return (d - Vector3.Dot(d, ax2) * ax2).magnitude; }).OrderBy(x => x).ToArray();
            float R = rs[(int)(rs.Length * 0.9f)];
            float kAx = toWorld.MultiplyVector(ax2).magnitude, kPerp = toWorld.MultiplyVector(ax0).magnitude;
            float circ = 2f * Mathf.PI * R * kPerp;
            if (circ <= 1e-5f) return null;
            float sMin = float.MaxValue, sMax = float.MinValue;
            foreach (var p in v) { float s = Vector3.Dot(p - ctr, ax2); sMin = Mathf.Min(sMin, s); sMax = Mathf.Max(sMax, s); }
            float sMid = (sMin + sMax) * 0.5f;
            // the two ends: which triangles, and each end's centre and rim radius (from its own vertices)
            var endTris = new List<int>[2] { new List<int>(), new List<int>() };
            var bodyTris = new List<int>();
            for (int t = 0; t < tris.Count; t += 3)
            {
                Vector3 a = v[tris[t]], b = v[tris[t + 1]], c = v[tris[t + 2]];
                var fn = Vector3.Cross(b - a, c - a); float ln = fn.magnitude;
                if (ln > 0 && Mathf.Abs(Vector3.Dot(fn, ax2)) / ln > EndCos)
                {
                    float s = Vector3.Dot((a + b + c) / 3f - ctr, ax2);
                    endTris[s > sMid ? 1 : 0].Add(t);
                }
                else bodyTris.Add(t);
            }
            // a square trim beam also passes the PCA test: only a real round log (polygon-disc caps) counts as one
            if (kind != Kind.Log && endTris[0].Count + endTris[1].Count < 24) { round = false; bodyTris.Clear(); endTris[0].Clear(); endTris[1].Clear(); }
            foreach (int t in bodyTris)
            {
                var u3 = new float[3];
                for (int j = 0; j < 3; j++)
                {
                    var d = v[tris[t + j]] - ctr;
                    u3[j] = Mathf.Atan2(Vector3.Dot(d, ax1), Vector3.Dot(d, ax0)) / (2f * Mathf.PI);
                }
                bool wrap = Mathf.Max(u3[0], Mathf.Max(u3[1], u3[2])) - Mathf.Min(u3[0], Mathf.Min(u3[1], u3[2])) > 0.5f;
                for (int j = 0; j < 3; j++)
                {
                    int i = tris[t + j]; bool w = wrap && u3[j] < 0;
                    float u = u3[j] + (w ? 1f : 0f) + ou;
                    float vv = Vector3.Dot(v[i] - ctr, ax2) * kAx / (2f * circ) + ov;
                    body.Add(Vert(i, w ? 1 : 0, new Vector2(u, vv)));
                }
            }
            for (int e = 0; e < 2; e++)
            {
                if (endTris[e].Count == 0) continue;
                var ids = new HashSet<int>(); foreach (int t in endTris[e]) { ids.Add(tris[t]); ids.Add(tris[t + 1]); ids.Add(tris[t + 2]); }
                var cc = Vector3.zero; foreach (int i in ids) cc += v[i]; cc /= ids.Count;
                float rc = 1e-6f;
                foreach (int i in ids) { var d = v[i] - cc; rc = Mathf.Max(rc, (d - Vector3.Dot(d, ax2) * ax2).magnitude); }
                float ang = turn + e * 2.1f, ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
                foreach (int t in endTris[e])
                    for (int j = 0; j < 3; j++)
                    {
                        int i = tris[t + j]; var d = v[i] - cc;
                        float x = Vector3.Dot(d, ax0), y = Vector3.Dot(d, ax1);
                        endT.Add(Vert(i, 2 + e, new Vector2(0.5f + (ca * x - sa * y) / rc * Disc, 0.5f + (sa * x + ca * y) / rc * Disc)));
                    }
            }
            if (endT.Count == 0) round = false;        // no caps found (should not happen): one submesh, like a flat piece
        }
        if (!round)
        {
            body.Clear(); endT.Clear(); map.Clear(); nv.Clear(); nn.Clear(); nuv.Clear(); nc.Clear(); foreach (var l in nx) l.Clear();
            // box UVs in metres on the piece's own axes, grain (v) along the longest side
            float tu = kind == Kind.Trim ? 1.0f : 1.2f, tv = kind == Kind.Log ? 2.4f : tu;
            var axes = new[] { ax0, ax1, ax2 };
            var k = axes.Select(a => toWorld.MultiplyVector(a).magnitude).ToArray();
            for (int t = 0; t < tris.Count; t += 3)
            {
                Vector3 a = v[tris[t]], b = v[tris[t + 1]], c = v[tris[t + 2]];
                var fn = Vector3.Cross(b - a, c - a);
                float d0 = Mathf.Abs(Vector3.Dot(fn, ax0)), d1 = Mathf.Abs(Vector3.Dot(fn, ax1)), d2 = Mathf.Abs(Vector3.Dot(fn, ax2));
                int face = d0 >= d1 && d0 >= d2 ? 0 : d1 >= d2 ? 1 : 2;
                int pu = face == 0 ? 1 : 0, pv = face == 2 ? 1 : 2;
                for (int j = 0; j < 3; j++)
                {
                    int i = tris[t + j]; var d = v[i] - ctr;
                    body.Add(Vert(i, 4 + face, new Vector2(Vector3.Dot(d, axes[pu]) * k[pu] / tu + ou, Vector3.Dot(d, axes[pv]) * k[pv] / tv + ov)));
                }
            }
        }

        var m = MeshIn(src.name + Suffix);
        m.indexFormat = nv.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        m.SetVertices(nv);
        if (nn.Count == nv.Count) m.SetNormals(nn);
        if (nc.Count == nv.Count) m.SetColors(nc);
        m.SetUVs(0, nuv);
        for (int c = 0; c < 3; c++) if (nx[c].Count == nv.Count) m.SetUVs(c + 1, nx[c]);
        m.subMeshCount = round ? 2 : 1;
        m.SetTriangles(body, 0);
        if (round) m.SetTriangles(endT, 1);
        if (nn.Count != nv.Count) m.RecalculateNormals();
        m.RecalculateTangents();
        m.RecalculateBounds();
        EditorUtility.SetDirty(m);
        return m;
    }

    // principal axes of the vertex cloud (Jacobi on the 3x3 covariance), ax0 = least spread .. ax2 = most (the log's axis)
    static void Pca(Vector3[] v, out Vector3 c, out Vector3 ax0, out Vector3 ax1, out Vector3 ax2, out float e0, out float e1, out float e2)
    {
        double cx = 0, cy = 0, cz = 0; foreach (var p in v) { cx += p.x; cy += p.y; cz += p.z; }
        cx /= v.Length; cy /= v.Length; cz /= v.Length; c = new Vector3((float)cx, (float)cy, (float)cz);
        var a = new double[3, 3];
        foreach (var p in v)
        {
            double x = p.x - cx, y = p.y - cy, z = p.z - cz;
            a[0, 0] += x * x; a[0, 1] += x * y; a[0, 2] += x * z; a[1, 1] += y * y; a[1, 2] += y * z; a[2, 2] += z * z;
        }
        a[1, 0] = a[0, 1]; a[2, 0] = a[0, 2]; a[2, 1] = a[1, 2];
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) a[i, j] /= v.Length;
        var V = new double[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        for (int sweep = 0; sweep < 50; sweep++)
        {
            double off = a[0, 1] * a[0, 1] + a[0, 2] * a[0, 2] + a[1, 2] * a[1, 2];
            if (off < 1e-30) break;
            for (int p = 0; p < 2; p++)
                for (int q = p + 1; q < 3; q++)
                {
                    if (System.Math.Abs(a[p, q]) < 1e-30) continue;
                    double th = (a[q, q] - a[p, p]) / (2 * a[p, q]);
                    double t = System.Math.Sign(th) / (System.Math.Abs(th) + System.Math.Sqrt(th * th + 1)); if (th == 0) t = 1;
                    double cs = 1 / System.Math.Sqrt(t * t + 1), sn = t * cs;
                    for (int k = 0; k < 3; k++)
                    {
                        double akp = a[k, p], akq = a[k, q];
                        a[k, p] = cs * akp - sn * akq; a[k, q] = sn * akp + cs * akq;
                    }
                    for (int k = 0; k < 3; k++)
                    {
                        double apk = a[p, k], aqk = a[q, k];
                        a[p, k] = cs * apk - sn * aqk; a[q, k] = sn * apk + cs * aqk;
                    }
                    for (int k = 0; k < 3; k++)
                    {
                        double vkp = V[k, p], vkq = V[k, q];
                        V[k, p] = cs * vkp - sn * vkq; V[k, q] = sn * vkp + cs * vkq;
                    }
                }
        }
        var order = new[] { 0, 1, 2 }.OrderBy(i => a[i, i]).ToArray();
        Vector3 Col(int i) => new Vector3((float)V[0, i], (float)V[1, i], (float)V[2, i]).normalized;
        ax0 = Col(order[0]); ax1 = Col(order[1]); ax2 = Col(order[2]);
        ax1 = Vector3.Cross(ax2, ax0).normalized;                     // a right-handed, exactly orthogonal frame
        e0 = (float)a[order[0], order[0]]; e1 = (float)a[order[1], order[1]]; e2 = (float)a[order[2], order[2]];
    }

    static int Hash(string s) { unchecked { int h = (int)2166136261; foreach (char ch in s) h = (h ^ ch) * 16777619; return h & 0x7fffffff; } }
}
