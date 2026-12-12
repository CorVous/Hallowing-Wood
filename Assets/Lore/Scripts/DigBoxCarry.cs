using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// A dig site's metal box as a pickup (always kinematic, beside VRCPickup + ItemSync). Pickupable once dug out. Shut, its
// contents ride as children; once opened they leave for the site, and picking the box up carries the items still lying
// inside (holder takes them over, parents them, kinematic) until it is set down on the ground two frames after the drop.
// A 0.2 s check runs only while held with something in it.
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
    bool[] madeKin;                     // made kinematic for the ride: physics back on when it stops riding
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

    // the contents stop being the box's children. Live: at once, and the opener re-sends the items' poses. Not live (a
    // late joiner): after joinWait, once the box's own sync has put it where it was left.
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

    // the items lying in it ride along (holder's client)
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

    // set down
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
