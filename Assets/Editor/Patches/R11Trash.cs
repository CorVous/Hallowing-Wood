using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// Less trash (Cor 12-04 event: too much of it; 12-11 plan: ~120 of the 220 pieces). Applied IN PLACE to the open scene;
// does not save it. The pieces that go are taken out the way an emptied can takes them (LitterChunk state Gone, 200):
// their synced `st` is Gone and the piece's GameObject is off, so nobody ever sees them (a late joiner applies Gone and
// switches it off too). Which go: thinning, so clumps lose the most: pieces in a seeded random order, each one kept only
// when no kept piece lies within `minGap` metres, the gap shrinking until `keep` are kept. Idempotent: pieces already
// Gone count as gone.
public static class R11Trash
{
    [MenuItem("Campsite/No admin/Thin the trash (open scene)")]
    public static void Menu() { Debug.Log(Apply(120)); EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene()); }

    public static string Apply(int keep)
    {
        var lm = Object.FindObjectOfType<LitterManager>(true);
        if (lm == null) return "no LitterManager";
        var all = new List<(LitterChunk c, int i)>();
        foreach (var c in lm.chunks)
            if (c != null) for (int i = 0; i < c.items.Length; i++) if (c.items[i] != null && (c.st == null || i >= c.st.Length || c.st[i] != LitterChunk.Gone)) all.Add((c, i));
        if (all.Count <= keep) return $"[Trash] {all.Count} pieces, nothing to take out";
        var rnd = new System.Random(1211);
        var order = all.OrderBy(_ => rnd.Next()).ToList();
        List<(LitterChunk c, int i)> kept = null;
        for (float gap = 12f; gap >= 0f; gap -= 0.5f)
        {
            var k = new List<(LitterChunk c, int i)>();
            foreach (var p in order)
            {
                var at = p.c.items[p.i].position;
                if (k.All(q => (q.c.items[q.i].position - at).sqrMagnitude >= gap * gap)) k.Add(p);
                if (k.Count == keep) break;
            }
            if (k.Count >= keep) { kept = k; break; }
        }
        if (kept == null) kept = order.Take(keep).ToList();
        var keepSet = new HashSet<(LitterChunk, int)>(kept.Select(p => (p.c, p.i)));
        int gone = 0;
        foreach (var c in lm.chunks)
        {
            if (c == null) continue;
            Undo.RecordObject(c, "thin trash");
            int n = c.items.Length;
            if (c.st == null || c.st.Length != n) { var st = new byte[n]; if (c.st != null) for (int i = 0; i < Mathf.Min(n, c.st.Length); i++) st[i] = c.st[i]; c.st = st; }
            for (int i = 0; i < n; i++)
            {
                if (c.items[i] == null || c.st[i] == LitterChunk.Gone || keepSet.Contains((c, i))) continue;
                c.st[i] = LitterChunk.Gone;
                Undo.RecordObject(c.items[i].gameObject, "thin trash");
                c.items[i].gameObject.SetActive(false);
                gone++;
            }
            EditorUtility.SetDirty(c);
        }
        return $"[Trash] {all.Count} pieces: {gone} taken out (Gone, off), {all.Count - gone} left";
    }
}
