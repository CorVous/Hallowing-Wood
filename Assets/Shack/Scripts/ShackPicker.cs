using UdonSharp;
using UnityEngine;

// A board row that spawns one of several pools, chosen by colour (Cor 12-04: "make it have a color selection instead
// of separate colors for each" - the pitchable tent). The row's own Button sends "_Click" (spawn the chosen colour's
// pool); each colour dot is a Button of its own that sends "_Pick0".."_Pick7" (choose; a nested Button takes the click,
// so picking never spawns). The choice is local to whoever stands at the board: nothing synced. `counts` holds one
// "n left" text per colour (the ShackSpawner keeps all of them current); only the chosen one is shown, and `rings`
// marks the chosen dot. R9TentPicker builds it.
// Group rows (`group`, the twenty tents): `indices` are interchangeable pools and the dot is only a colour: Take spawns
// the first free one and paints it (TentManager.SetColour); `groupCount` shows how many are left of all of them.
// r34: the Inner tube and Pool noodle rows are group rows over their one pool of 20; the dot is a colour painted by
// FloatTint (`tint`, a synced byte per item) after the spawn.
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
    public FloatTint tint;                      // r34: group rows over inner tubes / pool noodles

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
