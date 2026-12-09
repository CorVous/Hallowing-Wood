using System.IO;
using UnityEditor;
using UnityEngine;

// Cor 12-02 (walkthrough 2:12, 8:54): "the trail would do better with a rut ... so that it's a lot easier to see where
// the trail is". A worn, packed-dirt rut down the middle of the loop trail, the camp spur and the walk-in footpath:
//  - Depth(x, z): a shallow dip (~4.5-7.5 cm) that GroundY subtracts. The heightmap has a sample every ~0.59 m, so the
//    dip is a soft ~1.5 m trough; the crisp ~0.6 m band comes from the mask below.
//  - Apply(terrain): bakes the band into a 2048 R8 mask (~0.29 m texels, ~2 MB as BC4) and hands it to the Campsite/
//    Terrain AO shader as _TrailRut, which darkens, smooths and slightly wets the ground there (rain collects in ruts).
// No rut where the trail meets a road, wades the lake, crosses the river (bridges) or opens into the camp clearing.
public static class CampsiteTrailRut
{
    public const float DepthM = 0.06f;      // centre depth (noise +-25%)
    public const float HalfWidth = 0.3f;    // packed band half-width (noise +-0.06): a 0.5-0.7 m wide rut
    const float Size = 600f, Half = 300f;   // the terrain square (CampsiteGround: 600 m centred on the origin)
    const string TexPath = "Assets/Campsite/Generated/trail_rut.png";
    const int Res = 2048;

    // coarse 2 m grid of "within 3.5 m of a trail centre line", so GroundY only pays for the exact distance near trails
    const float Cell = 2f; const int N = (int)(Size / Cell);
    static bool[] near;
    static bool Near(float x, float z)
    {
        if (near == null)
        {
            var nr = new bool[N * N];
            for (int j = 0; j < N; j++) for (int i = 0; i < N; i++)
            {
                float cx = -Half + (i + 0.5f) * Cell, cz = -Half + (j + 0.5f) * Cell;
                nr[j * N + i] = CentreDist(cx, cz) < 3.5f;
            }
            near = nr;
        }
        int gi = (int)((x + Half) / Cell), gj = (int)((z + Half) / Cell);
        if (gi < 0 || gj < 0 || gi >= N || gj >= N) return false;
        return near[gj * N + gi];
    }

    // metres to the nearest trail centre line (loop, spur, footpath); roads are not trails here
    public static float CentreDist(float x, float z) =>
        Mathf.Min(CampsiteLayout.Trail.SegDist(x, z), Mathf.Min(CampsiteLayout.Spur.SegDist(x, z), CampsiteLayout.Footpath.SegDist(x, z)));   // exact: sample distance made a dotted rut

    // 0..1: where a rut may run (fades out at roads, the camp clearing, the lake shallows and the river crossings)
    static float Allowed(float x, float z)
    {
        float k = Mathf.SmoothStep(0, 1, (CampsiteRoads.Edge(x, z) - 0.5f) / 2.5f);
        k *= Mathf.SmoothStep(0, 1, (CampsiteLayout.CampDist(x, z) - 11f) / 4f);
        k *= Mathf.SmoothStep(0, 1, (CampsiteLayout.LakeE(x, z) - 1.15f) / 0.08f);
        k *= Mathf.SmoothStep(0, 1, (CampsiteLayout.River.Dist(x, z) - CampsiteLayout.RiverHalfWidth - 6f) / 4f);
        return k;
    }

    // 0..1 across the rut, with the width breathing slowly along the trail
    static float Profile(float x, float z, float d, float soft)
    {
        float hw = HalfWidth + (Mathf.PerlinNoise(x * 0.11f + 13, z * 0.11f + 41) - 0.5f) * 0.12f;
        return 1 - Mathf.SmoothStep(0, 1, (d - hw + soft * 0.25f) / soft);
    }

    // how far GroundY sinks here (metres, >= 0)
    public static float Depth(float x, float z)
    {
        if (!Near(x, z)) return 0;
        float d = CentreDist(x, z);
        if (d > 1.6f) return 0;
        float a = Allowed(x, z); if (a <= 0) return 0;
        float deep = DepthM * (0.75f + 0.5f * Mathf.PerlinNoise(x * 0.07f + 5, z * 0.07f + 77));
        return deep * a * Profile(x, z, d, 0.9f);   // soft: the heightmap is ~0.59 m a sample
    }

    // bake the band mask and give it to the terrain material (call after CampsiteGround.BuildTerrain; any time after)
    public static Texture2D Apply(Terrain terrain)
    {
        if (terrain == null || terrain.materialTemplate == null) return null;
        var px = new Color32[Res * Res];
        float tx = terrain.transform.position.x, tz = terrain.transform.position.z, ts = terrain.terrainData.size.x;
        int lit = 0;
        for (int j = 0; j < Res; j++) for (int i = 0; i < Res; i++)
        {
            float x = tx + ts * (i + 0.5f) / Res, z = tz + ts * (j + 0.5f) / Res;
            byte v = 0;
            if (Near(x, z))
            {
                float d = CentreDist(x, z);
                if (d < 1.2f)
                {
                    float m = Profile(x, z, d, 0.3f) * Allowed(x, z);
                    m *= 0.8f + 0.2f * Mathf.PerlinNoise(x * 0.9f + 3, z * 0.9f + 8);   // patchy, not painted on
                    v = (byte)Mathf.RoundToInt(Mathf.Clamp01(m) * 255);
                    if (v > 0) lit++;
                }
            }
            px[j * Res + i] = new Color32(v, v, v, 255);
        }
        var tex = new Texture2D(Res, Res, TextureFormat.RGBA32, false, true);
        tex.SetPixels32(px); tex.Apply();
        File.WriteAllBytes(Path.GetFullPath(TexPath), tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(TexPath);
        var imp = (TextureImporter)AssetImporter.GetAtPath(TexPath);
        var st = new TextureImporterSettings(); imp.ReadTextureSettings(st);    // single channel from red: R8 / BC4, read as .r
        st.textureType = TextureImporterType.SingleChannel; st.singleChannelComponent = TextureImporterSingleChannelComponent.Red;
        imp.SetTextureSettings(st);
        imp.textureCompression = TextureImporterCompression.Compressed;
        imp.sRGBTexture = false; imp.mipmapEnabled = true; imp.wrapMode = TextureWrapMode.Clamp; imp.maxTextureSize = Res;
        imp.SaveAndReimport();
        var rut = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath);
        var mat = terrain.materialTemplate;
        mat.SetTexture("_TrailRut", rut);
        EditorUtility.SetDirty(mat);
        Debug.Log($"[Campsite] trail rut: {lit} texels in the band ({lit * (ts / Res) * (ts / Res):F0} m2), depth {DepthM * 100:F0} cm");
        return rut;
    }
}
