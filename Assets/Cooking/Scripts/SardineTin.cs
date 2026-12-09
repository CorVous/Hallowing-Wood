using UdonSharp;
using UnityEngine;

// A tin of sardines (Cor 12-03 #15). The tin itself is a CookVessel on the same object (it takes only "sardine" food back);
// this peels its lid back on Use while held and lets the little fish out: each fish is a CookFood that sat hidden in the
// scene (alive = false) until the opener's client wakes it with CookFood.SpawnAt, which takes it and syncs it, lying in
// the tin. The lid needs no sync of its own: every client opens it as soon as any of its fish is alive, so a late joiner
// sees an opened tin open too. Nothing closes a tin again.
// The lid is a chain of strips across the tin (lidSegs[0] hinged on the tin at the far end, every next strip a child of
// the one before, lidSegs[n-1] carrying the ring pull). Peeling bends the joints from the ring end back, so the lid lifts
// at the ring and rolls up over the far end.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class SardineTin : UdonSharpBehaviour
{
    public CookVessel tin;
    public CookFood[] fish;
    public Vector3[] fishSpot;          // tin-local: where each fish lies when the tin opens
    public float[] fishYaw;             // degrees about the tin's up (head and tail alternate)
    public Transform[] lidSegs;
    public Vector3 peelAxis = Vector3.right;   // each strip's own frame; + lifts the ring end
    public float bend = 30f, firstBend = 22f, peelTime = 1.2f;
    public AudioSource peelSound;

    [HideInInspector] public ItemTick tick;   // r10 (12-05 perf): frames only while in use (see ItemTick)
    void TickOn() { if (tick != null && !tick.enabled) tick.enabled = true; }
    void TickOff() { if (tick != null && tick.enabled) tick.enabled = false; }
    Quaternion[] rest;
    bool open, done;
    float t, pollT;

    void Start()
    {
        rest = new Quaternion[lidSegs.Length];
        for (int i = 0; i < lidSegs.Length; i++) rest[i] = lidSegs[i].localRotation;
        SendCustomEventDelayedSeconds(nameof(_Poll), 0.3f);
    }

    // closed: look every 0.3 s whether someone else opened it (its fish came alive)
    public void _Poll()
    {
        if (open) return;
        if (!AnyFishOut()) { SendCustomEventDelayedSeconds(nameof(_Poll), 0.3f); return; }
        open = true; t = 0f; done = false;
        // r25b: someone else opened it: their peel is heard here too (not the tins opened before we joined)
        if (peelSound != null && Time.timeSinceLevelLoad > 20f) peelSound.Play();
        TickOn();
    }

    // was Update (r10): the peel, while it plays
    public void _Tick()
    {
        if (!open || done) { TickOff(); return; }
        t = Mathf.Min(1f, t + Time.deltaTime / peelTime);
        Pose(t);
        if (t >= 1f) { done = true; TickOff(); }
    }

    bool AnyFishOut()
    {
        for (int i = 0; i < fish.Length; i++) if (fish[i] != null && fish[i].alive) return true;
        return false;
    }

    // joint i bends from the ring end (the last strip) back to the hinge, each over three strips' worth of the time
    void Pose(float k)
    {
        int n = lidSegs.Length;
        float s = k * (n + 2);
        for (int i = 0; i < n; i++)
        {
            float p = Mathf.Clamp01((s - (n - 1 - i)) / 3f);
            p = p * p * (3f - 2f * p);
            float a = (i == 0 ? firstBend : bend) * p;
            lidSegs[i].localRotation = rest[i] * Quaternion.AngleAxis(a, peelAxis);
        }
    }

    public override void OnPickupUseDown() { Open(); }

    public void Open()
    {
        if (open) return;
        open = true; t = 0f; done = false; TickOn();
        if (peelSound != null) peelSound.Play();
        for (int i = 0; i < fish.Length; i++)
        {
            CookFood f = fish[i];
            if (f == null || f.alive) continue;
            Vector3 at = i < fishSpot.Length ? fishSpot[i] : Vector3.zero;
            float yaw = i < fishYaw.Length ? fishYaw[i] : 0f;
            f.SpawnAt(transform.TransformPoint(at), transform.rotation * Quaternion.Euler(0f, yaw, 0f), tin, 0f);
        }
    }
}
