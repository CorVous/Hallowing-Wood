using UdonSharp;
using UnityEngine;

// One row of the supply shack's uGUI board (onClick calls _Click): spawns pool `index` on the ShackSpawner, or with -1
// puts everything back (a first press asks for confirmation for 4 s).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ShackButton : UdonSharpBehaviour
{
    public ShackSpawner spawner;
    public int index = -1;
    // the confirm question shown on the row while armed
    public UnityEngine.UI.Text sub, pill;
    public string askSub = "Press again to put everything back", askPill = "Sure?";
    string sub0, pill0;
    bool armed; int armN;

    public void _Click()
    {
        if (spawner == null) return;
        if (index >= 0) { spawner.Spawn(index); return; }
        if (!armed && (sub != null || pill != null))
        {
            armed = true; armN++;
            if (sub != null) { if (sub0 == null) sub0 = sub.text; sub.text = askSub; }
            if (pill != null) { if (pill0 == null) pill0 = pill.text; pill.text = askPill; }
            SendCustomEventDelayedSeconds(nameof(_Disarm), 4f);
            return;
        }
        Disarm();
        spawner.ReturnAll();
    }

    int disarmSeen;
    public void _Disarm()
    {
        disarmSeen++;
        if (disarmSeen < armN) return;   // a later press re-armed it: that one's timer decides
        Disarm();
    }

    void Disarm()
    {
        armed = false;
        if (sub != null && sub0 != null) sub.text = sub0;
        if (pill != null && pill0 != null) pill.text = pill0;
    }
}
