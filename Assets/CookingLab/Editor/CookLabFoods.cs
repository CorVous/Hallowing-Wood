using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using C = CookLabCard;

// The camp's foods as cards. Makes a card only when it is missing, so numbers changed in the Inspector stay.
public static class CookLabFoods
{
    const string Cook = "Assets/Cooking/Models/food/", Kiri = "Assets/Campsite/Kiri/", Scan = "Assets/Campsite/Scans/";
    public static bool overwrite;
    static C Card(string id, System.Action<C> set)
    {
        string p = CookLabBaker.Dir + "Foods/" + id + ".asset"; var c = AssetDatabase.LoadAssetAtPath<C>(p); bool fresh = c == null; if (fresh) { c = ScriptableObject.CreateInstance<C>(); Directory.CreateDirectory(CookLabBaker.Dir + "Foods"); AssetDatabase.CreateAsset(c, p); }
        if (fresh || overwrite) { set(c); EditorUtility.SetDirty(c); } return c;
    }
    static GameObject M(string p) => AssetDatabase.LoadAssetAtPath<GameObject>(p);
    static Texture2D T(string p) => AssetDatabase.LoadAssetAtPath<Texture2D>(p);
    static Color K(float r, float g, float b, float a = 1) => new Color(r, g, b, a);
    static void Skin(C c, string model, string mesh, string tex) { c.model = M(model); c.meshName = mesh; c.skin = T(tex + "_albedo.jpg") ?? T(tex + "_albedo.png"); c.skinNormal = T(tex + "_normal.png"); }

