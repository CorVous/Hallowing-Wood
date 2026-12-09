using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDKBase;

// The supply shack (Cor 12-02 round 6 #12): every spawnable item (lanterns, flashlights, camp mugs, sleeping bags in each
// colour, the cassette tapes and boomboxes, and since 12-03 the whole camp kit with the rice cooker and spoon: one board,
// R9OneBoard) is a VRCObjectPool of pre-placed synced pickups; a row on the shack's board (ShackButton) takes the next
// free one to its spot (the counter, the floor, the tape shelf, the kit counter outside). Whoever presses takes
// ownership of the pool (it can only spawn for its owner) and of the item, so the spawn and the move happen on the
// presser's client and sync from there. When a pool is empty, its item that nobody holds and is farthest from the shack
// is moved here (never deactivated on the way, so a boombox's ejected tape and a lantern switched off reach everyone).
// "Put everything back" returns every item nobody is holding; a loaded boombox ejects first, a lit lantern or torch is
// switched off first, and those go back into their pool only after their state has had time to serialize (FlushDelay),
// otherwise remotes keep the old state (a tape hidden in a boombox that is gone, a lantern that flashes on when it next
// comes out). A lantern or flashlight comes out switched off, a tape stopped and rewound; Use switches it on. The board's
// "n left" counts refresh every 2 s, and only while you are near the shack; nothing runs per frame.
// r33: firewood (R9FirewoodPool) is a pool of WoodPiece logs, which sync themselves (no VRCObjectSync): one handed out
// is made live and unsplit (a burnt-up one comes back fresh) and sends its new pose at once (WoodPiece.Pushed).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ShackSpawner : UdonSharpBehaviour
{
    public VRCObjectPool[] pools;
    public Transform[] spots;                   // per pool: where its items appear
    public Vector3[] spread;                    // per pool: local step between four spawn places around the spot, so two
                                                // quick spawns do not start inside each other
    public Text[] counts;                       // per pool: "n left" on the board (may be null)
    public ShackPicker[] pickers;
    // r10 (12-05 perf, profiler census): the hidden helpers of items still parked in their pools (a matchbox's matches, a
    // food's cut pieces, a tin's sardines) came up switched on at load (~460 dormant foods and ~105 matches live on every
    // client, PoolDeps never got to switch them off). Two seconds in, every client switches off the dormant helpers of
    // the items that are parked; PoolDeps switches them on again when their item comes out. Pairs: depItems[i] owns depObjs[i].
    public GameObject[] depItems;
    public GameObject[] depObjs;
    public Vector3[] depHome;   // where each helper lies stowed (a dormant one has not moved from here)               // group rows (one "n left" over several pools): counted with the rest
    public Transform centre;                    // the middle of the shack
    public float nearDistance = 16f;

    const float FlushDelay = 0.6f;              // seconds between switching off / ejecting and the return to the pool
    const int DeferMax = 128;

    int[] turn;
    VRCObjectPool[] deferPools;
    GameObject[] deferObjs;
    int deferCount;

    void Start()
    {
        SendCustomEventDelayedSeconds(nameof(_StowIdleDeps), 5f);
        turn = new int[pools != null ? pools.Length : 0];
        _Refresh();
        SendCustomEventDelayedSeconds(nameof(_Tick), 3f);
    }

    public void _StowIdleDeps()
    {
        if (depItems == null || depObjs == null) return;
        // a late joiner first takes in the world's state (a cut piece already out in the world must keep its sync)
        if (!Networking.IsNetworkSettled) { SendCustomEventDelayedSeconds(nameof(_StowIdleDeps), 1f); return; }
        int off = 0;
        for (int i = 0; i < depItems.Length && i < depObjs.Length; i++)
        {
            GameObject it = depItems[i], d = depObjs[i];
            if (it == null || d == null || it.activeInHierarchy || !d.activeSelf) continue;
            if (!Dormant(d)) continue;
            if (depHome != null && i < depHome.Length && (d.transform.position - depHome[i]).sqrMagnitude > 0.25f) continue;
            d.SetActive(false); off++;
        }
        Debug.Log("[Shack] parked items' dormant helpers switched off: " + off);
    }

    bool Dormant(GameObject d)
    {
        FireMatch m = d.GetComponent<FireMatch>(); if (m != null) return m.Stowed();
        FireTinder t = d.GetComponent<FireTinder>(); if (t != null) return t.Stowed();
        CookFood f = d.GetComponent<CookFood>(); if (f != null) return !f.alive;
        return false;
    }

    public void _Tick()
    {
        var me = Networking.LocalPlayer;
        if (me != null && centre != null && Vector3.Distance(me.GetPosition(), centre.position) < nearDistance) _Refresh();
        SendCustomEventDelayedSeconds(nameof(_Tick), 2f);
    }

    // the first of these pools with a free item; the spawned item, or null when every one is out. ShackPicker's group rows (twenty tents, any colour each) use it.
    public GameObject SpawnFirstFree(int[] idx)
    {
        if (idx == null || idx.Length == 0 || pools == null) return null;
        int pick = -1;
        for (int k = 0; k < idx.Length && pick < 0; k++)
        {
            int i = idx[k];
            if (i < 0 || i >= pools.Length || pools[i] == null || pools[i].Pool == null) continue;
            var all = pools[i].Pool;
            for (int j = 0; j < all.Length; j++) if (all[j] != null && !all[j].activeSelf) { pick = i; break; }
        }
        if (pick < 0) { Debug.Log("[Shack] every one of that row is out"); return null; }
        return SpawnGet(pick);
    }

    public void Spawn(int i) { SpawnGet(i); }

    public GameObject SpawnGet(int i)
    {
        if (pools == null || i < 0 || i >= pools.Length || pools[i] == null) return null;
        if (spots == null || i >= spots.Length || spots[i] == null) return null;
        var me = Networking.LocalPlayer;
        if (me == null) return null;
        var pool = pools[i];
        if (!Networking.IsOwner(pool.gameObject)) Networking.SetOwner(me, pool.gameObject);
        var g = pool.TryToSpawn();
        if (g == null)
        {
            // none free: the farthest one nobody holds comes here as it is (still spawned: no Return / TryToSpawn in one
            // frame, which deactivated it before its ejected tape or its switched-off light could serialize)
            g = Farthest(pool);
            if (g == null) { Debug.Log("[Shack] " + pool.name + ": every one is held"); return null; }
            OwnItem(g);
            var ob = g.GetComponent<Boombox>();
            if (ob != null && ob.Loaded() >= 0) ob._Eject();       // the tape pops out where the boombox stood
            Undefer(g);                                            // a pending "put back" must not take it away again
        }
        OwnItem(g);

        var sp = spots[i];
        if (turn == null || turn.Length != pools.Length) turn = new int[pools.Length];
        int k = turn[i] % 4; turn[i]++;
        Vector3 pos = sp.position;
        if (spread != null && i < spread.Length) pos += sp.rotation * (spread[i] * (k - 1.5f));
        g.transform.SetPositionAndRotation(pos, sp.rotation);
        var rb = g.GetComponent<Rigidbody>();
        if (rb != null) { rb.position = pos; rb.rotation = sp.rotation; rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        var sync = g.GetComponent<ItemSync>();
        if (sync != null) sync.FlagDiscontinuity();

        // out switched off: Use switches it on
        var lantern = g.GetComponent<CampLantern>();
        if (lantern != null) { lantern.lit = false; lantern._Apply(); lantern._Snap(); }
        var torch = g.GetComponent<ShackFlashlight>();
        if (torch != null) { torch.on = false; torch._Apply(); }
        var tape = g.GetComponent<CassetteTape>();
        if (tape != null) tape._Reset();
        var wood = g.GetComponent<WoodPiece>();
        if (wood != null)
        {
            wood.isLive = true; wood.isSplit = false;
            wood.ApplyActive();
            wood.Pushed(Vector3.zero, Vector3.zero);
        }
        Debug.Log("[Shack] gave " + g.name);
        _Refresh();
        return g;
    }

    void DeferReturn(VRCObjectPool pool, GameObject g)
    {
        if (deferPools == null) { deferPools = new VRCObjectPool[DeferMax]; deferObjs = new GameObject[DeferMax]; }
        for (int k = 0; k < deferCount; k++) if (deferObjs[k] == g) return;   // already waiting (two presses in a row)
        if (deferCount < deferPools.Length) { deferPools[deferCount] = pool; deferObjs[deferCount] = g; deferCount++; }
        else pool.Return(g);
    }

    void Undefer(GameObject g)
    {
        if (deferObjs == null) return;
        for (int k = 0; k < deferCount; k++) if (deferObjs[k] == g) { deferObjs[k] = null; deferPools[k] = null; }
    }

    public void _FlushReturns()
    {
        var me = Networking.LocalPlayer;
        if (me == null || deferPools == null) { deferCount = 0; return; }
        int count = deferCount; deferCount = 0;
        for (int k = 0; k < count; k++)
        {
            var pool = deferPools[k]; var g = deferObjs[k];
            deferPools[k] = null; deferObjs[k] = null;
            if (pool == null || g == null || !g.activeSelf) continue;
            var pk = (VRC_Pickup)g.GetComponent(typeof(VRC_Pickup));
            if (HeldAny(g, pk)) continue;
            if (!Networking.IsOwner(pool.gameObject)) Networking.SetOwner(me, pool.gameObject);
            OwnItem(g);
            pool.Return(g);
        }
        _Refresh();
    }

    public void ReturnAll()
    {
        var me = Networking.LocalPlayer;
        if (me == null || pools == null) return;
        int n = 0;
        int prevDefer = deferCount;
        for (int i = 0; i < pools.Length; i++)
        {
            var pool = pools[i];
            if (pool == null || pool.Pool == null) continue;
            var all = pool.Pool;
            bool owner = false;
            for (int j = 0; j < all.Length; j++)
            {
                var g = all[j];
                if (g == null || !g.activeSelf) continue;
                var pk = (VRC_Pickup)g.GetComponent(typeof(VRC_Pickup));
                if (HeldAny(g, pk)) continue;
                var tp = g.GetComponent<CassetteTape>();
                if (tp != null && tp.InBox() >= 0) continue;   // in a boombox: it comes back when ejected
                var tb = g.GetComponent<TentPart>();
                if (tb != null && tb.tent != null && tb.tent.placed) continue;   // Cor 12-04: a pitched tent stays up (its bag is out)
                if (!owner) { if (!Networking.IsOwner(pool.gameObject)) Networking.SetOwner(me, pool.gameObject); owner = true; }
                OwnItem(g);
                bool needSyncDelay = false;
                var bb = g.GetComponent<Boombox>();
                if (bb != null && bb.Loaded() >= 0) { bb._Eject(); needSyncDelay = true; }   // tape out where it stands; BoomboxState serializes loaded = -1 before the box goes
                var lantern = g.GetComponent<CampLantern>();
                if (lantern != null && lantern.lit) { lantern.lit = false; lantern._Apply(); lantern._Snap(); needSyncDelay = true; }
                var torch = g.GetComponent<ShackFlashlight>();
                if (torch != null && torch.on) { torch.on = false; torch._Apply(); needSyncDelay = true; }
                if (needSyncDelay) DeferReturn(pool, g);
                else pool.Return(g);
                n++;
            }
        }
        if (deferCount > prevDefer) SendCustomEventDelayedSeconds(nameof(_FlushReturns), FlushDelay);
        Debug.Log("[Shack] put back " + n);
        _Refresh();
    }

    public void _Refresh()
    {
        if (pools == null || counts == null) return;
        for (int i = 0; i < pools.Length && i < counts.Length; i++)
        {
            if (pools[i] == null || counts[i] == null || pools[i].Pool == null) continue;
            var all = pools[i].Pool;
            int free = 0;
            for (int j = 0; j < all.Length; j++) if (all[j] != null && !all[j].activeSelf) free++;
            string s = free + " left";   // at 0 a press still works: the farthest one comes back
            if (counts[i].text != s) counts[i].text = s;
        }
        if (pickers != null) for (int i = 0; i < pickers.Length; i++) if (pickers[i] != null) pickers[i]._Count();
    }

    GameObject Farthest(VRCObjectPool pool)
    {
        GameObject best = null; float bd = -1f;
        var all = pool != null ? pool.Pool : null;
        if (all == null) return null;
        var c = centre != null ? centre.position : transform.position;
        for (int i = 0; i < all.Length; i++)
        {
            var g = all[i];
            if (g == null || !g.activeSelf) continue;
            var pk = (VRC_Pickup)g.GetComponent(typeof(VRC_Pickup));
            if (HeldAny(g, pk)) continue;
            var tp = g.GetComponent<CassetteTape>();
            if (tp != null && tp.InBox() >= 0) continue;
            float d = Vector3.Distance(g.transform.position, c);
            if (d > bd) { bd = d; best = g; }
        }
        return best;
    }

    // 12-06 ItemSync: the item's driver (ItemSync) or, without one, VRChat ownership
    void OwnItem(GameObject g)
    {
        var s = g.GetComponent<ItemSync>();
        if (s != null) { s.TakeOwn(); return; }
        if (!Networking.IsOwner(g)) Networking.SetOwner(Networking.LocalPlayer, g);
    }

    // someone holds it, here or on another client
    bool HeldAny(GameObject g, VRC_Pickup pk)
    {
        if (pk != null && pk.IsHeld) return true;
        var s = g.GetComponent<ItemSync>();
        if (s != null) return s.held;
        var w = g.GetComponent<WoodPiece>();
        return w != null && w.Held;
    }
}
