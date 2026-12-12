using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// The inner tube's seat (a station in the tube's hole that rides with the tube). Tells the tube when someone sits or
// gets out, on every client.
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
