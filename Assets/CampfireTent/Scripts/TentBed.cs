using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// One of the four sleeping places inside the pitched tent: Interact to lie down (a plain station), jump to get up.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class TentBed : UdonSharpBehaviour
{
    public VRC.SDK3.Components.VRCStation station;
    public int index;

    public override void Interact() { station.UseStation(Networking.LocalPlayer); }

    public override void OnStationEntered(VRCPlayerApi p) { if (p.isLocal) Debug.Log("[Tent] lay down in bed " + index); }
    public override void OnStationExited(VRCPlayerApi p) { if (p.isLocal) Debug.Log("[Tent] got up from bed " + index); }
}
