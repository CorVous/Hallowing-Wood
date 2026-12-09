using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UdonSharpEditor;
using VRC.SDKBase;

// Cor 12-05: "cut the trash to a third". Removes two of every three scattered litter pieces in place (TestForestVRC is
// the source: no LitterSetup rebuild). Keeps every cardboard piece the fires use as tinder (FireManager.fuelLitter),
// thins the rest evenly within each chunk, then compacts each chunk's arrays, sets perChunk to the new largest chunk,
// renumbers the pieces ("#<id>", LitterPiece.id), remaps fuelLitter and drops the deleted pieces' network IDs.
// Idempotent guard: does nothing when there are already 260 pieces or fewer.
public static class R10TrashThird
{
    public static string Apply()
    {
        var lm = Object.FindObjectOfType<LitterManager>(true);
        var fm = Object.FindObjectOfType<FireManager>(true);
        if (lm == null || lm.chunks == null) return "no LitterManager";
        int oldPer = lm.perChunk;
        int total = lm.chunks.Sum(c => c != null && c.items != null ? c.items.Length : 0);
        if (total <= 260) return "already thinned: " + total + " pieces";

        var tinder = new HashSet<int>(fm != null && fm.fuelLitter != null ? fm.fuelLitter.Where(x => x >= 0) : Enumerable.Empty<int>());
        var keepLists = new List<int>[lm.chunks.Length];
        int newPer = 0;
        for (int c = 0; c < lm.chunks.Length; c++)
        {
            var ch = lm.chunks[c]; var keep = new List<int>();
            if (ch != null && ch.items != null)
            {
                int n = ch.items.Length, want = Mathf.Max(1, Mathf.RoundToInt(n / 3f));
                var card = Enumerable.Range(0, n).Where(i => tinder.Contains(c * oldPer + i)).ToList();
                var rest = Enumerable.Range(0, n).Where(i => !tinder.Contains(c * oldPer + i) && ch.items[i] != null).ToList();
                int more = Mathf.Max(0, want - card.Count);
                var picked = new List<int>();
                for (int k = 0; k < more && rest.Count > 0; k++) picked.Add(rest[Mathf.Min(rest.Count - 1, Mathf.FloorToInt((k + 0.5f) * rest.Count / more))]);
                keep = card.Concat(picked).Distinct().OrderBy(i => i).ToList();
            }
            keepLists[c] = keep; newPer = Mathf.Max(newPer, keep.Count);
        }

        var remap = new Dictionary<int, int>(); int removed = 0, kept = 0;
        for (int c = 0; c < lm.chunks.Length; c++)
        {
            var ch = lm.chunks[c]; if (ch == null || ch.items == null) continue;
            var keep = keepLists[c]; var keepSet = new HashSet<int>(keep);
            bool home = ch.homePos != null && ch.homePos.Length == ch.items.Length && ch.homeRot != null && ch.homeRot.Length == ch.items.Length;
            for (int i = 0; i < ch.items.Length; i++)
                if (!keepSet.Contains(i) && ch.items[i] != null) { Undo.DestroyObjectImmediate(ch.items[i].gameObject); removed++; }
            var items = new Transform[keep.Count]; var hp = new Vector3[keep.Count]; var hr = new Quaternion[keep.Count];
            for (int j = 0; j < keep.Count; j++)
            {
                int i = keep[j]; items[j] = ch.items[i];
                if (home) { hp[j] = ch.homePos[i]; hr[j] = ch.homeRot[i]; } else { hp[j] = items[j].position; hr[j] = items[j].rotation; }
                int id = c * newPer + j; remap[c * oldPer + i] = id;
                items[j].name = "#" + id;
                var lp = items[j].GetComponent<LitterPiece>();
                if (lp != null) { lp.id = id; UdonSharpEditorUtility.CopyProxyToUdon(lp); }
                kept++;
            }
            ch.items = items; ch.homePos = hp; ch.homeRot = hr;
            ch.st = new byte[keep.Count]; ch.fall = new byte[keep.Count]; ch.who = new int[keep.Count];
            ch.pos = items.Select(t => t.position).ToArray(); ch.rot = items.Select(t => t.rotation).ToArray();
            UdonSharpEditorUtility.CopyProxyToUdon(ch);
            EditorUtility.SetDirty(ch);
        }
        lm.perChunk = newPer; UdonSharpEditorUtility.CopyProxyToUdon(lm); EditorUtility.SetDirty(lm);

        int fuelMapped = 0, fuelLost = 0;
        if (fm != null && fm.fuelLitter != null)
        {
            for (int k = 0; k < fm.fuelLitter.Length; k++)
            {
                int o = fm.fuelLitter[k]; if (o < 0) continue;
                if (remap.TryGetValue(o, out int nid)) { fm.fuelLitter[k] = nid; fuelMapped++; } else { fm.fuelLitter[k] = -1; fuelLost++; }
            }
            UdonSharpEditorUtility.CopyProxyToUdon(fm); EditorUtility.SetDirty(fm);
        }

        int nidDropped = 0;
        var desc = Object.FindObjectOfType<VRC_SceneDescriptor>(true);
        var f = desc != null ? desc.GetType().GetField("NetworkIDCollection") : null;
        if (f != null && f.GetValue(desc) is System.Collections.IList list)
        {
            for (int k = list.Count - 1; k >= 0; k--)
            {
                var go = list[k].GetType().GetField("gameObject")?.GetValue(list[k]) as GameObject;
                if (go == null) { list.RemoveAt(k); nidDropped++; }
            }
            EditorUtility.SetDirty(desc);
        }
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        return $"litter {total} -> {kept} (removed {removed}), perChunk {oldPer} -> {newPer}, tinder kept {fuelMapped} lost {fuelLost}, network IDs dropped {nidDropped}";
    }
}
