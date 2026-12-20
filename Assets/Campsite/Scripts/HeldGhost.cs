using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// While someone holds this pickup, its solid colliders turn into triggers (holder's client only). On drop, before they
// turn solid again, anything sunk into the ground is lifted so its lowest point rests on the surface. A watchdog (the
// HeldGhost on "PickupGroundWatch", with `all` set) checks a few owned, resting pickups a frame, round robin, and puts
// back any that fell through or sank into the terrain. Other scripts may call SettleOnGround on any HeldGhost.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class HeldGhost : UdonSharpBehaviour
{
    public Collider[] solid;

    [Header("Ground (set by CampsiteInteract)")]
    public Collider terrain;                 // the terrain's collider: "under the ground" means under this
    public LayerMask terrainMask = 1;        // its layer
    public LayerMask groundMask = 1 | (1 << 11) | (1 << 17) | (1 << 23);   // what a dropped thing can rest on: Default, Environment, Walkthrough (tables), Foliage (rocks, logs)

    [Header("Watchdog (only on PickupGroundWatch)")]
    public HeldGhost[] all;
    public int perFrame = 3;                 // pickups checked a frame (~290 pickups: each about once a second at 90 fps)

    const float Sunk = 0.3f;                 // the watchdog's "fell through": middle this far under the terrain
    const float SunkPart = 0.06f;            // the watchdog's "partly sunk": lowest point this far under the terrain at its middle
    const float RestLift = 0.03f;            // the watchdog only moves a resting piece this much or more (no hops on slopes)
    const float Clear = 0.01f;               // lifted this far over the surface, so it lands rather than starts inside

    VRCPickup pickup; ItemSync isync; bool inited, ghosted; RaycastHit[] hits;
    float lastX, lastZ, lastTY; bool haveTY;
    int at = -1;
    // bounds of the last Measure()
    float lowY, topY; Vector3 mid;

    void Init()
    {
        if (inited) return; inited = true;
        pickup = (VRCPickup)GetComponent(typeof(VRCPickup));
        isync = GetComponent<ItemSync>();
        hits = new RaycastHit[24];
    }

    void Start()
    {
        Init();
        if (all != null && all.Length > 0) SendCustomEventDelayedSeconds(nameof(_WatchTick), 5f);
    }

    // rigidbody interpolation only while held or flying after a drop: on thousands of resting pickups it costs every step
    bool restLoop; float dropAt;
    public override void OnPickup() { Set(true); Rigidbody rb0 = GetComponent<Rigidbody>(); if (rb0 != null) rb0.interpolation = RigidbodyInterpolation.Interpolate; }
    public void _Rest()
    {
        Rigidbody rb0 = GetComponent<Rigidbody>();
        if (rb0 == null || (pickup != null && pickup.IsHeld)) { restLoop = false; return; }
        if (rb0.isKinematic || rb0.IsSleeping() || Time.time - dropAt > 15f) { rb0.interpolation = RigidbodyInterpolation.None; restLoop = false; return; }
        SendCustomEventDelayedSeconds(nameof(_Rest), 0.5f);
    }
    public override void OnDrop()
    {
        Init();
        dropAt = Time.time;
        if (!restLoop) { restLoop = true; SendCustomEventDelayedSeconds(nameof(_Rest), 0.5f); }
        // still triggers here: lift it out of whatever it was pushed into, then make it solid
        SettleOnGround(transform, solid);
        Set(false);
    }

    // a held pickup switched off (pooled, put away) never gets OnDrop: turn its colliders solid again
    void OnDisable() { if (ghosted) Set(false); }

    void Set(bool ghost)
    {
        ghosted = ghost;
        if (solid == null) return;
        for (int i = 0; i < solid.Length; i++) if (solid[i] != null) solid[i].isTrigger = ghost;
    }

    // ---- public: lift `root` so the lowest point of `cols` rests on the ground under it. True when it moved. --------
    public void SettleSelf() { Init(); SettleOnGround(transform, solid); }

    public bool SettleOnGround(Transform root, Collider[] cols) { return Settle(root, cols, 0.003f, false); }

    // `minLift`: smaller lifts are left alone. `rescue`: it lay still (watchdog), so it starts at rest and re-sends its pose.
    bool Settle(Transform root, Collider[] cols, float minLift, bool rescue)
    {
        if (root == null || cols == null) return false;
        if (hits == null) hits = new RaycastHit[24];
        if (!Measure(cols)) return false;
        float lift = 0f;
        // partly sunk: under each collider's lowest point, the first surface below its top
        for (int i = 0; i < cols.Length; i++)
        {
            Collider c = cols[i];
            if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
            Bounds b = c.bounds;
            Vector3 p = c.ClosestPoint(b.center + Vector3.down * 100f);
            if (p.y < b.min.y - 0.01f || p.y > b.max.y) p = new Vector3(b.center.x, b.min.y, b.center.z);   // a shape ClosestPoint can't do
            float top = b.max.y + 0.05f;
            float y = SurfaceBelow(new Vector3(p.x, top, p.z), top - p.y + 0.02f, cols);
            if (y > -9999f && y - p.y > lift) lift = y - p.y;
            // the terrain straight above its lowest point: a ray from the sky, so a collider wholly under the trail
            // (the deep end of a slanted stick) still counts
            float t = TerrainY(p.x, p.z);
            if (t > -9999f && t - p.y > lift) lift = t - p.y;
        }
        // wholly under the terrain (the rays above start underground and find nothing)
        float ty = TerrainY(mid.x, mid.z);
        if (ty > -9999f && topY <= ty + 0.02f && ty - lowY > lift) lift = ty - lowY;
        if (lift <= minLift) return false;
        Move(root, lift + Clear, rescue);
        return true;
    }

    // ---- watchdog -----------------------------------------------------------------------------------------------------
    // 12-19: the watcher keeps, per item, where it last lay fine. An item still lying exactly there is skipped here with
    // one position read, instead of a call into its own script (the call alone cost about 10 microseconds an item,
    // every frame, for thousands of resting items).
    // (No Transform[] made here: an object array created at run time cost 1.4 ms on every use, measured.)
    Vector3[] wPos; bool[] wOk;
    public void _WatchTick()
    {
        int n = all.Length;
        if (wOk == null) { wPos = new Vector3[n]; wOk = new bool[n]; }
        for (int k = 0; k < perFrame && k < n; k++)
        {
            at++; if (at >= n) at = 0;
            HeldGhost g = all[at];
            if (g == null) continue;
            if (wOk[at] && g.transform.position == wPos[at]) continue;
            if (!g.gameObject.activeInHierarchy) continue;
            g._Watch();
            wOk[at] = g.okHere; wPos[at] = g.okPos;
        }
        SendCustomEventDelayedFrames(nameof(_WatchTick), 1);
    }

    [HideInInspector] public bool okHere; [HideInInspector] public Vector3 okPos;
    public void _Watch()
    {
        Init();
        if (pickup != null && pickup.IsHeld) return;
        if (isync != null ? !isync.Mine() : !Networking.IsOwner(gameObject)) return;
        // 12-19: lying exactly where it was last found fine: nothing to measure again
        Vector3 wp = transform.position;
        if (okHere && wp == okPos) return;
        okHere = false;
        if (!Measure(solid)) return;
        // the terrain height only changes when it moved sideways: one ray per half metre moved, none while it rests
        if (!haveTY || Mathf.Abs(mid.x - lastX) > 0.5f || Mathf.Abs(mid.z - lastZ) > 0.5f)
        {
            float ty = TerrainY(mid.x, mid.z);
            haveTY = ty > -9999f; if (!haveTY) return;
            lastTY = ty; lastX = mid.x; lastZ = mid.z;
        }
        if (mid.y > lastTY - Sunk)
        {
            // not fallen through, but maybe partly sunk (dragged in and left, or settled into the trail): only when it
            // rests, so a piece still tumbling is left to physics
            Rigidbody rb = GetComponent<Rigidbody>();
            bool atRest = rb == null || rb.isKinematic || rb.IsSleeping();
            if (lowY > lastTY - SunkPart) { okHere = atRest; okPos = wp; return; }
            if (!atRest) return;
            // resting on something built (a cabin floor, a deck, a table, a rock) that is lower than the terrain there:
            // that is where it belongs
            if (RestsOnBuilt()) { okHere = true; okPos = wp; return; }
            Settle(transform, solid, RestLift, true);
            return;
        }
        Move(transform, lastTY - lowY + Clear + 0.02f, true);
    }

    // ---- helpers ------------------------------------------------------------------------------------------------------
    bool Measure(Collider[] cols)
    {
        bool any = false; Vector3 bmin = Vector3.zero, bmax = Vector3.zero;
        for (int i = 0; i < cols.Length; i++)
        {
            Collider c = cols[i];
            if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
            Bounds b = c.bounds;
            if (!any) { bmin = b.min; bmax = b.max; any = true; }
            else { bmin = Vector3.Min(bmin, b.min); bmax = Vector3.Max(bmax, b.max); }
        }
        if (!any) return false;
        lowY = bmin.y; topY = bmax.y; mid = (bmin + bmax) * 0.5f;
        return true;
    }

    // true when, right under the middle of the last Measure(), a non-terrain surface (not its own) holds it up
    bool RestsOnBuilt()
    {
        if (hits == null) hits = new RaycastHit[24];
        int n = Physics.RaycastNonAlloc(new Vector3(mid.x, lowY + 0.08f, mid.z), Vector3.down, hits, 0.2f, groundMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n && i < hits.Length; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || c == terrain) continue;
            bool mine = false;
            for (int k = 0; k < solid.Length; k++) if (solid[k] == c) { mine = true; break; }
            if (!mine) return true;
        }
        return false;
    }

    // the highest upward-facing surface straight below `from` within `dist`, not one of `own`; -99999 when none
    float SurfaceBelow(Vector3 from, float dist, Collider[] own)
    {
        int n = Physics.RaycastNonAlloc(from, Vector3.down, hits, dist, groundMask, QueryTriggerInteraction.Ignore);
        float best = -99999f; float bestD = 1e9f;
        for (int i = 0; i < n && i < hits.Length; i++)
        {
            RaycastHit h = hits[i];
            if (h.normal.y < 0.3f || h.distance >= bestD) continue;
            bool mine = false;
            for (int k = 0; k < own.Length; k++) if (own[k] == h.collider) { mine = true; break; }
            if (mine) continue;
            bestD = h.distance; best = h.point.y;
        }
        return best;
    }

    // the terrain's height at x, z; -99999 off the terrain
    public float TerrainY(float x, float z)
    {
        if (terrain == null) return -99999f;
        if (hits == null) hits = new RaycastHit[24];
        int n = Physics.RaycastNonAlloc(new Vector3(x, 500f, z), Vector3.down, hits, 1000f, terrainMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n && i < hits.Length; i++) if (hits[i].collider == terrain) return hits[i].point.y;
        return -99999f;
    }

    // move `root` up by `dy` and tell its sync about the jump. `rescue`: it was falling, so it starts at rest.
    void Move(Transform root, float dy, bool rescue)
    {
        Vector3 pos = root.position + Vector3.up * dy;
        root.position = pos;
        Rigidbody rb = root.GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.position = pos;
            if (!rb.isKinematic)
            {
                if (rescue) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
                rb.WakeUp();
            }
        }
        VRCObjectSync os = (VRCObjectSync)root.GetComponent(typeof(VRCObjectSync));
        if (os != null) os.FlagDiscontinuity();
        // items on ItemSync send the jump (on a drop their own drop send a frame later carries it anyway)
        ItemSync isy = root.GetComponent<ItemSync>();
        if (isy != null && isy.Mine()) isy.FlagDiscontinuity();
        // firewood, sticks and cones send their own pose: on a drop their settle ticks pick the new one up; a rescued
        // piece that lay still is re-sent now (owner only, and the watchdog only runs on the owner)
        WoodPiece wp = root.GetComponent<WoodPiece>();
        if (wp != null && rescue) wp.Pushed(Vector3.zero, Vector3.zero);
        haveTY = false;
    }
}
