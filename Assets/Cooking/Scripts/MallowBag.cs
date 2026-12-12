using UdonSharp;
using UnityEngine;

// A bag of marshmallows: Use while holding it takes one out of MallowKit's shared set (it floats at the mouth).
// Synced by its VRCObjectSync only.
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
