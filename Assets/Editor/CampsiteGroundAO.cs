using System.IO;
using UnityEditor;
using UnityEngine;

// Baked ground ambient occlusion: one greyscale texture over the whole terrain (0.3 m per pixel). Every tree darkens
// the ground under its crown a little and around its trunk a lot; logs, rocks, stumps, ferns and camp props darken a
// soft rim around their footprint, so nothing floats. The Campsite/Terrain shader multiplies it into occlusion
// (ambient light) and a little into albedo. Costs one texture sample per terrain pixel.
public static class CampsiteGroundAO
{
    const string TexPath = "Assets/Campsite/Generated/ground_ao.png";
    const int Res = 2048;

    static float[,] ao;
    static float size, x0, z0;

    static void Mul(int i, int j, float f) { if (i >= 0 && j >= 0 && i < Res && j < Res) ao[j, i] *= f; }

    static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t); }

    static void Disc(Vector3 c, float r, float strength, float power)
    {
        float px = size / Res;
        int ci = (int)((c.x - x0) / px), cj = (int)((c.z - z0) / px), rr = Mathf.CeilToInt(r / px);
        for (int j = cj - rr; j <= cj + rr; j++)
            for (int i = ci - rr; i <= ci + rr; i++)
            {
                float x = x0 + (i + 0.5f) * px - c.x, z = z0 + (j + 0.5f) * px - c.z;
                float d = Mathf.Sqrt(x * x + z * z) / r;
                if (d < 1) Mul(i, j, 1 - strength * Mathf.Pow(1 - d, power));
            }
    }

    // soft oval of shade around a footprint (axis-aligned bounds), darkest under the middle, fading out `m` past the edge
    static void Footprint(Bounds b, float m, float strength)
    {
        float px = size / Res;
        float hx = b.extents.x + m, hz = b.extents.z + m;
        int i0 = (int)((b.center.x - hx - x0) / px), i1 = (int)((b.center.x + hx - x0) / px);
        int j0 = (int)((b.center.z - hz - z0) / px), j1 = (int)((b.center.z + hz - z0) / px);
        float inner = Mathf.Clamp(Mathf.Min(b.extents.x / hx, b.extents.z / hz), 0.2f, 0.8f);
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                float x = (x0 + (i + 0.5f) * px - b.center.x) / hx, z = (z0 + (j + 0.5f) * px - b.center.z) / hz;
                float d = Mathf.Sqrt(x * x + z * z);
                if (d < 1) Mul(i, j, 1 - strength * (1 - Smooth(inner * 0.6f, 1, d)));
            }
    }

    public static Texture2D Bake(Terrain terrain, Transform[] roots, System.Func<float, float, float> groundY)
    {
        var td = terrain.terrainData;
        size = td.size.x; x0 = terrain.transform.position.x; z0 = terrain.transform.position.z;
        ao = new float[Res, Res];
        for (int j = 0; j < Res; j++) for (int i = 0; i < Res; i++) ao[j, i] = 1;
        int trees = 0, props = 0;
        foreach (var root in roots)
        {
            if (root == null) continue;
            foreach (var lg in root.GetComponentsInChildren<LODGroup>())
            {
                var t = lg.transform;
                bool tree = t.name.StartsWith("fir_") || t.name.StartsWith("Foreground") || t.name == "BigTree";
                if (tree)
                {
                    float s = t.lossyScale.x, big = t.name == "BigTree" ? 2.6f : 1f;   // lossyScale already holds the big tree's x2
                    bool edge = t.name.Contains("fir_v1") || t.name.Contains("fir_v2") || t.name.Contains("fir_v3") || t.name.StartsWith("Foreground");
                    Disc(t.position, (edge ? 7.5f : 6.5f) * s * big, 0.42f, 1.2f);   // under the crown
                    Disc(t.position, 2.6f * s * big, 0.55f, 1.6f);                     // trunk base and roots
                    trees++;
                    continue;
                }
                var lods = lg.GetLODs();
                if (lods.Length == 0) continue;
                AddProp(lods[0].renderers, groundY, t.name.ToLower().Contains("fern") ? 0.5f : 1f); props++;
            }
            // plain meshes without LODs (camp props, placeholders, fire pit)
            foreach (var mr in root.GetComponentsInChildren<MeshRenderer>())
            {
                if (mr.GetComponentInParent<LODGroup>() != null) continue;
                AddProp(new Renderer[] { mr }, groundY); props++;
            }
        }
        var tex = new Texture2D(Res, Res, TextureFormat.R8, false, true);
        var px = new Color[Res * Res];
        for (int j = 0; j < Res; j++) for (int i = 0; i < Res; i++) { float v = Mathf.Max(0.22f, ao[j, i]); px[j * Res + i] = new Color(v, v, v, 1); }
        tex.SetPixels(px); tex.Apply();
        File.WriteAllBytes(Path.GetFullPath(TexPath), tex.EncodeToPNG());
        AssetDatabase.ImportAsset(TexPath);
        var imp = (TextureImporter)AssetImporter.GetAtPath(TexPath);
        imp.sRGBTexture = false; imp.mipmapEnabled = true; imp.wrapMode = TextureWrapMode.Clamp;
        imp.textureCompression = TextureImporterCompression.CompressedHQ; imp.maxTextureSize = Res;
        imp.SaveAndReimport();
        Debug.Log($"[Campsite] ground AO: {trees} trees, {props} props");
        return AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath);
    }

    static void AddProp(Renderer[] rs, System.Func<float, float, float> groundY, float k = 1f)
    {
        Bounds b = default; bool any = false;
        foreach (var r in rs) { if (r == null) continue; if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
        if (!any) return;
        float h = b.size.y, foot = Mathf.Max(b.size.x, b.size.z);
        if (foot > 25 || foot < 0.08f) return;                                  // water, bridges, crumbs
        if (b.min.y > groundY(b.center.x, b.center.z) + 0.4f) return;           // not touching the ground (food on the table)
        float m = Mathf.Clamp(0.3f + 0.5f * h, 0.25f, 1.5f);
        float s = Mathf.Clamp(0.15f + 0.3f * h, 0.15f, 0.5f) * k;
        Footprint(b, m, s);
    }
}
