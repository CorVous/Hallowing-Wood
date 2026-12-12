using UdonSharp;
using UnityEngine;

// MallowKit's per-frame follow, run after pickups and sticks have moved. Its GameObject is active only while
// something has to follow (MallowKit.Wake).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class MallowFollow : UdonSharpBehaviour
{
    public MallowKit kit;

    public override void PostLateUpdate()
    {
        if (kit != null) kit._Frame();
    }
}
