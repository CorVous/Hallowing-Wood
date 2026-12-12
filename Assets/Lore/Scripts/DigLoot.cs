using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// Something lying in a dug pit below the terrain surface: held kinematic at its spot (else physics pops it up through
// the terrain collider) until it is dropped after a pickup.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class DigLoot : UdonSharpBehaviour
{
    public Vector3 home;                 // world position where it lies in the pit
    public float homeReach = 0.06f;

    Rigidbody rb; bool free;

    void Pin()
    {
        if (free) return;
        if (rb == null) rb = GetComponent<Rigidbody>();
        if (rb != null && Vector3.Distance(transform.position, home) < homeReach) rb.isKinematic = true;
    }

    void OnEnable() { Pin(); }
    void Start() { Pin(); }

    // every drop schedules the check (a first drop may be a hand swap); _Free lets go only when owned here and not held
    public override void OnDrop()
    {
        free = true;
        SendCustomEventDelayedFrames(nameof(_Free), 1);
    }

    public void _Free()
    {
        var sync = GetComponent<ItemSync>();
        if (sync != null && !sync.Mine()) return;
        var pk = (VRC_Pickup)GetComponent(typeof(VRC_Pickup));
        if (pk != null && pk.IsHeld) return;
        if (rb == null) rb = GetComponent<Rigidbody>();
        if (rb != null) rb.isKinematic = false;
        if (sync != null) sync.SetKinematic(false);
    }
}
