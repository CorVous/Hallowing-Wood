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

// r34 #2 (Cor 12-04 VR test: "you don't want to have there be a bunch of different color options for both the inner
// tube and the pool noodle?"). The supply board's Inner tube and Pool noodle rows become colour rows like the tent's:
// a dot per colour (picks, local), Take spawns the next free one of the 20 (ShackPicker group row over the one pool)
// and paints it the chosen colour through FloatTint (one synced byte per item; colour 0 is the look it has now).
//  - materials: Assets/Campsite/Props/FloatColours/tube_<colour>.mat (copies of Generated/ph_rubber, _Color set) and
//    noodle_<colour>.mat (copies of Generated/ph_noodle). ph_rubber itself (shared with the wagon wheels) is untouched.
//  - Woodshed/Supply/CampKit/FloatTint: a FloatTint (U#, manual sync) listing the 40 pool items, their renderers (every
//    renderer under an item wearing the original or a colour material: the tube's "tube", the noodle's four rigs) and
//    the materials. Every item is reset to colour 0 here.
//  - the rows Item_InnerTubes and Item_PoolNoodles are rebuilt in place (same name, place, label, second line), now
//    ShackPicker group rows with tint = FloatTint; the spawner's "n left" for those two pools moves to the picker.
// Run after R9NoodleRig (it lists the noodle rigs' renderers) and after any board rebuild (R9OneBoard) and R9TentPicker;
// then R9FloatSpot, R9BoardTheme, R9BoardFog. Idempotent. Does not save.
public static class R9FloatColours
{
    public static readonly (string name, int hex)[] TubeColours = {
        ("black", 0x3A3A3E), ("red", 0xE53935), ("yellow", 0xFFC928), ("blue", 0x1E88E5), ("pink", 0xFF5FA2), ("teal", 0x1FC7B6) };
    public static readonly (string name, int hex)[] NoodleColours = {
        ("lime", 0x6BF22E), ("pink", 0xFF4FA0), ("orange", 0xFF8A1E), ("blue", 0x2E8BFF), ("yellow", 0xFFE030), ("purple", 0x9B59F0) };
    const string MatDir = "Assets/Campsite/Props/FloatColours";
    const string RubberPath = "Assets/Campsite/Generated/ph_rubber.mat", NoodlePath = "Assets/Campsite/Generated/ph_noodle.mat";

    [MenuItem("Campsite/Patches/R9FloatColours (tube + noodle colour rows)")]
    static void Menu() => Debug.Log(Apply());

