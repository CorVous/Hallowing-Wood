using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// The pool noodle's floppy rigs (Cor 12-04: "give it a bunch of bones so that the phys bones work on it, and weight
// paint it so that it's floppy"). On the noodle's root (the pickup: Rigidbody + VRCObjectSync + VRCPickup + CampFloat).
// R9NoodleRig builds four skinned copies of one 22-ring noodle mesh under the root's "noodle" child, each with its own
// chain of 11 bones and its own VRCPhysBone; exactly one is active:
//   rigRest   not held (lying, floating): rooted at the middle, both halves swing, little sag at rest
//   rigMid    held near the middle: rooted at the middle, both ends droop and swing
//   rigLeft   held near the -x end: rooted at that end, the rest of the noodle droops away from the hand
//   rigRight  held near the +x end
// (one rig can only be rooted one way, so the end in your hand stays put only if the chain starts there.)
// The holder picks the rig on OnPickup from where the hand is along the noodle. Others see it within half a second:
// while someone else owns a spawned noodle a slow check (1 s, 0.5 s while held) looks at its holder's hands. Nothing is
// synced and nothing runs per frame; a noodle in the pool (inactive) does nothing.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class NoodleRig : UdonSharpBehaviour
{
    public GameObject rigRest, rigMid, rigLeft, rigRight;
    public Transform body;                 // the "noodle" child: its local x runs along the noodle, centred
    public float halfLen = 0.75f;
    public float endZone = 0.3f;           // the hand further than this fraction of halfLen from the middle: an end rig

    VRCPickup pickup;
    int mode = -1;                         // 0 rest, 1 mid, 2 left, 3 right
    bool ready, watching;
    float due;                             // when the pending check is due (a stale duplicate check sees it early and stops)

    void Init()
    {
        if (ready) return; ready = true;
        pickup = (VRCPickup)GetComponent(typeof(VRCPickup));
        sync = GetComponent<ItemSync>();
        if (body == null) body = transform;
    }

    void Start() { Init(); if (mode < 0) Set(0); Watch(); }
    void OnEnable() { Init(); Watch(); }
    void OnDisable() { watching = false; }

    public override void OnPickup() { Init(); Set(ModeFor(Networking.LocalPlayer)); }
    public override void OnDrop() { Set(0); }
    public override void OnOwnershipTransferred(VRCPlayerApi player) { Init(); Watch(); }

    // 12-06 ItemSync: someone else's grip arrives with the item's state (no polling)
    ItemSync sync;
    public void _ItemNet()
    {
        Init();
        if (sync == null || sync.Mine()) return;
        VRCPlayerApi h = sync.Holder();
        Set(h != null ? ModeFor(h) : 0);
    }
    public void _ItemOwner() { }

    void Watch()
    {
        if (watching || !gameObject.activeInHierarchy || sync != null || Networking.IsOwner(gameObject)) return;
        Later(0.4f);
    }

    void Later(float s)
    {
        watching = true;
        due = Time.time + s;
        SendCustomEventDelayedSeconds(nameof(_Look), s);
    }

    // someone else owns it: follow their grip (the owner's own client uses OnPickup / OnDrop)
    public void _Look()
    {
        if (Time.time + 0.05f < due) return;   // an older check left over from before a disable: the newer one carries on
        watching = false;
        if (!gameObject.activeInHierarchy || pickup == null) return;
        if (Networking.IsOwner(gameObject)) return;
        VRCPlayerApi h = pickup.currentPlayer;
        bool held = Utilities.IsValid(h) && !h.isLocal;
        Set(held ? ModeFor(h) : 0);
        Later(held ? 0.5f : 1f);
    }

    int ModeFor(VRCPlayerApi p)
    {
        if (!Utilities.IsValid(p) || body == null) return 1;
        Vector3 l = body.InverseTransformPoint(p.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand).position);
        Vector3 r = body.InverseTransformPoint(p.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position);
        // the hand nearer the noodle (distance to its axis segment)
        float lx = Mathf.Clamp(l.x, -halfLen, halfLen), rx = Mathf.Clamp(r.x, -halfLen, halfLen);
        float dl = (l - new Vector3(lx, 0f, 0f)).sqrMagnitude, dr = (r - new Vector3(rx, 0f, 0f)).sqrMagnitude;
        float t = (dl <= dr ? lx : rx) / halfLen;
        if (t < -endZone) return 2;
        if (t > endZone) return 3;
        return 1;
    }

    void Set(int m)
    {
        if (m == mode) return;
        mode = m;
        if (rigRest != null) rigRest.SetActive(m == 0);
        if (rigMid != null) rigMid.SetActive(m == 1);
        if (rigLeft != null) rigLeft.SetActive(m == 2);
        if (rigRight != null) rigRight.SetActive(m == 3);
    }
}
