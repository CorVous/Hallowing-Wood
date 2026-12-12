using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// A seat in the hand cart (a station that rides with the cart). Tells the cart when someone sits or gets out, on every
// client; a rider who leaves the instance while seated frees the seat too.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CampCartSeat : UdonSharpBehaviour
{
    public VRC.SDK3.Components.VRCStation station;
    public CampCart cart;
    [HideInInspector] public bool occupied;
    int occupantId = -1;

    public override void Interact() { station.UseStation(Networking.LocalPlayer); }

    public override void OnStationEntered(VRCPlayerApi player)
    {
        occupied = true;
        occupantId = player != null ? player.playerId : -1;
        if (cart != null) cart.SeatChanged(true, player);
        if (player != null && player.isLocal) Debug.Log("[Cart] sat in the cart (" + gameObject.name + ")");
    }

    public override void OnStationExited(VRCPlayerApi player)
    {
        occupied = false;
        occupantId = -1;
        if (cart != null) cart.SeatChanged(false, player);
        if (player != null && player.isLocal) Debug.Log("[Cart] got out of the cart (" + gameObject.name + ")");
    }

    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        if (!occupied || player == null || player.playerId != occupantId) return;
        occupied = false;
        occupantId = -1;
        if (cart != null) cart.SeatChanged(false, player);
    }
}
