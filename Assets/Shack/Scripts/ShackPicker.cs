using UdonSharp;
using UnityEngine;

// A board row that spawns one of several pools, chosen by colour: the row's Button sends _Click, each colour dot sends
// _Pick0.._Pick7 (local choice, not synced). Group rows treat `indices` as interchangeable pools and paint the spawned
// item the chosen colour (tent SetColour or FloatTint).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ShackPicker : UdonSharpBehaviour
{
    public ShackSpawner spawner;
    public int[] indices;                       // per colour: its pool on the spawner
    public GameObject[] rings;                  // per colour: the ring round its dot, shown while it is the chosen one
    public GameObject[] counts;                 // per colour: its "n left" text, shown while it is the chosen one
    public int chosen;
    public bool group;
    public UnityEngine.UI.Text groupCount;
    public FloatTint tint;                      // group rows over inner tubes / pool noodles

    void Start() { _Show(); }

    public void _Click()
    {
        if (spawner == null || indices == null) return;
        if (group)
        {
            var g = spawner.SpawnFirstFree(indices);
            if (g == null) return;
            var tp = g.GetComponent<TentPart>();
            if (tp != null && tp.tent != null) tp.tent.SetColour(chosen);
            if (tint != null) tint._Paint(g, chosen);
            _Count();
            return;
        }
        if (chosen < 0 || chosen >= indices.Length) return;
        spawner.Spawn(indices[chosen]);
    }

    public void _Pick0() { Pick(0); }
    public void _Pick1() { Pick(1); }
    public void _Pick2() { Pick(2); }
    public void _Pick3() { Pick(3); }
    public void _Pick4() { Pick(4); }
    public void _Pick5() { Pick(5); }
    public void _Pick6() { Pick(6); }
    public void _Pick7() { Pick(7); }

    void Pick(int k)
    {
        if (indices == null || (!group && k >= indices.Length) || (rings != null && k >= rings.Length)) return;
        chosen = k; _Show();
    }

    public void _Show()
    {
        if (rings != null) for (int i = 0; i < rings.Length; i++) if (rings[i] != null) rings[i].SetActive(i == chosen);
        if (counts != null) for (int i = 0; i < counts.Length; i++) if (counts[i] != null) counts[i].SetActive(i == chosen);
    }

    // group rows: free items over all the pools
    public void _Count()
    {
        if (!group || groupCount == null || spawner == null || spawner.pools == null || indices == null) return;
        int free = 0;
        for (int k = 0; k < indices.Length; k++)
        {
            int i = indices[k];
            if (i < 0 || i >= spawner.pools.Length || spawner.pools[i] == null) continue;
            var all = spawner.pools[i].Pool;
            if (all == null) continue;
            for (int j = 0; j < all.Length; j++) if (all[j] != null && !all[j].activeSelf) free++;
        }
        string s = free + " left";
        if (groupCount.text != s) groupCount.text = s;
    }
}
