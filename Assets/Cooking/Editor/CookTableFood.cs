using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Components;

// The picnic-table food as real cooking food (Cor 12-02 #9/#10: "the table with all the things I actually designated for
// food are not interacting with the cooking system"; "a bunch more of these things need to be sliceable and diceable").
// One CookFood per potato, tomato, mushroom, ear of corn, lettuce head, chicken breast, patty, egg and loaf: the knife
// cuts them, the skillet over a lit campfire cooks them, they sit in pans and bowls, synced like any CookFood.
// Packaged things (sauces, mayo, broth, ramen, the buns) stay plain pickups (CampsitePlaceholders +
// CampsiteInteract.FoodPickups).
//
// Cor's 12-02 VR notes #12-#16 (r9): the egg carton and the chicken tray are dishes now (CookVessel holders): the eggs sit
// in the carton's cups and ride with it, an egg let go over the carton drops into a free cup (#12); the rice sack is a
// rice cooker with a rice spoon (CookSpoon): scoop in the pot, tip over a bowl or plate and it gets a scoop of rice (#13);
// a plate and a cutting board (Poly Haven scans) are dishes on the table (#14); the sauce bottles are The Base Mesh
// bottles with the pantry labels (#15, CampsitePlaceholders); the loaf is a stack of separate bread slices that toast
// in the skillet and halve with the knife (#16).
//
// Models: Assets/Cooking/Models/food/<food>/<food>.fbx, one FBX per food holding empties Form0..FormN with each form's
// pieces as separate meshes (made in Blender by Models/_src~/make_cut_food.py, textures by make_food_textures.py).
// Whole potatoes, mushrooms, lettuce and the loaf are the camp's KIRI / ambientCG scans, decimated.
//
// Where: CampsitePlaceholders leaves FOOD_<kind> markers on the camp's picnic table, one child Spot per piece (position,
// yaw, localScale.x = size in metres). A base scene built before that (old PH_ / KIRI_ stand-ins) still works: the
// cookable stand-ins are turned into spots and removed (Legacy). The cooking test scene gets one of each (PlaceSample).
public static class CookTableFood
{
    const string Dir = "Assets/Cooking/Models/food/", Kiri = "Assets/Campsite/Kiri/", Bread = "Assets/Campsite/Scans/bread_loaf/";

    class Spec
    {
        public string label, use; public string[] fbx; public int[] knife, hand; public bool[] spread;
        public bool stack;   // spots of one marker stack up: each piece rests on the one before (bread slices)
        public Color raw = Color.white, cooked = Color.white; public float speed = 1f, coalChar = 1f;
    }
    static Color C(float r, float g, float b) => new Color(r, g, b);

