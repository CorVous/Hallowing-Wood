using UdonSharp;
using UnityEngine;

// One per world: moves the items another player holds (onto their hand bone) or throws (gliding along the path their
// client sends), every frame after IK. Switched off while there are none, so it costs nothing then. See ItemSync.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ItemRide : UdonSharpBehaviour
{
    ItemSync[] list = new ItemSync[64];
    int n;

    public void Add(ItemSync s)
    {
        if (s == null || s.inRide) return;
        if (n == list.Length)
        {
            ItemSync[] bigger = new ItemSync[n * 2];
            for (int i = 0; i < n; i++) bigger[i] = list[i];
            list = bigger;
        }
        list[n++] = s; s.inRide = true;
        if (!enabled) enabled = true;
    }

    public void Remove(ItemSync s)
    {
        if (s == null || !s.inRide) return;
        s.inRide = false;
        for (int i = 0; i < n; i++) if (list[i] == s) { list[i] = list[--n]; list[n] = null; break; }
        if (n == 0) enabled = false;
    }

    public override void PostLateUpdate()
    {
        for (int i = n - 1; i >= 0; i--)
        {
            ItemSync s = list[i];
            if (s != null && s._Step()) continue;
            if (s != null) s.inRide = false;
            list[i] = list[--n]; list[n] = null;
        }
        if (n == 0) enabled = false;
    }
}
