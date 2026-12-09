using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// Round 33 (Cor 12-04 09:28 video, item #9): "patch how the dirt looks on the shovel" (20:31) and "once all the dirt is
// gone for the mounds, you don't need this black circle under the iron box" (21:03). Edits the open scene in place
// (needs the r33 DigSite.cs with hideWhenDone compiled first). Idempotent. Does not save.
//  1 every dig site with a box (LoreKit/DigSites/*, and any other DigSite with a box): its dark soil patch ("hole", R7Dig)
//    goes into DigSite.hideWhenDone: it still shows and grows while the mound is dug, and goes when the box is dug out
//  2 every FireShovel's loaded dirt ("dirt": a stretched built-in sphere in a flat brown) becomes a low lumpy heap of
//    soil made here (Assets/Lore/Generated/lore_shovel_dirt*.asset) sitting ON the blade: the blade's top face is found
//    by rays against temporary mesh colliders on the shovel's model, the heap covers the middle ~75% of it and its flat
//    underside sits 4 mm into the blade. Material: the mounds' soil (cf_bucket_dirt: soil texture + normal map), so a
//    load looks like what it came out of. Texture scale 1 per metre, as on the mounds.
public static class R9DigDirt
{
    const string Gen = "Assets/Lore/Generated/", CfGen = "Assets/CampfireTent/Generated/";
    static List<string> log;

