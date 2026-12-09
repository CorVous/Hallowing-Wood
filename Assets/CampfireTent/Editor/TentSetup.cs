using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Components;

// Tent for the VRChat test scene, called from CampfireSetup.Place() once the fire kit is in. Lays out the tent's
// stuff sack, two folded poles, four stakes, a mallet and a lantern next to the fire kit, and the tent itself as one
// TentManager: floor, roll, the dome body (outer and inner skin, lift loops) with its door panel and the two pole arcs
// as blend-shape meshes (standing / half raised / lying), corner webbing with grommets, the rolled-up door, the lantern
// hook, an empty floor for players' own sleeping bags.
// Round 6 (Cor's 12-02 notes, applied in place by Assets/Editor/Patches/R6Tent.cs; this generator is reference only
// now): no rain fly, fly tabs or fly roof (#11), no pole-end handles (#9: once up it stays up), and the standing tent is
// solid (#10): Tent/solid holds mesh colliders of the standing dome from SolidMeshes() (walls, door, roof cap).
// Round 9 (Cor's 12-02 VR notes): the roll and the unrolling sheet are the body's own white fabric (the sheet is 26
// strips of the lying body's layout, Generated/tent_sheet.asset); the grab points are made-here fabric straps (pull tab,
// door tab, corner handle, Generated/tent_strap_*.asset) with a glow shell that lights when a hand is near
// (Shaders/TentGhost.shader); ghost stakes show the free loops while a stake is held near the tent;
// the door panel rolls open about its straight edge (door_pivot); no lift tabs (the poles raise it).
// Round 13 (Cor's 12-03 notes, applied in place by Assets/Editor/Patches/R9Tent.cs): the models are re-exported the
// right way round (they arrived turned 180 degrees), the D door is cut exactly (#12), each corner is one webbing tab
// with a big bright pole grommet and a stake hole just past it (#9, #10; GrommetMat, DressCorner), stakes stand with
// the hook away from the tent and go all the way in, the walls carry a steep player fence and the roof is solid to a
// player outside a shut tent (#13, SolidMeshes + TentManager.RoofForMe).
// Models: Models/tent_pitch.fbx and tent_parts.fbx, textures: Textures/tent_*; all procedural, made by
// Tools~/make_tent.py and make_tent_tex.py (see MADE_ASSETS.md). The mallet and lantern are CC0 models (CREDITS.md).
// Also picks the -tentDemo spots: a flat clear one near camp and a steep one that must roll back. -tentSolo starts
// with the phantom pusher on (one person can lift the tent alone).
public static class TentSetup
{
    const int BedCount = 0;
    const string Dir = "Assets/CampfireTent/", Gen = Dir + "Generated/", ModelDir = Dir + "Models/", TexDir = Dir + "Textures/";
    static int PickupLayer => CampfireSetup.PickupLayer;

    // ---- numbers from the model (Tools~/make_tent.py writes them to tent_report.json; tent-local, Unity axes) --------
    static readonly Vector3[] LiftPath =
    {   // lift tab 0 (+X wall) at raise 1, 0.5, 0, then tab 1 (-X wall)
        new Vector3(1.1125f, 0.8455f, 0f), new Vector3(1.1095f, 0.4122f, -0.0025f), new Vector3(1.099f, 0.1226f, -0.0044f),
        new Vector3(-1.1125f, 0.8455f, 0f), new Vector3(-1.1081f, 0.415f, 0.0006f), new Vector3(-1.0967f, 0.1283f, 0.0004f),
    };
    static readonly Vector3[] ZipPath =
    {   // the zip pull along the D door's curved zipper, shut to open
        new Vector3(-0.1426f, 0.17f, 1.3041f), new Vector3(0.102f, 0.2534f, 1.2942f), new Vector3(0.2836f, 0.3834f, 1.2709f), new Vector3(0.3431f, 0.55f, 1.2238f),
        new Vector3(0.3036f, 0.7143f, 1.1548f), new Vector3(0.1628f, 0.8591f, 1.0675f), new Vector3(-0.0608f, 0.958f, 0.9839f), new Vector3(-0.3434f, 1.0091f, 0.9345f),
    };
    const float FlyCornerXZ = 1.3582f, FlyCornerY = 0.2632f, FlyApex = 1.37f;

    static GameObject Part(Transform parent, PrimitiveType t, Vector3 pos, Vector3 scale, Material m, Vector3 euler = default)
        => CampfireSetup.Part(parent, t, pos, scale, m, euler);

    // a grab point the tent draws itself: kinematic pickup, no ObjectSync; the look is a mesh or a small cube
    static GameObject LocalGrab(string name, Transform parent, Vector3 size, Material m, string label, string file = null, string model = null)
    {
        var g = new GameObject(name); g.transform.SetParent(parent, false); g.layer = PickupLayer;
        var bc = g.AddComponent<BoxCollider>(); bc.size = size * 1.6f;
        var rb = g.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false;
        var pk = g.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.No; pk.InteractionText = label;
        if (model != null) { Multi("look", g.transform, file, model, PickupLayer); bc.center = Bounds(file, model).center; }
        else Part(g.transform, PrimitiveType.Cube, Vector3.zero, size, m).layer = PickupLayer;
        return g;
    }

    // a grab point drawn by the tent with a made-here look (a strap or a sleeve) and a glow shell for TentPart.glow
    static GameObject StrapGrab(string name, Transform parent, Vector3 colSize, Vector3 colCentre, Mesh look, Material m, Vector3 lookEuler, string label,
        Mesh glowMesh, Vector3 glowScale, Vector3 glowPos, out GameObject glow)
    {
        var g = new GameObject(name); g.transform.SetParent(parent, false); g.layer = PickupLayer;
        var bc = g.AddComponent<BoxCollider>(); bc.size = colSize; bc.center = colCentre;
        var rb = g.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false;
        var pk = g.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.No; pk.InteractionText = label;
        var l = new GameObject("look"); l.transform.SetParent(g.transform, false); l.layer = PickupLayer; l.transform.localEulerAngles = lookEuler;
        l.AddComponent<MeshFilter>().sharedMesh = look;
        var r = l.AddComponent<MeshRenderer>(); r.sharedMaterial = m; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        glow = GlowShell(g.transform, glowMesh, glowScale, glowPos);
        return g;
    }

    static Material GlowM, GhostFaint, GhostBright;
    static GameObject GlowShell(Transform parent, Mesh mesh, Vector3 scale, Vector3 pos, Vector3 euler = default)
    {
        var g = new GameObject("glow"); g.transform.SetParent(parent, false); g.layer = PickupLayer;
        g.transform.localPosition = pos; g.transform.localScale = scale; g.transform.localEulerAngles = euler;
        g.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = g.AddComponent<MeshRenderer>(); r.sharedMaterial = GlowM;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        g.SetActive(false);
        return g;
    }

