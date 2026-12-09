using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// r33 #14 (Cor 12-04, 2:10): "make it so that the camp counselor can move the chalkboard as well". Sits on the camp
// chalkboard's model (StageCamp/Chalkboard/standing_chalkboard_01, with its two writing faces under it) next to a
// kinematic Rigidbody, a VRCPickup and a VRCObjectSync (R9Chalkboard). The pickup's collider is a bar along the top of
// the frame (grab it by the top; the slates stay free for the laser to write on) and is a CampCounselor staff collider,
// so only counselors can reach it; OnPickup checks again and lets go for anyone else. On drop the board stands itself
// back up where it was let go: upright, turned only about the vertical, its feet on the ground under it. Nothing runs
// per frame.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class ChalkboardGrab : UdonSharpBehaviour
{
    public CampCounselor counselor;
    public int groundMask = ~((1 << 13) | (1 << 23) | (1 << 17));   // not pickups, foliage, walk-through
    public float maxDrop = 4f;               // how far below the drop point the ground may be

    Quaternion offset;                       // the model's rotation relative to its yaw when it stands upright (Start)
    Vector3 axis;                            // a local axis that is horizontal when upright (its yaw is read from it)
    bool ready;

    void Start() { Init(); }

    void Init()
    {
        if (ready) return;
        ready = true;
        // the board stands upright in the scene: remember which local axis points along world forward now, and how
        // the model sits on top of that yaw
        axis = transform.InverseTransformDirection(Vector3.forward);
        offset = Quaternion.Inverse(Yaw(Vector3.forward)) * transform.rotation;
    }

    Quaternion Yaw(Vector3 dir)
    {
        dir.y = 0;
        if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward;
        return Quaternion.LookRotation(dir.normalized, Vector3.up);
    }

    public override void OnPickup()
    {
        var me = Networking.LocalPlayer;
        if (me == null) return;
        if (counselor != null && !counselor.IsCounselor(me.playerId))
        {
            var pk = (VRCPickup)GetComponent(typeof(VRCPickup));
            if (pk != null) pk.Drop();
            return;
        }
        var sync = GetComponent<ItemSync>();
        if (sync != null) sync.TakeOwn();
    }

    public override void OnDrop()
    {
        var sync = GetComponent<ItemSync>();
        if (sync != null && !sync.Mine()) return;
        Init();
        Quaternion rot = Yaw(transform.TransformDirection(axis)) * offset;
        Vector3 p = transform.position;
        RaycastHit hit;
        if (Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out hit, 1.5f + maxDrop, groundMask, QueryTriggerInteraction.Ignore)) p = hit.point;
        transform.SetPositionAndRotation(p, rot);
        if (sync != null) sync.FlagDiscontinuity();
        Debug.Log("[Counselor] the chalkboard was moved to " + p);
    }
}
