using UdonSharp;
using UnityEngine;

// Every cassette tape and boombox in the world (their `id` is their index here): finds the free deck a tape is pressed
// into or let go at.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CassetteHub : UdonSharpBehaviour
{
    public CassetteTape[] tapes;
    public Boombox[] boxes;

    Boombox Nearest(CassetteTape t, bool pressing)
    {
        if (boxes == null || t == null || !t.gameObject.activeInHierarchy) return null;
        Boombox best = null; float bd = 1e9f;
        Vector3 p = t.transform.position;
        for (int i = 0; i < boxes.Length; i++)
        {
            var b = boxes[i];
            if (b == null || !b.gameObject.activeInHierarchy || !b.Free() || b.slot == null) continue;
            float d = Vector3.Distance(p, b.slot.position);
            if (d < (pressing ? b.pressReach : b.reach) && d < bd && t.CanGoIn(b)) { bd = d; best = b; }
        }
        return best;
    }

    // a held tape pressed into a deck
    public Boombox _Near(CassetteTape t) { return Nearest(t, true); }

    // a tape let go of
    public void _Dropped(CassetteTape t)
    {
        var b = Nearest(t, false);
        if (b != null) b._Load(t);
    }
}
