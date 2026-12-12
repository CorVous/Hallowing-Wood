using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// A four-person dome tent pitched by hand; once it stands it stays up:
//   1. Unroll: drop the bag on the ground, grab the fabric pull tab on the roll and pull it away from the bag. The
//      tent's own white body fabric comes off the roll as you pull (the sheet: strips of the lying body's layout, shown
//      up to the roll), so nothing swaps when it lies flat (Cor 12-02 #5). Let go near the end and it lies flat,
//      unless the ground under it is too steep or
//      uneven: then it slides back into a roll. While it is only unrolled, the corner handle drags and turns it.
//   2. Poles: shake a folded pole to snap it straight. A straight pole is held at its base end (ExactGrip at that end;
//      one snapped straight in the hand is redrawn so the hand is at its base). Push its far end (the tip) to a free
//      corner grommet and it latches there (within sleeveReach) and stays in your hand. While latched the pole is
//      drawn as a 3.7 m arc from the grommet to your hand (9 sections, length kept: the nearer your hand to the
//      grommet the more it bows up) and the bow lifts the body a little (oneBendCap, bothBendCap). Bring the base
//      end to the grommet of the diagonal corner (sleeveReach): it seats with a click and the pole is attached. Let go
//      before that and the pole stays latched, lying straight across the tent; grab it again to carry on. Pull the
//      base end further than popOut past the pole's length from the grommet and the tip comes out.
//      Others see the arc from the synced state (which grommet, held) and the pole's ObjectSync pose (your hand).
//   3. Raise (Cor 12-03): no pushing. One pole seated at both ends lifts the body half way (halfRaise); both poles
//      seated and it stands. Once up it stays up (Cor 12-02 round 6 #9): a seated pole cannot be taken out again.
//   4. Stakes (Cor 12-03 round 13 #10): each corner's webbing tab has a stake hole (a grommet stakeOut past the pole
//      grommet, close to the tent). Let go of a stake near a free one and it stands upright in it, hook facing away
//      from the tent; drive it with the mallet, the axe or a rock from the fire kit (harder hits go further) until it
//      is all the way in: only the hook shows, at the ground, holding the tab down. Four in and the tent stays put.
// No rain fly (Cor 12-02 round 6 #11): the tent is finished once it stands.
// Standing, it is solid (round 6 #10): `solid` holds mesh colliders of the standing dome (TentSetup.SolidMeshes): the
// walls up to 1 m (Default: players and things stop), the roof cap above (Walkthrough: things and rain stop, players'
// heads pass, and FireManager.Covered sees it, so the inside stays dry) and the door (Default, only while the door is
// shut; open, the doorway is free). They exist only while the tent stands, so the laid-out tent stays walkable.
// Round 13 (#13, Cor could walk up onto the roof and fall in): the walls also carry a steep player fence (from 0.45 m
// straight up to 1.25 m, TentSetup.SolidMeshes) so nobody climbs the dome, and the roof cap is solid (Default) for the
// local player unless the door is open or they are inside (feet on the floor within the footprint; RoofForMe), so it
// opens for the head only for people in the tent or coming in through the open door. Layers are per client.
// _CounselorReset (the counselors' board, round 13 #36) packs the tent and lays every part back where it started.
// Pitched: the door tab on the zip opens or closes the door (grab it once; the D door rolls back to its straight edge,
// synced, Cor 12-02 #7), room for four sleeping bags, a lantern hook at the apex (any camp lantern let go near it hangs
// there: CampLights.HookNear, Cor 12-12), dry storage inside.
// Before the poles go in it can still be rolled back up (the roll tab) and moved (the corner handle).
// While a stake is held near the laid-out tent, ghost stakes show where the free loops are (the nearest brighter).
// Held tent parts pass through everything; let go under the ground they come back up onto it (TentPart).
// Every motion has a desktop fallback: Use with a straight pole near a grommet latches its tip, Use near the diagonal
// grommet seats its base; the Use key does the rest. One Manual-sync behaviour holds the tent's state (sent only on
// changes); the bag, poles, stakes and mallet are ordinary synced pickups. The lift tabs (TentLift) are
// no longer built (Cor 12-03: the poles raise it); the code still handles an old scene that has them.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class TentManager : UdonSharpBehaviour
{
    const int KRoll = 1, KCorner = 2, KPole = 3, KStake = 4, KMallet = 5, KZip = 8;   // TentPart.kind (0 is the bag)
    const int PLoose = 0, PLatched = 1, PSeated = 2, PBend = 3;   // poleEndsIn
    const int BendN = 9;                                        // sections in a drawn bent pole

    // ---- parts and visuals (set by TentSetup) -----------------------------------------------------------
    public TentPart bag, roll, corner, mallet, zip;
    public TentPart[] poles, stakes;
    public TentLift[] lifts;              // the two lift tabs (+X side, -X side)
    public Transform[] hammerHeads;       // mallet head, axe blade, kit rocks
    public VRCPickup[] hammerPickups;
    public Transform vis, footprint, rollMesh, bagStub, body, doorRoll, hook, partsSpot;
    public Transform sheet;               // the unrolling body fabric: strip children along local Z (sheetStrips), each 0..stripLen
    public Transform doorPivot;           // the door panel's parent at the D door's straight edge: X scale rolls it open
    public GameObject[] stakeGhosts;      // per corner: faint ghost stake [c], bright one [4 + c]
    // the door tab rides the flap's free (curved) edge while shut and the rolled flap at the straight edge while open
    // (round 13 #11; until then the model arrived turned 180 degrees, so it showed on the back wall)
    public Vector3 doorTabShut = new Vector3(0.27f, 0.554f, 1.235f), doorTabOpen = new Vector3(-0.42f, 0.52f, 1.3f);
    public Transform[] poleArch;          // per diagonal (0-2, 1-3), children of body
    public Transform[] poleBend;          // per pole: the bent pole drawn while latched and held, 9 section children
    public Transform[] poleGrips;         // per pole: its VRCPickup.ExactGrip (pole centre while folded, base end while straight)
    public SkinnedMeshRenderer[] shaped;  // body, door, pole arches: blend shape 0 "mid" (raise 0.5), 1 "down" (raise 0)
    public Transform[] sleeves, stakeLoops;
    public GameObject beds, doorPanels;
    public Transform solid;               // the standing tent's colliders (placed at pos/yaw, active only while it stands)
    public GameObject wallCollider, roofCollider, doorCollider;   // children of solid; the door one only while the door is shut
    public VRC.SDK3.Components.VRCStation[] bedStations;
    public LayerMask groundMask;
    public Vector3[] liftPath;            // per lift tab: its local grab point at raise 1, 0.5, 0 (from the model)
    public Vector3[] zipPath;             // the D door's zipper, shut to open (local; kept for reference, the door tab uses doorTabShut/Open)
    public CampButton phantomButton;      // optional: the camp board's switch row, shows the phantom pusher state
    public TentPart[] homeParts;          // the synced parts (bag, poles, stakes, mallet) and
    public Vector3[] homePos;             // where each started (world), set by the R9Tent patch from the scene
    public Quaternion[] homeRot;
    public bool[] homeKinematic;

    // ---- colours from the supply shack (r27, Cor 12-03 "can we have different colors of tent as well?") -------
    // Each kit (r30: twenty, TentKit_01..20, any colour at run time) is complete. The shack's pool for it holds only the
    // bag: while the bag is out (spawned, active) the kit is out; the bag's owner then lays the other parts out beside
    // the spot (Unpack). Put back (the board's "Put everything back", or the counselors' reset) the bag goes into the
    // pool and the whole kit packs away: every part hidden and parked under the spot (Pack), then dormant (r30, below).
    // With no pool (an old single kit) the kit is always out.
    public VRCObjectPool pool;            // the shack's pool for this colour; its one item is the bag
    public Transform kitSpot;             // where the shack puts the bag; the other parts come out around it
    public Vector3[] kitPos;              // per homeParts: x, z in the spot's frame; y = height above the ground
    public Quaternion[] kitRot;           // per homeParts: rotation in the spot's frame
    public float parkDepth = 3f;          // packed parts wait this far under the spot, hidden

    // ---- twenty kits, one colour picker (r30, Cor 12-03 "20 of literally everything spawnable") -----------------
    // The board's Take spawns the first free kit of the twenty and calls SetColour(chosen) on it: the canvas (body,
    // door, sheet strips), the roll, the tabs and the bag swap to that colour's materials, synced by `colour`. The
    // patch (R9Tents) lists every renderer slot that uses one of the three coloured families and the five materials
    // of each family (index = colour: Green, Orange, Blue, Red, Tan as R9Tents.Colours).
    public Material[] bodyMats, rollMats, sackMats;
    public Renderer[] colourRenderers;    // per entry: the renderer,
    public int[] colourSlots;             // its material slot,
    public int[] colourFamily;            // and which family sits there (0 body, 1 roll, 2 sack)
    // Dormant (r30, Cor: "the items that aren't spawned shouldn't be able to do any network pull"): while the bag is
    // in the pool every other part, the grab tabs, vis and solid are inactive on every client (local, from the bag's
    // active state, which the pool syncs) and this behaviour is disabled: no Update, no ObjectSync, no pickups. The
    // bag's TentPart wakes it (OnEnable / Start: _BagOn); when the bag goes back (OnDisable: _BagOff) it runs on until
    // the kit has packed (the existing Pack handshake), then sleeps sleepAfter seconds later.
    public float sleepAfter = 2f;         // seconds packed and quiet before the kit goes dormant
    public float sleepCap = 10f;          // bag in the pool this long: dormant even if the packed state never arrived

    // ---- tunables -------------------------------------------------------------------------------------------
    public float half = 1.3f;             // footprint is 2 * half square
    public float apex = 1.3f;
    public float maxSlope = 12f;          // degrees
    public float maxRise = 0.35f;         // metres between the highest and lowest sample
    public float shakeSpeed = 3f;         // m/s hand flick that snaps a pole straight
    public float sleeveReach = 0.15f;     // pole tip this close to a grommet latches; base end this close to the diagonal grommet seats
    public float popOut = 0.45f;          // a latched pole's base pulled this far past its length from the grommet: the tip comes out
    public float gripIn = 0.1f;           // the hand sits this far in from the base end
    public float oneBendCap = 0.25f;      // how far one bent pole lifts the body
    public float bothBendCap = 0.45f;     // with the other pole bent or seated too
    public float stakeReach = 0.2f;
    public float ghostReach = 2f;         // a held stake this close to a free loop shows the ghost stakes
    public float glowReach = 0.3f;        // a hand this close to a grab handle lights its glow
    public float stakeFull = 0.245f;      // driven depth that counts as in: all the way, the hook at the ground
    public float stakeSet = 0.12f;        // a set stake's origin this far above the ground (its tip just in)
    public float stakeOut = 0.075f;       // the stake hole: this far out from the corner along the diagonal (make_tent.py CORNER_STAKE)
    public float hitMin = 1f;             // m/s downward head speed that counts as a hit
    public float poleLength = 3.7f;
    public float soloCap = 0.45f;         // how far one person alone can lift it
    public float halfRaise = 0.5f;        // one pole seated lifts the body this far; both seated: all the way
    public float lockAt = 0.9f;           // two people past this lock it standing
    public float autoLift = 1.5f;         // seconds for a desktop lift

    public FireManager sfx;               // the fire kit's sound pool
    public bool demo;
    public Vector3 demoFlat, demoSteep;
    public float demoFlatYaw;

    // ---- synced state -----------------------------------------------------------------------------------------
    [UdonSynced] public bool placed;      // the tent is out of the bag at pos/yaw
    [UdonSynced] public float unroll;     // 0 rolled up, 1 lying flat
    [UdonSynced] public Vector3 pos;
    [UdonSynced] public float yaw;
    [UdonSynced] public int[] poleCorner = new int[] { -1, -1 };   // the corner the pole's first end went into
    [UdonSynced] public int[] poleEndsIn = new int[2];             // PLoose, PLatched (tip in, lying), PSeated (attached), PBend (tip in, held, bending)
    [UdonSynced] public bool[] poleStraight = new bool[2];
    [UdonSynced] public int[] poleHolder = new int[] { -1, -1 };   // who bends it (player id), while PBend
    [UdonSynced] public bool[] poleShift = new bool[2];            // snapped straight in the hand: drawn shifted so the hand is at the base
    [UdonSynced] public bool raised;      // lifted and locked standing
    [UdonSynced] public bool phantom;     // one lift counts as two
    [UdonSynced] public int[] stakeCorner = new int[] { -1, -1, -1, -1 };
    [UdonSynced] public float[] stakeDepth = new float[4];
    [UdonSynced] public float door;       // 0 shut, 1 open
    [UdonSynced] public int shownParts;   // bit i: homeParts[i] has come out of the unrolling tent
    [UdonSynced] public bool kitOut;      // the parts are laid out (Unpack) for the bag that is out
    [UdonSynced] public int resetN;       // counts resets (pack, unpack, counselors): everyone lets go of the tent's parts
    [UdonSynced] public int colour;       // the canvas colour (index into bodyMats / rollMats / sackMats)

    // ---- local ----------------------------------------------------------------------------------------------
    float rise, shownDoor, sendT, hitCool, flat = 0.25f, shapedAt = -1f;
    bool dirty, rollingOut, rollingBack, dragging, bedsOn = true, wasRaised, phantomShown, liftWarned;
    float dragYaw0, handYaw0;
    Vector3[] lastHead; bool[] headLive;
    Vector3[] lastPolePos; float[] poleFlick;
    bool ready;
    float[] heardDepth;
    Transform[] bendSegs;                 // poleBend children, BendN per pole
    Vector3[] arcPts;                     // scratch: BendN + 1 points along an arc
    float[] bendLift, bendTick;           // per pole: how much its bow lifts the body (0..1), last haptic step
    bool[] bendShown;
    int[] poleKey, gripKey, heardPole;    // what the pole collider / grip / sound last showed
    BoxCollider[] poleBoxes; Vector3[] foldSize, foldCentre;
    int ghostKey = -1;                    // which ghost stakes show: bit per faint corner, + 16 * (bright corner + 1)
    float sheetAt = -1f;
    int solidKey = -1;                    // what the colliders show: 0 none, 1 standing with the door shut, 2 door open
    Vector3[] lookHome;                   // per pole: the folded look's own local position (a folded pole held at its base is drawn moved)
    int outShown = -1;                    // the bag's spawned state as last shown here (-1 not yet)
    float outT;                           // seconds since it changed
    int heardReset;
    bool asleep;                          // the parts are inactive and this behaviour disabled (r30)
    float quietT;                         // seconds the bag has been in the pool with the kit packed
    int colourShown = -1;
    int heardN, wakeHeard;                // deserializations so far / at the last wake
    bool wakeCheckPending;

    void Start() { Init(); }

    void Init()
    {
        if (ready) return;
        ready = true;
        lastHead = new Vector3[hammerHeads.Length]; headLive = new bool[hammerHeads.Length];
        lastPolePos = new Vector3[2]; poleFlick = new float[2];
        bendLift = new float[2]; bendTick = new float[2]; bendShown = new bool[2];
        poleKey = new int[] { -1, -1 }; gripKey = new int[] { -1, -1 }; heardPole = new int[] { -1, -1 };
        arcPts = new Vector3[BendN + 1];
        if (stakeGhosts != null) for (int i = 0; i < stakeGhosts.Length; i++) if (stakeGhosts[i] != null) stakeGhosts[i].SetActive(false);
        poleBoxes = new BoxCollider[2]; foldSize = new Vector3[2]; foldCentre = new Vector3[2]; lookHome = new Vector3[2];
        for (int p = 0; p < 2; p++)
        {
            poleBoxes[p] = poles[p].gameObject.GetComponent<BoxCollider>();
            if (poleBoxes[p] != null) { foldSize[p] = poleBoxes[p].size; foldCentre[p] = poleBoxes[p].center; }
            if (poles[p].looks != null && poles[p].looks.Length > 0 && poles[p].looks[0] != null) lookHome[p] = poles[p].looks[0].transform.localPosition;
        }
        heardReset = resetN;
        if (poleBend != null && poleBend.Length == 2)
        {
            bendSegs = new Transform[2 * BendN];
            for (int p = 0; p < 2; p++)
            {
                for (int k = 0; k < BendN && k < poleBend[p].childCount; k++) bendSegs[p * BendN + k] = poleBend[p].GetChild(k);
                poleBend[p].gameObject.SetActive(false);
            }
        }
        else Debug.LogWarning("[Tent] no bent-pole sections (rebuild the tent): latched poles are drawn straight");
        ShowPhantom();
        // dormant in the scene (R9Tents parks the parts inactive): remember that, so the first wake turns them on
        asleep = pool != null && poles[0] != null && !poles[0].gameObject.activeSelf;
        Debug.Log("[Tent] ready: " + stakes.Length + " stakes, " + poles.Length + " poles, " + lifts.Length + " lift tabs, " + hammerHeads.Length + " things to hammer with, demo " + demo + ", phantom pusher " + phantom);
    }

    // ---- geometry -------------------------------------------------------------------------------------------
    Quaternion Rot() { return Quaternion.Euler(0f, yaw, 0f); }
    Vector3 W(Vector3 local) { return pos + Rot() * local; }
    Vector3 CornerLocal(int c)
    {
        float x = (c == 1 || c == 2) ? half : -half;
        float z = (c == 0 || c == 1) ? half : -half;
        return new Vector3(x, 0f, z);
    }
    Vector3 SleeveAt(int c) { return W(CornerLocal(c) + Vector3.up * 0.012f); }            // the corner grommet
    Vector3 StakeAt(int c) { Vector3 k = CornerLocal(c); return W(k + k.normalized * stakeOut); }
    Quaternion StakeRot(int c) { Vector3 k = CornerLocal(c); k.y = 0f; return Rot() * Quaternion.LookRotation(k.normalized); }   // hook (+Z) away from the tent
    public Vector3 HookAt() { return W(new Vector3(0f, apex - 0.15f, 0f)); }
    int Opposite(int c) { return (c + 2) % 4; }
    int Diagonal(int c) { return c % 2; }
    bool Attached(int p) { return poleEndsIn[p] == PSeated; }
    public bool BothAttached() { return Attached(0) && Attached(1); }
    public bool Up() { return raised && BothAttached() && rise > 0.95f; }
    int StakesSet() { int n = 0; for (int s = 0; s < 4; s++) if (stakeCorner[s] >= 0) n++; return n; }
    int StakesIn() { int n = 0; for (int s = 0; s < 4; s++) if (stakeCorner[s] >= 0 && stakeDepth[s] >= stakeFull) n++; return n; }
    bool PolesOut() { return poleCorner[0] < 0 && poleCorner[1] < 0; }
    bool Movable() { return placed && unroll >= 1f && PolesOut() && StakesSet() == 0; }

    // the lift tab's local grab point at raise r (piecewise between the model's three shapes)
    Vector3 LiftLocal(int i, float r)
    {
        if (r >= 0.5f) return Vector3.Lerp(liftPath[i * 3 + 1], liftPath[i * 3], (r - 0.5f) * 2f);
        return Vector3.Lerp(liftPath[i * 3 + 2], liftPath[i * 3 + 1], r * 2f);
    }

    // a tab held at local height ly: how far up that side is lifted (the inverse of LiftLocal)
    public float LiftPushAt(int i, Vector3 world)
    {
        float ly = (Quaternion.Inverse(Rot()) * (world - pos)).y;
        float y1 = liftPath[i * 3].y, ym = liftPath[i * 3 + 1].y, y0 = liftPath[i * 3 + 2].y;
        if (ly <= ym) return 0.5f * Mathf.Clamp01((ly - y0) / Mathf.Max(0.01f, ym - y0));
        return 0.5f + 0.5f * Mathf.Clamp01((ly - ym) / Mathf.Max(0.01f, y1 - ym));
    }

    bool groundOk;   // set by GroundAt: did the ray find ground
    float GroundAt(Vector3 p)
    {
        RaycastHit h;
        groundOk = Physics.Raycast(p + Vector3.up * 1.1f, Vector3.down, out h, 4f, groundMask, QueryTriggerInteraction.Ignore);
        return groundOk ? h.point.y : p.y;
    }

    void Own() { if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }
    void Send() { Own(); RequestSerialization(); dirty = false; sendT = 0f; }
    void SendSoon() { Own(); dirty = true; }

    // ---- step 1: unroll ------------------------------------------------------------------------------------
    // the bag lies on the ground: the tent will unroll from it along the bag's forward direction
    void PlaceFromBag()
    {
        Vector3 f = bag.transform.forward; f.y = 0f;
        if (f.sqrMagnitude < 0.01f) f = Vector3.forward;
        f.Normalize();
        yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        Vector3 b = bag.transform.position;
        pos = b + f * half;
        pos.y = GroundAt(pos);
        placed = true; unroll = 0.02f;
        bag.Kinematic(true);
        Debug.Log("[Tent] unrolling from the bag at " + pos.ToString("F1") + " yaw " + yaw.ToString("F0"));
        Send();
    }

    // samples the ground under the corners and the middle; flat enough and it lies flat, otherwise it rolls back
    bool LayFlat()
    {
        float lo = 999f, hi = -999f; float[] h = new float[5]; bool missed = false;
        for (int c = 0; c < 5; c++)
        {
            Vector3 p = c < 4 ? W(CornerLocal(c)) : pos;
            h[c] = GroundAt(p);
            if (!groundOk) missed = true;
            lo = Mathf.Min(lo, h[c]); hi = Mathf.Max(hi, h[c]);
        }
        float slope = 0f;
        for (int c = 0; c < 4; c++) slope = Mathf.Max(slope, Mathf.Atan2(Mathf.Abs(h[c] - h[(c + 1) % 4]), 2f * half) * Mathf.Rad2Deg);
        float diff = hi - lo;
        Debug.Log("[Tent] ground check: slope " + slope.ToString("F1") + " deg, height difference " + diff.ToString("F2") + " m");
        if (missed) Debug.Log("[Tent] no ground found under part of the footprint");
        if (missed || slope > maxSlope || diff > maxRise)
        {
            Debug.Log("[Tent] too steep to lie flat: rolling back");
            rollingOut = false; rollingBack = true;
            roll.Haptic(0.3f, 0.4f);
            SendSoon();
            return false;
        }
        pos.y = h[4];
        unroll = 1f; rollingOut = false;
        roll.Haptic(0.12f, 0.8f); corner.Haptic(0.12f, 0.8f);
        Debug.Log("[Tent] unrolled flat at " + pos.ToString("F1") + " yaw " + yaw.ToString("F0"));
        Send();
        return true;
    }

    void Packed()
    {
        rollingBack = false; rollingOut = false;
        unroll = 0f; placed = false; door = 0f; raised = false;
        Vector3 b = W(new Vector3(0f, 0.15f, -half));
        bag.Place(b, Rot());
        bag.Kinematic(false);
        roll.Haptic(0.15f, 0.8f);
        Debug.Log("[Tent] rolled up and back in the bag");
        Send();
    }

    // ---- step 2: poles ---------------------------------------------------------------------------------------
    // A straight pole runs along its local Y: the tip is the +Y end, the base (where the hand is) the -Y end. A pole
    // snapped straight in the hand was grabbed at its middle, so its straight look is drawn shifted up (poleShift)
    // until it is let go.
    // A folded pole held at its base grip (it was lying straight when taken, then folded in the hand) is drawn moved
    // the other way, down to the hand (audit r25: it was left floating 1.75 m from the hand); poleShift covers both.
    float ShiftY(int p)
    {
        if (!poleShift[p]) return 0f;
        float s = poleLength * 0.5f - gripIn;
        return poleStraight[p] ? s : -s;
    }
    Vector3 PoleBase(int p) { Transform t = poles[p].transform; return t.position + t.up * (ShiftY(p) - poleLength * 0.5f); }
    Vector3 PoleTip(int p) { Transform t = poles[p].transform; return t.position + t.up * (ShiftY(p) + poleLength * 0.5f); }

    void Straighten(int p, bool straight)
    {
        if (poleStraight[p] == straight) return;
        poleStraight[p] = straight;
        // the hand stays where it took the pole: at the middle (grip 0, taken folded) or at the base (grip 1, taken
        // straight). Snapped straight with the hand at the middle: drawn shifted up so the hand is at the base; folded
        // with the hand at the base: drawn shifted down so the bundle is in the hand.
        bool atBase = gripKey != null && gripKey[p] == 1;
        poleShift[p] = poles[p].Mine() && (straight ? !atBase : atBase);
        poles[p].Haptic(0.12f, straight ? 1f : 0.5f);
        Debug.Log("[Tent] pole " + p + (straight ? " snapped straight" : " folded"));
        Send();
    }

    // let go of a shifted pole: move it so it lies where it was drawn
    void Unshift(int p)
    {
        if (!poleShift[p]) return;
        Transform t = poles[p].transform;
        Vector3 at = t.position + t.up * ShiftY(p);
        poleShift[p] = false;
        poles[p].Place(at, t.rotation);
        Send();
    }

    bool SleeveFree(int p, int c)
    {
        int other = poleCorner[1 - p];
        return !(other >= 0 && Diagonal(other) == Diagonal(c));   // that diagonal already has a pole
    }

    int FreeSleeveNear(int p, Vector3 a, float reach)
    {
        if (!placed || unroll < 1f) return -1;
        int best = -1; float bd = reach;
        for (int c = 0; c < 4; c++)
        {
            if (!SleeveFree(p, c)) continue;
            float d = Vector3.Distance(a, SleeveAt(c));
            if (d < bd) { bd = d; best = c; }
        }
        return best;
    }

    // desktop: the free grommet nearest anywhere along the held pole
    int FreeSleeveAlong(int p, float reach)
    {
        if (!placed || unroll < 1f) return -1;
        Vector3 a = PoleBase(p), b = PoleTip(p), ab = b - a;
        float l2 = Mathf.Max(0.0001f, ab.sqrMagnitude);
        int best = -1; float bd = reach;
        for (int c = 0; c < 4; c++)
        {
            if (!SleeveFree(p, c)) continue;
            Vector3 s = SleeveAt(c);
            Vector3 q = a + ab * Mathf.Clamp01(Vector3.Dot(s - a, ab) / l2);
            float d = Vector3.Distance(q, s);
            if (d < bd) { bd = d; best = c; }
        }
        return best;
    }

    // lays a pole straight with its tip in its grommet, pointing from there toward `toward` (world)
    void AimPole(int p, Vector3 toward)
    {
        Vector3 s = SleeveAt(poleCorner[p]);
        Vector3 d = toward - s;
        if (d.sqrMagnitude < 0.0001f) d = W(Vector3.up) - pos;
        d.Normalize();
        poleShift[p] = false;
        poles[p].Place(s + d * (poleLength * 0.5f), Quaternion.FromToRotation(Vector3.up, -d));
    }

    // where a latched pole lies when let go: across the tent, its base beside the far grommet, a little up
    Vector3 PoleRestBase(int p)
    {
        int c = poleCorner[p];
        Vector3 far = CornerLocal(Opposite(c));
        Vector3 side = Vector3.Cross(Vector3.up, far).normalized;
        return W(far + side * 0.45f + Vector3.up * 0.18f);
    }

    // the tip of the held pole went into grommet c: it stays in the hand, bending from there
    void Latch(int p, int c)
    {
        TentPart t = poles[p];
        poleCorner[p] = c; poleEndsIn[p] = PBend; poleStraight[p] = true;
        poleHolder[p] = Networking.LocalPlayer.playerId;
        bendTick[p] = -1f;
        t.Kinematic(false);
        t.Haptic(0.15f, 0.9f);
        Debug.Log("[Tent] pole " + p + ": tip latched in the grommet at corner " + c + ", bring the base end to corner " + Opposite(c));
        Send();
    }

    // a latched pole nobody holds: it lies straight across the tent, tip still in its grommet
    void RestPole(int p)
    {
        poleEndsIn[p] = PLatched; poleHolder[p] = -1;
        poles[p].Kinematic(true);
        AimPole(p, PoleRestBase(p));
        Debug.Log("[Tent] pole " + p + " let go: it lies latched at corner " + poleCorner[p] + " (grab it to carry on)");
        Send();
    }

    // a latched pole grabbed again: back to bending from its grommet
    void Rebend(int p)
    {
        poleEndsIn[p] = PBend; poleHolder[p] = Networking.LocalPlayer.playerId; poleShift[p] = false;
        bendTick[p] = -1f;
        poles[p].Kinematic(false);
        Debug.Log("[Tent] pole " + p + " taken up again, still latched at corner " + poleCorner[p]);
        Send();
    }

    // the base end reached the diagonal grommet: attached
    void SeatSecond(int p)
    {
        TentPart t = poles[p];
        poleEndsIn[p] = PSeated; poleHolder[p] = -1;          // first, so the drop below does not rest it
        if (t.Mine()) { t.Haptic(0.25f, 1f); t.pickup.Drop(); }
        t.Kinematic(true);
        AimPole(p, SleeveAt(Opposite(poleCorner[p])));
        if (BothAttached()) raised = true;   // both poles in: it stands
        Debug.Log("[Tent] pole " + p + " attached at both ends" + (BothAttached() ? ": both poles in, the tent stands" : ": the tent rises half way"));
        Send();
    }

    // the tip came out of its grommet (a latched pole pulled away before it is seated)
    void PullPole(int p)
    {
        TentPart t = poles[p];
        poleCorner[p] = -1; poleEndsIn[p] = PLoose; poleHolder[p] = -1;
        t.Kinematic(false);
        t.Haptic(0.15f, 0.8f);
        Debug.Log("[Tent] pole " + p + " pulled out");
        Send();
    }

    // the circular arc of length poleLength from a (the grommet) to b (the base end), bowing upward; fills arcPts and
    // returns the bow height (0 when the ends are a pole's length or more apart: then it is drawn straight)
    float Arc(Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float c = ab.magnitude;
        Vector3 e = c > 0.001f ? ab / c : Vector3.up;
        float L = poleLength;
        float q = c / L;
        float th = 0f;
        if (q < 0.999f)
        {
            // sin(th) / th = q, th in (0, 2.6]: closer than that the arc would curl round, so the chord is held there
            float qMin = 0.198f;
            if (q < qMin) { q = qMin; c = q * L; }
            th = Mathf.Sqrt(6f * (1f - q));
            if (th > 2.6f) th = 2.6f;
            for (int i = 0; i < 6; i++)
            {
                float f = Mathf.Sin(th) - q * th, df = Mathf.Cos(th) - q;
                if (Mathf.Abs(df) < 0.0001f) break;
                th = Mathf.Clamp(th - f / df, 0.0005f, 2.6f);
            }
        }
        if (th < 0.002f)
        {
            float len = Mathf.Min(c, L + popOut);
            for (int k = 0; k <= BendN; k++) arcPts[k] = a + e * (len * k / BendN);
            return 0f;
        }
        // bow direction: up, square to the chord (a chord near vertical bows toward the tent's middle)
        Vector3 u = Vector3.up - e * e.y;
        if (u.sqrMagnitude < 0.01f) { u = pos - a; u -= e * Vector3.Dot(u, e); }
        if (u.sqrMagnitude < 0.0001f) u = Vector3.Cross(e, Vector3.right);
        u.Normalize();
        float R = L / (2f * th);
        Vector3 o = a + e * (c * 0.5f) - u * (R * Mathf.Cos(th));
        for (int k = 0; k <= BendN; k++)
        {
            float ph = -th + 2f * th * k / BendN;
            arcPts[k] = o + (e * Mathf.Sin(ph) + u * Mathf.Cos(ph)) * R;
        }
        return R * (1f - Mathf.Cos(th));
    }

    // a latched, held pole: its arc from the grommet to the holder's hand (every client: the base end comes from the
    // pole's ObjectSync pose), and how much its bow lifts the body
    void DrawBend(int p)
    {
        int c = poleCorner[p];
        if (c < 0) return;
        Vector3 a = SleeveAt(c);
        float h = Arc(a, PoleBase(p));
        // the bow only lifts the body when the pole runs across the tent, toward the diagonal corner
        Vector3 chord = arcPts[BendN] - a; chord.y = 0f;
        Vector3 diag = SleeveAt(Opposite(c)) - a; diag.y = 0f;
        float along = chord.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector3.Dot(chord.normalized, diag.normalized)) : 0f;
        float reachIn = Mathf.Clamp01(chord.magnitude / Mathf.Max(0.1f, diag.magnitude * 0.5f));   // and is over the tent, not beside its corner
        bendLift[p] = Mathf.Clamp01(h / Mathf.Max(0.1f, apex)) * along * reachIn;
        if (poles[p].Mine())
        {
            float step = Mathf.Floor(h * 5f);
            if (step != bendTick[p]) { if (bendTick[p] >= 0f) poles[p].Haptic(0.02f, 0.15f + 0.1f * Mathf.Min(step, 6f)); bendTick[p] = step; }
        }
        if (bendSegs == null) return;
        for (int k = 0; k < BendN; k++)
        {
            Transform s = bendSegs[p * BendN + k];
            if (s == null) continue;
            Vector3 d = arcPts[k + 1] - arcPts[k];
            float len = d.magnitude;
            if (len < 0.0001f) continue;
            s.SetPositionAndRotation((arcPts[k] + arcPts[k + 1]) * 0.5f, Quaternion.FromToRotation(Vector3.up, d / len));
            s.localScale = new Vector3(1f, len / (poleLength / BendN), 1f);
        }
    }

    // how far bent (not yet seated) poles lift the body: a little for one, more with both poles in play
    float BendTarget()
    {
        float best = 0f; int n = 0;
        for (int p = 0; p < 2; p++)
        {
            if (poleEndsIn[p] == PSeated || poleEndsIn[p] == PBend) n++;
            if (poleEndsIn[p] == PBend) best = Mathf.Max(best, bendLift[p]);
        }
        return best * (n >= 2 ? bothBendCap : oneBendCap);
    }

    // a click for everyone when a pole latches or seats (each client sees the synced change)
    void PoleSounds()
    {
        for (int p = 0; p < 2; p++)
        {
            int s = poleEndsIn[p];
            if (s == heardPole[p]) continue;
            int was = heardPole[p];
            heardPole[p] = s;
            if (was < 0 || sfx == null || poleCorner[p] < 0) continue;
            if (s == PSeated) sfx.Sfx(FireManager.SfxLighter, SleeveAt(Opposite(poleCorner[p])), 0.9f);
            else if (s == PBend && was == PLoose) sfx.Sfx(FireManager.SfxLighter, SleeveAt(poleCorner[p]), 0.5f);
        }
    }

    // ---- step 3: raise ---------------------------------------------------------------------------------------
    // the lift the tabs ask for: two different people needed past soloCap (unless the phantom pusher is on)
    int pushers; float pushTop;
    float LiftTarget()
    {
        pushers = 0; pushTop = 0f;
        if (!placed) return 0f;
        // Cor 12-03: no pushing; the poles raise it. One pole seated: half up; both seated: all the way up
        int seated = 0;
        for (int p = 0; p < 2; p++) if (poleEndsIn[p] == PSeated) seated++;
        if (seated >= 2) return 1f;
        return Mathf.Max(seated == 1 ? halfRaise : 0f, BendTarget());
    }

    void LockUp()
    {
        raised = true; liftWarned = false;
        for (int i = 0; i < lifts.Length; i++) { lifts[i].Haptic(0.25f, 1f); if (lifts[i].Mine()) lifts[i].pickup.Drop(); }
        Debug.Log("[Tent] lifted all the way" + (pushers < 2 ? " (phantom pusher)" : " by two people") + ": the tent stands");
        Send();
    }

    public void _TogglePhantomPusher() { SetPhantom(!phantom); }
    public void _PhantomPusherOn() { SetPhantom(true); }
    public void _PhantomPusherOff() { SetPhantom(false); }

    void SetPhantom(bool on)
    {
        if (phantom == on) return;
        phantom = on;
        Debug.Log("[Tent] phantom pusher " + (on ? "on: one person can lift the tent alone" : "off: lifting it takes two"));
        ShowPhantom();
        Send();
    }

    void ShowPhantom()
    {
        if (phantomButton == null || phantomShown == phantom && phantomButton.on == phantom) return;
        phantomShown = phantom;
        phantomButton.on = phantom;
        phantomButton._Refresh();
    }

    // ---- step 4: stakes ----------------------------------------------------------------------------------------
    int FreeStakeNear(Vector3 a, float reach)
    {
        if (!placed || unroll < 1f) return -1;
        int best = -1; float bd = reach;
        for (int c = 0; c < 4; c++)
        {
            bool taken = false;
            for (int s = 0; s < 4; s++) if (stakeCorner[s] == c) taken = true;
            if (taken) continue;
            float d = Vector3.Distance(a, StakeAt(c) + Vector3.up * stakeSet);
            if (d < bd) { bd = d; best = c; }
        }
        return best;
    }

    void SetStake(int s, int c)
    {
        stakeCorner[s] = c; stakeDepth[s] = 0f;
        stakes[s].Kinematic(true);
        PlaceStake(s);
        stakes[s].Haptic(0.08f, 0.6f);
        Debug.Log("[Tent] stake " + s + " set upright at corner " + c);
        Send();
    }

    void PlaceStake(int s)
    {
        Vector3 g = StakeAt(stakeCorner[s]);
        g.y = GroundAt(g);
        stakes[s].Place(g + Vector3.up * (stakeSet - stakeDepth[s]), StakeRot(stakeCorner[s]));
    }

    void HitStake(int s, float speed, int hammer)
    {
        if (stakeDepth[s] >= stakeFull) return;
        hitCool = 0.25f;
        float add = Mathf.Clamp((speed - 0.8f) * 0.04f, 0.04f, 0.12f);   // 3 to 6 hits all the way in
        stakeDepth[s] = Mathf.Min(stakeFull, stakeDepth[s] + add);
        PlaceStake(s);
        VRCPickup hp = hammerPickups[hammer];
        if (hp != null && hp.IsHeld && hp.currentPlayer == Networking.LocalPlayer) Networking.LocalPlayer.PlayHapticEventInHand(hp.currentHand, 0.08f, 1f, 50f);
        Debug.Log("[Tent] stake " + s + " hit at " + speed.ToString("F1") + " m/s with " + hammerHeads[hammer].name + ", depth " + stakeDepth[s].ToString("F2"));
        if (stakeDepth[s] >= stakeFull) Debug.Log("[Tent] stake " + s + " is in (" + StakesIn() + " of 4)" + (StakesIn() == 4 ? ": the tent is staked down" : ""));
        Send();
    }

    void PullStake(int s)
    {
        stakeCorner[s] = -1; stakeDepth[s] = 0f;
        stakes[s].Kinematic(false);
        stakes[s].Haptic(0.15f, 0.8f);
        Debug.Log("[Tent] stake " + s + " pulled out");
        Send();
    }

    // ---- pitched: the door ------------------------------------------------------------------------
    void SetDoor(float d)
    {
        d = d > 0.5f ? 1f : 0f;
        if (d == door) return;
        door = d;
        zip.Haptic(0.1f, 0.6f);
        Debug.Log("[Tent] door " + (d > 0.5f ? "opened" : "closed"));
        Send();
    }

    // ---- events from the parts -------------------------------------------------------------------------
    public void PartPickup(TentPart t)
    {
        int k = t.kind;
        if (k == KPole && (poleEndsIn[t.index] == PLatched || poleEndsIn[t.index] == PBend)) Rebend(t.index);   // the hand snaps to the base (ExactGrip)
        else if (k == KZip)
        {
            // the door tab: one grab opens or closes the door, then it lets go and rides to its new spot
            if (Up()) SetDoor(door > 0.5f ? 0f : 1f);
            t.pickup.Drop();
        }
        else if (k == KStake && stakeCorner[t.index] >= 0) PullStake(t.index);
        else if (k == KCorner && Movable()) { dragging = true; dragYaw0 = yaw; handYaw0 = t.transform.eulerAngles.y; }
        lastPolePos[0] = poles[0].transform.position; lastPolePos[1] = poles[1].transform.position;
    }

    public void PartDrop(TentPart t)
    {
        int k = t.kind;
        if (k == KRoll && placed && !rollingBack && !rollingOut)
        {
            if (unroll >= 0.85f) LayFlat();
            else if (unroll <= 0.15f || !PolesOut() || StakesSet() > 0) { if (PolesOut() && StakesSet() == 0) Packed(); }
            else { rollingBack = true; Debug.Log("[Tent] let go half way: it rolls back up"); SendSoon(); }
        }
        else if (k == KCorner && dragging) { dragging = false; LayFlat(); }
        else if (k == KPole)
        {
            // let go while bending: it stays latched, lying straight across the tent; a loose shifted pole lies where it was drawn
            if (poleEndsIn[t.index] == PBend) RestPole(t.index);
            else if (poleEndsIn[t.index] == PLoose) Unshift(t.index);
        }
        else if (k == KStake && stakeCorner[t.index] < 0)
        {
            int c = FreeStakeNear(t.transform.position, stakeReach);
            if (c >= 0) SetStake(t.index, c);
        }
    }

    // desktop: the Use key does each motion
    public void PartUse(TentPart t)
    {
        int k = t.kind;
        if (k == KRoll)
        {
            if (!placed) return;
            Own();   // only the owner runs the roll (audit r25: without this a non-owner's Use stuck, and packed it later)
            if (unroll < 1f) { rollingOut = true; Debug.Log("[Tent] unroll (Use)"); }
            else if (PolesOut() && StakesSet() == 0) { rollingBack = true; Debug.Log("[Tent] roll up (Use)"); }
            t.pickup.Drop();
        }
        else if (k == KCorner && Movable())
        {
            yaw += 45f;
            if (dragging) dragYaw0 += 45f;   // the drag in Hands sets yaw from dragYaw0 every frame (audit r25: it snapped back)
            Debug.Log("[Tent] turned 45 degrees (Use)");
            Send();
        }
        else if (k == KPole)
        {
            int p = t.index;
            if (poleEndsIn[p] == PBend)
            {
                // Use near the diagonal grommet seats the base end
                if (Vector3.Distance(PoleBase(p), SleeveAt(Opposite(poleCorner[p]))) < 1.6f) SeatSecond(p);
                else { t.Haptic(0.2f, 0.3f); Debug.Log("[Tent] pole " + p + ": bring the base end to corner " + Opposite(poleCorner[p]) + " and Use again"); }
            }
            else if (poleEndsIn[p] == PLoose)
            {
                // Use with a straight pole near a free grommet latches its tip there; otherwise it folds or snaps straight
                int c = poleStraight[p] ? FreeSleeveAlong(p, 1.0f) : -1;
                if (c >= 0) Latch(p, c);
                else Straighten(p, !poleStraight[p]);
            }
        }
        else if (k == KStake)
        {
            int c = FreeStakeNear(t.transform.position, 1.5f);
            if (c >= 0) { t.pickup.Drop(); SetStake(t.index, c); }
        }
        else if (k == KMallet) UseHammer(0);
        else if (k == KZip) SetDoor(door > 0.5f ? 0f : 1f);
    }

    // a lift tab was grabbed (old scenes only): it lifts; a standing tent stays up
    public void LiftGrab(TentLift l)
    {
        l.lowering = raised;
        liftWarned = false;
        if (!BothAttached()) { l.pickup.Drop(); return; }
        Debug.Log("[Tent] lift tab " + l.index + " taken" + (raised ? " (standing: pull down to lower it)" : (phantom ? " (phantom pusher on)" : "")));
    }

    void UseHammer(int h)
    {
        Vector3 a = hammerHeads[h].position;
        int best = -1; float bd = 1.2f;
        for (int s = 0; s < 4; s++)
        {
            if (stakeCorner[s] < 0 || stakeDepth[s] >= stakeFull) continue;
            float d = Vector3.Distance(a, stakes[s].transform.position);
            if (d < bd) { bd = d; best = s; }
        }
        if (best >= 0) HitStake(best, 3f, h);
    }

    // a stake went deeper (here or on another client's sync): a thunk at the stake, for everyone
    void StakeSounds()
    {
        if (stakeDepth == null || stakeDepth.Length != stakes.Length) return;
        if (heardDepth == null) { heardDepth = new float[stakes.Length]; for (int s = 0; s < stakes.Length; s++) heardDepth[s] = stakeDepth[s]; return; }
        for (int s = 0; s < stakes.Length; s++)
        {
            float d = stakeDepth[s];
            if (d > heardDepth[s] + 0.004f && sfx != null) sfx.Sfx(FireManager.SfxStake, stakes[s].transform.position + Vector3.up * 0.15f, 1f);
            heardDepth[s] = d;
        }
    }

    // ---- every frame -----------------------------------------------------------------------------------------
    void Update()
    {
        if (!ready) Init();
        if (!KitCheck()) return;   // packed away in the shack: nothing to draw or watch (and soon dormant: KitCheck)
        float dt = Mathf.Max(Time.deltaTime, 0.0001f);
        if (hitCool > 0f) hitCool -= dt;
        StakeSounds();
        PoleSounds();
        Hands(dt);
        if (Networking.IsOwner(gameObject))
        {
            if (rollingOut) { unroll = Mathf.MoveTowards(unroll, 1f, dt * 0.9f); dirty = true; if (unroll >= 1f) { unroll = 0.99f; LayFlat(); } }
            if (rollingBack) { unroll = Mathf.MoveTowards(unroll, 0f, dt * 0.9f); dirty = true; if (unroll <= 0f) Packed(); }
            Reveal();
            sendT += dt;
            if (dirty && sendT >= 0.2f) Send();
        }
        Draw(dt);
        if (demo && Networking.IsMaster) RunDemo(dt);
    }

    // what the local player's hands are doing with the parts they hold
    void Hands(float dt)
    {
        // bag on the ground and the roll handle pulled away from it: the tent starts to unroll
        if (roll.Mine() && !rollingBack && !rollingOut)
        {
            if (!placed)
            {
                if (Vector3.Distance(roll.transform.position, bag.transform.position) > 0.45f && !bag.Held()) PlaceFromBag();
            }
            else if (unroll < 1f || (PolesOut() && StakesSet() == 0))
            {
                Vector3 l = Quaternion.Inverse(Rot()) * (roll.transform.position - pos);
                float u = Mathf.Clamp01((l.z + half) / (2f * half));
                if (Mathf.Abs(u - unroll) > 0.01f)
                {
                    if (Mathf.Floor(u * 10f) != Mathf.Floor(unroll * 10f)) roll.Haptic(0.03f, 0.3f);
                    unroll = Mathf.Min(u, 0.999f); SendSoon();
                }
            }
        }
        // dragging and turning by the corner handle
        if (dragging && corner.Mine())
        {
            yaw = dragYaw0 + Mathf.DeltaAngle(handYaw0, corner.transform.eulerAngles.y);
            Vector3 c = corner.transform.position - Rot() * new Vector3(half + 0.1f, 0f, half + 0.1f);
            c.y = GroundAt(c);
            pos = c; SendSoon();
        }
        // poles: a fast flick snaps a folded pole straight; a straight pole's tip near a free grommet latches there.
        // Latched and held: the base end near the diagonal grommet seats it, pulled well past the pole's length away
        // the tip comes out. A bending pole whose holder is gone lies down latched (the master cleans up after leavers).
        for (int p = 0; p < 2; p++)
        {
            TentPart t = poles[p];
            int st = poleEndsIn[p];
            if (st == PBend)
            {
                bool mine = t.Mine();
                if (!mine)
                {
                    VRCPlayerApi bender = VRCPlayerApi.GetPlayerById(poleHolder[p]);
                    bool gone = !Utilities.IsValid(bender);
                    if (!demoBend && ((poleHolder[p] == Networking.LocalPlayer.playerId) || (gone && Networking.IsMaster))) RestPole(p);
                    continue;
                }
                Vector3 b = PoleBase(p);
                if (Vector3.Distance(b, SleeveAt(poleCorner[p])) > poleLength + popOut) { PullPole(p); continue; }
                if (Vector3.Distance(b, SleeveAt(Opposite(poleCorner[p]))) < sleeveReach) SeatSecond(p);
                continue;
            }
            if (!t.Mine() || st != PLoose) continue;
            Vector3 now = t.transform.position;
            float speed = (now - lastPolePos[p]).magnitude / dt;
            lastPolePos[p] = now;
            if (!poleStraight[p]) { if (speed > shakeSpeed) Straighten(p, true); continue; }
            int c = FreeSleeveNear(p, PoleTip(p), sleeveReach);
            if (c >= 0) Latch(p, c);
        }
        // lift tabs: the hand's height is the lift (desktop: holding it lifts over autoLift s)
        for (int i = 0; i < lifts.Length; i++)
        {
            TentLift l = lifts[i];
            if (!l.Mine()) continue;
            float push;
            if (l.autoPush) push = Mathf.MoveTowards(l.push, l.lowering ? 0f : 1f, dt / autoLift);
            else push = LiftPushAt(i, l.transform.position);
            if (!l.lowering && !raised)
            {
                float r = LiftTarget();
                if (Mathf.Floor(r * 8f) != Mathf.Floor(rise * 8f)) l.Haptic(0.03f, 0.25f);
                if (pushers == 1 && !phantom && push > soloCap + 0.08f && !liftWarned) { liftWarned = true; l.Haptic(0.2f, 0.5f); Debug.Log("[Tent] too heavy alone: it takes two people to lift it all the way"); }
            }
            l.SetPush(push, dt);
        }
        if (!raised && BothAttached())
        {
            bool mine = false;
            for (int i = 0; i < lifts.Length; i++) if (lifts[i].Mine()) mine = true;
            if (mine)
            {
                float target = LiftTarget();
                if (target >= lockAt && (pushers == 2 || phantom)) LockUp();
            }
        }
        // hammers: a head moving down fast at the top of a set stake drives it
        for (int h = 0; h < hammerHeads.Length; h++)
        {
            VRCPickup hp = hammerPickups[h];
            bool held = hp != null && hp.IsHeld && hp.currentPlayer == Networking.LocalPlayer;
            if (!held) { headLive[h] = false; continue; }
            Vector3 a = hammerHeads[h].position;
            if (!headLive[h]) { headLive[h] = true; lastHead[h] = a; continue; }
            Vector3 v = (a - lastHead[h]) / dt;
            lastHead[h] = a;
            if (hitCool > 0f || v.y > -hitMin) continue;
            for (int s = 0; s < 4; s++)
            {
                if (stakeCorner[s] < 0 || stakeDepth[s] >= stakeFull || stakes[s].Held()) continue;
                Vector3 top = stakes[s].transform.position + Vector3.up * 0.15f;
                if (Vector3.Distance(a, top) < 0.15f) { HitStake(s, -v.y, h); break; }
            }
        }
        StakeGhosts();
        Glows();
    }

    // while the local player holds a loose stake near the laid-out tent: ghost stakes at the free loops, nearest brighter
    void StakeGhosts()
    {
        if (stakeGhosts == null || stakeGhosts.Length < 8) return;
        int key = 0;
        if (placed && unroll >= 1f)
        {
            Vector3 a = Vector3.zero; bool holding = false;
            for (int s = 0; s < stakes.Length; s++) if (stakeCorner[s] < 0 && stakes[s].Mine()) { a = stakes[s].transform.position; holding = true; }
            if (holding)
            {
                int best = -1; float bd = ghostReach;
                for (int c = 0; c < 4; c++)
                {
                    bool taken = false;
                    for (int s = 0; s < 4; s++) if (stakeCorner[s] == c) taken = true;
                    if (taken) continue;
                    key |= 1 << c;
                    float d = Vector3.Distance(a, StakeAt(c));
                    if (d < bd) { bd = d; best = c; }
                }
                key = best < 0 ? 0 : key + 16 * (best + 1);
            }
        }
        if (key == ghostKey) return;
        ghostKey = key;
        int bright = key / 16 - 1;
        for (int c = 0; c < 4; c++)
        {
            bool free = (key & (1 << c)) != 0;
            GameObject f = stakeGhosts[c], b = stakeGhosts[4 + c];
            if (free)
            {
                Vector3 g = StakeAt(c); g.y = GroundAt(g);
                Vector3 at = g + Vector3.up * stakeSet;   // where SetStake puts it (PlaceStake, depth 0)
                if (f != null) f.transform.SetPositionAndRotation(at, StakeRot(c));
                if (b != null) b.transform.SetPositionAndRotation(at, StakeRot(c));
            }
            if (f != null) f.SetActive(free && c != bright);
            if (b != null) b.SetActive(free && c == bright);
        }
    }

    // grab handles light up while one of the local player's hands is near
    void Glows()
    {
        VRCPlayerApi me = Networking.LocalPlayer;
        if (!Utilities.IsValid(me)) return;
        Vector3 l = me.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand).position;
        Vector3 r = me.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position;
        GlowNear(roll, l, r);
        GlowNear(corner, l, r);
        GlowNear(zip, l, r);
    }

    void GlowNear(TentPart t, Vector3 l, Vector3 r)
    {
        if (t == null || t.glow == null) return;
        Vector3 c = t.transform.position;
        t.Glow(Vector3.Distance(c, l) < glowReach || Vector3.Distance(c, r) < glowReach);
    }

    // body, door and pole arches follow the raise through their two blend shapes
    void Shape(float r)
    {
        if (Mathf.Abs(r - shapedAt) < 0.002f) return;
        shapedAt = r;
        float mid = r >= 0.5f ? (1f - r) * 2f : r * 2f;
        float down = r >= 0.5f ? 0f : 1f - r * 2f;
        for (int i = 0; i < shaped.Length; i++)
        {
            if (shaped[i] == null) continue;
            shaped[i].SetBlendShapeWeight(0, mid * 100f);
            shaped[i].SetBlendShapeWeight(1, down * 100f);
        }
    }

    // the unrolling fabric: strips of the lying body's own layout up to the roll (the last one cut short by scale)
    void DrawSheet(float u)
    {
        if (sheet == null) return;
        bool on = u > 0f && u < 1f;
        if (!on) { if (sheetAt != -2f) { sheetAt = -2f; sheet.gameObject.SetActive(false); } return; }
        if (Mathf.Abs(u - sheetAt) < 0.001f) return;
        if (sheetAt < 0f) sheet.gameObject.SetActive(true);
        sheetAt = u;
        int n = sheet.childCount;
        if (n == 0) return;
        float len = 2f * half / n, edge = 2f * half * u;   // from the back edge (-half)
        for (int k = 0; k < n; k++)
        {
            Transform s = sheet.GetChild(k);
            float z0 = k * len;
            bool show = z0 < edge;
            if (s.gameObject.activeSelf != show) s.gameObject.SetActive(show);
            if (show) s.localScale = new Vector3(1f, 1f, Mathf.Clamp01((edge - z0) / len));
        }
    }

    // ---- drawing (every client, from the synced state) ------------------------------------------------------
    // poles: the bent sections while latched and held; collider, straight look and grip follow fold / straight / shift
    void DrawPoles()
    {
        for (int p = 0; p < 2; p++)
        {
            bool bend = placed && poleEndsIn[p] == PBend;
            if (bend != bendShown[p])
            {
                bendShown[p] = bend;
                if (bendSegs != null) poleBend[p].gameObject.SetActive(bend);
                if (!bend) bendLift[p] = 0f;
                if (poleBoxes[p] != null) poleBoxes[p].enabled = !bend;   // the held, unseen straight collider would swat things (Hide re-disables a seated one)
            }
            if (bend) DrawBend(p);

            TentPart t = poles[p];
            int key = (poleStraight[p] ? 1 : 0) + (poleShift[p] ? 2 : 0);
            if (key != poleKey[p])
            {
                poleKey[p] = key;
                float sy = ShiftY(p);
                if (poleBoxes[p] != null)
                {
                    poleBoxes[p].size = poleStraight[p] ? new Vector3(0.07f, poleLength, 0.07f) : foldSize[p];   // a straight pole is grabbable anywhere along it
                    poleBoxes[p].center = poleStraight[p] ? new Vector3(0f, sy, 0f) : foldCentre[p] + new Vector3(0f, sy, 0f);
                }
                if (t.looks != null && t.looks.Length > 1 && t.looks[1] != null) t.looks[1].transform.localPosition = new Vector3(0f, poleStraight[p] ? sy : 0f, 0f);
                if (t.looks != null && t.looks.Length > 0 && t.looks[0] != null) t.looks[0].transform.localPosition = lookHome[p] + new Vector3(0f, poleStraight[p] ? 0f : sy, 0f);
            }
            // the grip moves only while nobody holds it (a held pickup keeps the grip it was taken by)
            if (poleGrips != null && p < poleGrips.Length && poleGrips[p] != null)
            {
                int gk = poleStraight[p] ? 1 : 0;
                if (gk != gripKey[p] && !t.Held())
                {
                    gripKey[p] = gk;
                    poleGrips[p].localPosition = poleStraight[p] ? new Vector3(0f, gripIn - poleLength * 0.5f, 0f) : Vector3.zero;
                }
            }
        }
    }

    void Draw(float dt)
    {
        bag.Hide(placed);
        bag.Look(0);
        vis.gameObject.SetActive(placed);
        DrawPoles();
        float target = LiftTarget();
        rise = Mathf.MoveTowards(rise, target, dt * (target > rise ? 2.5f : (raised ? 0.7f : 0.8f)));
        shownDoor = Mathf.MoveTowards(shownDoor, door, dt * 1.6f);
        for (int p = 0; p < 2; p++)
        {
            poles[p].Hide(Attached(p) || !PartShown(poles[p]));
            if (Attached(p)) continue;
            bool bent = poleEndsIn[p] == PBend && bendSegs != null;   // drawn by its bent sections instead
            poles[p].Look(bent ? -1 : (poleStraight[p] ? 1 : 0));
        }
        if (homeParts != null && pool != null)
            for (int i = 0; i < homeParts.Length; i++)
            {
                TentPart t = homeParts[i];
                if (t != null && t != bag && t.kind != KPole) t.Hide(!Shown(i));
            }
        bool bedsUp = placed && Up();   // the beds stay active (stations misbehave when toggled); only their colliders switch
        if (placed) beds.transform.SetPositionAndRotation(pos, Rot());
        if (bedsUp != bedsOn) { bedsOn = bedsUp; for (int b = 0; b < bedStations.Length; b++) { bedStations[b].GetComponent<Collider>().enabled = bedsUp; bedStations[b].transform.GetChild(0).gameObject.SetActive(bedsUp); } }
        if (raised != wasRaised)
        {
            wasRaised = raised;
            if (raised) for (int i = 0; i < lifts.Length; i++) if (lifts[i].Mine() && !lifts[i].lowering) lifts[i].pickup.Drop();
        }
        DrawSolid();
        if (!placed)
        {
            // only the roll handle shows, at the bag, once the bag lies still on the ground
            bool resting = !bag.Held() && bag.rb != null && bag.rb.velocity.sqrMagnitude < 0.01f;
            roll.Hide(!resting && !roll.Mine());
            if (!roll.Mine()) roll.transform.SetPositionAndRotation(bag.transform.position + bag.transform.forward * 0.25f + Vector3.up * 0.05f, bag.transform.rotation);
            corner.Hide(true); zip.Hide(true);
            for (int i = 0; i < lifts.Length; i++) lifts[i].Hide(true);
            return;
        }
        vis.SetPositionAndRotation(pos, Rot());
        float u = Mathf.Clamp01(unroll);
        footprint.localScale = new Vector3(2f * half, 0.01f, Mathf.Max(0.02f, 2f * half * u));
        footprint.localPosition = new Vector3(0f, 0.005f, -half + half * u);
        float rr = 0.13f * (1f - u) + 0.03f;
        rollMesh.localScale = new Vector3(rr * 2f, half, rr * 2f);
        rollMesh.localPosition = new Vector3(0f, rr, -half + 2f * half * u);
        rollMesh.gameObject.SetActive(u < 1f);
        bagStub.gameObject.SetActive(u < 1f);
        DrawSheet(u);
        for (int c = 0; c < 4; c++) { sleeves[c].gameObject.SetActive(u >= 1f); stakeLoops[c].gameObject.SetActive(u >= 1f); }

        // the body lies on the floor once unrolled, flatter without both poles in; the arches show per attached pole
        bool lying = u >= 1f;
        body.gameObject.SetActive(lying);
        int nIn = 0;   // a bent pole fills the body out as much as an attached one
        for (int p = 0; p < 2; p++) if (poleEndsIn[p] == PSeated || poleEndsIn[p] == PBend) nIn++;
        flat = Mathf.MoveTowards(flat, 0.25f + 0.375f * nIn, dt * 1.5f);
        if (lying)
        {
            body.localScale = new Vector3(1f, flat, 1f);
            Shape(rise);
        }
        for (int d = 0; d < 2; d++)
        {
            bool on = (Attached(0) && Diagonal(poleCorner[0]) == d) || (Attached(1) && Diagonal(poleCorner[1]) == d);
            poleArch[d].gameObject.SetActive(on);
        }
        bool up = Up();
        bool open = up && shownDoor >= 0.3f;
        // the D door rolls toward its straight edge (doorPivot X scale), the rolled door shows from half way
        float sd = up ? shownDoor : 0f;
        if (doorPivot != null) doorPivot.localScale = new Vector3(Mathf.Max(0.05f, 1f - sd), 1f, 1f);
        doorRoll.gameObject.SetActive(up && sd >= (doorPivot != null ? 0.5f : 0.3f));
        doorPanels.SetActive(doorPivot != null ? sd < 0.95f : !open);
        hook.gameObject.SetActive(up);

        // local grab points
        roll.Hide(!(u < 1f || (PolesOut() && StakesSet() == 0)) && !roll.Mine());
        if (!roll.Mine()) roll.transform.SetPositionAndRotation(W(new Vector3(0f, rr * 0.6f, -half + 2f * half * u + rr)), Rot());   // the pull tab on the roll's leading side
        corner.Hide(!Movable() && !corner.Mine());
        if (!corner.Mine()) corner.transform.SetPositionAndRotation(W(new Vector3(half + 0.1f, 0.08f, half + 0.1f)), Rot());
        zip.Hide(!up && !zip.Mine());
        if (!zip.Mine()) zip.transform.SetPositionAndRotation(W(Vector3.Lerp(doorTabShut, doorTabOpen, shownDoor)), Rot());
        bool liftable = false;   // Cor 12-03: no lift tabs, the poles raise it
        for (int i = 0; i < lifts.Length; i++)
        {
            TentLift l = lifts[i];
            l.Hide(!liftable && !l.Mine());
            if (!l.Mine()) l.transform.SetPositionAndRotation(W(LiftLocal(i, rise)), Rot() * Quaternion.Euler(0f, i == 0 ? 90f : -90f, 0f));
        }
    }

    // the standing tent's colliders: on (at the tent) once it stands, the door's only while the door is shut
    void DrawSolid()
    {
        int key = (placed && Up()) ? (door > 0.5f ? 2 : 1) : 0;
        RoofForMe(key);
        if (key == solidKey) return;
        solidKey = key;
        if (solid != null)
        {
            if (key > 0) solid.SetPositionAndRotation(pos, Rot());
            solid.gameObject.SetActive(key > 0);
        }
        if (doorCollider != null) doorCollider.SetActive(key == 1);
    }

    // the roof cap for the local player (round 13 #13): Walkthrough (17) while the door is open or they are inside,
    // else Default (0), so nobody falls in through it. "Inside" is set only with the feet down on the floor within the
    // footprint and kept until they leave the footprint, so jumping inside never turns the roof solid round a head.
    bool meInside; int roofLayerShown = -1;
    void RoofForMe(int key)
    {
        if (roofCollider == null) return;
        VRCPlayerApi me = Networking.LocalPlayer;
        if (key == 0 || !Utilities.IsValid(me)) meInside = false;
        else
        {
            Vector3 l = Quaternion.Inverse(Rot()) * (me.GetPosition() - pos);
            float m = Mathf.Max(Mathf.Abs(l.x), Mathf.Abs(l.z));
            if (m > half + 0.15f) meInside = false;
            else if (m < half && l.y < 0.5f && l.y > -0.5f) meInside = true;
        }
        int layer = (key == 2 || meInside) ? 17 : 0;
        if (layer == roofLayerShown) return;
        roofLayerShown = layer;
        roofCollider.layer = layer;
    }

    // ---- counselors: put the tent away (round 13 #36) ----------------------------------------------------------
    // Called on one counselor's client (CampCounselor board, every TentManager): takes the tent and its parts, clears
    // every synced step (rolled up, poles out and folded, stakes out, door shut) and lays each
    // synced part back where it started; the tent state goes out with one serialization, the parts by their ObjectSync.
    public void _CounselorReset()
    {
        if (!ready) Init();
        if (pool != null)
        {
            // a shack colour: the bag goes back into its pool and the whole kit packs away
            bool wasOut = bag.gameObject.activeSelf;
            if (wasOut)
            {
                if (bag.Mine()) bag.pickup.Drop();
                VRCPlayerApi me = Networking.LocalPlayer;
                if (!Networking.IsOwner(pool.gameObject)) Networking.SetOwner(me, pool.gameObject);
                bag.Take();
                pool.Return(bag.gameObject);
            }
            if (wasOut || kitOut) { enabled = true; quietT = 0f; Pack(); }   // runs on until packed and quiet, then sleeps
            Debug.Log("[Tent] counselor reset: " + gameObject.name + (wasOut || kitOut ? " packed back into the shack" : " was in the shack already"));
            return;
        }
        ResetState();
        if (homeParts != null)
            for (int i = 0; i < homeParts.Length; i++)
            {
                TentPart t = homeParts[i];
                if (t == null || homePos == null || i >= homePos.Length) continue;
                if (t.Mine()) t.pickup.Drop();
                t.Hide(false);
                t.Take();
                Quaternion r = homeRot != null && i < homeRot.Length ? homeRot[i] : t.transform.rotation;
                t.Place(homePos[i], r);
                t.Kinematic(homeKinematic != null && i < homeKinematic.Length && homeKinematic[i]);
            }
        Debug.Log("[Tent] counselor reset: packed up, " + (homeParts != null ? homeParts.Length : 0) + " parts back where they started");
        Send();
    }

    // every synced step back to the start (rolled up, poles out and folded, stakes out, door shut);
    // resetN tells everyone else to let go of the tent's parts (audit r25: the placer never did, nor remote holders)
    void ResetState()
    {
        Own();
        rollingOut = false; rollingBack = false; dragging = false; demoBend = false;
        placed = false; unroll = 0f; raised = false; door = 0f; shownParts = 0;
        for (int p = 0; p < 2; p++) { poleCorner[p] = -1; poleEndsIn[p] = PLoose; poleStraight[p] = false; poleHolder[p] = -1; poleShift[p] = false; }
        for (int s = 0; s < 4; s++) { stakeCorner[s] = -1; stakeDepth[s] = 0f; }
        resetN++; heardReset = resetN;
        DropLocalGrabs(!kitOut || pool == null);
    }

    // the tent's grab points and synced parts let go if this client holds one, so a reset is not undone by a hand
    // (the bag too unless it just came out of the shack: whoever took it may already have it in hand)
    void DropLocalGrabs(bool bagToo)
    {
        if (roll != null && roll.Mine()) roll.pickup.Drop();
        if (corner != null && corner.Mine()) corner.pickup.Drop();
        if (zip != null && zip.Mine()) zip.pickup.Drop();
        if (homeParts != null)
            for (int i = 0; i < homeParts.Length; i++)
            {
                TentPart t = homeParts[i];
                if (t == null || (t == bag && !bagToo) || !t.gameObject.activeInHierarchy) continue;   // the bag sits in the pool inactive
                if (t.Mine()) t.pickup.Drop();
            }
    }

    public override void OnDeserialization()
    {
        if (!ready) Init();
        heardN++;
        ShowColour();
        ShowPhantom();
        if (resetN != heardReset)
        {   // packed, unpacked or reset elsewhere
            heardReset = resetN;
            rollingOut = false; rollingBack = false; dragging = false;
            DropLocalGrabs(!kitOut || pool == null);
        }
    }

    // ---- the supply shack: out and packed ---------------------------------------------------------------------
    // Every client shows the kit by its bag: spawned (active) the parts show, in the pool they hide. The bag's owner
    // (who pressed the row, or who put it back) lays the parts out or packs them half a second later, once the
    // bag's ownership has settled; the master does it after 3 s if nobody did (the owner left).
    bool KitCheck()
    {
        if (pool == null || bag == null) return true;
        bool on = bag.gameObject.activeInHierarchy;
        int s = on ? 1 : 0;
        if (s != outShown) { outShown = s; outT = 0f; ShowOut(on); }
        else outT += Time.deltaTime;
        if (on != kitOut && outT >= 0.5f)
        {
            if (bag.Owns() || (Networking.IsMaster && outT >= 3f))
            {
                if (on) Unpack(); else Pack();
            }
        }
        // in the pool and packed (here, or the packer's kitOut = false has arrived): dormant once that has been so for
        // sleepAfter s (time for the packer's serialization to go out first), or after sleepCap s whatever arrived
        if (on || kitOut) quietT = 0f; else quietT += Time.deltaTime;
        if (!on && ((quietT >= sleepAfter && !dirty) || outT >= sleepCap)) Sleep();
        return on;
    }

    // ---- dormant while packed (r30) -------------------------------------------------------------------------------
    // the bag came out of the pool (its TentPart's OnEnable / Start, on every client; SetColour on the presser's): the
    // parts come back on and the behaviour runs again; KitCheck then shows them and the bag's owner unpacks as before
    public void _BagOn()
    {
        if (!ready) Init();
        if (pool == null) return;
        Wake();
        if (!wakeCheckPending)
        {
            wakeCheckPending = true; wakeHeard = heardN;
            SendCustomEventDelayedSeconds(nameof(_WakeCheck), 2.5f);
        }
    }

    // the bag went back into the pool: run on (it is running already unless asleep) until the kit has packed, then sleep
    public void _BagOff()
    {
        if (!ready) Init();
        if (pool == null || asleep) return;
        quietT = 0f;
        enabled = true;
    }

    void Wake()
    {
        if (asleep)
        {
            asleep = false;
            SetParts(true);
            outShown = -1; outT = 0f;   // KitCheck shows the parts on its next frame (ShowOut resets the drawing caches)
            Debug.Log("[Tent] " + gameObject.name + ": awake (bag out of the pool)");
        }
        quietT = 0f;
        ShowColour();
        enabled = true;
    }

    void Sleep()
    {
        bool was = asleep;
        asleep = true;
        rollingOut = false; rollingBack = false; dragging = false;
        SetParts(false);
        if (!was) Debug.Log("[Tent] " + gameObject.name + ": dormant (packed in the shack: parts off, no Update)");
        enabled = false;
    }

    // every part but the bag, the grab tabs and the drawn pieces on or off (local; the bag is the pool's)
    void SetParts(bool on)
    {
        if (homeParts != null)
            for (int i = 0; i < homeParts.Length; i++)
            {
                TentPart t = homeParts[i];
                if (t != null && t != bag && t.gameObject.activeSelf != on) t.gameObject.SetActive(on);
            }
        if (poles != null) for (int i = 0; i < poles.Length; i++) if (poles[i] != null && poles[i].gameObject.activeSelf != on) poles[i].gameObject.SetActive(on);
        if (stakes != null) for (int i = 0; i < stakes.Length; i++) if (stakes[i] != null && stakes[i].gameObject.activeSelf != on) stakes[i].gameObject.SetActive(on);
        if (roll != null && roll.gameObject.activeSelf != on) roll.gameObject.SetActive(on);
        if (corner != null && corner.gameObject.activeSelf != on) corner.gameObject.SetActive(on);
        if (zip != null && zip.gameObject.activeSelf != on) zip.gameObject.SetActive(on);
        if (lifts != null) for (int i = 0; i < lifts.Length; i++) if (lifts[i] != null && lifts[i].gameObject.activeSelf != on) lifts[i].gameObject.SetActive(on);
        if (on) return;
        // drawn pieces: Draw / DrawSolid / StakeGhosts / DrawPoles switch them back on as needed once awake
        if (vis != null) vis.gameObject.SetActive(false);
        if (solid != null) solid.gameObject.SetActive(false);
        if (stakeGhosts != null) for (int i = 0; i < stakeGhosts.Length; i++) if (stakeGhosts[i] != null) stakeGhosts[i].SetActive(false);
        if (poleBend != null) for (int p = 0; p < poleBend.Length; p++) if (poleBend[p] != null) poleBend[p].gameObject.SetActive(false);
        if (bendShown != null) for (int p = 0; p < bendShown.Length; p++) { bendShown[p] = false; bendLift[p] = 0f; }
        solidKey = -1; ghostKey = -1;
    }

    // 2.5 s after a wake: no tent state heard since (a late joiner whose copy came while this was disabled, or never
    // came) and someone else owns it: ask the owner to send it again
    public void _WakeCheck()
    {
        wakeCheckPending = false;
        if (asleep || pool == null || bag == null || !bag.gameObject.activeInHierarchy) return;
        if (Networking.IsOwner(gameObject) || heardN != wakeHeard) return;
        Debug.Log("[Tent] " + gameObject.name + ": no tent state since waking, asking the owner to send it");
        SendCustomNetworkEvent(VRC.Udon.Common.Interfaces.NetworkEventTarget.Owner, nameof(Resend));
    }

    // network event (no leading underscore: those cannot be sent over the network)
    public void Resend()
    {
        if (Networking.IsOwner(gameObject)) RequestSerialization();
    }

    // ---- colour (r30) ----------------------------------------------------------------------------------------------
    // The board's Take: called by the presser right after the shack spawned this kit's bag (they own the bag)
    public void SetColour(int c)
    {
        if (!ready) Init();
        int n = bodyMats != null ? bodyMats.Length : 0;
        if (n > 0) c = Mathf.Clamp(c, 0, n - 1); else c = 0;
        if (pool != null && bag != null && bag.gameObject.activeInHierarchy) Wake();   // not relying on the bag's OnEnable here
        colour = c;
        ShowColour();
        Debug.Log("[Tent] " + gameObject.name + ": colour " + c);
        Send();
    }

    // the coloured renderer slots to `colour`'s materials (local; only when it changed)
    void ShowColour()
    {
        if (colourRenderers == null || colourSlots == null || colourFamily == null || bodyMats == null || rollMats == null || sackMats == null) return;
        int c = colour;
        if (c < 0 || c >= bodyMats.Length || c >= rollMats.Length || c >= sackMats.Length) c = 0;
        if (c == colourShown) return;
        colourShown = c;
        for (int i = 0; i < colourRenderers.Length && i < colourSlots.Length && i < colourFamily.Length; i++)
        {
            Renderer r = colourRenderers[i];
            if (r == null) continue;
            int f = colourFamily[i];
            Material m = f == 0 ? bodyMats[c] : (f == 1 ? rollMats[c] : sackMats[c]);
            if (m == null) continue;
            Material[] ms = r.sharedMaterials;
            int s = colourSlots[i];
            if (s < 0 || s >= ms.Length || ms[s] == m) continue;
            ms[s] = m;
            r.sharedMaterials = ms;
        }
    }

    // local looks only: the parts hide (and drop from a hand) while the kit is in the shack; the drawing caches
    // start over when it comes out
    void ShowOut(bool on)
    {
        // (parts still inactive from the scene are skipped: they have never run and need no hiding)
        if (homeParts != null)
            for (int i = 0; i < homeParts.Length; i++)
                if (homeParts[i] != null && homeParts[i] != bag && homeParts[i].gameObject.activeSelf) homeParts[i].Hide(!on || !Shown(i));
        if (roll != null && roll.gameObject.activeSelf) roll.Hide(!on);
        if (corner != null && corner.gameObject.activeSelf) corner.Hide(!on);
        if (zip != null && zip.gameObject.activeSelf) zip.Hide(!on);
        for (int i = 0; i < lifts.Length; i++) if (lifts[i] != null && lifts[i].gameObject.activeSelf) lifts[i].Hide(true);
        solidKey = -1; ghostKey = -1; shapedAt = -1f; sheetAt = -1f;
        for (int p = 0; p < 2; p++) { poleKey[p] = -1; gripKey[p] = -1; }
        if (!on)
        {
            vis.gameObject.SetActive(false);
            if (solid != null) solid.gameObject.SetActive(false);
            if (stakeGhosts != null) for (int i = 0; i < stakeGhosts.Length; i++) if (stakeGhosts[i] != null) stakeGhosts[i].SetActive(false);
            for (int p = 0; p < 2; p++)
            {
                if (bendSegs != null) poleBend[p].gameObject.SetActive(false);
                bendShown[p] = false; bendLift[p] = 0f;
            }
            rollingOut = false; rollingBack = false; dragging = false;
        }
        Debug.Log("[Tent] " + gameObject.name + (on ? ": out of the shack" : ": in the shack"));
    }

    Vector3 ParkAt() { return kitSpot != null ? kitSpot.position + Vector3.down * parkDepth : transform.position + Vector3.down * parkDepth; }

    // the bag came out: a fresh tent. Its other parts stay packed (parked under the spot, hidden) until the tent is
    // unrolled: they come out of it one by one as it unrolls (Reveal, Cor 12-12)
    void Unpack()
    {
        kitOut = true;   // first: ResetState keeps the bag in the hand of whoever took it
        ResetState();
        Park();
        ShowColour();
        Debug.Log("[Tent] " + gameObject.name + ": unpacked, colour " + colour);
        Send();
    }

    // the parts other than the bag hidden and parked under the spot
    void Park()
    {
        Vector3 at = ParkAt();
        Quaternion q = kitSpot != null ? kitSpot.rotation : Quaternion.identity;
        if (homeParts == null) return;
        for (int i = 0; i < homeParts.Length; i++)
        {
            TentPart t = homeParts[i];
            if (t == null || t == bag) continue;
            if (t.Mine()) t.pickup.Drop();
            t.Hide(true);
            t.Kinematic(true);
            t.Place(at + Vector3.right * (0.2f * i), q);
        }
    }

    bool PartShown(TentPart t) { if (homeParts != null) for (int i = 0; i < homeParts.Length; i++) if (homeParts[i] == t) return Shown(i); return true; }
    bool Shown(int i) { return pool == null || (shownParts & (1 << i)) != 0; }

    // as the tent unrolls, part k of n comes out at k / (n + 1) of the way, lying on the ground just beside the unrolled
    // fabric where the roll has got to, on alternate sides (the owner, who drives `unroll`)
    void Reveal()
    {
        if (homeParts == null || !placed || pool == null) return;
        int n = 0;
        for (int i = 0; i < homeParts.Length; i++) if (homeParts[i] != null && homeParts[i] != bag) n++;
        int k = 0;
        for (int i = 0; i < homeParts.Length; i++)
        {
            TentPart t = homeParts[i];
            if (t == null || t == bag) continue;
            k++;
            if (Shown(i)) continue;
            float at = (float)k / (n + 1);
            if (unroll < at) return;
            Vector3 p = W(new Vector3((k % 2 == 0 ? 1f : -1f) * (half + 0.35f), 0f, -half + 2f * half * at));
            Vector3 off = kitPos != null && i < kitPos.Length ? kitPos[i] : new Vector3(0f, 0.1f, 0f);
            p.y = GroundAt(p) + off.y;
            Quaternion r = Rot() * (kitRot != null && i < kitRot.Length ? kitRot[i] : Quaternion.identity);
            t.Hide(false);
            t.Kinematic(homeKinematic != null && i < homeKinematic.Length && homeKinematic[i]);
            t.Place(p, r);
            shownParts |= 1 << i;
            dirty = true;
        }
    }

    // the bag went back into the shack: the tent packs, its parts hidden and parked under the spot
    void Pack()
    {
        kitOut = false;
        ResetState();
        Park();
        Debug.Log("[Tent] " + gameObject.name + ": packed back into the shack");
        Send();
    }

    // ---- scripted test (-tentDemo, master only): pitches the tent with no hands ---------------------
    float demoT, demoNext, logT, ftSum, eyeWas; int demoStep, ftN, camStep, hitS, hitN; bool bedLogged, demoBend;
    Vector3 camPos; Quaternion camRot; float camUntil;

    void DemoCam(string name, Vector3 look, Vector3 from)
    {
        VRCPlayerApi me = Networking.LocalPlayer;
        Vector3 p = look + from;
        RaycastHit h;
        p.y = Physics.Raycast(p + Vector3.up * 6f, Vector3.down, out h, 12f, groundMask, QueryTriggerInteraction.Ignore) ? h.point.y : look.y;
        camPos = p; camRot = Quaternion.LookRotation(new Vector3(-from.x, 0f, -from.z));
        camUntil = demoT + 4f;
        me.TeleportTo(camPos, camRot);
        Debug.Log("[Tent] demo cam " + camStep + " " + name);
        camStep++;
    }

    void Put(TentPart t, Vector3 p)
    {
        t.Kinematic(false);
        t.Place(p, Quaternion.identity);
    }

    void RunDemo(float dt)
    {
        demoT += dt; logT += dt;
        ftSum += Time.unscaledDeltaTime; ftN++;
        if (logT >= 5f) { logT = 0f; Debug.Log("[Tent] demo t=" + demoT.ToString("F0") + " frame " + (ftSum / Mathf.Max(1, ftN) * 1000f).ToString("F1") + " ms, unroll " + unroll.ToString("F2") + " rise " + rise.ToString("F2") + " raised " + raised + " stakes in " + StakesIn() + " solid " + solidKey); ftSum = 0f; ftN = 0; }
        VRCPlayerApi me = Networking.LocalPlayer;
        if (demoT < camUntil && me != null && Vector3.Distance(me.GetPosition(), camPos) > 0.5f && demoStep != 18) me.TeleportTo(camPos, camRot);
        if (demoT < demoNext) return;
        Vector3 fwd = Quaternion.Euler(0f, demoFlatYaw, 0f) * Vector3.forward;
        Vector3 side = Quaternion.Euler(0f, demoFlatYaw, 0f) * Vector3.right;
        switch (demoStep)
        {
            case 0: demoNext = 4f; break;
            case 1: DemoCam("parts", partsSpot.position, new Vector3(-1.6f, 0f, 2.2f)); demoNext = demoT + 5f; break;
            case 2:   // a steep spot first: it must roll back
                Debug.Log("[Tent] demo: unrolling on a steep spot at " + demoSteep.ToString("F1") + " (expect it to roll back)");
                bag.Place(demoSteep + Vector3.up * 0.2f, Quaternion.identity); bag.Kinematic(false);
                demoNext = demoT + 1.5f; break;
            case 3: PlaceFromBag(); rollingOut = true; demoNext = demoT + 6f; break;
            case 4:
                Debug.Log("[Tent] demo: steep result placed=" + placed + " (expect False)");
                Debug.Log("[Tent] demo: unrolling on the flat spot at " + demoFlat.ToString("F1"));
                bag.Place(demoFlat - fwd * half + Vector3.up * 0.2f, Quaternion.Euler(0f, demoFlatYaw, 0f)); bag.Kinematic(false);
                demoNext = demoT + 1.5f; break;
            case 5: PlaceFromBag(); rollingOut = true; demoNext = demoT + 3f; break;
            case 6: Debug.Log("[Tent] demo: flat result placed=" + placed + " unroll=" + unroll.ToString("F2") + " (expect True 1.00)"); DemoCam("unrolled", pos, -fwd * 1.2f + side * 3.6f + fwd * -2f); demoNext = demoT + 4.5f; break;
            case 7:   // pole 1 latched and let go (lies across); pole 0 shown bending, its base held 1 m up over the middle
                Straighten(1, true); poleCorner[1] = 1; RestPole(1);
                Straighten(0, true); poleCorner[0] = 0; poleEndsIn[0] = PBend; poleHolder[0] = -1; demoBend = true;
                Vector3 hb = W(new Vector3(0.35f, 1.0f, -0.35f)), dn = (SleeveAt(0) - hb).normalized;
                poles[0].Kinematic(true); poles[0].Place(hb + dn * (poleLength * 0.5f), Quaternion.FromToRotation(Vector3.up, dn));
                Send();
                DemoCam("pole_bend", pos, -fwd * 1.5f + side * 3.8f); demoNext = demoT + 4.5f; break;
            case 8: demoBend = false; Debug.Log("[Tent] demo: pole 0 bent, body rise " + rise.ToString("F2") + " (expect 0.05-0.25)"); SeatSecond(0); SeatSecond(1); Debug.Log("[Tent] demo: both attached " + BothAttached() + " (expect True), raised " + raised + " (expect False)"); DemoCam("poles_in", pos, fwd * 4f + side * 2f); demoNext = demoT + 4.5f; break;
            case 9: LockUp(); demoNext = demoT + 3f; hitS = 0; hitN = 0; break;
            case 10:   // stakes: set each at its corner and drive it with the mallet
                if (hitN == 0) { SetStake(hitS, hitS); mallet.Kinematic(true); }
                mallet.Place(stakes[hitS].transform.position + Vector3.up * 0.2f, Rot());
                HitStake(hitS, 3.5f, 0); hitN++;
                if (stakeDepth[hitS] >= stakeFull) { hitS++; hitN = 0; }
                if (hitS >= 4) { mallet.Place(partsSpot.position + Vector3.up * 0.1f, Quaternion.identity); mallet.Kinematic(false); demoStep++; }
                demoNext = demoT + 0.4f; return;
            case 11: Debug.Log("[Tent] demo: movable now " + Movable() + " (expect False), up " + Up() + " (expect True)"); DemoCam("staked", pos, fwd * 4f - side * 2.5f); demoNext = demoT + 4.5f; break;
            case 12: demoNext = demoT + 0.6f; break;
            case 13: Debug.Log("[Tent] demo: colliders " + solidKey + " (expect 1: walls, roof, shut door)"); demoNext = demoT + 0.5f; break;
            case 14: Debug.Log("[Tent] demo: covered inside = " + IsDry() + " (expect True: the roof cap)"); DemoCam("standing", pos, fwd * 4.2f + side * 2.5f); demoNext = demoT + 4.5f; break;
            case 15: SetDoor(1f); demoNext = demoT + 1.5f; break;
            case 16: DemoCam("door_open", pos, fwd * 3.6f); demoNext = demoT + 4.5f; break;
            case 17:   // the test scene's CampTour teleports the player every 9 s (from t=12), which also ends a station
                       // visit: start right after one of its hops so lying down and getting up can be measured
                float phase = (demoT - 12f) % 9f;
                if (phase < 0.5f || phase > 1.5f) return;
                if (bedStations.Length == 0) { demoNext = demoT + 0.4f; demoStep = 19; return; }
                bedLogged = false; bedStations[0].UseStation(me); demoNext = demoT + 1f; demoStep = 18; return;
            case 18:
                if (!bedLogged)
                {
                    Vector3 bp = bedStations[0].transform.position;
                    Debug.Log("[Tent] demo: 1 s in bed 0, player at " + me.GetPosition().ToString("F2") + ", bed at " + bp.ToString("F2") + ", distance " + Vector3.Distance(me.GetPosition(), bp).ToString("F2") + " m (expect under 0.5)");
                    bedLogged = true; demoNext = demoT + 1f; return;
                }
                bedStations[0].ExitStation(me); demoNext = demoT + 0.4f; break;
            case 19:   // inside view (first: where getting up left the player)
                if (bedStations.Length > 0) Debug.Log("[Tent] demo: got up at " + me.GetPosition().ToString("F2") + ", " + Vector3.Distance(me.GetPosition(), bedStations[0].transform.position).ToString("F2") + " m from the bed (expect under 1)");
                // then shrink the view to lying-down eye height and stand at the back, looking out of the open door
                eyeWas = me.GetAvatarEyeHeightAsMeters(); me.SetAvatarEyeHeightByMeters(0.7f);
                camPos = W(new Vector3(0.25f, 0f, -0.75f)); camRot = Rot(); camUntil = demoT + 5f; me.TeleportTo(camPos, camRot);
                demoNext = demoT + 1f; break;
            case 20: Debug.Log("[Tent] demo cam " + camStep + " inside"); camStep++; demoNext = demoT + 4f; break;
            case 21: me.SetAvatarEyeHeightByMeters(eyeWas); camUntil = 0f; demoNext = demoT + 1f; break;
            case 22:   // no packing up: once up it stays up (Cor 12-02 round 6 #9)
                Debug.Log("[Tent] demo done, door " + door + " colliders " + solidKey + " (expect 2: door open), up " + Up() + " (expect True)");
                demoNext = 99999f; break;
        }
        demoStep++;
    }

    bool IsDry()
    {
        return Physics.Raycast(pos + Vector3.up * 0.35f, Vector3.up, 12f, 1 | (1 << 17), QueryTriggerInteraction.Ignore);
    }
}
