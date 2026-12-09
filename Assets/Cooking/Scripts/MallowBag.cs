using UdonSharp;
using UnityEngine;

// r36: a bag of marshmallows from the supply shack (pool of 20). Use while holding it (desktop and VR) takes one out: it
// floats just above the bag's mouth to be grabbed, or poked with a stick's tip (MallowKit.Dispense). VR: reaching into
// the mouth with your free hand does the same (MallowKit's tick). The marshmallows are one shared set of 40, not the
// bag's own, so a bag put back with "Put everything back" takes nothing with it. Synced by its VRCObjectSync only.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class MallowBag : UdonSharpBehaviour
{
    public MallowKit kit;
    public Transform mouth;   // the bag's opening; its up is out of the bag

    public override void OnPickupUseDown()
    {
        if (kit != null) kit.Dispense(mouth != null ? mouth : transform);
    }
}
