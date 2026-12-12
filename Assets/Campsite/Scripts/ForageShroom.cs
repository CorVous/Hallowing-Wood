using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// A mushroom that grows on the ground: kinematic where it grows until first let go, then a normal physics pickup.
// A forest mushroom (`forage`) let go over a dish wakes one of the kitchen's dormant CookFood mushrooms (`pool`) there
// and is parked off the map; with every pool mushroom in use it simply lies in the dish.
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
        // taken out of our hand by someone else: their drop decides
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
                    // two frames later, after the pickup (and ItemSync) have restored its rigidbody
                    SendCustomEventDelayedFrames(nameof(_Park), 2);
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
        int[] vlive = kitchen.vlive; int vn = kitchen.vliveN;   // only the dishes that are out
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
