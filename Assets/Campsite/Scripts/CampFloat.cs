using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon.Common;

// Things that float on the lake (Cor 12-03: "make the pool noodle and innertube float on water? as well as have the
// innertube be able to be sat in"). On the root of a synced pickup (Rigidbody + VRCObjectSync + VRCPickup + HeldGhost):
// Placeholders/PH_innertube and Placeholders/PH_pool_noodle. Placed and wired by R9Float (editor).
//
// Only the owner simulates (VRCObjectSync shows everyone else the pose). Not held and in the lake (SwimPlayer's depth
// grid says there is water under it, and it is down at the surface), physics gets, as accelerations:
//  - buoyancy: gravity cancelled at the float height (waterLevel + ride * halfThick), a spring around it (period ~1.2 s)
//    with damping, fading out over `band` above the surface (so a throw splashes in and bobs up), plus a slow bob;
//  - drag in the water, a very slow drift (Perlin direction, a few cm/s), a slow yaw spin;
//  - righting: the tube's local up (either way up: a donut has no top) toward a gently tilting vertical, the noodle's
//    length toward level; the other two axes damped;
//  - the shore: in water shallower than keepDepth it is pushed toward deeper water (along the depth grid's slope), so
//    it doesn't beach itself; a paddling rider can still bring it in.
// On land (no water under it, or resting on something above the surface: the dock) it is a plain pickup.
// Cost: a 4 Hz tick near the lake (1 Hz away from it: one grid lookup) and a FixedUpdate that returns at once unless
// this client owns it, it is in the water and nobody holds it. Two of these in the world.
//
// The tube's seat (CampFloatSeat, a VRCStation on a child): Interact "Sit in the tube". The rider takes ownership, so
// their client drives the tube; the station rides with it. On the water the rider paddles slowly with the move stick
// (along the head's look, flattened; paddleSpeed top speed) and the tube sits a little deeper and stops spinning; on
// land it is stood upright on the ground and just stays put. While someone sits in it nobody can grab it. Getting out
// (jump): on the water they drop into the hole, a little under the surface, and SwimPlayer takes them (swimming); in
// water too shallow to swim they stand on the bottom; on land they step out over the front rim.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CampFloat : UdonSharpBehaviour
{
    [Header("Water (set by R9Float)")]
    public SwimPlayer swim;                  // waterLevel + DepthAt (the lake's baked depth grid)
    public Vector3 floatCenter;              // local: the middle of the floating body (the ring's / the capsule's centre)
    public float halfThick = 0.16f;          // m: the tube's minor radius, the noodle's radius
    public float outerRadius = 0.6f;         // m: centre to the outside of the rim (the exit on land)
    public float rideFree = 0.35f;           // the centre sits this many halfThicks above the surface (inflated: high)
    public float rideSeated = -0.2f;         // ... with someone sitting in it
    public float band = 0.34f;               // m: buoyancy fades in over this, and it is also the spring's length
    public float damping = 3.2f;             // 1/s on the vertical speed in the water
    public float waterDrag = 0.8f;           // 1/s on the horizontal speed in the water
    public float bobAmp = 0.015f;            // m
    public float bobPeriod = 3.4f;           // s
    public float tiltDeg = 3f;               // the righting target wobbles this much
    public float spinDeg = 4f;               // deg/s slow yaw spin (none with a rider)
    public float driftAccel = 0.025f;        // m/s^2: terminal ~3 cm/s
    public float keepDepth = 0.6f;           // m: shallower than this, pushed toward deeper water
    public float shorePush = 0.35f;          // m/s^2 at the very edge
    public float righting = 12f;             // 1/s^2 per radian
    public float rightingDamp = 3.5f;        // 1/s on the tilting spin
    public int keep;                         // 0: local up vertical (tube), 1: levelAxis level (noodle)
    public Vector3 levelAxis = Vector3.right;

    [Header("Rider (tube only)")]
    public Transform seatEnter;              // the station's enter point (the rider faces its +z)
    public Transform seatExit;               // the station's exit point: placed by this script while someone rides
    public float paddleSpeed = 0.7f;         // m/s top speed on the stick
    public float exitUnder = 0.3f;           // m under the surface the rider is let out on the water
    public LayerMask groundMask = 1 | (1 << 11) | (1 << 23);

    Rigidbody rb;
    VRCPickup pickup;
    ItemSync sync;
    float waterLevel;
    bool ready, held, owner, near, wet, occupied, riderLocal;
    float depth;
    Vector3 shore;
    float seed, phase, spinSign;
    float moveH, moveV;

    void Start()
    {
        Init();
        SendCustomEventDelayedSeconds(nameof(_Tick), 1f + Random.Range(0f, 1f));
    }

    void Init()
    {
        if (ready) return; ready = true;
        rb = GetComponent<Rigidbody>();
        pickup = (VRCPickup)GetComponent(typeof(VRCPickup));
        sync = GetComponent<ItemSync>();
        if (swim != null) waterLevel = swim.waterLevel;
        // stable per object, the same on every client (only the owner uses them)
        Vector3 p0 = transform.position;
        seed = Mathf.Abs(p0.x * 0.37f + p0.z * 0.61f) % 97f;
        phase = seed;
        spinSign = ((int)seed) % 2 == 0 ? 1f : -1f;
        owner = Own();
    }

    bool Own() { return sync != null ? sync.Mine() : Networking.IsOwner(gameObject); }

    // ---- slow check: is it near the water, who owns it, which way is deeper --------------------------------------------
    public void _Tick()
    {
        Init();
        float next = 1f;
        if (swim != null)
        {
            Vector3 c = Refresh();
            if (near) next = 0.25f;
            // 12-06 ItemSync: a float on the water never comes to rest: the driver keeps its pose going out
            if (near && owner && !held && sync != null) sync.Follow();
            if (riderLocal) { next = 0.25f; PlaceExit(c); }
        }
        SendCustomEventDelayedSeconds(nameof(_Tick), next);
    }

    // near the water? who owns it, which way is deeper. Also run at once on a drop, a seat change and an ownership
    // change (r25b #12: carried from land onto the lake, the 1 s tick left `near` false and it sank for up to a second)
    Vector3 Refresh()
    {
        Vector3 c = transform.TransformPoint(floatCenter);
        owner = Own();
        if (swim == null) return c;
        depth = swim.DepthAt(c);
        near = depth > 0.02f && c.y < waterLevel + 2f;
        shore = Vector3.zero;
        if (near)
        {
            if (depth < keepDepth)
            {
                float s = 0.8f;
                float gx = swim.DepthAt(c + new Vector3(s, 0f, 0f)) - swim.DepthAt(c - new Vector3(s, 0f, 0f));
                float gz = swim.DepthAt(c + new Vector3(0f, 0f, s)) - swim.DepthAt(c - new Vector3(0f, 0f, s));
                Vector3 g = new Vector3(gx, 0f, gz);
                if (g.sqrMagnitude > 1e-6f) shore = g.normalized * (shorePush * (1f - depth / keepDepth));
            }
        }
        else wet = false;
        TickSet();
        return c;
    }

    // ---- the owner's water physics -----------------------------------------------------------------------------------------
    // 12-06 perf: no FixedUpdate of its own; ItemFixedTick calls this only while the float is near the water and this
    // client drives it (Refresh switches it), so floats on land cost nothing per physics step
    [HideInInspector] public ItemFixedTick fixedTick;
    void TickSet() { if (fixedTick == null) return; bool want = near && owner && !held; if (fixedTick.enabled != want) fixedTick.enabled = want; }
    public void _FixedTick()
    {
        if (!near || held || !owner || rb == null || rb.isKinematic) return;
        Vector3 c = transform.TransformPoint(floatCenter);
        float t = Time.time;
        float bob = bobAmp * Mathf.Sin(t * 6.2832f / bobPeriod + phase) * (occupied ? 0.6f : 1f);
        float target = waterLevel + halfThick * (occupied ? rideSeated : rideFree) + bob;
        float e = target - c.y;
        if (e < -band) { wet = false; return; }   // above the water: still falling in, or resting on the dock
        wet = true;

        Vector3 v = rb.velocity;
        float g = -Physics.gravity.y;
        float ay = Mathf.Clamp(g * (1f + e / band), 0f, 3f * g) - damping * v.y;
        float ax = -waterDrag * v.x, az = -waterDrag * v.z;
        float ang = Mathf.PerlinNoise(t * 0.013f, seed) * 12.566f;
        ax += Mathf.Cos(ang) * driftAccel + shore.x;
        az += Mathf.Sin(ang) * driftAccel + shore.z;
        if (riderLocal)
        {
            Quaternion look = Networking.LocalPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).rotation;
            Vector3 f = look * Vector3.forward; f.y = 0f;
            if (f.sqrMagnitude > 1e-4f)
            {
                f.Normalize();
                Vector3 r = new Vector3(f.z, 0f, -f.x);
                Vector3 wish = f * moveV + r * moveH;
                if (wish.sqrMagnitude > 1f) wish.Normalize();
                ax += wish.x * paddleSpeed * waterDrag;
                az += wish.z * paddleSpeed * waterDrag;
            }
        }
        rb.AddForce(new Vector3(ax, ay, az), ForceMode.Acceleration);

        // righting toward a gently wobbling vertical (or level), a slow spin about the vertical
        float tilt = tiltDeg * (occupied ? 0.35f : 1f);
        Quaternion wob = Quaternion.Euler(tilt * Mathf.Sin(t * 0.9f + phase), 0f, tilt * Mathf.Sin(t * 0.67f + phase * 1.7f));
        Vector3 torque;
        if (keep == 0)
        {
            Vector3 up = transform.up;
            Vector3 want = wob * Vector3.up;
            if (!occupied && Vector3.Dot(up, Vector3.up) < 0f) want = -want;   // upside down floats as well
            torque = Vector3.Cross(up, want) * righting;
        }
        else
        {
            Vector3 a = transform.TransformDirection(levelAxis);
            Vector3 flat = new Vector3(a.x, 0f, a.z);
            if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
            Vector3 want = wob * flat.normalized;
            torque = Vector3.Cross(a, want) * righting;
        }
        Vector3 w = rb.angularVelocity;
        float spin = occupied ? 0f : spinDeg * spinSign * Mathf.Deg2Rad;
        torque += new Vector3(-w.x * rightingDamp, (spin - w.y) * 1.5f, -w.z * rightingDamp);
        rb.AddTorque(torque, ForceMode.Acceleration);
    }

    // ---- pickup / ownership ------------------------------------------------------------------------------------------------
    public override void OnPickup() { held = true; wet = false; TickSet(); }
    public override void OnDrop() { Init(); held = false; Refresh(); }
    // ItemSync: the driver changed
    public void _ItemOwner()
    {
        Init();
        Refresh();
        // r25b: the rider drives the tube; if anyone else ended up owning it while we sit in it, take it back
        if (riderLocal && !owner) { if (sync != null) sync.TakeOwn(); owner = true; }
    }

    // the rider's stick (only used while this client rides)
    public override void InputMoveHorizontal(float value, UdonInputEventArgs args) { moveH = riderLocal ? value : 0f; }
    public override void InputMoveVertical(float value, UdonInputEventArgs args) { moveV = riderLocal ? value : 0f; }

    // ---- the seat (CampFloatSeat), on every client -----------------------------------------------------------------------------
    public void SeatChanged(bool sitting, VRCPlayerApi player)
    {
        Init();
        occupied = sitting;
        if (pickup != null)
        {
            // r25b: whoever holds it here lets go when someone sits in it (ownership may already have gone to the rider)
            VRCPlayerApi holder = pickup.currentPlayer;
            if (sitting && pickup.IsHeld && Utilities.IsValid(holder) && holder.isLocal) { pickup.Drop(); held = false; }
            pickup.pickupable = !sitting;
        }
        if (player == null || !player.isLocal) { Refresh(); return; }
        riderLocal = sitting;
        moveH = 0f; moveV = 0f;
        Vector3 c = transform.TransformPoint(floatCenter);
        if (sitting)
        {
            if (sync != null) sync.TakeOwn(); else Networking.SetOwner(player, gameObject);
            owner = true;
            Upright(c);
            Refresh();
            PlaceExit(transform.TransformPoint(floatCenter));
        }
        else if (swim != null && c.y < waterLevel + halfThick * 2f + 0.1f && swim.DepthAt(c) > 0.02f)
        {
            // let out into the water: the jump that got them out must not count as SwimPlayer's hop-out tap
            // (SwimPlayer.noHopUntil, see R9Float's notes; a no-op if SwimPlayer has no such field)
            swim.SetProgramVariable("noHopUntil", Time.time + 0.8f);
        }
    }

    // stand the tube level (yaw kept) so the rider sits the right way up; on land, rest it on the ground under it
    void Upright(Vector3 c)
    {
        if (keep != 0 || rb == null) return;
        Vector3 f = transform.forward; f.y = 0f;
        if (f.sqrMagnitude < 1e-4f) { f = transform.up; f.y = 0f; }
        if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
        Quaternion q = Quaternion.LookRotation(f.normalized, Vector3.up);
        Vector3 pos = transform.position;
        bool onWater = swim != null && swim.DepthAt(c) > 0.02f && c.y < waterLevel + band + halfThick;
        transform.rotation = q;
        Vector3 c2 = transform.TransformPoint(floatCenter);
        if (onWater) pos += Vector3.up * (waterLevel + halfThick * rideSeated - c2.y);
        else
        {
            RaycastHit hit;
            if (Physics.Raycast(new Vector3(c2.x, c2.y + 1f, c2.z), Vector3.down, out hit, 3f, groundMask, QueryTriggerInteraction.Ignore))
                pos += Vector3.up * (hit.point.y + halfThick + 0.01f - c2.y);
        }
        transform.position = pos;
        rb.position = pos; rb.rotation = q;
        if (!rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        if (sync != null) sync.FlagDiscontinuity();
    }

    // where the rider gets out: into the water under the hole, or over the front rim onto the ground
    void PlaceExit(Vector3 c)
    {
        if (seatExit == null) return;
        Vector3 f = seatEnter != null ? seatEnter.forward : transform.forward; f.y = 0f;
        if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
        f.Normalize();
        float d = swim != null ? swim.DepthAt(c) : 0f;
        if (d > 0.02f && c.y < waterLevel + halfThick * 2f + 0.1f)
        {
            float y = Mathf.Max(waterLevel - exitUnder, waterLevel - d + 0.03f);
            seatExit.SetPositionAndRotation(new Vector3(c.x, y, c.z), Quaternion.LookRotation(f, Vector3.up));
            return;
        }
        Vector3 p = c + f * (outerRadius + 0.35f);
        RaycastHit hit;
        float gy = c.y - halfThick;
        if (Physics.Raycast(new Vector3(p.x, c.y + 1.5f, p.z), Vector3.down, out hit, 4f, groundMask, QueryTriggerInteraction.Ignore)) gy = hit.point.y;
        seatExit.SetPositionAndRotation(new Vector3(p.x, gy + 0.03f, p.z), Quaternion.LookRotation(f, Vector3.up));
    }
}
