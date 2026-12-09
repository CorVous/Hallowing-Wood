using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// Splitting axe. The blade is a trigger collider on the axe. When the person holding it swings the blade into a round
// or a half of firewood, wherever it lies (ground, stump, rock, the woodpile; not while someone holds the piece), the
// piece either splits or the axe sticks in it. The chance to split rises with blade speed: a gentle tap always sticks,
// a hard swing almost always splits (Cor 12-02 #4: "Just make it so that they can be split anywhere"; the old rule
// needed a ChopBlock* collider under the piece, and some builds had none, so every swing stuck).
// The piece has to stand on end to split (Cor 12-03 r31: "the wood kind of has to be sitting vertically to be able to
// chop it"): its grain within uprightAngle of vertical (WoodPiece.Tilt). A piece lying on its side never splits; a hard
// enough swing into it sticks the axe, like a swing that wasn't hard enough.
// The hand holds the handle near its end (VRCPickup Grip orientation on the child "Grip", placed by the R9Chop patch,
// which also fits the axe's colliders to the handle and head).
// Besides the trigger, every frame of a fast swing sweeps a sphere from the blade's last position to its new one, so a
// swing that jumps through a thin half between two physics steps still lands.
// A stuck axe stays put (kinematic) until someone grabs it again.
// r31 (Cor 12-04: an axe on the dock, two leaning on the river bridge, one by the roadside shed): `stuck` is public so
// the scene can start an axe "stuck" with nothing (its Rigidbody kinematic). It then rests exactly where it was placed,
// leaning or lying, until the first grab: OnPickup -> Unstick lets it go, as for an axe pulled out of a log. A DigLoot
// can't do this for an axe: its drop check would let go of an axe that just stuck into a log (StickInto drops it).
// Boarded doors (Cor 12-03 r31: "you have to use an axe on the door"): a blade hit on a plank of a CabinBoards goes to
// CabinBoards.Chop with the blade speed; the boards decide (loosen, knock off). The axe never sticks in a plank.
// 12-06: no sync of its own: the pose and `stuck` (s0) ride on the axe's ItemSync
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class Axe : UdonSharpBehaviour
{

    // 12-06 ItemSync (Cor: one item sync script, a type script for the rest): driver checks go through the item's ItemSync
    ItemSync isync; bool isyncSought;
    ItemSync ISync() { if (!isyncSought) { isyncSought = true; isync = GetComponent<ItemSync>(); } return isync; }
    bool IOwn() { ItemSync s = ISync(); return s != null ? s.Mine() : Networking.IsOwner(gameObject); }
    void ITake() { ItemSync s = ISync(); if (s != null) s.TakeOwn(); else if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }
    public Transform blade;               // a point at the middle of the cutting edge
    public float minSpeed = 1.5f;         // m/s: slower than this does nothing
    public float sureSpeed = 5f;          // m/s: this fast always splits (was 7: a firm VR chop is about 4-6 m/s)
    public float bladeRadius = 0.05f;     // the swept check's sphere (the trigger's own radius)
    public float uprightAngle = 28f;      // degrees: a piece whose grain leans further than this from vertical doesn't split
    public LayerMask blockMask = ~0;      // only for the debug log now: what the piece lies on

    public bool stuck;                    // synced through ItemSync.s0       // set in the scene too (r31): placed axes start held still until grabbed
    Vector3 lastPos; Vector3 bladeVel;
    VRCPickup pickup; ItemSync sync; Rigidbody rb;
    public void _ItemNet() { ItemSync s = ISync(); if (s != null && !s.Mine()) stuck = s.s0 != 0; }
    public void _ItemOwner() { }
    WoodPiece stuckPiece;                 // the piece it is stuck in (only on the client that stuck it, while it owns the axe)
    Vector3 stuckLocal;                   // the blade in that piece's space when it stuck
    float cooldown;

    void Start()
    {
        pickup = (VRCPickup)GetComponent(typeof(VRCPickup));
        sync = GetComponent<ItemSync>();
        rb = GetComponent<Rigidbody>();
        lastPos = blade.position;
    }

    [HideInInspector] public ItemTick tick;   // r10 (12-06): frames only while in my hand, stuck in a log, or cooling down
    void TickOn() { if (tick != null && !tick.enabled) { tick.enabled = true; lastPos = blade.position; } }

    bool Mine() { return pickup != null && pickup.IsHeld && pickup.currentPlayer == Networking.LocalPlayer; }

    // was Update (r10)
    public void _Tick()
    {
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        Vector3 now = blade.position;
        var v = (now - lastPos) / dt;
        bladeVel = Vector3.Lerp(bladeVel, v, 0.6f);   // a little smoothing against frame jitter
        if (cooldown > 0) cooldown -= Time.deltaTime;
        if (stuckPiece != null)
        {
            // someone else took the axe since (pulled it out, or this client lost ownership): forget the old log, so
            // picking that log up later can't free the axe from wherever it is now
            if (!stuck || !IOwn()) ForgetPiece();
            // a remote player picked up, split, burnt or moved the log it is stuck in: the axe falls free
            else if (stuckPiece.Held || stuckPiece.isSplit || !stuckPiece.isLive
                     || (stuckPiece.transform.TransformPoint(stuckLocal) - now).sqrMagnitude > 0.15f * 0.15f)
                Unstick();
        }
        // swept check: only for the holder, only during a fast swing (no cost while the axe hangs at your side)
        bool mine = Mine();
        if (cooldown <= 0 && mine && bladeVel.magnitude >= minSpeed) Sweep(lastPos, now);
        lastPos = now;
        if (!mine && stuckPiece == null && cooldown <= 0 && tick != null) tick.enabled = false;
    }

    void Sweep(Vector3 from, Vector3 to)
    {
        Vector3 d = to - from; float len = d.magnitude;
        if (len < 1e-4f) return;
        RaycastHit[] hits = Physics.SphereCastAll(from, bladeRadius, d / len, len, ~0, QueryTriggerInteraction.Ignore);
        float best = 1e9f; Collider hitCol = null;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || hits[i].distance <= 0f || hits[i].distance >= best) continue;   // 0: already inside at the start (the trigger had its say)
            // the wood's collider sits on the pickup root with WoodPiece; a door plank's on the plank under its CabinBoards
            if (c.GetComponent<WoodPiece>() == null && c.GetComponentInParent<CabinBoards>() == null) continue;
            best = hits[i].distance; hitCol = c;
        }
        if (hitCol != null) Hit(hitCol, "sweep");
    }

    // from the blade's trigger (AxeBlade)
    public void BladeHit(Collider other) { Hit(other, "trigger"); }

    void Hit(Collider other, string via)
    {
        if (!Mine() || cooldown > 0 || other == null) return;
        var piece = other.GetComponent<WoodPiece>();
        if (piece == null) piece = other.GetComponentInParent<WoodPiece>();
        if (piece == null)
        {
            CabinBoards boards = other.GetComponentInParent<CabinBoards>();
            if (boards != null) HitBoard(boards, other, via);
            return;
        }
        if (!piece.choppable) return;
        float speed = bladeVel.magnitude;
        if (speed < 0.5f) return;   // resting the axe on a log: not a hit, no log spam
        string result;
        if (piece.Held) result = "held (ignored)";
        else if (speed < minSpeed) result = "too slow";
        else
        {
            cooldown = 0.35f;
            float chance = Mathf.InverseLerp(minSpeed, sureSpeed, speed);
            bool can = piece.CanSplit;
            float tilt = piece.Tilt();
            bool upright = tilt <= uprightAngle;
            if (can && upright && Random.value < chance) { piece.Split(bladeVel); result = "split"; }
            else
            {
                StickInto(piece);
                if (!can) result = "stuck (does not split)";
                else if (!upright) result = "stuck (not standing up: " + tilt.ToString("F0") + " deg from vertical)";
                else result = "stuck (chance " + chance.ToString("F2") + ")";
            }
        }
        Debug.Log("[Wood] blade hit " + piece.gameObject.name + " speed " + speed.ToString("F1") + " block " + Under(piece.transform) + " via " + via + ": " + result);
    }

    // a plank nailed over a door: the boards decide what the hit does; a short cooldown either way, no sticking
    void HitBoard(CabinBoards boards, Collider plank, string via)
    {
        float speed = bladeVel.magnitude;
        if (speed < 0.5f) return;   // resting the axe on a plank
        cooldown = 0.35f;
        int r = boards.Chop(plank, speed);
        string result = "not a plank";
        if (r == 3) result = "knocked off";
        else if (r == 2) result = "loosened";
        else if (r == 1) result = "too slow";
        Debug.Log("[Wood] blade hit door plank " + plank.gameObject.name + " speed " + speed.ToString("F1") + " via " + via + ": " + result);
    }

    // what the piece lies on, for the log only
    string Under(Transform piece)
    {
        var col = piece.GetComponent<Collider>();
        Vector3 o = col != null ? col.bounds.center : piece.position;
        float h = col != null ? col.bounds.extents.y + 0.15f : 0.4f;
        RaycastHit hit;
        if (Physics.Raycast(o, Vector3.down, out hit, h, blockMask, QueryTriggerInteraction.Ignore) && hit.collider != null) return hit.collider.gameObject.name;
        return "none";
    }

    void StickInto(WoodPiece piece)
    {
        ForgetPiece();
        ITake();
        pickup.Drop();
        stuck = true;
        stuckPiece = piece; TickOn();
        stuckLocal = piece.transform.InverseTransformPoint(blade.position);
        rb.isKinematic = true;
        if (sync != null) { sync.s0 = 1; sync.SetKinematic(true); }
        piece.stuckAxe = this;
    }

    void ForgetPiece()
    {
        if (stuckPiece != null && stuckPiece.stuckAxe == this) stuckPiece.stuckAxe = null;
        stuckPiece = null;
    }

    // a log (picked up, split or burnt here) lets go of the axe stuck in it: only if this axe is still stuck in that log
    public void Release(WoodPiece piece)
    {
        if (piece == null || piece != stuckPiece) { if (piece != null && piece.stuckAxe == this) piece.stuckAxe = null; return; }
        Unstick();
    }

    public void Unstick()
    {
        ForgetPiece();
        if (!stuck) return;
        ITake();
        stuck = false;
        rb.isKinematic = false;
        if (sync != null) { sync.s0 = 0; sync.SetKinematic(false); }
    }

    // a short grace after grabbing: wrenching the axe out of a log must not count as a new hit
    public override void OnPickup() { Unstick(); lastPos = blade.position; bladeVel = Vector3.zero; cooldown = 0.5f; TickOn(); }
}
