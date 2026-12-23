using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// The sardine tin: take the ring and pull, and the lid rolls back with the hand (Use on the tin does it too). The fish
// can be taken once it is most of the way open.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LabTin : UdonSharpBehaviour
{
    public LabDish dish; public ItemTick tick; public ItemSync isync; public LabRing ring; public Transform[] strips; public Vector3 axis = Vector3.right; public float bend = 30, firstBend = 22; public Vector3 pullFrom, pullDir = Vector3.forward; public float pullLength = .11f; public AudioSource sound;
    [HideInInspector] public float open; float shown, sentAt; Quaternion[] rest; bool auto_, ringHeld;
    void Start() { Ready(); Pose(0); dish.locked = true; }
    void Ready() { if (rest != null) return; rest = new Quaternion[strips.Length]; for (int i = 0; i < strips.Length; i++) rest[i] = strips[i].localRotation; }
    public void _ItemOwner() { }
    public void _ItemNet() { open = isync.f0; tick.enabled = true; }
    public override void OnPickupUseDown() { isync.TakeOwn(); auto_ = true; Peel(); tick.enabled = true; }
    public void _RingHeld() { isync.TakeOwn(); ringHeld = true; Peel(); tick.enabled = true; }
    public void _RingFree() { ringHeld = false; Send(); }
    void Peel() { if (open < .9f && sound != null && !sound.isPlaying) sound.Play(); }
    void Send() { isync.f0 = open; isync.Send(); sentAt = Time.time; }
    public void _Tick()
    {
        if (ringHeld) { float t = Vector3.Dot(transform.InverseTransformPoint(ring.transform.position) - pullFrom, pullDir) / pullLength; if (t > open) { open = Mathf.Min(1, Mathf.MoveTowards(open, t, Time.deltaTime * 2.2f)); if (open > .04f) dish._Open(); ring._Buzz(); if (Time.time > sentAt + .2f) Send(); } }
        if (auto_) { open = Mathf.Min(1, open + Time.deltaTime * .9f); if (open > .04f) dish._Open(); if (open >= 1) { auto_ = false; Send(); } }
        shown = Mathf.MoveTowards(shown, open, Time.deltaTime * 3); Pose(shown); if (shown == open && !ringHeld && !auto_) tick.enabled = false;
        bool lk = open < .7f; if (lk != dish.locked) { dish.locked = lk; dish._Members(); for (int i = 0; i < dish.nMem; i++) dish.mem[i]._Seat(); }
    }
    void Pose(float k) { Ready(); int n = strips.Length; float s = k * (n + 2); for (int i = 0; i < n; i++) { float p = Mathf.Clamp01((s - (n - 1 - i)) / 3f); p = p * p * (3 - 2 * p); strips[i].localRotation = rest[i] * Quaternion.AngleAxis((i == 0 ? firstBend : bend) * p, axis); } }
    public void _Reset() { if (open == 0 && !ringHeld) return; isync.TakeOwn(); open = 0; auto_ = false; Send(); tick.enabled = true; }
}
