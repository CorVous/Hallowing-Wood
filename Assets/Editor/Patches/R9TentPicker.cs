using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Colour rows on the supply board (ShackPicker): one row, a dot per colour (a Button each that only picks; a ring marks
// the chosen one), the "n left" and Take.
//  Cor 12-04: "Can you make it have a color selection instead of separate colors for each?" (the tents) and "sleeping
//  bags should also get color selection."
//  Sleeping bag  the six Bags_<colour> rows become "Item_Bags": Take spawns the chosen colour's pool, each colour keeps
//                its own "n left" (only the chosen one shows).
//  Tent          "Item_Tent", right after the bags. With the twenty kits (pools Tent_01..Tent_20) it is a group row:
//                Take spawns the first free kit and paints it the chosen colour, one "n left" for all twenty. Before
//                that (pools Tent_<Colour>) it works like the bag row.
// The rows after them move up to close the gaps and the list gets shorter. Idempotent (both rows are rebuilt in place);
// R9Tents runs it after its own rows. Does not save.
public static class R9TentPicker
{
    static readonly (string name, int hex)[] BagColours = {
        ("green", 0x5B7A2A), ("navy", 0x3A5A9A), ("red", 0xB8392C), ("mustard", 0xC89A2E), ("brown", 0x8A5A32), ("grey", 0x8A9096) };

    public static string Apply()
    {
        var log = new List<string>();
        var supply = GameObject.Find("BuildingsKit/Woodshed/Supply"); if (supply == null) return "[R9TentPicker] no Supply";
        var spawner = supply.transform.Find("Spawner")?.GetComponent<ShackSpawner>(); if (spawner == null) return "[R9TentPicker] no Supply/Spawner";
        var board = supply.transform.Find("Board"); if (board == null) return "[R9TentPicker] no Supply/Board";
        var content = board.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(t => t.name == "content");
        if (content == null) return "[R9TentPicker] no list content on the board";
        var pools = spawner.pools.ToList();
        int Idx(string n) => pools.FindIndex(p => p != null && p.name == n);

        var rows = content.Cast<Transform>().Select(t => (RectTransform)t).Where(t => t.name.StartsWith("Item_")).ToList();
        var order = rows.OrderBy(r => -r.anchoredPosition.y).ThenBy(r => r.anchoredPosition.x).ToList();
        bool IsTent(RectTransform r) => r.name == "Item_Tent" || r.name.StartsWith("Item_Tent_");
        bool IsBag(RectTransform r) => r.name == "Item_Bags" || r.name.StartsWith("Item_Bags_");
        if (order.Count == 0) return "[R9TentPicker] no rows on the board";
        float w = order[0].sizeDelta.x, h = order[0].sizeDelta.y;
        const float stepY = 86;   // R9OneBoard's grid: two columns, 86 px a line
        float colX = rows.Max(r => r.anchoredPosition.x);
        int firstBag = order.FindIndex(IsBag);
        var rest = order.Where(r => !IsTent(r) && !IsBag(r)).ToList();
        int at = firstBag >= 0 ? order.Take(firstBag).Count(r => !IsTent(r) && !IsBag(r)) : rest.Count;
        foreach (var r in order.Where(r => IsTent(r) || IsBag(r))) Object.DestroyImmediate(r.gameObject);   // their texts leave the spawner's counts below

        var sc = (spawner.counts ?? new Text[0]).ToList(); while (sc.Count < pools.Count) sc.Add(null);
        var pickers = new List<ShackPicker>();
        var made = new List<RectTransform>();

        // ---- sleeping bags
        var bagIdx = BagColours.Select(c => Idx("Bags_" + c.name)).ToArray();
        if (bagIdx.All(i => i >= 0))
        {
            var (row, pk) = Row(content, "Item_Bags", "Sleeping bag", "By the wall", w, h, BagColours.Select(c => (c.name, R9Tents.Hex(c.hex))).ToArray(), spawner, bagIdx, false, sc);
            made.Add(row); log.Add($"Item_Bags: {bagIdx.Length} colours, pools {string.Join(",", bagIdx)}");
        }
        else log.Add("WARNING sleeping bag pools missing: " + string.Join(", ", BagColours.Where((c, k) => bagIdx[k] < 0).Select(c => c.name)));

        // ---- tents: twenty interchangeable kits (group) or one pool per colour
        var tc = R9Tents.Colours.Select(c => (c.name, R9Tents.Hex(c.hex))).ToArray();
        var twenty = Enumerable.Range(1, 99).Select(n => Idx($"Tent_{n:00}")).TakeWhile(i => i >= 0).ToArray();
        if (twenty.Length > 0)
        {
            var (row, pk) = Row(content, "Item_Tent", "Tent", "Outside", w, h, tc, spawner, twenty, true, sc);
            pickers.Add(pk); made.Add(row); log.Add($"Item_Tent: group of {twenty.Length} kits, {tc.Length} colours");
        }
        else
        {
            var per = R9Tents.Colours.Select(c => Idx("Tent_" + c.name)).ToArray();
            if (per.All(i => i >= 0)) { var (row, pk) = Row(content, "Item_Tent", "Tent", "Outside", w, h, tc, spawner, per, false, sc); made.Add(row); log.Add($"Item_Tent: one pool per colour {string.Join(",", per)}"); }
            else log.Add("WARNING no tent pools");
        }

        spawner.counts = sc.Take(pools.Count).ToArray();
        // r34: keep the other group rows' pickers (R9FloatColours' Inner tube / Pool noodle rows); the old tent row's
        // picker was destroyed above, so it reads null and drops out
        foreach (var other in spawner.pickers ?? new ShackPicker[0]) if (other != null && !pickers.Contains(other)) pickers.Add(other);
        spawner.pickers = pickers.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(spawner); EditorUtility.SetDirty(spawner);

        // the new order, in groups under headings (Cor 12-04: "make the list a little easier to sort through ... add
        // headings and sorting groupings"): each group starts on its own line with a full-width heading, its rows in two
        // columns under it; inside a group the rows keep the order they had
        rest.InsertRange(Mathf.Min(at, rest.Count), made);
        foreach (var old in content.Cast<Transform>().Where(t => t.name.StartsWith("Heading_")).ToList()) Object.DestroyImmediate(old.gameObject);
        int moved = 0; float y = 0f; const float headH = 46f;
        var groups = rest.GroupBy(r => Group(r.name)).OrderBy(g => System.Array.IndexOf(Groups, g.Key) < 0 ? 99 : System.Array.IndexOf(Groups, g.Key)).ToList();
        foreach (var g in groups)
        {
            var hd = CampUI.Label(content, "Heading_" + g.Key, 6, y + 6, colX * 2, headH - 10, g.Key, 24, CampUI.Ink, true);
            hd.raycastTarget = false;
            y += headH;
            var list = g.ToList();
            for (int j = 0; j < list.Count; j++)
            {
                var sPos = new Vector2((j % 2) * colX, -(y + (j / 2) * stepY));
                if (list[j].anchoredPosition != sPos) { list[j].anchoredPosition = sPos; EditorUtility.SetDirty(list[j]); moved++; }
            }
            y += ((list.Count + 1) / 2) * stepY + 8f;
        }
        var view = (RectTransform)content.parent;
        float contentH = Mathf.Max(view.rect.height, y);
        content.sizeDelta = new Vector2(content.sizeDelta.x, contentH);
        var sr = board.GetComponentInChildren<ScrollRect>(true);
        if (sr != null && sr.verticalScrollbar != null) { sr.verticalScrollbar.size = Mathf.Clamp01(view.rect.height / contentH); EditorUtility.SetDirty(sr.verticalScrollbar); }
        EditorUtility.SetDirty(content);
        log.Add($"{groups.Count} groups: " + string.Join(", ", groups.Select(g => g.Key + " " + g.Count())));

        EditorSceneManager.MarkSceneDirty(supply.scene);
        log.Add($"{moved} rows moved; list {rest.Count} rows, {contentH:F0} px");
        return "[R9TentPicker] " + string.Join("\n  ", log);
    }

    // the board's groups, in order, and which group a row (by its pool name) is in
    static readonly string[] Groups = { "Lights", "Camp gear", "Fire", "Cooking", "Food", "Music", "Other" };
    static string Group(string row)
    {
        string n = row.StartsWith("Item_") ? row.Substring(5) : row;
        if (n == "HurricaneLanterns" || n == "WoodenLanterns" || n == "Flashlights") return "Lights";
        if (n.StartsWith("Bags") || n.StartsWith("Tent") || n == "Mugs" || n == "TrashBags" || n == "InnerTubes" || n == "PoolNoodles" || n == "CabinKeys") return "Camp gear";
        if (n == "FireStarters" || n == "Matchbox" || n == "Lighter" || n == "Flint" || n == "FireSteel" || n == "KitchenRoll" || n == "Bucket" || n == "FireRocks" || n == "Axe" || n == "Firewood" || n == "RoastSticks") return "Fire";   // r33: firewood; r36: roasting sticks
        if (n == "Skillet" || n == "CookingPot" || n == "RiceCooker" || n == "RiceSpoon" || n == "Bowls" || n == "Knife" || n == "CuttingBoard" || n == "Plate" || n == "ChickenTray" || n == "Forks" || n == "EatSpoons") return "Cooking";   // r33: R9Utensils' rows
        if (n == "CupNoodles" || n == "Potatoes" || n == "Tomatoes" || n == "Corn" || n == "Mushrooms" || n == "Lettuce" || n == "Bread" || n == "BurgerPatties" || n == "Eggs" || n == "Chicken" || n == "SardineTins" || n == "Sauces" || n == "MallowBags") return "Food";   // r36: marshmallow bags
        if (n == "Boomboxes" || n.StartsWith("Tape_")) return "Music";
        return "Other";
    }

    static (RectTransform, ShackPicker) Row(RectTransform content, string name, string label, string sub, float w, float h,
                                            (string name, Color col)[] colours, ShackSpawner spawner, int[] idx, bool group, List<Text> sc)
    {
        var b = CampUI.RowButton(content, name, 0, 0, w, h, CampUI.Row, CampUI.RowHover, CampUI.RowPress, 14);
        var row = (RectTransform)b.transform;
        var l = CampUI.Label(row, "label", 20, 6, 162, 38, label, 25, CampUI.Ink, true);
        l.resizeTextForBestFit = true; l.resizeTextMinSize = 15; l.resizeTextMaxSize = 25;
        CampUI.Label(row, "sub", 20, 44, 162, 28, sub, 17, CampUI.Muted, false);
        var picker = b.gameObject.AddUdonSharpComponent<ShackPicker>();
        var backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(picker);
        UnityEventTools.AddStringPersistentListener(b.onClick, backing.SendCustomEvent, "_Click");

        // the dots between the label and the count: 6 fit at 34 px, 5 at 40
        int n = colours.Length;
        float dot = n > 5 ? 32 : 38, gap = n > 5 ? 9 : 11, x0 = 190;
        var rings = new GameObject[n]; var counts = new GameObject[n];
        for (int k = 0; k < n; k++)
        {
            float x = x0 + k * (dot + gap), y = (h - dot) / 2;
            rings[k] = CampUI.Rounded(row, "ring_" + colours[k].name, x - 4, y - 4, dot + 8, dot + 8, CampUI.Ink, (dot + 8) / 2).gameObject;
            var im = CampUI.Rounded(row, "dot_" + colours[k].name, x, y, dot, dot, Color.white, dot / 2, true);
            var db = im.gameObject.AddComponent<Button>();
            db.targetGraphic = im; db.transition = Selectable.Transition.ColorTint;
            var col = colours[k].col;
            var cb = db.colors; cb.normalColor = col; cb.highlightedColor = Color.Lerp(col, Color.white, 0.25f); cb.pressedColor = Color.Lerp(col, Color.white, 0.45f);
            cb.selectedColor = col; cb.disabledColor = col; cb.colorMultiplier = 1f; cb.fadeDuration = 0.08f; db.colors = cb;
            db.navigation = new Navigation { mode = Navigation.Mode.None };
            UnityEventTools.AddStringPersistentListener(db.onClick, backing.SendCustomEvent, "_Pick" + k);
            if (!group)
            {
                var t = CampUI.Label(row, "count_" + colours[k].name, w - 200, 0, 88, h, "", 18, CampUI.Muted, false, TextAnchor.MiddleRight);
                counts[k] = t.gameObject; sc[idx[k]] = t;
            }
        }
        Text gc = null;
        if (group) { gc = CampUI.Label(row, "count", w - 200, 0, 88, h, idx.Length + " left", 18, CampUI.Muted, false, TextAnchor.MiddleRight); foreach (var i in idx) sc[i] = null; }
        var go = CampUI.Rounded(row, "go", w - 100, (h - 44) / 2, 88, 44, CampUI.Go, 22).transform;
        CampUI.Label(go, "text", 0, 0, 88, 44, "Take", 20, Color.white, true, TextAnchor.MiddleCenter);

        picker.spawner = spawner; picker.indices = idx; picker.rings = rings; picker.counts = group ? new GameObject[0] : counts;
        picker.chosen = 0; picker.group = group; picker.groupCount = gc;
        for (int k = 0; k < n; k++) { rings[k].SetActive(k == 0); if (counts[k] != null) counts[k].SetActive(k == 0); }
        UdonSharpEditorUtility.CopyProxyToUdon(picker); EditorUtility.SetDirty(picker);
        return (row, picker);
    }
}
