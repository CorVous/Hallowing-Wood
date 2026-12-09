using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// 12-08 (Cor's queue: "fork picks up food", the eating spoon already works). The fork spears a piece of food: in VR when
// its tines touch one, on desktop with Use near one. The food rides the tines (CookFood.Spear: the holder takes it over
// and everyone sees it on that hand). Bring it to your mouth and it is eaten (desktop: Use again); let go of the fork and
// the food drops. Only the holder looks, every other frame while it is in their hand; nothing runs otherwise.
// A slice of bread carrying food is not speared (it would take the sandwich apart).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CookFork : UdonSharpBehaviour
{
    public CookKitchen kitchen;
    public Transform tip;               // between the tines, a little in from their points
    public float touchPad = 0.006f;     // VR: how close the tines must come to a food's box
    public float desktopReach = 0.12f;  // desktop: Use spears the food whose box is this close to the tip
    public float mouthReach = 0.15f;

    CookFood on; VRCPickup pickup; bool looping;

    void Start() { pickup = (VRCPickup)GetComponent(typeof(VRCPickup)); }

    bool Mine() { return pickup != null && pickup.IsHeld && pickup.currentPlayer == Networking.LocalPlayer; }

    public override void OnPickup()
    {
        if (!looping) { looping = true; SendCustomEventDelayedFrames(nameof(_Look), 1); }
    }

    public override void OnDrop()
    {
        if (on != null) { on.Unspear(); on = null; }
    }

    public void _Look()
    {
        if (!Mine()) { looping = false; return; }
        if (on != null)
        {
            if (!on.alive || !on.Speared() || !Networking.IsOwner(on.gameObject)) on = null;
            else if (AtMouth()) Eat();
        }
        else if (Networking.LocalPlayer.IsUserInVR())
        {
            CookFood f = FoodAt(touchPad);
            if (f != null) Spear(f);
        }
        SendCustomEventDelayedFrames(nameof(_Look), 2);
    }

    public override void OnPickupUseDown()
    {
        if (!Mine()) return;
        if (on != null) { Eat(); return; }
        CookFood f = FoodAt(desktopReach);
        if (f != null) Spear(f);
    }

    CookFood FoodAt(float pad)
    {
        if (kitchen == null || kitchen.live == null || tip == null) return null;
        Vector3 p = tip.position;
        CookFood best = null; float bd = 1e9f;
        for (int j = 0; j < kitchen.liveN; j++)
        {
            CookFood f = kitchen.foods[kitchen.live[j]];
            if (f == null || !f.Touches(p, pad)) continue;
            if (f.isBase && kitchen.HasRiders(f)) continue;
            float d = (f.Middle() - p).sqrMagnitude;
            if (d < bd) { bd = d; best = f; }
        }
        return best;
    }

    void Spear(CookFood f)
    {
        int hand = pickup.currentHand == VRC_Pickup.PickupHand.Left ? 0 : 1;
        f.Spear(tip, hand);
        on = f;
        Networking.LocalPlayer.PlayHapticEventInHand(pickup.currentHand, 0.06f, 0.35f, 140f);
        Debug.Log("[Cook] fork speared " + f.name);
    }

    bool AtMouth()
    {
        Vector3 m = Networking.LocalPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        return (tip.position - m).sqrMagnitude < mouthReach * mouthReach;
    }

    void Eat()
    {
        on.Eat();
        on = null;
        if (Networking.LocalPlayer.IsUserInVR()) Networking.LocalPlayer.PlayHapticEventInHand(pickup.currentHand, 0.15f, 0.3f, 120f);
    }
}
