using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// Round 31 (Cor's VR test 12-03: "The matchbox still does not have a red tip when it should have a red tip, and then
// turn black when it's used up"). Edits the open scene (Assets/Campsite/TestForestVRC.unity) and two material assets in
// place; idempotent; does not save the scene.
// Why the heads looked black: R6Fire (#32) made the red head material cf_k_match_head_red.mat by copying the strike
// strip's albedo onto it, and that albedo is rock035_albedo.jpg, a near-black rock scan (its average is about
// RGB 16, 26, 29 of 255). The shader (Campsite/Prop Fade) multiplies albedo by _Color, so red x near-black came out
// black; FireMatch's colour block (MaterialPropertyBlock _Color) had the same texture under it. The renderers, the
// colour values and the drawer matches' slots were all right.
// What it does:
//   cf_k_match_head_red.mat    no texture (plain white albedo under the red _Color), red 0.78 / 0.10 / 0.07, smoothness 0.3
//   cf_k_match_head_spent.mat  new: the same shader, charred black 0.05 / 0.045 / 0.04, smoothness 0.1
//   every FireMatch            (all of them, the hidden pool's copies and the dig boxes' too) head renderer -> red, and
//                              freshMat / spentMat set, so FireMatch swaps the shared material (fresh red, lit or spent
//                              black) instead of a colour block
//   every FireMatchbox.inBox   the drawer's drawn matches: their head slot (submesh 1) -> red
public static class R9MatchHeads
{
    const string Gen = "Assets/CampfireTent/Generated/";
    static readonly Color Red = new Color(0.78f, 0.1f, 0.07f), Black = new Color(0.05f, 0.045f, 0.04f);

    [MenuItem("Campsite/Patches/R9MatchHeads (red match heads, black when spent)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        var log = new List<string>();
        var sh = Shader.Find("Campsite/Prop Fade");
        if (sh == null) return "[R9MatchHeads] no shader Campsite/Prop Fade: nothing done";
        var red = Mat(Gen + "cf_k_match_head_red.mat", sh, Red, 0.3f);
        var black = Mat(Gen + "cf_k_match_head_spent.mat", sh, Black, 0.1f);
        AssetDatabase.SaveAssets();
        log.Add("materials: " + AssetDatabase.GetAssetPath(red) + " (no texture now), " + AssetDatabase.GetAssetPath(black));

        int nm = 0, nr = 0, none = 0;
        foreach (var m in Object.FindObjectsOfType<FireMatch>(true))
        {
            if (m.headRend == null) { none++; continue; }
            var mats = m.headRend.sharedMaterials;
            if (mats.Length == 0 || mats.Any(x => x != red))
            {   // every slot red (the head model has one; keep the count so no submesh goes undrawn)
                m.headRend.sharedMaterials = Enumerable.Repeat(red, Mathf.Max(1, mats.Length)).ToArray();
                EditorUtility.SetDirty(m.headRend); nr++;
            }
            m.freshHead = Red; m.spentHead = Black; m.freshMat = red; m.spentMat = black;
            UdonSharpEditorUtility.CopyProxyToUdon(m); EditorUtility.SetDirty(m);
            nm++;
        }
        log.Add($"{nm} matches wired (fresh red / spent black materials), {nr} head renderers switched to the red material" + (none > 0 ? $"; WARNING {none} match(es) without headRend" : ""));

        int nb = 0, nd = 0, nfix = 0;
        foreach (var box in Object.FindObjectsOfType<FireMatchbox>(true))
        {
            nb++;
            if (box.inBox == null) continue;
            foreach (var g in box.inBox)
            {
                if (g == null) continue;
                var r = g.GetComponent<MeshRenderer>(); if (r == null) continue;
                nd++;
                var mats = r.sharedMaterials;
                if (mats.Length < 2) { log.Add($"WARNING {g.name} in {box.name}: {mats.Length} material slot(s), expected stick + head"); continue; }
                if (mats[1] == red) continue;
                mats[1] = red; r.sharedMaterials = mats; EditorUtility.SetDirty(r); nfix++;
            }
        }
        log.Add($"{nb} matchboxes, {nd} drawn matches in their drawers ({nfix} head slots switched to the red material)");

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        string s = "[R9MatchHeads] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static Material Mat(string path, Shader sh, Color c, float gloss)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh;
        m.SetTexture("_MainTex", null);   // the shader's default is white: the colour is the head's colour
        m.SetTextureScale("_MainTex", Vector2.one); m.SetTextureOffset("_MainTex", Vector2.zero);
        if (m.HasProperty("_BumpMap")) m.SetTexture("_BumpMap", null);
        m.DisableKeyword("_NORMALMAP");
        m.SetColor("_Color", c);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }
}
