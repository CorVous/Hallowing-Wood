using UdonSharp;
using UnityEngine;

// The lid of a buried metal box (DigSite). This object is the lid's hinge (its pivot on the back top edge) and carries
// the lid's collider: Use/Interact on it once the box is dug out opens it (DigSite.OpenBox, synced, stays open). The lid
// swings back over half a second; a late joiner sees it open at once. No Update: a delayed-frame loop runs while it
// moves.
// r34 (Cor 12-04 "make the iron boxes pick-up-able with the contents inside them"): `carry` (DigBoxCarry, on the
// MetalBox, set by R9BoxCarry) hears when the box is dug out (it becomes a pickup) and when it is opened (its contents
// stop riding along in the box's hierarchy). Null on a box R9BoxCarry did not touch: nothing changes there.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class DigBox : UdonSharpBehaviour
{
    public DigSite site;
    public Collider lidCollider;
    public float openAngle = -108f;      // about the hinge's local x
    public AudioSource sound;
    public AudioClip openClip;
    public DigBoxCarry carry;            // r34: the box as a pickup (null: a fixed box, as before)

    bool open, moving, ready;
    float startTime;
    Quaternion closedRot; bool haveClosed;

    void Init() { if (haveClosed) return; haveClosed = true; closedRot = transform.localRotation; }

    void Start() { Init(); }

    public override void Interact() { if (site != null) site.OpenBox(); }

    // dug out or not: the lid can be used only once the box is uncovered, and only while it is shut
    public void SetReady(bool r)
    {
        ready = r;
        Apply();
        if (carry != null) carry.SetReady(r);
    }

    void Apply()
    {
        bool usable = ready && !open;
        if (lidCollider != null) lidCollider.enabled = ready;
        DisableInteractive = !usable;
    }

    public void ShowOpen(bool o, bool live)
    {
        Init();
        open = o;
        Apply();
        if (o && carry != null) carry.Opened(live);
        if (!o) { transform.localRotation = closedRot; return; }
        if (!live) { transform.localRotation = closedRot * Quaternion.Euler(openAngle, 0f, 0f); return; }
        if (sound != null && openClip != null) { sound.pitch = Random.Range(0.95f, 1.05f); sound.PlayOneShot(openClip, 0.9f); }
        startTime = Time.time;
        if (!moving) { moving = true; SendCustomEventDelayedFrames(nameof(_Step), 1); }
    }

    public void _Step()
    {
        float t = Mathf.Clamp01((Time.time - startTime) / 0.5f);
        float a = 1f - (1f - t) * (1f - t) * (1f - t);
        // a little bounce at the end, as a stiff metal hinge stops
        float b = t > 0.8f ? Mathf.Sin((t - 0.8f) / 0.2f * Mathf.PI) * 0.04f : 0f;
        transform.localRotation = closedRot * Quaternion.Euler(openAngle * (a - b), 0f, 0f);
        if (t < 1f) SendCustomEventDelayedFrames(nameof(_Step), 1);
        else { moving = false; transform.localRotation = closedRot * Quaternion.Euler(openAngle, 0f, 0f); }
    }
}
