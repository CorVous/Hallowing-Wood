using UdonSharp;
using UnityEngine;

// r36: MallowKit's per-frame follow (marshmallows riding a stick that moves, non-owners' loose ones sliding to the
// owner's pose). Its GameObject is switched on only while that is needed (MallowKit.Wake), so nothing runs per frame
// while the marshmallows are still. After every pickup and stick has moved this frame (PostLateUpdate).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class MallowFollow : UdonSharpBehaviour
{
    public MallowKit kit;

    public override void PostLateUpdate()
    {
        if (kit != null) kit._Frame();
    }
}
