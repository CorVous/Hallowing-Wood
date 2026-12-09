using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// The lake cabin's key (dug up in the fairy ring; since r33 also 20 copies on the supply shack's board, pool CabinKeys).
// Held to the padlock or Used near it, it unlocks the cabin for everyone (CabinLock.Unlock: synced, late joiners see
// it open). Position by VRCObjectSync. While it is held by this player a 10 Hz check runs; nothing runs otherwise (a
// pooled copy that is not out does nothing at all).
// r33 (Cor 12-04: "make sure the key works how it should"): generous VR reach. The keyhole is a few millimetres, so
// "at the lock" is measured from the nearer of the key's bit (tip) and its middle to the keyhole: within `reach` the
// lock opens by itself, within `useReach` Use (trigger) opens it. Desktop: Use within `desktopReach` of the player's
// head (a desktop hand cannot be steered to a keyhole). Either hand: the hand only picks the haptic buzz.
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
