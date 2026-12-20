using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// The pool noodle's floppy rigs: four skinned copies under "noodle", each with its own bone chain and PhysBone, exactly
// one active: rigRest (not held), rigMid (held near the middle), rigLeft / rigRight (held near the -x / +x end, rooted
// there). The holder picks on OnPickup; others follow the holder's grip through ItemSync, or by a slow check without it.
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

    void Start() { Init(); if (mode < 0) Set(0); Watch(); Nap(); }
    void OnEnable() { Init(); Watch(); Nap(); }
    void OnDisable() { watching = false; napping = false; }

    // 12-19: a noodle lying still is frozen. Its rest rig (a PhysBone, eleven bones and a skinned mesh) ran every frame for
    // a shape that no longer changed: five resting noodles cost over 1 ms a frame. Still for stillSeconds: the settled
    // shape is baked into `stillFilter`'s plain mesh, shown instead of the rig. Every 0.5 s: has it moved? Then the rig
    // comes back, starting from the same settled bones.
    public float stillSeconds = 2.5f;
    public float farFreeze = 30f;
    bool farFrozen;
    public GameObject stillGo;             // "rig_still": a MeshFilter + MeshRenderer beside the rigs, same material
    public MeshFilter stillFilter;
    SkinnedMeshRenderer restSkin; Mesh stillMesh;
    bool napping, frozen; float napDue, stillSince; Vector3 napP; Quaternion napQ = Quaternion.identity;
    void Nap()
    {
        if (napping || !gameObject.activeInHierarchy) return;
        stillSince = Time.time; napP = transform.position; napQ = transform.rotation;
        NapLater();
    }
    void NapLater()
    {
        napping = true; napDue = Time.time + 0.5f;
        SendCustomEventDelayedSeconds(nameof(_Nap), 0.5f);
    }
    public void _Nap()
    {
        if (Time.time + 0.05f < napDue) return;   // an older check left over from before a disable
        napping = false;
        if (!gameObject.activeInHierarchy) return;
        if (stillGo != null && stillFilter != null && rigRest != null)
        {
            Vector3 p = transform.position; Quaternion q = transform.rotation;
            bool movedNow = mode != 0 || (p - napP).sqrMagnitude > 0.000001f || Quaternion.Angle(q, napQ) > 0.2f;
            napP = p; napQ = q;
            // further than farFreeze from this player its wobble cannot be seen: frozen there even while it drifts on
            // the lake (two noodles float forever). Coming back in range it thaws once, so a shape caught mid-wobble
            // settles before it freezes again.
            VRCPlayerApi me = Networking.LocalPlayer;
            bool far = mode == 0 && Utilities.IsValid(me) && (me.GetPosition() - p).sqrMagnitude > farFreeze * farFreeze;
            if (movedNow) stillSince = Time.time;
            if (far) { if (!frozen) { Freeze(); farFrozen = frozen; } }
            else if (movedNow || farFrozen) { farFrozen = false; if (frozen) stillSince = Time.time; Thaw(); }
            else if (!frozen && Time.time - stillSince > stillSeconds) Freeze();
        }
        NapLater();
    }
    void Freeze()
    {
        if (restSkin == null) restSkin = rigRest.GetComponent<SkinnedMeshRenderer>();
        if (restSkin == null) return;
        if (stillMesh == null) stillMesh = new Mesh();
        restSkin.BakeMesh(stillMesh);
        stillMesh.RecalculateBounds();
        stillFilter.sharedMesh = stillMesh;
        frozen = true;
        stillGo.SetActive(true); rigRest.SetActive(false);
    }
    void Thaw()
    {
        if (!frozen) return;
        frozen = false;
        if (rigRest != null) rigRest.SetActive(mode == 0);
        if (stillGo != null) stillGo.SetActive(false);
    }

    public override void OnPickup() { Init(); Set(ModeFor(Networking.LocalPlayer)); }
    public override void OnDrop() { Set(0); }
    public override void OnOwnershipTransferred(VRCPlayerApi player) { Init(); Watch(); }

    // ItemSync: someone else's grip arrives with the item's state (no polling)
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
        stillSince = Time.time; frozen = false; farFrozen = false;
        if (stillGo != null) stillGo.SetActive(false);
        if (rigRest != null) rigRest.SetActive(m == 0);
        if (rigMid != null) rigMid.SetActive(m == 1);
        if (rigLeft != null) rigLeft.SetActive(m == 2);
        if (rigRight != null) rigRight.SetActive(m == 3);
    }
}
