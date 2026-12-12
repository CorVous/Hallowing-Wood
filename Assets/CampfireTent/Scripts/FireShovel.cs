using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// Shovel: push the blade into the ground to load dirt, lift it level, tip it over a fire (smothers it) or the bucket.
// Desktop: Use digs, Use again dumps. A load taken inside a DigSite and dumped outside it is one scoop for that site.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class FireShovel : UdonSharpBehaviour
{
    ItemSync isync; bool isyncSought;
    ItemSync ISync() { if (!isyncSought) { isyncSought = true; isync = GetComponent<ItemSync>(); } return isync; }
    void ITake() { ItemSync s = ISync(); if (s != null) s.TakeOwn(); else if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }
    public FireManager manager;
    public FireBucket bucket;
    public Transform blade;               // centre of the blade, its up is the blade's face
    public GameObject dirt;
    public FairyDig fairy;                // unused; still wired by R7Lore
    public DigSite[] sites;
    public float digSpeed = 0.4f, dirtPower = 30f;
    bool loaded;                          // ItemSync s0
    VRCPickup pickup; Vector3 lastPos; bool level, shownLoaded;
    DigSite from;                         // the site this load came out of (local)

    [HideInInspector] public ItemTick tick;   // drives _Tick only while in use
    void TickOn() { if (tick != null && !tick.enabled) tick.enabled = true; }
    void TickOff() { if (tick != null && tick.enabled) tick.enabled = false; }
    void Start() { TickOn(); pickup = (VRCPickup)GetComponent(typeof(VRCPickup)); lastPos = blade.position; }

    bool Mine() { return pickup != null && pickup.IsHeld && pickup.currentPlayer == Networking.LocalPlayer; }

    public void _ItemNet() { ItemSync s = ISync(); if (s == null || s.Mine()) return; loaded = s.s0 != 0; if (shownLoaded != loaded) TickOn(); }
    public void _ItemOwner() { }
    void Push() { ItemSync s = ISync(); if (s == null || !s.Mine() || (s.s0 != 0) == loaded) return; s.s0 = loaded ? 1 : 0; s.Send(); }
    public override void OnPickup() { TickOn(); ITake(); lastPos = blade.position; level = false; from = null; }
    public override void OnDrop() { level = false; }

    public override void OnPickupUseDown()
    {
        if (!Mine()) return;
        if (!loaded) Load(); else Dump();
    }

    void Load()
    {
        loaded = true; level = false;
        Networking.LocalPlayer.PlayHapticEventInHand(pickup.currentHand, 0.15f, 0.9f, 60f);
        manager.DirtPuff(blade.position);
        from = null;
        if (sites != null)
            for (int i = 0; i < sites.Length; i++)
                if (sites[i] != null && !sites[i].Done() && sites[i].Inside(blade.position)) { from = sites[i]; break; }
        Debug.Log("[Fire] shovel loaded");
    }

    void Dump()
    {
        loaded = false;
        Vector3 p = blade.position;
        if (from != null) { if (!from.Inside(p)) from.Scoop(); from = null; }
        if (bucket != null && Vector3.Distance(p, bucket.Rim()) < 0.35f) { bucket.AddDirt(0.34f); return; }
        RaycastHit hit;
        if (Physics.Raycast(p, Vector3.down, out hit, 3f, manager.coverMask, QueryTriggerInteraction.Ignore)) p = hit.point;
        manager.DirtPuff(p);
        Campfire f = manager.FireNear(p, 1.1f);
        if (f != null) f.Douse(dirtPower, true);
        Debug.Log("[Fire] shovel dumped, on a fire: " + (f != null));
    }

    public void _Tick()
    {
        if (shownLoaded != loaded)
        {
            Push();
            shownLoaded = loaded;
            dirt.SetActive(loaded);
            manager.Sfx(FireManager.SfxDig, blade.position, loaded ? 1f : 0.7f);
        }
        if (!Mine()) { TickOff(); return; }
        float dt = Mathf.Max(Time.deltaTime, 0.0001f);
        Vector3 vel = (blade.position - lastPos) / dt;
        lastPos = blade.position;
        float face = Vector3.Dot(blade.up, Vector3.up);
        if (!loaded)
        {
            if (vel.y > -digSpeed) return;
            Vector3 tipPos = blade.position + transform.forward * 0.13f;
            RaycastHit hit;
            if (Physics.Raycast(tipPos + Vector3.up * 0.5f, Vector3.down, out hit, 0.7f, manager.coverMask, QueryTriggerInteraction.Ignore)
                && tipPos.y <= hit.point.y + 0.03f && manager.FireNear(hit.point, 0.8f) == null) Load();
            return;
        }
        if (face > 0.7f) level = true;
        else if (level && face < 0.25f) Dump();
    }
}
