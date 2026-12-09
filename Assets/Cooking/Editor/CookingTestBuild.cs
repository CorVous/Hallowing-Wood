using System;
using System.IO;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDK3.Editor.Builder;
using VRC.SDKBase;
using VRC.SDKBase.Editor;
using VRC.Editor;

// Cooking test scene for the campsite world: a campfire, a skillet, two bowls, a knife and one of each picnic-table
// food (CookTableFood: potato, tomato, mushroom, corn, lettuce, chicken, patty, eggs in their carton, bread slices) plus
// the table's plate, cutting board, rice cooker and rice spoon (Cor 12-02 #12-#16) on a picnic table, wired to the Cook* UdonSharp scripts, saved to Assets/Cooking/CookingTest.unity and exported as a
// local .vrcw (no upload). The models are CC0: the camp's own scans (KIRI potatoes, Poly Haven brass pan and
// picnic table, loaded read-only from Assets/Campsite) and the rest from Assets/Cooking/Models (see CREDITS.md there).
// Run: Unity -batchmode -quit -executeMethod CookingTestBuild.BuildAndExport [-cookDemo]
//      result in Campsite/_cook_build.txt
public static class CookingTestBuild
{
    const string Dir = "Assets/Cooking", SceneOut = "Assets/Cooking/CookingTest.unity", Models = "Assets/Cooking/Models/";
    const string Kiri = "Assets/Campsite/Kiri/", Scans = "Assets/Campsite/Scans/", Props = "Assets/Campsite/Props/";
    const string WorldPrefab = "Packages/com.vrchat.worlds/Samples/UdonExampleScene/Prefabs/VRCWorld.prefab";
    static readonly string Result = Path.GetFullPath(Path.Combine(Application.dataPath, "../../_cook_build.txt"));
    static readonly string[] Scripts = { "CookKitchen", "CookFood", "CookVessel", "CookKnife", "CookSpoon" };
    const int PickupLayer = 13;

