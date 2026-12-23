using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common;

// Swimming in the lake and the river, local to each player (nothing synced). Depth comes from baked grids: the lake's
// on a regular grid, the river's on a strip along its centre line (found through a coarse hint map).
// In deep enough water with the feet under the surface, gravity goes off: the stick swims along the head's direction,
// holding jump swims forward, a tap of jump near the surface hops out, and with no input the head drifts up and bobs.
// With the head under: the underwater effect follows the head, a loop plays, _UdonCampUnderwater = 1 turns off the
// RED_SIM fog, world sounds are muffled and voices muffled (yours or theirs under). Everyone's splashes are worked out
// locally from player positions, 4 times a second.
// Also sprint on land: Udon can't read a walk button, so a double tap of the move stick multiplies the speeds until the
// stick rests. It lives here because swimming also owns the speeds: going in ends sprint first.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class SwimPlayer : UdonSharpBehaviour
{
    [Header("Lake depth grid (baked): metres of water over the ground, 0 where dry")]
    public float waterLevel;
    // 12-15 (VR GPU pass): the lake's underwater blur copies the whole screen every frame the lake is in view, also with your
    // head above water, where the blur draws nothing. Its copy pass is off in the material and only on near the surface.
    public Material lakeMaterial;
    public float[] depth;
    public float gridX, gridZ, cell = 1.5f;
    public int gridW, gridH;

    [Header("River (baked by R9RiverSwim): centre line with the water height, depth on a strip along it")]
    public Vector3[] riverPts;          // centre line points, y = the water surface there (the ribbon is level across)
    public float[] riverAlong;          // metres along the centre line at each point
    public float[] riverDepth;          // riverRows x riverCols: row = metres along / riverCellAlong, col = (across + riverHalf) / riverCellAcross
    public int riverRows, riverCols;
    public float riverHalf = 7.5f;      // the ribbon's half width
    public float riverCellAlong = 1.5f, riverCellAcross = 1f;
    public int[] riverHint;             // hintW x hintH coarse cells: the nearest centre line stretch, -1 away from the river
    public float hintX, hintZ, hintCell = 24f;
    public int hintW, hintH;
    public float riverSwimDepth = 1.0f; // the channel is ~1.2 m deep in the middle (the lake goes to ~2.8 m)
    public float riverLeaveDepth = 0.8f;

    [Header("When to swim")]
    public float swimDepth = 1.1f;      // water deeper than this switches to swimming (wading trail: 0.15)
    public float leaveDepth = 0.9f;     // and shallower than this gives the walk back
    public float feetUnder = 0.5f;      // feet at least this far under the surface (not standing on the dock)

    [Header("Feel")]
    public float stickSpeed = 1.6f;     // m/s top speed on the stick
    public float jumpSwimSpeed = 2.6f;  // m/s top speed holding jump
    public float drag = 2.2f;           // 1/s: speed bleeds off as exp(-drag t); top speed = accel / drag
    public float buoyancy = 0.6f;       // m/s^2 up while the head is under and nothing is pushing up or down
    public float surfaceHead = 0.12f;   // the head floats this far above the surface
    public float tapSeconds = 0.3f;     // jump released sooner than this is a tap (hop out); held longer swims
    public float hopNear = 0.45f;       // head within this of the surface to hop out
    public float hopClear = 0.7f;       // hopping out lifts the feet to this far above the surface (dock, bank)
    public float hopMaxUp = 7f;         // m/s cap on the upward speed
    public float hopForward = 1.8f;     // m/s along the look direction, flattened
    public float hopCooldown = 1.2f;    // s before the water can take the player back
    [HideInInspector] public float noHopUntil;   // CampFloat: getting out of the tube is not a hop

    [Header("Underwater look and sound")]
    public GameObject underwaterFx;     // a cube with Mochie Underwater Visuals, moved to the head while it is under
    public AudioSource underwaterLoop;  // 2D
    public float underwaterVolume = 0.45f;
    public AudioSource swimLoop;        // 2D, louder with speed while swimming at the surface
    public float swimVolume = 0.35f;
    public AudioSource[] splashPool;    // 3D one-shots, moved to where the splash is
    public AudioClip[] splashIn;
    public AudioClip splashOut;
    public float splashVolume = 0.7f;
    public float volGain = 1f;          // the player's Nature volume (set by CampVolume): times the loops and the splashes
    public float pollSeconds = 0.25f;   // other players' splashes and voices

    [Header("Muffle under water: the world's non-water sounds, and voices")]
    public AudioLowPassFilter[] muffleLowPass;   // one per muffled source, disabled above water (no DSP cost)
    public AudioReverbFilter[] muffleDuck;       // the same sources: room/reverb off, only the dry level, i.e. a gain
    public float muffleCutoff = 650f;            // Hz
    public float muffleDry = -900f;              // mB on the dry signal (-9 dB)
    public float voiceGainUnder = 9f;            // dB (VRChat default 15)
    public float voiceFarUnder = 7f;             // m (VRChat default 25): VRChat's own voice low-pass grows with distance
                                                 // over this range, so a short range muffles nearby voices too
    public float voiceGainDefault = 15f, voiceFarDefault = 25f, voiceNearDefault = 0f;

    [Header("Sprint on land: double tap the move stick / W")]
    public bool sprintEnabled = true;
    public float sprintMult = 2f;       // times the walk, run and strafe speeds found when sprint starts
    public float sprintPush = 0.9f;     // stick past this is a push
    public float sprintRest = 0.3f;     // stick under this is at rest
    public float sprintTapMax = 0.25f;   // the first push must be shorter than this (a tap, not a walk)
    public float sprintGap = 0.25f;     // and the second push must come within this of letting go
    public float sprintRestOff = 0.4f;  // s at rest that ends sprint

    VRCPlayerApi local;
    // where the water is: WaterAt writes these (U# has no out parameters)
    [System.NonSerialized] public float atDepth, atLevel;
    bool atRiver;
    float level;                        // the local swimmer's water surface, this frame
    bool inRiver;
    bool swimming;
    bool headUnder;
    bool lakeBlur;
    float cooldown;
    Vector3 vel;
    float moveH, moveV;
    bool jumpHeld;
    float jumpDownAt;
    float walkSpeed, runSpeed, strafeSpeed, jumpImpulse, gravity;
    int underwaterId;
    float pollTimer;
    VRCPlayerApi[] players;
    int[] wetIds;
    int wetCount;
    int nextSplash;
    int lastIn = -1;
    int[] mutedIds;
    int mutedCount;
    // sprint: 0 idle, 1 first push down, 2 let go and waiting for the second push
    int sprintStage;
    float sprintAt;
    bool sprinting;
    float sprintRestFor;
    float sprintWalk, sprintRun, sprintStrafe;

    void Start()
    {
        local = Networking.LocalPlayer;
        players = new VRCPlayerApi[96];
        wetIds = new int[96];
        mutedIds = new int[96];
        SetMuffle(false);
        underwaterId = VRCShader.PropertyToID("_UdonCampUnderwater");
        VRCShader.SetGlobalFloat(underwaterId, 0f);
        if (underwaterFx != null) underwaterFx.SetActive(false);
        if (underwaterLoop != null) { underwaterLoop.volume = 0f; underwaterLoop.Stop(); }
        if (swimLoop != null) { swimLoop.volume = 0f; swimLoop.Stop(); }
    }

    // ---- depth grid --------------------------------------------------------------------------------------------

    public float DepthAt(Vector3 p)
    {
        if (depth == null || gridW < 2 || gridH < 2) return 0f;
        float fx = (p.x - gridX) / cell, fz = (p.z - gridZ) / cell;
        if (fx < 0f || fz < 0f || fx >= gridW - 1 || fz >= gridH - 1) return 0f;
        int ix = (int)fx, iz = (int)fz;
        float tx = fx - ix, tz = fz - iz;
        int i = iz * gridW + ix;
        float a = Mathf.Lerp(depth[i], depth[i + 1], tx);
        float b = Mathf.Lerp(depth[i + gridW], depth[i + gridW + 1], tx);
        return Mathf.Lerp(a, b, tz);
    }

    // the water at p, lake or river: atDepth (0 where dry), atLevel (the surface height there), atRiver.
    // DepthAt above stays the lake's alone (CampFloat and the cart float on the lake at waterLevel).
    public void WaterAt(Vector3 p)
    {
        atRiver = false; atLevel = waterLevel;
        atDepth = DepthAt(p);
        if (atDepth > 0f) return;
        RiverAt(p);
    }

    void RiverAt(Vector3 p)
    {
        if (riverHint == null || riverPts == null || riverDepth == null || riverAlong == null) return;
        int hx = (int)Mathf.Floor((p.x - hintX) / hintCell), hz = (int)Mathf.Floor((p.z - hintZ) / hintCell);
        if (hx < 0 || hz < 0 || hx >= hintW || hz >= hintH) return;
        int j0 = riverHint[hz * hintW + hx];
        if (j0 < 0) return;
        // the nearest of the hinted stretch and its two neighbours (stretches are 48-140 m, hint cells 24 m)
        int last = riverPts.Length - 2;
        float best = 1e9f, bestT = 0f, bestLen = 1f, bestAcross = 0f;
        int bestJ = -1;
        for (int j = Mathf.Max(0, j0 - 1); j <= Mathf.Min(last, j0 + 1); j++)
        {
            Vector3 a = riverPts[j], b = riverPts[j + 1];
            float ax = b.x - a.x, az = b.z - a.z;
            float len2 = ax * ax + az * az;
            if (len2 < 1e-4f) continue;
            float px = p.x - a.x, pz = p.z - a.z;
            float t = Mathf.Clamp01((px * ax + pz * az) / len2);
            float qx = px - ax * t, qz = pz - az * t;
            float d2 = qx * qx + qz * qz;
            if (d2 < best)
            {
                best = d2; bestJ = j; bestT = t;
                bestLen = Mathf.Sqrt(len2);
                bestAcross = (px * -az + pz * ax) / bestLen;   // + to the left of downstream, as the ribbon's side vector
            }
        }
        if (bestJ < 0 || best > riverHalf * riverHalf) return;
        float fr = (riverAlong[bestJ] + bestT * bestLen) / riverCellAlong;
        float fc = (bestAcross + riverHalf) / riverCellAcross;
        if (fr < 0f || fc < 0f || fr >= riverRows - 1 || fc >= riverCols - 1) return;
        int ir = (int)fr, ic = (int)fc;
        float tr = fr - ir, tc = fc - ic;
        int i = ir * riverCols + ic;
        float da = Mathf.Lerp(riverDepth[i], riverDepth[i + 1], tc);
        float db = Mathf.Lerp(riverDepth[i + riverCols], riverDepth[i + riverCols + 1], tc);
        float d = Mathf.Lerp(da, db, tr);
        if (d <= 0f) return;
        atDepth = d;
        atLevel = Mathf.Lerp(riverPts[bestJ].y, riverPts[bestJ + 1].y, bestT);
        atRiver = true;
    }

    // ---- input ---------------------------------------------------------------------------------------------------

    public override void InputMoveHorizontal(float value, UdonInputEventArgs args) { moveH = value; }
    public override void InputMoveVertical(float value, UdonInputEventArgs args) { moveV = value; }

    public override void InputJump(bool value, UdonInputEventArgs args)
    {
        if (value)
        {
            if (!jumpHeld) jumpDownAt = Time.time;
            jumpHeld = true;
            return;
        }
        bool tap = jumpHeld && Time.time - jumpDownAt < tapSeconds;
        jumpHeld = false;
        if (tap && swimming && local != null && Time.time >= noHopUntil)
        {
            Vector3 head = local.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
            if (head.y > level - hopNear) HopOut();
        }
    }

    // ---- the local swimmer -----------------------------------------------------------------------------------------

    void Update()
    {
        if (local == null || !Utilities.IsValid(local)) return;
        float dt = Time.deltaTime;
        if (cooldown > 0f) cooldown -= dt;

        Vector3 feet = local.GetPosition();
        var headData = local.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        Vector3 head = headData.position;
        WaterAt(feet);
        float d = atDepth;
        level = atLevel; inRiver = atRiver;

        if (!swimming)
        {
            if (cooldown <= 0f && d > (inRiver ? riverSwimDepth : swimDepth) && feet.y < level - feetUnder) StartSwim();
        }
        else if (d < (inRiver ? riverLeaveDepth : leaveDepth) || feet.y > level - feetUnder * 0.4f) StopSwim(false);

        if (swimming) Swim(dt, head, feet, headData.rotation);
        Sprint(dt);

        bool blur = head.y < waterLevel + 0.6f;
        if (blur != lakeBlur)
        {
            lakeBlur = blur;
            if (lakeMaterial != null) lakeMaterial.SetShaderPassEnabled("Always", blur);
        }

        bool under = d > 0.05f && head.y < level - 0.03f;
        if (under != headUnder)
        {
            headUnder = under;
            VRCShader.SetGlobalFloat(underwaterId, under ? 1f : 0f);
            if (underwaterFx != null) underwaterFx.SetActive(under);
            if (underwaterLoop != null) { if (under) underwaterLoop.Play(); else underwaterLoop.Stop(); }
            SetMuffle(under);
            pollTimer = 0f;   // voices follow at once
        }
        if (headUnder)
        {
            if (underwaterFx != null) underwaterFx.transform.position = head;
            if (underwaterLoop != null) underwaterLoop.volume = underwaterVolume * volGain;
        }
        if (swimLoop != null)
        {
            float target = swimming && !headUnder ? swimVolume * volGain * Mathf.Clamp01(vel.magnitude / stickSpeed) : 0f;
            swimLoop.volume = Mathf.MoveTowards(swimLoop.volume, target, dt * 1.5f);
            if (swimLoop.volume > 0.001f) { if (!swimLoop.isPlaying) swimLoop.Play(); }
            else if (swimLoop.isPlaying) swimLoop.Stop();
        }

        pollTimer -= dt;
        if (pollTimer <= 0f) { pollTimer = pollSeconds; WatchOthers(); }
    }

    void Swim(float dt, Vector3 head, Vector3 feet, Quaternion look)
    {
        // the feet also stay under feetCap (below the leave line), or a short avatar floating up would leave and re-enter
        // the water in a loop
        float feetCap = level - feetUnder * 0.5f;
        Vector3 wish = look * new Vector3(moveH, 0f, moveV);
        if (wish.sqrMagnitude > 1f) wish.Normalize();
        Vector3 accel = wish * (stickSpeed * drag);
        bool held = jumpHeld && Time.time - jumpDownAt >= tapSeconds;
        if (held) accel += (look * Vector3.forward) * (jumpSwimSpeed * drag);
        if (accel.sqrMagnitude < 0.01f && head.y < level + surfaceHead - 0.05f && feet.y < feetCap - 0.05f) accel.y += buoyancy;   // drift up
        vel += accel * dt;
        vel *= Mathf.Exp(-drag * dt);
        // the surface: the head floats just above it and can't be swum higher; a little pull down if it got higher
        float over = Mathf.Max(head.y - (level + surfaceHead), feet.y - feetCap);
        if (over > 0f) vel.y = Mathf.Min(vel.y, -over * 3f);
        local.SetVelocity(vel);
    }

    // ---- sprint on land ----------------------------------------------------------------------------------------------

    void Sprint(float dt)
    {
        float m2 = moveH * moveH + moveV * moveV;
        bool pushed = m2 > sprintPush * sprintPush;
        bool rest = m2 < sprintRest * sprintRest;
        if (sprinting)
        {
            if (rest) { sprintRestFor += dt; if (sprintRestFor >= sprintRestOff) EndSprint(); }
            else sprintRestFor = 0f;
            return;
        }
        if (swimming || !sprintEnabled) { sprintStage = 0; return; }
        float now = Time.time;
        if (sprintStage == 0)
        {
            if (pushed) { sprintStage = 1; sprintAt = now; }
        }
        else if (sprintStage == 1)
        {
            if (rest)
            {
                if (now - sprintAt <= sprintTapMax) { sprintStage = 2; sprintAt = now; }
                else sprintStage = 0;
            }
        }
        else if (pushed)
        {
            if (now - sprintAt <= sprintGap) { sprintStage = 0; BeginSprint(); }
            else { sprintStage = 1; sprintAt = now; }   // too slow: this push is a new first tap
        }
    }

    void BeginSprint()
    {
        sprintWalk = local.GetWalkSpeed(); sprintRun = local.GetRunSpeed(); sprintStrafe = local.GetStrafeSpeed();
        local.SetWalkSpeed(sprintWalk * sprintMult); local.SetRunSpeed(sprintRun * sprintMult); local.SetStrafeSpeed(sprintStrafe * sprintMult);
        sprinting = true;
        sprintRestFor = 0f;
        if (local.IsUserInVR())
        {
            local.PlayHapticEventInHand(VRC_Pickup.PickupHand.Left, 0.06f, 0.25f, 180f);
            local.PlayHapticEventInHand(VRC_Pickup.PickupHand.Right, 0.06f, 0.25f, 180f);
        }
    }

    void EndSprint()
    {
        if (!sprinting) return;
        sprinting = false;
        sprintStage = 0;
        local.SetWalkSpeed(sprintWalk); local.SetRunSpeed(sprintRun); local.SetStrafeSpeed(sprintStrafe);
    }

    void StartSwim()
    {
        EndSprint();   // the speeds saved below are the normal ones, not the sprint's
        swimming = true;
        walkSpeed = local.GetWalkSpeed(); runSpeed = local.GetRunSpeed(); strafeSpeed = local.GetStrafeSpeed();
        jumpImpulse = local.GetJumpImpulse(); gravity = local.GetGravityStrength();
        Vector3 v = local.GetVelocity();
        vel = new Vector3(v.x * 0.5f, Mathf.Max(v.y * 0.3f, -1.5f), v.z * 0.5f);   // the water catches a fall
        local.SetWalkSpeed(0f); local.SetRunSpeed(0f); local.SetStrafeSpeed(0f);
        local.SetJumpImpulse(0f); local.SetGravityStrength(0f);
        local.SetVelocity(vel);
        Vector3 at = local.GetPosition(); at.y = level;
        Splash(at, true);
    }

    void StopSwim(bool hop)
    {
        if (!swimming) return;
        swimming = false;
        local.SetWalkSpeed(walkSpeed); local.SetRunSpeed(runSpeed); local.SetStrafeSpeed(strafeSpeed);
        local.SetJumpImpulse(jumpImpulse); local.SetGravityStrength(gravity);
        if (!hop) { Vector3 at = local.GetPosition(); at.y = level; Splash(at, false); }
    }

    void HopOut()
    {
        Quaternion look = local.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).rotation;
        Vector3 f = look * Vector3.forward; f.y = 0f;
        if (f.sqrMagnitude > 1e-4f) f.Normalize();
        StopSwim(true);
        cooldown = hopCooldown;
        // just enough upward speed for the feet to clear the surface by hopClear under the restored gravity
        float g = Mathf.Max(0.1f, -Physics.gravity.y * gravity);
        float rise = Mathf.Max(0.3f, level + hopClear - local.GetPosition().y);
        local.SetVelocity(f * hopForward + Vector3.up * Mathf.Min(hopMaxUp, Mathf.Sqrt(2f * g * rise)));
        Vector3 at = local.GetPosition(); at.y = level;
        Splash(at, false);
    }

    public override void OnPlayerRespawn(VRCPlayerApi player)
    {
        if (player != null && player.isLocal) StopSwim(true);
    }

    // ---- everyone's splashes ------------------------------------------------------------------------------------

    void WatchOthers()
    {
        int n = VRCPlayerApi.GetPlayerCount();
        if (n > players.Length) return;
        VRCPlayerApi.GetPlayers(players);
        for (int k = 0; k < n; k++)
        {
            var p = players[k];
            if (p == null || !Utilities.IsValid(p) || p.isLocal) continue;
            Vector3 pos = p.GetPosition();
            Voice(p, headUnder || HeadUnder(p));
            WaterAt(pos);
            float pd = atDepth, pl = atLevel;
            bool wet = pd > (atRiver ? riverSwimDepth : swimDepth) && pos.y < pl - feetUnder;
            int id = p.playerId;
            int at = -1;
            for (int i = 0; i < wetCount; i++) if (wetIds[i] == id) { at = i; break; }
            if (wet && at < 0)
            {
                if (wetCount < wetIds.Length) wetIds[wetCount++] = id;
                pos.y = pl; Splash(pos, true);
            }
            else if (!wet && at >= 0)
            {
                wetIds[at] = wetIds[--wetCount];
                if (pd > (atRiver ? riverLeaveDepth : leaveDepth)) { pos.y = pl; Splash(pos, false); }   // hopped out, not waded out
            }
        }
    }

    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        if (player == null) return;
        int id = player.playerId;
        for (int i = 0; i < wetCount; i++) if (wetIds[i] == id) { wetIds[i] = wetIds[--wetCount]; break; }
        for (int i = 0; i < mutedCount; i++) if (mutedIds[i] == id) { mutedIds[i] = mutedIds[--mutedCount]; break; }
    }

    // ---- muffling --------------------------------------------------------------------------------------------------

    bool HeadUnder(VRCPlayerApi p)
    {
        Vector3 h = p.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        WaterAt(h);
        return h.y < atLevel - 0.03f && atDepth > 0.05f;
    }

    // a player's voice, as this client hears it: muffled while either of you has the head under the water.
    // Udon has no real low-pass on voices: this keeps VRChat's distance low-pass on and shortens the range it acts over.
    void Voice(VRCPlayerApi p, bool muffled)
    {
        int id = p.playerId, at = -1;
        for (int i = 0; i < mutedCount; i++) if (mutedIds[i] == id) { at = i; break; }
        if (muffled == (at >= 0)) return;
        if (muffled)
        {
            if (mutedCount >= mutedIds.Length) return;
            mutedIds[mutedCount++] = id;
            p.SetVoiceLowpass(true); p.SetVoiceGain(voiceGainUnder); p.SetVoiceDistanceFar(voiceFarUnder);
        }
        else
        {
            mutedIds[at] = mutedIds[--mutedCount];
            p.SetVoiceLowpass(true); p.SetVoiceGain(voiceGainDefault); p.SetVoiceDistanceFar(voiceFarDefault);
            p.SetVoiceDistanceNear(voiceNearDefault);
        }
    }

    // the world's non-water sounds (forest beds, birds, rain, fire, lamps, footsteps...): low-passed and quieter
    void SetMuffle(bool on)
    {
        if (muffleLowPass != null)
            for (int i = 0; i < muffleLowPass.Length; i++)
            {
                var f = muffleLowPass[i]; if (f == null) continue;
                f.cutoffFrequency = muffleCutoff; f.enabled = on;
            }
        if (muffleDuck != null)
            for (int i = 0; i < muffleDuck.Length; i++)
            {
                var f = muffleDuck[i]; if (f == null) continue;
                f.dryLevel = muffleDry; f.enabled = on;
            }
    }

    void Splash(Vector3 at, bool goingIn)
    {
        if (splashPool == null || splashPool.Length == 0) return;
        AudioClip c = splashOut;
        if (goingIn && splashIn != null && splashIn.Length > 0)
        {
            int i = Random.Range(0, splashIn.Length);
            if (i == lastIn && splashIn.Length > 1) i = (i + 1) % splashIn.Length;
            lastIn = i; c = splashIn[i];
        }
        if (c == null) return;
        var s = splashPool[nextSplash];
        nextSplash = (nextSplash + 1) % splashPool.Length;
        if (s == null) return;
        s.transform.position = at;
        s.pitch = Random.Range(0.92f, 1.08f);
        s.PlayOneShot(c, splashVolume * volGain);
    }
}
