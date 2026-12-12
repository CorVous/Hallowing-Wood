using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// One piece of trash as an ordinary VRChat pickup: tells the litter manager about pickup and drop; its chunk syncs the rest.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LitterPiece : UdonSharpBehaviour
{
    public LitterManager manager;
    public int id;

    public override void OnPickup()
    {
        VRCPickup pk = (VRCPickup)GetComponent(typeof(VRCPickup));
        manager.PiecePicked(id, pk != null && pk.currentHand == VRC_Pickup.PickupHand.Left);
    }

    public override void OnDrop() { manager.PieceDropped(id); }
}
