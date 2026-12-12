using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Knife: a downward stroke whose lowest blade corner (edgeMin..edgeMax, knife space) reaches a cutting board's top is
// one chop on the nearest food on the board (CookFood.Chop); lift clear to arm the next. Desktop: Use over the board.
// Only the holder detects chops; the chop count rides ItemSync.s0 so every client hears each one.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CookKnife : UdonSharpBehaviour
{
    ItemSync isync; bool isyncSought;
    ItemSync ISync() { if (!isyncSought) { isyncSought = true; isync = GetComponent<ItemSync>(); } return isync; }
    bool IOwn() { ItemSync s = ISync(); return s != null ? s.Mine() : Networking.IsOwner(gameObject); }
    void ITake() { ItemSync s = ISync(); if (s != null) s.TakeOwn(); else if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }
    public CookKitchen kitchen;
    public Transform blade;          // the tip
    public Vector3 edgeMin, edgeMax; // the blade's box (knife space): its lowest corner is where the edge meets the board
    public AudioSource chopSource;
    public AudioClip[] chopClips;

    int chopN;            // synced through ItemSync.s0

    bool held, armed = true, heardFirst; float cool; int heardChop;
    float lastLowY;

    [HideInInspector] public ItemTick tick;   // per-frame _Tick only while in my hand
    void TickOn() { if (tick != null && !tick.enabled) tick.enabled = true; }

    void Start()
    {
        if (edgeMax == edgeMin) { edgeMin = transform.InverseTransformPoint(blade.position); edgeMax = edgeMin; }
        lastLowY = Lowest().y;
        heardChop = chopN;
    }

    // the blade box's lowest corner, in world space
    Vector3 Lowest()
    {
        Vector3 best = Vector3.zero; float by = float.MaxValue;
        for (int i = 0; i < 8; i++)
        {
            Vector3 c = new Vector3((i & 1) == 0 ? edgeMin.x : edgeMax.x, (i & 2) == 0 ? edgeMin.y : edgeMax.y, (i & 4) == 0 ? edgeMin.z : edgeMax.z);
            Vector3 w = transform.TransformPoint(c);
            if (w.y < by) { by = w.y; best = w; }
        }
        return best;
    }

    public void _Tick()
    {
        if (!held || !IOwn()) { if (tick != null) tick.enabled = false; return; }
        cool -= Time.deltaTime;
        float dt = Mathf.Max(Time.deltaTime, 0.001f);
        Vector3 p = Lowest();
        float down = (lastLowY - p.y) / dt;
        lastLowY = p.y;
        CookVessel board = kitchen.BoardUnder(p, 0.04f, 0.012f);
        if (board == null)
        {
            // clear of the board top by 2.5 cm (or off it): the next stroke may chop
            if (kitchen.BoardUnder(p, 0.04f, 0.025f) == null) armed = true;
        }
        else if (armed && cool <= 0f && down > 0.35f) Hit(board, p);
    }

    void Hit(CookVessel board, Vector3 p)
    {
        armed = false; cool = 0.12f;
        chopN++; heardChop = chopN; PlayChop();
        ItemSync s = ISync(); if (s != null) { s.s0 = chopN; s.Send(); }
        CookFood f = kitchen.FoodOnBoard(board, p, 0.08f);
        if (f != null) f.Chop();
    }

    public void _ItemOwner() { }
    public void _ItemNet()
    {
        ItemSync s = ISync(); if (s == null || s.Mine()) return;
        chopN = s.s0;
        // the first state in is the count so far, not a chop (no phantom chop for late joiners)
        if (!heardFirst) { heardFirst = true; heardChop = chopN; }
        if (chopN != heardChop) { heardChop = chopN; PlayChop(); }
    }

    void PlayChop()
    {
        if (chopSource == null || chopClips == null || chopClips.Length == 0) return;
        chopSource.pitch = Random.Range(0.92f, 1.12f);
        chopSource.PlayOneShot(chopClips[Random.Range(0, chopClips.Length)], Random.Range(0.75f, 1f));
    }

    public override void OnPickup() { held = true; armed = true; heardChop = chopN; lastLowY = Lowest().y; cool = 0f; TickOn(); }
    public override void OnDrop() { held = false; }

    // desktop: one chop on the board under the blade (within 15 cm over it)
    public override void OnPickupUseDown()
    {
        Vector3 p = Lowest();
        CookVessel board = kitchen.BoardUnder(p, 0.05f, 0.15f);
        if (board == null) { p = blade.position; board = kitchen.BoardUnder(p, 0.05f, 0.15f); }
        if (board == null || cool > 0f) return;
        Hit(board, p);
    }
}
