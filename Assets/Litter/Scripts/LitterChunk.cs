using UdonSharp;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

// 32 trash pieces and their synced state: where each lies, which trash can it is in, or whose hand holds it. Only the
// owner writes; anyone who moves a piece applies it at once on their side and sends the change to the owner, who syncs
// the chunk. Nothing is sent while trash lies still, and a chunk sends about 1 KB when one of its pieces changes. Late
// joiners get it all, including pieces in someone's hand.
// r31: a piece in a trash can is shown packed inside it (parented to the can, collider and pickup off, so it rides with
// the can and can't be taken out). While it is in a can its synced pose is in the can's own space. A camp counselor's
// "Empty the trash cans" asks each chunk's owner (NetEmpty) to put its canned pieces back where they lay at the start.
// r33 #7 (Cor 12-04, 4:17: "empty the trash can while deleting the trash ... a specific trash can, not just any"):
// NetEmptyCan(can) takes one can's pieces out of the world for good (state 200, as burnt-up cardboard: hidden, for
// everyone, late joiners too). NetEmpty stays for old wiring but nothing calls it now.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class LitterChunk : UdonSharpBehaviour
{
    public const int HeldL = 101, HeldR = 102, HeldDesk = 103;   // st values for a piece in a hand (desktop: in front of the head)

    public LitterManager manager;
    public int baseId;
    public Transform[] items;
    [UdonSynced] public byte[] st;           // 0 on the ground, b + 1 inside can b, HeldL/HeldR/HeldDesk in a hand
    [UdonSynced] public Vector3[] pos;       // world pose, or the pose in the holder's hand while held
    [UdonSynced] public Quaternion[] rot;
    [UdonSynced] public byte[] fall;         // 1: just let go / shaken out at pos, let it fall (the final pose follows)
    [UdonSynced] public int[] who;           // player id of the holder while held
    public Vector3[] homePos;                // where each piece lay in the scene (set by R9TrashCans): emptied cans send it back there
    public Quaternion[] homeRot;

    Rigidbody[] rbs;
    byte[] aSt; Vector3[] aPos; Quaternion[] aRot;   // what this client shows
    Transform[] homeParent; Vector3[] homeScale; BoxCollider[] boxes; Collider[] cols; VRCPickup[] pickups; bool[] packed;

    void Start() { if (rbs == null) Init(); }

    void Init()
    {
        int n = items.Length;
        rbs = new Rigidbody[n]; aSt = new byte[n]; aPos = new Vector3[n]; aRot = new Quaternion[n];
        if (who == null || who.Length != n) who = new int[n];
        homeParent = new Transform[n]; homeScale = new Vector3[n]; boxes = new BoxCollider[n]; cols = new Collider[n];
        pickups = new VRCPickup[n]; packed = new bool[n];
        // the scene pose is the home pose when the patch did not set one (Init runs before any piece is moved)
        bool bakedHome = homePos != null && homePos.Length == n && homeRot != null && homeRot.Length == n;
        if (!bakedHome) { homePos = new Vector3[n]; homeRot = new Quaternion[n]; }
        for (int i = 0; i < n; i++)
        {
            rbs[i] = items[i].GetComponent<Rigidbody>();
            aPos[i] = items[i].position; aRot[i] = items[i].rotation;
            homeParent[i] = items[i].parent; homeScale[i] = items[i].localScale;
            boxes[i] = items[i].GetComponent<BoxCollider>(); cols[i] = items[i].GetComponent<Collider>();
            pickups[i] = (VRCPickup)items[i].GetComponent(typeof(VRCPickup));
            if (!bakedHome) { homePos[i] = items[i].position; homeRot[i] = items[i].rotation; }
        }
    }

    public Rigidbody Body(int i) { if (rbs == null) Init(); return rbs[i]; }

    bool IsHand(int s) { return s >= HeldL && s <= HeldDesk; }

    // the can a state means (st = can + 1), or -1
    int CanOf(int s) { return s >= 1 && manager.bags != null && s <= manager.bags.Length ? s - 1 : -1; }

    // ---- packed in a can ------------------------------------------------------------------------------------------
    // how much a piece shrinks to fit the can (its longest side at most `fit`; never grows)
    public float PackFactor(int i, float fit)
    {
        if (rbs == null) Init();
        if (boxes[i] == null) return 1f;
        Vector3 sz = Vector3.Scale(boxes[i].size, homeScale[i]);
        float m = Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z));
        return m > fit ? fit / m : 1f;
    }

    // the piece's middle (its box's centre) from its origin, at its normal scale, in its own space
    public Vector3 PackCenter(int i)
    {
        if (rbs == null) Init();
        return boxes[i] != null ? Vector3.Scale(boxes[i].center, homeScale[i]) : Vector3.zero;
    }

    void Pack(int i, int can)
    {
        var bag = manager.bags[can];
        if (bag == null) return;
        var t = items[i];
        var root = bag.PackRoot();
        if (t.parent != root) t.SetParent(root, false);
        t.localPosition = pos[i]; t.localRotation = rot[i];
        t.localScale = homeScale[i] * PackFactor(i, bag.fit);
        if (!packed[i])
        {
            packed[i] = true;
            if (cols[i] != null) cols[i].enabled = false;
            if (pickups[i] != null) pickups[i].pickupable = false;
        }
    }

    void Unpack(int i)
    {
        if (!packed[i]) return;
        packed[i] = false;
        var t = items[i];
        t.SetParent(homeParent[i], true);
        t.localScale = homeScale[i];
        if (cols[i] != null) cols[i].enabled = true;
        if (pickups[i] != null) pickups[i].pickupable = true;
    }

    public bool HasPacked()
    {
        if (st == null) return false;
        for (int i = 0; i < st.Length; i++) if (CanOf(st[i]) >= 0) return true;
        return false;
    }

    // the owner empties every can's pieces in this chunk: each goes back to where it lay at the start, for everyone
    public void NetEmpty()
    {
        if (!Networking.IsOwner(gameObject)) return;
        if (rbs == null) Init();
        int n = 0;
        for (int i = 0; i < items.Length; i++)
        {
            if (CanOf(st[i]) < 0) continue;
            Store(i, 0, homePos[i], homeRot[i], false, 0);
            Show(i, false);
            n++;
        }
        if (n == 0) return;
        RequestSerialization();
        manager.Recount();
        Debug.Log("[Litter] chunk " + baseId / Mathf.Max(items.Length, 1) + ": " + n + " piece(s) out of the cans, back where they lay");
    }

    // r33: does this chunk hold pieces in can `can`?
    public bool HasIn(int can)
    {
        if (st == null) return false;
        for (int i = 0; i < st.Length; i++) if (st[i] == can + 1) return true;
        return false;
    }

    // r33: the owner takes one can's pieces away: gone for good (state 200, hidden), for everyone
    [NetworkCallable]
    public void NetEmptyCan(int can)
    {
        if (!Networking.IsOwner(gameObject)) return;
        if (rbs == null) Init();
        int n = 0;
        for (int i = 0; i < items.Length; i++)
        {
            if (st[i] != can + 1) continue;
            Store(i, Gone, homePos[i], homeRot[i], false, 0);
            Show(i, false);
            n++;
        }
        if (n == 0) return;
        RequestSerialization();
        manager.Recount();
        Debug.Log("[Litter] chunk " + baseId / Mathf.Max(items.Length, 1) + ": " + n + " piece(s) emptied out of can " + can + " (gone)");
    }

    public const int Gone = 200;   // out of the world: burnt up (FireManager) or emptied out of a can (r33)

    // a local change: show it now, and have the owner sync it
    public void Report(int i, int s, Vector3 p, Quaternion r, bool f, int holder)
    {
        if (rbs == null) Init();
        Store(i, s, p, r, f, holder);
        Show(i, false);
        manager.Recount();
        if (Networking.IsOwner(gameObject)) RequestSerialization();
        else SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(NetSet), i, s, p, r, f, holder);
    }

    [NetworkCallable(40)]
    public void NetSet(int i, int s, Vector3 p, Quaternion r, bool f, int holder)
    {
        if (rbs == null) Init();
        if (i < 0 || i >= items.Length) return;
        Store(i, s, p, r, f, holder);
        if (Networking.IsOwner(gameObject)) RequestSerialization();
        Apply(i);
        manager.Recount();
    }

    void Store(int i, int s, Vector3 p, Quaternion r, bool f, int holder) { st[i] = (byte)s; pos[i] = p; rot[i] = r; fall[i] = (byte)(f ? 1 : 0); who[i] = holder; }

    public override void OnDeserialization()
    {
        if (rbs == null) Init();
        bool changed = false;
        for (int i = 0; i < items.Length; i++)
            if (st[i] != aSt[i] || pos[i] != aPos[i] || rot[i] != aRot[i]) { Apply(i); changed = true; }
        if (changed) manager.Recount();
    }

    // a holder who leaves drops what they held, where it was (the owner decides, then it falls for everyone).
    // The leaving player still reads as valid during OnPlayerLeft, so their id is passed in, and the check runs once more
    // a moment later (also covers this client becoming owner because the old owner left).
    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        DropOrphans(player != null ? player.playerId : -1);
        SendCustomEventDelayedSeconds(nameof(_DropLater), 1f);
    }
    public override void OnOwnershipTransferred(VRCPlayerApi player) { DropOrphans(-1); SendCustomEventDelayedSeconds(nameof(_DropLater), 1f); }
    public void _DropLater() { DropOrphans(-1); }

    void DropOrphans(int leftId)
    {
        if (!Networking.IsOwner(gameObject)) return;
        if (rbs == null) Init();
        bool any = false;
        for (int i = 0; i < items.Length; i++)
        {
            if (!IsHand(st[i])) continue;
            if (who[i] != leftId)
            {
                VRCPlayerApi p = VRCPlayerApi.GetPlayerById(who[i]);
                if (p != null && p.IsValid()) continue;
            }
            Store(i, 0, items[i].position, items[i].rotation, true, 0);
            Show(i, true);
            // this client lets it fall and reports where it lands (a watched fall would snap back to the mid-air pose)
            manager.StartFall(baseId + i, Vector3.zero, true);
            any = true;
        }
        if (any) { RequestSerialization(); manager.Recount(); }
    }

    // show the synced state, unless this client is busy with the piece (holding it, or letting it fall)
    void Apply(int i)
    {
        int id = baseId + i;
        // burnt up or put in a can while this player still holds it (a race): let go of it here, then show it
        if (st[i] != 0 && !IsHand(st[i]) && manager.IsHeld(id)) manager.Forget(id);
        if (manager.IsHeld(id) || manager.FallingReported(id)) return;
        Show(i, fall[i] == 1);
    }

    // a fall this client was only watching has ended: settle on the synced pose
    public void Reapply(int i) { if (rbs == null) Init(); Show(i, false); }

    void Show(int i, bool letFall)
    {
        aSt[i] = st[i]; aPos[i] = pos[i]; aRot[i] = rot[i];
        int id = baseId + i;
        var g = items[i].gameObject;
        bool hand = IsHand(st[i]);
        int can = CanOf(st[i]);
        bool on = st[i] == 0 || hand || can >= 0;
        if (g.activeSelf != on) g.SetActive(on);
        if (can >= 0) { manager.CancelFall(id); manager.Uncarry(id); Pack(i, can); return; }
        Unpack(i);
        if (hand) { manager.CancelFall(id); manager.Carry(id, who[i], st[i], pos[i], rot[i]); return; }
        manager.Uncarry(id);
        if (!on) return;
        var rb = rbs[i];
        items[i].SetPositionAndRotation(pos[i], rot[i]);
        rb.position = pos[i]; rb.rotation = rot[i];
        if (letFall) manager.StartFall(id, Vector3.zero, false);
        else manager.CancelFall(id);
    }
}
