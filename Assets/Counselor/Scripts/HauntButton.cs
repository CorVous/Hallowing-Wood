using UdonSharp;
using UnityEngine;

// One player row on the footsteps board beside the counselor board (Cor 12-03, footsteps in the forest). The uGUI
// Button's onClick has a persistent listener UdonBehaviour.SendCustomEvent("_Click") set by the patch (R9Haunt), so the
// VRChat laser clicks it; it tells FootstepHaunt which row it is (`slot`), and FootstepHaunt checks the presser is a
// counselor and which player sits in that row right now.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class HauntButton : UdonSharpBehaviour
{
    public FootstepHaunt haunt;
    public int slot;

    public void _Click()
    {
        if (haunt != null) haunt._Toggle(slot);
    }
}