    // unlit see-through colour (Shaders/TentGhost.shader): ghost stakes and the handles' glow
    static Material GhostMat(string name, Color c, float rim)
    {
        string path = Gen + "cf_" + name + ".mat";
        var sh = Shader.Find("Unlit/Tent Ghost");
        if (sh == null) { Debug.LogError("[Campsite] tent: shader Unlit/Tent Ghost missing (Assets/CampfireTent/Shaders/TentGhost.shader)"); sh = Shader.Find("Sprites/Default"); }
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh; m.color = c; if (m.HasProperty("_Rim")) m.SetFloat("_Rim", rim);
        m.renderQueue = 3000; m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    // a generated mesh saved under Generated/ (an existing asset is overwritten in place, so references keep working)
    static Mesh SaveMesh(Mesh m, string name)
    {
        string path = Gen + name + ".asset";
        var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (old == null) { AssetDatabase.CreateAsset(m, path); return m; }
        old.Clear(); EditorUtility.CopySerialized(m, old); old.name = name; EditorUtility.SetDirty(old);
        return old;
    }

    // a webbing strap with a pull loop: a band of width w and thickness t running len along +Z from the pivot, then a
    // round loop of radius r standing up in the YZ plane (made here, Cor 12-02 #11: "a tag to grab and pull")
    static Mesh StrapMesh(string name, float w, float t, float len, float r)
    {
        var path = new List<Vector3>(); var tan = new List<Vector3>();
        const int straight = 3, loop = 20;
        for (int i = 0; i <= straight; i++) { path.Add(new Vector3(0, 0, len * i / straight)); tan.Add(Vector3.forward); }
        for (int i = 1; i <= loop; i++)
        {
            float th = -Mathf.PI * 0.5f + 2f * Mathf.PI * i / loop;
            path.Add(new Vector3(0, r + r * Mathf.Sin(th), len + r * Mathf.Cos(th)));
            tan.Add(new Vector3(0, Mathf.Cos(th), -Mathf.Sin(th)));
        }
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
        var X = Vector3.right * (w * 0.5f);
        float along = 0f;
        // four sides, each its own vertex strip (hard edges): top, bottom, left, right
        for (int side = 0; side < 4; side++)
        {
            int start = v.Count; along = 0f;
            for (int i = 0; i < path.Count; i++)
            {
                if (i > 0) along += Vector3.Distance(path[i], path[i - 1]);
                Vector3 n = Vector3.Cross(tan[i], Vector3.right).normalized * (t * 0.5f);   // the band's face normal (up on the straight part)
                Vector3 a, b;
                if (side == 0) { a = path[i] + n - X; b = path[i] + n + X; }
                else if (side == 1) { a = path[i] - n + X; b = path[i] - n - X; }
                else if (side == 2) { a = path[i] - n - X; b = path[i] + n - X; }
                else { a = path[i] + n + X; b = path[i] - n + X; }
                v.Add(a); v.Add(b);
                uv.Add(new Vector2(0, along / w)); uv.Add(new Vector2(1, along / w));
            }
            for (int i = 0; i < path.Count - 1; i++)
            {
                int k = start + i * 2;
                tri.Add(k); tri.Add(k + 2); tri.Add(k + 1);
                tri.Add(k + 1); tri.Add(k + 2); tri.Add(k + 3);
            }
        }
        // end cap at the pivot
        int c0 = v.Count; Vector3 n0 = Vector3.up * (t * 0.5f);
        v.Add(-X + n0); v.Add(X + n0); v.Add(X - n0); v.Add(-X - n0);
        for (int i = 0; i < 4; i++) uv.Add(Vector2.zero);
        tri.Add(c0); tri.Add(c0 + 1); tri.Add(c0 + 2); tri.Add(c0); tri.Add(c0 + 2); tri.Add(c0 + 3);
        var m = new Mesh { name = name };
        m.SetVertices(v); m.SetUVs(0, uv); m.SetUVs(1, uv); m.SetTriangles(tri, 0);
        m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
        return SaveMesh(m, name);
    }

    // the unrolling fabric (Cor 12-02 #5): n strips across the footprint, each running 0..len along +Z from its pivot,
    // with the lying body's own layout UVs (tent_geo.py: x = H sin(pi a / 2), z = H sin(pi b / 2), UV0 = ((a+1)/2, (b+1)/2))
    // and the ripstop detail on UV1 (5 cm tiles), so the sheet that comes off the roll is the white body fabric and
    // matches the lying body that replaces it
    static Mesh[] SheetMeshes(float H, int n)
    {
        var res = new Mesh[n]; float len = 2f * H / n;
        const int nx = 24, nz = 2;
        for (int k = 0; k < n; k++)
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var uv1 = new List<Vector2>(); var tri = new List<int>();
            for (int j = 0; j <= nz; j++)
                for (int i = 0; i <= nx; i++)
                {
                    float a = -1f + 2f * i / nx;
                    float x = H * Mathf.Sin(Mathf.PI * 0.5f * a);
                    float zl = len * j / nz, z = -H + k * len + zl;
                    float b = 2f / Mathf.PI * Mathf.Asin(Mathf.Clamp(z / H, -1f, 1f));
                    v.Add(new Vector3(x, 0, zl));
                    uv.Add(new Vector2((a + 1f) * 0.5f, (b + 1f) * 0.5f));
                    uv1.Add(new Vector2(x / 0.05f, z / 0.05f));
                }
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    int q = j * (nx + 1) + i;
                    tri.Add(q); tri.Add(q + nx + 1); tri.Add(q + 1);
                    tri.Add(q + 1); tri.Add(q + nx + 1); tri.Add(q + nx + 2);
                }
            var m = new Mesh { name = "tent_sheet_" + k };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetUVs(1, uv1); m.SetTriangles(tri, 0);
            m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
            res[k] = SaveMesh(m, "tent_sheet_" + k);
        }
        return res;
    }

    static TentPart Wire(GameObject g, TentManager tm, int kind, int index, GameObject[] looks = null, Transform head = null)
    {
        var p = g.AddUdonSharpComponent<TentPart>();
        p.tent = tm; p.kind = kind; p.index = index; p.looks = looks ?? new GameObject[0]; p.head = head;
        UdonSharpEditorUtility.CopyProxyToUdon(p);
        return p;
    }

    static float GY(float x, float z) => CampsiteBuild.GroundY(x, z);

    // anything but terrain and triggers inside the box?
    static bool Blocked(Vector3 centre, Vector3 halfExt)
    {
        foreach (var c in Physics.OverlapBox(centre, halfExt, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
            if (!(c is TerrainCollider)) return true;
        return false;
    }

    static void Flatness(float x, float z, float h, out float slope, out float diff)
    {
        var y = new[] { GY(x - h, z + h), GY(x + h, z + h), GY(x + h, z - h), GY(x - h, z - h), GY(x, z) };
        diff = y.Max() - y.Min();
        slope = 0;
        for (int c = 0; c < 4; c++) slope = Mathf.Max(slope, Mathf.Atan2(Mathf.Abs(y[c] - y[(c + 1) % 4]), 2 * h) * Mathf.Rad2Deg);
    }

    // ---- assets ------------------------------------------------------------------------------------------------
    // TentLift is new: make its program asset (and compile) if the kit's list does not have it yet
    static void LiftProgram()
    {
        string asset = Dir + "Scripts/TentLift.asset";
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(asset) != null) return;
        var pa = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
        pa.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(Dir + "Scripts/TentLift.cs");
        AssetDatabase.CreateAsset(pa, asset);
        AssetDatabase.SaveAssets();
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync(new UdonSharp.Compiler.UdonSharpCompileOptions { IsEditorBuild = true });
    }

    // blend shapes with recalculated normals; normal maps marked as such (CampfireImport does it too)
    static void Importers()
    {
        foreach (var f in new[] { "tent_pitch", "tent_parts" })
        {
            if (!(AssetImporter.GetAtPath(ModelDir + f + ".fbx") is ModelImporter mi)) { Debug.LogError("[Campsite] tent: missing " + ModelDir + f + ".fbx"); continue; }
            if (mi.importBlendShapes && mi.importBlendShapeNormals == ModelImporterNormals.Calculate && mi.bakeAxisConversion) continue;
            mi.importBlendShapes = true; mi.importBlendShapeNormals = ModelImporterNormals.Calculate; mi.bakeAxisConversion = true;
            mi.SaveAndReimport();
        }
        foreach (var n in new[] { "tent_body_normal", "tent_fly_normal", "tent_ripstop_normal", "tent_fabric_normal" })
        {
            if (!(AssetImporter.GetAtPath(TexDir + n + ".png") is TextureImporter ti)) { Debug.LogError("[Campsite] tent: missing " + TexDir + n + ".png"); continue; }
            if (ti.textureType == TextureImporterType.NormalMap && ti.maxTextureSize <= 1024) continue;
            ti.textureType = TextureImporterType.NormalMap; ti.sRGBTexture = false; ti.maxTextureSize = 1024;
            ti.SaveAndReimport();
        }
    }

    // the models come as one single-material mesh per material, named <model>__<material> (make_tent.py, split)
    static Dictionary<string, Material> Mats;
    static Mesh[] Pieces(string file, string model)
    {
        var ms = AssetDatabase.LoadAllAssetsAtPath(ModelDir + file + ".fbx").OfType<Mesh>().Where(x => x.name.StartsWith(model + "__")).OrderBy(x => x.name).ToArray();
        if (ms.Length == 0) Debug.LogError("[Campsite] tent: model " + model + " not found in " + file + ".fbx");
        return ms;
    }

    static Material MatOf(Mesh m)
    {
        string k = m.name.Substring(m.name.IndexOf("__") + 2);
        if (Mats.TryGetValue(k, out var mat)) return mat;
        Debug.LogWarning("[Campsite] tent: no material for " + m.name); return Mats["body"];
    }

    static Bounds Bounds(string file, string model)
    {
        var ps = Pieces(file, model); var b = ps[0].bounds;
        foreach (var x in ps) b.Encapsulate(x.bounds);
        return b;
    }

    // a static model: a GameObject with one MeshRenderer child per material
    static GameObject Multi(string name, Transform parent, string file, string model, int layer = 0)
    {
        var g = new GameObject(name); g.transform.SetParent(parent, false); g.layer = layer;
        foreach (var m in Pieces(file, model))
        {
            var c = new GameObject(m.name); c.transform.SetParent(g.transform, false); c.layer = layer;
            c.AddComponent<MeshFilter>().sharedMesh = m;
            c.AddComponent<MeshRenderer>().sharedMaterial = MatOf(m);
        }
        return g;
    }

    // a model that follows the raise: one SkinnedMeshRenderer (no bones) per material, blend shapes 0 "mid", 1 "down"
    static Transform MultiShaped(string name, Transform parent, string model, List<SkinnedMeshRenderer> all)
    {
        var g = new GameObject(name); g.transform.SetParent(parent, false);
        foreach (var m in Pieces("tent_pitch", model))
        {
            var c = new GameObject(m.name); c.transform.SetParent(g.transform, false);
            var r = c.AddComponent<SkinnedMeshRenderer>();
            r.sharedMesh = m; r.sharedMaterial = MatOf(m);
            r.updateWhenOffscreen = false; r.localBounds = m.bounds; r.skinnedMotionVectors = false;
            if (m.blendShapeCount < 2) Debug.LogWarning("[Campsite] tent: " + m.name + " has " + m.blendShapeCount + " blend shapes, expected 2 (mid, down)");
            all.Add(r);
        }
        return g.transform;
    }

    static Texture2D T(string n) => AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + n + (n.EndsWith("albedo") ? ".jpg" : ".png"));

    // fabric with the tent's own layout maps plus the tiling ripstop as a detail normal on UV1 (5 cm tiles)
    static Material Fabric(string name, string key)
    {
        var m = CampfireSetup.Pbr(name, key, Color.white, 0f, 1f);
        m.SetTexture("_DetailNormalMap", T("tent_ripstop_normal")); m.SetFloat("_DetailNormalMapScale", 0.6f);
        m.SetTexture("_DetailAlbedoMap", null); m.SetFloat("_UVSec", 1f);
        m.EnableKeyword("_DETAIL_MULX2");
        EditorUtility.SetDirty(m);
        return m;
    }

    // a plain colour with the tiling fabric normal and smoothness (sack, folded fly, floor)
    static Material Tiled(string name, Color c, float tile)
    {
        var m = CampfireSetup.Col(name, c, 1f);
        m.mainTexture = null; m.mainTextureScale = Vector2.one * tile;
        m.SetTexture("_BumpMap", T("tent_fabric_normal")); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP");
        m.SetTexture("_MetallicGlossMap", T("tent_fabric_ms")); m.EnableKeyword("_METALLICGLOSSMAP"); m.SetFloat("_GlossMapScale", 1f);
        m.SetTexture("_OcclusionMap", T("tent_fabric_ms")); m.SetFloat("_OcclusionStrength", 1f);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material Metal(string name, Color c, float smooth)
    {
        var m = CampfireSetup.Col(name, c, smooth); m.SetFloat("_Metallic", 1f); EditorUtility.SetDirty(m); return m;
    }

    // ---- the standing tent's colliders (Cor 12-02 round 6 #10) -------------------------------------------------
    // The standing body surface (tent_geo.py body() at raise 1, no lying noise) cut in three: the walls up to
    // SolidWallTop (Default layer: players and things stop), the doorway column of the front wall below that (Default,
    // TentManager turns it on only while the door is shut) and the roof cap above (Walkthrough: things and rain stop,
    // players' heads pass; FireManager.Covered sees it). A 0.4 m skirt runs under the walls into the ground for uneven
    // pitches. Every face is there twice (the second turned inward and pulled in 4 mm) so rays from inside hit it too.
    public const float SolidWallTop = 1.0f;
    public const float FenceFrom = 0.45f, FenceTop = 1.25f;   // round 13 #13: the player fence, straight up from the dome's 0.45 m contour
    const float DoorX0 = -0.44f, DoorX1 = 0.32f;   // the doorway column (the D door: straight edge x -0.40, out to 0.35)

    static float Prof(float s) { float s2 = Mathf.Clamp01(s * s); return (1f - s2) * (1f + 0.6f * s2); }
    static float Hh(float t) => Mathf.Sqrt(Mathf.Max(Prof(t), 0f));

    public static Vector3 StandingBody(float a, float b)
    {
        const float H = 1.3f, Apex = 1.3f;
        float u = Mathf.Sin(Mathf.PI * 0.5f * a), v = Mathf.Sin(Mathf.PI * 0.5f * b);
        float dn = Mathf.Min(Mathf.Abs(u - v), Mathf.Abs(u + v));
        float y = Apex * Hh(u) * Hh(v) * (1f - 0.07f * Mathf.Pow(dn, 1.3f));
        return new Vector3(H * u, Mathf.Max(y, 0.004f), H * v);
    }

    // the standing body as a height field (x = H sin(pi a / 2), z = H sin(pi b / 2)): its height over (x, z)
    static float StandingHeight(float x, float z)
    {
        const float H = 1.3f;
        float a = 2f / Mathf.PI * Mathf.Asin(Mathf.Clamp(x / H, -1f, 1f)), b = 2f / Mathf.PI * Mathf.Asin(Mathf.Clamp(z / H, -1f, 1f));
        return StandingBody(a, b).y;
    }

    // where the dome is h high, in direction th from the middle
    static Vector3 Contour(float th, float h)
    {
        const float H = 1.3f;
        float cx = Mathf.Cos(th), cz = Mathf.Sin(th);
        float lo = 0f, hi = H / Mathf.Max(Mathf.Abs(cx), Mathf.Abs(cz));
        for (int k = 0; k < 40; k++) { float m = (lo + hi) * 0.5f; if (StandingHeight(cx * m, cz * m) > h) lo = m; else hi = m; }
        float r = (lo + hi) * 0.5f;
        return new Vector3(cx * r, h, cz * r);
    }

    static int SolidZone(Vector3 c)
    {
        if (c.y >= SolidWallTop) return 2;
        if (c.z > 0.3f && c.x > DoorX0 && c.x < DoorX1) return 1;
        return 0;
    }

    // walls, door, roof (saved as Generated/tent_solid_*.asset, overwritten in place)
    public static Mesh[] SolidMeshes()
    {
        const int N = 40; const float skirt = 0.4f, inset = 0.996f;
        var vs = new List<Vector3>[3]; var ts = new List<int>[3];
        for (int z = 0; z < 3; z++) { vs[z] = new List<Vector3>(); ts[z] = new List<int>(); }
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int zone = -1)
        {
            int z = zone >= 0 ? zone : SolidZone((a + b + c + d) * 0.25f);
            var v = vs[z]; var t = ts[z]; int k = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            t.Add(k); t.Add(k + 1); t.Add(k + 3); t.Add(k + 3); t.Add(k + 1); t.Add(k + 2);
            k = v.Count;   // the inward copy
            v.Add(a * inset); v.Add(b * inset); v.Add(c * inset); v.Add(d * inset);
            t.Add(k); t.Add(k + 3); t.Add(k + 1); t.Add(k + 3); t.Add(k + 2); t.Add(k + 1);
        }
        Vector3 P(int i, int j) => StandingBody(-1f + 2f * i / N, -1f + 2f * j / N);
        for (int i = 0; i < N; i++)
            for (int j = 0; j < N; j++)
                Quad(P(i, j), P(i, j + 1), P(i + 1, j + 1), P(i + 1, j));
        var down = Vector3.down * skirt;
        for (int k = 0; k < N; k++)
        {
            foreach (var (e0, e1) in new[] { (P(k, 0), P(k + 1, 0)), (P(k, N), P(k + 1, N)), (P(0, k), P(0, k + 1)), (P(N, k), P(N, k + 1)) })
                Quad(e0, e1, e1 + down, e0 + down);
        }
        // the player fence (round 13 #13): the dome's walls get gentle near 1 m (36 degrees along the pole lines), so
        // players walked up them onto the roof; from the 0.45 m contour (54-74 degrees) the fence goes straight up to
        // FenceTop, outside the dome (inside the tent it is never reached). In the doorway it belongs to the door.
        const int F = 96;
        for (int k = 0; k < F; k++)
        {
            float t0 = 2f * Mathf.PI * k / F, t1 = 2f * Mathf.PI * (k + 1) / F;
            Vector3 p0 = Contour(t0, FenceFrom), p1 = Contour(t1, FenceFrom);
            Vector3 up = Vector3.up * (FenceTop - FenceFrom);
            Vector3 mid = (p0 + p1) * 0.5f;
            int zone = (mid.z > 0.3f && mid.x > DoorX0 && mid.x < DoorX1) ? 1 : 0;
            Quad(p1, p0, p0 + up, p1 + up, zone);
        }
        var names = new[] { "tent_solid_walls", "tent_solid_door", "tent_solid_roof" };
        var res = new Mesh[3];
        for (int z = 0; z < 3; z++)
        {
            var m = new Mesh { name = names[z] };
            m.SetVertices(vs[z]); m.SetTriangles(ts[z], 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            res[z] = SaveMesh(m, names[z]);
        }
        return res;
    }

    // Tent/solid with its three collider children, inactive (TentManager.DrawSolid places and shows it); idempotent
    public static Transform SolidColliders(Transform tent, out GameObject walls, out GameObject door, out GameObject roof)
    {
        var ms = SolidMeshes();
        var solid = tent.Find("solid");
        if (solid == null) { solid = new GameObject("solid").transform; solid.SetParent(tent, false); }
        GameObject Child(string name, int layer, Mesh mesh)
        {
            var t = solid.Find(name);
            var g = t != null ? t.gameObject : new GameObject(name);
            g.transform.SetParent(solid, false);
            g.transform.localPosition = Vector3.zero; g.transform.localRotation = Quaternion.identity; g.transform.localScale = Vector3.one;
            g.layer = layer;
            var mc = g.GetComponent<MeshCollider>(); if (mc == null) mc = g.AddComponent<MeshCollider>();
            mc.convex = false; mc.isTrigger = false; mc.sharedMesh = null; mc.sharedMesh = mesh;
            g.SetActive(true);
            return g;
        }
        walls = Child("walls", 0, ms[0]);
        door = Child("door", 0, ms[1]);
        roof = Child("roof", 17, ms[2]);   // 17 Walkthrough
        solid.gameObject.SetActive(false);
        return solid;
    }

    // the corner grommets (round 13 #9): bright polished metal with a slight glow so they read against the black
    // webbing (Campsite/Prop Fade, a copy of the alu's settings); Generated/cf_tent2_grommet.mat, made once
    public static Material GrommetMat()
    {
        string path = Gen + "cf_tent2_grommet.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            var alu = AssetDatabase.LoadAssetAtPath<Material>(Gen + "cf_tent2_alu.mat");
            var sh = Shader.Find("Campsite/Prop Fade");
            m = alu != null ? new Material(alu) : new Material(sh);
            if (sh != null) m.shader = sh;
            AssetDatabase.CreateAsset(m, path);
        }
        m.SetColor("_Color", new Color(0.95f, 0.9f, 0.76f));
        m.SetFloat("_Metallic", 1f); m.SetFloat("_Glossiness", 0.82f);
        m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", new Color(0.16f, 0.14f, 0.1f));
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    // a corner's metal rings get the grommet material; returns how many renderers changed
    public static int DressCorner(Transform corner)
    {
        var gm = GrommetMat(); int n = 0;
        foreach (var r in corner.GetComponentsInChildren<MeshRenderer>(true))
            if (r.name.EndsWith("__alu") && r.sharedMaterial != gm) { r.sharedMaterial = gm; n++; }
        return n;
    }

    public static void Place(FireManager fire)
    {
        LiftProgram();
        Importers();
        Physics.SyncTransforms();
        var c = CampsiteLayout.Camp;
        Vector3 G(float dx, float dz, float lift = 0) => new Vector3(c.x + dx, GY(c.x + dx, c.y + dz) + lift, c.y + dz);
        var root = new GameObject("TentKit").transform;
        int terrainLayer = Terrain.activeTerrain != null ? Terrain.activeTerrain.gameObject.layer : 0;

        // ---- materials --------------------------------------------------------------------------------------------
        var bodyM = Fabric("tent2_body", "tent_body");
        var flyM = Fabric("tent2_fly", "tent_fly");
        var floorM = Tiled("tent2_floor", new Color(0.13f, 0.135f, 0.145f), 1f);
        var sackM = Tiled("tent2_fly_tile", new Color(0.31f, 0.2f, 0.14f), 1f);
        var webbing = CampfireSetup.Col("tent2_webbing", new Color(0.045f, 0.045f, 0.05f), 0.35f);
        var poleM = Metal("tent2_pole", new Color(0.62f, 0.58f, 0.5f), 0.65f);
        var alu = Metal("tent2_alu", new Color(0.82f, 0.82f, 0.84f), 0.7f);
        var plastic = CampfireSetup.Col("tent2_plastic", new Color(0.07f, 0.07f, 0.075f), 0.55f);
        var cord = CampfireSetup.Col("tent2_cord", new Color(0.72f, 0.64f, 0.32f), 0.35f);
        var rollM = Tiled("tent2_roll", new Color(0.6f, 0.59f, 0.53f), 1f);   // the body fabric's white (tent_body_albedo), for the roll, tabs and sleeves
        GlowM = GhostMat("tent_glow", new Color(1f, 0.93f, 0.72f, 0.22f), 2.2f);
        GhostFaint = GhostMat("tent_ghost_faint", new Color(0.72f, 0.93f, 1f, 0.16f), 1.6f);
        GhostBright = GhostMat("tent_ghost_bright", new Color(0.72f, 0.93f, 1f, 0.5f), 1.6f);
        Mesh cylM = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx"), sphM = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
        var pullTab = StrapMesh("tent_strap_pull", 0.035f, 0.004f, 0.07f, 0.028f);
        var smallTab = StrapMesh("tent_strap_small", 0.022f, 0.003f, 0.035f, 0.016f);
        var sleeveMesh = cylM;
        var bedM = CampfireSetup.Col("tent_bag", new Color(0.12f, 0.17f, 0.32f), 0.25f);
        var malletM = CampfireSetup.Col("tent_mallet", new Color(0.08f, 0.08f, 0.08f), 0.2f);
        var wood = CampfireSetup.Col("handle", new Color(0.5f, 0.36f, 0.22f), 0.1f);   // shared with the fire kit
        var lampM = CampfireSetup.Col("tent_lantern", new Color(0.15f, 0.3f, 0.18f), 0.4f);
        var glass = CampfireSetup.Col("tent_lantern_glow", new Color(1f, 0.78f, 0.45f), 0.6f, true);
        var mWood = CampfireSetup.Pbr("k_wood", "fine_grained_wood", Color.white, 0f, 0.35f);
        var mLantern = CampfireSetup.Pbr("k_lantern", "wooden_lantern_01", Color.white, 0f, 0.35f);
        var mGlass = CampfireSetup.Glass("k_lantern_glass", new Color(1f, 0.85f, 0.6f, 0.35f), new Color(1f, 0.62f, 0.3f) * 1.6f);
        Mesh malletMesh = CampfireSetup.KitMesh("kit_mallet", "kit_mallet"), lampMesh = CampfireSetup.KitMesh("kit_lantern", "kit_lantern");

        // ---- models -------------------------------------------------------------------------------------------
        const string P = "tent_pitch", Q = "tent_parts";
        Mats = new Dictionary<string, Material> {
            { "body", bodyM }, { "fly", flyM }, { "floor", floorM }, { "fly_tile", sackM }, { "webbing", webbing }, { "pole", poleM },
            { "alu", alu }, { "plastic", plastic }, { "cord", cord }, { "grip", rollM } };   // "grip": the old orange lift tabs' material (not built any more)
        if (Pieces(P, "tent_body").Length == 0 || Pieces(Q, "tent_stake").Length == 0) { Debug.LogError("[Campsite] tent: models missing, tent not placed"); return; }

        // ---- where the parts start: under the tarp with the fire kit if there is room, else right beside it --------
        var spots = new[] { (-5.6f, -6.6f), (-5.6f, -4.6f), (-2.2f, -4.5f), (-6.9f, -5.6f), (-6.9f, -4.2f), (-6.9f, -7.2f), (-3.9f, -8.0f), (-1.0f, -7.8f), (-0.9f, -4.0f) };
        Vector3 parts = G(-6.9f, -5.6f); bool found = false;
        foreach (var (dx, dz) in spots)
        {
            var p = G(dx, dz);
            if (Blocked(p + Vector3.up * 0.35f, new Vector3(0.85f, 0.3f, 0.55f))) continue;
            parts = p; found = true; break;
        }
        Debug.Log($"[Campsite] tent parts at {parts - G(0, 0)} from the fire pit (free spot found: {found})");

        // ---- the tent ------------------------------------------------------------------------------------------
        var tentGo = new GameObject("Tent"); tentGo.transform.SetParent(root, false); tentGo.transform.position = parts;
        var tm = tentGo.AddUdonSharpComponent<TentManager>();
        const float half = 1.3f, apex = 1.3f;
        var vis = new GameObject("vis").transform; vis.SetParent(tentGo.transform, false);
        var footprint = Multi("footprint", vis, P, "tent_floor").transform;
        var rollMesh = Part(vis, PrimitiveType.Cylinder, Vector3.zero, Vector3.one, rollM, new Vector3(0, 0, 90)).transform; rollMesh.name = "roll";
        // the sheet that comes off the roll: strips of the body's own fabric (TentManager.DrawSheet shows them up to the roll)
        var sheet = new GameObject("sheet").transform; sheet.SetParent(vis, false);
        {
            const int strips = 26;
            var sm = SheetMeshes(half, strips);
            for (int k = 0; k < strips; k++)
            {
                var st = new GameObject("strip_" + k); st.transform.SetParent(sheet, false);
                st.transform.localPosition = new Vector3(0, 0.016f, -half + k * 2f * half / strips);
                st.AddComponent<MeshFilter>().sharedMesh = sm[k];
                var sr = st.AddComponent<MeshRenderer>(); sr.sharedMaterial = bodyM; sr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            sheet.gameObject.SetActive(false);
        }
        var bagStub = Multi("bag_stub", vis, Q, "tent_sack").transform; bagStub.localPosition = new Vector3(0, 0.1f, -half - 0.12f);

        // body: blend-shape meshes (outer + inner skin, lift loops); the door panel and the pole arcs are its children
        var shaped = new List<SkinnedMeshRenderer>();
        var bodyT = MultiShaped("body", vis, "tent_body", shaped);
        // the door panel hangs from a pivot at the D door's straight edge (tent_geo.py DX0 - 0.03): TentManager scales the
        // pivot's X to roll the door open toward that edge, where the rolled door (door_roll) then shows
        var doorPivot = new GameObject("door_pivot").transform; doorPivot.SetParent(bodyT, false); doorPivot.localPosition = new Vector3(-0.43f, 0, 0);
        var doorPanels = MultiShaped("door_panel", doorPivot, "tent_door", shaped).gameObject;
        doorPanels.transform.localPosition = new Vector3(0.43f, 0, 0);
        var arches = new Transform[2];
        for (int d = 0; d < 2; d++) arches[d] = MultiShaped("pole_arch_" + d, bodyT, "tent_pole_" + d, shaped);
        var doorRoll = Multi("door_roll", vis, P, "tent_door_roll").transform;

        Vector3 Corner(int k) => new Vector3((k == 1 || k == 2) ? half : -half, 0, (k == 0 || k == 1) ? half : -half);
        var sleeves = new Transform[4]; var loops = new Transform[4];
        for (int k = 0; k < 4; k++)
        {
            // corner webbing tab: pole grommet at the corner, stake hole 0.075 m out (TentManager.StakeAt, stakeOut)
            sleeves[k] = Multi("corner_" + k, vis, P, "tent_corner").transform;
            sleeves[k].localPosition = Corner(k); sleeves[k].localRotation = Quaternion.LookRotation(Corner(k).normalized);
            loops[k] = new GameObject("stake_loop_" + k).transform; loops[k].SetParent(sleeves[k], false); loops[k].localPosition = new Vector3(0, 0.007f, 0.075f);   // the stake hole (round 13)
            DressCorner(sleeves[k]);
        }
        // no rain fly (Cor 12-02 round 6 #11); the standing tent's colliders instead (#10)
        var solid = SolidColliders(tentGo.transform, out var wallsGo, out var doorGo, out var roofGo);
        var hook = Multi("hook", vis, Q, "tent_hook").transform; hook.localPosition = new Vector3(0, apex - 0.13f, 0);

        var beds = new GameObject("beds"); beds.transform.SetParent(tentGo.transform, false);   // stays active: stations misbehave when toggled
        var stations = new List<VRCStation>();
        // no built-in sleeping places: players bring their own sleeping bags in (Cor 12-02: "so it can fit our sleeping
        // bags"); set BedCount back to 4 for the old stations
        for (int b = 0; b < BedCount; b++)
        {
            var bg = new GameObject("bed_" + b); bg.transform.SetParent(beds.transform, false);
            bg.transform.localPosition = new Vector3(b % 2 == 0 ? -0.5f : 0.5f, 0.05f, b < 2 ? 0.45f : -0.55f);
            var bc = bg.AddComponent<BoxCollider>(); bc.isTrigger = true; bc.size = new Vector3(0.6f, 0.3f, 0.9f); bc.center = new Vector3(0, 0.15f, 0);
            Part(bg.transform, PrimitiveType.Cube, new Vector3(0, 0.03f, 0), new Vector3(0.55f, 0.05f, 0.85f), bedM);
            var seat = new GameObject("seat").transform; seat.SetParent(bg.transform, false);
            var st = bg.AddComponent<VRCStation>();
            st.PlayerMobility = VRCStation.Mobility.Immobilize; st.seated = true; st.disableStationExit = false;
            var getUp = new GameObject("get_up").transform; getUp.SetParent(bg.transform, false); getUp.localPosition = new Vector3(b % 2 == 0 ? 0.4f : -0.4f, 0, 0);
            st.stationEnterPlayerLocation = seat; st.stationExitPlayerLocation = getUp;
            var bed = bg.AddUdonSharpComponent<TentBed>(); bed.station = st; bed.index = b;
            UdonSharpEditorUtility.CopyProxyToUdon(bed);
            stations.Add(st);
        }

        // ---- grab points the tent draws itself ------------------------------------------------------------
        // no orange squares (Cor 12-02 #11): fabric straps and sleeves, each with a glow shell lit while a hand is near
        GameObject gl;
        var rollGo = StrapGrab("roll_pull_tab", root, new Vector3(0.09f, 0.08f, 0.16f), new Vector3(0, 0.02f, 0.06f), pullTab, rollM, Vector3.zero, "Pull to unroll",
            sphM, new Vector3(0.08f, 0.07f, 0.15f), new Vector3(0, 0.025f, 0.065f), out gl);
        var roll = Wire(rollGo, tm, 1, 0); roll.glow = gl;
        var cornerGo = StrapGrab("corner_handle", root, new Vector3(0.12f, 0.08f, 0.12f), new Vector3(0, 0.02f, 0), pullTab, webbing, new Vector3(0, 45, 0), "Drag or turn",
            sphM, new Vector3(0.12f, 0.07f, 0.12f), new Vector3(0, 0.025f, 0), out gl);
        var corner = Wire(cornerGo, tm, 2, 0); corner.glow = gl;
        // door tab: the zip pull with a webbing tab hanging from it; one grab opens or closes the door
        var zipGo = StrapGrab("door_tab", root, new Vector3(0.1f, 0.16f, 0.08f), new Vector3(0, -0.05f, 0.02f), smallTab, webbing, new Vector3(90, 0, 0), "Open / close the door",
            sphM, new Vector3(0.08f, 0.13f, 0.06f), new Vector3(0, -0.04f, 0.015f), out gl);
        Multi("zip", zipGo.transform, Q, "tent_zip", PickupLayer);
        var zip = Wire(zipGo, tm, 8, 0); zip.glow = gl;
        // no pole end handles (Cor 12-02 round 6 #9: once up it stays up)
        var lifts = new TentLift[0];   // Cor 12-03: no lift tabs, the poles raise it

        // ghost stakes (Cor 12-02 #10): where a held stake goes, per corner a faint and a bright one (TentManager.StakeGhosts)
        var ghosts = new GameObject[8];
        for (int k = 0; k < 8; k++)
        {
            var g = new GameObject("stake_ghost_" + (k % 4) + (k < 4 ? "_faint" : "_bright")); g.transform.SetParent(root, false);
            foreach (var m in Pieces(Q, "tent_stake"))
            {
                var c2 = new GameObject(m.name); c2.transform.SetParent(g.transform, false);
                c2.AddComponent<MeshFilter>().sharedMesh = m;
                var r = c2.AddComponent<MeshRenderer>(); r.sharedMaterial = k < 4 ? GhostFaint : GhostBright;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
                r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            }
            g.SetActive(false);
            ghosts[k] = g;
        }

        // ---- synced pickups laid out at the parts spot -------------------------------------------------------
        Vector3 Pp(float dx, float dz, float lift) => new Vector3(parts.x + dx, GY(parts.x + dx, parts.z + dz) + lift, parts.z + dz);
        var kit = new GameObject("TentParts").transform; kit.SetParent(root, false);
        var bagGo = CampfireSetup.Pickup("tent_bag", kit, Pp(-0.5f, 0.1f, 0.13f), 0, new Vector3(0.55f, 0.22f, 0.22f), Vector3.zero, 3f, "Tent bag");
        var bagLook = Multi("sack", bagGo.transform, Q, "tent_sack", PickupLayer);
        var bag = Wire(bagGo, tm, 0, 0, new[] { bagLook });

        var poles = new TentPart[2]; var grips = new Transform[2]; var bends = new Transform[2];
        for (int p = 0; p < 2; p++)
        {
            var g = CampfireSetup.Pickup("tent_pole_" + p, kit, Pp(0f, -0.3f + 0.15f * p, 0.05f), 0, new Vector3(0.08f, 0.5f, 0.08f), Vector3.zero, 0.6f, "Tent pole (shake straight, tip into a corner)");
            g.transform.rotation = Quaternion.Euler(0, 0, 90);
            var folded = Multi("folded", g.transform, Q, "tent_pole_folded", PickupLayer);
            var straight = Multi("straight", g.transform, Q, "tent_pole_straight", PickupLayer);
            poles[p] = Wire(g, tm, 3, p, new[] { folded, straight });
            // held by a grip point: the pole's middle while folded, moved by TentManager to 0.1 m in from the base (-Y)
            // end once it is straight; the pole points along the hand's forward (grip +Z = pole +Y, toward the tip)
            var gripT = new GameObject("grip").transform; gripT.SetParent(g.transform, false);
            gripT.localRotation = Quaternion.LookRotation(Vector3.up, Vector3.back);
            var pk = g.GetComponent<VRCPickup>();
            pk.orientation = VRC.SDKBase.VRC_Pickup.PickupOrientation.Grip; pk.ExactGrip = gripT; pk.DisallowTheft = true;
            grips[p] = gripT;
            // the pole drawn bent while its tip is latched and it is held: nine 0.41 m sections (+ ferrule) placed along
            // the arc each frame by TentManager.DrawBend
            var bend = new GameObject("tent_pole_bend_" + p).transform; bend.SetParent(root, false);
            const float sec = 3.7f / 9f;
            for (int k = 0; k < 9; k++)
            {
                var sg = new GameObject("section_" + k).transform; sg.SetParent(bend, false);
                Part(sg, PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.011f, sec * 0.5f, 0.011f), poleM).name = "tube";
                if (k < 8) Part(sg, PrimitiveType.Cylinder, new Vector3(0, sec * 0.5f, 0), new Vector3(0.0133f, 0.02f, 0.0133f), alu).name = "ferrule";
            }
            bend.gameObject.SetActive(false);
            bends[p] = bend;
        }
        var stakes = new TentPart[4];
        for (int s = 0; s < 4; s++)
        {
            var g = CampfireSetup.Pickup("tent_stake_" + s, kit, Pp(0.3f + 0.12f * s, 0.3f, 0.16f), 0, new Vector3(0.04f, 0.3f, 0.04f), Vector3.zero, 0.1f, "Tent stake");
            Multi("stake", g.transform, Q, "tent_stake", PickupLayer);
            stakes[s] = Wire(g, tm, 4, s);
        }
        var malletGo = CampfireSetup.Pickup("tent_mallet", kit, Pp(0.45f, -0.25f, 0.05f), 90, new Vector3(0.1f, 0.35f, 0.1f), new Vector3(0, 0.05f, 0), 0.7f, "Mallet");
        malletGo.transform.rotation = Quaternion.Euler(90, 90, 0);
        Transform headT;
        if (malletMesh != null)
        {
            CampfireSetup.Model(malletGo.transform, malletMesh, Vector3.zero, mWood);
            headT = new GameObject("mallet_head").transform; headT.SetParent(malletGo.transform, false); headT.localPosition = new Vector3(0, 0.17f, 0);
        }
        else
        {
            Part(malletGo.transform, PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.03f, 0.15f, 0.03f), wood);
            headT = Part(malletGo.transform, PrimitiveType.Cylinder, new Vector3(0, 0.17f, 0), new Vector3(0.07f, 0.06f, 0.07f), malletM, new Vector3(0, 0, 90)).transform;
        }
        headT.name = "mallet_head";
        var mallet = Wire(malletGo, tm, 5, 0, null, headT);

        var lampGo = CampfireSetup.Pickup("tent_lantern", kit, Pp(0.7f, -0.2f, 0.27f), 0, new Vector3(0.12f, 0.24f, 0.12f), new Vector3(0, -0.13f, 0), 0.6f, "Lantern");
        float lampLight = -0.13f;
        if (lampMesh != null)
        {
            CampfireSetup.Model(lampGo.transform, lampMesh, Vector3.zero, mLantern, mGlass);
            CampfireSetup.FitBox(lampGo, lampMesh, Vector3.zero, 0.06f);
            lampLight = -0.167f;
        }
        else
        {
            Part(lampGo.transform, PrimitiveType.Cylinder, new Vector3(0, -0.03f, 0), new Vector3(0.05f, 0.02f, 0.05f), lampM);
            Part(lampGo.transform, PrimitiveType.Cylinder, new Vector3(0, -0.13f, 0), new Vector3(0.08f, 0.07f, 0.08f), glass);
            Part(lampGo.transform, PrimitiveType.Cylinder, new Vector3(0, -0.24f, 0), new Vector3(0.11f, 0.02f, 0.11f), lampM);
        }
        var lg = new GameObject("light"); lg.transform.SetParent(lampGo.transform, false); lg.transform.localPosition = new Vector3(0, lampLight, 0);
        var li = lg.AddComponent<Light>(); li.type = LightType.Point; li.color = new Color(1f, 0.75f, 0.45f); li.range = 4f; li.intensity = 1.4f; li.shadows = LightShadows.None;
        var lantern = Wire(lampGo, tm, 9, 0);

        // ---- things that can drive a stake: the mallet, the camp axe, the kit's loose rocks -----------------------
        var heads = new List<Transform> { headT }; var hp = new List<VRCPickup> { malletGo.GetComponent<VRCPickup>() };
        var axe = GameObject.Find("Axe");
        var axeC = axe != null ? axe.GetComponent<Axe>() : null;
        if (axeC != null && axeC.blade != null) { heads.Add(axeC.blade); hp.Add(axe.GetComponent<VRCPickup>()); }
        foreach (var r in fire.rocks) { heads.Add(r); hp.Add(r.GetComponent<VRCPickup>()); }

        // ---- demo spots: flat and clear within 12 m of the fire pit, and a steep one ------------------------------
        Vector3 pit = G(0, 0), flat = Vector3.zero, steep = Vector3.zero; bool haveFlat = false, haveSteep = false;
        for (float r = 5f; r <= 12f && !haveFlat; r += 1f)
            for (int a = 0; a < 24 && !haveFlat; a++)
            {
                float x = pit.x + r * Mathf.Cos(a * 15 * Mathf.Deg2Rad), z = pit.z + r * Mathf.Sin(a * 15 * Mathf.Deg2Rad);
                Flatness(x, z, half + 0.2f, out float sl, out float df);
                if (sl > 6f || df > 0.15f) continue;
                var ctr = new Vector3(x, GY(x, z), z);
                if (Blocked(ctr + Vector3.up * 1.2f, new Vector3(half + 0.4f, 1.0f, half + 0.9f))) continue;
                flat = ctr; haveFlat = true;
            }
        // the steepest clear spot within 90 m (must be well past the 0.35 m / 12 degree limits)
        float bestDf = 0f;
        for (float r = 8f; r <= 90f; r += 2f)
            for (int a = 0; a < 36; a++)
            {
                float x = pit.x + r * Mathf.Cos(a * 10 * Mathf.Deg2Rad), z = pit.z + r * Mathf.Sin(a * 10 * Mathf.Deg2Rad);
                Flatness(x, z, half, out float sl, out float df);
                if (df <= bestDf || df < 0.45f) continue;
                var ctr = new Vector3(x, GY(x, z), z);
                if (Blocked(ctr + Vector3.up * 1.4f, new Vector3(half, 0.5f, half + 0.6f))) continue;
                steep = ctr; haveSteep = true; bestDf = df;
                if (df > 0.8f) { r = 999f; break; }
            }
        Debug.Log($"[Campsite] tent demo spots: flat {haveFlat} {flat - pit}, steep {haveSteep} {steep - pit} (height difference {bestDf:F2} m)");

        // ---- hand everything to the manager ------------------------------------------------------------------
        var args = System.Environment.GetCommandLineArgs();
        tm.bag = bag; tm.roll = roll; tm.corner = corner; tm.mallet = mallet; tm.zip = zip; tm.lantern = lantern;
        tm.poles = poles; tm.stakes = stakes; tm.lifts = lifts;
        tm.hammerHeads = heads.ToArray(); tm.hammerPickups = hp.ToArray(); tm.sfx = fire;
        tm.vis = vis; tm.footprint = footprint; tm.rollMesh = rollMesh; tm.bagStub = bagStub; tm.body = bodyT;
        tm.doorRoll = doorRoll; tm.hook = hook;
        var partsMark = new GameObject("parts_spot").transform; partsMark.SetParent(root, false); partsMark.position = parts;
        tm.partsSpot = partsMark;
        tm.poleArch = arches; tm.shaped = shaped.ToArray();
        tm.poleBend = bends; tm.poleGrips = grips;
        tm.sleeves = sleeves; tm.stakeLoops = loops;
        tm.doorPanels = doorPanels; tm.doorPivot = doorPivot; tm.sheet = sheet; tm.stakeGhosts = ghosts;
        tm.solid = solid; tm.wallCollider = wallsGo; tm.doorCollider = doorGo; tm.roofCollider = roofGo; tm.beds = beds; tm.bedStations = stations.ToArray();
        tm.groundMask = 1 << terrainLayer;
        tm.liftPath = LiftPath; tm.zipPath = ZipPath;
        tm.phantom = args.Contains("-tentSolo");
        tm.demo = args.Contains("-tentDemo");
        tm.demoFlat = flat; tm.demoSteep = steep - Vector3.forward * half; tm.demoFlatYaw = 0f;
        UdonSharpEditorUtility.CopyProxyToUdon(tm);
        vis.gameObject.SetActive(false);
        Debug.Log($"[Campsite] tent kit: {heads.Count} hammers, terrain layer {terrainLayer}, demo {tm.demo}, phantom pusher {tm.phantom}, {shaped.Count} blend-shape renderers");
    }
}
