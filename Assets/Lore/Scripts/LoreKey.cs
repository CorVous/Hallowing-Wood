using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// The lake cabin's key: held near the padlock (`reach`), or Used within `useReach` (desktop: `desktopReach` of the head),
// it unlocks the cabin for everyone (CabinLock.Unlock). A 10 Hz check runs only while this player holds it.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LoreKey : UdonSharpBehaviour
{
    public CabinLock cabinLock;
    public Transform tip;            // the bit's end
    public float reach = 0.14f, useReach = 0.6f, desktopReach = 1.6f;

    VRCPickup pickup;
    bool polling;

    void Start() { pickup = (VRCPickup)GetComponent(typeof(VRCPickup)); }

    bool Mine()
    {
        if (pickup == null) pickup = (VRCPickup)GetComponent(typeof(VRCPickup));
        return pickup != null && pickup.IsHeld && pickup.currentPlayer == Networking.LocalPlayer;
    }

    bool Ready() { return cabinLock != null && cabinLock.keyhole != null && !cabinLock.IsUnlocked(); }

    float Dist()
    {
        Vector3 k = cabinLock.keyhole.position;
        float d = Vector3.Distance(transform.position, k);
        if (tip != null) d = Mathf.Min(d, Vector3.Distance(tip.position, k));
        return d;
    }

    public override void OnPickup()
    {
        if (polling || !Ready()) return;
        polling = true;
        SendCustomEventDelayedSeconds(nameof(_Poll), 0.1f);
    }

    public override void OnPickupUseDown()
    {
        if (!Mine() || !Ready()) return;
        if (Dist() < useReach) { Open(); return; }
        var me = Networking.LocalPlayer;
        if (me != null && !me.IsUserInVR() && Vector3.Distance(me.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position, cabinLock.keyhole.position) < desktopReach) Open();
    }

    public void _Poll()
    {
        if (!Mine() || !Ready()) { polling = false; return; }
        if (Dist() < reach) { polling = false; Open(); return; }
        SendCustomEventDelayedSeconds(nameof(_Poll), 0.1f);
    }

    void Open()
    {
        cabinLock.Unlock();
        if (pickup != null && pickup.IsHeld) Networking.LocalPlayer.PlayHapticEventInHand(pickup.currentHand, 0.2f, 1f, 120f);
    }
}