    // form chains: knifeNext / handNext per form (-1 none); spread = bits fanned over a dish, otherwise a pile.
    // Colours multiply the textures: raw white keeps the texture, cooked is the done colour (CookFood browns and chars it on).
    static readonly Dictionary<string, Spec> Specs = new Dictionary<string, Spec>
    {
        // whole -> slices -> diced
        { "potato",   new Spec { label = "Potato", fbx = new[] { "potato/potato_a", "potato/potato_b" }, knife = new[] { 1, 2, -1 }, hand = new[] { -1, -1, -1 }, spread = new[] { false, false, true },
                                 cooked = C(1f, 0.86f, 0.6f), speed = 0.6f, coalChar = 0.35f } },
        { "tomato",   new Spec { label = "Tomato", fbx = new[] { "tomato/tomato" }, knife = new[] { 1, 2, -1 }, hand = new[] { -1, -1, -1 }, spread = new[] { false, false, true },
                                 cooked = C(0.88f, 0.62f, 0.5f), speed = 1.1f, coalChar = 0.9f } },
        { "mushroom", new Spec { label = "Mushroom", fbx = new[] { "mushroom/mushroom" }, knife = new[] { 1, 2, -1 }, hand = new[] { -1, -1, -1 }, spread = new[] { false, false, true },
                                 cooked = C(0.74f, 0.6f, 0.47f), speed = 1.2f, coalChar = 0.8f } },
        // ear -> rounds (cobbettes) -> kernels cut off the cob
        { "corn",     new Spec { label = "Corn", fbx = new[] { "corn/corn" }, knife = new[] { 1, 2, -1 }, hand = new[] { -1, -1, -1 }, spread = new[] { false, false, true },
                                 cooked = C(1f, 0.88f, 0.58f), speed = 0.7f, coalChar = 0.6f } },
        // head -> leaves torn off by hand (Use), or shredded by the knife (from the head or the leaves)
        { "lettuce",  new Spec { label = "Lettuce", use = "Tear leaves", fbx = new[] { "lettuce/lettuce" }, knife = new[] { 2, 2, -1 }, hand = new[] { 1, -1, -1 }, spread = new[] { false, false, true },
                                 cooked = C(0.72f, 0.76f, 0.46f), speed = 1.5f, coalChar = 1f } },
        // breast -> strips -> cubes; raw pink tint on a pale texture, cooked off-white
        { "chicken",  new Spec { label = "Chicken breast", fbx = new[] { "chicken/chicken" }, knife = new[] { 1, 2, -1 }, hand = new[] { -1, -1, -1 }, spread = new[] { false, false, true },
                                 raw = C(1f, 0.8f, 0.78f), cooked = C(0.97f, 0.9f, 0.78f), speed = 0.8f, coalChar = 1.2f } },
        // patties: cook only (the kit's mince texture, the old beef colours)
        { "patty",    new Spec { label = "Burger patty", fbx = new[] { "patty/patty" }, knife = new[] { -1 }, hand = new[] { -1 }, spread = new[] { false },
                                 raw = C(0.86f, 0.27f, 0.3f), cooked = C(0.55f, 0.38f, 0.27f), speed = 0.8f, coalChar = 1.3f } },
        // loaf -> slices, which toast
        { "bread",    new Spec { label = "Bread", fbx = new[] { "bread/bread" }, knife = new[] { 1, -1 }, hand = new[] { -1, -1 }, spread = new[] { false, false },
                                 cooked = C(0.84f, 0.64f, 0.42f), speed = 0.8f, coalChar = 1.4f } },
        // a sandwich slice lying flat -> two halves; toasts (Cor 12-02 #16: "a bunch of bread slices rather than a big hunk")
        { "breadslice", new Spec { label = "Bread slice", fbx = new[] { "bread/bread_slice" }, knife = new[] { 1, -1 }, hand = new[] { -1, -1 }, spread = new[] { false, false }, stack = true,
                                 cooked = C(0.86f, 0.66f, 0.42f), speed = 0.9f, coalChar = 1.4f } },
        // egg -> cracked (Use while held, or the knife) into a raw fried egg that sets in the pan
        { "egg",      new Spec { label = "Egg", use = "Crack", fbx = new[] { "egg/egg" }, knife = new[] { 1, -1 }, hand = new[] { 1, -1 }, spread = new[] { false, false },
                                 raw = C(0.9f, 0.9f, 0.86f), cooked = Color.white, speed = 1.3f, coalChar = 1f } },
    };

    // ---- materials ------------------------------------------------------------------------------------------------
    static readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();

