using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// A crate of lanterns: Interact takes one from its VRCObjectPool and puts it on the crate's lid. The pool is shared
// by every crate of that kind. Whoever presses takes ownership of the pool (it can only spawn for its owner) and of
// the lantern, so the spawn and the move happen on the presser's client and sync from there. When the pool is empty,
// the lantern that is not held and is farthest from this crate goes back into it and comes out here. A lantern
// comes out unlit (Cor 12-02); Use while holding it lights it.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CampLanternCrate : UdonSharpBehaviour
{
    public VRCObjectPool pool;
    public Transform spawnAt;
    public float testSpawnAfter = -1f;          // test builds only: the instance master presses this crate after N s, 8 times 2 s apart (past the pool size)

    void Start() { if (testSpawnAfter > 0 && Networking.IsMaster) SendCustomEventDelayedSeconds(nameof(_TestPress), testSpawnAfter); }
    int tests;
    public void _TestPress() { Interact(); if (++tests < 8) SendCustomEventDelayedSeconds(nameof(_TestPress), 2f); }

    public override void Interact()
    {
        var me = Networking.LocalPlayer;
        if (!Networking.IsOwner(pool.gameObject)) Networking.SetOwner(me, pool.gameObject);
        var g = pool.TryToSpawn();
        if (g == null)
        {
            var old = Farthest();
            if (old == null) { Debug.Log("[Lights] crate " + name + ": every lantern is held"); return; }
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
        if (rb != null) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        var lantern = g.GetComponent<CampLantern>();
        // Cor 12-02 (#8): out of the crate unlit; its Use lights it
        if (lantern != null) { lantern.lit = false; lantern._Apply(); lantern._Snap(); }   // out at once, no fade at the crate
        Debug.Log("[Lights] crate " + name + " gave " + g.name);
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
