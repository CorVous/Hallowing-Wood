using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Cor 12-04: "the items that aren't spawned shouldn't be able to do any network pull". Every item in the shack's pools
// (Supply/Spawner) whose helpers live hidden under its pool (<pool>/hidden: whatever its behaviours point at there, and
// what those point at in turn: a matchbox's matches, a kitchen roll's sheets, a food's cut pieces, a tin's sardines) gets a PoolDeps listing them,
// and those helpers are switched off in the scene: they come on with their item and go off with it while stowed.
// Also: a pool's own item that is missing from its VRCObjectPool.Pool list (12-04: R9OneBoard had cut the rice cooker
// and rice spoon pools back to one, leaving 19 copies of each live and unpooled) is put back in the list.
// Idempotent. Run after R9PoolCounts. Does not save.
public static class R9PoolDeps
{
    public static string Apply()
    {
        var log = new List<string>();
        var spawner = GameObject.Find("BuildingsKit/Woodshed/Supply/Spawner")?.GetComponent<ShackSpawner>();
        if (spawner == null) return "[R9PoolDeps] no Supply/Spawner";
        int items = 0, depsN = 0, off = 0, relisted = 0; var kinds = new Dictionary<string, int>();
        foreach (var pool in spawner.pools)
        {
            if (pool == null) continue;
            // 1. the pool's own items (its direct children with a pickup, not the hidden holder) all in its list
            var list = (pool.Pool ?? new GameObject[0]).Where(g => g != null).ToList();
            foreach (Transform c in pool.transform)
            {
                if (c.name == "hidden" || list.Contains(c.gameObject)) continue;
                if (c.GetComponent<VRCPickup>() == null) continue;
                list.Add(c.gameObject); relisted++;
            }
            if (list.Count != (pool.Pool?.Length ?? 0)) { log.Add($"{pool.name}: Pool {pool.Pool?.Length ?? 0} -> {list.Count}"); pool.Pool = list.ToArray(); EditorUtility.SetDirty(pool); }

            // 2. each item's hidden helpers
            var hidden = pool.transform.Find("hidden");
            foreach (var g in pool.Pool)
            {
                var deps = new List<GameObject>();
                if (hidden != null)
                {
                    // whatever the item's behaviours (and, in turn, those helpers' behaviours) point at under hidden
                    var todo = new Stack<GameObject>(); todo.Push(g);
                    var seen = new HashSet<GameObject>();
                    while (todo.Count > 0)
                    {
                        var o = todo.Pop(); if (!seen.Add(o)) continue;
                        foreach (var mb in o.GetComponents<UdonSharpBehaviour>())
                        {
                            var so = new SerializedObject(mb); var it = so.GetIterator();
                            while (it.Next(true))
                            {
                                if (it.propertyType != SerializedPropertyType.ObjectReference || it.objectReferenceValue == null) continue;
                                var r = it.objectReferenceValue; var go = r is GameObject gg ? gg : r is Component cc ? cc.gameObject : null;
                                if (go == null || go == g || !go.transform.IsChildOf(hidden)) continue;
                                // the hidden helper itself (its top under hidden), not a child part of it
                                var top = go.transform; while (top.parent != hidden) top = top.parent;
                                if (top.GetComponent<FireTowelEnd>() != null) continue;   // the roll's loose end: the roll shows and hides it itself
                                if (!deps.Contains(top.gameObject)) { deps.Add(top.gameObject); todo.Push(top.gameObject); }
                            }
                        }
                    }
                }
                var pd = g.GetComponent<PoolDeps>();
                if (deps.Count == 0) { if (pd != null) { Object.DestroyImmediate(UdonSharpEditorUtility.GetBackingUdonBehaviour(pd)); if (pd != null) Object.DestroyImmediate(pd); } continue; }
                if (pd == null) pd = g.AddUdonSharpComponent<PoolDeps>();
                pd.deps = deps.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(pd); EditorUtility.SetDirty(pd);
                items++; depsN += deps.Count;
                foreach (var d in deps) { var k = string.Join("+", d.GetComponents<UdonSharpBehaviour>().Select(u => u.GetType().Name)); kinds[k] = kinds.TryGetValue(k, out var c0) ? c0 + 1 : 1; }
                foreach (var d in deps) if (d.activeSelf) { d.SetActive(false); off++; }
            }
        }
        EditorSceneManager.MarkSceneDirty(spawner.gameObject.scene);
        log.Add($"{items} pooled items have hidden helpers ({depsN} in all, {off} switched off now); {relisted} unlisted pool items put back in their pools");
        return "[R9PoolDeps] " + string.Join("\n  ", log);
    }
}
