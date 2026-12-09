using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Knife (Cor 12-02 round 6 #14 "cutting only works on food lying on the board; the knife hitting the board makes a
// chop sound, and each stage takes 3-4 chops"). In VR: bring the edge down onto the cutting board; every stroke whose
// lowest blade point (the lowest corner of the blade's box, edgeMin..edgeMax in the knife's space) reaches the board's
// top is one chop: a chop sound for everyone, and the food on the board nearest the edge gets one
// chop toward its next form (CookFood.Chop: its `chopsNeeded` chops a stage). Lift the edge clear of the board to arm
// the next stroke. Desktop: Use while holding the knife over the board is one chop. Food that is not on the board does
// not cut. Only the holder detects chops; the chop count syncs (with the knife's pose), so every client plays the sound.
//
// r31b (Cor 12-04: "Should probably optimize the food in general"): lying still it sleeps (no per-frame pose copy or
// slide): awake while held, for a second after it is picked up, let go or a new pose comes in, and while it moves; asleep
// it takes a look every ~0.5 s (moved by something else, or not where the owner has it? then it wakes). The owner's pose
// is written into the synced fields as it is sent (OnPreSerialization).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CookKnife : UdonSharpBehaviour
{

    // 12-06 ItemSync (Cor: one item sync script, a type script for the rest): driver checks go through the item's ItemSync
    ItemSync isync; bool isyncSought;
    ItemSync ISync() { if (!isyncSought) { isyncSought = true; isync = GetComponent<ItemSync>(); } return isync; }
    bool IOwn() { ItemSync s = ISync(); return s != null ? s.Mine() : Networking.IsOwner(gameObject); }
    void ITake() { ItemSync s = ISync(); if (s != null) s.TakeOwn(); else if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }
    public CookKitchen kitchen;
    public Transform blade;          // the tip
    public Vector3 edgeMin, edgeMax; // the blade's box (knife space): its lowest corner is where the edge meets the board
    public AudioSource chopSource;
    public AudioClip[] chopClips;

    int chopN;            // synced through ItemSync.s0: the chops so far (each new one is heard)

    bool held, armed = true, heardFirst; float cool; int heardChop;
    float lastLowY;

    // r10 (Cor 12-05: lean on VRChat's defaults; held items must follow other players' hands smoothly): the pose is
    // VRChat's object sync now (R10ObjectSync adds it), not our own 10 Hz copy and easing. Per-frame work only while
    // it is in my hand (ItemTick).
    [HideInInspector] public ItemTick tick;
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

    // was Update (r10): only while in my hand
    public void _Tick()
    {
        if (!held || !IOwn()) { if (tick != null) tick.enabled = false; return; }
        cool -= Time.deltaTime;
        float dt = Mathf.Max(Time.deltaTime, 0.001f);
        Vector3 p = Lowest();
        float down = (lastLowY - p.y) / dt;
        lastLowY = p.y;
        {
            CookVessel board = kitchen.BoardUnder(p, 0.04f, 0.012f);
            if (board == null)
            {
                // clear of the board top by 2.5 cm (or off it): the next stroke may chop
                if (kitchen.BoardUnder(p, 0.04f, 0.025f) == null) armed = true;
            }
            else if (armed && cool <= 0f && down > 0.35f) Hit(board, p);
        }
    }

    void Hit(CookVessel board, Vector3 p)
    {
        armed = false; cool = 0.12f;
        chopN++; heardChop = chopN; PlayChop();
        ItemSync s = ISync(); if (s != null) { s.s0 = chopN; s.Send(); }
        CookFood f = kitchen.FoodOnBoard(board, p, 0.08f);
        if (f != null) f.Chop();
    }

    // r25b: the first state that comes in is the count so far, not a chop (a late joiner heard a phantom one)
    public void _ItemOwner() { }
    public void _ItemNet()
    {
        ItemSync s = ISync(); if (s == null || s.Mine()) return;
        chopN = s.s0;
        if (!heardFirst) { heardFirst = true; heardChop = chopN; }
        if (chopN != heardChop) { heardChop = chopN; PlayChop(); }   // r10: heard right here, no frames needed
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
