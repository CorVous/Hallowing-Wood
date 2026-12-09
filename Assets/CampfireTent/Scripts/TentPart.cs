using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// One hands-on part of the tent: the bag, a pole, a stake, the mallet, the lantern (these carry a VRCObjectSync), or
// one of the local grab points drawn by the tent itself: the roll handle, the corner handle, the door zip (no rain fly,
// fly tabs or pole-end handles since Cor's 12-02 round 6 notes #9 and #11). A part only reports grabs, drops and the Use key to the TentManager, which keeps all the
// rules and all the synced state in one place.
// While held, its solid colliders turn into triggers so it passes through the ground and everything else (Cor 12-02
// VR note #6: "Tent poles should go through the ground until let go (along with any grabbable)"); let go, a free part
// that ended up below the ground is lifted back onto it first, then it is solid again. The tent kit keeps this here,
// not in HeldGhost (CampsiteInteract leaves tent parts alone).
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class TentPart : UdonSharpBehaviour
{
    public TentManager tent;
    public int kind;                      // 0 bag, 1 roll pull tab, 2 corner handle, 3 pole, 4 stake, 5 mallet, 8 zip, 9 lantern (6 fly, 7 fly tab, 10 pole end: gone)
    public int index;                     // which pole, stake or tab
    public GameObject[] looks;            // alternative meshes (pole: folded, straight)
    public Transform head;                // mallet: the striking face
    public GameObject glow;               // grab points: a soft glow shell the TentManager shows while a hand is near

    [HideInInspector] public VRCPickup pickup;
    [HideInInspector] public ItemSync sync;
    [HideInInspector] public Rigidbody rb;
    Collider col;
    Collider[] solid;                     // the part's own non-trigger colliders (made triggers while held)
    int shownLook = -2; bool shownHidden, glowShown;
    bool ready;

    // the bag (kind 0) wakes and rests its tent (r30): the pool turns it on and off on every client, so the kit follows
    // it locally. Start covers a first activation whose OnEnable came before the program was ready.
    void Start()
    {
        Init();
        if (kind == 0 && tent != null && gameObject.activeInHierarchy) tent._BagOn();
    }

    void OnEnable() { if (kind == 0 && tent != null) tent._BagOn(); }
    void OnDisable() { if (kind == 0 && tent != null) tent._BagOff(); }

    public void Init()
    {
        if (ready) return;
        ready = true;
        pickup = (VRCPickup)GetComponent(typeof(VRCPickup));
        sync = GetComponent<ItemSync>();
        rb = GetComponent<Rigidbody>();
        col = GetComponent<Collider>();
        // solid colliders: boxes, capsules, spheres (a non-convex mesh collider cannot be a trigger; the kit has none)
        BoxCollider[] bs = GetComponentsInChildren<BoxCollider>(true);
        CapsuleCollider[] cs = GetComponentsInChildren<CapsuleCollider>(true);
        SphereCollider[] ss = GetComponentsInChildren<SphereCollider>(true);
        int n = 0;
        for (int i = 0; i < bs.Length; i++) if (!bs[i].isTrigger) n++;
        for (int i = 0; i < cs.Length; i++) if (!cs[i].isTrigger) n++;
        for (int i = 0; i < ss.Length; i++) if (!ss[i].isTrigger) n++;
        solid = new Collider[n]; n = 0;
        for (int i = 0; i < bs.Length; i++) if (!bs[i].isTrigger) { solid[n] = bs[i]; n++; }
        for (int i = 0; i < cs.Length; i++) if (!cs[i].isTrigger) { solid[n] = cs[i]; n++; }
        for (int i = 0; i < ss.Length; i++) if (!ss[i].isTrigger) { solid[n] = ss[i]; n++; }
        if (glow != null) glow.SetActive(false);
    }

    void Ghost(bool on)
    {
        if (!ready) Init();
        for (int i = 0; i < solid.Length; i++) if (solid[i] != null) solid[i].isTrigger = on;
    }

    // a free part let go partly under the ground: lift it so its lowest box corner sits on the ground (terrain). Box
    // corners against the ground under each corner, so a pole lying along a slope is not lifted.
    void PopUp()
    {
        if (sync == null || rb == null || tent == null) return;
        BoxCollider b = GetComponent<BoxCollider>();
        if (b == null) return;
        Vector3 c = b.center, h = b.size * 0.5f;
        float lift = 0f;
        for (int k = 0; k < 8; k++)
        {
            Vector3 q = transform.TransformPoint(c + new Vector3((k & 1) == 0 ? -h.x : h.x, (k & 2) == 0 ? -h.y : h.y, (k & 4) == 0 ? -h.z : h.z));
            RaycastHit hit;
            if (!Physics.Raycast(new Vector3(q.x, q.y + 3f, q.z), Vector3.down, out hit, 8f, tent.groundMask, QueryTriggerInteraction.Ignore)) continue;
            lift = Mathf.Max(lift, hit.point.y - q.y);
        }
        if (lift < 0.003f) return;
        Vector3 up = Vector3.up * (lift + 0.01f);
        rb.position = rb.position + up;
        transform.position = transform.position + up;
        Debug.Log("[Tent] " + gameObject.name + " let go " + lift.ToString("F2") + " m under the ground: lifted onto it");
    }

    // the glow shell (grab points): on while a hand is near and the part shows
    public void Glow(bool on)
    {
        if (glow == null) return;
        if (shownHidden || Held()) on = false;
        if (on == glowShown) return;
        glowShown = on;
        glow.SetActive(on);
    }

    public bool Mine() { if (!ready) Init(); return pickup != null && pickup.IsHeld && pickup.currentPlayer == Networking.LocalPlayer; }
    public bool Held() { if (!ready) Init(); return pickup != null && pickup.IsHeld; }

    public void Haptic(float seconds, float strength)
    {
        if (!Mine()) return;
        Networking.LocalPlayer.PlayHapticEventInHand(pickup.currentHand, seconds, strength, 70f);
    }

    public void Take() { if (!ready) Init(); if (sync != null) sync.TakeOwn(); else if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }

    // this client drives it (ItemSync's driver, or VRChat ownership for a part without one)
    public bool Owns() { if (!ready) Init(); return sync != null ? sync.Mine() : Networking.IsOwner(gameObject); }

    public void Kinematic(bool on)
    {
        if (!ready) Init();
        Take();
        if (rb != null) rb.isKinematic = on;
        if (sync != null) sync.SetKinematic(on);
    }

    public void Place(Vector3 p, Quaternion r)
    {
        if (!ready) Init();   // r27: the shack's tents place parts that may not have run Start yet
        Take();
        if (rb != null)
        {
            if (!rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            rb.position = p; rb.rotation = r;
        }   // an interpolated body would otherwise snap back
        transform.SetPositionAndRotation(p, r);
        if (sync != null) sync.FlagDiscontinuity();
    }

    // which mesh shows; -1 shows none (hidden parts also stop being grabbable)
    public void Look(int n)
    {
        if (n == shownLook) return;
        shownLook = n;
        if (looks != null) for (int i = 0; i < looks.Length; i++) if (looks[i] != null) looks[i].SetActive(i == n);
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
        if (glow != null) glow.SetActive(false);
        glowShown = false;
        if (!hidden) shownLook = -2;
    }

    public override void OnPickup() { Take(); Ghost(true); Glow(false); tent.PartPickup(this); }
    public override void OnDrop() { PopUp(); Ghost(false); tent.PartDrop(this); }
    public override void OnPickupUseDown() { tent.PartUse(this); }
}
