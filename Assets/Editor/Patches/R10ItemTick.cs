using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

// Cor 12-05 perf (profiler: 549 live foods 2.5 ms, 135 matches 1.7 ms a frame): CookFood and FireMatch have no
// Update of their own any more. Each gets an ItemTick / ItemTickLate beside it, switched off in the scene; the item
// turns it on while it needs frames (awake, held, lit, riding a moving dish). Idempotent.
// Run after the first compile of ItemTick / ItemTickLate (a new U# script's first use in a batch fails), then
// R33Query.Nid (an UdonBehaviour added to an object with a network ID needs its ID re-typed).
public static class R10ItemTick
{
    public static string Apply()
    {
        int food = 0, match = 0, made = 0;
        foreach (var f in Object.FindObjectsOfType<CookFood>(true))
        {
            var t = f.GetComponent<ItemTickLate>();
            if (t == null) { t = f.gameObject.AddUdonSharpComponent<ItemTickLate>(); made++; }
            t.target = f; UdonSharpEditorUtility.CopyProxyToUdon(t);
            UdonSharpEditorUtility.GetBackingUdonBehaviour(t).enabled = false; t.enabled = false;
            f.tick = t; UdonSharpEditorUtility.CopyProxyToUdon(f);
            EditorUtility.SetDirty(f); EditorUtility.SetDirty(t); food++;
        }
        foreach (var m in Object.FindObjectsOfType<FireMatch>(true))
        {
            var t = m.GetComponent<ItemTick>();
            if (t == null) { t = m.gameObject.AddUdonSharpComponent<ItemTick>(); made++; }
            t.target = m; UdonSharpEditorUtility.CopyProxyToUdon(t);
            UdonSharpEditorUtility.GetBackingUdonBehaviour(t).enabled = false; t.enabled = false;
            m.tick = t; UdonSharpEditorUtility.CopyProxyToUdon(m);
            EditorUtility.SetDirty(m); EditorUtility.SetDirty(t); match++;
        }
        // r10c: firewood follows other players' hands through ItemTickLate (on only while someone else holds it)
        int wood = 0;
        // 12-06: firewood follows hands through its ItemSync now (R10WoodItemSync), no ItemTickLate
        // r10d: knives and spoons move with VRChat's object sync (Cor: defaults first); their pose code is gone
        int synced = 0;
        foreach (var b in Object.FindObjectsOfType<UdonSharpBehaviour>(true))
        {
            if (!(b is CookKnife || b is CookSpoon)) continue;
            var g = b.gameObject;
            if (g.GetComponent<VRC.SDK3.Components.VRCObjectSync>() == null) g.AddComponent<VRC.SDK3.Components.VRCObjectSync>();
            var rb = g.GetComponent<Rigidbody>();
            if (rb != null) { rb.isKinematic = false; rb.useGravity = true; EditorUtility.SetDirty(rb); }
            var t = b.GetComponent<ItemTick>();
            if (t == null) { t = g.AddUdonSharpComponent<ItemTick>(); made++; }
            t.target = b; UdonSharpEditorUtility.CopyProxyToUdon(t);
            UdonSharpEditorUtility.GetBackingUdonBehaviour(t).enabled = false; t.enabled = false;
            b.GetType().GetField("tick").SetValue(b, t); UdonSharpEditorUtility.CopyProxyToUdon(b);
            EditorUtility.SetDirty(b); EditorUtility.SetDirty(t); synced++;
        }
        // r10e: pots, dishes and tins follow other players' hands through an ItemTickLate (rideTick)
        int dishes = 0;
        foreach (var v in Object.FindObjectsOfType<CookVessel>(true))
        {
            var t = v.GetComponent<ItemTickLate>();
            if (t == null) { t = v.gameObject.AddUdonSharpComponent<ItemTickLate>(); made++; }
            t.target = v; UdonSharpEditorUtility.CopyProxyToUdon(t);
            UdonSharpEditorUtility.GetBackingUdonBehaviour(t).enabled = false; t.enabled = false;
            v.rideTick = t; UdonSharpEditorUtility.CopyProxyToUdon(v);
            EditorUtility.SetDirty(v); EditorUtility.SetDirty(t); dishes++;
        }
        // r10b: the small tools (same pattern, plain ItemTick)
        int tools = 0;
        foreach (var b in Object.FindObjectsOfType<UdonSharpBehaviour>(true))
        {
            if (!(b is SardineTin || b is CondimentBottle || b is FireLighter || b is FireSteel || b is FireShovel || b is Axe || b is Campfire)) continue;
            var t = b.GetComponent<ItemTick>();
            if (t == null) { t = b.gameObject.AddUdonSharpComponent<ItemTick>(); made++; }
            t.target = b; UdonSharpEditorUtility.CopyProxyToUdon(t);
            UdonSharpEditorUtility.GetBackingUdonBehaviour(t).enabled = false; t.enabled = false;
            b.GetType().GetField("tick").SetValue(b, t); UdonSharpEditorUtility.CopyProxyToUdon(b);
            EditorUtility.SetDirty(b); EditorUtility.SetDirty(t); tools++;
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        return $"ticks: {food} foods (ItemTickLate), {match} matches, {tools} tools (ItemTick), {wood} firewood, {dishes} dishes, {synced} knives/spoons on object sync, {made} new";
    }
}
