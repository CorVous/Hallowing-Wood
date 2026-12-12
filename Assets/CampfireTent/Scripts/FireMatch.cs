using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// One match: drag its head across the matchbox to light it; it burns burnSeconds (rainSeconds in open rain), then is
// spent. Desktop: Use near the box. Starts stowed inside the box until FireMatchbox drops it out.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class FireMatch : UdonSharpBehaviour
{
    ItemSync isync; bool isyncSought;
    ItemSync ISync() { if (!isyncSought) { isyncSought = true; isync = GetComponent<ItemSync>(); } return isync; }
    bool IOwn() { ItemSync s = ISync(); return s != null ? s.Mine() : Networking.IsOwner(gameObject); }
    void ITake() { ItemSync s = ISync(); if (s != null) s.TakeOwn(); else if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }
    public FireManager manager;
    public Transform head;
    public GameObject flame;
    public Renderer headRend;
    public Collider box;                 // the matchbox: any side strikes
    public GameObject vis;               // stick and head, hidden while stowed
    public float strikeSpeed = 0.7f, burnSeconds = 10f, rainSeconds = 3f;
    public float strikeContact = 0.05f;  // m: how close the head has to pass to the box to strike
    public Color freshHead = new Color(0.78f, 0.1f, 0.07f), spentHead = new Color(0.05f, 0.045f, 0.04f);   // fallback when the materials are unset
    public Material freshMat, spentMat;   // shared materials keep every head in one instanced batch
    // ItemSync s0 state, s1 stowed, f0 seconds left (sent when one of the first two changes)
    int state;                           // 0 fresh, 1 lit, 2 spent
    public bool stowed;
    float left;
    [HideInInspector] public ItemTick tick;   // drives _Tick only while lit, held or changing look
    VRCPickup pickup; Collider col; Vector3 lastPos; float tryT; int shown = -1; MaterialPropertyBlock mpb; bool ready, shownStowed;

    void Start() { Init(); TickOn(); }

    void TickOn() { if (tick != null && !tick.enabled) tick.enabled = true; }

    void Init()
    {
        if (ready) return;
        ready = true;
        pickup = (VRCPickup)GetComponent(typeof(VRCPickup)); col = GetComponent<Collider>();
        lastPos = head.position; mpb = new MaterialPropertyBlock();
        shownStowed = !stowed; ShowStowed();
    }

    void ShowStowed()
    {
        if (shownStowed == stowed) return;
        shownStowed = stowed;
        if (vis != null) vis.SetActive(!stowed);
        if (col != null) col.enabled = !stowed;
        if (pickup != null) pickup.pickupable = !stowed;
    }

    public bool Stowed() { Init(); return stowed; }

    // dropped out of the box: shows up at p and falls like any pickup
    public void Release(Vector3 p, Quaternion r, Vector3 vel)
    {
        Init();
        ITake();
        stowed = false;
        ShowStowed();
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb != null) { rb.isKinematic = false; rb.position = p; rb.rotation = r; rb.velocity = vel; }
        transform.SetPositionAndRotation(p, r);
        Push();
        ItemSync sync = ISync();
        if (sync != null) { sync.SetKinematic(false); sync.FlagDiscontinuity(); }
    }

    public void _ItemNet()
    {
        Init();
        ItemSync s = ISync(); if (s == null || s.Mine()) return;
        state = s.s0; stowed = s.s1 != 0; left = s.f0;
        ShowStowed(); if (state != shown) TickOn();
    }
    public void _ItemOwner() { TickOn(); }
    void Push()
    {
        ItemSync s = ISync(); if (s == null || !s.Mine()) return;
        int st = stowed ? 1 : 0;
        if (s.s0 == state && s.s1 == st) return;
        s.s0 = state; s.s1 = st; s.f0 = left; s.Send();
    }

    bool Mine() { return pickup != null && pickup.IsHeld && pickup.currentPlayer == Networking.LocalPlayer; }

    public override void OnPickup() { ITake(); lastPos = head.position; TickOn(); }

    public override void OnPickupUseDown()
    {
        if (Mine() && state == 0 && Vector3.Distance(head.position, box.transform.position) < 0.4f) Light();
    }

    void Light()
    {
        ITake();
        state = 1; TickOn();
        left = (manager.rain > 0.05f && !manager.Covered(head.position)) ? rainSeconds : burnSeconds;
        Networking.LocalPlayer.PlayHapticEventInHand(pickup.currentHand, 0.12f, 0.8f, 200f);
        Debug.Log("[Fire] match lit for " + left.ToString("F0") + " s");
    }

    public void _Tick()
    {
        if (!ready) Init();
        Push();
        if (shown != state)
        {
            if (shown == 0 && state == 1) manager.Sfx(FireManager.SfxMatch, head.position, 1f);
            shown = state;
            flame.SetActive(state == 1);
            if (freshMat != null && spentMat != null) headRend.sharedMaterial = state == 0 ? freshMat : spentMat;
            else { mpb.SetColor("_Color", state == 0 ? freshHead : spentHead); headRend.SetPropertyBlock(mpb); }
        }
        bool mine = Mine();
        if (!IOwn() || (state != 1 && !(state == 0 && mine)))
        {
            if (tick != null) tick.enabled = false;
            return;
        }
        float dt = Mathf.Max(Time.deltaTime, 0.0001f);
        if (state == 0 && mine)
        {
            float speed = (head.position - lastPos).magnitude / dt;
            if (speed > strikeSpeed && Vector3.Distance(box.ClosestPoint(head.position), head.position) < strikeContact) Light();
        }
        lastPos = head.position;
        if (state != 1) return;
        left -= dt;
        if (left <= 0f) { state = 2; Push(); return; }
        tryT += dt;
        if (tryT >= 0.25f) { tryT = 0f; manager.TryIgnite(head.position, 2, 0.15f); }
    }
}
