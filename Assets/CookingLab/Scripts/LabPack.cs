using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// A pack of ramen or a can of beans. Use opens it and nothing else: what is inside stays inside until the open end is tipped down,
// and then it comes out of that end, into the dish below it or onto the table. The empty wrapper or tin is left in the hand.
// (Cor 12-22: packets and tins dumped their food the moment they were opened; they should pour out of the top)
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LabPack : UdonSharpBehaviour
{
    public LabKitchen kitchen; public ItemSync isync; public LabFood noodles; public int fillKind = -1; public Renderer skin; public Collider box; public Transform home; public bool can;
    public Transform mouth; public GameObject full, empty; public ItemTick tick; public Color colour;   // mouth: at the open end, its up pointing out of it
    VRCPickup pick; Collider[] cols; int state; bool held; float outAt;                                 // state: 0 shut, 1 open, 2 empty
    void Start() { cols = GetComponents<Collider>(); pick = (VRCPickup)GetComponent(typeof(VRCPickup)); Show(); }
    public void _ItemOwner() { }
    public void _ItemNet() { kitchen._Ghost(cols, isync.held); state = isync.s0; Show(); }
    void Show() { if (full != null) full.SetActive(state == 1); if (empty != null) empty.SetActive(state == 2); }
    public override void OnPickup() { held = true; kitchen._Ghost(cols, true); outAt = Time.time + .3f; if (state == 1 && tick != null) tick.enabled = true; }
    public override void OnDrop() { held = false; kitchen._Ghost(cols, false); }
    public override void OnPickupUseDown()
    {
        if (state != 0) return; state = 1; kitchen._Play(can ? kitchen.crack : kitchen.peel, transform.position, .5f, can ? .5f : 1.5f); kitchen._Buzz(pick.currentHand, .06f, .5f);
        isync.TakeOwn(); isync.s0 = 1; isync.Send(); Show(); outAt = Time.time + .25f; if (tick != null) tick.enabled = true;
    }
    public void _Tick()
    {
        if (!held || state != 1) { tick.enabled = false; return; }
        if (mouth.up.y > -.25f) { outAt = Mathf.Max(outAt, Time.time + .12f); return; } if (Time.time < outAt) return;   // tipped well past level, and held there a moment
        Vector3 p = mouth.position; LabDish d = kitchen._Under(p, .7f, false); state = 2; tick.enabled = false; kitchen._Buzz(pick.currentHand, .08f, .6f);
        if (can) kitchen._Stream(p, mouth.up, d == null ? p.y - .4f : d.anchor.position.y + d._WaterY(), colour);
        if (noodles == null) kitchen._Give(fillKind, p, Quaternion.identity, d, false);
        else { noodles.isync.TakeOwn(); noodles.hidden = false; noodles.pile = true; noodles.gone = 0; noodles.cook = 0; noodles.sauceA = 0; noodles.transform.position = p;
        if (d != null) noodles._Into(d, p); else noodles._Out(p); } isync.TakeOwn(); isync.s0 = 2; isync.Send(); Show();
    }
    public void _Fresh() { state = 0; isync.s0 = 0; isync.Send(); Show(); }
    public void _Reset() { if (state == 0 && !pick.IsHeld && kitchen._AtHome(transform, home)) return; if (pick.IsHeld) pick.Drop(); state = 0; isync.s0 = 0; Show(); Rigidbody rb = GetComponent<Rigidbody>(); kitchen._Home(isync, rb, home, kitchen._Kin(isync, rb)); }
}
