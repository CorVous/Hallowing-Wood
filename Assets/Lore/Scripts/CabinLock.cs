using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// The padlock on the lake cabin's door (Cor 12-03: "put a padlock on that lakeside cabin, with a key"; the key is dug
// up in the fairy ring by the big tree). While it is locked the door (CabinDoor.lockedBy) only rattles. The key
// (LoreKey) held to the padlock, or Used near it, unlocks it for everyone: the shackle springs up and turns open, the
// padlock drops onto the deck and the door then works as usual. Synced once per instance; late joiners see it lying
// open. No Update: a short delayed-frame loop runs only while it moves.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class CabinLock : UdonSharpBehaviour
{
    public CabinDoor door;
    public Transform padlock;        // the lock (pivot at the hang point inside the shackle's bow)
    public Transform shackle;        // the shackle's pivot (on one leg): lifts and turns open
    public Transform keyhole;        // where the key goes (LoreKey measures to it)
    public Vector3 dropPos;          // world pose of the padlock lying on the deck
    public Quaternion dropRot;
    public float shackleLift = 0.012f, shackleTurn = 110f;
    public AudioSource sound;
    public AudioClip rattleClip, openClip;
    public string doorText = "Door";
    public UdonSharpBehaviour[] unlocks;   // things inside usable only once this is open (R8Cassettes: a tape, a boombox): _Unlocked
    [UdonSynced] bool unlocked;

    bool shown, moving, ready;
    float startTime, joinedAt;
    Vector3 hangPos, shackleClosedPos;
    Quaternion hangRot, shackleClosedRot;

    void Init()
    {
        if (ready) return;
        ready = true;
        hangPos = padlock.position; hangRot = padlock.rotation;
        shackleClosedPos = shackle.localPosition; shackleClosedRot = shackle.localRotation;
    }

    void Start() { Init(); joinedAt = Time.time; }

    public bool IsUnlocked() { return unlocked; }

    // the key holder's client
    public void Unlock()
    {
        if (unlocked) return;
        if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject);
        unlocked = true;
        RequestSerialization();
        Show();
    }

    public override void OnDeserialization() { Show(); }

    // the locked door was tried: a rattle and a little jiggle of the lock
    public void Rattle()
    {
        if (unlocked) return;
        if (sound != null && rattleClip != null) { sound.pitch = Random.Range(0.92f, 1.08f); sound.PlayOneShot(rattleClip, 0.8f); }
        Init();
        if (!moving) padlock.rotation = hangRot * Quaternion.Euler(0f, 0f, Random.Range(8f, 14f) * (Random.value < 0.5f ? -1f : 1f));
        SendCustomEventDelayedSeconds(nameof(_Settle), 0.12f);
    }

    public void _Settle() { if (!moving && !unlocked) padlock.rotation = hangRot; }

    void Show()
    {
        if (shown == unlocked) return;
        shown = unlocked;
        if (!unlocked) return;
        Init();
        if (door != null) door.SetLocked(false, doorText);
        if (unlocks != null) for (int i = 0; i < unlocks.Length; i++) if (unlocks[i] != null) unlocks[i].SendCustomEvent("_Unlocked");
        // a player joining long after it was opened: no show, it simply lies there
        if ((joinedAt == 0f || Time.time - joinedAt < 8f) && !Networking.IsOwner(gameObject)) { Finish(); return; }
        if (sound != null && openClip != null) { sound.pitch = 1f; sound.PlayOneShot(openClip, 1f); }
        startTime = Time.time;
        if (!moving) { moving = true; SendCustomEventDelayedFrames(nameof(_Step), 1); }
    }

    public void _Step()
    {
        float t = Time.time - startTime;
        // 0-0.3 s the shackle springs up and turns; 0.55-1.1 s the padlock falls to the deck, turning onto its back
        float a = Mathf.Clamp01(t / 0.3f);
        a = 1f - (1f - a) * (1f - a);
        shackle.localPosition = shackleClosedPos + Vector3.up * (shackleLift * a);
        shackle.localRotation = shackleClosedRot * Quaternion.Euler(0f, shackleTurn * a, 0f);
        float f = Mathf.Clamp01((t - 0.55f) / 0.55f);
        padlock.position = Vector3.Lerp(hangPos, dropPos, f * f);
        padlock.rotation = Quaternion.Slerp(hangRot, dropRot, Mathf.Clamp01(f * 1.4f));
        if (t < 1.1f) SendCustomEventDelayedFrames(nameof(_Step), 1);
        else Finish();
    }

    void Finish()
    {
        moving = false;
        shackle.localPosition = shackleClosedPos + Vector3.up * shackleLift;
        shackle.localRotation = shackleClosedRot * Quaternion.Euler(0f, shackleTurn, 0f);
        padlock.SetPositionAndRotation(dropPos, dropRot);
    }
}
