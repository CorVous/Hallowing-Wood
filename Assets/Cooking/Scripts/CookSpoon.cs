using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

// Rice spoon for the picnic table's rice cooker (Cor 12-02 #13: "have a rice cooker that you can spoon rice into a
// bowl"). Dip the spoon's bowl into the cooker's rice and it comes out with a clump on it; tip it over (past ~70
// degrees) above a bowl, plate or the skillet and the clump goes in as one scoop of that dish's rice (CookVessel.AddRice,
// sent to the dish's owner). Tipped anywhere else it is spilled. Desktop: Use near the cooker scoops, Use over a dish
// serves. Only the holder decides; the clump is one synced bool, the pose syncs like the knife's.
//
// r31b (Cor 12-04: "Should probably optimize the food in general"): lying still it sleeps (no per-frame pose copy or
// slide): awake while held, for a second after it is picked up, let go or a new pose comes in, and while it moves; asleep
// it takes a look every ~0.5 s (moved by something else, or not where the owner has it? then it wakes). The owner's pose
// is written into the synced fields as it is sent (OnPreSerialization).
// 12-06 ItemSync (Cor: one item sync script, a type script for the rest): the pose and the state ride on the item's ItemSync
// (s0); _Apply sends a change made here, _ItemNet takes one from another client.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CookSpoon : UdonSharpBehaviour
{
    public CookKitchen kitchen;
    public Transform head;          // the middle of the spoon's bowl; the spoon's own up is the bowl's opening
    public GameObject clump;        // the rice on the spoon, shown while full
    public Transform cooker;        // middle of the rice surface in the cooker's pot
    public Transform[] cookers;     // r29: every rice cooker's rice surface (the shack's pool has many); empty: `cooker` only
    public float cookerRadius = 0.09f;

    public bool full;               // synced through ItemSync.s0

    bool held, shown;

    // r10 (Cor 12-05: lean on VRChat's defaults; held items must follow other players' hands smoothly): the pose is
    // VRChat's object sync now (R10ObjectSync adds it), not our own 10 Hz copy and easing. Per-frame work only while
    // it is in my hand (ItemTick).
    [HideInInspector] public ItemTick tick;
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

    // was Update (r10): only while in my hand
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

    // r33 (Cor 12-04 VOD 7:19 "the rice that's in the spoon kind of disappears when I move it away from the rice cooker"):
    // a spoon held at a natural slant (handle up, ~70 degrees) counted as tipped and spilled the moment it left the pot.
    // Now it serves when it is tipped past ~60 degrees over a dish that takes rice, and spills only when it is turned
    // past upright-sideways (bowl facing down) anywhere else.
    void Check()
    {
        if (eat) { EatCheck(); return; }
        if (!full) { if (InCooker(0f, 0f)) Fill(); return; }
        if (InCooker(0.03f, 0.12f)) return;   // still at the pot
        float up = transform.up.y;
        if (up < 0.5f)
        {
            CookVessel v = kitchen.RiceVesselNear(head.position, 0.04f);
            if (v != null) { Serve(0.04f); return; }
        }
        if (up < -0.1f) Spill();
    }

    void Fill() { full = true; Show(); Debug.Log("[Cook] spoon scooped rice"); }

    void Spill() { full = false; Show(); Debug.Log("[Cook] spoon spilled its rice"); }

    void Serve(float extra)
    {
        CookVessel v = kitchen.RiceVesselNear(head.position, extra);
        if (v != null) { v.SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(CookVessel.AddRice)); Debug.Log("[Cook] spoon served rice into " + v.name); }
        else Debug.Log("[Cook] spoon spilled its rice");
        full = false; Show();
    }

    // ---- r33 eating spoon (Cor 12-04 VOD 8:42 "a fork and a regular spoon to be able to eat the food with") -----------
    // With `eat` on, the spoon takes a bite of rice out of a dish's rice ball (or the cooker) and the bite is eaten when
    // the spoon comes up to your mouth (desktop: Use with a bite on it). Every `bitesPerScoop` bites take one scoop off the
    // dish (CookVessel.RemoveRice, sent to the dish's owner). Turned bowl-down anywhere else, the bite falls off.
    [Header("Eating spoon (r33)")]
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
            // r33 desktop: Use near the cooker or a dish with rice takes a bite, Use with a bite on the spoon eats it
            if (full) { Eaten(); return; }
            if (InCooker(0.12f, 0.3f)) { Fill(); return; }
            CookVessel v = kitchen.RiceVesselNear(head.position, 0.12f);
            if (v != null && v.RiceBallRadius() > 0f) TakeBite(v);
            return;
        }
        if (!full) { if (InCooker(0.12f, 0.3f)) Fill(); }
        else Serve(0.12f);
    }
}
