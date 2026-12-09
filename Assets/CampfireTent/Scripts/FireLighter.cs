using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// Lighter: hold Use (trigger) for a flame. Lights every time, also in rain, but its fuel runs out.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class FireLighter : UdonSharpBehaviour
{

    // 12-06 ItemSync (Cor: one item sync script, a type script for the rest): driver checks go through the item's ItemSync
    ItemSync isync; bool isyncSought;
    ItemSync ISync() { if (!isyncSought) { isyncSought = true; isync = GetComponent<ItemSync>(); } return isync; }
    bool IOwn() { ItemSync s = ISync(); return s != null ? s.Mine() : Networking.IsOwner(gameObject); }
    void ITake() { ItemSync s = ISync(); if (s != null) s.TakeOwn(); else if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }
    public FireManager manager;
    public Transform tip;
    public GameObject flame;
    public float burnSeconds = 90f;      // total flame time in one lighter
    bool lit;              // synced through ItemSync: s0 lit, f0 fuel (sent when it lights or goes out)
    float fuel = 1f;
    VRCPickup pickup; float tryT;

    [HideInInspector] public ItemTick tick;   // r10 (12-05 perf): frames only while in use (see ItemTick)
    void TickOn() { if (tick != null && !tick.enabled) tick.enabled = true; }
    void TickOff() { if (tick != null && tick.enabled) tick.enabled = false; }
    void Start() { TickOn(); pickup = (VRCPickup)GetComponent(typeof(VRCPickup)); }

    bool Mine() { return pickup != null && pickup.IsHeld && pickup.currentPlayer == Networking.LocalPlayer; }

    public override void OnPickup() { ITake(); lit = false; TickOn(); }
    public void _ItemNet() { ItemSync s = ISync(); if (s == null || s.Mine()) return; lit = s.s0 != 0; fuel = s.f0; if (flame.activeSelf != lit) TickOn(); }
    public void _ItemOwner() { }
    void Push() { ItemSync s = ISync(); if (s == null || !s.Mine() || (s.s0 != 0) == lit) return; s.s0 = lit ? 1 : 0; s.f0 = fuel; s.Send(); }

    public override void OnPickupUseDown()
    {
        if (!Mine()) return;
        ITake();
        if (fuel > 0f) lit = true;
        TickOn();
        Networking.LocalPlayer.PlayHapticEventInHand(pickup.currentHand, 0.08f, fuel > 0f ? 0.6f : 0.2f, 180f);
    }

    public override void OnPickupUseUp() { if (IOwn()) lit = false; TickOn(); }
    public override void OnDrop() { if (IOwn()) lit = false; TickOn(); }

    // was Update (r10)
    public void _Tick()
    {
        Push();
        if (flame.activeSelf != lit)
        {
            flame.SetActive(lit);
            if (lit) manager.Sfx(FireManager.SfxLighter, tip.position, 1f);
        }
        if (!lit || !IOwn()) { Push(); TickOff(); return; }
        if (!Mine()) { lit = false; return; }
        fuel -= Time.deltaTime / burnSeconds;
        if (fuel <= 0f) { fuel = 0f; lit = false; Debug.Log("[Fire] lighter empty"); return; }
        tryT += Time.deltaTime;
        if (tryT >= 0.25f) { tryT = 0f; manager.TryIgnite(tip.position, 2, 0.18f); }
    }
}
