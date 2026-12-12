using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// The big dumpster: hold a trash can over its open top and tip it upside down to empty it for everyone
// (LitterManager._EmptyCan). Only the holder's client acts, so one dump sends once; the clang is a network event.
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