    public static string Apply()
    {
        var log = new List<string>();
        var supply = GameObject.Find("BuildingsKit/Woodshed/Supply"); if (supply == null) return "[R9FloatColours] no Supply";
        var spawner = supply.transform.Find("Spawner")?.GetComponent<ShackSpawner>(); if (spawner == null) return "[R9FloatColours] no Supply/Spawner";
        var kit = supply.transform.Find("CampKit"); if (kit == null) return "[R9FloatColours] no Supply/CampKit";
        var board = supply.transform.Find("Board"); if (board == null) return "[R9FloatColours] no Supply/Board";
        var content = board.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(t => t.name == "content");
        if (content == null) return "[R9FloatColours] no list content on the board";
        var pools = spawner.pools.ToList();
        int tubeIdx = pools.FindIndex(p => p != null && p.name == "InnerTubes"), noodleIdx = pools.FindIndex(p => p != null && p.name == "PoolNoodles");
        if (tubeIdx < 0 || noodleIdx < 0) return "[R9FloatColours] spawner has no InnerTubes / PoolNoodles pool (run R9FloatPool)";

        // ---- materials
        var rubber = AssetDatabase.LoadAssetAtPath<Material>(RubberPath); var noodle = AssetDatabase.LoadAssetAtPath<Material>(NoodlePath);
        if (rubber == null || noodle == null) return "[R9FloatColours] missing " + (rubber == null ? RubberPath : NoodlePath);
        if (!AssetDatabase.IsValidFolder(MatDir)) AssetDatabase.CreateFolder("Assets/Campsite/Props", "FloatColours");
        var tubeMats = Mats(rubber, "tube", TubeColours);
        var noodleMats = Mats(noodle, "noodle", NoodleColours);
        log.Add($"materials: tube {string.Join(", ", TubeColours.Select(c => c.name))}; noodle {string.Join(", ", NoodleColours.Select(c => c.name))} (colour 0 = the original material)");

        // ---- FloatTint
        var tg = kit.Find("FloatTint"); if (tg == null) { tg = new GameObject("FloatTint").transform; tg.SetParent(kit, false); }
        var tint = tg.GetComponent<FloatTint>(); bool addedT = tint == null;
        if (addedT) tint = tg.gameObject.AddUdonSharpComponent<FloatTint>();
        var items = new List<GameObject>(); var kind = new List<int>(); var rends = new List<Renderer>(); var rendItem = new List<int>();
        int noRend = 0;
        foreach (var (pi, k, mats) in new[] { (tubeIdx, 0, tubeMats), (noodleIdx, 1, noodleMats) })
        {
            foreach (var g in spawner.pools[pi].Pool ?? new GameObject[0])
            {
                if (g == null) continue;
                int i = items.Count; items.Add(g); kind.Add(k);
                int had = 0;
                foreach (var r in g.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.sharedMaterial == null || !mats.Contains(r.sharedMaterial)) continue;
                    if (r.sharedMaterial != mats[0]) { r.sharedMaterial = mats[0]; EditorUtility.SetDirty(r); }
                    rends.Add(r); rendItem.Add(i); had++;
                }
                if (had == 0) { noRend++; log.Add("WARNING " + g.name + ": no renderer wearing the " + (k == 0 ? "rubber" : "noodle") + " material"); }
            }
        }
        tint.items = items.ToArray(); tint.kind = kind.ToArray(); tint.rends = rends.ToArray(); tint.rendItem = rendItem.ToArray();
        tint.tubeMats = tubeMats; tint.noodleMats = noodleMats; tint.colour = new byte[items.Count];
        UdonSharpEditorUtility.CopyProxyToUdon(tint); EditorUtility.SetDirty(tint);
        log.Add($"FloatTint {(addedT ? "added" : "re-wired")}: {kind.Count(x => x == 0)} inner tubes, {kind.Count(x => x == 1)} pool noodles, {rends.Count} renderers");

        // ---- the two rows
        var sc = (spawner.counts ?? new Text[0]).ToList(); while (sc.Count < pools.Count) sc.Add(null);
        var made = new List<ShackPicker>();
        foreach (var (rowName, pi, label, cols) in new[] { ("Item_InnerTubes", tubeIdx, "Inner tube", TubeColours), ("Item_PoolNoodles", noodleIdx, "Pool noodle", NoodleColours) })
        {
            var old = content.Cast<Transform>().Select(t => (RectTransform)t).FirstOrDefault(t => t.name == rowName);
            if (old == null) { log.Add("WARNING no row " + rowName + " on the board (run R9OneBoard first)"); continue; }
            var pos = old.anchoredPosition; float w = old.sizeDelta.x, h = old.sizeDelta.y; int sib = old.GetSiblingIndex();
            string lab = old.Find("label")?.GetComponent<Text>()?.text; if (string.IsNullOrEmpty(lab)) lab = label;
            string sub = old.Find("sub")?.GetComponent<Text>()?.text; if (string.IsNullOrEmpty(sub)) sub = "Just outside the door";
            var oldPicker = old.GetComponent<ShackPicker>();
            Object.DestroyImmediate(old.gameObject);
            var (row, pk) = Row(content, rowName, lab, sub, w, h, cols.Select(c => (c.name, Hex(c.hex))).ToArray(), spawner, new[] { pi }, tint);
            row.anchoredPosition = pos; row.SetSiblingIndex(sib);
            sc[pi] = null;
            made.Add(pk);
            log.Add($"{rowName}: {cols.Length} colours, group over pool {pi} ({spawner.pools[pi].Pool?.Length ?? 0} items), \"{lab}\" / \"{sub}\"{(oldPicker != null ? " (was a colour row already: rebuilt)" : "")}");
        }
        spawner.counts = sc.Take(pools.Count).ToArray();
        var pickers = (spawner.pickers ?? new ShackPicker[0]).Where(p => p != null && !made.Contains(p)).ToList();
        pickers.AddRange(made);
        spawner.pickers = pickers.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(spawner); EditorUtility.SetDirty(spawner);
        log.Add($"spawner: {spawner.pickers.Length} group rows ({string.Join(", ", spawner.pickers.Select(p => p.name))})");

