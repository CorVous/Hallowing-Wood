using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// A boombox's synced state (Boombox), on a child object of its own so it can use Manual sync: the boombox itself sits
// beside a VRCObjectSync, where only Continuous sync is allowed, and Continuous lets a previous owner's stale "empty"
// overwrite a fresh "loaded" while ownership is still moving (Cor 12-03: a song stopped a few seconds in). Manual sync
// changes only when someone sets it (RequestSerialization), and late joiners get the last value.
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
