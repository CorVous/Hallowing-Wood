using UdonSharp;
using UnityEngine;

// One row of the supply shack's board (a flat world-space Unity UI canvas, the camp options board's style). The uGUI
// Button's onClick has a persistent listener UdonBehaviour.SendCustomEvent("_Click") set by the patch (R6Shack), so the
// VRChat laser / hand pointer clicks it. `index` is the item's pool on the ShackSpawner; -1 is "put everything back".
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ShackButton : UdonSharpBehaviour
{
    public ShackSpawner spawner;
    public int index = -1;
    // "put everything back" asks first (Cor 12-04: "should also have a confirm"): the first press turns the row into
    // the question for 4 s, a second press in that time puts everything back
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
