using System.Collections.Generic;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// Cor 12-03: "i moved some tables around, but i don't know if they have the proper collider for objects and not players".
// The walk-in camp's picnic tables (ForestFloor/wooden_picnic_table and Cor's copies "(1)".."(n)") are bare meshes on
// Foliage; their collider was a separate root object, PicnicTableTop (Walkthrough layer 17: pickups land on it, players
// walk through), left behind at the table's old spot. This gives every such table its own "TableCollider" child per mesh
// (non-convex MeshCollider of that mesh, layer 17, static), and deletes the orphaned PicnicTableTop once no table stands
// on it (references to it scrubbed first; arrays shrink, single fields null). Idempotent. Does not save.
public static class R9TableColliders
{
    const int Walkthrough = 17;

    public static string Apply()
    {
        var log = new List<string>();
        var floor = GameObject.Find("ForestFloor"); if (floor == null) return "no ForestFloor";
        var tables = new List<Transform>();
        foreach (Transform t in floor.transform) if (t.name.StartsWith("wooden_picnic_table")) tables.Add(t);
        foreach (var t in tables)
        {
            var old = new List<GameObject>();
            foreach (Transform c in t) if (c.name.StartsWith("TableCollider")) old.Add(c.gameObject);
            foreach (var o in old) Object.DestroyImmediate(o);
            int n = 0;
            foreach (var mf in t.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var g = new GameObject("TableCollider_" + n++); g.layer = Walkthrough;
                g.transform.SetParent(mf.transform, false);
                var mc = g.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh;
                GameObjectUtility.SetStaticEditorFlags(g, StaticEditorFlags.BatchingStatic);
            }
            log.Add($"{t.name} at {t.position:F1}: {n} mesh collider(s), layer {Walkthrough}");
        }

        // the orphaned top collider: delete it when no table stands within 1.5 m of it
        var top = GameObject.Find("PicnicTableTop");
        if (top != null)
        {
            bool used = false;
            foreach (var t in tables) { var d = t.position - top.transform.position; d.y = 0; if (d.magnitude < 1.5f) used = true; }
            if (used) log.Add("PicnicTableTop kept: a table still stands on it");
            else
            {
                var dead = new HashSet<Object>(); foreach (var c in top.GetComponentsInChildren<Component>(true)) { dead.Add(c); dead.Add(c.gameObject); }
                int fixedRefs = 0;
                foreach (var mb in Object.FindObjectsOfType<MonoBehaviour>(true))
                {
                    if (mb == null || dead.Contains(mb)) continue;
                    var so = new SerializedObject(mb); var hits = new List<string>(); var it = so.GetIterator();
                    while (it.Next(true)) if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue != null && dead.Contains(it.objectReferenceValue)) hits.Add(it.propertyPath);
                    if (hits.Count == 0) continue;
                    hits.Reverse();
                    foreach (var p in hits)
                    {
                        int k = p.LastIndexOf(".Array.data[");
                        if (k >= 0 && p.EndsWith("]")) { var arr = so.FindProperty(p.Substring(0, k)); int idx = int.Parse(p.Substring(k + 12, p.Length - k - 13)); arr.GetArrayElementAtIndex(idx).objectReferenceValue = null; arr.DeleteArrayElementAtIndex(idx); }
                        else so.FindProperty(p).objectReferenceValue = null;
                        fixedRefs++; log.Add($"  ref {mb.GetType().Name} on {mb.name}.{p} dropped");
                    }
                    so.ApplyModifiedPropertiesWithoutUndo();
                    if (mb is UdonSharpBehaviour u) UdonSharpEditorUtility.CopyProxyToUdon(u);
                    EditorUtility.SetDirty(mb);
                }
                log.Add($"PicnicTableTop at {top.transform.position:F1} deleted (no table on it any more; {fixedRefs} references dropped)");
                Object.DestroyImmediate(top);
            }
        }
        EditorSceneManager.MarkSceneDirty(floor.scene);
        return "[R9TableColliders]\n  " + string.Join("\n  ", log);
    }
}
