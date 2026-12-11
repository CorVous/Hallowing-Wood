using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// The big dumpster (Cor 12-11: "put a big garbage bin somewhere for people to dump trash cans"). Hold a trash can over its
// open top and tip it upside down: everything in the can goes, for good, for everyone (LitterManager._EmptyCan, the
// same as the counselor board's old trash row). The trigger box over the opening sees the can; only the player holding
// it acts, so one dump sends once. A metal clang plays where the can is, for everyone (the chunk owners' sync hides the
// trash; the sound is a network event).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class Dumpster : UdonSharpBehaviour
{
    public LitterManager manager;
    public AudioSource audioSource;
    public AudioClip[] clangs;
    float next;

    public void OnTriggerStay(Collider other)
    {
        if (other == null || Time.time < next) return;
        var bag = other.GetComponent<LitterBag>();
        if (bag == null) { var p = other.transform.parent; if (p != null) bag = p.GetComponent<LitterBag>(); }
        if (bag == null) return;
        var pk = (VRC.SDK3.Components.VRCPickup)bag.GetComponent(typeof(VRC.SDK3.Components.VRCPickup));
        if (pk == null || !pk.IsHeld || pk.currentPlayer == null || !pk.currentPlayer.isLocal) return;   // the holder acts
        if (Vector3.Dot(bag.transform.up, Vector3.down) < 0.35f) return;          // tipped well past sideways
        if (manager.CountIn(bag.index) <= 0) return;
        next = Time.time + 1.5f;
        manager._EmptyCan(bag.index);
        SendCustomNetworkEvent(VRC.Udon.Common.Interfaces.NetworkEventTarget.All, nameof(Clang));
    }

    public void Clang()
    {
        if (audioSource == null || clangs == null || clangs.Length == 0) return;
        audioSource.PlayOneShot(clangs[Random.Range(0, clangs.Length)]);
    }
}
