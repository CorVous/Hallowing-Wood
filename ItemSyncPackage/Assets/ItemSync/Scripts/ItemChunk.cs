using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// The synced state of up to 16 items (ItemSync) in arrays, so a few dozen chunks carry what ~1,500 VRCObjectSyncs did
// (12-06 perf: every live synced object costs ~0.7-0.9 us a frame in VRChat, idle or not; a chunk sends only when one of
// its items changes). An item that changes calls Put(slot): the chunk takes VRChat ownership and sends every slot. Each
// slot has a sequence number that moves on every change; a client applies a slot only when its number is newer than
// the last it saw, so a chunk sent by someone whose copy of another slot is older can't undo that slot. Before sending,
// the sender refreshes every slot whose item is live here from the item itself (which holds the newest state this client
// knows). A switched-off item's data waits in the arrays until it comes on (Pull). A player who leaves: the items they
// drove go back to the master (ItemSync._Left).
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ItemChunk : UdonSharpBehaviour
{
    public ItemSync[] items;
    public ItemRide rider;
    // per slot: flags (1 held, 2 kinematic, 4 gravity, 8 moved, 16 at rest), pose, velocity, hand (255 none) and the pose
    // in that hand bone, the driver, the type script's state, and the sequence number
    [UdonSynced] public byte[] flags;
    [UdonSynced] public Vector3[] pos;
    [UdonSynced] public Quaternion[] rot;
    [UdonSynced] public Vector3[] vel;
    [UdonSynced] public byte[] hand;
    [UdonSynced] public Vector3[] hOff;
    [UdonSynced] public Quaternion[] hRot;
    [UdonSynced] public int[] who;
    [UdonSynced] public int[] s0;
    [UdonSynced] public int[] s1;
    [UdonSynced] public float[] f0;
    [UdonSynced] public byte[] seq;
    byte[] seen; bool ready, got;

    void Start() { Init(); }

    void Init()
    {
        if (ready) return;
        ready = true;
        int n = items != null ? items.Length : 0;
        if (seq == null || seq.Length != n)
        {
            flags = new byte[n]; pos = new Vector3[n]; rot = new Quaternion[n]; vel = new Vector3[n];
            hand = new byte[n]; hOff = new Vector3[n]; hRot = new Quaternion[n]; who = new int[n];
            s0 = new int[n]; s1 = new int[n]; f0 = new float[n]; seq = new byte[n];
            for (int i = 0; i < n; i++) Fill(i);
        }
        seen = new byte[n];
    }

    // an item's current state into its slot
    void Fill(int i)
    {
        ItemSync s = items[i];
        if (s == null) return;
        flags[i] = (byte)s.Flags();
        if (s.moved) { pos[i] = s.pos; rot[i] = s.rot; vel[i] = s.vel; }
        else { pos[i] = s.transform.position; rot[i] = s.transform.rotation; vel[i] = Vector3.zero; }
        hand[i] = s.ride < 0 ? (byte)255 : (byte)s.ride;
        hOff[i] = s.rOff; hRot[i] = s.rRot; who[i] = s.who;
        s0[i] = s.s0; s1[i] = s.s1; f0[i] = s.f0;
    }

    // an item changed here: take the chunk and send
    public void Put(int i)
    {
        Init();
        if (i < 0 || i >= seq.Length) return;
        for (int j = 0; j < seq.Length; j++)
        {
            ItemSync s = items[j];
            if (s == null || !s.gameObject.activeInHierarchy) continue;   // off: its slot keeps what came last
            Fill(j); seq[j] = seen[j];
        }
        seq[i] = (byte)((seen[i] + 1) & 255); seen[i] = seq[i];   // & 255: U# byte casts are checked (255 + 1 threw)
        if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject);
        RequestSerialization();
    }

    public override void OnDeserialization()
    {
        Init();
        if (seen.Length != seq.Length) seen = new byte[seq.Length];
        bool first = !got; got = true;
        for (int i = 0; i < seq.Length && i < items.Length; i++)
        {
            int d = (seq[i] - seen[i]) & 255;           // how far ahead, mod 256: 1..127 is newer
            if (first ? d == 0 : (d == 0 || d >= 128)) continue;
            seen[i] = seq[i];
            Give(i);
        }
    }

    void Give(int i)
    {
        ItemSync s = items[i];
        if (s == null || !s.gameObject.activeInHierarchy) return;   // switched off: it pulls when it comes on
        s.FromNet(flags[i], pos[i], rot[i], vel[i], hand[i] == 255 ? -1 : hand[i], hOff[i], hRot[i], who[i], s0[i], s1[i], f0[i]);
    }

    // an item coming on takes the latest data of its slot (when anything was ever sent for it, and the arrays hold the
    // newest this client saw)
    public void Pull(int i)
    {
        Init();
        if (i < 0 || i >= seq.Length || seq[i] == 0 || seq[i] != seen[i]) return;
        Give(i);
    }

    // the items a leaving player drove go back to the master (every client does the same)
    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        if (player == null) return;
        int id = player.playerId;
        for (int i = 0; i < items.Length; i++)
        {
            ItemSync s = items[i];
            if (s != null && s.who == id) s._Left();
        }
    }
}
