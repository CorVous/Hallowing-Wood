using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// The camp's wooden hand cart (Cor 12-03: "use the wooden hand cart and add a seat to it, make it so that someone can grab
// the handle to roll it around"). This behaviour sits on the cart's handle, a pickup of its own beside the cart (never a
// child of it: the cart follows the handle, so a child would chase itself). Placed and wired by R6Cart (editor).
//
// While someone holds the handle, their client drives the cart, kinematically, every frame:
//  - the handle's height lifts the shafts: the cart turns about its axle until the crossbar is at the hand's height
//    (between its rest and maxLift degrees above it);
//  - the axle is towed: it moves straight toward the hand until it is the crossbar's reach behind it (a trailer on a
//    hitch: the wheels never slide sideways), so the cart swings round behind the puller;
//  - each wheel sits on the ground under it (terrain, roads, floors, rocks), the axle tilts with the ground across;
//  - a step that is too high, a side slope too steep, water deeper than wading or a wall in the way stops it there;
//    the hand pulling more than dropDistance away from the crossbar lets go.
// Let go, the shafts settle back down onto the ground (their tips rest on it, as the model does). The pose is synced
// (manual, a few times a second while it moves), others ease toward it; a rider in the seat (CampCartSeat, a station on
// the cart) rides along. The cart's body collider is a trigger while it is pulled or ridden, solid at rest. The handle has
// only a trigger collider, so it never drags on anything (and HeldGhost / PickupGroundWatch leave it alone).
// Wheels turn by the distance each hub rolled, on every client.
// Round 33 (Cor 12-04, for the 6 PM event; set up by R9CartRig / R9CartFleet):
//  - the grab bar sits at the shaft tips (gripLocal), invisible (the handle and the seats carry an empty renderer so
//    VRChat draws no highlight box);
//  - up to four seats (CampCartSeat, each a station): `seats` are counted, the body stays a trigger while anyone rides;
//    `riders` (every seat's enter point) are kept upright while the cart moves;
//  - cargo: when the pull starts, the puller's client takes the pickups lying in the bed (OverlapBox on `bed`, once):
//    VRCObjectSync items and loose wood (WoodPiece, its own light sync), at most maxCarry, none that someone holds. It
//    owns them, holds them kinematic where they lay relative to the cart while it moves (and while the shafts settle),
//    then lets them go (physics back on). One a player grabs meanwhile is let go at once. Nothing runs while idle.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class CampCart : UdonSharpBehaviour
{
    public Transform cart;                  // origin on the axle's middle, +Z toward the handle, +Y up
    public Collider body;                   // the cart's own solid box
    public Transform wheelL, wheelR;
    public Transform rider;                 // the seat's station enter point: kept upright (yaw only) while the bed tilts, for comfort in VR
    public Transform[] riders;              // r33: every seat's enter point (rider is riders[0])
    public CampCartSeat[] seats;            // r33: the seats; SeatChanged counts who sits in them
    public Transform bed;                   // r33: the bed's floor frame (origin on the planks' middle, +Y out of them)
    public Vector3 bedBoxCenter = new Vector3(0f, 0.33f, 0f);   // the cargo box, in bed space
    public Vector3 bedBoxHalf = new Vector3(0.41f, 0.33f, 0.81f);
    public int maxCarry = 10;   // r35: 24 carried logs at 4 Hz each came close to a player's network budget
    public LayerMask carryMask = ~((1 << 9) | (1 << 10));       // all but the players
    public Vector3 wheelAxis = Vector3.right;   // the axle, in the wheels' parent space
    public float wheelRadius = 0.34f;
    public float halfTrack = 0.53f;         // axle middle to each wheel
    public Vector3 gripLocal = new Vector3(0f, -0.18f, 1.36f);   // the crossbar's middle, cart space
    public Vector3 tipLocal = new Vector3(0f, -0.33f, 2.0f);     // the shafts' ends, cart space
    public float gripHalfWidth = 0.4f;      // how far along the crossbar a hand can hold off the middle
    public float maxLift = 45f;             // degrees the shafts lift above their rest
    public float frontReach = 1.15f, backReach = 0.5f, wallHeight = 0.45f;   // body ahead of / behind the axle, ray height
    public float lakeLevel = -11f, wadeDepth = 0.3f;
    public float maxStep = 0.25f;           // m the ground may jump under a wheel in one step
    public float maxSideSlope = 0.7f;       // rise over run across the axle
    public float dropDistance = 1.2f;       // hand this far from the crossbar lets go
    public float settleSeconds = 0.45f;
    public float sendInterval = 0.12f;
    public LayerMask groundMask = 1 | (1 << 11) | (1 << 23);   // Default (terrain, roads, floors), Environment, Foliage (rocks, logs)

    [UdonSynced] Vector3 sPos;
    [UdonSynced] Quaternion sRot;
    [UdonSynced] bool sMoving;

    VRCPickup pickup;
    bool inited, held, settling, smoothing, needGrab, gotSync;
    float settleT, settleFrom, sendT, grabLat;
    int seated;
    float spinL, spinR;
    float curGL, curGR; bool haveGround;   // the ground under each wheel, last step
    Vector3 lastHubL, lastHubR;
    RaycastHit[] hits;
    // r33 cargo (the puller's client only)
    Rigidbody cartRb;
    Rigidbody[] carryRb; Transform[] carryT; VRC_Pickup[] carryPk; WoodPiece[] carryWood; ItemSync[] carrySync; bool[] carryKin;
    Vector3[] carryPos; Quaternion[] carryRot;
    int carryN;

    void Init()
    {
        if (inited) return; inited = true;
        pickup = (VRCPickup)GetComponent(typeof(VRCPickup));
        hits = new RaycastHit[16];
        if (maxCarry < 0) maxCarry = 0;
        carryRb = new Rigidbody[maxCarry]; carryT = new Transform[maxCarry]; carryPk = new VRC_Pickup[maxCarry];
        carryWood = new WoodPiece[maxCarry]; carrySync = new ItemSync[maxCarry]; carryKin = new bool[maxCarry]; carryPos = new Vector3[maxCarry]; carryRot = new Quaternion[maxCarry];
        if (cart != null) cartRb = cart.GetComponent<Rigidbody>();
        // r25b #10: only seed the pose from the scene when no synced pose has come in yet (a late joiner's first
        // OnDeserialization can run before Start: it must not be overwritten with the spawn pose)
        if (!gotSync) { sPos = cart.position; sRot = cart.rotation; }
        if (wheelL != null) lastHubL = wheelL.position;
        if (wheelR != null) lastHubR = wheelR.position;
    }

    void Start()
    {
        Init();
        PlaceHandle();
        SetSolid();
    }

    // ---- pickup -----------------------------------------------------------------------------------------------------
    public override void OnPickup()
    {
        Init();
        Networking.SetOwner(Networking.LocalPlayer, gameObject);
        held = true; settling = false; smoothing = false; needGrab = true; haveGround = false;
        sMoving = true; SetSolid();
        CollectCarried();
    }

    public override void OnDrop()
    {
        Init();
        held = false;
        if (Networking.IsOwner(gameObject)) { settling = true; settleT = 0f; settleFrom = Lift(); }
        else { ReleaseCarried(); PlaceHandle(); }
    }

    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        // someone else took the handle: whoever held it before lets go
        if (player != null && !player.isLocal)
        {
            settling = false;
            if (held && pickup != null) { held = false; pickup.Drop(); }
            ReleaseCarried();
        }
        // handed to us because the puller left mid-pull: put it down
        else if (player != null && player.isLocal && !held && sMoving) { settling = true; settleT = 0f; settleFrom = Lift(); }
    }

    // ---- the seat (CampCartSeat) ------------------------------------------------------------------------------------
    public void SeatChanged(bool sitting, VRCPlayerApi player)
    {
        Init();
        // r33: count the riders (several seats); without a seat list, count up and down
        if (seats != null && seats.Length > 0)
        {
            int n = 0;
            for (int i = 0; i < seats.Length; i++) if (seats[i] != null && seats[i].occupied) n++;
            seated = n;
        }
        else seated = Mathf.Max(0, seated + (sitting ? 1 : -1));
        SetSolid();
        // the puller climbing in with the handle in hand would tow themselves
        if (sitting && player != null && player.isLocal && held && pickup != null) pickup.Drop();
    }

    // ---- sync -------------------------------------------------------------------------------------------------------
    public override void OnDeserialization()
    {
        // a never-sent pose (all zero) is no pose
        if (sRot.x != 0f || sRot.y != 0f || sRot.z != 0f || sRot.w != 0f) gotSync = true;
        Init();
        if (!gotSync) return;
        if (Networking.IsOwner(gameObject)) return;
        if ((cart.position - sPos).sqrMagnitude > 4f)
        {
            // far off (a late joiner): straight to the pose
            cart.SetPositionAndRotation(sPos, sRot);
            lastHubL = wheelL != null ? wheelL.position : Vector3.zero; lastHubR = wheelR != null ? wheelR.position : Vector3.zero;
            PlaceHandle();
        }
        smoothing = true;
        SetSolid();
    }

    void Send(bool moving)
    {
        sPos = cart.position; sRot = cart.rotation; sMoving = moving;
        sendT = 0f;
        RequestSerialization();
    }

    // ---- every frame (after the hands have moved the pickup) --------------------------------------------------------
    public override void PostLateUpdate()
    {
        if (!inited) return;
        float dt = Time.deltaTime;
        if (held)
        {
            if (!Networking.IsOwner(gameObject)) { held = false; if (pickup != null) pickup.Drop(); ReleaseCarried(); return; }
            Follow(dt);
            MoveCarried();
            Spin();
            sendT += dt;
            if (sendT >= sendInterval) Send(true);
            return;
        }
        if (settling)
        {
            Settle(dt);
            if (settling) MoveCarried();
            Spin();
            PlaceHandle();
            return;
        }
        if (smoothing)
        {
            float k = 1f - Mathf.Exp(-12f * dt);
            Vector3 p = Vector3.Lerp(cart.position, sPos, k);
            Quaternion q = Quaternion.Slerp(cart.rotation, sRot, k);
            bool done = (p - sPos).sqrMagnitude < 1e-6f && Quaternion.Angle(q, sRot) < 0.1f;
            if (done) { p = sPos; q = sRot; smoothing = false; }
            cart.SetPositionAndRotation(p, q);
            if (done) SetSolid();
            Spin();
            PlaceHandle();
        }
    }

    // ---- towing -----------------------------------------------------------------------------------------------------
    void Follow(float dt)
    {
        Vector3 a = cart.position;
        Vector3 hand = transform.position;
        Vector3 fwd = Heading();
        Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
        if (needGrab)
        {
            // where along the crossbar the hand took it (VRChat may or may not snap the handle to the hand)
            needGrab = false;
            grabLat = Mathf.Clamp(Vector3.Dot(hand - cart.TransformPoint(gripLocal), right), -gripHalfWidth, gripHalfWidth);
        }
        Vector3 target = hand - right * grabLat;

        // the shafts' lift from the hand's height: the crossbar on a circle round the axle
        float gy = gripLocal.y, gz = gripLocal.z;
        float gr = Mathf.Sqrt(gy * gy + gz * gz);
        float phi0 = Mathf.Atan2(gy, gz);
        float rest = RestLift(a, fwd);
        float lift = Mathf.Asin(Mathf.Clamp((target.y - a.y) / gr, -1f, 1f)) * Mathf.Rad2Deg - phi0 * Mathf.Rad2Deg;
        lift = Mathf.Clamp(lift, rest, rest + maxLift);
        float reach = gr * Mathf.Cos(phi0 + lift * Mathf.Deg2Rad);

        // the axle towed straight toward the hand, the crossbar's reach behind it
        Vector3 d = target - a; d.y = 0f;
        float dist = d.magnitude;
        Vector3 nf = dist > 0.2f ? d / dist : fwd;
        Vector3 na = new Vector3(target.x - nf.x * reach, a.y, target.z - nf.z * reach);
        Vector3 nr = new Vector3(nf.z, 0f, -nf.x);

        bool moved = false;
        float gl = 0f, gR = 0f;
        Vector3 move = na - a; move.y = 0f;
        if (move.sqrMagnitude > 1e-8f || Vector3.Angle(nf, fwd) > 0.05f)
        {
            if (!haveGround)
            {
                Vector3 r0 = Flat(cart.right);
                curGL = GroundY(a - r0 * halfTrack, a.y - wheelRadius); if (curGL < -9999f) curGL = a.y - wheelRadius;
                curGR = GroundY(a + r0 * halfTrack, a.y - wheelRadius); if (curGR < -9999f) curGR = a.y - wheelRadius;
                haveGround = true;
            }
            float curL = curGL, curR = curGR;
            gl = GroundY(na - nr * halfTrack, curL);
            gR = GroundY(na + nr * halfTrack, curR);
            bool ok = gl > -9999f && gR > -9999f;
            if (ok && (Mathf.Abs(gl - curL) > maxStep || Mathf.Abs(gR - curR) > maxStep)) ok = false;           // a ledge, a floor, a wall foot
            if (ok && Mathf.Abs(gl - gR) > maxSideSlope * 2f * halfTrack) ok = false;                           // too steep across
            if (ok && Mathf.Min(gl, gR) < lakeLevel - wadeDepth) ok = false;                                    // deeper than wading
            if (ok && move.sqrMagnitude > 1e-8f && Blocked(a, move, nr, Mathf.Min(gl, gR))) ok = false;         // a wall, a tree, a rock face
            moved = ok;
        }
        if (moved)
        {
            na.y = (gl + gR) * 0.5f + wheelRadius;
            curGL = gl; curGR = gR;
            Vector3 ax = new Vector3(nr.x * 2f * halfTrack, gR - gl, nr.z * 2f * halfTrack).normalized;
            Vector3 up = Vector3.Cross(nf, ax);
            Quaternion q = Quaternion.LookRotation(nf, up) * Quaternion.AngleAxis(-lift, Vector3.right);
            cart.SetPositionAndRotation(na, q);
        }
        else
        {
            // stuck: still lift and lower the shafts where it stands
            Vector3 baseUp = Vector3.Cross(fwd, cart.right); if (baseUp.y < 0.1f) baseUp = Vector3.up;
            cart.rotation = Quaternion.LookRotation(fwd, baseUp) * Quaternion.AngleAxis(-lift, Vector3.right);
        }
        // pulled too far from it (stuck, a fall, a respawn): let go
        Vector3 grip = cart.TransformPoint(gripLocal) + Flat(cart.right) * grabLat;
        if ((hand - grip).sqrMagnitude > dropDistance * dropDistance && pickup != null) pickup.Drop();
    }

    // anything solid between the body and where it is going (rays at body height from the axle's middle and both
    // wheels, as far as the body reaches that way)
    bool Blocked(Vector3 a, Vector3 move, Vector3 nr, float groundY)
    {
        float len = move.magnitude;
        Vector3 dir = move / len;
        float ahead = Vector3.Dot(dir, Heading()) >= 0f ? frontReach : backReach;
        float y = groundY + wallHeight;
        for (int i = -1; i <= 1; i++)
        {
            Vector3 o = new Vector3(a.x, y, a.z) + nr * (halfTrack * 0.9f * i);
            int n = Physics.RaycastNonAlloc(o, dir, hits, len + ahead, groundMask, QueryTriggerInteraction.Ignore);
            for (int k = 0; k < n && k < hits.Length; k++)
            {
                Collider c = hits[k].collider;
                if (c == null || c == body) continue;
                if (hits[k].normal.y > 0.7f) continue;   // a gentle rise, not a wall: the wheels' ground check handles it
                return true;
            }
        }
        return false;
    }

    // the shafts' lift (degrees) that rests their ends on the ground in front, for an axle at `a` heading `fwd`
    float RestLift(Vector3 a, Vector3 fwd)
    {
        float tr = Mathf.Sqrt(tipLocal.y * tipLocal.y + tipLocal.z * tipLocal.z);
        float phiT = Mathf.Atan2(tipLocal.y, tipLocal.z);
        Vector3 tip = a + fwd * tipLocal.z;
        float g = GroundY(tip, a.y - wheelRadius);
        if (g < -9999f) return 0f;
        float lift = (Mathf.Asin(Mathf.Clamp((g - a.y) / tr, -1f, 1f)) - phiT) * Mathf.Rad2Deg;
        return Mathf.Clamp(lift, -25f, 25f);
    }

    // the shafts' current lift above flat (degrees), from the cart's pitch
    float Lift() { return Mathf.Asin(Mathf.Clamp(cart.forward.y, -1f, 1f)) * Mathf.Rad2Deg; }

    // ---- let go: the shafts come down onto the ground --------------------------------------------------------------
    void Settle(float dt)
    {
        settleT += dt;
        float t = Mathf.Clamp01(settleT / settleSeconds);
        t = t * t * (3f - 2f * t);
        Vector3 fwd = Heading();
        float rest = RestLift(cart.position, fwd);
        float lift = Mathf.Lerp(settleFrom, rest, t);
        Vector3 ax = cart.right;
        Vector3 baseUp = Vector3.Cross(fwd, ax); if (baseUp.y < 0.1f) baseUp = Vector3.up;
        cart.rotation = Quaternion.LookRotation(fwd, baseUp) * Quaternion.AngleAxis(-lift, Vector3.right);
        if (settleT >= settleSeconds)
        {
            settling = false;
            MoveCarried();
            ReleaseCarried();
            Send(false);
            SetSolid();
        }
    }

    // ---- looks ------------------------------------------------------------------------------------------------------
    void Spin()
    {
        Quaternion upright = Quaternion.LookRotation(Heading(), Vector3.up);
        if (riders != null && riders.Length > 0) { for (int i = 0; i < riders.Length; i++) if (riders[i] != null) riders[i].rotation = upright; }
        else if (rider != null) rider.rotation = upright;
        if (wheelL != null)
        {
            Vector3 h = wheelL.position;
            spinL = (spinL + Vector3.Dot(h - lastHubL, cart.forward) / wheelRadius * Mathf.Rad2Deg) % 360f;
            lastHubL = h;
            wheelL.localRotation = Quaternion.AngleAxis(spinL, wheelAxis);
        }
        if (wheelR != null)
        {
            Vector3 h = wheelR.position;
            spinR = (spinR + Vector3.Dot(h - lastHubR, cart.forward) / wheelRadius * Mathf.Rad2Deg) % 360f;
            lastHubR = h;
            wheelR.localRotation = Quaternion.AngleAxis(spinR, wheelAxis);
        }
    }

    // the handle back on the crossbar (when nobody here holds it)
    void PlaceHandle()
    {
        if (held) return;
        transform.SetPositionAndRotation(cart.TransformPoint(gripLocal), cart.rotation);
    }

    void SetSolid()
    {
        if (body == null) return;
        bool ghost = held || settling || seated > 0 || sMoving || smoothing;
        if (body.isTrigger != ghost) body.isTrigger = ghost;
    }

    // ---- r33 cargo: the pickups lying in the bed ride along while it is pulled -------------------------------------
    // once, when the pull starts: what lies in the bed now (not held, at most maxCarry) becomes ours and kinematic
    void CollectCarried()
    {
        if (carryN > 0 || bed == null || carryT == null || maxCarry <= 0) return;   // still carrying from a quick re-grab: keep that
        Collider[] cs = Physics.OverlapBox(bed.TransformPoint(bedBoxCenter), bedBoxHalf, bed.rotation, carryMask, QueryTriggerInteraction.Ignore);
        if (cs == null) return;
        VRCPlayerApi me = Networking.LocalPlayer;
        for (int i = 0; i < cs.Length && carryN < maxCarry; i++)
        {
            Collider c = cs[i];
            if (c == null) continue;
            Rigidbody r = c.attachedRigidbody;
            if (r == null || r == cartRb) continue;
            GameObject go = r.gameObject;
            if (go == gameObject) continue;
            bool dup = false;
            for (int k = 0; k < carryN; k++) if (carryRb[k] == r) { dup = true; break; }
            if (dup) continue;
            VRC_Pickup pk = (VRC_Pickup)go.GetComponent(typeof(VRC_Pickup));
            if (pk != null && pk.IsHeld) continue;
            WoodPiece w = go.GetComponent<WoodPiece>();
            ItemSync isy = go.GetComponent<ItemSync>();   // 12-06: items sync through ItemSync
            if (w == null && isy == null) continue;
            if (isy != null && isy.held) continue;
            if (w != null && (w.Held || !w.isLive || w.isSplit || w.stuckAxe != null)) continue;
            Transform t = go.transform;
            carryRb[carryN] = r; carryT[carryN] = t; carryPk[carryN] = pk; carryWood[carryN] = w; carrySync[carryN] = isy; carryKin[carryN] = r.isKinematic;
            carryPos[carryN] = cart.InverseTransformPoint(t.position);
            carryRot[carryN] = Quaternion.Inverse(cart.rotation) * t.rotation;
            if (w != null) w.CartHold();
            else
            {
                isy.TakeOwn();
                if (!r.isKinematic) { r.velocity = Vector3.zero; r.angularVelocity = Vector3.zero; }
                r.isKinematic = true;
                isy.Carry(true);   // its pose goes out while the cart carries it
            }
            carryN++;
        }
        if (carryN > 0) Debug.Log("[Cart] carrying " + carryN + " things in the bed");
    }

    // every frame of the pull and the settle: each carried thing where it lay in the bed
    void MoveCarried()
    {
        for (int i = 0; i < carryN; i++)
        {
            Transform t = carryT[i];
            if (t == null) continue;
            VRC_Pickup pk = carryPk[i];
            WoodPiece cw = carryWood[i];   // r10: firewood is driven by its chunk-synced `who`, not object ownership
            ItemSync cs = carrySync[i];
            bool mine = cw != null ? cw.Mine() : (cs != null ? cs.Mine() : Networking.IsOwner(t.gameObject));
            if ((pk != null && pk.IsHeld) || !mine) { LetGo(i); continue; }   // someone took it
            Rigidbody r = carryRb[i];
            if (r != null && !r.isKinematic) r.isKinematic = true;
            t.SetPositionAndRotation(cart.TransformPoint(carryPos[i]), cart.rotation * carryRot[i]);
        }
    }

    void LetGo(int i)
    {
        Transform t = carryT[i];
        carryT[i] = null;
        if (t != null)
        {
            WoodPiece w = carryWood[i];
            if (w != null) w.CartRelease();
            else if (carrySync[i] != null && carrySync[i].Mine())
            {
                Rigidbody r = carryRb[i];
                VRC_Pickup pk = carryPk[i];
                if (r != null && !(pk != null && pk.IsHeld))
                {
                    r.isKinematic = carryKin[i];
                    if (!carryKin[i]) { r.velocity = Vector3.zero; r.angularVelocity = Vector3.zero; }
                }
                carrySync[i].Carry(false);
            }
        }
        carryRb[i] = null; carryWood[i] = null; carrySync[i] = null; carryPk[i] = null;
    }

    // the cart came to rest (or the handle went to someone else): physics back on for everything carried
    void ReleaseCarried()
    {
        if (carryT == null) return;
        int n = carryN;
        for (int i = 0; i < n; i++) LetGo(i);
        carryN = 0;
        if (n > 0) Debug.Log("[Cart] let go of the cargo");
    }

    // ---- ground -----------------------------------------------------------------------------------------------------
    // the highest upward-facing surface under (p.x, p.z) from a little above `refY` (so a table top, a branch or a roof
    // overhead never counts), not the cart's own; -99999 when none
    float GroundY(Vector3 p, float refY)
    {
        float top = refY + maxStep + 0.3f;
        int n = Physics.RaycastNonAlloc(new Vector3(p.x, top, p.z), Vector3.down, hits, maxStep + 0.3f + 3f, groundMask, QueryTriggerInteraction.Ignore);
        float best = -99999f;
        for (int i = 0; i < n && i < hits.Length; i++)
        {
            RaycastHit h = hits[i];
            if (h.collider == null || h.collider == body || h.normal.y < 0.3f) continue;
            if (h.point.y > best) best = h.point.y;
        }
        return best;
    }

    // r25b #11: the way the cart heads, from the axle (cart.right: the shafts' lift turns about it, so it never
    // changes it). Flattening cart.forward instead leaks a little yaw when the axle is tilted across a slope and the
    // shafts are lifted (atan(sin roll * tan lift)), and rebuilding the pose from it every frame spun the cart.
    Vector3 Heading() { return Flat(Vector3.Cross(cart.right, Vector3.up)); }

    Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        float m = v.magnitude;
        return m > 1e-4f ? v / m : Vector3.forward;
    }
}
