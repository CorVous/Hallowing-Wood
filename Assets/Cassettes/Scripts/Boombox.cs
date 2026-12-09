using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// A boombox (Poly Haven "Boombox", CC0) that plays cassette tapes (Cor 12-03). Press a tape you are holding into its tape
// deck and it is taken from your hand and goes in (CassetteTape's hold check; letting go of it at the deck works too);
// it plays at once from the boombox's own 3D sound (full within ~10 m, fading out to ~60 m); one tape at a time. Use
// while holding the boombox, or its Eject button while it stands somewhere, pops the tape out in front of the deck and
// stops the song. At the end of the song it stops; the tape stays in until ejected. Which tape is in and when its song
// started are synced on BoomboxState (a child with Manual sync), so a late joiner hears the same moment. Behind a padlock
// (lockedBy, the lake cabin's) it cannot be picked up or used until the lock is open (CabinLock.unlocks).
// Sits beside its VRC Pickup and VRCObjectSync, holds no synced values itself (sync mode None). Nothing per frame.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class Boombox : UdonSharpBehaviour
{
    public CassetteHub hub;
    public int id;                              // index in hub.boxes
    public BoomboxState state;
    public AudioSource source;
    public Transform slot;                      // the tape deck
    public Transform ejectPoint;                // where an ejected tape comes out
    public float reach = 0.22f;                 // letting go of a tape this near the deck puts it in
    public float pressReach = 0.1f;             // a held tape this near the deck is taken in
    public Renderer deckLabel;                  // the loaded tape's label, shown in the deck window
    public BoomboxButton ejectButton;
    public CabinLock lockedBy;

    int shownLoaded = -2, shownStart, token, endToken;

    void Start() { _Unlocked(); _Apply(); }

    void OnEnable() { shownLoaded = -2; if (source != null) _Apply(); }

    void OnDisable()
    {
        if (source != null && source.isPlaying) source.Stop();
        var was = TapeAt(shownLoaded);
        shownLoaded = -2;
        if (was != null) was._Refresh();
    }

    public int Loaded() { return state != null ? state.loaded : -1; }

    public bool Open() { return lockedBy == null || lockedBy.IsUnlocked(); }

    public bool Free() { return Loaded() < 0 && Open(); }

    // pickupable once its lock (if any) is open: Start, and the lock's call when it opens
    public void _Unlocked()
    {
        var pk = (VRC_Pickup)GetComponent(typeof(VRC_Pickup));
        if (pk != null) pk.pickupable = Open();
        _Button();
    }

    // the inserting player's client: tape `t` went in
    public void _Load(CassetteTape t)
    {
        if (state == null) return;
        state._Set(t.id, Networking.GetServerTimeInMilliseconds());
    }

    public override void OnPickupUseDown() { _Eject(); }

    public void _Eject()
    {
        int k = Loaded();
        if (k < 0 || !Open() || hub == null || hub.tapes == null || state == null) return;
        state._Set(-1, 0);
        if (k < hub.tapes.Length && hub.tapes[k] != null)
        {
            var e = ejectPoint != null ? ejectPoint : transform;
            hub.tapes[k]._Eject(e.position, e.rotation, this);
        }
    }

    CassetteTape TapeAt(int k) { return hub != null && hub.tapes != null && k >= 0 && k < hub.tapes.Length ? hub.tapes[k] : null; }

    void _Button() { if (ejectButton != null) ejectButton.DisableInteractive = Loaded() < 0 || !Open(); }

    public void _Apply()
    {
        if (source == null || state == null) return;
        int loaded = state.loaded, startMs = state.startMs;
        if (shownLoaded == loaded && shownStart == startMs) return;
        // the tape that came out and the one that went in show / hide themselves
        var was = TapeAt(shownLoaded);
        shownLoaded = loaded; shownStart = startMs;
        if (was != null) was._Refresh();
        var t = TapeAt(loaded);
        if (t != null) t._Refresh();
        token++;
        _Button();
        if (deckLabel != null)
        {
            deckLabel.enabled = t != null && t.label != null;
            if (t != null && t.label != null) deckLabel.sharedMaterial = t.label;
        }
        if (t == null || t.clip == null) { if (source.isPlaying) source.Stop(); return; }
        if (!gameObject.activeInHierarchy) { shownLoaded = -2; return; }
        float len = t.clip.length;
        float pos = (Networking.GetServerTimeInMilliseconds() - startMs) * 0.001f;
        if (pos < 0f) pos = 0f;
        if (pos >= len - 0.05f) { if (source.isPlaying) source.Stop(); return; }   // over before we came
        if (source.clip != t.clip) { source.Stop(); source.clip = t.clip; }
        if (!source.isPlaying) source.Play();
        source.time = pos;
        endToken = token;
        SendCustomEventDelayedSeconds(nameof(_End), len - pos + 0.25f);
    }

    public void _End()
    {
        if (endToken != token) return;      // ejected or reloaded since
        if (source == null || !source.isPlaying || state == null) return;
        var t = TapeAt(shownLoaded);
        if (t != null && t.clip != null)
        {
            float elapsed = (Networking.GetServerTimeInMilliseconds() - shownStart) * 0.001f;
            if (elapsed >= 0f && elapsed < t.clip.length - 0.1f) return;   // stale timer from an earlier song
        }
        source.Stop();
    }
}
