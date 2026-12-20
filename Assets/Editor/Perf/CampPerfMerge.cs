#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

// 12-19 (the 5 ms goal): a mesh with several plant materials went out as one draw per material, twice a frame (depth
// texture, then colour). This folds such a mesh into one submesh and one Campsite/Carpet material: the old submesh
// number goes into uv0.z, and the merged material holds each old material's textures and numbers in that slot.
// Run from the menu or CampPerfMerge.Carpets(). The meshes are changed in place; the renderers in the given prefab
// get the one merged material. Running it again does nothing (a mesh with one submesh is skipped).
public static class CampPerfMerge
{
    const string Gen = "Assets/Campsite/Generated/";

    [MenuItem("Campsite/Perf/Merge carpet materials")]
    public static string Carpets() { return Merge("Assets/Campsite/ScenePrefabs/CarpetPatches.prefab", "carpet_merged_"); }

    [MenuItem("Campsite/Perf/Merge tall plant materials")]
    public static string TallPlants() { return Merge("Assets/Campsite/ScenePrefabs/GroundCoverTall.prefab", "tall_merged_"); }

    public static string Merge(string prefabPath, string prefix)
    {
        var log = new System.Text.StringBuilder();
        var root = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            var sets = new Dictionary<string, Material>();
            int swapped = 0, meshes = 0;
            var done = new HashSet<Mesh>();
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var mats = r.sharedMaterials;
                if (mats.Length < 2 || mats.Length > 4 || mats.Any(m => m == null)) continue;
                if (mats.Length != mf.sharedMesh.subMeshCount && !done.Contains(mf.sharedMesh)) { log.AppendLine("skip " + r.name + ": " + mats.Length + " materials, " + mf.sharedMesh.subMeshCount + " submeshes"); continue; }
                string key = string.Join("+", mats.Select(m => m.name));
                if (!sets.TryGetValue(key, out var merged))
                {
                    string why;
                    merged = MakeMaterial(mats, prefix + sets.Count, out why);
                    if (merged == null) { log.AppendLine("cannot merge " + key + ": " + why); sets[key] = null; continue; }
                    sets[key] = merged;
                    log.AppendLine("material " + merged.name + " = " + key);
                }
                if (merged == null) continue;
                if (done.Add(mf.sharedMesh)) { MergeMesh(mf.sharedMesh); meshes++; }
                r.sharedMaterials = new[] { merged };
                swapped++;
            }
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            AssetDatabase.SaveAssets();
            log.AppendLine("meshes " + meshes + ", renderers " + swapped);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        return log.ToString();
    }

    static Material MakeMaterial(Material[] mats, string name, out string why)
    {
        why = "";
        var sh = Shader.Find("Campsite/Carpet");
        if (sh == null) { why = "no Campsite/Carpet shader"; return null; }
        string path = Gen + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh;
        m.enableInstancing = true;
        Texture first = null;
        for (int i = 0; i < mats.Length; i++)
        {
            var s = mats[i];
            var tex = s.GetTexture("_MainTex"); var nrm = s.GetTexture("_BumpMap");
            if (tex == null || nrm == null) { why = s.name + " has no albedo or normal map"; return null; }
            if (s.GetTextureScale("_MainTex") != Vector2.one || s.GetTextureOffset("_MainTex") != Vector2.zero) { why = s.name + " has a texture scale or offset"; return null; }
            foreach (var t in new[] { tex, nrm })
            {
                if (first == null) first = t;
                if (t.filterMode != first.filterMode || t.wrapMode != first.wrapMode || t.anisoLevel != first.anisoLevel || t.mipMapBias != first.mipMapBias) { why = t.name + " samples differently from " + first.name; return null; }
            }
            Vector4 A, B = new Vector4(0.35f, 0.4f, 1f, 0f); Color C = Color.white;
            if (s.shader.name == "Campsite/Foliage")
            {
                if (s.IsKeywordEnabled("_LV_PER_VERTEX")) { why = s.name + " lights per vertex"; return null; }
                A = new Vector4(0f, s.GetFloat("_Cutoff"), s.GetFloat("_Value"), s.GetFloat("_Saturation"));
                B = new Vector4(s.GetFloat("_Wrap"), s.GetFloat("_Translucency"), 1f, 0f);
            }
            else if (s.shader.name == "Campsite/Prop Fade")
            {
                var kw = s.shaderKeywords.Where(k => k != "_NORMALMAP").ToArray();
                if (kw.Length > 0 || !s.IsKeywordEnabled("_NORMALMAP")) { why = s.name + " uses keywords [" + string.Join(" ", s.shaderKeywords) + "]"; return null; }
                A = new Vector4(1f, 0f, s.GetFloat("_Glossiness"), s.GetFloat("_Metallic"));
                B = new Vector4(0f, 0f, s.GetFloat("_BumpScale"), 0f);
                C = s.GetColor("_Color");
            }
            else { why = s.name + " uses " + s.shader.name; return null; }
            m.SetTexture("_Tex" + i, tex); m.SetTexture("_Nrm" + i, nrm);
            m.SetVector("_A" + i, A); m.SetVector("_B" + i, B); m.SetColor("_C" + i, C);
        }
        EditorUtility.SetDirty(m);
        return m;
    }

    // every submesh into one, the submesh number into uv0.z. A vertex two submeshes share is split.
    static void MergeMesh(Mesh mesh)
    {
        int n = mesh.vertexCount, subs = mesh.subMeshCount;
        var uv = new List<Vector2>(); mesh.GetUVs(0, uv);
        var slot = new int[n]; for (int i = 0; i < n; i++) slot[i] = -1;
        var all = new List<int>();
        var extra = new List<(int src, int slot)>();
        for (int s = 0; s < subs; s++)
        {
            var tri = mesh.GetTriangles(s);
            for (int i = 0; i < tri.Length; i++)
            {
                int v = tri[i];
                if (slot[v] == -1) slot[v] = s;
                else if (slot[v] != s)
                {
                    int found = -1;
                    for (int e = 0; e < extra.Count; e++) if (extra[e].src == v && extra[e].slot == s) { found = n + e; break; }
                    if (found < 0) { extra.Add((v, s)); found = n + extra.Count - 1; }
                    tri[i] = found;
                }
            }
            all.AddRange(tri);
        }
        if (extra.Count > 0) throw new System.Exception(mesh.name + ": " + extra.Count + " vertices are shared between submeshes (not handled)");
        var uv3 = new List<Vector3>(n);
        for (int i = 0; i < n; i++) uv3.Add(new Vector3(uv[i].x, uv[i].y, Mathf.Max(0, slot[i])));
        var bounds = mesh.bounds;
        mesh.SetUVs(0, uv3);
        mesh.subMeshCount = 1;
        mesh.SetTriangles(all, 0, false);
        mesh.bounds = bounds;
        EditorUtility.SetDirty(mesh);
    }
}
#endif
