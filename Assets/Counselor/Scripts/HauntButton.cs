using UdonSharp;
using UnityEngine;

// One player row on the footsteps board (uGUI onClick calls _Click): tells FootstepHaunt which row was pressed.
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