    static Texture2D Tex(string path, bool normal)
    {
        if (path == null || !File.Exists(path)) return null;
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti != null)
        {
            bool dirty = false;
            if (normal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; dirty = true; }
            if (path.StartsWith(Dir) && ti.maxTextureSize > 1024) { ti.maxTextureSize = 1024; dirty = true; }
            if (dirty) ti.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // FBX material slot name -> material: kiri_<scan> (the camp's KIRI scans), bread_scan (ambientCG loaf), mince (the
    // kit's beef texture), otherwise <food> = the food's own atlas in food/<food>/
    internal static Material Mat(string slot)
    {
        slot = Regex.Replace(slot.Split(' ')[0], @"\.\d+$", "");
        if (mats.TryGetValue(slot, out var cached) && cached != null) return cached;
        string albedo, normal = null, ao = null; float gloss = 0.25f;
        if (slot.StartsWith("kiri_")) { string s = slot.Substring(5); albedo = Kiri + s + "_albedo.jpg"; normal = Kiri + s + "_normal.png"; ao = Kiri + s + "_ao.png"; }
        else if (slot == "bread_scan") { albedo = Bread + "3DBread001_SQ-2K-JPG_Color.jpg"; normal = Bread + "3DBread001_SQ-2K-JPG_NormalGL.jpg"; gloss = 0.15f; }
        else if (slot == "mince") { albedo = "Assets/Cooking/Models/beef/mince_detail.jpg"; gloss = 0.4f; }
        else
        {
            albedo = Dir + slot + "/" + slot + "_albedo.png"; normal = Dir + slot + "/" + slot + "_normal.png";
            gloss = slot == "tomato" ? 0.6f : slot == "egg" ? 0.4f : slot == "chicken" ? 0.45f : slot == "pantry" ? 0.4f : slot == "corn" ? 0.4f
                  : slot == "ricecooker" ? 0.45f : slot == "rice" ? 0.35f : 0.25f;
        }
        var m = CookingTestBuild.Mat("Food_" + slot, Color.white);
        m.SetTexture("_MainTex", Tex(albedo, false));
        var n = Tex(normal, true);
        if (n != null) { m.SetTexture("_BumpMap", n); m.EnableKeyword("_NORMALMAP"); } else { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
        m.SetTexture("_OcclusionMap", Tex(ao, false));
        m.SetFloat("_Glossiness", gloss); m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        mats[slot] = m;
        return m;
    }

    // ---- one food ---------------------------------------------------------------------------------------------------
    static Bounds RendBounds(IEnumerable<Renderer> rs)
    {
        Bounds b = default; bool any = false;
        foreach (var r in rs) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
        return b;
    }

    // a CookFood standing on `pos` (base centre), turned `yaw` degrees, its whole form `size` metres along its longest side
    static CookFood Make(string kind, string name, Vector3 pos, float yaw, float size, int variant)
    {
        var s = Specs[kind];
        string path = Dir + s.fbx[variant % s.fbx.Length] + ".fbx";
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (src == null) throw new System.Exception("missing food model " + path);
        var inst = (GameObject)Object.Instantiate(src); inst.name = name + "_src";
        inst.transform.SetPositionAndRotation(pos, Quaternion.identity);
        foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
        {
            r.sharedMaterials = r.sharedMaterials.Select(m => Mat(m != null ? m.name : kind)).ToArray();
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        }
        int nForms = s.knife.Length;
        var all = inst.GetComponentsInChildren<Transform>(true);
        var formSrc = new Transform[nForms];
        for (int f = 0; f < nForms; f++)
        {
            formSrc[f] = all.FirstOrDefault(t => t.name == "Form" + f);
            if (formSrc[f] == null)
            {
                if (f == 0 && nForms == 1) formSrc[f] = inst.transform;   // a single-form FBX may come in with its empty collapsed
                else throw new System.Exception(path + " has no Form" + f);
            }
        }
        // scale the whole FBX so the whole form is `size`, then stand the whole form's base centre on `pos`
        var b0 = RendBounds(formSrc[0].GetComponentsInChildren<Renderer>(true));
        inst.transform.localScale *= size / Mathf.Max(b0.size.x, b0.size.y, b0.size.z, 1e-4f);
        b0 = RendBounds(formSrc[0].GetComponentsInChildren<Renderer>(true));
        inst.transform.position += pos - new Vector3(b0.center.x, b0.min.y, b0.center.z);

        var root = CookingTestBuild.PickupRoot(name, pos, Vector3.zero, Vector3.one * 0.05f, s.use ?? "");
        root.GetComponent<VRCPickup>().InteractionText = s.label;
        var forms = new GameObject[nForms]; var height = new float[nForms];
        for (int f = 0; f < nForms; f++)
        {
            forms[f] = new GameObject("Form" + f); forms[f].transform.SetParent(root.transform, false);
            // each piece (a mesh) straight under the form root, so CookFood can lay the pieces out one by one
            foreach (var r in formSrc[f].GetComponentsInChildren<MeshRenderer>(true)) r.transform.SetParent(forms[f].transform, true);
            var fb = RendBounds(forms[f].GetComponentsInChildren<Renderer>(true));
            height[f] = fb.size.y;
        }
        Object.DestroyImmediate(inst);
        for (int f = 0; f < nForms; f++) forms[f].SetActive(f == 0);
        CookingTestBuild.FitBox(root);
        root.transform.rotation = Quaternion.Euler(0, yaw, 0);

        var cf = root.AddUdonSharpComponent<CookFood>();
        cf.kind = kind;
        cf.forms = forms; cf.spreadForm = s.spread; cf.knifeNext = s.knife; cf.handNext = s.hand;
        // pile height per form: what a piece of food dropped on this one rests on (the spread forms lie flat anyway)
        cf.formHeight = height.Select((h, f) => s.spread[f] ? Mathf.Min(h, 0.02f) : Mathf.Min(h, 0.08f)).ToArray();
        cf.rawColor = s.raw; cf.cookedColor = s.cooked; cf.speed = s.speed; cf.coalChar = s.coalChar;
        return cf;
    }

    static void Register(CookKitchen kitchen, List<CookFood> made)
    {
        kitchen.foods = (kitchen.foods ?? new CookFood[0]).Where(f => f != null).Concat(made).ToArray();
        foreach (var f in made) { f.kitchen = kitchen; UdonSharpEditorUtility.CopyProxyToUdon(f); }
        UdonSharpEditorUtility.CopyProxyToUdon(kitchen);
    }

    // ---- campsite: the picnic table -----------------------------------------------------------------------------------
    // FOOD_<kind> markers that are kitchen things, not food: built after the food (the spoon needs the cooker)
    static readonly string[] KitKinds = { "ricecooker", "ricespoon", "plate", "board" };

    public static List<CookFood> PlaceTable(CookKitchen kitchen)
    {
        var made = new List<CookFood>();
        var kit = new Dictionary<string, Transform>();
        var markers = Object.FindObjectsOfType<Transform>(true).Where(t => t.name.StartsWith("FOOD_")).ToArray();
        if (markers.Length > 0)
        {
            foreach (var m in markers)
            {
                string kind = m.name.Substring(5);
                if (KitKinds.Contains(kind)) { kit[kind] = m; continue; }
                if (!Specs.ContainsKey(kind)) { Debug.LogWarning("[Cook] table food: unknown kind " + m.name); continue; }
                float top = float.MinValue;
                for (int i = 0; i < m.childCount; i++)
                {
                    var spot = m.GetChild(i);
                    var p = spot.position;
                    if (Specs[kind].stack && i > 0) p.y = Mathf.Max(p.y, top + 0.0005f);
                    var f = Make(kind, Specs[kind].label + " " + (i + 1), p, spot.eulerAngles.y, spot.localScale.x, i);
                    if (Specs[kind].stack) top = RendBounds(f.GetComponentsInChildren<Renderer>()).max.y;
                    made.Add(f);
                }
                Object.DestroyImmediate(m.gameObject);
            }
        }
        else Legacy(made);
        var parent = GameObject.Find("TableFood") ?? new GameObject("TableFood");
        foreach (var f in made) f.transform.SetParent(parent.transform, true);

        // the dishes on the table: plate, cutting board, and the carton and tray (their eggs and breasts go in them)
        var dishes = new List<CookVessel>();
        var holds = new List<(CookFood food, CookVessel v)>();
        if (kit.TryGetValue("plate", out var pm)) { dishes.Add(Dish("Plate", 2, pm.GetChild(0))); Object.DestroyImmediate(pm.gameObject); }
        if (kit.TryGetValue("board", out var bm)) { dishes.Add(Dish("Cutting board", 3, bm.GetChild(0))); Object.DestroyImmediate(bm.gameObject); }
        var carton = Holder("PH_egg_carton", 4, "egg", "Egg carton", made.Where(f => f.kind == "egg").ToList(), holds);
        if (carton != null) dishes.Add(carton);
        var tray = Holder("PH_chicken_tray", 2, "", "Chicken tray", made.Where(f => f.kind == "chicken").ToList(), holds);
        if (tray != null) dishes.Add(tray);
        foreach (var d in dishes) d.transform.SetParent(parent.transform, true);
        AddDishes(kitchen, dishes, holds);

        // the rice cooker (a plain prop) and its spoon (a pickup)
        if (kit.TryGetValue("ricecooker", out var rm))
        {
            var spot = rm.GetChild(0);
            var cooker = RiceCooker(spot.position, -spot.right, spot.localScale.x, out var riceTop, out float riceR);
            cooker.SetParent(parent.transform, true);
            if (kit.TryGetValue("ricespoon", out var sm))
            {
                var ss = sm.GetChild(0);
                var spoon = Spoon(ss.position, ss.right, ss.localScale.x, riceTop, riceR, kitchen);
                spoon.transform.SetParent(parent.transform, true);
                Object.DestroyImmediate(sm.gameObject);
            }
            Object.DestroyImmediate(rm.gameObject);
        }
        else if (kit.TryGetValue("ricespoon", out var sm2)) { Debug.LogWarning("[Cook] table food: a rice spoon marker but no rice cooker"); Object.DestroyImmediate(sm2.gameObject); }

        Register(kitchen, made);
        Debug.Log("[Cook] table food: " + made.Count + " CookFoods (" + string.Join(", ", made.GroupBy(f => f.GetComponent<VRCPickup>().InteractionText).Select(g => g.Key + " x" + g.Count())) + ")"
                  + (markers.Length > 0 ? "" : " from the old stand-ins") + "; dishes " + string.Join(", ", dishes.Select(d => d.name)) + ", " + holds.Count + " foods start in them"
                  + "; rice cooker " + kit.ContainsKey("ricecooker") + "; kitchen has " + kitchen.foods.Length + " foods, " + kitchen.vessels.Length + " dishes");
        return made;
    }

    // ---- dishes and kitchen things ------------------------------------------------------------------------------------
    // a plate or cutting board standing on `spot` (its yaw; the board's long side along the spot's forward)
    static CookVessel Dish(string name, int kind, Transform spot)
    {
        var v = CookingTestBuild.Vessel(name, kind, spot.position);
        v.transform.rotation = Quaternion.Euler(0, spot.eulerAngles.y + (kind == 3 ? -90f : 0f), 0);
        return v;
    }

    // a packaged stand-in (the egg carton, the chicken tray) made a dish: a pickup with a thin box under its contents (so
    // a falling carton never starts inside its eggs' boxes), its foods attached where they stand. A carton's cups are
    // where its eggs stand (Cor 12-02 #12: "these eggs are not actually in the little things").
    static CookVessel Holder(string objName, int kind, string only, string label, List<CookFood> inside, List<(CookFood, CookVessel)> holds)
    {
        var g = GameObject.Find(objName);
        if (g == null) { Debug.LogWarning("[Cook] table food: no " + objName); return null; }
        if (g.GetComponent<VRCPickup>() != null) { Debug.LogWarning("[Cook] table food: " + objName + " is a pickup already"); return null; }
        foreach (var t in g.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
        foreach (var c in g.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        var tr = g.transform; var rs = g.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) { Debug.LogWarning("[Cook] table food: " + objName + " has no renderers"); return null; }
        var lb = new Bounds(tr.InverseTransformPoint(rs[0].bounds.center), Vector3.zero);
        foreach (var r in rs) { var b = r.bounds; for (int k = 0; k < 8; k++) lb.Encapsulate(tr.InverseTransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)))); }
        g.layer = 13;
        var bc = g.AddComponent<BoxCollider>(); bc.center = new Vector3(lb.center.x, lb.min.y + 0.002f, lb.center.z); bc.size = new Vector3(lb.size.x, 0.004f, lb.size.z);
        var rb = g.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false; rb.interpolation = RigidbodyInterpolation.Interpolate;
        var pk = g.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = label; pk.UseText = "";
        var v = g.AddUdonSharpComponent<CookVessel>();
        v.kind = kind; v.only = only;
        v.innerRadius = Mathf.Min(lb.size.x, lb.size.z) * 0.5f;
        v.surfaceY = kind == 4 ? lb.min.y + 0.004f : CookingTestBuild.FloorY(g, lb.min.y + 0.006f) + 0.002f;
        if (kind == 4) v.slots = inside.Select(f => tr.InverseTransformPoint(f.transform.position)).ToArray();
        foreach (var f in inside) holds.Add((f, v));
        Debug.Log("[Cook] table food: " + objName + " is a dish (kind " + kind + ", " + inside.Count + " in it" + (kind == 4 ? ", " + v.slots.Length + " cups" : "") + ", box " + bc.size + ")");
        return v;
    }

