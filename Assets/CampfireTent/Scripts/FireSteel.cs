using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// The steel of a flint and steel: each strike against a flint throws sparks that catch tinder with a chance rising
// with strike speed. Desktop: Use while holding the steel close to the flint.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]   // network events only (SparkFx)
public class FireSteel : UdonSharpBehaviour
{
    ItemSync isync; bool isyncSought;
    ItemSync ISync() { if (!isyncSought) { isyncSought = true; isync = GetComponent<ItemSync>(); } return isync; }
    void ITake() { ItemSync s = ISync(); if (s != null) s.TakeOwn(); else if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }
    public FireManager manager;
    public Transform tip;
    public Collider flint;
    public Collider[] flints;            // the nearest active one is struck; empty: `flint` only
    public float minSpeed = 0.8f, bestSpeed = 4f, minChance = 0.15f, bestChance = 0.6f;
    // a strike: the tip passes within strikeContact of the flint after being pulled back past rearm
    public float strikeContact = 0.06f, rearm = 0.07f;
    VRCPickup pickup; Vector3 lastPos, lastFlint; bool armed = true;
    Collider cur;

    Collider Near()
    {
        if (flints == null || flints.Length == 0) return flint;
        Collider best = null; float bd = 1e9f;
        Vector3 t = tip.position;
        for (int i = 0; i < flints.Length; i++)
        {
            Collider f = flints[i];
            if (f == null || !f.gameObject.activeInHierarchy) continue;
            float d = Vector3.Distance(t, f.transform.position);
            if (d < bd) { bd = d; best = f; }
        }
        return best != null ? best : flint;
    }

    [HideInInspector] public ItemTick tick;   // drives _Tick only while in use
    void TickOn() { if (tick != null && !tick.enabled) tick.enabled = true; }
    void TickOff() { if (tick != null && tick.enabled) tick.enabled = false; }
    void Start() { pickup = (VRCPickup)GetComponent(typeof(VRCPickup)); lastPos = tip.position; }

    bool Mine() { return pickup != null && pickup.IsHeld && pickup.currentPlayer == Networking.LocalPlayer; }

    public override void OnPickup() { TickOn(); ITake(); lastPos = tip.position; cur = Near(); if (cur != null) lastFlint = cur.transform.position; }

    public override void OnPickupUseDown()
    {
        Collider f = Near();
        if (Mine() && f != null && Vector3.Distance(tip.position, f.transform.position) < 0.3f) Strike(f.transform.position, 2.5f);
    }

    public void _Tick()
    {
        if (!Mine()) { TickOff(); return; }
        float dt = Mathf.Max(Time.deltaTime, 0.0001f);
        // speed of the steel against the flint, so swinging either one (flint in the other hand) strikes
        Collider f = Near();
        if (f == null) return;
        if (f != cur) { cur = f; lastFlint = f.transform.position; }
        Vector3 fp = f.transform.position;
        float speed = ((tip.position - lastPos) - (fp - lastFlint)).magnitude / dt;
        lastPos = tip.position; lastFlint = fp;
        Vector3 c = f.ClosestPoint(tip.position);
        float d = Vector3.Distance(c, tip.position);
        if (d > rearm) armed = true;
        else if (armed && d < strikeContact && speed > minSpeed) { armed = false; Strike(c, speed); }
    }

    void Strike(Vector3 at, float speed)
    {
        SendCustomNetworkEvent(VRC.Udon.Common.Interfaces.NetworkEventTarget.All, nameof(SparkFx));
        Networking.LocalPlayer.PlayHapticEventInHand(pickup.currentHand, 0.06f, 1f, 250f);
        float chance = Mathf.Lerp(minChance, bestChance, Mathf.InverseLerp(minSpeed, bestSpeed, speed));
        bool caught = Random.value < chance && manager.TryIgnite(at, 1, 0.25f);
        Debug.Log("[Fire] strike speed " + speed.ToString("F1") + " chance " + chance.ToString("F2") + " caught " + caught);
    }

    public void SparkFx() { manager.Sparks(tip.position); manager.Sfx(FireManager.SfxFlint, tip.position, 1f); }
}
