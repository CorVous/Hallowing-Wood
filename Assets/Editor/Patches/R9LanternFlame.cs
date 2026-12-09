using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Cor 12-03 r28: "make the wooden lantern need to be lit with a burning object". Finds every wooden CampLantern in the
// open scene (the WoodenLanterns pool, any TableLantern, anything of material kind 2/3, clones included), sets
// needsFlame + its FireManager, puts it out in the scene (a late joiner never sees one lit for no reason) and sets its
// held hint, then hands the whole list to the world FireManager (FireManager.lanterns), which lights them from a flame.
// Hurricane lanterns get needsFlame = false (Use toggles them, as before). The pier cabin's wall lanterns
// (R7CabinLanterns) are static decor with no CampLantern: untouched.
// Idempotent: re-run it after cloning pool lanterns (the list is rebuilt from the scene every time). Does not save.
public static class R9LanternFlame
{
    static void Pull(UdonSharpBehaviour b) { if (b != null) UdonSharpEditorUtility.CopyUdonToProxy(b); }
    static void Push(UdonSharpBehaviour b) { if (b == null) return; UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b); }

    static bool Wooden(CampLantern l)
    {
        string n = l.name;
        if (n.StartsWith("HurricaneLantern")) return false;
        if (n.StartsWith("WoodenLantern") || n.StartsWith("TableLantern")) return true;
        if (l.transform.parent != null && l.transform.parent.name == "WoodenLanterns") return true;
        return l.kind == 2 || l.kind == 3;
    }

    [MenuItem("Campsite/Patches/R9LanternFlame")]
    public static string Apply()
    {
        var scene = EditorSceneManager.GetActiveScene();
        // the world's fire manager: the one with the most fuel (a test scene may hold a spare)
        FireManager fm = null;
        foreach (var m in Object.FindObjectsOfType<FireManager>(true))
        {
            if (m.gameObject.scene != scene) continue;
            Pull(m);
            if (fm == null || (m.fuel != null ? m.fuel.Length : 0) > (fm.fuel != null ? fm.fuel.Length : 0)) fm = m;
        }
        if (fm == null) return "[R9LanternFlame] no FireManager in the scene";

        var wooden = new List<CampLantern>();
        int hurricane = 0, changed = 0, putOut = 0, hints = 0;
        foreach (var l in Object.FindObjectsOfType<CampLantern>(true))
        {
            if (l.gameObject.scene != scene) continue;
            Pull(l);
            bool w = Wooden(l);
            bool dirty = false;
            if (w)
            {
                wooden.Add(l);
                if (!l.needsFlame) { l.needsFlame = true; dirty = true; }
                if (l.fire != fm) { l.fire = fm; dirty = true; }
                if (string.IsNullOrEmpty(l.useLit)) { l.useLit = "Put out"; dirty = true; }
                if (string.IsNullOrEmpty(l.useUnlit)) { l.useUnlit = "Needs a flame"; dirty = true; }
                if (l.lit) { l.lit = false; dirty = true; putOut++; }
                var pk = l.GetComponent<VRCPickup>();
                if (pk != null && pk.UseText != l.useUnlit) { pk.UseText = l.useUnlit; EditorUtility.SetDirty(pk); hints++; }
            }
            else
            {
                hurricane++;
                if (l.needsFlame) { l.needsFlame = false; dirty = true; }
            }
            if (dirty) { Push(l); changed++; }
        }
        wooden = wooden.OrderBy(l => l.transform.parent != null ? l.transform.parent.name : "").ThenBy(l => l.name).ToList();

        var old = fm.lanterns ?? new CampLantern[0];
        bool same = old.Length == wooden.Count && !old.Where((l, i) => l != wooden[i]).Any();
        if (!same) fm.lanterns = wooden.ToArray();
        bool reachSet = fm.lanternReach < 0.01f;   // a new field on an existing behaviour may come in as 0
        if (reachSet) fm.lanternReach = 0.12f;
        if (!same || reachSet) Push(fm);
        EditorSceneManager.MarkSceneDirty(scene);
        return $"[R9LanternFlame] {wooden.Count} wooden lanterns need a flame ({changed} lanterns changed, {putOut} put out, {hints} hints set), " +
               $"{hurricane} other lanterns unchanged (Use toggles); FireManager '{fm.name}' list {(same ? "already current" : "set")} ({old.Length} -> {wooden.Count}), reach {fm.lanternReach:F2} m";
    }
}
