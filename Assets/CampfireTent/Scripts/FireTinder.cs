using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// Bought tinder: a fire starter block or a paper towel sheet; gone for everyone once burnt up. Towel sheets start
// stowed inside the kitchen roll (hidden, kinematic) until torn off.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class FireTinder : UdonSharpBehaviour
{
    ItemSync isync; bool isyncSought;
    ItemSync ISync() { if (!isyncSought) { isyncSought = true; isync = GetComponent<ItemSync>(); } return isync; }
    bool IOwn() { ItemSync s = ISync(); return s != null ? s.Mine() : Networking.IsOwner(gameObject); }
    void ITake() { ItemSync s = ISync(); if (s != null) s.TakeOwn(); else if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }
    public GameObject mesh;
    // ItemSync s0 gone (burnt), s1 stowed
    bool gone;
    public bool stowed;
    bool applied, shownStowed, ready;
    VRCPickup pickup; ItemSync sync; Collider col;

    void Start() { Init(); }

    void Init()
    {
        if (ready) return;
        ready = true;
        pickup = (VRCPickup)GetComponent(typeof(VRCPickup));
        sync = GetComponent<ItemSync>();
        col = GetComponent<Collider>();
        shownStowed = !stowed;
        ShowStowed();
    }

    public void Consume()
    {
        ITake();
        gone = true;
        Push();
        Apply();
    }

    // torn off the roll: shows up at p and falls like any pickup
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
        if (sync != null) { sync.SetKinematic(false); sync.FlagDiscontinuity(); }
    }

    public bool Stowed() { return stowed; }

    public void _ItemNet()
    {
        Init();
        if (sync == null || sync.Mine()) return;
        gone = sync.s0 != 0; stowed = sync.s1 != 0;
        ShowStowed(); if (gone) Apply();
    }
    public void _ItemOwner() { }
    void Push()
    {
        Init();
        if (sync == null || !sync.Mine()) return;
        sync.s0 = gone ? 1 : 0; sync.s1 = stowed ? 1 : 0;
        sync.Send();
    }

    void ShowStowed()
    {
        if (gone || shownStowed == stowed) return;
        shownStowed = stowed;
        mesh.SetActive(!stowed);
        if (col != null) col.enabled = !stowed;
        if (pickup != null) pickup.pickupable = !stowed;
    }

    void Apply()
    {
        if (applied) return;
        applied = true;
        mesh.SetActive(false);
        if (col != null) col.enabled = false;
        if (pickup != null) { pickup.Drop(); pickup.pickupable = false; }
        if (sync != null && IOwn()) sync.SetKinematic(true);
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb != null)
        {
            if (!rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            rb.isKinematic = true;
        }
    }
}
