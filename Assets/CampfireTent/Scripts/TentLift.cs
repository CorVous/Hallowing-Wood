using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// One of the two lift tabs on the tent's side walls (a local grab point: kinematic pickup, no ObjectSync; the
// TentManager draws it on the body at the current raise). Whoever holds it owns it and syncs that they hold it and
// how far up they lift (`push`, 0..1, sent at most 5 times a second while it changes). The TentManager reads both
// tabs on every client to raise the body, and locks it standing when two different people lift it past lockAt.
// A holder who leaves counts as let go at once (their player id no longer resolves); the master also clears it.
// Desktop (or Use in VR): holding it lifts by itself over autoLift seconds (or lowers a standing tent).
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class TentLift : UdonSharpBehaviour
{
    public TentManager tent;
    public int index;

    [UdonSynced] public bool held;
    [UdonSynced] public float push;
    [UdonSynced] public int holder = -1;

    [HideInInspector] public VRCPickup pickup;
    [HideInInspector] public bool autoPush, lowering;
    Collider col;
    float sentPush, sendT;
    bool ready, shownHidden;

    void Start() { Init(); }

    void Init()
    {
        if (ready) return;
        ready = true;
        pickup = (VRCPickup)GetComponent(typeof(VRCPickup));
        col = GetComponent<Collider>();
    }

    public bool Mine() { if (!ready) Init(); return pickup != null && pickup.IsHeld && pickup.currentPlayer == Networking.LocalPlayer; }

    // held by someone who is still here
    public bool Holding()
    {
        if (!held) return false;
        VRCPlayerApi p = VRCPlayerApi.GetPlayerById(holder);
        return Utilities.IsValid(p);
    }

    public float Push() { return Holding() ? push : 0f; }

    public void SetPush(float p, float dt)
    {
        push = Mathf.Clamp01(p);
        sendT += dt;
        if (Mathf.Abs(push - sentPush) > 0.03f && sendT >= 0.2f) Send();
    }

    void Send()
    {
        if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject);
        sentPush = push; sendT = 0f;
        RequestSerialization();
    }

    public void Haptic(float seconds, float strength)
    {
        if (!Mine()) return;
        Networking.LocalPlayer.PlayHapticEventInHand(pickup.currentHand, seconds, strength, 70f);
    }

    public void Hide(bool hidden)
    {
        if (!ready) Init();
        if (hidden == shownHidden) return;
        shownHidden = hidden;
        if (hidden && pickup != null && pickup.IsHeld && pickup.currentPlayer == Networking.LocalPlayer) pickup.Drop();
        if (pickup != null) pickup.pickupable = !hidden;
        if (col != null) col.enabled = !hidden;
        for (int i = 0; i < transform.childCount; i++) transform.GetChild(i).gameObject.SetActive(!hidden);
    }

    public override void OnPickup()
    {
        VRCPlayerApi me = Networking.LocalPlayer;
        held = true; holder = me.playerId;
        push = tent.LiftPushAt(index, transform.position);
        autoPush = !me.IsUserInVR();
        tent.LiftGrab(this);
        Send();
    }

    public override void OnDrop()
    {
        held = false; push = 0f; autoPush = false; lowering = false;
        Send();
    }

    public override void OnPickupUseDown() { autoPush = !autoPush; }

    public override void OnPlayerLeft(VRCPlayerApi p)
    {
        if (!held || !Utilities.IsValid(p) || p.playerId != holder || !Networking.IsMaster) return;
        held = false; push = 0f;
        Send();
    }
}
