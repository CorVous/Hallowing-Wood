using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// A sleeping bag that packs into a stuff sack. Use while holding the sack lays the bag out on the ground in front of you;
// Use while holding the open bag rolls it back up. Packed or open is ItemSync.s0 (0 packed, 1 open), so late joiners see it.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class SleepSack : UdonSharpBehaviour
{
    public GameObject sack;               // the packed look, along X, pivot in its middle
    public Transform bag;                 // the open look, along Z, pivot under its middle
    public BoxCollider box;
    public Vector3 sackSize, sackCentre, bagSize, bagCentre;
    public LayerMask ground;
    public AudioSource sound;             // shared by every bag: moved to the one that rolls
    public AudioClip[] cloth;
    public string unrollText = "Unroll", rollText = "Roll up";

    const float RollTime = 0.7f;
    const float Half = 1f;                // half the open bag's length

    ItemSync sync; VRCPickup pickup; Rigidbody rb;
    bool inited, open, rolling;
    float t;                              // 0 packed .. 1 open, as drawn
    Vector3 toPos; Quaternion toRot; bool toOpen;

    void Start() { Init(); }

    void Init()
    {
        if (inited) return; inited = true;
        sync = GetComponent<ItemSync>();
        pickup = (VRCPickup)GetComponent(typeof(VRCPickup));
        rb = GetComponent<Rigidbody>();
        open = sync.s0 == 1; t = open ? 1f : 0f;
        Shape(); Draw();
    }

    public override void OnPickupUseDown()
    {
        Init();
        if (rolling) return;
        VRCPlayerApi me = Networking.LocalPlayer;
        if (!Utilities.IsValid(me)) return;
        toOpen = !open;
        me.PlayHapticEventInHand(pickup.currentHand, 0.1f, 0.5f, 60f);
        if (toOpen) { if (!FindGround(me)) return; }
        else
        {
            // the sack ends up at the hand that rolled it (desktop: in front of the view)
            VRCPlayerApi.TrackingData h = me.GetTrackingData(me.IsUserInVR()
                ? (pickup.currentHand == VRC_Pickup.PickupHand.Left ? VRCPlayerApi.TrackingDataType.LeftHand : VRCPlayerApi.TrackingDataType.RightHand)
                : VRCPlayerApi.TrackingDataType.Head);
            toPos = me.IsUserInVR() ? h.position : h.position + h.rotation * new Vector3(0f, -0.3f, 0.6f);
            toRot = me.GetRotation();
        }
        pickup.Drop();
        SendCustomEventDelayedFrames(nameof(_Place), 2);   // after VRCPickup and ItemSync are done with the drop
    }

    // where the bag will lie: ahead of the player, shorter of a wall, following the slope
    bool FindGround(VRCPlayerApi me)
    {
        Vector3 feet = me.GetPosition(), f = me.GetRotation() * Vector3.forward;
        f.y = 0f; f.Normalize();
        Vector3 side = new Vector3(f.z, 0f, -f.x);
        float reach = Half + 0.45f;
        RaycastHit hit;
        if (Physics.Raycast(feet + Vector3.up * 0.35f, f, out hit, reach + Half, ground, QueryTriggerInteraction.Ignore)) reach = hit.distance - Half - 0.05f;
        Vector3 c = feet + f * reach;
        float mid = GroundAt(c, feet.y);
        if (mid < -9000f) return false;
        float a = GroundAt(c + f * 0.85f, feet.y), b = GroundAt(c - f * 0.85f, feet.y), r = GroundAt(c + side * 0.4f, feet.y), l = GroundAt(c - side * 0.4f, feet.y);
        if (a < -9000f) a = mid; if (b < -9000f) b = mid; if (r < -9000f) r = mid; if (l < -9000f) l = mid;
        Vector3 fwd = f * 1.7f + Vector3.up * Mathf.Clamp(a - b, -1f, 1f), right = side * 0.8f + Vector3.up * Mathf.Clamp(r - l, -0.4f, 0.4f);
        toRot = Quaternion.LookRotation(fwd, Vector3.Cross(fwd, right));
        toPos = new Vector3(c.x, Mathf.Max(mid, Mathf.Max((a + b) * 0.5f, (r + l) * 0.5f)) + 0.02f, c.z);
        return true;
    }

    float GroundAt(Vector3 p, float y)
    {
        RaycastHit hit;
        if (Physics.Raycast(new Vector3(p.x, y + 0.6f, p.z), Vector3.down, out hit, 3f, ground, QueryTriggerInteraction.Ignore)) return hit.point.y;
        return -9999f;
    }

    public void _Place()
    {
        if (pickup.IsHeld || !sync.Mine()) return;   // grabbed again, or someone else has it
        transform.SetPositionAndRotation(toPos, toRot);
        rb.position = toPos; rb.rotation = toRot;
        if (!rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        sync.s0 = toOpen ? 1 : 0;
        sync.FlagDiscontinuity();
        Turn(toOpen);
    }

    // another client rolled it (or a late joiner's first look)
    public void _ItemNet()
    {
        Init();
        bool o = sync.s0 == 1;
        if (o != open) Turn(o);
    }

    void Turn(bool o)
    {
        open = o;
        Shape();
        VRCPlayerApi me = Networking.LocalPlayer;
        if (!Utilities.IsValid(me) || (me.GetPosition() - transform.position).sqrMagnitude > 400f) { t = open ? 1f : 0f; Draw(); return; }
        if (sound != null && cloth != null && cloth.Length > 0)
        {
            sound.transform.position = transform.position;
            sound.pitch = Random.Range(0.8f, 0.95f);
            sound.PlayOneShot(cloth[Random.Range(0, cloth.Length)]);
        }
        if (!rolling) { rolling = true; _Roll(); }
    }

    public void _Roll()
    {
        t = Mathf.MoveTowards(t, open ? 1f : 0f, Time.deltaTime / RollTime);
        Draw();
        if (t == (open ? 1f : 0f)) { rolling = false; return; }
        SendCustomEventDelayedFrames(nameof(_Roll), 1);
    }

    void Shape()
    {
        if (box != null) { box.size = open ? bagSize : sackSize; box.center = open ? bagCentre : sackCentre; }
        if (pickup != null) pickup.UseText = open ? rollText : unrollText;
    }

    // the sack rolls along the ground and leaves the bag behind it, smaller the more is out
    void Draw()
    {
        bool part = t > 0f && t < 1f;
        sack.SetActive(t < 1f);
        bag.gameObject.SetActive(t > 0f);
        float e = t * t * (3f - 2f * t);
        Transform s = sack.transform;
        if (!part) { s.localPosition = Vector3.zero; s.localRotation = Quaternion.identity; s.localScale = Vector3.one; bag.localPosition = Vector3.zero; bag.localScale = Vector3.one; return; }
        float thick = Mathf.Lerp(1f, 0.45f, e), z = Mathf.Lerp(-Half, Half, e);
        s.localScale = new Vector3(Mathf.Lerp(1f, 1.8f, Mathf.Min(1f, e * 3f)), thick, thick);
        s.localPosition = new Vector3(0f, 0.1f * thick, z);
        s.localRotation = Quaternion.Euler(e * 900f, 0f, 0f);
        bag.localScale = new Vector3(1f, 1f, Mathf.Max(0.02f, e));
        bag.localPosition = new Vector3(0f, 0f, -Half + Half * e);
    }
}
