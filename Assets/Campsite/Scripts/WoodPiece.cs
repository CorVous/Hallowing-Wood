using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// A loose pickup on the forest floor: a piece of firewood, a stick or a pine cone.
// Firewood can be split with the axe wherever it lies (not while held), but only standing on end (Cor 12-03 r31: "the wood
// kind of has to be sitting vertically"): Axe asks Tilt(), the angle of the piece's length axis (`lengthAxis`, local) from
// straight up or down. Every split makes exactly two pieces (Cor 12-03 r31: "just make it so that it just splits into
// two"): a round into two halves, a half into two quarters, a quarter into two eighths, an eighth into two sixteenths.
// Only the sixteenths are kindling (Cor 12-03 r31: "only kindling once you've split it into sixteenths"): they burn like
// the forest sticks and catch from a match or the lighter; eighths burn like quarter logs and need a fire to catch.
// Rounds, halves and quarters are pre-placed (inactive) siblings (`splitInto`); they appear where this piece is and get
// pushed apart across the split. Eighths and sixteenths are not pre-placed per quarter (that would be hundreds more
// pickups): they come from two shared pools of inactive pieces. A quarter's `kindling` array is the eighths' pool, an
// eighth's is the sixteenths' pool (the field keeps its old name so the scene's wiring survives). A piece with a pool
// takes the first two free ones (not live, not shown) and puts them where its two wedges were (restOffset /
// restRotation hold the two wedges' poses). Until round 31 a quarter made three kindling sticks at once, because it had
// three wedge poses: that was the "three pieces all at once". Not enough free pieces in the pool: the piece doesn't
// split (the axe sticks). A pooled piece (`pooled`) that splits goes back to its pool, and so does burnt-up wood
// (FireManager Consume: isLive false). A pooled piece that comes back calls FireManager.Fresh (`fire`) so it shows no
// char from its last time on a fire. Sticks, cones and sixteenths (no splitInto, no pool) don't split.
// Ground (round 6 #1): a dropped piece that ends up under the ground (pushed in while held, or thrown into it) is lifted
// onto the surface: on drop by this pickup's HeldGhost (and again here, whatever order the two drop events run in), and
// once more when it comes to rest if its middle is still under the terrain.
// 12-06 (Cor: "One item sync script, with each type of item getting their own script for other aspects"): the pose,
// the holder and the hand-follow are the piece's ItemSync, like every other item; this script keeps only what is wood:
// splitting, pools, burning, and isLive / isSplit, which ride in ItemSync.s0 (bit 1 live, bit 2 split). "Owner" below
// means ItemSync's driver (Mine / TakeOwn), not VRChat object ownership. Free-form: no snapping.
// Round 33 (hand cart cargo): a piece lying in a cart's bed when someone starts pulling it is carried (CartHold: the
// puller drives it, kinematic, ItemSync.Carry sends its pose while it rides) until the cart settles (CartRelease:
// physics back on, followed to rest as after a drop).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class WoodPiece : UdonSharpBehaviour
{
    public bool choppable = true;          // the axe bites into it (firewood); false for sticks and cones
    public WoodPiece[] splitInto;          // 0 or 2 pieces
    public Vector3[] restOffset;           // each split piece's position in this piece's local space
    public Quaternion[] restRotation;      // ... and rotation
    public Vector3 splitNormal = Vector3.right;   // local axis the halves separate along
    public WoodPiece[] kindling;           // the shared pool this piece splits into (quarters: the eighths, eighths: the sixteenths); splitInto empty, restOffset/restRotation per piece
    public bool pooled;                    // an eighth or a sixteenth: splitting it (or burning it) puts it back in its pool
    public Vector3 lengthAxis = Vector3.forward;   // local axis along the grain (the log's length): it must stand near vertical to split
    public FireManager fire;               // pooled kindling: told when the piece comes back fresh
    public bool isSplit;
    public bool isLive = true;       // false for pieces that have not been split out yet
    [HideInInspector] public ItemSync sync;   // set by R10WoodItemSync

    [HideInInspector] public Axe stuckAxe;
    [HideInInspector] public bool carried;  // r33: riding in a hand cart's bed (CampCart moves it; this client owns it)
    Rigidbody rb; HeldGhost ghost; bool restChecked, restLoop;
    int shownActive = -1;

    public bool CanSplit => !isSplit && ((splitInto != null && splitInto.Length > 0) || (restRotation != null && restRotation.Length > 0 && FreeCount() >= restRotation.Length));
    public bool Held => sync != null && sync.held;   // someone holds it (synced): the axe leaves a held piece alone

    // ItemSync's driver, in place of VRChat object ownership
    public bool Mine() { return sync != null && sync.Mine(); }
    public void TakeOwn() { if (sync != null) sync.TakeOwn(); }
    // isLive / isSplit into ItemSync.s0 and send (a pose change sends through ItemSync itself)
    void Send() { if (sync == null) return; sync.s0 = (isLive ? 1 : 0) | (isSplit ? 2 : 0); sync.Send(); }

    // ItemSync: another client's state arrived
    public void _ItemNet()
    {
        if (sync == null || sync.Mine()) return;
        isLive = (sync.s0 & 1) != 0; isSplit = (sync.s0 & 2) != 0;
        ApplyActive();
    }
    public void _ItemOwner() { }

    void Start() { rb = GetComponent<Rigidbody>(); ghost = GetComponent<HeldGhost>(); if (sync == null) sync = GetComponent<ItemSync>(); ApplyActive(); Wake(splitInto); Wake(kindling); }

    // Pieces not split out yet start as inactive objects in the scene, and an inactive object neither sends nor receives
    // its sync: a remote player's split would never show here. So every client switches them on at load (hidden: no mesh,
    // no collider, not pickupable, kinematic; ApplyActive) and they follow their synced isLive / isSplit from then on.
    // Rounds wake their halves, halves their quarters, quarters the shared kindling pool (8 sets, 60 kindling: ~120 idle
    // objects with no per-frame code).
    void Wake(WoodPiece[] ps)
    {
        if (ps == null) return;
        for (int i = 0; i < ps.Length; i++)
        {
            WoodPiece p = ps[i];
            if (p == null || p.gameObject.activeSelf) continue;
            p.gameObject.SetActive(true);
            p.ApplyActive();
        }
    }

    void OnEnable()
    {
        if (fire != null && isLive && !isSplit) fire.Fresh(transform);
    }

    // degrees between the grain and straight up (or down: either end may stand on the block), 0 standing, 90 lying
    public float Tilt()
    {
        Vector3 a = transform.TransformDirection(lengthAxis);
        if (a.sqrMagnitude < 1e-8f) return 90f;
        return Mathf.Acos(Mathf.Clamp01(Mathf.Abs(Vector3.Dot(a.normalized, Vector3.up)))) * Mathf.Rad2Deg;
    }

    // how many pieces of the pool are free (not live, not shown)
    int FreeCount()
    {
        if (kindling == null) return 0;
        int n = 0;
        for (int i = 0; i < kindling.Length; i++) { WoodPiece k = kindling[i]; if (k != null && !k.isLive) n++; }
        return n;
    }

    // the first free piece of the pool, or null (none, or this piece has no pool)
    WoodPiece FreeKindling()
    {
        if (kindling == null || restRotation == null || restRotation.Length == 0) return null;
        for (int i = 0; i < kindling.Length; i++)
        {
            WoodPiece k = kindling[i];
            if (k != null && !k.isLive) return k;
        }
        return null;
    }

    // lift the piece out of the ground if it is in it; true when it moved
    bool Unbury()
    {
        if (ghost == null) ghost = GetComponent<HeldGhost>();
        if (ghost == null) return false;
        return ghost.SettleOnGround(transform, ghost.solid);
    }

    // Keep the root GameObject active so VRChat Manual sync always sends RequestSerialization and receives OnDeserialization.
    // Toggle child visuals, colliders, pickupable and Rigidbody instead.
    public void ApplyActive()
    {
        bool show = isLive && !isSplit;
        int want = show ? 1 : 0;
        if (shownActive == want) return;
        bool wasHidden = shownActive == 0;
        shownActive = want;
        for (int i = 0; i < transform.childCount; i++) transform.GetChild(i).gameObject.SetActive(show);
        Collider[] cols = GetComponents<Collider>();
        for (int i = 0; i < cols.Length; i++) if (cols[i] != null) cols[i].enabled = show;
        VRC_Pickup pk = (VRC_Pickup)GetComponent(typeof(VRC_Pickup));
        if (pk != null) { if (!show && pk.IsHeld) pk.Drop(); pk.pickupable = show; }
        if (rb == null) rb = GetComponent<Rigidbody>();
        if (!show && rb != null)
        {
            if (!rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            rb.isKinematic = true;
        }
        if (show && wasHidden && fire != null) fire.Fresh(transform);
    }

    public void Consume()
    {
        TakeOwn();
        if (stuckAxe != null) { stuckAxe.Release(this); stuckAxe = null; }
        isLive = false;
        ApplyActive();
        Send();
    }

    // once it lies still after a drop or a push: if its middle is under the terrain (it went in while held, or was thrown
    // into it), put it back on the surface once (restChecked stops a loop if the lift does not take)
    void StartRest() { restChecked = false; if (!restLoop) { restLoop = true; SendCustomEventDelayedSeconds(nameof(_RestCheck), 1f); } }

    public void _RestCheck()
    {
        restLoop = false;
        if (!Mine() || !isLive || isSplit || Held || restChecked || carried) return;
        if (rb == null) rb = GetComponent<Rigidbody>();
        if (rb != null && !rb.isKinematic && !rb.IsSleeping()) { restLoop = true; SendCustomEventDelayedSeconds(nameof(_RestCheck), 1f); return; }
        restChecked = true;
        if (ghost == null) ghost = GetComponent<HeldGhost>();
        if (ghost == null) return;
        Collider c = GetComponent<Collider>();
        Vector3 mid = c != null ? c.bounds.center : transform.position;
        float ty = ghost.TerrainY(mid.x, mid.z);
        if (ty > -9999f && mid.y < ty && Unbury())
        {
            Debug.Log("[Wood] " + gameObject.name + " was under the ground at rest: lifted");
            Pushed(Vector3.zero, Vector3.zero);
            restChecked = true;
        }
    }

    public override void OnPickup()
    {
        carried = false;
        if (rb != null) rb.isKinematic = false;
        // lifting a log with the axe stuck in it frees the axe
        if (stuckAxe != null) { stuckAxe.Release(this); stuckAxe = null; }
    }

    public override void OnDrop()
    {
        if (!Mine()) return;
        Unbury();   // HeldGhost.OnDrop does this too; whichever runs first lifts it, the other finds nothing to do
        StartRest();
    }

    // r33: a hand cart's puller carries this piece in the bed (CampCart moves it every frame while it is carried)
    public void CartHold()
    {
        carried = true;
        TakeOwn();
        if (rb == null) rb = GetComponent<Rigidbody>();
        if (rb != null)
        {
            if (!rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            rb.isKinematic = true;
        }
        if (sync != null) sync.Carry(true);
    }

    // r33: the cart settled: physics back on, sent and followed to rest (not when someone holds it now)
    public void CartRelease()
    {
        if (!carried) return;
        carried = false;
        if (sync != null) sync.carried = false;
        if (!Mine() || !isLive || isSplit) return;
        VRC_Pickup pk = (VRC_Pickup)GetComponent(typeof(VRC_Pickup));
        if (pk != null && pk.IsHeld) return;
        Pushed(Vector3.zero, Vector3.zero);
    }

    // called by the axe's holder when a fast enough swing lands on this piece, wherever it lies
    public void Split(Vector3 worldHitDir)
    {
        if (!CanSplit) return;
        var me = Networking.LocalPlayer;
        TakeOwn();
        var n = transform.TransformDirection(splitNormal);
        Vector3 v = rb != null ? rb.velocity : Vector3.zero;
        if (splitInto == null || splitInto.Length == 0) { SplitKindling(me, v); return; }
        for (int i = 0; i < splitInto.Length; i++)
        {
            var p = splitInto[i];
            p.TakeOwn();
            p.transform.SetPositionAndRotation(transform.TransformPoint(restOffset[i]), transform.rotation * restRotation[i]);
            p.isLive = true; p.isSplit = false;
            p.gameObject.SetActive(true);
            p.ApplyActive();
            p.Pushed(v + n * (i == 0 ? -1.1f : 1.1f) + Vector3.up * 0.6f, transform.TransformDirection(Vector3.forward) * (i == 0 ? 2f : -2f));
        }
        Done();
    }

    // a quarter into two eighths, an eighth into two sixteenths: two pieces from the pool, each where its wedge was,
    // pushed apart (each away from the other) and a little outward. Takes both or none: CanSplit checked the pool has two.
    void SplitKindling(VRCPlayerApi me, Vector3 v)
    {
        int n = restRotation.Length;
        if (FreeCount() < n) return;
        // the wedges' middles point along their local +x, away from the log's axis; their average is this piece's middle
        Vector3 mid = Vector3.zero;
        for (int j = 0; j < n; j++) mid += transform.rotation * restRotation[j] * Vector3.right;
        mid /= n;
        int got = 0;
        for (int j = 0; j < n; j++)
        {
            WoodPiece p = FreeKindling();
            if (p == null) break;
            p.TakeOwn();
            Quaternion r = transform.rotation * restRotation[j];
            Vector3 at = transform.TransformPoint(restOffset != null && j < restOffset.Length ? restOffset[j] : Vector3.zero);
            p.transform.SetPositionAndRotation(at, r);
            p.isLive = true; p.isSplit = false;
            p.gameObject.SetActive(true);
            p.ApplyActive();
            Vector3 apart = (r * Vector3.right) - mid;
            if (apart.sqrMagnitude > 1e-6f) apart = apart.normalized;
            p.Pushed(v + apart * 0.9f + (r * Vector3.right) * 0.25f + Vector3.up * 0.5f, (r * Vector3.forward) * (j == 0 ? 1.5f : -1.5f));
            got++;
        }
        if (got == 0) return;
        Done();
        Debug.Log("[Wood] " + gameObject.name + " split into " + got + " from its pool");
    }

    // after a split: free the axe, hide this piece. A pre-placed piece stays split for good; a pooled one goes back to
    // its pool (not live) so a later split can use it again.
    void Done()
    {
        if (stuckAxe != null) { stuckAxe.Release(this); stuckAxe = null; }
        if (pooled) { isLive = false; isSplit = false; }
        else isSplit = true;
        ApplyActive();
        Send();
    }

    // a freshly split piece flying off: send where it starts, then follow it until it rests
    public void Pushed(Vector3 velocity, Vector3 spin)
    {
        TakeOwn();   // r10: whoever pushes it drives it
        if (rb == null) rb = GetComponent<Rigidbody>();
        if (rb != null) { rb.isKinematic = false; rb.velocity = velocity; rb.angularVelocity = spin; }
        if (sync != null) { sync.s0 = (isLive ? 1 : 0) | (isSplit ? 2 : 0); sync.FlagDiscontinuity(); }
        StartRest();
    }
}
