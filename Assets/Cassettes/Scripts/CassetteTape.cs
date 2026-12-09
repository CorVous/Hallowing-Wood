using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// A cassette tape (Cor 12-03, the tapes stretch goal): a synced pickup that holds one song. It does not play on its own:
// press it into a boombox's tape deck while holding it and it is taken from your hand and goes in (every few frames while
// held, CassetteHub._Near; letting go of it at the deck works too, CassetteHub._Dropped); the boombox plays it, and the
// boombox's Use (or its Eject button) pops it back out as a normal pickup. Right after it comes out it will not go
// straight back in: it waits 1.5 s and must first leave that deck (25 cm). While it is in a deck it is hidden and still
// where it went in (no collider, kinematic, not pickupable). Which tape is in which deck is the boombox's synced state
// (BoomboxState), so this behaviour syncs nothing itself; its pose is the VRCObjectSync's. A tape in a dig box is held
// there by DigLoot. A tape behind a padlock (lockedBy, the lake cabin's) cannot be picked up until that lock's synced
// state is unlocked: the lock calls _Unlocked on it (CabinLock.unlocks), and Start checks the lock too.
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
        var pk = (VRC_Pickup)GetComponent(typeof(VRC_Pickup));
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
        var pk = (VRC_Pickup)GetComponent(typeof(VRC_Pickup));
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
