using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// r34 (Cor 12-04, VR test: "Make the iron boxes pick-up-able with the contents inside them"). On a dig site's
// MetalBox (and the pier's GreenLightBox), beside its Rigidbody (always kinematic), VRCPickup, VRCObjectSync and
// HeldGhost. Wired by R9BoxCarry (editor).
//
//  - Until the site is dug out the box stays put: DigBox.SetReady (from DigSite.Show, on every client, late joiners
//    too) calls SetReady, which makes it pickupable only once it is dug out.
//  - Shut, its Contents (the tape, the supplies) are children of the box, inactive: they ride along on every client.
//  - Opened (DigBox.ShowOpen -> Opened, every client): Contents leaves the box for the site's own object, world pose
//    kept, so an item taken out is never dragged about by the box again (a late joiner waits joinWait first, so the
//    box's own sync has put it, with its contents, where it was left). The opener takes the items over and re-sends
//    their poses (a box carried shut and opened elsewhere). From then on, picking the box up takes the
//    items still lying inside it with it: on the holder's client each one (not held, its middle inside the box) is
//    taken over (ownership of its networked parts), held still (kinematic) and parented to the box while it is
//    carried. Its own sync (VRCObjectSync, or the fire / kitchen pieces' own pose sync) shows everyone else where it
//    goes, late joiners too. An item grabbed out of the box while it is carried is let go of within checkEvery.
//  - Let go of: two frames later (after HeldGhost's drop), the holder sets the box down on what is under it (upright,
//    on the ground's slope when it is gentle; never on a pickup), tells its VRCObjectSync it jumped, and puts the
//    riding items back under Contents where they now are.
// The box has no physics of its own: it cannot be thrown, and it never pushes against what lies in it.
// No Update: a 0.2 s check runs only while it is held with something in it.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class DigBoxCarry : UdonSharpBehaviour
{
    public Transform contents;          // MetalBox/Contents (the DigSite's `contents`)
    public Transform site;              // where Contents goes once the box is opened (the DigSite's object)
    public Transform[] items;           // the pickups that came in the box
    public Transform[] homes;           // each item's parent (Contents, or its CassetteSlot)
    public GameObject[] owned;          // every networked object of those items (the item, synced parts inside it)
    public int[] ownedItem;             // owned[k] belongs to items[ownedItem[k]]
    public Vector3 inMin, inMax;        // the inside of the box, in this transform's space
    public LayerMask groundMask = 1 | (1 << 11) | (1 << 17) | (1 << 23);
    public float checkEvery = 0.2f;
    public float joinWait = 10f;        // s: a late joiner lets the box's sync place it before its contents leave it

    VRCPickup pickup; ItemSync sync; Rigidbody rb;
    bool inited, held, opened, checking;
    bool[] riding; int nRiding;
    bool[] madeKin;                     // r35: we made it kinematic for the ride: physics back on when it stops riding
    RaycastHit[] hits;

    void Init()
    {
        if (inited) return; inited = true;
        pickup = (VRCPickup)GetComponent(typeof(VRCPickup));
        sync = GetComponent<ItemSync>();
        rb = GetComponent<Rigidbody>();
        riding = new bool[items != null ? items.Length : 0];
        madeKin = new bool[riding.Length];
        hits = new RaycastHit[16];
    }

    void Start() { Init(); }

    // DigBox.SetReady: dug out (or nothing to dig) = can be picked up
    public void SetReady(bool r)
    {
        Init();
        if (pickup == null) return;
        pickup.pickupable = r;
        if (!r && pickup.IsHeld) pickup.Drop();
    }

    // DigBox.ShowOpen(true): the contents stop being the box's children (every client, the same moment in the story).
    // live (someone opened it just now): at once; and the opener's client takes the items over and re-sends their
    // poses, so a box carried shut and opened somewhere else has its items' synced poses there for late joiners.
    // Not live (a late joiner's first state): after joinWait, once the box's own sync has put it where it was left.
    public void Opened(bool live)
    {
        Init();
        if (opened) return;
        opened = true;
        if (!live) { SendCustomEventDelayedSeconds(nameof(_Detach), joinWait); return; }
        _Detach();
        if (site != null && Networking.IsOwner(site.gameObject)) Claim();
    }

    public void _Detach()
    {
        if (contents != null && contents.parent == transform) contents.SetParent(site != null ? site : transform.parent, true);
        if (held) { Gather(); StartCheck(); }
    }

    void Claim()
    {
        VRCPlayerApi me = Networking.LocalPlayer;
        if (me == null || owned == null) return;
        for (int k = 0; k < owned.Length; k++)
        {
            GameObject g = owned[k];
            if (g == null || !g.activeInHierarchy) continue;
            ItemSync isy = g.GetComponent<ItemSync>();
            if (isy != null) { isy.TakeOwn(); isy.FlagDiscontinuity(); continue; }
            if (!Networking.IsOwner(g)) Networking.SetOwner(me, g);
        }
    }

    public override void OnPickup()
    {
        Init();
        held = true;
        Gather();
        StartCheck();
    }

    public override void OnDrop()
    {
        held = false;
        SendCustomEventDelayedFrames(nameof(_Settle), 2);
    }

    // ---- the items lying in it ride along (holder's client) ------------------------------------------------------------
    void Gather()
    {
        // shut (or a late joiner's wait): the contents are still the box's children and ride as they are
        if (!opened || items == null || (contents != null && contents.parent == transform)) return;
        VRCPlayerApi me = Networking.LocalPlayer;
        for (int i = 0; i < items.Length; i++)
        {
            if (riding[i]) continue;
            Transform t = items[i];
            if (t == null || !t.gameObject.activeInHierarchy) continue;
            VRCPickup pk = (VRCPickup)t.GetComponent(typeof(VRCPickup));
            if (pk != null && pk.IsHeld) continue;
            Vector3 lp = transform.InverseTransformPoint(t.position);
            if (lp.x < inMin.x || lp.y < inMin.y || lp.z < inMin.z || lp.x > inMax.x || lp.y > inMax.y || lp.z > inMax.z) continue;
            if (me != null && owned != null)
                for (int k = 0; k < owned.Length; k++)
                {
                    if (ownedItem[k] != i || owned[k] == null) continue;
                    ItemSync ks = owned[k].GetComponent<ItemSync>();
                    if (ks != null) ks.TakeOwn();
                    else if (!Networking.IsOwner(owned[k])) Networking.SetOwner(me, owned[k]);
                }
            ItemSync isy = t.GetComponent<ItemSync>();
            Rigidbody irb = t.GetComponent<Rigidbody>();
            if (irb != null && !irb.isKinematic)
            {
                irb.isKinematic = true;
                if (isy != null) isy.SetKinematic(true);
                madeKin[i] = true;
            }
            t.SetParent(transform, true);
            if (isy != null) isy.Carry(true);   // its pose goes out while the box carries it
            riding[i] = true; nRiding++;
        }
    }

    void StartCheck()
    {
        if (checking || nRiding == 0) return;
        checking = true;
        SendCustomEventDelayedSeconds(nameof(_Check), checkEvery);
    }

    // while carried: an item someone grabbed out of the box stops riding
    public void _Check()
    {
        checking = false;
        if (!held || nRiding == 0) return;
        for (int i = 0; i < items.Length; i++)
        {
            if (!riding[i] || items[i] == null) continue;
            VRCPickup pk = (VRCPickup)items[i].GetComponent(typeof(VRCPickup));
            if (pk != null && pk.IsHeld) Release(i, false);
        }
        StartCheck();
    }

    void Release(int i, bool flag)
    {
        riding[i] = false; nRiding--;
        Transform t = items[i];
        if (t == null) return;
        Transform h = homes != null && i < homes.Length && homes[i] != null ? homes[i] : contents;
        t.SetParent(h, true);
        ItemSync isy = t.GetComponent<ItemSync>();
        if (isy != null) isy.Carry(false);
        bool own = isy == null || isy.Mine();
        if (madeKin[i])
        {
            madeKin[i] = false;
            VRCPickup pk = (VRCPickup)t.GetComponent(typeof(VRCPickup));
            if (own && (pk == null || !pk.IsHeld))
            {
                Rigidbody irb2 = t.GetComponent<Rigidbody>(); if (irb2 != null) irb2.isKinematic = false;
                if (isy != null) isy.SetKinematic(false);
            }
        }
        if (flag && own && isy != null) isy.FlagDiscontinuity();
    }

    void ReleaseAll()
    {
        if (items == null) return;
        for (int i = 0; i < items.Length; i++) if (riding[i]) Release(i, true);
        nRiding = 0;
    }

    // ---- set down ----------------------------------------------------------------------------------------------------------
    public void _Settle()
    {
        Init();
        if (held) return;                                   // picked up again (a hand swap): still carried here
        if (pickup != null && pickup.IsHeld) { ReleaseAll(); return; }   // someone took it: their client carries it now
        if (sync == null || sync.Mine()) PlaceOnGround();
        ReleaseAll();
    }

    bool Mine(Transform t)
    {
        for (Transform x = t; x != null; x = x.parent) if (x == transform) return true;
        return false;
    }

    void PlaceOnGround()
    {
        Vector3 p = transform.position;
        int n = Physics.RaycastNonAlloc(p + Vector3.up * 0.25f, Vector3.down, hits, 80f, groundMask, QueryTriggerInteraction.Ignore);
        int best = -1; float bestD = float.MaxValue;
        for (int j = 0; j < n; j++)
        {
            Collider c = hits[j].collider;
            if (c == null || Mine(c.transform)) continue;
            if (hits[j].distance < bestD) { bestD = hits[j].distance; best = j; }
        }
        if (best < 0) return;                               // nothing under it: it stays where it was let go
        Vector3 f = transform.forward; f.y = 0f;
        if (f.sqrMagnitude < 1e-4f) { f = transform.up; f.y = 0f; }
        if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
        Quaternion q = Quaternion.LookRotation(f.normalized, Vector3.up);
        Vector3 nrm = hits[best].normal;
        if (nrm.y > 0.85f) q = Quaternion.FromToRotation(Vector3.up, nrm) * q;
        Vector3 at = hits[best].point + Vector3.up * 0.002f;
        transform.SetPositionAndRotation(at, q);
        if (rb != null) { rb.position = at; rb.rotation = q; }
        if (sync != null) sync.FlagDiscontinuity();
    }
}