        EditorSceneManager.MarkSceneDirty(supply.scene);
        return "[R9FloatColours] " + string.Join("\n  ", log);
    }

    static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);

    // colour 0 is the original material; the rest are copies with _Color set
    static Material[] Mats(Material src, string prefix, (string name, int hex)[] cols)
    {
        var mats = new Material[cols.Length];
        mats[0] = src;
        for (int k = 1; k < cols.Length; k++)
        {
            string path = $"{MatDir}/{prefix}_{cols[k].name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(src); AssetDatabase.CreateAsset(m, path); }
            else { m.shader = src.shader; m.CopyPropertiesFromMaterial(src); }
            m.name = $"{prefix}_{cols[k].name}";
            m.color = Hex(cols[k].hex);
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            mats[k] = m;
        }
        AssetDatabase.SaveAssets();
        return mats;
    }

    // as R9TentPicker.Row (group row): label, second line, a dot per colour (a Button each that sends _Pick<k>), the one
    // "n left", Take
    static (RectTransform, ShackPicker) Row(RectTransform content, string name, string label, string sub, float w, float h,
                                            (string name, Color col)[] colours, ShackSpawner spawner, int[] idx, FloatTint tint)
    {
        var b = CampUI.RowButton(content, name, 0, 0, w, h, CampUI.Row, CampUI.RowHover, CampUI.RowPress, 14);
        var row = (RectTransform)b.transform;
        var l = CampUI.Label(row, "label", 20, 6, 162, 38, label, 25, CampUI.Ink, true);
        l.resizeTextForBestFit = true; l.resizeTextMinSize = 15; l.resizeTextMaxSize = 25;
        CampUI.Label(row, "sub", 20, 44, 162, 28, sub, 17, CampUI.Muted, false);
        var picker = b.gameObject.AddUdonSharpComponent<ShackPicker>();
        var backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(picker);
        UnityEventTools.AddStringPersistentListener(b.onClick, backing.SendCustomEvent, "_Click");

        int n = colours.Length;
        float dot = n > 5 ? 32 : 38, gap = n > 5 ? 9 : 11, x0 = 190;
        var rings = new GameObject[n];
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
        }
        int left = 0; foreach (var i in idx) left += spawner.pools[i].Pool?.Count(g => g != null) ?? 0;   // all in the pool at the start
        var gc = CampUI.Label(row, "count", w - 200, 0, 88, h, left + " left", 18, CampUI.Muted, false, TextAnchor.MiddleRight);
        var go = CampUI.Rounded(row, "go", w - 100, (h - 44) / 2, 88, 44, CampUI.Go, 22).transform;
        CampUI.Label(go, "text", 0, 0, 88, 44, "Take", 20, Color.white, true, TextAnchor.MiddleCenter);

        picker.spawner = spawner; picker.indices = idx; picker.rings = rings; picker.counts = new GameObject[0];
        picker.chosen = 0; picker.group = true; picker.groupCount = gc; picker.tint = tint;
        for (int k = 0; k < n; k++) rings[k].SetActive(k == 0);
        UdonSharpEditorUtility.CopyProxyToUdon(picker); EditorUtility.SetDirty(picker);
        return (row, picker);
    }
}
