using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// A mushroom that grows on the ground: kinematic where it grows until first let go, then a normal physics pickup.
// A forest mushroom (`forage`) let go over a dish becomes one of the kitchen's foods there (LabKitchen._Give) and is parked
// off the map; with every spare food in use it simply lies in the dish.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ForageShroom : UdonSharpBehaviour
{
    public bool forage;            // a forest mushroom: becomes kitchen food over a dish
    public LabKitchen kitchen;
    public int kind;               // which food it becomes: its place in LabKitchen.kinds
    public Vector3 park;           // where a used one goes: off the terrain (the ground watch leaves it), above respawn height

    ItemSync sync; Rigidbody rb; VRCPickup pickup; bool inited, used;

    void Init()
    {
        if (inited) return; inited = true;
        sync = GetComponent<ItemSync>();
        rb = GetComponent<Rigidbody>();
        pickup = (VRCPickup)GetComponent(typeof(VRCPickup));
    }

    public override void OnDrop()
    {
        Init();
        // taken out of our hand by someone else: their drop decides
        if (sync != null && !sync.Mine()) return;
        if (forage && !used && kitchen != null)
        {
            Vector3 p = transform.position;
            LabDish d = kitchen._At(p, null); if (d == null) d = kitchen._Under(p, .25f, false);   // let go above a deep pot too
            if (d != null && !d.stick && !d.riceSource && kitchen._Give(kind, p, Quaternion.Euler(0f, transform.eulerAngles.y, 0f), d, false) != null)
            {
                used = true;
                // two frames later, after the pickup (and ItemSync) have restored its rigidbody
                SendCustomEventDelayedFrames(nameof(_Park), 2);
                return;
            }
        }
        SendCustomEventDelayedFrames(nameof(_Free), 1);
    }

    // first let go: from now on it is a normal physics pickup
    public void _Free()
    {
        Init();
        if (used) return;
        if (rb != null) { rb.isKinematic = false; rb.WakeUp(); }
        if (sync != null && sync.Mine()) sync.SetKinematic(false);
    }

    public void _Park()
    {
        Init();
        if (sync != null && !sync.Mine()) return;
        if (sync != null) { sync.SetKinematic(true); sync.SetGravity(false); }
        if (rb != null) { rb.isKinematic = true; rb.position = park; }
        transform.position = park;
        if (sync != null) sync.FlagDiscontinuity();
        if (pickup != null) pickup.pickupable = false;
    }
}
