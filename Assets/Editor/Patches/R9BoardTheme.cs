using System.Collections.Generic;
using System.IO;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// Cor 12-04: "redesign all the Unity UI boards to fit the theme of the map." The boards were a flat dark app look
// (near-black cards, blue pills, white Lato); they become routed cedar park signs (CampUI's header has the look).
// Dress(canvas) restyles one built board IN PLACE: nothing is rebuilt, moved, renamed or rewired, so every button,
// Text reference, slider, ring, dot and count the runtime scripts hold stays the object it was. Apply() dresses every
// CampUI board in the open scene (supply shack, counselor, camp options, teleport boards and their maps, volume,
// credits, and any other canvas with a "bg" from CampUI); the chalkboard is left alone (it keeps its chalk and Lato).
//  Colours  every Image / Text / Button tint that still has a colour of the old flat palette gets its role's colour in
//           CampUI (table Was below; a retuned colour: add the retired value to Was and run again).
//  Type     Lato Bold -> National Park SemiBold, Lato Regular -> National Park Medium, a board's "title" -> Bold;
//           group headings ("Heading_*", credits "head") in sign yellow. A one-line label the new face makes too wide
//           for its box gets best fit (never under 3/4 size). Wrapped blocks stand about a tenth taller (the face's
//           lines are 1.33 em apart, Lato's 1.2); every box on the boards has the room.
//  Shapes   rows -> planks (radius 10), cards -> routed-out fields (12), Take / Go / Teleport / Return / Mute and the
//           switches -> enamel plates (10; switch 16 with an 11 knob), colour dots and slider knobs keep their circle
//           but get the plate's rim. Dividers 2 -> 3 mm.
//  Face     under a board's "bg": the wood tile (th_wood), the cream routed border line (th_border), and a fir beside
//           each "title" (th_mark; the title moves right by the mark's width once). Everything this patch adds is
//           named th_*, is not a raycast target and is rebuilt on every run.
//  Scripts  CampVolumeRow's six colours (mute pill, fill) are set from CampUI, so muting still reads.
//  Credits  the font line names National Park.
// Idempotent. Run it again after any patch that rebuilds or adds to a board (the builders make their rows from CampUI,
// so they come out in the palette and type; this adds the shapes and the face). Does not save the scene.
public static class R9BoardTheme
{
    public const string DefaultLog = "D:/VRChat Worlds/Campsite/mech/r31ui/R9BoardTheme_log.txt";
    const string Th = "th_";
    const float FaceRadius = 18, CardRadius = 12, RowRadius = 10, PlateRadius = 10, SwitchRadius = 16, SwitchKnobRadius = 11;
    const float WoodInset = 6, BorderInset = 7, BorderRadius = 12;
    const bool TitleMark = true;   // the fir beside each board's title

    // the flat palette the boards were built with (and any retired value of the new one) -> today's colour
    static readonly (int was, System.Func<Color> now)[] Was = {
        (0x12161A, () => CampUI.Bg), (0x1E252C, () => CampUI.Card), (0x252D35, () => CampUI.Row), (0x2F3943, () => CampUI.RowHover),
        (0x3A4652, () => CampUI.RowPress), (0x2C353E, () => CampUI.Divider), (0xF1F4F7, () => CampUI.Ink), (0x94A1AE, () => CampUI.Muted),
        (0x3A444E, () => CampUI.PillOff), (0x7381FF, () => CampUI.Night), (0x3FA2F7, () => CampUI.Rain), (0x2F7CF6, () => CampUI.Go),
        (0xF2B45A, () => CampUI.Accent),
    };

    static List<string> log;