    [MenuItem("Cooking Lab/Make missing food cards")]
    public static void Cards()
    {
        void Potato(C c, string l, string k) { Skin(c, Cook + "potato/potato_" + l + ".fbx", "whole", Kiri + k + "_Potato_mid"); c.size = .095f; c.slices = 7; c.strips = 3; c.layers = 3; c.soft = .55f; c.smoothDone = .36f; c.sear = K(.84f, .58f, .28f, .6f); c.inside = C.Inside.Potato; c.smooth = .22f; c.smoothCut = .55f; c.cookedInside = K(1, .93f, .7f); c.cookedSkin = K(.86f, .74f, .56f); c.cookSeconds = 24; c.brown = 1.1f; c.juice = K(.85f, .78f, .5f); c.juiciness = .12f; c.sound = C.Sound.Firm; }
        Card("potato_a", c => Potato(c, "a", "A110")); Card("potato_b", c => { Potato(c, "b", "A144"); c.turn = new Vector3(0, 90, 0); });
        Card("tomato", c => { c.shape = C.Shape.Tomato; c.size = .076f; c.slices = 6; c.strips = 3; c.layers = 2; c.inside = C.Inside.Tomato; c.smooth = .44f; c.smoothCut = .62f; c.smoothDone = .56f; c.soft = .85f; c.slump = .34f; c.glow = .05f; c.bump = .8f; c.cookedSkin = K(.94f, .78f, .62f); c.cookedInside = K(.96f, .84f, .68f); c.cookSeconds = 12; c.brown = .6f; c.juice = K(.85f, .2f, .06f); c.juiciness = .8f; c.sound = C.Sound.Wet; });
        void Shroom(C c, Color tint) { c.skin = T(Kiri + "A79_Mushroom_mid_albedo.jpg"); c.skinNormal = T(Kiri + "A79_Mushroom_mid_normal.png"); c.skinTint = tint; c.slices = 7; c.strips = 2; c.layers = 1; c.soft = .3f; c.slump = .12f; c.inside = C.Inside.Mushroom; c.smooth = .3f; c.smoothCut = .3f; c.smoothDone = .4f; c.sear = K(.78f, .55f, .34f, .45f); c.cookedSkin = K(.82f, .72f, .6f); c.cookedInside = K(.86f, .76f, .62f); c.cookSeconds = 12; c.juice = K(.45f, .32f, .2f); c.juiciness = .45f; c.sound = C.Sound.Soft; }
        Card("mushroom", c => { Shroom(c, Color.white); c.model = M(Cook + "mushroom/mushroom.fbx"); c.meshName = "whole"; c.size = .062f; });
        Card("forest_mushroom", c => { Shroom(c, K(.96f, .92f, .86f)); c.model = M("Assets/Lore/Models/lore_mushroom.fbx"); c.size = .07f; c.turn = new Vector3(180, 0, 0); c.insideTint = K(.98f, .96f, .9f); });
        Card("forest_mushroom_brown", c => { Shroom(c, K(.74f, .61f, .49f)); c.model = M("Assets/Lore/Models/lore_mushroom.fbx"); c.size = .066f; c.turn = new Vector3(180, 0, 0); c.insideTint = K(.95f, .88f, .76f); });
        Card("corn", c => { c.shape = C.Shape.Cob; c.size = .175f; c.slices = 6; c.strips = 1; c.layers = 1; c.split = C.Split.Kernels; c.inside = C.Inside.Corn; c.smooth = .62f; c.smoothCut = .5f; c.glow = .1f; c.bump = .7f; c.cookedSkin = K(1, .88f, .62f); c.cookedInside = K(1, .9f, .66f); c.cookSeconds = 20; c.brown = 1.2f; c.juice = K(.95f, .8f, .3f); c.juiciness = .2f; c.sound = C.Sound.Crisp; });
        Card("cob", c => { c.shape = C.Shape.BareCob; c.size = .16f; c.slices = 6; c.strips = 1; c.layers = 1; c.core = true; c.inside = C.Inside.Corn; c.smooth = .25f; c.smoothCut = .3f; c.bump = 1; c.cookedSkin = K(.92f, .8f, .6f); c.cookedInside = K(.95f, .85f, .65f); c.cookSeconds = 24; c.sound = C.Sound.Firm; });
        Card("lettuce", c => { Skin(c, Cook + "lettuce/lettuce.fbx", "head", Kiri + "A96_Cabbage_mid"); c.size = .17f; c.turn = new Vector3(0, 90, 0); c.slices = 5; c.strips = 1; c.layers = 1; c.split = C.Split.Shreds; c.inside = C.Inside.Leaves; c.smooth = .4f; c.smoothCut = .5f; c.glow = .12f; c.cookedSkin = K(.72f, .74f, .4f); c.cookedInside = K(.8f, .82f, .52f); c.cookSeconds = 10; c.juice = K(.6f, .7f, .3f); c.juiciness = .3f; c.sound = C.Sound.Crisp; c.tears = true; c.topping = true; });
        void Meat(C c) { c.smooth = .55f; c.smoothCut = .6f; c.brown = 1.3f; c.sound = C.Sound.Wet; }
        Card("chicken", c => { c.shape = C.Shape.Breast; c.size = .148f; c.slices = 8; c.strips = 4; c.layers = 2; c.soft = .7f; c.slump = .05f; c.inside = C.Inside.Chicken; c.insidePhoto = T(CookLabBaker.Dir + "Textures/meat_fibre.jpg"); Meat(c); c.bump = .42f; c.smoothDone = .3f; c.sear = K(.74f, .46f, .2f, 1); c.rampRange = new Vector2(.3f, .8f); c.cookedDark = K(.88f, .77f, .63f); c.cookedLight = K(.94f, .86f, .74f); c.cookSeconds = 22; c.juice = K(.9f, .8f, .55f); c.juiciness = .35f; });
        void Beef(C c) { Meat(c); c.inside = C.Inside.Mince; c.insidePhoto = T(CookLabBaker.Dir + "Textures/meat_mince.jpg"); c.cookedDark = K(.25f, .135f, .08f); c.cookedLight = K(.6f, .42f, .28f); c.juice = K(.42f, .2f, .08f); c.juiciness = .5f; c.bump = 1.6f; }
        Card("patty", c => { c.shape = C.Shape.Patty; c.size = .108f; c.slices = 5; c.strips = 4; c.layers = 1; c.soft = .6f; c.sear = K(.6f, .42f, .3f, .5f); Beef(c); c.cookSeconds = 20; });
        Card("mince", c => { c.shape = C.Shape.Mince; c.size = .12f; c.slices = 5; c.strips = 1; c.layers = 1; c.split = C.Split.Crumbs; c.falls = true; c.tears = true; Beef(c); c.cookSeconds = 14; c.sound = C.Sound.Soft; });
        void Bread(C c) { c.soft = .35f; c.inside = C.Inside.Bread; c.smooth = .16f; c.smoothCut = .05f; c.cookedInside = K(.98f, .86f, .62f); c.cookedSkin = K(.9f, .74f, .5f); c.brown = 1.5f; c.cookSeconds = 12; c.juice = K(.8f, .6f, .3f); c.juiciness = 0; c.sound = C.Sound.Soft; c.glow = .05f; }
        Card("bread_loaf", c => { Bread(c); c.model = M(Scan + "bread_loaf/bread_loaf.fbx"); c.skin = First(Scan + "bread_loaf", "diff"); c.skinNormal = First(Scan + "bread_loaf", "nor"); c.turn = new Vector3(0, 90, 0); c.size = .21f; c.skinTint = new Color(.8f, .84f, .96f); c.stretch = new Vector3(1, .95f, .66f); c.slices = 10; c.strips = 2; c.layers = 1; });
        for (int i = 0; i < 3; i++) { int n = i; Card("bun_" + "abc"[i], c => { Bread(c); c.model = M(Scan + "hamburger_buns/hamburger_buns.fbx"); c.island = n; c.skin = First(Scan + "hamburger_buns", "diff"); c.skinNormal = First(Scan + "hamburger_buns", "nor"); c.size = .112f; c.slices = 1; c.strips = 1; c.layers = 2; }); }
        Card("bread_slice", c => { Bread(c); c.shape = C.Shape.BreadSlice; c.size = .108f; c.slices = 2; c.strips = 2; c.layers = 1; });
        Card("sardine", c => { Skin(c, Cook + "sardine/sardine.fbx", "fish", Cook + "sardine/sardine"); c.size = .092f; c.slices = 5; c.strips = 1; c.layers = 1; c.inside = C.Inside.Fish; c.smooth = .72f; c.smoothCut = .6f; c.cookedSkin = K(.82f, .68f, .5f); c.cookedInside = K(.94f, .8f, .62f); c.cookSeconds = 10; c.brown = 1.3f; c.juice = K(.8f, .6f, .25f); c.juiciness = .5f; c.sound = C.Sound.Wet; });
        Card("egg", c => { c.shape = C.Shape.Egg; c.size = .058f; c.slices = 1; c.strips = 1; c.layers = 1; c.inside = C.Inside.Egg; c.smooth = .3f; c.smoothCut = .82f; c.smoothDone = .16f; c.bump = 1.1f; c.glow = .1f; c.cookedSkin = K(1, .99f, .95f); c.cookedInside = K(1, .97f, .88f); c.cookSeconds = 9; c.brown = .8f; c.juice = K(1, .8f, .4f); c.juiciness = 0; c.sound = C.Sound.Crisp; c.cracks = true; });
        Card("rice", c => { c.shape = C.Shape.Rice; c.size = .1f; c.inside = C.Inside.Rice; c.smooth = .42f; c.glow = .14f; c.bump = .4f; c.cookedSkin = K(1, .97f, .88f); c.cookSeconds = 30; c.juiciness = 0; c.starch = true; c.sound = C.Sound.Soft; });
        Card("beans", c => { c.shape = C.Shape.Beans; c.size = .1f; c.inside = C.Inside.Beans; c.smooth = .8f; c.glow = .1f; c.bump = .3f; c.cookedSkin = K(.88f, .8f, .72f); c.cookSeconds = 16; c.juice = K(.5f, .15f, .04f); c.juiciness = .8f; c.sound = C.Sound.Wet; });
        Card("noodles", c => { c.shape = C.Shape.Noodles; c.size = .1f; c.inside = C.Inside.Noodles; c.smooth = .6f; c.glow = .1f; c.bump = .4f; c.cookedSkin = K(1, .96f, .84f); c.cookSeconds = 14; c.juiciness = 0; c.starch = true; c.tears = true; c.sound = C.Sound.Soft; });
        Card("marshmallow", c => { c.shape = C.Shape.Marshmallow; c.size = .032f; c.slices = 2; c.strips = 1; c.layers = 1; c.inside = C.Inside.Marshmallow; c.smooth = .12f; c.smoothCut = .3f; c.glow = .16f; c.bump = .4f; c.cookedSkin = K(1, .95f, .82f); c.cookedInside = K(1, .97f, .9f); c.brown = 1.6f; c.cookSeconds = 9; c.sound = C.Sound.Soft; });
        AssetDatabase.SaveAssets();
    }
    static Texture2D First(string dir, string has) { foreach (var g in AssetDatabase.FindAssets("t:Texture2D " + has, new[] { dir })) { var p = AssetDatabase.GUIDToAssetPath(g); if (Path.GetFileName(p).Contains(has)) return T(p); } return null; }
    public static List<C> All() { var l = new List<C>(); foreach (var g in AssetDatabase.FindAssets("t:CookLabCard", new[] { "Assets/CookingLab" })) l.Add(AssetDatabase.LoadAssetAtPath<C>(AssetDatabase.GUIDToAssetPath(g))); return l; }
    [MenuItem("Cooking Lab/Bake every food")]
    public static void BakeAll() => Debug.Log(BakeSome(""));
    public static string BakeSome(string only)
    {
        var sb = new StringBuilder(); var l = only.Split(','); foreach (var c in All()) { if (only != "" && System.Array.IndexOf(l, c.name) < 0) continue; try { sb.AppendLine(CookLabBaker.Bake(c)); } catch (System.Exception e) { sb.AppendLine(c.name + " FAILED " + e); } } AssetDatabase.SaveAssets(); return sb.ToString();
    }
}

