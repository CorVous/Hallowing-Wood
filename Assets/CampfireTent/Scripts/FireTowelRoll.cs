using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// Kitchen roll: a synced pickup holding a finite number of paper towel sheets. Use while holding the roll (trigger in
// VR, click on desktop) tears a sheet off in front of you. The sheets are a pool of FireTinder pickups (kind 2) stowed
// inside the roll; burnt sheets are gone for good.
// Round 6 #27: the loose end's flap (the odd rectangle on the roll's side) and its pull-to-tear grab point are gone:
// the patch turns them off and clears endGrab / endFlap / endSheet; everything here that used them skips them.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class FireTowelRoll : UdonSharpBehaviour
{

    // 12-06 ItemSync (Cor: one item sync script, a type script for the rest): driver checks go through the item's ItemSync
    ItemSync isync; bool isyncSought;
    ItemSync ISync() { if (!isyncSought) { isyncSought = true; isync = GetComponent<ItemSync>(); } return isync; }
    bool IOwn() { ItemSync s = ISync(); return s != null ? s.Mine() : Networking.IsOwner(gameObject); }
    void ITake() { ItemSync s = ISync(); if (s != null) s.TakeOwn(); else if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }
    public FireManager manager;
    public FireTinder[] sheets;           // the pool, torn in order
    public int startSheets = 20;
    public Transform paper;               // the paper part, scaled down toward the core as sheets go
    public float outerRadius = 0.06f, coreRadius = 0.019f, height = 0.24f;
    public VRCPickup endGrab;             // the loose end (kinematic local pickup, no sync)
    public GameObject endFlap, endSheet;  // on the loose end: the flap at rest, a whole sheet after a tear
    public float tearDistance = 0.2f;
    public int left = 20;                 // synced through ItemSync.s0 (12-06)

    VRCPickup pickup; int shownLeft = -1; bool carrying; int carried = -1;

    void Start() { pickup = (VRCPickup)GetComponent(typeof(VRCPickup)); Show(); }

    public void _ItemNet() { ItemSync s = ISync(); if (s != null && !s.Mine()) left = s.s0; Show(); }
    public void _ItemOwner() { }

    int Next() { return Mathf.Clamp(startSheets - left, 0, sheets.Length); }

    float Radius() { return Mathf.Lerp(coreRadius + 0.004f, outerRadius, sheets.Length > 0 ? (float)left / startSheets : 0f); }

    Vector3 EndAnchor() { return transform.TransformPoint(new Vector3(Radius() + 0.01f, height * 0.5f, 0f)); }

    void Show()
    {
        ItemSync sy = ISync();
        if (sy != null && sy.s0 != left && sy.Mine()) { sy.s0 = left; sy.Send(); }
        if (shownLeft == left) return;
        shownLeft = left;
        float k = Radius() / outerRadius;
        paper.localScale = new Vector3(k, 1f, k);
        paper.gameObject.SetActive(left > 0);
    }

    // take the next sheet off the roll; returns it (still stowed: the caller releases it) or null when empty
    FireTinder TakeSheet()
    {
        if (left <= 0 || Next() >= sheets.Length) return null;
        FireTinder t = sheets[Next()];
        ITake();
        left--;
        RequestSerialization();
        Show();
        manager.Sfx(FireManager.SfxPaper, EndAnchor(), 1f);
        SendCustomNetworkEvent(VRC.Udon.Common.Interfaces.NetworkEventTarget.Others, nameof(TearSound));
        Debug.Log("[Fire] towel torn, " + left + " left");
        return t;
    }

    public void TearSound() { manager.Sfx(FireManager.SfxPaper, EndAnchor(), 1f); }

    // desktop (or any hand holding the roll): Use drops a sheet in front of the player
    public override void OnPickupUseDown()
    {
        if (pickup == null || !pickup.IsHeld || pickup.currentPlayer != Networking.LocalPlayer) return;
        FireTinder t = TakeSheet();
        if (t == null) return;
        VRCPlayerApi me = Networking.LocalPlayer;
        VRCPlayerApi.TrackingData head = me.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        Vector3 fwd = head.rotation * Vector3.forward; fwd.y = 0f; fwd = fwd.normalized;
        t.Release(head.position + fwd * 0.45f + Vector3.down * 0.4f, Quaternion.LookRotation(fwd), Vector3.zero);
        me.PlayHapticEventInHand(pickup.currentHand, 0.05f, 0.5f, 120f);
    }

    // called by the loose end's FireTowelEnd
    public void EndGrabbed() { carrying = false; carried = -1; }

    public void EndDropped()
    {
        if (carrying && carried >= 0 && endGrab != null)
        {
            Vector3 p = endGrab.transform.position;
            sheets[carried].Release(p, endGrab.transform.rotation, Vector3.zero);
        }
        carrying = false; carried = -1;
    }

    // scripted tear (the -fireDemo): releases a sheet at p and returns it
    public FireTinder DemoTear(Vector3 p)
    {
        int n = Next();
        FireTinder t = TakeSheet();
        if (t != null) t.Release(p, Quaternion.identity, Vector3.zero);
        return t;
    }

    void Update()
    {
        Show();
        if (endGrab == null || endFlap == null || endSheet == null) return;
        bool mine = endGrab.IsHeld && endGrab.currentPlayer == Networking.LocalPlayer;
        bool show = left > 0 || (mine && carrying);
        if (endGrab.pickupable != (left > 0) && !mine) endGrab.pickupable = left > 0;
        if (endFlap.activeSelf != (left > 0 && !carrying)) endFlap.SetActive(left > 0 && !carrying);
        if (endSheet.activeSelf != carrying) endSheet.SetActive(carrying);
        if (!mine)
        {
            endGrab.transform.SetPositionAndRotation(EndAnchor(), transform.rotation);
            return;
        }
        if (!carrying && Vector3.Distance(endGrab.transform.position, EndAnchor()) > tearDistance)
        {
            int n = Next();
            FireTinder t = TakeSheet();
            if (t != null)
            {
                carrying = true; carried = n;
                Networking.LocalPlayer.PlayHapticEventInHand(endGrab.currentHand, 0.06f, 0.8f, 150f);
            }
        }
    }
}