    [MenuItem("Campsite/Patches/R9BoardTheme (routed cedar look on every board)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply() { return Apply(DefaultLog); }

    public static string Apply(string logPath)
    {
        log = new List<string>();
        // the pictures and fonts must be in first: without them the boards would only change colour
        var missing = new List<string>();
        if (CampUI.Ring() == null) missing.Add("Assets/Lights/Textures/ui_ring.png");
        if (CampUI.Tree() == null) missing.Add("Assets/Lights/Textures/ui_tree.png");
        if (CampUI.WoodTile() == null) missing.Add("Assets/Lights/Textures/ui_wood.png");
        CampUI.Plank(); CampUI.Recess(); CampUI.Plate();   // (their importers are set to Sprite on first use)
        foreach (var f in new[] { "ui_plank.png", "ui_recess.png", "ui_plate.png" })
            if (AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Lights/Textures/" + f) == null) missing.Add("Assets/Lights/Textures/" + f);
        foreach (var f in CampUI.SignFiles)
            if (AssetDatabase.LoadAssetAtPath<Font>("Assets/Lights/Fonts/" + f) == null) missing.Add("Assets/Lights/Fonts/" + f);
        if (missing.Count > 0) return Finish("[R9BoardTheme] nothing done, not in the project: " + string.Join(", ", missing), logPath);

        var scene = EditorSceneManager.GetActiveScene();
        int n = 0;
        foreach (var cv in Object.FindObjectsOfType<Canvas>(true).OrderBy(c => PathOf(c.transform)))
        {
            if (cv.renderMode != RenderMode.WorldSpace || cv.gameObject.scene != scene) continue;
            if (cv.transform.parent != null && cv.transform.parent.GetComponentInParent<Canvas>() != null) continue;   // a nested canvas: its root does it
            string why = Skip(cv);
            if (why != null) { log.Add($"skipped {PathOf(cv.transform)}: {why}"); continue; }
            log.Add(PathOf(cv.transform) + ": " + Dress((RectTransform)cv.transform));
            n++;
        }
        Credits();
        EditorSceneManager.MarkSceneDirty(scene);
        return Finish($"[R9BoardTheme] {n} boards dressed\n  " + string.Join("\n  ", log), logPath);
    }

    static string Skip(Canvas cv)
    {
        if (cv.GetComponentInChildren<InputField>(true) != null) return "the chalkboard keeps its chalk look";
        var round = CampUI.Round();
        bool ours = cv.GetComponentsInChildren<Image>(true).Any(im => im.sprite != null && (im.sprite == round || IsShape(im.sprite)));
        return ours ? null : "not a CampUI board (no CampUI shape on it)";
    }

    static bool IsShape(Sprite s) => s != null && (s == CampUI.Round() || s == CampUI.Plank() || s == CampUI.Recess() || s == CampUI.Plate());

    // ================================================================================================================
    // one board
    // ================================================================================================================
    public static string Dress(RectTransform ui)
    {
        int colours = 0, fonts = 0, shapes = 0, fitted = 0, marks = 0;
        var layer = ui.gameObject.layer;

        // ---- what an earlier run added: titles that already made room for their mark, then the th_ objects go
        var shifted = new HashSet<Transform>();
        foreach (var t in ui.GetComponentsInChildren<Text>(true))
            if (t.name == "title" && t.transform.parent.Find(Th + "mark") != null) shifted.Add(t.transform);
        foreach (var t in ui.GetComponentsInChildren<Transform>(true).Where(t => t != null && t.name.StartsWith(Th)).ToList())
            if (t != null) Object.DestroyImmediate(t.gameObject);

        // ---- colours: the old palette's values to today's, alpha kept
        foreach (var g in ui.GetComponentsInChildren<Graphic>(true))
        {
            var c = g.color;
            if (Swap(ref c)) { g.color = c; EditorUtility.SetDirty(g); colours++; }
        }
        foreach (var s in ui.GetComponentsInChildren<Selectable>(true))
        {
            var cb = s.colors; bool ch = false;
            var a = cb.normalColor; ch |= Swap(ref a); cb.normalColor = a;
            a = cb.highlightedColor; ch |= Swap(ref a); cb.highlightedColor = a;
            a = cb.pressedColor; ch |= Swap(ref a); cb.pressedColor = a;
            a = cb.selectedColor; ch |= Swap(ref a); cb.selectedColor = a;
            a = cb.disabledColor; ch |= Swap(ref a); cb.disabledColor = a;
            // a row that only showed on hover (card-coloured at rest: Night, Rain, Put everything back) is a plank like the others
            if (s is Button && s.targetGraphic is Image && Same(cb.normalColor, CampUI.Card) && Same(cb.highlightedColor, CampUI.RowHover))
            { cb.normalColor = cb.selectedColor = cb.disabledColor = CampUI.Row; ch = true; }
            // the sliders' hover / press tint was a cold blue-white
            if (s is Slider) { var h = new Color(1f, 0.94f, 0.80f); var p = new Color(1f, 0.85f, 0.62f); if (cb.highlightedColor != h || cb.pressedColor != p) { cb.highlightedColor = h; cb.pressedColor = p; ch = true; } }
            if (ch) { s.colors = cb; EditorUtility.SetDirty(s); colours++; }
        }

        bool isMap = ui.name == "Map";
        foreach (var im in ui.GetComponentsInChildren<Image>(true))
        {
            string n = im.name; var c0 = im.color; Color c = c0;
            if (n == "knob") c = CampUI.Knob;
            else if (n == "here_ring") c = CampUI.Ink;
            else if (isMap && n.StartsWith("dot_") && Same(c0, CampUI.Go)) c = CampUI.Ink;   // green dots would sink into the forest: cream, "here" stays yellow
            if (c != c0) { im.color = c; EditorUtility.SetDirty(im); colours++; }
        }

        // ---- type
        foreach (var t in ui.GetComponentsInChildren<Text>(true))
        {
            string file = t.font != null ? Path.GetFileName(AssetDatabase.GetAssetPath(t.font)) : "";
            bool lato = file.StartsWith("Lato"), sign = file.StartsWith("NationalPark");
            if (lato || sign)
            {
                int weight = t.name == "title" ? 2 : (file.Contains("Bold") ? 1 : 0);
                var f = CampUI.Sign(weight);
                if (t.font != f)
                {
                    t.font = f; fonts++;
                    EditorUtility.SetDirty(t);
                }
            }
            // lettering on the plates, headings, the credits' bright words
            var c = t.color; var parent = t.transform.parent != null ? t.transform.parent.GetComponent<Image>() : null;
            if (parent != null && (parent.name == "go" || parent.name == "mute") && t.name == "text")
                c = Same(parent.color, CampUI.Accent) ? CampUI.OnAccent : (Same(parent.color, CampUI.Go) ? CampUI.OnGo : CampUI.Ink);
            else if (t.name.StartsWith("Heading_") || t.name == "head") c = CampUI.Heading;
            else if (Same(c, Color.white)) c = new Color(CampUI.Ink.r, CampUI.Ink.g, CampUI.Ink.b, c.a);
            if (c != t.color) { t.color = c; EditorUtility.SetDirty(t); colours++; }
            if (t.supportRichText && t.text != null && t.text.IndexOf("#F1F4F7", System.StringComparison.OrdinalIgnoreCase) >= 0)
            { t.text = System.Text.RegularExpressions.Regex.Replace(t.text, "#F1F4F7", CampUI.HexOf(CampUI.Ink), System.Text.RegularExpressions.RegexOptions.IgnoreCase); EditorUtility.SetDirty(t); }
        }

        // ---- shapes
        foreach (var im in ui.GetComponentsInChildren<Image>(true))
        {
            if (!IsShape(im.sprite)) continue;
            string n = im.name; var rt = im.rectTransform; var btn = im.GetComponent<Button>();
            float r = CampUI.SpriteRadius / Mathf.Max(im.pixelsPerUnitMultiplier, 0.01f);
            Sprite sp = im.sprite; float rad = r;
            string pn = rt.parent != null ? rt.parent.name : "";
            if (n == "bg" && rt.parent == ui) { sp = CampUI.Round(); rad = FaceRadius; }
            else if (n == "go" || n == "mute") { sp = CampUI.Plate(); rad = PlateRadius; }
            else if (n.StartsWith("pill_")) { sp = CampUI.Plate(); rad = SwitchRadius; }
            else if (n == "knob") { sp = CampUI.Plate(); rad = pn.StartsWith("pill_") ? SwitchKnobRadius : r; }
            else if (n.StartsWith("dot_")) sp = CampUI.Plate();
            else if (n.StartsWith("ring_") || n == "here_ring" || n == "swatch" || n == "track" || n == "fill" || n == "handle" || n == "scrollbar") { }
            else if (btn != null && btn.targetGraphic == im && Same(btn.colors.normalColor, CampUI.Row)) { sp = CampUI.Plank(); rad = RowRadius; }
            else if (btn == null && Same(im.color, CampUI.Row)) { sp = CampUI.Plank(); rad = RowRadius; }
            else if (btn == null && Same(im.color, CampUI.Card)) { sp = CampUI.Recess(); rad = CardRadius; }
            float mult = CampUI.SpriteRadius / Mathf.Max(rad, 1f);
            if (im.sprite != sp || Mathf.Abs(im.pixelsPerUnitMultiplier - mult) > 1e-4f)
            { im.sprite = sp; im.type = Image.Type.Sliced; im.fillCenter = true; im.pixelsPerUnitMultiplier = mult; EditorUtility.SetDirty(im); shapes++; }
        }
        foreach (var im in ui.GetComponentsInChildren<Image>(true))
        {
            if (im.name != "divider") continue;
            var rt = im.rectTransform; var le = im.GetComponent<LayoutElement>();
            if (le != null) { if (le.minHeight < 3f) { le.minHeight = 3f; le.preferredHeight = 3f; EditorUtility.SetDirty(le); } }
            else if (rt.sizeDelta.y < 3f) { rt.sizeDelta = new Vector2(rt.sizeDelta.x, 3f); EditorUtility.SetDirty(rt); }
        }

        // ---- the face: wood under everything, the routed line, a fir by each title
        var bg = ui.Find("bg") as RectTransform;
        if (bg != null && bg.GetComponent<Image>() != null)
        {
            int at = bg.GetSiblingIndex() + 1;
            var wood = Stretch(ui, Th + "wood", WoodInset, layer);
            var wi = wood.gameObject.AddComponent<Image>(); wi.sprite = CampUI.WoodTile(); wi.type = Image.Type.Tiled;
            wi.pixelsPerUnitMultiplier = (CampUI.WoodTile() != null ? CampUI.WoodTile().rect.width : 512f) / CampUI.WoodTileMm; wi.color = CampUI.Wood; wi.raycastTarget = false;
            wood.SetSiblingIndex(at);
            var line = Stretch(ui, Th + "border", BorderInset, layer);
            var li = line.gameObject.AddComponent<Image>(); li.sprite = CampUI.Ring(); li.type = Image.Type.Sliced; li.fillCenter = true;
            li.pixelsPerUnitMultiplier = CampUI.SpriteRadius / BorderRadius; li.color = CampUI.Border; li.raycastTarget = false;
            line.SetSiblingIndex(at + 1);
        }
        if (TitleMark)
            foreach (var t in ui.GetComponentsInChildren<Text>(true))
            {
                if (t.name != "title" || t.transform.parent.GetComponent<LayoutGroup>() != null) continue;
                var rt = t.rectTransform; float h = rt.sizeDelta.y, d = Mathf.Round(Mathf.Min(h, t.fontSize * 1.5f) * 0.8f), step = d + 8f;
                if (!shifted.Contains(t.transform))
                {
                    rt.anchoredPosition += new Vector2(step, 0); rt.sizeDelta = new Vector2(Mathf.Max(rt.sizeDelta.x - step, 10f), h);
                    EditorUtility.SetDirty(rt);
                }
                var mk = new GameObject(Th + "mark", typeof(RectTransform)); mk.layer = layer;
                var mr = (RectTransform)mk.transform; mr.SetParent(rt.parent, false);
                mr.anchorMin = rt.anchorMin; mr.anchorMax = rt.anchorMax; mr.pivot = new Vector2(0, 1);
                // the title's top-left corner, whatever its pivot
                var tl = rt.anchoredPosition + new Vector2(-rt.pivot.x * rt.sizeDelta.x, (1f - rt.pivot.y) * h);
                mr.anchoredPosition = tl + new Vector2(-step, -(h - d) / 2f); mr.sizeDelta = new Vector2(d, d);
                var mi = mk.AddComponent<Image>(); mi.sprite = CampUI.Tree(); mi.preserveAspect = true; mi.color = CampUI.Accent; mi.raycastTarget = false;
                mr.SetSiblingIndex(rt.GetSiblingIndex());
                marks++;
            }

        // ---- a one-line label the new face made too wide for its box
        Canvas.ForceUpdateCanvases();
        foreach (var t in ui.GetComponentsInChildren<Text>(true))
        {
            if (t.resizeTextForBestFit || t.horizontalOverflow != HorizontalWrapMode.Wrap || string.IsNullOrEmpty(t.text) || t.font == null) continue;
            if (t.transform.parent.GetComponent<LayoutGroup>() != null) continue;
            var rect = t.rectTransform.rect; string n = t.name;
            bool oneLine = n == "label" || n == "name" || n == "title" || n == "percent" || n == "text" || n == "count" || n.StartsWith("Heading_") || n.StartsWith("name_")
                           || rect.height <= t.fontSize * 2.3f;
            if (rect.width < 1f || !oneLine || t.text.Contains("\n")) continue;   // else a block meant to wrap
            float need = t.preferredWidth;
            if (need <= rect.width + 0.5f) continue;
            t.resizeTextForBestFit = true; t.resizeTextMaxSize = t.fontSize; t.resizeTextMinSize = Mathf.Max(10, Mathf.RoundToInt(t.fontSize * 0.75f));
            EditorUtility.SetDirty(t); fitted++;
            log.Add($"  fitted \"{t.text}\" ({PathOf(t.transform)}): {need:F0} mm of text in {rect.width:F0} mm");
        }

        // ---- runtime colours: the volume rows repaint their mute pill and fill
        int vr = 0;
        foreach (var r in ui.GetComponentsInChildren<CampVolumeRow>(true))
        {
            UdonSharpEditorUtility.CopyUdonToProxy(r);
            r.onColor = CampUI.Go; r.offColor = CampUI.PillOff; r.mutedPill = CampUI.Accent; r.openPill = CampUI.PillOff; r.mutedInk = CampUI.OnAccent; r.openInk = CampUI.Ink;
            UdonSharpEditorUtility.CopyProxyToUdon(r); EditorUtility.SetDirty(r); vr++;
        }

        EditorUtility.SetDirty(ui.gameObject);
        return $"{colours} colours, {fonts} texts to National Park, {shapes} shapes, {marks} title mark(s)"
               + (fitted > 0 ? $", {fitted} label(s) fitted" : "") + (vr > 0 ? $", {vr} volume rows' colours" : "") + (bg == null ? ", no bg: no wood or border" : "");
    }

    // a child that fills its parent but for `inset` on every side
    static RectTransform Stretch(Transform parent, string name, float inset, int layer)
    {
        var go = new GameObject(name, typeof(RectTransform)); go.layer = layer;
        var rt = (RectTransform)go.transform; rt.SetParent(parent, false);
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = new Vector2(inset, inset); rt.offsetMax = new Vector2(-inset, -inset);
        return rt;
    }

    static bool Same(Color a, Color b) { Color32 x = a, y = b; return x.r == y.r && x.g == y.g && x.b == y.b; }

    static bool Swap(ref Color c)
    {
        Color32 k = c; int rgb = (k.r << 16) | (k.g << 8) | k.b;
        foreach (var (was, now) in Was)
            if (was == rgb) { var n = now(); c = new Color(n.r, n.g, n.b, c.a); return true; }
        return false;
    }

    // ================================================================================================================
    // the credits board's font line
    // ================================================================================================================
    static void Credits()
    {
        var root = Object.FindObjectsOfType<Transform>(true).FirstOrDefault(t => t.parent == null && t.name == CampCreditsBoard.Name);
        if (root == null) { log.Add("credits: no " + CampCreditsBoard.Name + " in the scene: font line not touched"); return; }
        const string old = "Lato and Caveat (SIL Open Font License)";
        foreach (var t in root.GetComponentsInChildren<Text>(true))
        {
            if (t.text == null || !t.text.Contains(old) || t.text.Contains("National Park")) continue;
            t.text = t.text.Replace(old, CampCreditsBoard.Font); EditorUtility.SetDirty(t);
            log.Add("credits: font line now \"" + CampCreditsBoard.Font + "\"");
            return;
        }
        bool has = root.GetComponentsInChildren<Text>(true).Any(t => t.text != null && t.text.Contains("National Park"));
        log.Add(has ? "credits: the font line already names National Park" : "credits: WARNING no font line found to add National Park to (add it by hand: " + CampCreditsBoard.Font + ")");
    }

    static string PathOf(Transform t) { var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }

    static string Finish(string s, string logPath)
    {
        Debug.Log(s);
        try { if (!string.IsNullOrEmpty(logPath)) { Directory.CreateDirectory(Path.GetDirectoryName(logPath)); File.WriteAllText(logPath, s.Replace("\n  ", "\n") + "\n"); } }
        catch (System.Exception e) { Debug.LogWarning("[R9BoardTheme] log file: " + e.Message); }
        return s;
    }
}
