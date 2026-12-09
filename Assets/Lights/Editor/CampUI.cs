using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// World-space Unity UI (uGUI) pieces for the camp boards: a canvas measured in millimetres (1 canvas unit = 1 mm,
// top-left origin for the helpers below), shapes from 9-sliced sprites that share one silhouette (Textures/ui_*.png,
// Tools~/ui_sprites.py) and plain UI Text (TextMesh Pro's Essentials were never imported).
// The look (Cor 12-04: "redesign all the Unity UI boards to fit the theme of the map") is a routed cedar park sign:
// a dark stained-cedar face (the road signs' own planks as a tile, with a cream routed border line), lighter planks
// for rows, routed-out fields for cards, enamelled metal plates for buttons and switches (forest green; sign yellow for
// the ones that ask twice), cream lettering in National Park (OFL, the typeface drawn from the routed signs of the US
// national parks). It is unlit, so the face stays dark and only the letters are bright: no glare at night.
// No eyebrow text (project rule): groups are carried by headings in sentence case. The builders only pick colours and
// shapes here; R9BoardTheme.Dress gives a built board its sprites, wood, border and title mark (and restyles the boards
// already in the scene in place). mech/r31ui/preview/mock.py draws preview pictures from the same numbers.
public static class CampUI
{
    const string TexDir = "Assets/Lights/Textures/";
    const string Tex = TexDir + "ui_round.png";
    const string FontDir = "Packages/com.vrchat.worlds/Runtime/Udon/Fonts/";
    const string SignFontDir = "Assets/Lights/Fonts/";
    // ui_round / ui_plank / ui_recess / ui_plate / ui_ring: 128 px, corner radius 56 px, 9-slice border 60 px (Tools~/ui_sprites.py)
    public const float SpriteRadius = 56f;
    const float SpriteBorder = 60f;
    public const float WoodTileMm = 640f;   // ui_wood.png (512 px, nine planks) shown this wide: planks about 70 mm

    // stained cedar, cream paint, enamel. Bg is the wood tile's own mean, so the face's rounded edge matches the tile.
    public static readonly Color Bg = Hex(0x47311F), Card = Hex(0x2F2116), Row = Hex(0x64472C), RowHover = Hex(0x7A5837), RowPress = Hex(0x93693F),
        Divider = Hex(0x7C5E3E), Ink = Hex(0xF4EAD5), Muted = Hex(0xD2C19E), PillOff = Hex(0x6A5A4A), Knob = Hex(0xF4EAD5),
        Night = Hex(0x4F64A8), Rain = Hex(0x2F8C9E), Go = Hex(0x3A7D47), Accent = Hex(0xE2A93B),
        OnGo = Hex(0xFBF5E6), OnAccent = Hex(0x2A1C10),   // lettering on a green plate, on a yellow plate
        Heading = Hex(0xE2A93B),                          // group headings: sign yellow, sentence case
        Border = Hex(0xF4EAD5, 0.5f),                     // the routed line round a board's face
        Wood = Hex(0xFFFFFF);                             // tint of the wood tile: lower it to dim every board's face at once