    // append dishes to the kitchen and put the foods that start in them there (index and local point, as CookFood.AttachTo)
    static void AddDishes(CookKitchen kitchen, List<CookVessel> dishes, List<(CookFood food, CookVessel v)> holds)
    {
        if (dishes.Count == 0) return;
        kitchen.vessels = (kitchen.vessels ?? new CookVessel[0]).Where(v => v != null).Concat(dishes).ToArray();
        foreach (var (f, v) in holds) { f.vesselIdx = System.Array.IndexOf(kitchen.vessels, v); f.localPos = v.transform.InverseTransformPoint(f.transform.position); }
        foreach (var d in dishes) { d.kitchen = kitchen; UdonSharpEditorUtility.CopyProxyToUdon(d); }
        UdonSharpEditorUtility.CopyProxyToUdon(kitchen);
    }

    static GameObject Model(string fbx, Vector3 at)
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(Dir + fbx);
        if (src == null) throw new System.Exception("missing model " + Dir + fbx);
        var inst = (GameObject)Object.Instantiate(src); inst.transform.SetPositionAndRotation(at, Quaternion.identity);
        foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
        {
            r.sharedMaterials = r.sharedMaterials.Select(m => Mat(m != null ? m.name : "ricecooker")).ToArray();
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        }
        return inst;
    }

    static Renderer Part(GameObject g, string prefix) => g.GetComponentsInChildren<Renderer>(true).First(r => r.name.StartsWith(prefix));

    // the rice cooker (Cor 12-02 #13), a plain prop: `size` m across its body, standing on `pos`, its front panel toward
    // `face`; riceTop = the middle of the rice in its pot, riceR = the pot's radius. Its box (on the walk-through layer, as
    // the tables) stops at the rice, so a spoon dropped in rests on the rice.
    static Transform RiceCooker(Vector3 pos, Vector3 face, float size, out Transform riceTop, out float riceR)
    {
        var root = new GameObject("RiceCooker"); root.transform.position = pos;
        var g = Model("ricecooker/ricecooker.fbx", pos);
        var body = Part(g, "cooker_body");
        g.transform.localScale *= size / Mathf.Max(body.bounds.size.x, body.bounds.size.z, 1e-4f);
        var bb = body.bounds;
        g.transform.position += pos - new Vector3(bb.center.x, bb.min.y, bb.center.z);
        // turn the panel toward `face`
        var pc = Part(g, "cooker_panel").bounds.center - pos; pc.y = 0; face.y = 0;
        if (pc.sqrMagnitude > 1e-8f && face.sqrMagnitude > 1e-8f) g.transform.RotateAround(pos, Vector3.up, Vector3.SignedAngle(pc, face, Vector3.up));
        g.transform.SetParent(root.transform, true);
        foreach (var r in g.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        var rice = Part(g, "cooker_rice").bounds; bb = body.bounds;
        riceTop = new GameObject("RiceTop").transform; riceTop.SetParent(root.transform, false);
        riceTop.position = new Vector3(rice.center.x, rice.max.y, rice.center.z);
        riceR = Mathf.Min(rice.extents.x, rice.extents.z) * 0.95f;
        var col = new GameObject("RiceCookerBox"); col.transform.SetParent(root.transform, false); col.layer = 17;
        var bc = col.AddComponent<BoxCollider>();
        bc.center = new Vector3(bb.center.x - pos.x, (rice.center.y - pos.y) * 0.5f, bb.center.z - pos.z);
        bc.size = new Vector3(bb.size.x * 0.95f, rice.center.y - pos.y, bb.size.z * 0.95f);
        Debug.Log("[Cook] table food: rice cooker at " + pos + ", body " + bb.size + ", rice top " + riceTop.position + " r " + riceR);
        return root.transform;
    }

    // the rice spoon (Cor 12-02 #13): a pickup `size` m long lying on `pos`, its bowl toward `bowlDir`; the clump of rice
    // it carries sits in its bowl, hidden until it scoops
    static CookSpoon Spoon(Vector3 pos, Vector3 bowlDir, float size, Transform riceTop, float riceR, CookKitchen kitchen)
    {
        var root = CookingTestBuild.PickupRoot("Rice spoon", pos, Vector3.zero, Vector3.one * 0.05f, "Scoop / serve");
        root.GetComponent<VRCPickup>().InteractionText = "Rice spoon";
        var g = Model("ricecooker/ricecooker_spoon.fbx", pos);
        var rend = g.GetComponentsInChildren<Renderer>(true);
        var b = RendBounds(rend);
        g.transform.localScale *= size / Mathf.Max(b.size.x, b.size.y, b.size.z, 1e-4f);
        b = RendBounds(rend);
        g.transform.position += pos - new Vector3(b.center.x, b.min.y, b.center.z);
        var head = g.GetComponentsInChildren<Transform>(true).First(t => t.name == "Head");
        var hd = head.position - pos; hd.y = 0; bowlDir.y = 0;
        if (hd.sqrMagnitude > 1e-8f && bowlDir.sqrMagnitude > 1e-8f) g.transform.RotateAround(pos, Vector3.up, Vector3.SignedAngle(hd, bowlDir, Vector3.up));
        g.transform.SetParent(root.transform, true);
        // the Head marker: a clean, unrotated transform at the bowl
        var h = new GameObject("Head").transform; h.SetParent(root.transform, false); h.position = head.position;
        // the clump: rice_bits' rice_clump, its base on the bowl floor
        var bits = (GameObject)Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Dir + "rice/rice_bits.fbx"));
        bits.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        var cr = bits.GetComponentsInChildren<MeshRenderer>(true).First(r => r.name.StartsWith("rice_clump"));
        var cb = cr.bounds;
        bits.transform.localScale *= 0.034f / Mathf.Max(cb.size.x, cb.size.y, cb.size.z, 1e-5f);   // 34 mm, whatever the import scale
        cb = cr.bounds;
        var clump = new GameObject("RiceClump").transform; clump.position = new Vector3(cb.center.x, cb.min.y, cb.center.z);
        cr.transform.SetParent(clump, true); Object.DestroyImmediate(bits);
        foreach (var c in clump.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        cr.sharedMaterial = Mat("rice"); cr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        cr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; cr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        clump.SetParent(h, false); clump.localPosition = new Vector3(0, -0.002f, 0); clump.localRotation = Quaternion.identity;
        clump.gameObject.SetActive(false);
        CookingTestBuild.FitBox(root);
        var sp = root.AddUdonSharpComponent<CookSpoon>();
        sp.kitchen = kitchen; sp.head = h; sp.clump = clump.gameObject; sp.cooker = riceTop; sp.cookerRadius = riceR;
        UdonSharpEditorUtility.CopyProxyToUdon(sp);
        Debug.Log("[Cook] table food: rice spoon at " + pos + ", head " + h.position + ", box " + root.GetComponent<BoxCollider>().size);
        return sp;
    }

    // a base scene from before the FOOD_ markers: the cookable stand-ins (one child per piece) become spots, then go.
    // The chicken tray and the egg carton keep their first child and are renamed to the plain-pickup names.
    static void Legacy(List<CookFood> made)
    {
        void Group(string rootName, string kind, int first, int per, float[] sizes, string keepAs)
        {
            var g = GameObject.Find(rootName);
            if (g == null) { Debug.LogWarning("[Cook] table food: no " + rootName + " (and no FOOD_ markers)"); return; }
            var kids = Enumerable.Range(0, g.transform.childCount).Select(k => g.transform.GetChild(k)).ToList();
            if (per <= 0) per = kids.Count - first;
            int n = 0;
            for (int k = first; k + per <= kids.Count; k += per, n++)
            {
                var b = RendBounds(kids.Skip(k).Take(per).SelectMany(t => t.GetComponentsInChildren<Renderer>(true)));
                made.Add(Make(kind, Specs[kind].label + " " + (n + 1), new Vector3(b.center.x, b.min.y, b.center.z), g.transform.eulerAngles.y, sizes[n % sizes.Length], n));
            }
            if (keepAs == null) { Object.DestroyImmediate(g); return; }
            foreach (var t in kids.Skip(first)) Object.DestroyImmediate(t.gameObject);
            g.name = keepAs;
        }
        Group("KIRI_potatoes", "potato", 0, 1, new[] { 0.1f, 0.09f, 0.085f }, null);
        Group("PH_tomatoes", "tomato", 0, 1, new[] { 0.065f }, null);
        Group("KIRI_mushrooms", "mushroom", 0, 1, new[] { 0.05f, 0.056f, 0.062f, 0.068f }, null);
        Group("PH_corn", "corn", 0, 2, new[] { 0.18f }, null);
        Group("PH_hamburger_patties", "patty", 0, 1, new[] { 0.108f }, null);
        Group("KIRI_lettuce", "lettuce", 0, 0, new[] { 0.19f }, null);
        Group("SCAN_bread", "bread", 0, 0, new[] { 0.26f }, null);
        Group("PH_chicken_breasts", "chicken", 1, 1, new[] { 0.148f }, "PH_chicken_tray");
        Group("PH_eggs", "egg", 1, 1, new[] { 0.058f }, "PH_egg_carton");
    }

    // ---- cooking test scene: one of each on the test table --------------------------------------------------------------
    public static List<CookFood> PlaceSample(CookKitchen kitchen, Transform spot)
    {
        var table = spot.Find("Table");
        float top = table != null && table.GetComponent<BoxCollider>() != null ? table.GetComponent<BoxCollider>().bounds.max.y : 0.76f;
        var made = new List<CookFood>
        {
            // foods 0, 1 and 3 are the kitchen demo's (cut, cut, hand): potato, tomato, egg
            Make("potato", "Potato 1", new Vector3(-0.8f, top, -0.25f), 0, 0.09f, 0),
            Make("tomato", "Tomato 1", new Vector3(-0.68f, top, -0.25f), 0, 0.065f, 0),
            Make("mushroom", "Mushroom 1", new Vector3(-0.58f, top, -0.25f), 30, 0.06f, 0),
            Make("egg", "Egg 1", new Vector3(-0.47f, top + 0.004f, 0.054f), 0, 0.058f, 0),
            Make("corn", "Corn 1", new Vector3(-0.4f, top, -0.25f), 0, 0.18f, 0),
            Make("lettuce", "Lettuce 1", new Vector3(-0.15f, top, -0.25f), 0, 0.19f, 0),
            Make("chicken", "Chicken breast 1", new Vector3(-0.75f, top, 0.08f), 0, 0.148f, 0),
            Make("patty", "Burger patty 1", new Vector3(-0.6f, top, 0.08f), 0, 0.108f, 0),
            Make("egg", "Egg 2", new Vector3(-0.42f, top + 0.004f, 0.054f), 0, 0.058f, 1),
        };
        // three bread slices, stacked
        float y = top;
        for (int i = 0; i < 3; i++)
        {
            var f = Make("breadslice", "Bread slice " + (i + 1), new Vector3(-0.15f + 0.003f * i, y + 0.0005f, 0.08f), 9f * i, 0.115f, i);
            y = RendBounds(f.GetComponentsInChildren<Renderer>()).max.y; made.Add(f);
        }
        foreach (var f in made) f.transform.SetParent(spot, true);

        // the egg carton (the pantry stand-in) round the two eggs: cups at x -0.05/0/0.05, z +-0.026 from its centre
        var holds = new List<(CookFood food, CookVessel v)>();
        var dishes = new List<CookVessel>();
        var cartonGo = new GameObject("PH_egg_carton"); cartonGo.transform.position = new Vector3(-0.42f, top, 0.08f);
        var cm = Model("pantry/pantry_carton.fbx", cartonGo.transform.position);
        var cb = RendBounds(cm.GetComponentsInChildren<Renderer>());
        cm.transform.localScale *= 0.156f / Mathf.Max(cb.size.x, cb.size.y, cb.size.z, 1e-4f);
        cb = RendBounds(cm.GetComponentsInChildren<Renderer>());
        cm.transform.position += cartonGo.transform.position - new Vector3(cb.center.x, cb.min.y, cb.center.z);
        cm.transform.SetParent(cartonGo.transform, true);
        var carton = Holder("PH_egg_carton", 4, "egg", "Egg carton", made.Where(f => f.kind == "egg").ToList(), holds);
        if (carton != null)
        {
            // all six cups, the two eggs in theirs
            carton.slots = new[] { -0.05f, 0f, 0.05f }.SelectMany(x => new[] { new Vector3(x, 0.004f, -0.026f), new Vector3(x, 0.004f, 0.026f) }).ToArray();
            dishes.Add(carton);
        }
        // plate, cutting board, rice cooker and spoon at the free end of the table (x 0.7 .. 1.3)
        dishes.Add(CookingTestBuild.Vessel("Plate", 2, new Vector3(1.26f, top, -0.15f)));
        dishes.Add(CookingTestBuild.Vessel("Cutting board", 3, new Vector3(0.85f, top, 0.14f)));
        foreach (var d in dishes) d.transform.SetParent(spot, true);
        AddDishes(kitchen, dishes, holds);
        var cooker = RiceCooker(new Vector3(0.95f, top, -0.2f), Vector3.back, 0.26f, out var riceTop, out float riceR);
        cooker.SetParent(spot, true);
        var spoon = Spoon(new Vector3(0.72f, top, -0.25f), Vector3.forward, 0.2f, riceTop, riceR, kitchen);
        spoon.transform.SetParent(spot, true);
        Register(kitchen, made);
        return made;
    }
}
