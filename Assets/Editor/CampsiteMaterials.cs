using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Mirror materials (Cor 12-02: "go through all the objects that don't have proper materials on them yet, like the bus,
// and get materials from our mirror"). One pass over the flat-colour stand-in materials of the upload scene: each one
// listed in Rows gets a CC0 PBR set from cc0.cor.home (ambientCG, maps in Assets/Campsite/MirrorMats/<Set>/, made by
// Campsite/mech/mats/tools/prep_tex.py: 1024 px albedo, GL normal, metallic-smoothness R/A, AO) or a texture the
// project already has. The material keeps its colour: tint = the old colour / the set's mean albedo, so the average
// stays what the kit chose (bus paint, locker brown, sauce red) and the set adds grain, normal and roughness.
//
// Called from CampsiteVRC.ExportLocalTest after every kit is placed. The kits recreate most of these materials in code on
// each build (CampfireSetup.Col, CampsitePlaceholders.Col, CampsiteRoadProps.M, CampBuildings): they reset colour and
// smoothness but leave textures, and Apply sets everything again from this table, so running it any number of times
// gives the same result. Only materials named here are touched; never anything under Packages, RED_SIM or Mochie.
//
// The bus (Road/Models/bus_kurtisc.fbx) has box-projected UVs from road/tools/bus_reduce.py -boxuv (1 UV unit = 1 m), so
// its tiling is repeats per metre; its materials move from Campsite/Vertex AO to Campsite/Vertex AO PBR (same vertex AO,
// plus normal / metallic-smoothness / AO maps). Unity primitives have 0..1 UVs per face, so their tiling is about the
// object's size in metres divided by the size one repeat of the set should cover.
public static class CampsiteMaterials
{
    const string MM = "Assets/Campsite/MirrorMats/";
    const string PbrVertexAO = "Campsite/Vertex AO PBR";

    class Set
    {
        public string albedo, normal, ms, ao;
        public Color mean;      // mean albedo (sRGB 0..1), measured by prep_tex.py
        public float smooth;    // mean smoothness of the ms map's alpha (0 = no ms map)
    }

    static Set Mirror(string name, float r, float g, float b, float smooth, bool ao) => new Set
    {
        albedo = MM + name + "/" + name + "_albedo.jpg", normal = MM + name + "/" + name + "_normal.jpg",
        ms = MM + name + "/" + name + "_ms.png", ao = ao ? MM + name + "/" + name + "_ao.jpg" : null,
        mean = new Color(r, g, b), smooth = smooth
    };

    // ambientCG sets (CC0, credits in MirrorMats/CREDITS.md); "neutral" sets were made grey so the tint carries the colour
    static readonly Dictionary<string, Set> Sets = new Dictionary<string, Set>
    {
        { "Plastic013B",        Mirror("Plastic013B",        0.802f, 0.802f, 0.802f, 0.545f, false) },   // neutral: white plastic, fine scratches
        { "Paint004",           Mirror("Paint004",           0.803f, 0.803f, 0.803f, 0.439f, true) },    // neutral: brushed paint (powder-coat steel)
        { "Metal050B",          Mirror("Metal050B",          0.962f, 0.970f, 0.966f, 0.886f, false) },   // scratched aluminium, metalness map
        { "Rubber004",          Mirror("Rubber004",          0.167f, 0.170f, 0.195f, 0.408f, false) },   // black rubber floor
        { "Fabric027",          Mirror("Fabric027",          0.788f, 0.788f, 0.788f, 0.267f, false) },   // neutral: checked weave (transit moquette)
        { "Fabric038",          Mirror("Fabric038",          0.789f, 0.789f, 0.789f, 0.157f, true) },    // neutral: smooth woven (nylon, canvas)
        { "Fabric010",          Mirror("Fabric010",          0.686f, 0.686f, 0.686f, 0.420f, false) },   // neutral: woven plastic (rice sack)
        { "Wood077",            Mirror("Wood077",            0.264f, 0.187f, 0.135f, 0.353f, true) },    // dark brown wood
        { "CorrugatedSteel003", Mirror("CorrugatedSteel003", 0.802f, 0.802f, 0.802f, 0.553f, true) },    // neutral: corrugated sheet, metalness map
        { "Asphalt033",         Mirror("Asphalt033",         0.338f, 0.322f, 0.280f, 0.255f, true) },    // charcoal granular (briquettes)
        // textures the project already has (no new files)
        { "bark",      new Set { albedo = "Assets/Campsite/Wood/wood_bark.png", normal = "Assets/Campsite/Wood/wood_bark_nor.png", mean = new Color(0.356f, 0.291f, 0.237f) } },
        { "end",       new Set { albedo = "Assets/Campsite/Wood/wood_end.png", normal = "Assets/Campsite/Wood/wood_end_nor.png", mean = new Color(0.541f, 0.426f, 0.305f) } },
        { "mud",       new Set { albedo = "Assets/Campsite/Ground/mud_forest_diff_2k.jpg", normal = "Assets/Campsite/Ground/mud_forest_nor_gl_2k.jpg", mean = new Color(0.209f, 0.143f, 0.073f) } },
        { "mince",     new Set { albedo = "Assets/Cooking/Models/beef/mince_detail.jpg", mean = new Color(0.782f, 0.782f, 0.782f) } },
    };

    class Row
    {
        public string mat, set; public Color? target; public Vector2 tile; public float smooth, bump = 1f;
    }
    static Row R(string mat, string set, Color? target, float tu, float tv, float smooth, float bump = 1f) =>
        new Row { mat = mat, set = set, target = target, tile = new Vector2(tu, tv), smooth = smooth, bump = bump };
    static Color C(float r, float g, float b) => new Color(r, g, b);

    const string Bus = "Assets/Road/Generated/road_bus_", Road = "Assets/Road/Generated/road_", Ph = "Assets/Campsite/Generated/ph_",
                 Cf = "Assets/CampfireTent/Generated/cf_", Bld = "Assets/Buildings/Generated/bld_19_log_cabin_";

    // material asset -> set, colour to keep (null = the set's own colour), tiling, target smoothness, normal strength.
    // Colours are the kits' own values (CampsiteRoadProps.Bus, CampsitePlaceholders, CampfireSetup, ...).
    static readonly Row[] Rows =
    {
        // shuttle bus (box UVs, metres): glass, lights, sign, plate and cabin light stay as they are
        R(Bus + "paint.mat",    "Plastic013B", C(0.9f, 0.9f, 0.9f),     0.5f, 0.5f, 0.8f, 0.5f),   // body panels: glossy white paint
        R(Bus + "seat.mat",     "Fabric027",   C(0.42f, 0.13f, 0.11f),  5f, 5f, 0.2f),            // seat moquette, 20 cm checks
        R(Bus + "seatbase.mat", "Paint004",    C(0.55f, 0.6f, 0.62f),   2f, 2f, 0.4f, 0.6f),       // painted seat frames
        R(Bus + "floor.mat",    "Rubber004",   C(0.28f, 0.28f, 0.29f),  1.5f, 1.5f, 0.3f),         // rubber floor
        R(Bus + "wood.mat",     "Plastic013B", C(0.62f, 0.55f, 0.45f),  1f, 1f, 0.3f, 0.6f),       // wall and roof lining panels
        R(Bus + "pole.mat",     "Plastic013B", C(0.85f, 0.72f, 0.18f),  2f, 2f, 0.7f, 0.5f),       // yellow grab poles (painted)
        R(Bus + "metal.mat",    "Metal050B",   C(0.62f, 0.62f, 0.63f),  2f, 2f, 0.6f),            // rims, rails, hinges, casings
        R(Bus + "rubber.mat",   "Rubber004",   C(0.06f, 0.06f, 0.06f),  3f, 3f, 0.3f),            // tyres, seals
        R(Bus + "trim.mat",     "Plastic013B", C(0.03f, 0.03f, 0.035f), 2f, 2f, 0.6f, 0.6f),       // black frames, bumpers, everything else
        // campground road (Unity cubes and cylinders, 0..1 per face)
        R(Road + "metal.mat",       "Metal050B", C(0.55f, 0.56f, 0.55f), 1f, 2f, 0.45f),           // galvanised posts, fee tube, latches
        R(Road + "locker.mat",      "Paint004",  C(0.4f, 0.31f, 0.2f),   1f, 1f, 0.38f),           // bear-proof lockers and bins
        R(Road + "locker_trim.mat", "Paint004",  C(0.12f, 0.1f, 0.08f),  1f, 1f, 0.3f),            // their skids, slots, lids
        R(Road + "roof.mat",        "CorrugatedSteel003", C(0.2f, 0.26f, 0.2f), 3f, 1.5f, 0.5f),   // kiosk and toilet roofs, ribs down the slope
        R(Road + "door.mat",        "Paint004",  C(0.33f, 0.24f, 0.16f), 1f, 2f, 0.25f),           // vault toilet door
        // log cabin (Buildings, imported boxes with 0..1 per face): the procedural oak and steel had no maps
        R(Bld + "Dark_Stained_Oak_3D_Procedural_Cabana_32.mat", "Wood077", null, 1f, 1f, 0.15f),   // the set's own dark brown; was linear 0.02 read as sRGB (black)
        R(Bld + "Stainless_Steel_Polished_5.mat", "Metal050B", C(0.6f, 0.6f, 0.6f), 1f, 1f, 0.8f),
        R(Bld + "Stainless_Steel_Rough_19.mat",   "Metal050B", C(0.5f, 0.5f, 0.5f), 1f, 1f, 0.5f),
        // campfire kit
        R(Cf + "tarp.mat",      "Fabric038",   C(0.2f, 0.35f, 0.25f),  2f, 2f, 0.3f),
        R(Cf + "dirt.mat",      "mud",         null,                    1f, 1f, 0.05f),
        R(Cf + "tent_grip.mat", "Plastic013B", C(1f, 0.55f, 0.05f),    1f, 1f, 0.3f, 0.5f),
        // forest-camp tent and Points Board / food stand-ins (CampsitePlaceholders)
        R("Assets/Campsite/Generated/tent.mat", "Fabric038", C(0.75f, 0.42f, 0.16f), 2f, 2f, 0.1f),   // mesh gets box UVs below
        R(Ph + "firewood.mat",     "bark",        null,                    2f, 1f, 0.05f),
        R(Ph + "firewood_end.mat", "end",         null,                    1f, 1f, 0.05f),
        R(Ph + "coal.mat",         "Asphalt033",  C(0.12f, 0.12f, 0.12f),  0.25f, 0.25f, 0.1f),
        R(Ph + "black.mat",        "Plastic013B", C(0.06f, 0.06f, 0.06f),  1f, 1f, 0.2f, 0.5f),
        R(Ph + "cap_blue.mat",     "Plastic013B", C(0.15f, 0.3f, 0.75f),   0.5f, 0.5f, 0.4f, 0.3f),
        R(Ph + "cap_green.mat",    "Plastic013B", C(0.1f, 0.55f, 0.2f),    0.5f, 0.5f, 0.4f, 0.3f),
        R(Ph + "bbq_sauce.mat",    "Plastic013B", C(0.28f, 0.08f, 0.04f),  0.5f, 0.5f, 0.6f, 0.3f),
        R(Ph + "sriracha.mat",     "Plastic013B", C(0.85f, 0.12f, 0.05f),  0.5f, 0.5f, 0.6f, 0.3f),
        R(Ph + "mayo.mat",         "Plastic013B", C(0.97f, 0.96f, 0.88f),  0.5f, 0.5f, 0.6f, 0.3f),
        R(Ph + "ramen.mat",        "Plastic013B", C(0.95f, 0.5f, 0.1f),    0.5f, 0.5f, 0.5f, 0.6f),
        R(Ph + "tray.mat",         "Plastic013B", C(0.9f, 0.9f, 0.9f),     0.5f, 0.5f, 0.3f, 0.3f),
        R(Ph + "carton.mat",       "Paint004",    C(0.7f, 0.68f, 0.62f),   0.5f, 0.5f, 0.1f),        // moulded pulp
        R(Ph + "rice_bag.mat",     "Fabric010",   C(0.95f, 0.94f, 0.9f),   1f, 1f, 0.2f),
        R(Ph + "patty.mat",        "mince",       C(0.55f, 0.28f, 0.22f),  1f, 1f, 0.4f),
    };

    static bool Forbidden(string path) =>
        path.StartsWith("Packages/") || path.StartsWith("Assets/RED_SIM/") || path.StartsWith("Assets/Mochie/") || path.Contains("/Mochie/");

    static Texture2D Tex(string path, bool normal, bool linear)
    {
        if (path == null) return null;
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) { AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport); ti = AssetImporter.GetAtPath(path) as TextureImporter; }
        if (ti == null) { Debug.LogWarning("[Materials] missing texture " + path); return null; }
        bool ours = path.StartsWith(MM), dirty = false;
        if (normal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; dirty = true; }
        if (ours)
        {   // only our own files get size and colour-space settings; other kits' textures keep theirs
            if (linear && ti.sRGBTexture) { ti.sRGBTexture = false; dirty = true; }
            if (ti.maxTextureSize != 1024) { ti.maxTextureSize = 1024; dirty = true; }
            if (!ti.mipmapEnabled) { ti.mipmapEnabled = true; dirty = true; }
            if (ti.anisoLevel < 4) { ti.anisoLevel = 4; dirty = true; }
        }
        if (dirty) ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    public static void Apply()
    {
        int done = 0, missing = 0;
        var applied = new HashSet<Material>();
        var pbr = Shader.Find(PbrVertexAO);
        foreach (var row in Rows)
        {
            if (Forbidden(row.mat)) { Debug.LogWarning("[Materials] refusing " + row.mat); continue; }
            var m = AssetDatabase.LoadAssetAtPath<Material>(row.mat);
            if (m == null) { missing++; continue; }   // kit not in this build
            if (!Sets.TryGetValue(row.set, out var s)) { Debug.LogWarning("[Materials] no set " + row.set); continue; }
            var albedo = Tex(s.albedo, false, false);
            var nrm = Tex(s.normal, true, true);
            var ms = Tex(s.ms, false, true);
            var ao = Tex(s.ao, false, true);
            if (albedo == null) continue;

            Color tint = Color.white;
            if (row.target is Color t)
                tint = new Color(Mathf.Clamp(t.r / Mathf.Max(0.02f, s.mean.r), 0, 2), Mathf.Clamp(t.g / Mathf.Max(0.02f, s.mean.g), 0, 2), Mathf.Clamp(t.b / Mathf.Max(0.02f, s.mean.b), 0, 2));
            tint.a = m.color.a;

            bool vertexAO = m.shader != null && m.shader.name.StartsWith("Campsite/Vertex AO");
            if (vertexAO)
            {
                if (pbr == null) { Debug.LogWarning("[Materials] shader " + PbrVertexAO + " missing; " + row.mat + " keeps Vertex AO with albedo only"); }
                else if (m.shader != pbr) m.shader = pbr;
            }
            else if (m.shader == null || (m.shader.name != "Standard" && m.shader.name != "Campsite/Prop Fade")) { Debug.LogWarning("[Materials] " + row.mat + " is on " + (m.shader ? m.shader.name : "no shader") + ", skipped"); continue; }

            m.color = tint;
            m.SetTexture("_MainTex", albedo);
            m.SetTextureScale("_MainTex", row.tile); m.SetTextureOffset("_MainTex", Vector2.zero);
            if (nrm != null) { m.SetTexture("_BumpMap", nrm); m.SetFloat("_BumpScale", row.bump); m.EnableKeyword("_NORMALMAP"); }
            else { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
            bool pbrShader = vertexAO && pbr != null;
            if (ms != null)
            {
                m.SetTexture("_MetallicGlossMap", ms);
                float scale = row.smooth / Mathf.Max(0.05f, s.smooth);
                if (pbrShader) { m.SetFloat("_Metallic", 1f); m.SetFloat("_Glossiness", Mathf.Clamp(scale, 0, 2)); }
                else
                {
                    m.EnableKeyword("_METALLICGLOSSMAP"); m.SetFloat("_SmoothnessTextureChannel", 0);
                    m.SetFloat("_GlossMapScale", Mathf.Clamp01(scale));   // Standard: smoothness = map A * scale, metallic = map R
                }
            }
            else
            {
                m.SetTexture("_MetallicGlossMap", null); m.DisableKeyword("_METALLICGLOSSMAP");
                m.SetFloat("_Glossiness", row.smooth); m.SetFloat("_Metallic", 0f);
            }
            m.SetTexture("_OcclusionMap", ao); m.SetFloat("_OcclusionStrength", ao != null ? 1f : 0f);
            EditorUtility.SetDirty(m);
            applied.Add(m); done++;
        }
        int uvs = BoxUVsWhereMissing(applied);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Materials] mirror materials on {done} of {Rows.Length} stand-ins ({missing} not in this build), box UVs on {uvs} generated meshes");
    }

    // a texture needs UVs: generated meshes without any (the old forest tent) get box-projected ones, 1 UV unit = 1 m
    static int BoxUVsWhereMissing(HashSet<Material> mats)
    {
        int n = 0; var seen = new HashSet<Mesh>();
        foreach (var r in Object.FindObjectsOfType<MeshRenderer>(true))
        {
            if (!r.sharedMaterials.Any(mats.Contains)) continue;
            var mf = r.GetComponent<MeshFilter>(); var mesh = mf ? mf.sharedMesh : null;
            if (mesh == null || !seen.Add(mesh) || mesh.uv.Length == mesh.vertexCount) continue;
            string p = AssetDatabase.GetAssetPath(mesh);
            if (string.IsNullOrEmpty(p) || !p.Contains("/Generated/") || !p.EndsWith(".asset") || Forbidden(p)) continue;
            var v = mesh.vertices; var nr = mesh.normals; var uv = new Vector2[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                var a = nr.Length == v.Length ? nr[i] : Vector3.up; float ax = Mathf.Abs(a.x), ay = Mathf.Abs(a.y), az = Mathf.Abs(a.z);
                uv[i] = ax >= ay && ax >= az ? new Vector2(v[i].z, v[i].y) : ay >= az ? new Vector2(v[i].x, v[i].z) : new Vector2(v[i].x, v[i].y);
            }
            mesh.uv = uv; mesh.RecalculateTangents(); EditorUtility.SetDirty(mesh); n++;
        }
        return n;
    }

    [MenuItem("Campsite/Apply mirror materials")]
    static void Menu() => Apply();
}
