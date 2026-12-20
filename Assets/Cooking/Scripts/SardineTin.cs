using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// A tin of sardines: Use while held peels the lid and spawns the hidden fish (CookFood.SpawnAt) in the tin.
// The lid has no sync of its own: every client opens it once any of its fish is alive (late joiners too).
// lidSegs is a chain of strips (each a child of the one before, the last carries the ring pull), bent from the ring end.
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

    [HideInInspector] public ItemTick tick;   // per-frame _Tick only while the peel plays
    void TickOn() { if (tick != null && !tick.enabled) tick.enabled = true; }
    void TickOff() { if (tick != null && tick.enabled) tick.enabled = false; }
    Quaternion[] rest;
    bool open, done;
    float t;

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
        if (!AnyFishOut())
        {
            // 12-19: only the lid's look: from further than 25 m a slow look is enough
            VRCPlayerApi me = Networking.LocalPlayer;
            bool far = Utilities.IsValid(me) && (me.GetPosition() - transform.position).sqrMagnitude > 625f;
            SendCustomEventDelayedSeconds(nameof(_Poll), far ? 2f + Random.value * 0.5f : 0.3f);
            return;
        }
        open = true; t = 0f; done = false;
        // opened by someone else: heard here too, but not for tins opened before we joined
        if (peelSound != null && Time.timeSinceLevelLoad > 20f) peelSound.Play();
        TickOn();
    }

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