    public static Color Hex(int rgb, float a = 1f) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, a);
    public static string HexOf(Color c) { Color32 k = c; return "#" + k.r.ToString("X2") + k.g.ToString("X2") + k.b.ToString("X2"); }

    static readonly System.Collections.Generic.Dictionary<string, Sprite> sprites = new System.Collections.Generic.Dictionary<string, Sprite>();
    // a 9-sliced shape (border 60 px), a plain picture (border 0), or the repeating wood tile
    static Sprite Shape(string file, float border, bool tile = false)
    {
        if (sprites.TryGetValue(file, out var have) && have != null) return have;
        string path = TexDir + file;
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti != null)
        {
            var want = new Vector4(border, border, border, border);
            var st = new TextureImporterSettings(); ti.ReadTextureSettings(st);
            var wrap = tile ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            var filter = tile ? FilterMode.Trilinear : FilterMode.Bilinear;
            var comp = tile ? TextureImporterCompression.Compressed : TextureImporterCompression.Uncompressed;
            if (ti.textureType != TextureImporterType.Sprite || ti.spriteImportMode != SpriteImportMode.Single || ti.spriteBorder != want || ti.spritePixelsPerUnit != 100f
                || ti.mipmapEnabled != tile || ti.wrapMode != wrap || ti.filterMode != filter || ti.textureCompression != comp || st.spriteMeshType != SpriteMeshType.FullRect
                || (tile && ti.maxTextureSize != 512))
            {
                ti.textureType = TextureImporterType.Sprite; ti.spriteImportMode = SpriteImportMode.Single;
                ti.ReadTextureSettings(st); st.spriteMeshType = SpriteMeshType.FullRect; st.spriteBorder = want; st.spritePixelsPerUnit = 100f; ti.SetTextureSettings(st);
                ti.spriteBorder = want; ti.spritePixelsPerUnit = 100f;
                ti.mipmapEnabled = tile; ti.wrapMode = wrap; ti.filterMode = filter; ti.alphaIsTransparency = !tile; ti.sRGBTexture = true;
                ti.textureCompression = comp; if (tile) ti.maxTextureSize = 512;
                ti.SaveAndReimport();
            }
        }
        var s = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if (s == null) { Debug.LogWarning("[Lights] UI: no sprite at " + path); return null; }
        sprites[file] = s;
        return s;
    }

    public static Sprite Round()
    {
        var s = Shape("ui_round.png", SpriteBorder);
        if (s == null) Debug.LogWarning("[Lights] UI: no sprite at " + Tex + ": cards will be square");
        return s;
    }
    // the same silhouette, shaded: a raised plank (rows), a routed-out field (cards), an enamelled plate (buttons, switches, knobs),
    // the outline alone (a sign's routed border). Each falls back to the flat shape while its picture is not in the project.
    public static Sprite Plank() => Shape("ui_plank.png", SpriteBorder) ?? Round();
    public static Sprite Recess() => Shape("ui_recess.png", SpriteBorder) ?? Round();
    public static Sprite Plate() => Shape("ui_plate.png", SpriteBorder) ?? Round();
    public static Sprite Ring() => Shape("ui_ring.png", SpriteBorder);
    public static Sprite Tree() => Shape("ui_tree.png", 0f);             // the fir beside a board's title
    public static Sprite WoodTile() => Shape("ui_wood.png", 0f, true);   // Poly Haven dark_wooden_planks (CC0), toned to stained cedar

    // Lato (the VRChat SDK's font): the chalkboard's chalk, and the fallback while National Park is not in the project
    public static Font Lato(bool bold) => AssetDatabase.LoadAssetAtPath<Font>(FontDir + (bold ? "Lato-Bold.ttf" : "Lato-Regular.ttf"));
    // National Park (OFL, Assets/Lights/Fonts): 0 Medium (running text), 1 SemiBold (labels, buttons), 2 Bold (a board's title)
    public static readonly string[] SignFiles = { "NationalPark-Medium.ttf", "NationalPark-SemiBold.ttf", "NationalPark-Bold.ttf" };
    public static Font Sign(int weight)
    {
        var f = AssetDatabase.LoadAssetAtPath<Font>(SignFontDir + SignFiles[Mathf.Clamp(weight, 0, 2)]);
        return f != null ? f : Lato(weight > 0);
    }

    // a world-space canvas of w x h mm, centred on its transform; interactive ones get what VRChat's pointer needs
    public static RectTransform Canvas(Transform parent, string name, float w, float h, bool interactive)
    {
        var go = new GameObject(name, typeof(RectTransform)); go.layer = 0;   // Default: VRChat's laser does not click UI on the UI layer (5) unless its menu is open
        go.transform.SetParent(parent, false);
        var c = go.AddComponent<UnityEngine.Canvas>(); c.renderMode = RenderMode.WorldSpace;
        var cs = go.AddComponent<CanvasScaler>(); cs.dynamicPixelsPerUnit = 3f; cs.referencePixelsPerUnit = 100f;   // crisper glyphs in world space
        var rt = (RectTransform)go.transform; rt.sizeDelta = new Vector2(w, h); rt.localScale = Vector3.one * 0.001f;
        if (interactive)
        {
            go.AddComponent<GraphicRaycaster>();
            var bc = go.AddComponent<BoxCollider>(); bc.size = new Vector3(w, h, 4f); bc.center = new Vector3(0, 0, 2f);   // behind the face: what the laser hits
            go.AddComponent<VRC.SDK3.Components.VRCUiShape>();
        }
        return rt;
    }

    // a child rect at (x, y) from the parent's top-left, w x h
    public static RectTransform Box(Transform parent, string name, float x, float y, float w, float h)
    {
        var go = new GameObject(name, typeof(RectTransform)); go.layer = parent.gameObject.layer;
        var rt = (RectTransform)go.transform; rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0, 1); rt.pivot = new Vector2(0, 1);
        rt.anchoredPosition = new Vector2(x, -y); rt.sizeDelta = new Vector2(w, h);
        return rt;
    }

    public static Image Rounded(Transform parent, string name, float x, float y, float w, float h, Color c, float radius, bool raycast = false)
    {
        var rt = Box(parent, name, x, y, w, h);
        var im = rt.gameObject.AddComponent<Image>();
        im.sprite = Round(); im.type = Image.Type.Sliced; im.fillCenter = true;
        im.pixelsPerUnitMultiplier = SpriteRadius / Mathf.Max(radius, 1f);   // shown corner radius = 56 / multiplier
        im.color = c; im.raycastTarget = raycast;
        return im;
    }

    public static Image Rect(Transform parent, string name, float x, float y, float w, float h, Color c)
    {
        var im = Box(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
        im.color = c; im.raycastTarget = false;
        return im;
    }

    public static Text Label(Transform parent, string name, float x, float y, float w, float h, string s, int size, Color c, bool bold,
                             TextAnchor align = TextAnchor.MiddleLeft, float spacing = 1f, bool rich = false)
    {
        var t = Box(parent, name, x, y, w, h).gameObject.AddComponent<Text>();
        t.font = Sign(bold ? 1 : 0); t.fontSize = size; t.fontStyle = FontStyle.Normal; t.color = c; t.alignment = align;
        t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow;
        t.lineSpacing = spacing; t.supportRichText = rich; t.raycastTarget = false; t.text = s;
        return t;
    }

    // a clickable row: a plank whose colour tints on hover / press (no stuck "selected" look)
    public static Button RowButton(Transform parent, string name, float x, float y, float w, float h, Color normal, Color hover, Color press, float radius)
    {
        var im = Rounded(parent, name, x, y, w, h, Color.white, radius, true);
        im.sprite = Plank();
        var b = im.gameObject.AddComponent<Button>();
        b.targetGraphic = im; b.transition = Selectable.Transition.ColorTint;
        var cb = b.colors; cb.normalColor = normal; cb.highlightedColor = hover; cb.pressedColor = press; cb.selectedColor = normal;
        cb.disabledColor = normal; cb.colorMultiplier = 1f; cb.fadeDuration = 0.08f; b.colors = cb;
        b.navigation = new Navigation { mode = Navigation.Mode.None };
        return b;
    }
}
