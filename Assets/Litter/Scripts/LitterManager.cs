using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

// Litter: a few hundred bits of trash on the forest floor, picked up by hand and dropped into trash cans.
// Free-form and physical: nothing snaps, there is no text and no score.
// Cheap on purpose: the trash pieces carry no Udon of their own. They are plain colliders with a kinematic rigidbody
// (no physics cost while they lie still), grouped 32 to a LitterChunk that syncs their state only when one changes.
// Hands: every piece is an ordinary VRChat pickup (LitterPiece passes its pickup and drop on). Other clients see a held
// piece ride on the holder's hand bone (the chunk syncs the pose in the hand), so pieces need no object sync.
// This manager keeps the local bookkeeping: what this player holds, where held pieces ride, and the few pieces this
// client is letting fall (it reports where each one comes to rest).
// r31: trash dropped in a can stays in it, packed (LitterChunk shows it inside the can); a camp counselor empties the
// cans from the counselor board (_EmptyCans).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LitterManager : UdonSharpBehaviour
{
    public LitterChunk[] chunks;
    public LitterBag[] bags;
    public int perChunk = 32;
    public int bagCapacity = 40;
    public int litterMask = 1 << 13;
    const int HeldL = 101, HeldR = 102, HeldDesk = 103;
    const int MaxFall = 32, MaxCarry = 48;
    int[] fallId; float[] fallStart; bool[] fallReport; int fallN;
    int[] heldBy;          // per piece: 0 not held by this player, else the hand (HeldL / HeldR / HeldDesk)
    int[] bagCount;
    bool ticking;

    // pieces in someone's hand, as this client sees it
    int[] cId, cWho, cHand; Vector3[] cPos; Quaternion[] cRot; int cN;
    // this player's hands: piece held (-1 none), last anchor point and its velocity for throws
    int holdL = -1, holdR = -1, holdD = -1;
    Vector3 lastL, lastR, lastD, velL, velR, velD;
    VRCPlayerApi me; bool vr;

    void Start() { Init(); }

    // arrays made on first use too: a chunk's OnDeserialization can reach this before Start for a late joiner
    void Init()
    {
        if (heldBy != null) return;
        fallId = new int[MaxFall]; fallStart = new float[MaxFall]; fallReport = new bool[MaxFall];
        heldBy = new int[chunks.Length * perChunk];
        bagCount = new int[bags.Length];
        cId = new int[MaxCarry]; cWho = new int[MaxCarry]; cHand = new int[MaxCarry]; cPos = new Vector3[MaxCarry]; cRot = new Quaternion[MaxCarry];
        for (int b = 0; b < bags.Length; b++) bags[b].index = b;
        me = Networking.LocalPlayer;
        vr = me != null && me.IsUserInVR();
        Recount();
    }

    public LitterChunk ChunkOf(int id) { return chunks[id / perChunk]; }
    public Transform Item(int id) { return chunks[id / perChunk].items[id % perChunk]; }
    public Rigidbody Body(int id) { return chunks[id / perChunk].Body(id % perChunk); }
    public int State(int id) { return chunks[id / perChunk].st[id % perChunk]; }

    // trash pieces are named "#<id>"
    public int IdOf(Collider c)
    {
        if (c == null) return -1;
        string n = c.gameObject.name;
        if (n.Length < 2 || !n.StartsWith("#")) return -1;
        return int.Parse(n.Substring(1));
    }

    public bool IsFree(int id) { if (heldBy == null) Init(); return id >= 0 && heldBy[id] == 0 && State(id) == 0; }
    public bool IsHeld(int id) { if (heldBy == null) Init(); return heldBy[id] != 0; }   // by this player
    // by anyone: this player, or the synced hand state of a chunk (remote holders)
    public bool HeldByAnyone(int id)
    {
        if (heldBy == null) Init();
        if (id < 0 || id >= heldBy.Length) return false;
        int s = State(id);
        return heldBy[id] != 0 || (s >= HeldL && s <= HeldDesk);
    }

    // the piece went somewhere this player can't hold it (burnt up, in a can): forget the hold and let go of it,
    // without reporting a drop (that would put it back on the ground for everyone)
    public void Forget(int id)
    {
        if (heldBy == null) Init();
        if (id < 0 || id >= heldBy.Length || heldBy[id] == 0) return;
        int hand = heldBy[id];
        if (Holding(hand) == id) SetHolding(hand, -1);
        heldBy[id] = 0;
        Uncarry(id);
        var pk = (VRC.SDK3.Components.VRCPickup)Item(id).GetComponent(typeof(VRC.SDK3.Components.VRCPickup));
        if (pk != null && pk.IsHeld) pk.Drop();   // its OnDrop finds nothing held and reports nothing
    }

    // ---- hands ----------------------------------------------------------------------------------------------------
    int Holding(int hand) { return hand == HeldL ? holdL : hand == HeldR ? holdR : holdD; }
    void SetHolding(int hand, int id) { if (hand == HeldL) holdL = id; else if (hand == HeldR) holdR = id; else holdD = id; }

    // where a held piece rides for other clients: the holder's hand bone (or controller)
    bool Anchor(VRCPlayerApi p, int hand, out Vector3 pos, out Quaternion rot)
    {
        pos = Vector3.zero; rot = Quaternion.identity;
        if (p == null || !p.IsValid()) return false;
        if (hand == HeldDesk)
        {
            var h = p.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
            pos = h.position; rot = h.rotation; return true;
        }
        var bone = hand == HeldL ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
        pos = p.GetBonePosition(bone); rot = p.GetBoneRotation(bone);
        if (pos == Vector3.zero)
        {
            var t = p.GetTrackingData(hand == HeldL ? VRCPlayerApi.TrackingDataType.LeftHand : VRCPlayerApi.TrackingDataType.RightHand);
            pos = t.position; rot = t.rotation;
        }
        return true;
    }

    // this player picked a piece up (VRChat's own pickup moves it in their hand)
    public void PiecePicked(int id, bool left)
    {
        if (heldBy == null) Init();
        if (me == null || id < 0) return;
        int hand = !vr ? HeldDesk : (left ? HeldL : HeldR);   // desktop: rides in front of the head for others
        int old = Holding(hand); if (old >= 0 && old != id) PieceDropped(old);
        Vector3 ap; Quaternion ar;
        if (!Anchor(me, hand, out ap, out ar)) return;
        var item = Item(id);
        var inv = Quaternion.Inverse(ar);
        SetHolding(hand, id);
        heldBy[id] = hand;
        CancelFall(id);
        ChunkOf(id).Report(id % perChunk, hand, inv * (item.position - ap), inv * item.rotation, false, me.playerId);
        if (hand == HeldL) { lastL = item.position; velL = Vector3.zero; }
        else if (hand == HeldR) { lastR = item.position; velR = Vector3.zero; }
        else { lastD = item.position; velD = Vector3.zero; }
    }

    // this player let go: it falls from here with the hand's swing, and lands in a can if it's over one
    public void PieceDropped(int id)
    {
        if (heldBy == null) Init();
        if (id < 0 || heldBy[id] == 0) return;
        int hand = heldBy[id];
        if (Holding(hand) == id) SetHolding(hand, -1);
        heldBy[id] = 0;
        Uncarry(id);
        var t = Item(id);
        Vector3 vel = hand == HeldL ? velL : (hand == HeldR ? velR : velD);
        ChunkOf(id).Report(id % perChunk, 0, t.position, t.rotation, true, 0);
        StartFall(id, vel, true);
    }

    // a chunk shows a piece in someone's hand (this player's too)
    public void Carry(int id, int who, int hand, Vector3 off, Quaternion offR)
    {
        if (heldBy == null) Init();
        int k = CarryIndex(id);
        if (k < 0)
        {
            if (cN >= MaxCarry) return;
            k = cN; cN++; cId[k] = id;
            if (me == null || who != me.playerId)
            {   // someone else's: it bumps nothing here and can't be grabbed out of their hand
                var c = Item(id).GetComponent<Collider>(); if (c != null) c.enabled = false;
                var pk = (VRC.SDK3.Components.VRCPickup)Item(id).GetComponent(typeof(VRC.SDK3.Components.VRCPickup)); if (pk != null) pk.pickupable = false;
            }
            Body(id).isKinematic = true;
        }
        cWho[k] = who; cHand[k] = hand; cPos[k] = off; cRot[k] = offR;
    }

    public void Uncarry(int id)
    {
        int k = CarryIndex(id);
        if (k < 0) return;
        cN--; cId[k] = cId[cN]; cWho[k] = cWho[cN]; cHand[k] = cHand[cN]; cPos[k] = cPos[cN]; cRot[k] = cRot[cN];
        var c = Item(id).GetComponent<Collider>(); if (c != null) c.enabled = true;
        var pk = (VRC.SDK3.Components.VRCPickup)Item(id).GetComponent(typeof(VRC.SDK3.Components.VRCPickup)); if (pk != null) pk.pickupable = true;
    }

    int CarryIndex(int id) { for (int k = 0; k < cN; k++) if (cId[k] == id) return k; return -1; }

    public override void PostLateUpdate()
    {
        if (cN == 0) return;
        float dt = Mathf.Max(Time.deltaTime, 0.0001f);
        int myId = me != null ? me.playerId : -1;
        for (int k = 0; k < cN; k++)
        {
            if (cWho[k] == myId)
            {   // in this player's hand: VRChat moves it; keep its velocity for the throw
                var lp = Item(cId[k]).position;
                if (cHand[k] == HeldL) { velL = Vector3.Lerp(velL, (lp - lastL) / dt, 0.5f); lastL = lp; }
                else if (cHand[k] == HeldR) { velR = Vector3.Lerp(velR, (lp - lastR) / dt, 0.5f); lastR = lp; }
                else { velD = Vector3.Lerp(velD, (lp - lastD) / dt, 0.5f); lastD = lp; }
                continue;
            }
            Vector3 ap; Quaternion ar;
            if (!Anchor(VRCPlayerApi.GetPlayerById(cWho[k]), cHand[k], out ap, out ar)) continue;
            var p = ap + ar * cPos[k]; var r = ar * cRot[k];
            var t = Item(cId[k]); t.SetPositionAndRotation(p, r);
            var rb = Body(cId[k]); rb.position = p; rb.rotation = r;
        }
    }

    // ---- falling pieces ---------------------------------------------------------------------------------------
    int FallIndex(int id) { for (int k = 0; k < fallN; k++) if (fallId[k] == id) return k; return -1; }

    // this client lets the piece fall. report: this client decides where it ends up and tells everyone
    public void StartFall(int id, Vector3 vel, bool report)
    {
        if (heldBy == null) Init();
        var rb = Body(id);
        rb.isKinematic = false; rb.velocity = vel; rb.WakeUp();
        int k = FallIndex(id);
        if (k < 0)
        {
            if (fallN >= MaxFall) { Settle(0); k = FallIndex(id); }
            if (k < 0) { k = fallN; fallN++; fallId[k] = id; }
            fallReport[k] = report;
        }
        else fallReport[k] = fallReport[k] || report;
        fallStart[k] = Time.time;
        if (report) CheckBags(id);
        if (!ticking) { ticking = true; SendCustomEventDelayedSeconds(nameof(FallTick), 0.25f); }
    }

    public bool FallingReported(int id) { int k = FallIndex(id); return k >= 0 && fallReport[k]; }

    public void CancelFall(int id)
    {
        int k = FallIndex(id);
        if (k >= 0) Remove(k);
        var rb = Body(id); rb.isKinematic = true;
    }

    void Remove(int k) { fallN--; fallId[k] = fallId[fallN]; fallStart[k] = fallStart[fallN]; fallReport[k] = fallReport[fallN]; }

    void Settle(int k)
    {
        int id = fallId[k]; bool report = fallReport[k];
        Remove(k);
        var rb = Body(id); var t = Item(id);
        rb.isKinematic = true;
        if (report) ChunkOf(id).Report(id % perChunk, 0, t.position, t.rotation, false, 0);
        else ChunkOf(id).Reapply(id % perChunk);
    }

    public void FallTick()
    {
        ticking = false;
        float now = Time.time;
        for (int k = fallN - 1; k >= 0; k--)
        {
            var rb = Body(fallId[k]);
            float age = now - fallStart[k];
            bool still = age > 0.6f && rb.velocity.sqrMagnitude < 0.0025f && rb.angularVelocity.sqrMagnitude < 0.05f;
            if (still || rb.IsSleeping() || age > 7f || rb.position.y < -100f) Settle(k);
        }
        if (fallN > 0) { ticking = true; SendCustomEventDelayedSeconds(nameof(FallTick), 0.25f); }
    }

    // ---- trash cans ----------------------------------------------------------------------------------------------
    // a piece this client let fall touched a can's mouth
    public void MouthTouched(LitterBag bag, Collider c)
    {
        int id = IdOf(c);
        if (id < 0 || !FallingReported(id) || !bag.Accepts()) return;
        Bag(id, bag);
    }

    // released inside a mouth already
    void CheckBags(int id)
    {
        var p = Item(id).position;
        for (int b = 0; b < bags.Length; b++)
            if (bags[b].Inside(p) && bags[b].Accepts()) { Bag(id, bags[b]); return; }
    }

    // in it goes: the next free spot of the can's packing, turned any which way, its pose stored in the can's space
    // (the chunk shows it there on every client, riding with the can)
    void Bag(int id, LitterBag bag)
    {
        int k = FallIndex(id); if (k >= 0) Remove(k);
        Body(id).isKinematic = true;
        var ch = ChunkOf(id); int i = id % perChunk;
        float f = ch.PackFactor(i, bag.fit);
        Quaternion r = Quaternion.Euler(Random.Range(-35f, 35f), Random.Range(0f, 360f), Random.Range(-35f, 35f));
        Vector3 p = bag.Slot(bag.count) - r * (ch.PackCenter(i) * f);
        ch.Report(i, bag.index + 1, p, r, false, 0);
    }

    // pieces in cans now, as this client sees it
    public int InCans()
    {
        if (heldBy == null) Init();
        int n = 0;
        for (int b = 0; b < bagCount.Length; b++) n += bagCount[b];
        return n;
    }

    // a camp counselor emptied the cans (CampCounselor checks who may): every chunk with canned trash is asked to put it
    // back where it lay at the start. One event per such chunk, to its owner, who syncs the whole chunk once.
    public void _EmptyCans()
    {
        if (heldBy == null) Init();
        int sent = 0;
        for (int c = 0; c < chunks.Length; c++)
        {
            if (chunks[c] == null || !chunks[c].HasPacked()) continue;
            chunks[c].SendCustomNetworkEvent(NetworkEventTarget.Owner, "NetEmpty");
            sent++;
        }
        Debug.Log("[Litter] emptying the trash cans: " + InCans() + " piece(s) in " + sent + " chunk(s)");
    }

    // r33 #7: one can's trash is taken away for good (CampCounselor checks who may). Each chunk holding some of it is
    // asked (its owner) to remove those pieces; the count shows how many there were as this client sees it.
    public int _EmptyCan(int b)
    {
        if (heldBy == null) Init();
        if (b < 0 || b >= bags.Length) return 0;
        int n = bagCount[b], sent = 0;
        for (int c = 0; c < chunks.Length; c++)
        {
            if (chunks[c] == null || !chunks[c].HasIn(b)) continue;
            chunks[c].SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(LitterChunk.NetEmptyCan), b);
            sent++;
        }
        Debug.Log("[Litter] emptying trash can " + b + ": " + n + " piece(s) in " + sent + " chunk(s)");
        return n;
    }

    // r33: what this client counts in can b
    public int CountIn(int b)
    {
        if (heldBy == null) Init();
        return b >= 0 && b < bagCount.Length ? bagCount[b] : 0;
    }

    public int FindInBag(int b)
    {
        for (int c = 0; c < chunks.Length; c++)
        {
            var st = chunks[c].st;
            for (int i = 0; i < st.Length; i++) if (st[i] == b + 1) return c * perChunk + i;
        }
        return -1;
    }

    // the holder of an upturned can shakes a piece out
    public void Spill(int id, Vector3 at, Vector3 vel)
    {
        var rot = Quaternion.Euler(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f)) * Item(id).rotation;
        ChunkOf(id).Report(id % perChunk, 0, at, rot, true, 0);
        StartFall(id, vel, true);
    }

    public void Recount()
    {
        if (heldBy == null) Init();
        if (bagCount == null) return;
        for (int b = 0; b < bagCount.Length; b++) bagCount[b] = 0;
        for (int c = 0; c < chunks.Length; c++)
        {
            var st = chunks[c].st;
            for (int i = 0; i < st.Length; i++) { int s = st[i]; if (s > 0 && s <= bagCount.Length) bagCount[s - 1]++; }
        }
        for (int b = 0; b < bags.Length; b++) bags[b].SetFill(bagCount[b]);
    }
}
