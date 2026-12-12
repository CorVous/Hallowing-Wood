using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// A boombox's synced state, on a child with Manual sync: the boombox sits beside a VRCObjectSync (Continuous only), where
// a previous owner's stale "empty" could overwrite a fresh "loaded" while ownership moves.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class BoomboxState : UdonSharpBehaviour
{
    public Boombox box;
    [UdonSynced] public int loaded = -1;        // CassetteHub.tapes index of the tape in the deck, -1: empty
    [UdonSynced] public int startMs;            // server time the song started

    public void _Set(int tape, int start)
    {
        if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject);
        loaded = tape; startMs = start;
        RequestSerialization();
        if (box != null) box._Apply();
    }

    public override void OnDeserialization() { if (box != null) box._Apply(); }
}
