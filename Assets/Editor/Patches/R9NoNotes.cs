using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// Cor 12-03: "remove the notes as well, i think we may have just enough world building to not need blunt notes".
// Deletes the blank folded "Note" pickups in every dig box (LoreKit/DigSites/*/MetalBox/Contents/Note) and the green
// light box on the pier (CassettesKit/GreenLightBox/MetalBox/Contents/Note). Before deleting, every serialized object
// reference in the scene's MonoBehaviours that points at a note (its GameObject or any of its components) is removed:
// array elements are dropped (Udon arrays must hold no nulls), single fields set to null; U# proxies copied to Udon.
// Idempotent (nothing left to find the second time). Does not save.
public static class R9NoNotes
{
    public static string Apply()
    {
        var log = new List<string>();
        var notes = Object.FindObjectsOfType<Transform>(true)
            .Where(t => t.name == "Note" && t.parent != null && t.parent.name == "Contents" && t.GetComponent<VRC.SDK3.Components.VRCPickup>() != null)
            .Select(t => t.gameObject).ToList();
        if (notes.Count == 0) return "[R9NoNotes] no notes left";
        var dead = new HashSet<Object>();
        foreach (var n in notes) { dead.Add(n); foreach (var c in n.GetComponentsInChildren<Component>(true)) if (c != null) { dead.Add(c); dead.Add(c.gameObject); } }

        int arrayDrops = 0, nulled = 0; var touched = new HashSet<string>();
        foreach (var mb in Object.FindObjectsOfType<MonoBehaviour>(true))
        {
            if (mb == null || dead.Contains(mb)) continue;
            var so = new SerializedObject(mb); bool changed = false;
            // collect first, edit after (deleting while iterating breaks the iterator)
            var arrayHits = new List<(string path, int idx)>(); var fieldHits = new List<string>();
            var it = so.GetIterator();
            while (it.Next(true))
            {
                if (it.propertyType != SerializedPropertyType.ObjectReference || it.objectReferenceValue == null || !dead.Contains(it.objectReferenceValue)) continue;
                var p = it.propertyPath;
                int k = p.LastIndexOf(".Array.data[");
                if (k >= 0 && p.EndsWith("]")) arrayHits.Add((p.Substring(0, k), int.Parse(p.Substring(k + 12, p.Length - k - 13))));
                else fieldHits.Add(p);
            }
            foreach (var g in arrayHits.GroupBy(h => h.path))
            {
                var arr = so.FindProperty(g.Key);
                foreach (var idx in g.Select(h => h.idx).OrderByDescending(i => i))
                {
                    arr.GetArrayElementAtIndex(idx).objectReferenceValue = null;   // first call clears the slot ...
                    arr.DeleteArrayElementAtIndex(idx);                            // ... second removes it
                    arrayDrops++; changed = true;
                }
            }
            foreach (var f in fieldHits) { so.FindProperty(f).objectReferenceValue = null; nulled++; changed = true; }
            if (!changed) continue;
            so.ApplyModifiedPropertiesWithoutUndo();
            if (mb is UdonSharpBehaviour usb) UdonSharpEditorUtility.CopyProxyToUdon(usb);
            EditorUtility.SetDirty(mb);
            touched.Add(mb.GetType().Name + " on " + mb.name);
        }
        foreach (var n in notes) Object.DestroyImmediate(n);
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        log.Add($"[R9NoNotes] {notes.Count} notes deleted; {arrayDrops} array entries dropped and {nulled} fields cleared in {touched.Count} behaviours: {string.Join("; ", touched.Take(12))}{(touched.Count > 12 ? " ..." : "")}");
        return string.Join("\n", log);
    }
}
