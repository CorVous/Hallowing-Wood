using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// The ring pull: only a handle for the hand, it goes back to the lid when let go.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LabRing : UdonSharpBehaviour
{
    public LabTin tin; public Transform seat; VRCPickup pick;
    void Start() { pick = (VRCPickup)GetComponent(typeof(VRCPickup)); }
    public override void OnPickup() { tin._RingHeld(); }
    public override void OnDrop() { tin._RingFree(); SendCustomEventDelayedFrames(nameof(_Back), 1); }
    public void _Back() { transform.SetParent(seat, false); transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity); }
    public void _Buzz() { VRCPlayerApi me = Networking.LocalPlayer; if (me != null && pick.currentHand != VRC_Pickup.PickupHand.None) me.PlayHapticEventInHand(pick.currentHand, .03f, .35f, 90); }
}
