using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

// Rice spoon: dip into a rice cooker to fill, tip over a dish to serve one scoop (CookVessel.AddRice to its owner),
// tipped elsewhere it spills. Desktop: Use. With `eat` on it is an eating spoon instead (bites out of a dish's rice).
// Only the holder decides; `full` rides ItemSync.s0.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CookSpoon : UdonSharpBehaviour
{
    public CookKitchen kitchen;
    public Transform head;          // the middle of the spoon's bowl; the spoon's own up is the bowl's opening
    public GameObject clump;        // the rice on the spoon, shown while full
    public Transform cooker;        // middle of the rice surface in the cooker's pot
    public Transform[] cookers;     // every rice cooker's rice surface; empty: `cooker` only
    public float cookerRadius = 0.09f;

    public bool full;               // synced through ItemSync.s0

    bool held, shown;

    [HideInInspector] public ItemTick tick;   // per-frame _Tick only while in my hand
    void TickOn() { if (tick != null && !tick.enabled) tick.enabled = true; }

    ItemSync sync;
    void Show()
    {
        if (sync == null) sync = GetComponent<ItemSync>();
        if (sync != null && (sync.s0 != 0) != full && sync.Mine()) { sync.s0 = full ? 1 : 0; sync.Send(); }
        if (full != shown) { shown = full; clump.SetActive(full); }
    }
    public void _ItemNet() { if (sync == null) sync = GetComponent<ItemSync>(); if (sync != null && !sync.Mine()) full = sync.s0 != 0; Show(); }
    public void _ItemOwner() { }

    void Start() { shown = full; clump.SetActive(full); }

    public void _Tick()
    {
        if (sync == null) sync = GetComponent<ItemSync>();
        if (!held || (sync != null && !sync.Mine())) { if (tick != null) tick.enabled = false; return; }
        Check();
    }

    // the spoon's bowl is inside the pot, around or below the rice surface (slack widens it)
    bool InCooker(float slackR, float slackY)
    {
        if (cookers == null || cookers.Length == 0) return InOne(cooker, slackR, slackY);
        for (int i = 0; i < cookers.Length; i++)
            if (cookers[i] != null && cookers[i].gameObject.activeInHierarchy && InOne(cookers[i], slackR, slackY)) return true;
        return false;
    }

    bool InOne(Transform top, float slackR, float slackY)
    {
        if (top == null) return false;
        Vector3 p = head.position, c = top.position;
        float d = Mathf.Sqrt((p.x - c.x) * (p.x - c.x) + (p.z - c.z) * (p.z - c.z));
        return d < cookerRadius + slackR && p.y < c.y + 0.03f + slackY && p.y > c.y - 0.06f;
    }

    // serves when tipped past ~60 degrees over a dish that takes rice; spills only when turned bowl-down elsewhere
    void Check()
    {
        if (eat) { EatCheck(); return; }
        if (!full) { if (InCooker(0f, 0f)) Fill(); return; }
        if (InCooker(0.03f, 0.12f)) return;   // still at the pot
        float up = transform.up.y;
        if (up < 0.5f)
        {
            CookVessel v = kitchen.RiceVesselNear(head.position, 0.04f);
            if (v != null) { Serve(v); return; }
        }
        if (up < -0.1f) Spill();
    }

    void Fill() { full = true; Show(); Debug.Log("[Cook] spoon scooped rice"); }

    void Spill() { full = false; Show(); Debug.Log("[Cook] spoon spilled its rice"); }

    void Serve(CookVessel v)
    {
        if (v != null) { v.SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(CookVessel.AddRice)); Debug.Log("[Cook] spoon served rice into " + v.name); }
        else Debug.Log("[Cook] spoon spilled its rice");
        full = false; Show();
    }

    // Eating spoon: a bite from a dish's rice (or the cooker), eaten at the mouth; every `bitesPerScoop` bites remove
    // one scoop from the dish (CookVessel.RemoveRice to its owner).
    [Header("Eating spoon")]
    public bool eat;
    public float mouthReach = 0.15f;
    public int bitesPerScoop = 3;
    int bites;

    void EatCheck()
    {
        if (!full)
        {
            if (InCooker(0f, 0f)) { Fill(); return; }
            CookVessel v = RiceDishAt(head.position);
            if (v != null) TakeBite(v);
            return;
        }
        if (AtMouth(mouthReach)) { Eaten(); return; }
        if (transform.up.y < -0.1f) Spill();
    }

    CookVessel RiceDishAt(Vector3 p)
    {
        CookVessel v = kitchen.RiceVesselNear(p, 0.02f);
        return (v != null && v.InRice(p)) ? v : null;
    }

    void TakeBite(CookVessel v)
    {
        full = true; Show(); bites++;
        if (bites >= Mathf.Max(1, bitesPerScoop)) { bites = 0; v.SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(CookVessel.RemoveRice)); }
        Debug.Log("[Cook] spoon took a bite of rice from " + v.name);
    }

    bool AtMouth(float reach)
    {
        VRCPlayerApi me = Networking.LocalPlayer;
        if (me == null) return false;
        Vector3 m = me.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        return (head.position - m).sqrMagnitude < reach * reach;
    }

    void Eaten()
    {
        full = false; Show();
        VRCPlayerApi me = Networking.LocalPlayer;
        if (me != null && me.IsUserInVR())
        {
            VRC_Pickup pk = (VRC_Pickup)GetComponent(typeof(VRC_Pickup));
            if (pk != null) me.PlayHapticEventInHand(pk.currentHand, 0.15f, 0.3f, 120f);
        }
        Debug.Log("[Cook] ate a bite of rice");
    }

    public override void OnPickup() { held = true; TickOn(); }
    public override void OnDrop() { held = false; }   // VRChat's object sync drops it with normal physics

    // desktop: no wrist to tip with
    public override void OnPickupUseDown()
    {
        if (eat)
        {
            if (full) { Eaten(); return; }
            if (InCooker(0.12f, 0.3f)) { Fill(); return; }
            CookVessel v = kitchen.RiceVesselNear(head.position, 0.12f);
            if (v != null && v.RiceBallRadius() > 0f) TakeBite(v);
            return;
        }
        if (!full) { if (InCooker(0.12f, 0.3f)) Fill(); }
        else Serve(kitchen.RiceVesselNear(head.position, 0.12f));
    }
}