    public static void ProgramAssets()
    {
        foreach (var s in Scripts)
        {
            string asset = Dir + "/Scripts/" + s + ".asset";
            if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(asset) != null) continue;
            var pa = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
            pa.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(Dir + "/Scripts/" + s + ".cs");
            AssetDatabase.CreateAsset(pa, asset);
        }
        AssetDatabase.SaveAssets();
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync(new UdonSharp.Compiler.UdonSharpCompileOptions { IsEditorBuild = true });
    }

    internal static Material Mat(string name, Color c, Color? emit = null)
    {
        string path = Dir + "/Materials/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            if (!AssetDatabase.IsValidFolder(Dir + "/Materials")) AssetDatabase.CreateFolder(Dir, "Materials");
            m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path);
        }
        m.color = c; m.SetFloat("_Glossiness", 0.25f);
        if (emit.HasValue) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", emit.Value); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; }
        EditorUtility.SetDirty(m);
        return m;
    }

    // a Standard material on a model's textures. Normal maps under Assets/Cooking get their importer set here;
    // the camp's own (Assets/Campsite) are left as they are (the forest build already marks them).
    internal static Material TexMat(string name, string albedo, string normal, float gloss, string occlusion = null, float metal = 0f)
    {
        var m = Mat(name, Color.white);
        m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(albedo));
        if (normal != null)
        {
            var ti = AssetImporter.GetAtPath(normal) as TextureImporter;
            if (ti != null && normal.StartsWith(Models) && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); }
            m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(normal)); m.EnableKeyword("_NORMALMAP");
        }
        if (occlusion != null) m.SetTexture("_OcclusionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(occlusion));
        m.SetFloat("_Glossiness", gloss); m.SetFloat("_Metallic", metal); m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    static GameObject Prim(PrimitiveType t, Transform parent, Vector3 pos, Vector3 scale, Material m, bool keepCollider = false, Vector3? euler = null)
    {
        var g = GameObject.CreatePrimitive(t);
        if (!keepCollider) UnityEngine.Object.DestroyImmediate(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos; g.transform.localScale = scale;
        if (euler.HasValue) g.transform.localEulerAngles = euler.Value;
        g.GetComponent<Renderer>().sharedMaterial = m;
        return g;
    }

    internal static Bounds WorldBounds(GameObject g)
    {
        var rs = g.GetComponentsInChildren<Renderer>();
        var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    // a model under `parent`, materials picked per slot by `pick(slot name)`, scaled so its longest side is `size`
    // metres (scale > 0 instead scales it by that), turned by `euler`, its base centre on `pos` (parent space).
    // Parents are unrotated and unscaled while building, so world bounds stand in for parent-space ones.
    internal static GameObject Model(string fbx, Transform parent, Vector3 pos, float size, Func<string, Material> pick, Vector3? euler = null, Vector3? stretch = null)
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
        if (src == null) throw new Exception("missing model " + fbx);
        var g = (GameObject)UnityEngine.Object.Instantiate(src, parent, false); g.name = Path.GetFileNameWithoutExtension(fbx);
        foreach (var c in g.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(c);
        foreach (var lg in g.GetComponentsInChildren<LODGroup>()) UnityEngine.Object.DestroyImmediate(lg);
        // keep LOD0 only where a model carries LODs
        foreach (var t in g.GetComponentsInChildren<Transform>(true).Where(t => t.name.EndsWith("_LOD1") || t.name.EndsWith("_LOD2")).ToArray()) UnityEngine.Object.DestroyImmediate(t.gameObject);
        foreach (var r in g.GetComponentsInChildren<Renderer>())
        {
            r.sharedMaterials = r.sharedMaterials.Select(m => pick(m != null ? m.name : "")).ToArray();
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        }
        if (euler.HasValue) g.transform.localRotation = Quaternion.Euler(euler.Value) * g.transform.localRotation;
        var b = WorldBounds(g);
        float k = size > 0 ? size / Mathf.Max(b.size.x, b.size.y, b.size.z, 1e-4f) : -size;
        var s = stretch ?? Vector3.one;
        g.transform.localScale = Vector3.Scale(g.transform.localScale * k, s);
        b = WorldBounds(g);
        g.transform.position += parent.TransformPoint(pos) - new Vector3(b.center.x, b.min.y, b.center.z);
        return g;
    }

    internal static GameObject PickupRoot(string name, Vector3 pos, Vector3 boxCenter, Vector3 boxSize, string useText)
    {
        var g = new GameObject(name); g.layer = PickupLayer;
        g.transform.position = pos;
        var bc = g.AddComponent<BoxCollider>(); bc.center = boxCenter; bc.size = boxSize;
        var rb = g.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false;
        var p = g.AddComponent<VRCPickup>(); p.AutoHold = VRC_Pickup.AutoHoldMode.Yes; p.InteractionText = name; p.UseText = useText;
        return g;
    }

    // the pickup box hugs whatever the root now shows
    internal static void FitBox(GameObject root)
    {
        var b = WorldBounds(root);
        var bc = root.GetComponent<BoxCollider>();
        bc.center = b.center - root.transform.position; bc.size = b.size;
    }

    // height of the first surface straight down through the root's origin (the inside floor of a pan or bowl)
    internal static float FloorY(GameObject root, float fallback)
    {
        var cols = root.GetComponentsInChildren<MeshFilter>().Select(f => { var c = f.gameObject.AddComponent<MeshCollider>(); c.sharedMesh = f.sharedMesh; return c; }).ToArray();
        Physics.SyncTransforms();
        float y = fallback;
        var origin = root.transform.position + Vector3.up * 0.5f;
        foreach (var h in Physics.RaycastAll(origin, Vector3.down, 1f).OrderBy(h => h.distance))
            if (cols.Contains(h.collider)) { y = h.point.y - root.transform.position.y; break; }
        foreach (var c in cols) UnityEngine.Object.DestroyImmediate(c);
        return y;
    }

    // the brass pan scan: its round body sits on the root (where food lands), the handle points along +X
    static void PanModel(GameObject root, Material m)
    {
        var g = Model(Scans + "brass_pan_01/brass_pan_01.fbx", root.transform, Vector3.zero, -1f, _ => m);
        // find the body: slice the long axis and keep the slices at least 70% as wide as the widest
        var pts = g.GetComponentsInChildren<MeshFilter>().SelectMany(f => f.sharedMesh.vertices.Select(v => f.transform.TransformPoint(v))).ToArray();
        var b = WorldBounds(g);
        bool alongX = b.size.x >= b.size.z;
        Func<Vector3, float> L = p => alongX ? p.x : p.z, W = p => alongX ? p.z : p.x;
        float lo = L(b.min), hi = L(b.max); const int N = 40;
        var wmin = Enumerable.Repeat(float.MaxValue, N).ToArray(); var wmax = Enumerable.Repeat(float.MinValue, N).ToArray();
        foreach (var p in pts) { int k = Mathf.Clamp((int)((L(p) - lo) / (hi - lo) * N), 0, N - 1); wmin[k] = Mathf.Min(wmin[k], W(p)); wmax[k] = Mathf.Max(wmax[k], W(p)); }
        var width = Enumerable.Range(0, N).Select(k => wmax[k] - wmin[k]).ToArray(); float wTop = width.Max();
        var body = Enumerable.Range(0, N).Where(k => width[k] >= wTop * 0.7f).ToArray();
        float bodyL = lo + (body.Min() + body.Max() + 1) * 0.5f / N * (hi - lo);
        float bodyW = (body.Max() - body.Min() + 1) / (float)N * (hi - lo);
        var centre = alongX ? new Vector3(bodyL, 0, b.center.z) : new Vector3(b.center.x, 0, bodyL);
        var handleDir = new Vector3(b.center.x - centre.x, 0, b.center.z - centre.z);
        // scale so the body is 0.26 m across, turn the handle to +X, then put the body centre on the root
        float k2 = 0.26f / Mathf.Max(bodyW, 1e-4f);
        g.transform.localScale *= k2; centre = root.transform.position + (centre - root.transform.position) * k2; centre.y = 0;
        g.transform.position = root.transform.position + (g.transform.position - root.transform.position) * k2;
        if (handleDir.sqrMagnitude > 1e-8f) g.transform.RotateAround(centre, Vector3.up, Vector3.SignedAngle(handleDir, Vector3.right, Vector3.up));
        b = WorldBounds(g);
        g.transform.position += new Vector3(root.transform.position.x - centre.x, root.transform.position.y - b.min.y, root.transform.position.z - centre.z);
    }

    // a dish at `pos` (world, unrotated; turn the root afterwards): kind 0 skillet, 1 bowl (BowlBlue / BowlRed),
    // 2 plate (Poly Haven Carved Wooden Plate), 3 cutting board (Poly Haven Wooden Cutting Board, 0.36 m long along X)
    internal static CookVessel Vessel(string name, int kind, Vector3 pos)
    {
        GameObject g;
        if (kind == 0)
        {
            g = PickupRoot(name, pos, Vector3.zero, Vector3.one, "");
            PanModel(g, TexMat("BrassPan", Scans + "brass_pan_01/brass_pan_01_diff_2k.jpg", Scans + "brass_pan_01/brass_pan_01_nor_gl_2k.jpg", 0.45f, null, 0.6f));
        }
        else if (kind == 2)
        {
            g = PickupRoot(name, pos, Vector3.zero, Vector3.one, "");
            var m = TexMat("PlateWood", Models + "plate/carved_wooden_plate_diff_1k.jpg", Models + "plate/carved_wooden_plate_nor_gl_1k.jpg", 0.3f);
            Model(Models + "plate/carved_wooden_plate.fbx", g.transform, Vector3.zero, 0.25f, _ => m);
        }
        else if (kind == 3)
        {
            g = PickupRoot(name, pos, Vector3.zero, Vector3.one, "");
            var m = TexMat("CuttingBoard", Models + "board/wooden_cutting_board_diff_1k.jpg", Models + "board/wooden_cutting_board_nor_gl_1k.jpg", 0.2f);
            var bm = Model(Models + "board/wooden_cutting_board.fbx", g.transform, Vector3.zero, 0.36f, _ => m);
            var bb = WorldBounds(bm);
            if (bb.size.z > bb.size.x) { bm.transform.RotateAround(pos, Vector3.up, 90f); bb = WorldBounds(bm); bm.transform.position += new Vector3(pos.x - bb.center.x, 0, pos.z - bb.center.z); }
        }
        else
        {
            // two Poly Haven wooden bowls; the deep one for the first bowl, the wide shallow one for the second
            g = PickupRoot(name, pos, Vector3.zero, Vector3.one, "");
            string n = name == "BowlBlue" ? "wooden_bowl_02" : "wooden_bowl_01", d = Models + (name == "BowlBlue" ? "bowl02/" : "bowl01/");
            var m = TexMat(n == "wooden_bowl_02" ? "BowlWood02" : "BowlWood01", d + n + "_diff_1k.jpg", d + n + "_nor_gl_1k.jpg", 0.3f);
            Model(d + n + ".fbx", g.transform, Vector3.zero, n == "wooden_bowl_02" ? 0.18f : 0.22f, _ => m);
        }
        FitBox(g);
        var b = WorldBounds(g);
        var v = g.AddUdonSharpComponent<CookVessel>();
        float across = kind == 0 ? 0.26f : Mathf.Min(b.size.x, b.size.z);
        v.innerRadius = across * (kind == 0 ? 0.46f : kind == 3 ? 0.45f : 0.36f);
        v.surfaceY = FloorY(g, kind == 0 ? 0.02f : 0.03f) + (kind >= 2 ? 0.002f : 0f);
        v.kind = kind;
        if (kind <= 2) v.riceMound = RiceMound(g.transform);
        Debug.Log("[Cook] vessel " + name + " size " + b.size + " innerRadius " + v.innerRadius + " surfaceY " + v.surfaceY);
        return v;
    }

    // a dish's cooked rice (Cor 12-02 #13): the rice_bits dome (0.05 m radius, 0.025 m high, base centre on the holder's
    // origin) under an inactive "Rice" holder that CookVessel moves and scales per scoop
    internal static Transform RiceMound(Transform dish)
    {
        var holder = new GameObject("Rice").transform; holder.SetParent(dish, false);
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(Models + "food/rice/rice_bits.fbx");
        if (src == null) { Debug.LogWarning("[Cook] no rice_bits.fbx: " + dish.name + " gets no rice"); UnityEngine.Object.DestroyImmediate(holder.gameObject); return null; }
        var inst = (GameObject)UnityEngine.Object.Instantiate(src); inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        var mound = inst.GetComponentsInChildren<MeshRenderer>(true).First(r => r.name.StartsWith("rice_mound"));
        // whatever the import scale: exactly 0.1 m across and 0.025 m high
        var mb = mound.bounds;
        inst.transform.localScale = Vector3.Scale(inst.transform.localScale, new Vector3(0.1f / Mathf.Max(mb.size.x, 1e-5f), 0.025f / Mathf.Max(mb.size.y, 1e-5f), 0.1f / Mathf.Max(mb.size.z, 1e-5f)));
        mb = mound.bounds;
        holder.SetPositionAndRotation(new Vector3(mb.center.x, mb.min.y, mb.center.z), Quaternion.identity);
        mound.transform.SetParent(holder, true);
        UnityEngine.Object.DestroyImmediate(inst);
        holder.SetParent(dish, false);
        holder.localPosition = Vector3.zero; holder.localRotation = Quaternion.identity; holder.localScale = Vector3.one;
        foreach (var c in holder.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(c);
        var r_ = mound.GetComponent<MeshRenderer>();
        r_.sharedMaterial = CookTableFood.Mat("rice"); r_.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r_.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; r_.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        holder.gameObject.SetActive(false);
        return holder;
    }

    // the camp's Poly Haven picnic table (LOD0 only), long side along X, with a box collider on the top for drops;
    // returns the height of the top
    static float Table(Vector3 at, Transform parent)
    {
        var top = TexMat("TableTop", Props + "wooden_picnic_table/wooden_picnic_table_top_diff_2k.jpg", Props + "wooden_picnic_table/wooden_picnic_table_top_nor_gl_2k.jpg", 0.12f);
        var bottom = TexMat("TableBottom", Props + "wooden_picnic_table/wooden_picnic_table_bottom_diff_2k.jpg", Props + "wooden_picnic_table/wooden_picnic_table_bottom_nor_gl_2k.jpg", 0.12f);
        var root = new GameObject("Table"); root.transform.position = at; root.transform.SetParent(parent, true);
        var g = Model(Props + "wooden_picnic_table/wooden_picnic_table.fbx", root.transform, Vector3.zero, -1f, n => n.Contains("table_table") || n.Contains("_top") ? top : bottom);
        var b = WorldBounds(g);
        if (b.size.z > b.size.x) { g.transform.RotateAround(at, Vector3.up, 90f); b = WorldBounds(g); }
        g.transform.position += new Vector3(at.x - b.center.x, 0, at.z - b.center.z); b = WorldBounds(g);
        // the top: the bounds of the table-top submesh(es)
        Bounds tb = default; bool any = false;
        foreach (var f in g.GetComponentsInChildren<MeshFilter>())
        {
            var mats = f.GetComponent<Renderer>().sharedMaterials;
            for (int i = 0; i < f.sharedMesh.subMeshCount && i < mats.Length; i++)
            {
                if (mats[i] != top) continue;
                var sb = f.sharedMesh.GetSubMesh(i).bounds;
                foreach (var corner in new[] { sb.min, sb.max, new Vector3(sb.min.x, sb.min.y, sb.max.z), new Vector3(sb.max.x, sb.max.y, sb.min.z) })
                { var w = f.transform.TransformPoint(corner); if (!any) { tb = new Bounds(w, Vector3.zero); any = true; } else tb.Encapsulate(w); }
            }
        }
        if (!any) tb = new Bounds(new Vector3(b.center.x, b.max.y - 0.02f, b.center.z), new Vector3(b.size.x, 0.04f, 0.8f));
        var bc = root.AddComponent<BoxCollider>();
        bc.center = new Vector3(tb.center.x - at.x, b.max.y - 0.025f - at.y, tb.center.z - at.z); bc.size = new Vector3(tb.size.x, 0.05f, tb.size.z);
        Debug.Log("[Cook] table bounds " + b + " top " + tb);
        return b.max.y;
    }

    // The cooking spot, built in a frame at the world origin under `root` (which must sit at the origin, unrotated,
    // while this runs; move it afterwards): the picnic table centred on (0, 0, -0.1) with its long side along X and
    // the benches on +-Z, two bowls and the knife on the top, and the skillet at `skilletAt` (handle along +X). No food:
    // Cor 12-02 #10, one food system: the food is the picnic table's (CookTableFood.PlaceTable, campsite) or a sample
    // set on this table (CookTableFood.PlaceSample, test scene), added to kitchen.foods afterwards.
    // Used by the test scene and by CookingInstall for the campsite world.
    internal static CookKitchen BuildSpot(Transform root, Transform fire, Vector3 skilletAt, int groundMask, Campfire[] campfires, bool demo)
    {
        float topY = Table(new Vector3(0, 0, -0.1f), root);
        // kitchen and things to cook with
        var kitchenGo = new GameObject("Kitchen"); kitchenGo.transform.SetParent(root, false);
        var kitchen = kitchenGo.AddUdonSharpComponent<CookKitchen>();
        var pan = Vessel("Skillet", 0, skilletAt);
        var bowlA = Vessel("BowlBlue", 1, new Vector3(0.25f, topY, -0.15f));
        var bowlB = Vessel("BowlRed", 1, new Vector3(0.5f, topY, -0.15f));
        var vessels = new[] { pan, bowlA, bowlB };
        var foods = new CookFood[0];
        // knife: The Base Mesh kitchen knife, blade along +X from the root, ambientCG steel and wood
        var knifeGo = PickupRoot("Knife", new Vector3(0.25f, topY + 0.002f, 0.08f), Vector3.zero, Vector3.one, "Cut");
        var bladeM = TexMat("KnifeBlade", Models + "knife/blade_color.jpg", Models + "knife/blade_normal.jpg", 0.7f, null, 0.8f);
        var handleM = TexMat("KnifeHandle", Models + "knife/handle_color.jpg", Models + "knife/handle_normal.jpg", 0.3f);
        var km = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Models + "knife/kitchen_knife.fbx"), knifeGo.transform, false);
        km.name = "kitchen_knife"; km.transform.localScale *= 0.9f;
        foreach (var r in km.GetComponentsInChildren<Renderer>()) r.sharedMaterials = r.sharedMaterials.Select(m => m != null && m.name.StartsWith("Handle") ? handleM : bladeM).ToArray();
        // the FBX axis conversion may mirror X: keep the handle on -X so the blade runs along +X
        foreach (var f in km.GetComponentsInChildren<MeshFilter>())
        {
            var mats = f.GetComponent<Renderer>().sharedMaterials;
            for (int i = 0; i < mats.Length && i < f.sharedMesh.subMeshCount; i++)
                if (mats[i] == handleM && f.transform.TransformPoint(f.sharedMesh.GetSubMesh(i).bounds.center).x > knifeGo.transform.position.x)
                    km.transform.RotateAround(knifeGo.transform.position, Vector3.up, 180f);
        }
        FitBox(knifeGo);
        var kb = WorldBounds(km);
        var tip = new GameObject("BladeTip"); tip.transform.SetParent(knifeGo.transform, false); tip.transform.localPosition = new Vector3((kb.max.x - knifeGo.transform.position.x) * 0.5f, 0, 0);
        var knife = knifeGo.AddUdonSharpComponent<CookKnife>(); knife.kitchen = kitchen; knife.blade = tip.transform;

        foreach (var t in new Component[] { pan, bowlA, bowlB, knife }.Concat(foods)) t.transform.SetParent(root, true);
        kitchen.vessels = vessels; kitchen.foods = foods; kitchen.fire = fire; kitchen.campfires = campfires ?? new Campfire[0]; kitchen.demo = demo; kitchen.groundMask = groundMask;
        foreach (var v in vessels) { v.kitchen = kitchen; UdonSharpEditorUtility.CopyProxyToUdon(v); }
        foreach (var f in foods) { f.kitchen = kitchen; UdonSharpEditorUtility.CopyProxyToUdon(f); }
        UdonSharpEditorUtility.CopyProxyToUdon(knife);
        UdonSharpEditorUtility.CopyProxyToUdon(kitchen);
        return kitchen;
    }

    public static void Build(bool demo)
    {
        if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder("Assets", "Cooking");
        ProgramAssets();
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var mc = GameObject.Find("Main Camera"); if (mc) UnityEngine.Object.DestroyImmediate(mc);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat; RenderSettings.ambientLight = new Color(0.32f, 0.33f, 0.38f);
        var sun = GameObject.Find("Directional Light"); if (sun) { sun.GetComponent<Light>().intensity = 0.6f; sun.transform.eulerAngles = new Vector3(40, 30, 0); }

        var ground = Prim(PrimitiveType.Plane, null, Vector3.zero, new Vector3(3, 1, 3), Mat("Ground", new Color(0.17f, 0.2f, 0.12f)), true); ground.name = "Ground";
        // campfire: stones, coals to stand pots on, crossed logs, glow
        const float FireZ = 1.65f;
        var fire = new GameObject("Campfire"); fire.transform.position = new Vector3(0, 0, FireZ);
        var stone = Mat("Stone", new Color(0.45f, 0.44f, 0.42f));
        for (int i = 0; i < 12; i++) { float a = i / 12f * Mathf.PI * 2; Prim(PrimitiveType.Sphere, fire.transform, new Vector3(Mathf.Cos(a) * 0.42f, 0.04f, Mathf.Sin(a) * 0.42f), new Vector3(0.13f, 0.09f, 0.12f), stone, true); }
        Prim(PrimitiveType.Cylinder, fire.transform, new Vector3(0, 0.01f, 0), new Vector3(0.7f, 0.01f, 0.7f), Mat("Coals", new Color(0.3f, 0.08f, 0.03f), new Color(0.9f, 0.25f, 0.05f)), true);
        var logM = Mat("Log", new Color(0.3f, 0.2f, 0.13f));
        for (int i = 0; i < 3; i++) Prim(PrimitiveType.Cylinder, fire.transform, new Vector3(0, 0.05f, 0), new Vector3(0.06f, 0.22f, 0.06f), logM, true, new Vector3(0, i * 60, 90));
        var flame = Mat("Flame", new Color(1f, 0.55f, 0.1f), new Color(2.5f, 1.0f, 0.2f));
        for (int i = 0; i < 3; i++) Prim(PrimitiveType.Sphere, fire.transform, new Vector3((i - 1) * 0.05f, 0.18f + i * 0.02f, (i % 2) * 0.04f), new Vector3(0.08f, 0.24f, 0.08f), flame);
        var lg = new GameObject("FireLight"); lg.transform.SetParent(fire.transform, false); lg.transform.localPosition = new Vector3(0, 0.45f, 0);
        var lt = lg.AddComponent<Light>(); lt.type = LightType.Point; lt.color = new Color(1f, 0.55f, 0.25f); lt.range = 4f; lt.intensity = 1.6f;

        // picnic table, kitchen and things to cook with; the skillet on the coals; one of each food on the table
        var spot = new GameObject("CookingSpot").transform;
        var kitchen = BuildSpot(spot, fire.transform, new Vector3(0, 0.08f, FireZ), 1, null, demo);
        CookTableFood.PlaceSample(kitchen, spot);

        // world descriptor, spawn behind the near bench facing the table and fire
        var world = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(WorldPrefab));
        world.transform.SetPositionAndRotation(new Vector3(0, 0, -1.7f), Quaternion.identity);
        var rc = new GameObject("ReferenceCamera"); var cam = rc.AddComponent<Camera>(); cam.enabled = false; cam.nearClipPlane = 0.03f;
        var desc = world.GetComponent<VRCSceneDescriptor>(); if (desc) desc.ReferenceCamera = rc;

        EditorSceneManager.SaveScene(scene, SceneOut);
        AssetDatabase.SaveAssets();
    }

    public static void BuildOnly()
    {
        try { Build(Array.IndexOf(Environment.GetCommandLineArgs(), "-cookDemo") >= 0); File.WriteAllText(Result, "BUILT\n"); }
        catch (Exception e) { File.WriteAllText(Result, "FAIL " + e + "\n"); Debug.LogError("[Cook] build failed: " + e); }
    }

    public static void BuildAndExport()
    {
        try
        {
            Build(Array.IndexOf(Environment.GetCommandLineArgs(), "-cookDemo") >= 0);
            EditorSceneManager.OpenScene(SceneOut, OpenSceneMode.Single);
            if (!UpdateLayers.AreLayersSetup()) UpdateLayers.SetupEditorLayers();
            if (!UpdateLayers.IsCollisionLayerMatrixSetup()) UpdateLayers.SetupCollisionLayerMatrix();
            EnvConfig.ConfigurePlayerSettings();
            EditorPrefs.SetBool("VRC.SDKBase_StripAllShaders", false);
            EditorPrefs.DeleteKey("lastVRCPath");
            VRC_SdkBuilder.shouldBuildUnityPackage = false;
            VRC_SdkBuilder.PreBuildBehaviourPackaging();
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            typeof(VRC_SdkBuilder).GetMethod("SetCurrentBuilder", flags).MakeGenericMethod(typeof(ISDKWorldBuilder)).Invoke(null, null);
            typeof(VRC_SdkBuilder).GetMethod("ClearCallbacks", flags)?.Invoke(null, null);
            if (!VRC_SdkBuilder.RunExportSceneResource()) throw new Exception("RunExportSceneResource returned false");
            string path = UnityEngine.Networking.UnityWebRequest.UnEscapeURL(EditorPrefs.GetString("lastVRCPath"));
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) throw new Exception("No .vrcw produced (lastVRCPath='" + path + "')");
            File.WriteAllText(Result, "OK\n" + path + "\n");
            Debug.Log("[Cook] exported " + path);
        }
        catch (Exception e)
        {
            File.WriteAllText(Result, "FAIL " + e + "\n");
            Debug.LogError("[Cook] export failed: " + e);
        }
    }
}