    [MenuItem("Campsite/Patches/R9DigDirt (shovel dirt heap, dig patch gone when dug out)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        Step("dig patches", Patches);
        Step("shovel dirt", ShovelDirt);
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        string s = "[R9DigDirt] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static void Step(string what, System.Action a)
    {
        try { a(); Physics.SyncTransforms(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); }
    }

    static void Push(UdonSharpBehaviour b) { if (b == null) return; UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b); }
    static void Pull(UdonSharpBehaviour b) { if (b != null) UdonSharpEditorUtility.CopyUdonToProxy(b); }

    // ================================================================================================================ 1
    static void Patches()
    {
        int n = 0, none = 0;
        foreach (var ds in Object.FindObjectsOfType<DigSite>(true))
        {
            Pull(ds);
            if (ds.box == null) continue;
            var holes = (ds.grow ?? new Transform[0]).Where(t => t != null && t.name == "hole").Select(t => t.gameObject).ToArray();
            if (holes.Length == 0) { none++; continue; }
            ds.hideWhenDone = holes;
            Push(ds); n++;
        }
        log.Add($"1 {n} dig sites: the dark patch round the box goes once it is dug out ({none} box sites without a patch left alone)");
    }

    // ================================================================================================================ 2
    static void ShovelDirt()
    {
        var soil = AssetDatabase.LoadAssetAtPath<Material>(CfGen + "cf_bucket_dirt.mat");
        if (soil == null) { log.Add("2 WARNING no cf_bucket_dirt.mat: shovel dirt not changed"); return; }
        NormalImporter(soil.GetTexture("_BumpMap"));
        var meshes = new Dictionary<Mesh, Mesh>();   // shovel model -> heap
        int done = 0; var notes = new List<string>();
        foreach (var fs in Object.FindObjectsOfType<FireShovel>(true))
        {
            Pull(fs);
            if (fs.dirt == null || fs.blade == null) { notes.Add(fs.name + ": no dirt or blade"); continue; }
            var root = fs.transform; var blade = fs.blade; var dirt = fs.dirt.transform;
            var model = root.GetComponentsInChildren<MeshFilter>(true).Where(f => f.sharedMesh != null && !f.transform.IsChildOf(dirt)).OrderByDescending(f => f.sharedMesh.vertexCount).FirstOrDefault();
            if (model == null) { notes.Add(fs.name + ": no model mesh"); continue; }
            if (!Blade(root, blade, dirt, out var c, out float hw, out float hl, out string why)) { notes.Add(fs.name + ": " + why); continue; }
            if (!meshes.TryGetValue(model.sharedMesh, out var heap))
            {
                string path = Gen + "lore_shovel_dirt" + (meshes.Count == 0 ? "" : "_" + meshes.Count) + ".asset";
                heap = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                bool isNew = heap == null; if (isNew) heap = new Mesh();
                BuildHeap(heap, hw, hl, 0.045f);
                heap.name = System.IO.Path.GetFileNameWithoutExtension(path);
                if (isNew) AssetDatabase.CreateAsset(heap, path); else EditorUtility.SetDirty(heap);
                meshes[model.sharedMesh] = heap;
                log.Add($"2 heap {heap.name}: {hw * 2:F3} x {hl * 2:F3} m, 4.5 cm high, for model {model.sharedMesh.name}");
            }
            var mf = dirt.GetComponent<MeshFilter>(); if (mf == null) mf = dirt.gameObject.AddComponent<MeshFilter>();
            mf.sharedMesh = heap;
            var mr = dirt.GetComponent<MeshRenderer>(); if (mr == null) mr = dirt.gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterial = soil; mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = true;
            foreach (var col in dirt.GetComponents<Collider>()) Object.DestroyImmediate(col);   // a built-in sphere's collider, if any
            // the heap in the blade's frame, its underside at c
            dirt.SetPositionAndRotation(blade.TransformPoint(c), blade.rotation);
            var ls = dirt.parent != null ? dirt.parent.lossyScale : Vector3.one;
            dirt.localScale = new Vector3(1f / Mathf.Max(ls.x, 1e-4f), 1f / Mathf.Max(ls.y, 1e-4f), 1f / Mathf.Max(ls.z, 1e-4f));
            EditorUtility.SetDirty(dirt); EditorUtility.SetDirty(mf); EditorUtility.SetDirty(mr);
            done++;
        }
        AssetDatabase.SaveAssets();
        log.Add($"2 shovel dirt: {done} shovel(s) get the soil heap" + (notes.Count > 0 ? "; NOT CHANGED: " + string.Join("; ", notes) : ""));
    }

    static void NormalImporter(Texture t)
    {
        if (t == null) return;
        var ti = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(t)) as TextureImporter;
        if (ti != null && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); log.Add("2 " + t.name + " importer set to Normal map"); }
    }

    // the blade's top face in the blade's frame: c = the heap's base centre, hw / hl = the heap's half width (x) / length (z)
    static bool Blade(Transform root, Transform blade, Transform dirt, out Vector3 c, out float hw, out float hl, out string why)
    {
        c = Vector3.zero; hw = 0.06f; hl = 0.07f; why = "";
        var temp = new List<MeshCollider>();
        bool dirtWasOn = dirt.gameObject.activeSelf, rootWasOn = root.gameObject.activeSelf;
        try
        {
            root.gameObject.SetActive(true);   // a switched-off shovel (the fairy ring's, R9KeyDig): physics only sees active colliders
            dirt.gameObject.SetActive(false);
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || mf.transform.IsChildOf(dirt)) continue;
                var mc = mf.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; temp.Add(mc);
            }
            Physics.SyncTransforms();
            var pts = new List<Vector3>();
            for (float x = -0.14f; x <= 0.1401f; x += 0.01f)
                for (float z = -0.2f; z <= 0.2001f; z += 0.01f)
                {
                    var o = blade.TransformPoint(new Vector3(x, 0.3f, z));
                    float bestD = 1e9f; bool hit = false; Vector3 hp = Vector3.zero;
                    foreach (var h in Physics.RaycastAll(o, -blade.up, 0.6f, ~0, QueryTriggerInteraction.Collide))
                        if (h.collider is MeshCollider m && temp.Contains(m) && h.distance < bestD) { bestD = h.distance; hp = h.point; hit = true; }
                    if (hit) pts.Add(blade.InverseTransformPoint(hp));
                }
            if (pts.Count < 12) { why = $"only {pts.Count} blade hits (rays from the blade's up side found no blade)"; return false; }
            // the face: points near the blade's middle set its height; the face is every hit within 2.5 cm of it
            var mid = pts.Where(p => Mathf.Abs(p.x) < 0.04f && Mathf.Abs(p.z) < 0.05f).Select(p => p.y).OrderBy(y => y).ToList();
            if (mid.Count == 0) { why = "no blade under the blade marker"; return false; }
            float faceY = mid[mid.Count / 2];
            var face = pts.Where(p => Mathf.Abs(p.y - faceY) < 0.025f).ToList();
            float x0 = face.Min(p => p.x), x1 = face.Max(p => p.x), z0 = face.Min(p => p.z), z1 = face.Max(p => p.z);
            hw = Mathf.Clamp((x1 - x0) * 0.5f * 0.75f, 0.03f, 0.11f);
            hl = Mathf.Clamp((z1 - z0) * 0.5f * 0.7f, 0.035f, 0.13f);
            c = new Vector3((x0 + x1) * 0.5f, faceY - 0.004f, (z0 + z1) * 0.5f);
            return true;
        }
        finally
        {
            foreach (var mc in temp) if (mc != null) Object.DestroyImmediate(mc);
            dirt.gameObject.SetActive(dirtWasOn);
            root.gameObject.SetActive(rootWasOn);
            Physics.SyncTransforms();
        }
    }

    // a low lumpy heap, origin at the middle of its flat underside, half sizes hw (x) and hl (z), height h; uv 1 per metre
    static void BuildHeap(Mesh m, float hw, float hl, float h)
    {
        const int S = 28, R = 7;
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
        int V(Vector3 p) { v.Add(p); uv.Add(new Vector2(p.x + 0.37f, p.z + 0.61f)); return v.Count - 1; }
        int top = V(new Vector3(0f, h, 0f));
        var rings = new int[R, S];
        for (int j = 1; j <= R; j++)
            for (int i = 0; i < S; i++)
            {
                float f = j / (float)R, a = i * Mathf.PI * 2f / S, ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                // a lumpy outline and a lumpy dome, clods near the edge
                float edge = 1f + (Mathf.PerlinNoise(ca * 1.9f + 4.2f, sa * 1.9f + 1.3f) - 0.5f) * 0.28f;
                float y = j == R ? 0.002f : h * Mathf.Pow(1f - f * f, 0.75f) * (0.82f + 0.36f * Mathf.PerlinNoise(ca * 2.7f + f * 3.1f + 9f, sa * 2.7f + f * 2.3f));
                rings[j - 1, i] = V(new Vector3(ca * hw * f * edge, y, sa * hl * f * edge));
            }
        void Tri(int a, int b, int c, Vector3 hint)
        {
            var n = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
            if (Vector3.Dot(n, hint) < 0) { t.Add(a); t.Add(c); t.Add(b); } else { t.Add(a); t.Add(b); t.Add(c); }
        }
        for (int i = 0; i < S; i++) Tri(top, rings[0, i], rings[0, (i + 1) % S], Vector3.up);
        for (int j = 0; j < R - 1; j++)
            for (int i = 0; i < S; i++)
            {
                int i2 = (i + 1) % S; var o = v[rings[j, i]]; var hint = new Vector3(o.x, 0.4f, o.z);
                Tri(rings[j, i], rings[j + 1, i], rings[j + 1, i2], hint); Tri(rings[j, i], rings[j + 1, i2], rings[j, i2], hint);
            }
        // the flat underside (its own vertices), facing down
        int bc = V(Vector3.zero);
        var bot = new int[S];
        for (int i = 0; i < S; i++) bot[i] = V(new Vector3(v[rings[R - 1, i]].x, 0f, v[rings[R - 1, i]].z));
        for (int i = 0; i < S; i++) Tri(bc, bot[i], bot[(i + 1) % S], Vector3.down);
        m.Clear();
        m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(t, 0);
        m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
    }
}
