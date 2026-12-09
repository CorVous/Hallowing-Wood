using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// A mushroom that grows on the ground (Cor 12-03: "scatter the mushrooms around the forest and also make the fairy
// circle mushrooms pick-upable"). A plain pickup (VRCObjectSync, HeldGhost) that stands still where it grows
// (kinematic, often a little sunk into the ground) until it is first let go; from then on it falls and rolls like any
// pickup.
// Forest mushrooms (`forage`) are food: let one go over a dish (the cutting board, the skillet, the pot, a bowl, a
// plate) and it turns into a kitchen mushroom there: one of the kitchen's dormant CookFood mushrooms (`pool`, the
// table mushrooms' copies, cut / cooked / synced like them) wakes in the dish, and this one is put away (parked off
// the map, kinematic; VRCObjectSync carries that to everyone, late joiners too). A CookFood per forest mushroom would
// be ~150 more per-frame Udon updates and synced foods; this keeps it to a small pool. When every pool mushroom is in
// use the forest mushroom simply lies in the dish.
// No Update, no synced fields of its own (a manual-sync behaviour can't sit beside VRCObjectSync).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ForageShroom : UdonSharpBehaviour
{
    public bool forage;            // a forest mushroom: becomes kitchen food over a dish
    public CookKitchen kitchen;
    public CookFood[] pool;        // dormant kitchen mushrooms (alive = false), shared by every forest mushroom
    public string kind = "mushroom";
    public int seed;               // where in the pool this one starts looking (two players at once rarely pick the same)
    public Vector3 park;           // where a used one goes: off the terrain (the ground watch leaves it), above respawn height
    public float reach = 0.07f;    // how far past a dish's rim still counts as over it

    ItemSync sync; Rigidbody rb; VRCPickup pickup; bool inited, used;

    void Init()
    {
        if (inited) return; inited = true;
        sync = GetComponent<ItemSync>();
        rb = GetComponent<Rigidbody>();
        pickup = (VRCPickup)GetComponent(typeof(VRCPickup));
    }

    public override void OnDrop()
    {
        Init();
        // r25b #15: taken out of our hand by someone else (they own it now): their drop decides, or the forest mushroom
        // was both woken in the dish here and kept whole there
        if (sync != null && !sync.Mine()) return;
        if (forage && !used && kitchen != null && pool != null && pool.Length > 0)
        {
            Vector3 p = transform.position;
            CookVessel v = DishAt(p);
            if (v != null)
            {
                CookFood f = FreeOne();
                if (f != null)
                {
                    used = true;
                    f.SpawnAt(p, Quaternion.Euler(0f, transform.eulerAngles.y, 0f), v, 0f);
                    Debug.Log("[Forage] " + name + " -> " + f.name + " in " + v.name);
                    // a frame later, after the pickup has restored its rigidbody
                    SendCustomEventDelayedFrames(nameof(_Park), 1);
                    return;
                }
                Debug.Log("[Forage] every kitchen mushroom is in use: " + name + " stays as it is");
            }
        }
        SendCustomEventDelayedFrames(nameof(_Free), 1);
    }

    // first let go: from now on it is a normal physics pickup
    public void _Free()
    {
        Init();
        if (used) return;
        if (rb != null) { rb.isKinematic = false; rb.WakeUp(); }
        if (sync != null && sync.Mine()) sync.SetKinematic(false);
    }

    public void _Park()
    {
        Init();
        if (sync != null && !sync.Mine()) return;
        if (sync != null) { sync.SetKinematic(true); sync.SetGravity(false); }
        if (rb != null) { rb.isKinematic = true; rb.position = park; }
        transform.position = park;
        if (sync != null) sync.FlagDiscontinuity();
        if (pickup != null) pickup.pickupable = false;
    }

    CookFood FreeOne()
    {
        int n = pool.Length;
        int s = seed % n; if (s < 0) s += n;
        for (int k = 0; k < n; k++)
        {
            CookFood f = pool[(s + k) % n];
            if (f != null && !f.alive) return f;
        }
        return null;
    }

    // the dish under `p`: as CookKitchen.VesselFor (the board anywhere over its top, a round dish within its rim)
    CookVessel DishAt(Vector3 p)
    {
        CookVessel[] vs = kitchen.vessels;
        if (vs == null || kitchen.vlive == null) return null;
        int[] vlive = kitchen.vlive; int vn = kitchen.vliveN;   // r31: only the dishes that are out
        CookVessel best = null; float bd = 999f;
        for (int j = 0; j < vn; j++)
        {
            CookVessel v = vs[vlive[j]];
            if (v == null || !v.Accepts()) continue;
            if (v.only != "" && v.only != kind) continue;
            Vector3 q = v.transform.position;
            float d = Mathf.Sqrt((p.x - q.x) * (p.x - q.x) + (p.z - q.z) * (p.z - q.z));
            if (v.halfSize.x > 0f)
            {
                Vector3 lp = v.transform.InverseTransformPoint(p);
                if (Mathf.Abs(lp.x) >= v.halfSize.x + reach || Mathf.Abs(lp.z) >= v.halfSize.y + reach) continue;
                d = Mathf.Min(d, v.innerRadius);
            }
            else if (d >= v.innerRadius + reach) continue;
            if (p.y <= q.y - 0.1f || p.y >= q.y + 0.4f || d >= bd) continue;
            bd = d; best = v;
        }
        return best;
    }
}
