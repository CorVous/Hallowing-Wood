using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// The one network sync for every loose item, in place of VRCObjectSync (which costs per frame even at rest). Syncs
// nothing itself: up to 16 items share an ItemChunk (Manual sync) that sends only when one of them changes.
//
// Who drives an item is `who` (a synced player id), not VRChat object ownership; 0 means the master. Type scripts use
// Mine() / TakeOwn() and the VRCObjectSync-like SetKinematic / SetGravity / FlagDiscontinuity / TeleportTo.
//
// Motion:
//  - held: the holder sends once which hand and the item's pose in that hand bone; others put it on that bone every
//    frame (ItemRide). If the hand can't be read, poses go out 4 times a second.
//  - dropped or thrown: the driver sends pose and velocity 5 times a second until it rests (or 8 s; Follow() extends
//    that); others hold it kinematic and glide along the predicted path, then lay it down at the rest pose.
//  - at rest nothing is sent; a late joiner gets the last state from the chunks.
// Per-type state rides in s0, s1 and f0: the type script sets them and calls Send(); other clients get _ItemNet on the
// scripts in `notify` (and _ItemOwner when the driver changes).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ItemSync : UdonSharpBehaviour
{
    public UdonSharpBehaviour[] notify;   // told _ItemNet (state from another client) and _ItemOwner (the driver changed)

    [HideInInspector] public ItemChunk chunk;
    [HideInInspector] public int slot = -1;
    // ---- synced through the chunk ----
    [HideInInspector] public int who;                     // the player driving it, 0: nobody yet (the master)
    [HideInInspector] public bool held, kin, grav = true, moved, rest = true;
    [HideInInspector] public Vector3 pos, vel;
    [HideInInspector] public Quaternion rot = Quaternion.identity;
    [HideInInspector] public int ride = -1;               // the holder's hand (0 left, 1 right), -1 none
    [HideInInspector] public Vector3 rOff;                // pose in that hand bone
    [HideInInspector] public Quaternion rRot = Quaternion.identity;
    [HideInInspector] public int s0, s1;                  // the type script's own state
    [HideInInspector] public float f0;
    // ---- ItemRide's (this client only) ----
    [HideInInspector] public bool inRide;
    [HideInInspector] public float netAt;

    // this client moves it by script (in a carried box, a hand cart's bed): its pose goes out while it does
    [HideInInspector] public bool carried;

    Rigidbody rb; VRCPickup pickup; bool inited, following; float followUntil, capAt;

    // kinematic only for a moment (gliding on this client, a cart bed, a carried box): realKin is its own state. A pickup
    // grabbed in that moment would get the moment's kinematic back from VRCPickup on drop, and keep it for good.
    bool forced, realKin, pickForced, pickKin;

    void Init()
    {
        if (inited) return; inited = true;
        rb = GetComponent<Rigidbody>();
        pickup = (VRCPickup)GetComponent(typeof(VRCPickup));
    }

    void Start() { Init(); }

    // data that came while it was switched off (pooled, parked, a hidden kit)
    void OnEnable() { Init(); if (chunk != null) chunk.Pull(slot); SendCustomEventDelayedFrames(nameof(_Settle), 1); }
    // The pool switches an item on and only then puts it at its parked place, after the pull above. For a late joiner whose data
    // came first that was the last word: the item fell from under the map. So lay it once more a frame later (two clients, 12-23)
    public void _Settle() { if (moved) Apply(); }

    // ---- ownership -------------------------------------------------------------------------------------------------------
    public bool Mine()
    {
        Init();
        if (pickup != null && pickup.IsHeld) return true;   // held here (VRCPickup is local: only this client's hand)
        VRCPlayerApi me = Networking.LocalPlayer;
        if (me == null) return false;
        if (who == 0) return me.isMaster;
        return who == me.playerId;
    }

    public void TakeOwn()
    {
        VRCPlayerApi me = Networking.LocalPlayer;
        if (me == null || who == me.playerId) return;
        who = me.playerId;
        Notify("_ItemOwner");
        Send();
    }

    // the player holding it (here or elsewhere), or null
    public VRCPlayerApi Holder()
    {
        Init();
        if (pickup != null && pickup.IsHeld) return Networking.LocalPlayer;
        if (!held || who == 0) return null;
        VRCPlayerApi p = VRCPlayerApi.GetPlayerById(who);
        return Utilities.IsValid(p) ? p : null;
    }

    // ---- the VRCObjectSync calls ------------------------------------------------------------------------------------------
    public void SetKinematic(bool on)
    {
        Init();
        forced = false; pickForced = false; realKin = on; pickKin = on;
        if (rb != null) rb.isKinematic = on;
        kin = on; Capture(); Send();
    }

    // hold it kinematic for a while (Force(true)), then give it its own physics back (Force(false))
    public void Force(bool on)
    {
        Init();
        if (rb == null) return;
        if (on)
        {
            if (!forced) { realKin = Mine() ? rb.isKinematic : kin; forced = true; }
            if (!rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            rb.isKinematic = true;
            return;
        }
        if (!forced) return;
        forced = false;
        if (pickup != null && pickup.IsHeld) return;   // its drop puts it back
        rb.isKinematic = realKin;
        if (!realKin) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
    }

    // on this client only (another client drives it): kinematic while it glides or rides a hand
    void Glide() { if (!forced) forced = true; realKin = kin; rb.isKinematic = true; }
    public void SetGravity(bool on) { Init(); if (rb != null) rb.useGravity = on; grav = on; Capture(); Send(); }
    public void FlagDiscontinuity() { Init(); Capture(); rest = false; Send(); Follow(); }
    public void TeleportTo(Transform t)
    {
        Init();
        if (t == null) return;
        transform.SetPositionAndRotation(t.position, t.rotation);
        if (rb != null)
        {
            rb.position = t.position; rb.rotation = t.rotation;
            if (!rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        }
        Capture(); rest = false; Send(); Follow();
    }

    // send the current state (type scripts: after changing s0 / s1 / f0)
    public void Send() { if (chunk != null) chunk.Put(slot); }

    // start / stop moving it by script (Carry(true) sends its pose 5 times a second until Carry(false))
    public void Carry(bool on)
    {
        Init();
        carried = on;
        Capture(); rest = false; Send();
        followUntil = Time.time + 8f; Follow();
    }

    // keep sending its pose while it moves (at least 8 more seconds)
    public void Follow()
    {
        followUntil = Mathf.Max(followUntil, Time.time + 8f);
        if (!following) { following = true; SendCustomEventDelayedSeconds(nameof(_Follow), 0.2f); }
    }

    void Capture()
    {
        Vector3 np = transform.position;
        if (rb != null && !rb.isKinematic) vel = rb.velocity;
        else
        {
            // moved by hand or by script: its velocity from the last two captures, so the others can lead it
            float dt = Time.time - capAt;
            vel = moved && dt > 0.02f && dt < 0.6f ? (np - pos) / dt : Vector3.zero;
        }
        pos = np; rot = transform.rotation; capAt = Time.time;
        if (!held && rb != null) { kin = forced ? realKin : rb.isKinematic; grav = rb.useGravity; }
        moved = true;
    }

    public void _Follow()
    {
        following = false;
        if (!Mine() || !gameObject.activeInHierarchy) return;
        if (carried)
        {
            Capture(); rest = false; Send();
            following = true; SendCustomEventDelayedSeconds(nameof(_Follow), 0.2f);
            return;
        }
        if (held)
        {
            if (ride >= 0) return;            // in a hand: the others follow the hand bone
            Capture(); Send();
            following = true; SendCustomEventDelayedSeconds(nameof(_Follow), 0.25f);
            return;
        }
        Capture();
        bool still = rb == null || rb.isKinematic || rb.IsSleeping() || Time.time > followUntil;
        rest = still;
        Send();
        if (!still) { following = true; SendCustomEventDelayedSeconds(nameof(_Follow), 0.2f); }
    }

    // ---- pickup ------------------------------------------------------------------------------------------------------------
    public override void OnPickup()
    {
        Init();
        StopRide();
        pickForced = forced; pickKin = forced ? realKin : (rb != null && rb.isKinematic);
        forced = false;
        TakeOwn();
        carried = false;
        held = true; ride = -1; rest = false;
        Capture(); Send();
        SendCustomEventDelayedFrames(nameof(_CaptureRide), 2);
        Follow();
    }

    // The holder notes the item's pose in the holding hand (the others then follow that hand). VRChat carries a grabbed item to the
    // hand over a fraction of a second, so the first note, two frames in, is of an item still on its way: on 12-22 a marshmallow
    // grabbed from 0.45 m sat 0.36 m from the hand for everyone else. So it is noted again until it stops moving in the hand.
    int rideTries, rideStill;
    public void _CaptureRide()
    {
        if (pickup == null || !pickup.IsHeld || !held) return;
        int h = pickup.currentHand == VRC_Pickup.PickupHand.Left ? 0 : 1;
        if (!HandPose(Networking.LocalPlayer, h)) return;
        Quaternion inv = Quaternion.Inverse(hr);
        Vector3 o = inv * (transform.position - hp); Quaternion q = inv * transform.rotation;
        bool first = ride < 0;
        if (first) { rideTries = 0; rideStill = 0; }
        if (first || (o - rOff).sqrMagnitude > .0001f || Quaternion.Angle(q, rRot) > 3f) { rOff = o; rRot = q; ride = h; rideStill = 0; Capture(); Send(); }
        else rideStill++;
        if (rideStill < 2 && ++rideTries < 12) SendCustomEventDelayedSeconds(nameof(_CaptureRide), .15f);
    }

    public override void OnDrop()
    {
        if (!Mine()) return;
        held = false; ride = -1;
        Unforce();
        // the type scripts' OnDrop (lift out of the ground, park, stand up) may move it this frame: send the next one
        SendCustomEventDelayedFrames(nameof(_Dropped), 1);
    }

    public void _Dropped()
    {
        if (!Mine() || held) return;
        Unforce();   // again: VRCPickup may restore its rigidbody after OnDrop
        pickForced = false;
        Capture(); rest = false; Send();
        followUntil = Time.time + 8f; Follow();
    }

    // grabbed while only kinematic for a moment: its own physics on drop, not the moment's
    void Unforce()
    {
        if (!pickForced || rb == null || rb.isKinematic == pickKin) return;
        rb.isKinematic = pickKin;
        if (!pickKin) rb.WakeUp();
    }

    // ---- from the network (ItemChunk) ------------------------------------------------------------------------------------
    public void FromNet(int f, Vector3 p, Quaternion r, Vector3 v, int h, Vector3 ho, Quaternion hro, int w, int a, int b, float c)
    {
        Init();
        int oldWho = who;
        held = (f & 1) != 0; kin = (f & 2) != 0; grav = (f & 4) != 0; moved = (f & 8) != 0; rest = (f & 16) != 0;
        pos = p; rot = r; vel = v; ride = h; rOff = ho; rRot = hro; who = w;
        s0 = a; s1 = b; f0 = c;
        netAt = Time.time;
        // someone else took it out of this client's hand
        VRCPlayerApi me = Networking.LocalPlayer;
        if (pickup != null && pickup.IsHeld && me != null && who != me.playerId) pickup.Drop();
        if (me != null && who != me.playerId) carried = false;   // someone else moves it now
        Apply();
        if (who != oldWho) Notify("_ItemOwner");
        Notify("_ItemNet");
    }

    public int Flags() { return (held ? 1 : 0) | (kin ? 2 : 0) | (grav ? 4 : 0) | (moved ? 8 : 0) | (rest ? 16 : 0); }

    // show the synced state (another client drives it)
    void Apply()
    {
        if (Mine() || !gameObject.activeInHierarchy) return;
        if (rb == null) { if (moved) transform.SetPositionAndRotation(pos, rot); return; }
        if (held && ride >= 0) { Glide(); Ride(); return; }
        if (!moved) { StopRide(); forced = false; rb.isKinematic = kin; rb.useGravity = grav; return; }
        // far off (a late joiner's first look, a teleport): no glide across the map
        if ((transform.position - pos).sqrMagnitude > 9f) { transform.SetPositionAndRotation(pos, rot); rb.position = pos; rb.rotation = rot; }
        if (rest && !held) { StopRide(); Lay(); return; }
        Glide();
        Ride();
    }

    // at rest: exactly the driver's pose, physics as the driver has it
    void Lay()
    {
        transform.SetPositionAndRotation(pos, rot);
        rb.position = pos; rb.rotation = rot;
        rb.useGravity = grav;
        forced = false;
        rb.isKinematic = kin;
        if (!kin) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; rb.Sleep(); }
    }

    void Ride() { if (!inRide && chunk != null && chunk.rider != null) chunk.rider.Add(this); }
    void StopRide() { if (inRide && chunk != null && chunk.rider != null) chunk.rider.Remove(this); }

    // ItemRide, every frame after IK, while this item rides a remote hand or glides: false when it is done
    public bool _Step()
    {
        if (!gameObject.activeInHierarchy || Mine()) return false;
        if (held && ride >= 0)
        {
            if (HandPose(VRCPlayerApi.GetPlayerById(who), ride)) transform.SetPositionAndRotation(hp + hr * rOff, hr * rRot);
            return true;
        }
        float age = Time.time - netAt;
        Vector3 target = rest ? pos : pos + vel * Mathf.Min(age, 0.35f);
        float k = 1f - Mathf.Exp(-14f * Time.deltaTime);
        Vector3 np = Vector3.Lerp(transform.position, target, k);
        transform.SetPositionAndRotation(np, Quaternion.Slerp(transform.rotation, rot, k));
        if (rest && !held && ((np - pos).sqrMagnitude < 1e-6f || age > 1.5f)) { if (rb != null) Lay(); return false; }
        return true;
    }

    // ---- a driver who left --------------------------------------------------------------------------------------------------
    // ItemChunk, on every client: the master drives it from here (as VRCObjectSync falls back to the master)
    public void _Left()
    {
        who = 0; held = false; ride = -1;
        Notify("_ItemOwner");
        if (!Mine() || !gameObject.activeInHierarchy) return;
        StopRide();
        Init();
        forced = false;
        if (rb != null && moved) { rb.isKinematic = kin; rb.useGravity = grav; }
        Capture(); rest = false; Send(); Follow();
    }

    // ---- helpers -------------------------------------------------------------------------------------------------------------
    void Notify(string ev)
    {
        if (notify == null) return;
        for (int i = 0; i < notify.Length; i++) if (notify[i] != null) notify[i].SendCustomEvent(ev);
    }

    // the player's hand: the avatar's hand bone, or the tracked hand when the avatar has none (into hp / hr)
    Vector3 hp; Quaternion hr = Quaternion.identity;
    bool HandPose(VRCPlayerApi p, int hand)
    {
        if (!Utilities.IsValid(p)) return false;
        HumanBodyBones b = hand == 0 ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
        hp = p.GetBonePosition(b); hr = p.GetBoneRotation(b);
        if (hp == Vector3.zero)
        {
            VRCPlayerApi.TrackingData td = p.GetTrackingData(hand == 0 ? VRCPlayerApi.TrackingDataType.LeftHand : VRCPlayerApi.TrackingDataType.RightHand);
            hp = td.position; hr = td.rotation;
        }
        return true;
    }
}
