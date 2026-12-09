using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// One piece of trash as an ordinary VRChat pickup (Cor 12-02 round 2: "you should use VRChat's object picker-upper").
// Events only, no Update: it tells the litter manager who picked it up and when it was let go; the piece's chunk syncs
// the rest (who holds it and where it lands), so the 640 pieces carry no object sync of their own.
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
