using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// The inner tube's seat: Interact "Sit in the tube" (a station in the tube's hole that rides with the tube, legs over the
// front rim), jump to get out. Tells the tube (CampFloat, on its root) when someone sits or gets out, on every client.
// Placed and wired by R9Float (editor). The seat is a child of the tube pickup, with its own trigger collider in the
// hole: pointing at the hole sits, pointing at the rubber grabs.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CampFloatSeat : UdonSharpBehaviour
{
    public VRC.SDK3.Components.VRCStation station;
    public CampFloat tube;

    public override void Interact() { station.UseStation(Networking.LocalPlayer); }

    public override void OnStationEntered(VRCPlayerApi player)
    {
        if (tube != null) tube.SeatChanged(true, player);
        if (player != null && player.isLocal) Debug.Log("[Float] sat in the tube");
    }

    public override void OnStationExited(VRCPlayerApi player)
    {
        if (tube != null) tube.SeatChanged(false, player);
        if (player != null && player.isLocal) Debug.Log("[Float] got out of the tube");
    }
}
