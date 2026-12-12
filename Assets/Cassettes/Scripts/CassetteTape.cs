using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// A cassette tape: a pickup holding one song. Pressed into (or let go at) a free boombox deck it goes in and hides; after
// an eject it won't go straight back in (1.5 s and 25 cm). Which tape is in which deck is BoomboxState's synced state.
// Behind a padlock (lockedBy) it can't be picked up until the lock opens.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CassetteTape : UdonSharpBehaviour
{
    public CassetteHub hub;
    public int id;                              // index in hub.tapes
    public AudioClip clip;
    public Material label;                      // its label material (the boombox shows it in the deck window)
    public string title = "";
    public Renderer[] bodies;                   // the shell and its two label strips
    public Collider[] cols;
    public CabinLock lockedBy;                  // null: free to take

    int shownBox = -2;
    bool held;
    float ejectedAt = -100f;
    Boombox ejectedFrom;
    bool mustLeave;
    VRC_Pickup pickup;

    VRC_Pickup Pk() { if (pickup == null) pickup = (VRC_Pickup)GetComponent(typeof(VRC_Pickup)); return pickup; }

    void Start() { _Refresh(); }

    void OnEnable() { shownBox = -2; _Refresh(); }

    public bool Open() { return lockedBy == null || lockedBy.IsUnlocked(); }

    // which boombox has this tape in its deck (-1: none), from the boomboxes' synced state
    public int InBox()
    {
        if (hub == null || hub.boxes == null) return -1;
        for (int i = 0; i < hub.boxes.Length; i++) { var b = hub.boxes[i]; if (b != null && b.gameObject.activeInHierarchy && b.Loaded() == id) return i; }
        return -1;
    }

    void CheckLeave()
    {
        if (!mustLeave) return;
        if (ejectedFrom == null || ejectedFrom.slot == null || Vector3.Distance(transform.position, ejectedFrom.slot.position) > 0.25f)
            mustLeave = false;
    }

    // the lock opened (CabinLock.unlocks)
    public void _Unlocked() { shownBox = -2; _Refresh(); }

    // may it go into boombox `b` now? (not straight back in after it came out of it)
    public bool CanGoIn(Boombox b)
    {
        if (Time.time - ejectedAt < 1.5f) return false;
        if (mustLeave && b == ejectedFrom)
        {
            if (b.slot != null && Vector3.Distance(transform.position, b.slot.position) > 0.25f) mustLeave = false;
            else return false;
        }
        return true;
    }

    public override void OnPickup()
    {
        held = true;
        CheckLeave();
        SendCustomEventDelayedFrames(nameof(_HoldCheck), 3);
    }

    public override void OnDrop()
    {
        held = false;
        CheckLeave();
        if (hub != null && InBox() < 0) hub._Dropped(this);
    }

    // while held (local, every 3 frames): pressed into a free deck? then out of the hand and in
    public void _HoldCheck()
    {
        if (!held) return;
        var pk = Pk();
        if (pk == null || !pk.IsHeld) { held = false; return; }
        CheckLeave();
        if (hub != null && InBox() < 0)
        {
            var b = hub._Near(this);
            if (b != null)
            {
                held = false;
                b._Load(this);          // the deck's state first: OnDrop then sees the tape is in
                pk.Drop();
                _Refresh();
                return;
            }
        }
        SendCustomEventDelayedFrames(nameof(_HoldCheck), 3);
    }

    public void _Hold()
    {
        if (InBox() < 0) return;
        var rb = GetComponent<Rigidbody>();
        if (rb != null) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; rb.isKinematic = true; }
    }

    // the ejecting player's client: back out at `pos`, a normal pickup again
    public void _Eject(Vector3 pos, Quaternion rot, Boombox from)
    {
        var sync = GetComponent<ItemSync>();
        if (sync != null) sync.TakeOwn();
        ejectedAt = Time.time; ejectedFrom = from; mustLeave = true;
        _Refresh();
        transform.SetPositionAndRotation(pos, rot);
        var rb = GetComponent<Rigidbody>();
        if (rb != null) { rb.isKinematic = false; rb.position = pos; rb.rotation = rot; rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        if (sync != null) sync.FlagDiscontinuity();
    }

    bool Own() { var sync = GetComponent<ItemSync>(); return sync == null || sync.Mine(); }

    // the shack hands one out (ShackSpawner): clear any old eject lock and refresh
    public void _Reset() { mustLeave = false; ejectedFrom = null; _Refresh(); }

    // show or hide it for the deck it is (or is not) in; the boombox calls this when its deck changes
    public void _Refresh()
    {
        int box = InBox();
        if (shownBox == box) return;
        bool wasHidden = shownBox >= 0;
        shownBox = box;
        bool hidden = box >= 0;
        if (bodies != null) for (int i = 0; i < bodies.Length; i++) if (bodies[i] != null) bodies[i].enabled = !hidden;
        if (cols != null) for (int i = 0; i < cols.Length; i++) if (cols[i] != null) cols[i].enabled = !hidden;
        var pk = Pk();
        if (pk != null) pk.pickupable = !hidden && Open();
        if (hidden && Own())
        {
            _Hold();
            SendCustomEventDelayedFrames(nameof(_Hold), 2);   // after DigLoot / HeldGhost have let go of it on drop
        }
        else if (wasHidden && !hidden && Own())
        {
            var rb = GetComponent<Rigidbody>();
            if (rb != null && (pk == null || !pk.IsHeld)) rb.isKinematic = false;
        }
    }
}
