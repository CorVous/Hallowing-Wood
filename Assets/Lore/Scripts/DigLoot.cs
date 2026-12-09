using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// Something lying in a dug pit below the terrain's surface (the fairy ring's key). The terrain collider is still there
// over the pit, so physics would pop it up onto the surface: it is held still (kinematic, this client) while it lies at
// its spot, and lets go the first time it is dropped after a pickup. Sits beside the pickup's other behaviours.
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

    // every drop schedules the check (r25b: Gemini's "if (free) return" here meant a first drop that was a hand swap
    // or a theft never let go of the pin again); _Free only lets go when this client owns it and nobody holds it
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
