using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// ItemSync setup for the open scene (Tools > ItemSync). See ../README.md.
//  - "Convert VRCObjectSync in scene": every VRCObjectSync becomes an ItemSync, then the chunks are rebuilt.
//  - "Add to selected pickups": puts an ItemSync on each selected object that has a Rigidbody (removing its
//    VRCObjectSync), then rebuilds the chunks.
//  - "Rebuild chunks": groups every ItemSync in the scene into ItemChunks of 16 (Manual sync) under a root
//    "ItemChunks" with the one ItemRide. Run it after adding, removing or duplicating synced items.
// Each item starts with its Rigidbody's kinematic / gravity; s0, s1 and f0 start at 0 (a type script whose starting
// state is not 0 can implement `public void ItemSyncInitState(ItemSync s)` as an editor-side hook: this tool calls it
// on the proxy by reflection). Scripts on the item with a public `_ItemNet` method are put in its notify list.
public static class ItemSyncSetup
{
    const int Per = 16;

    [MenuItem("Tools/ItemSync/Convert VRCObjectSync in scene")]
    public static void ConvertAll()
    {
        var scene = EditorSceneManager.GetActiveScene();
        int n = 0;
        foreach (var r in scene.GetRootGameObjects())
            foreach (var os in r.GetComponentsInChildren<VRC.SDK3.Components.VRCObjectSync>(true))
            {
                var g = os.gameObject;
                Undo.DestroyObjectImmediate(os);
                if (g.GetComponent<ItemSync>() == null) g.AddUdonSharpComponent<ItemSync>();
                n++;
            }
        Debug.Log($"[ItemSync] {n} VRCObjectSync replaced. " + Rebuild());
    }

    [MenuItem("Tools/ItemSync/Add to selected pickups")]
    public static void AddSelected()
    {
        int n = 0;
        foreach (var g in Selection.gameObjects)
        {
            if (g.GetComponent<Rigidbody>() == null) { Debug.LogWarning("[ItemSync] " + g.name + " has no Rigidbody: skipped"); continue; }
            var os = g.GetComponent<VRC.SDK3.Components.VRCObjectSync>();
            if (os != null) Undo.DestroyObjectImmediate(os);
            if (g.GetComponent<ItemSync>() == null) { g.AddUdonSharpComponent<ItemSync>(); n++; }
        }
        Debug.Log($"[ItemSync] added to {n} objects. " + Rebuild());
    }

    [MenuItem("Tools/ItemSync/Rebuild chunks")]
    public static void RebuildMenu() { Debug.Log("[ItemSync] " + Rebuild()); }

    public static string Rebuild()
    {
        var scene = EditorSceneManager.GetActiveScene();
        var items = new List<ItemSync>();
        foreach (var r in scene.GetRootGameObjects()) items.AddRange(r.GetComponentsInChildren<ItemSync>(true));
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
                var init = b.GetType().GetMethod("ItemSyncInitState", BindingFlags.Public | BindingFlags.Instance);
                if (init != null) init.Invoke(b, new object[] { s });
            }
            s.notify = notify.ToArray();
        }
        var old = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "ItemChunks");
        if (old != null) Undo.DestroyObjectImmediate(old);
        var root = new GameObject("ItemChunks");
        Undo.RegisterCreatedObjectUndo(root, "ItemSync chunks");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
        var rideGo = new GameObject("ItemRide"); rideGo.transform.SetParent(root.transform, false);
        var ride = rideGo.AddUdonSharpComponent<ItemRide>();
        UdonSharpEditorUtility.CopyProxyToUdon(ride);
        UdonSharpEditorUtility.GetBackingUdonBehaviour(ride).enabled = false; ride.enabled = false;   // on only while something rides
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
                group[i].chunk = ch; group[i].slot = i;
                UdonSharpEditorUtility.CopyProxyToUdon(group[i]); EditorUtility.SetDirty(group[i]);
            }
            chunks++;
        }
        EditorSceneManager.MarkSceneDirty(scene);
        return $"{items.Count} items in {chunks} chunks";
    }
}
