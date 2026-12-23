using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDKBase;

// The supply shack: every spawnable item is a VRCObjectPool of synced pickups. Spawn takes the next free one to its spot
// (presser owns pool and item; an empty pool recycles the farthest unheld item). ReturnAll puts back everything unheld,
// waiting FlushDelay for items whose state was just switched off. Also switches off parked items' dormant helpers.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ShackSpawner : UdonSharpBehaviour
{
    public VRCObjectPool[] pools;
    public Transform[] spots;                   // per pool: where its items appear
    public Vector3[] spread;                    // per pool: local step between four spawn places around the spot, so two
                                                // quick spawns do not start inside each other
    public Text[] counts;                       // per pool: "n left" on the board (may be null)
    public ShackPicker[] pickers;
    // hidden helpers of parked items (depItems[i] owns depObjs[i]): switched off on every client after load, PoolDeps
    // switches them on again when their item comes out
    public GameObject[] depItems;
    public GameObject[] depObjs;
    public Vector3[] depHome;                   // where each helper lies stowed (a dormant one has not moved from here)
    [Header("Food rows: no pool of their own, the kitchen makes one of its spare foods into what is asked for")]
    public LabKitchen kitchen;
    public int[] foodFirst;                     // per pool: where its kinds start in foodKinds, -1 for a row that is no food
    public int[] foodMany;                      // per pool: how many kinds take turns
    public int[] foodKinds;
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
        return false;
    }

    public void _Tick()
    {
        var me = Networking.LocalPlayer;
        if (me != null && centre != null && Vector3.Distance(me.GetPosition(), centre.position) < nearDistance) _Refresh();
        SendCustomEventDelayedSeconds(nameof(_Tick), 2f);
    }

    // the first of these pools with a free item; the spawned item, or null when every one is out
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
        if (pools == null || i < 0 || i >= pools.Length) return null;
        if (IsFood(i)) return SpawnFood(i);
        if (pools[i] == null) return null;
        if (spots == null || i >= spots.Length || spots[i] == null) return null;
        var me = Networking.LocalPlayer;
        if (me == null) return null;
        var pool = pools[i];
        if (!Networking.IsOwner(pool.gameObject)) Networking.SetOwner(me, pool.gameObject);
        var g = pool.TryToSpawn();
        if (g == null)
        {
            // none free: the farthest one nobody holds comes here still spawned (a Return + TryToSpawn in one frame would
            // deactivate it before its ejected tape or switched-off light could serialize)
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
        if (wood == null) FreshKitchen(g);
        Debug.Log("[Shack] gave " + g.name);
        _Refresh();
        return g;
    }

    bool IsFood(int i) { return kitchen != null && foodFirst != null && i < foodFirst.Length && foodFirst[i] >= 0; }

    GameObject SpawnFood(int i)
    {
        if (spots == null || i >= spots.Length || spots[i] == null) return null;
        if (turn == null || turn.Length != pools.Length) turn = new int[pools.Length];
        int k = turn[i]++;
        Vector3 pos = spots[i].position;
        if (spread != null && i < spread.Length) pos += spots[i].rotation * (spread[i] * (k % 4 - 1.5f));
        LabFood f = kitchen._Give(foodKinds[foodFirst[i] + k % foodMany[i]], pos, spots[i].rotation, null, false);
        _Refresh();
        return f != null ? f.gameObject : null;
    }

    // a dish, bottle, packet or tool of the kitchen comes out clean, full and shut
    void FreshKitchen(GameObject g)
    {
        var d = g.GetComponent<LabDish>(); if (d != null) { d._Fresh(); return; }
        var b = g.GetComponent<LabBottle>(); if (b != null) { b._Fresh(); return; }
        var p = g.GetComponent<LabPack>(); if (p != null) { p._Fresh(); return; }
        var u = g.GetComponent<LabUtensil>(); if (u != null) u._Fresh();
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
                if (tb != null && tb.tent != null && tb.tent.placed) continue;   // a pitched tent stays up
                if (!owner) { if (!Networking.IsOwner(pool.gameObject)) Networking.SetOwner(me, pool.gameObject); owner = true; }
                OwnItem(g);
                bool needSyncDelay = false;
                var bb = g.GetComponent<Boombox>();
                if (bb != null && bb.Loaded() >= 0) { bb._Eject(); needSyncDelay = true; }   // tape out where it stands; BoomboxState serializes loaded = -1 before the box goes
                var lantern = g.GetComponent<CampLantern>();
                if (lantern != null && lantern.lit) { lantern.lit = false; lantern._Apply(); lantern._Snap(); needSyncDelay = true; }
                var torch = g.GetComponent<ShackFlashlight>();
                if (torch != null && torch.on) { torch.on = false; torch._Apply(); needSyncDelay = true; }
                var dish = g.GetComponent<LabDish>();
                if (dish != null && dish.wood == null && dish._Empty()) needSyncDelay = true;   // its food goes first
                if (needSyncDelay) DeferReturn(pool, g);
                else pool.Return(g);
                n++;
            }
        }
        if (kitchen != null) kitchen._ClearAll();
        if (deferCount > prevDefer) SendCustomEventDelayedSeconds(nameof(_FlushReturns), FlushDelay);
        Debug.Log("[Shack] put back " + n);
        _Refresh();
    }

    public void _Refresh()
    {
        if (pools == null || counts == null) return;
        for (int i = 0; i < pools.Length && i < counts.Length; i++)
        {
            if (counts[i] == null) continue;
            if (IsFood(i)) { string fs = Mathf.Min(20, kitchen._FreeCount()) + " left"; if (counts[i].text != fs) counts[i].text = fs; continue; }
            if (pools[i] == null || pools[i].Pool == null) continue;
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

    // the item's ItemSync or, without one, VRChat ownership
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