// Pictures of the foods whole, sliced and diced, for looking at them critically.
public static class CookLabSheet
{
    const int N = 64;
    // where each piece of a food lies: whole pieces in a row (dice false) or a loose pile (dice true)
    public static void Lay(C c, bool dice, float cook, MaterialPropertyBlock b, int seed)
    {
        var p = new Vector4[N]; var r = new Vector4[N]; var d = new Vector4[N]; int n = c.centre.Length; var rnd = new System.Random(seed); float R() => (float)rnd.NextDouble();
        for (int i = 0; i < N; i++) { r[i] = new Vector4(0, 0, 0, 1); p[i] = Vector4.zero; }
        bool loose = c.whole == null || c.split != C.Split.None && (dice || c.falls); int nx = c.planeX.Length + 1;
        if (!dice && !loose)
        {
            float gap = .006f; for (int i = 0; i < n; i++) { if (c.kind[i] != 0 && c.kind[i] != 4) continue; var m = c.centre[i]; float off = (c.ix[i] - (nx - 1) * .5f) * gap; p[i] = new Vector4(m.x + off, m.y + c.bodyHalf.y, m.z, 1); d[i] = new Vector4(3, 0, 0, 0); }
        }
        else
        {
            const int G = 30; const float S = .22f; var h = new float[G, G]; var order = new List<int>(); for (int i = 0; i < n; i++) if (loose ? c.kind[i] == 1 : c.kind[i] == 0) order.Add(i); if (c.shape == C.Shape.Egg) { order.Clear(); for (int i = 0; i < n; i++) if (c.kind[i] == 3) order.Add(i); }
            var key = new float[n]; float vol = 0; for (int i = 0; i < n; i++) key[i] = c.half[i].x * c.half[i].y * c.half[i].z * (.5f + R()); order.Sort((x, y) => key[y].CompareTo(key[x])); foreach (int i in order) vol += 8 * c.half[i].x * c.half[i].y * c.half[i].z; float rad = Mathf.Pow(vol, 1 / 3f) * .62f;
            foreach (int i in order)
            {
                float best = 1e9f; Vector3 bp = Vector3.zero; Quaternion bq = Quaternion.identity; Vector3 e = c.half[i];
                for (int t = 0; t < 8; t++)
                {
                    float a = R() * 6.283f, q = Mathf.Sqrt(R()) * rad; var at = new Vector3(Mathf.Cos(a) * q, 0, Mathf.Sin(a) * q); Quaternion o = Quaternion.Euler(0, R() * 360, 0) * (e.x < e.y * .8f ? Quaternion.Euler(0, 0, 90) : e.z < e.y * .8f ? Quaternion.Euler(90, 0, 0) : Quaternion.identity) * Quaternion.Euler((R() - .5f) * 24, 0, (R() - .5f) * 24);
                    Vector3 X = o * new Vector3(e.x, 0, 0), Y = o * new Vector3(0, e.y, 0), Z = o * new Vector3(0, 0, e.z); float hx = Mathf.Abs(X.x) + Mathf.Abs(Y.x) + Mathf.Abs(Z.x), hy = Mathf.Abs(X.y) + Mathf.Abs(Y.y) + Mathf.Abs(Z.y), hz = Mathf.Abs(X.z) + Mathf.Abs(Y.z) + Mathf.Abs(Z.z);
                    float top = 0; for (int gz = 0; gz < G; gz++) for (int gx = 0; gx < G; gx++) { float wx = (gx + .5f) / G * S - S / 2 - at.x, wz = (gz + .5f) / G * S - S / 2 - at.z; if (Mathf.Abs(wx) < hx * .62f && Mathf.Abs(wz) < hz * .62f) top = Mathf.Max(top, h[gx, gz]); }
                    if (top + q * .3f < best) { best = top + q * .3f; at.y = top + hy * .92f; bp = at; bq = o; }
                }
                { Vector3 X = bq * new Vector3(e.x, 0, 0), Z = bq * new Vector3(0, 0, e.z), Y = bq * new Vector3(0, e.y, 0); float hx = Mathf.Abs(X.x) + Mathf.Abs(Y.x) + Mathf.Abs(Z.x), hy = Mathf.Abs(X.y) + Mathf.Abs(Y.y) + Mathf.Abs(Z.y), hz = Mathf.Abs(X.z) + Mathf.Abs(Y.z) + Mathf.Abs(Z.z); for (int gz = 0; gz < G; gz++) for (int gx = 0; gx < G; gx++) { float wx = (gx + .5f) / G * S - S / 2 - bp.x, wz = (gz + .5f) / G * S - S / 2 - bp.z; if (Mathf.Abs(wx) < hx * .8f && Mathf.Abs(wz) < hz * .8f) h[gx, gz] = Mathf.Max(h[gx, gz], bp.y + hy * .55f); } }
                p[i] = new Vector4(bp.x, bp.y, bp.z, 1); r[i] = new Vector4(bq.x, bq.y, bq.z, bq.w); d[i] = new Vector4(63, 0, (R() - .5f) * .3f * Mathf.Min(1, cook), Mathf.Clamp01(.45f - bp.y * 14));
            }
        }
        b.SetVectorArray("_PA", p); b.SetVectorArray("_RA", r); b.SetVectorArray("_PB", p); b.SetVectorArray("_RB", r); b.SetVectorArray("_CD", d); b.SetFloat("_Posed", 1); b.SetVector("_Move", new Vector4(-50, .1f, 0, 0)); b.SetVector("_Toss", new Vector4(-100, 0, 0, 0)); b.SetVector("_Push", new Vector4(0, -100, 0, .03f));
    }
    static readonly List<Object> junk = new List<Object>();
    static GameObject Obj(Mesh m, Material mt, Vector3 at, MaterialPropertyBlock b) { var g = new GameObject("sheet") { hideFlags = HideFlags.HideAndDontSave }; g.transform.position = at; g.AddComponent<MeshFilter>().sharedMesh = m; var r = g.AddComponent<MeshRenderer>(); r.sharedMaterial = mt; if (b != null) r.SetPropertyBlock(b); junk.Add(g); return g; }
    public static string Shoot(string names, string path, float cook, int w = 1500, float zoom = 1)
    {
        var l = new List<C>(); foreach (var s in names.Split(',')) { var c = AssetDatabase.LoadAssetAtPath<C>(CookLabBaker.Dir + "Foods/" + s + ".asset"); if (c != null && c.cells != null) l.Add(c); } float row = .19f;
        try
        {
            var board = new Material(Shader.Find("Standard")); board.color = new Color(.36f, .27f, .19f); board.SetFloat("_Glossiness", .2f); junk.Add(board); var cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx"); var fl = Obj(cube, board, new Vector3(0, -.501f, 0), null); fl.transform.localScale = new Vector3(6, 1, 6);
            for (int i = 0; i < l.Count; i++)
            {
                var c = l[i]; float z = -i * row; var wb = new MaterialPropertyBlock(); wb.SetFloat("_Cook", cook); if (c.whole != null) Obj(c.whole, c.material, new Vector3(-.22f, c.bodyHalf.y, z), wb);
                for (int k = 0; k < 2; k++) { var b = new MaterialPropertyBlock(); Lay(c, k == 1, cook, b, 5); b.SetFloat("_Cook", cook); Obj(c.cells, c.material, new Vector3(k == 0 ? 0 : .24f, 0, z), b); }
            }
            var lg = new GameObject("sun") { hideFlags = HideFlags.HideAndDontSave }; junk.Add(lg); var li = lg.AddComponent<Light>(); li.type = LightType.Directional; li.intensity = .9f; li.color = new Color(1, .95f, .86f); li.shadows = LightShadows.Soft; li.shadowStrength = .8f; lg.transform.rotation = Quaternion.Euler(48, -38, 0);
            var cg = new GameObject("cam") { hideFlags = HideFlags.HideAndDontSave }; junk.Add(cg); var cam = cg.AddComponent<Camera>(); cam.enabled = false; cam.nearClipPlane = .01f; cam.farClipPlane = 10; cam.orthographic = true; float hgt = l.Count * row * .82f; cam.orthographicSize = hgt * .5f / zoom; int h = (int)(w * hgt / .72f); cam.aspect = (float)w / h;
            cam.transform.rotation = Quaternion.Euler(52, 0, 0); cam.transform.position = new Vector3(.01f, .02f, -(l.Count - 1) * row * .5f) - cam.transform.forward * 3;
            var was = QualitySettings.shadowDistance; QualitySettings.shadowDistance = 8; var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 }; junk.Add(rt); cam.targetTexture = rt; cam.Render(); QualitySettings.shadowDistance = was;
            var a = RenderTexture.active; RenderTexture.active = rt; var t = new Texture2D(w, h, TextureFormat.RGB24, false); junk.Add(t); t.ReadPixels(new Rect(0, 0, w, h), 0, 0); RenderTexture.active = a; File.WriteAllBytes(path, t.EncodeToJPG(90)); cam.targetTexture = null; return path + " " + w + "x" + h;
        }
        finally { foreach (var o in junk) if (o != null) Object.DestroyImmediate(o); junk.Clear(); }
    }
}
