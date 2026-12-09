using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// A pile of sleeping bags: Interact takes one from the shared VRCObjectPool and lays it on top of the pile. Whoever
// presses takes ownership of the pool (it can only spawn for its owner) and of the bag, so the spawn and the move
// happen on the presser's client and sync from there. When the pool is empty, the bag that is not held and is farthest
// from this pile goes back into it and comes out here. Same scheme as the lantern crates (CampLanternCrate).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class BagCrate : UdonSharpBehaviour
{
    public VRCObjectPool pool;
    public Transform spawnAt;
    public float testSpawnAfter = -1f;          // test builds only: the instance master presses this pile after N s, 14 times 1.5 s apart (past the pool size)

    void Start() { if (testSpawnAfter > 0 && Networking.IsMaster) SendCustomEventDelayedSeconds(nameof(_TestPress), testSpawnAfter); }
    int tests;
    public void _TestPress() { Interact(); if (++tests < 14) SendCustomEventDelayedSeconds(nameof(_TestPress), 1.5f); }

    public override void Interact()
    {
        var me = Networking.LocalPlayer;
        if (!Networking.IsOwner(pool.gameObject)) Networking.SetOwner(me, pool.gameObject);
        var g = pool.TryToSpawn();
        if (g == null)
        {
            var old = Farthest();
            if (old == null) { Debug.Log("[Bags] pile " + name + ": every bag is held"); return; }
            OwnItem(old);
            pool.Return(old);
            g = pool.TryToSpawn();
            if (g == null) return;
        }
        OwnItem(g);
        var sync = g.GetComponent<ItemSync>();
        if (sync != null) sync.TeleportTo(spawnAt);
        else g.transform.SetPositionAndRotation(spawnAt.position, spawnAt.rotation);
        var rb = g.GetComponent<Rigidbody>();
        if (rb != null) { rb.position = spawnAt.position; rb.rotation = spawnAt.rotation; rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        Debug.Log("[Bags] pile " + name + " gave " + g.name);
    }

    GameObject Farthest()
    {
        GameObject best = null; float bd = -1;
        var all = pool.Pool;
        for (int i = 0; i < all.Length; i++)
        {
            var g = all[i];
            if (g == null || !g.activeSelf) continue;
            var pk = (VRC_Pickup)g.GetComponent(typeof(VRC_Pickup));
            if (HeldAny(g, pk)) continue;
            float d = Vector3.Distance(g.transform.position, spawnAt.position);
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
