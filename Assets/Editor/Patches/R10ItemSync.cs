using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

// 12-06 (Cor: "One item sync script, with each type of item getting their own script for other aspects"): every
// VRCObjectSync in the scene is replaced by an ItemSync (no sync of its own), and the items are put in ItemChunks of up
// to 16 (Manual sync) that carry their state, under the scene root ItemChunks (always active), with the one ItemRide
// (switched off until something rides). Each ItemSync starts with its rigidbody's kinematic / gravity and the type
// script's state in s0 / s1 / f0, and tells every script on the item that has _ItemNet. Idempotent: re-running rebuilds
// the chunks over all ItemSyncs. Run after the first compile of ItemSync / ItemChunk / ItemRide (mkprog), then
// R33Query.Nid (network IDs).
public static class R10ItemSync
{
    const int Per = 16;

    public static string Apply()
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        int swapped = 0, made = 0;
        // 1. VRCObjectSync -> ItemSync
        var syncs = new List<VRC.SDK3.Components.VRCObjectSync>();
        foreach (var r in scene.GetRootGameObjects()) syncs.AddRange(r.GetComponentsInChildren<VRC.SDK3.Components.VRCObjectSync>(true));
        foreach (var os in syncs)
        {
            var g = os.gameObject;
            Object.DestroyImmediate(os, true);
            swapped++;
            if (g.GetComponent<ItemSync>() == null) { g.AddUdonSharpComponent<ItemSync>(); made++; }
        }
        // 2. every ItemSync: starting state, listeners
        var items = new List<ItemSync>();
        foreach (var r in scene.GetRootGameObjects()) items.AddRange(r.GetComponentsInChildren<ItemSync>(true));
        var typeCount = new Dictionary<string, int>();
        foreach (var s in items)
        {
            var rb = s.GetComponent<Rigidbody>();
            s.kin = rb != null && rb.isKinematic; s.grav = rb == null || rb.useGravity;
            s.who = 0; s.held = false; s.moved = false; s.rest = true; s.ride = -1; s.s0 = 0; s.s1 = 0; s.f0 = 0f;
            var notify = new List<UdonSharpBehaviour>();
            foreach (var b in s.GetComponents<UdonSharpBehaviour>())
            {
                if (b == s) continue;
                UdonSharpEditorUtility.CopyUdonToProxy(b);
                if (b.GetType().GetMethod("_ItemNet", BindingFlags.Public | BindingFlags.Instance) != null) notify.Add(b);
                State(b, s);
                string tn = b.GetType().Name; typeCount[tn] = (typeCount.TryGetValue(tn, out var c) ? c : 0) + 1;
            }
            s.notify = notify.ToArray();
        }
        // 3. chunks, in hierarchy order (a box's matches, a crate's pool usually share one)
        var old = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "ItemChunks");
        if (old != null) Object.DestroyImmediate(old);
        var root = new GameObject("ItemChunks");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
        var rideGo = new GameObject("ItemRide"); rideGo.transform.SetParent(root.transform, false);
        var ride = rideGo.AddUdonSharpComponent<ItemRide>();
        UdonSharpEditorUtility.CopyProxyToUdon(ride);
        UdonSharpEditorUtility.GetBackingUdonBehaviour(ride).enabled = false; ride.enabled = false;
        EditorUtility.SetDirty(ride);
        int chunks = 0;
        for (int start = 0; start < items.Count; start += Per)
        {
            var group = items.Skip(start).Take(Per).ToArray();
            var go = new GameObject("ItemChunk_" + chunks); go.transform.SetParent(root.transform, false);
            var ch = go.AddUdonSharpComponent<ItemChunk>();
            ch.items = group; ch.rider = ride;
            UdonSharpEditorUtility.CopyProxyToUdon(ch); EditorUtility.SetDirty(ch);
            for (int i = 0; i < group.Length; i++)
            {
                group[i].chunk = group[i] == null ? null : ch; group[i].slot = i;
                UdonSharpEditorUtility.CopyProxyToUdon(group[i]); EditorUtility.SetDirty(group[i]);
            }
            chunks++;
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
        return $"item sync: {swapped} VRCObjectSync removed, {made} ItemSync added, {items.Count} items in {chunks} chunks; types: " +
               string.Join(", ", typeCount.OrderByDescending(k => k.Value).Select(k => k.Key + " " + k.Value));
    }

    static object F(object o, string name)
    {
        var f = o.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        return f != null ? f.GetValue(o) : null;
    }
    static int I(object v) { return v is bool b ? (b ? 1 : 0) : v is int i ? i : 0; }

    // the type script's synced state as it is in the scene (the same mapping as its Push / _ItemNet)
    static void State(UdonSharpBehaviour b, ItemSync s)
    {
        switch (b.GetType().Name)
        {
            case "CampLantern": s.s0 = I(F(b, "lit")); break;
            case "ShackFlashlight": s.s0 = I(F(b, "on")); break;
            case "CookSpoon": s.s0 = I(F(b, "full")); break;
            case "CookKnife": s.s0 = I(F(b, "chopN")); break;
            case "Axe": s.s0 = I(F(b, "stuck")); break;
            case "FireMatch": s.s0 = I(F(b, "state")); s.s1 = I(F(b, "stowed")); s.f0 = (float)(F(b, "left") ?? 0f); break;
            case "FireTinder": s.s0 = I(F(b, "gone")); s.s1 = I(F(b, "stowed")); break;
            case "FireTowelRoll": s.s0 = I(F(b, "left")); break;
            case "FireBucket": s.s0 = I(F(b, "content")); s.s1 = I(F(b, "pouring")); s.f0 = (float)(F(b, "amount") ?? 0f); break;
            case "FireLighter": s.s0 = I(F(b, "lit")); s.f0 = (float)(F(b, "fuel") ?? 1f); break;
            case "FireShovel": s.s0 = I(F(b, "loaded")); break;
            case "WoodPiece": s.s0 = I(F(b, "isLive")) | (I(F(b, "isSplit")) << 1); break;
        }
    }
}
