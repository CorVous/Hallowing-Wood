using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// r36 (Cor 12-04: "marshmallow bags that dispense marshmallows that you stick onto any stick, and even the fire ones, and
// be able to roast them on the fire"). One marshmallow: a small synced pickup from MallowKit's shared set (40). It is
// never switched off: a marshmallow not in play (`alive` false) is hidden, parked, kinematic, not pickupable, and sends
// nothing (no Update at all; MallowKit does every timed look). Manual sync, sent only when something changes:
//  alive   in play or not (eaten, gone stale, or its stick took it into nowhere)
//  tip     -1 loose; else stuck on MallowKit.tips[tip] (stick = tip / 2): every client places it from that stick's own
//          pose (lPos / lRot in the stick's space), so it rides the stick however the stick itself is synced (a forest
//          WoodPiece at 4 Hz, a roasting stick by VRCObjectSync). It is never parented to the stick: WoodPiece.ApplyActive
//          switches a stick's children off, and a child collider would join the stick's rigidbody.
//  sPos/sRot   the loose pose (owner's, written as it is sent)
//  roast   0 white .. 0.35 golden .. 0.7 brown .. 1 burnt; the owner adds to it from CookKitchen.HeatAt at its own position
//  flaming on fire for a moment (left in the hot middle, or nearly burnt in any heat); ends burnt
//  hover   just out of the bag: floats at the bag's mouth (kinematic everywhere) until grabbed or MallowKit.hoverSeconds
//  sHeld   someone holds it (so another client's bag doesn't take it back)
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class Marshmallow : UdonSharpBehaviour
{
    public MallowKit kit;
    public Renderer body;            // tinted by roast (_Color)
    public Transform puff;           // scaled up a little as it toasts (the body's transform)
    public GameObject flame;         // shown while flaming (may be null)
    public Collider col;

    [UdonSynced] public bool alive;
    [UdonSynced] public int tip = -1;
    [UdonSynced] public Vector3 lPos;
    [UdonSynced] public Quaternion lRot = Quaternion.identity;
    [UdonSynced] public Vector3 sPos;
    [UdonSynced] public Quaternion sRot = Quaternion.identity;
    [UdonSynced] public float roast;
    [UdonSynced] public bool flaming;
    [UdonSynced] public bool hover;
    [UdonSynced] public bool sHeld;
    // r10 (Cor 12-05: held items must follow other players' hands): which of the owner's hands holds it (0 left,
    // 1 right, -1 none) and its pose in that hand bone (lPos / lRot, free while it is off a stick). Others put it on
    // that bone every frame (MallowKit's follow loop, through Slide).
    [UdonSynced] public sbyte ride = -1;
    [UdonSynced] public bool ate;    // gone because someone ate it (others hear the bite), not because it went stale

    // owner-local bookkeeping (MallowKit reads and writes these)
    [HideInInspector] public bool held;          // held by the local player
    [HideInInspector] public float looseSince, hoverUntil, flameUntil, hotT, restAt;
    [HideInInspector] public Vector3 lastStick, sentPos;
    [HideInInspector] public float pulledAt = -99f;    // pulled off a stick: not put straight back on it

    Rigidbody rb; VRC_Pickup pk; MaterialPropertyBlock mpb;
    bool ready, shownAlive, shownFlame; float shownRoast = -1f; int shownStage = -1; int shownTip = -2;
    Vector3 puffScale = Vector3.one;

    void Init()
    {
        if (ready) return;
        ready = true;
        rb = GetComponent<Rigidbody>();
        pk = (VRC_Pickup)GetComponent(typeof(VRC_Pickup));
        mpb = new MaterialPropertyBlock();
        if (puff != null) puffScale = puff.localScale;
        if (sRot.x == 0f && sRot.y == 0f && sRot.z == 0f && sRot.w == 0f) sRot = Quaternion.identity;
        if (lRot.x == 0f && lRot.y == 0f && lRot.z == 0f && lRot.w == 0f) lRot = Quaternion.identity;
        shownAlive = !alive;
    }

    void Start() { Init(); Apply(); Place(true); }

    public bool Owner() { return Networking.IsOwner(gameObject); }
    public VRC_Pickup Pickup() { Init(); return pk; }
    public Rigidbody Body() { Init(); return rb; }

    public void Send()
    {
        if (!Owner()) return;
        RequestSerialization();
    }

    public override void OnPreSerialization()
    {
        if (tip < 0 && alive) { sPos = transform.position; sRot = transform.rotation; sentPos = sPos; }
    }

    public override void OnDeserialization()
    {
        Init();
        bool wasAlive = shownAlive;
        Vector3 was = transform.position;
        Apply();
        if (wasAlive && !alive && ate && kit != null) kit.PlayEat(was);
        if (!alive) return;
        if (!wasAlive || tip >= 0) Place(!wasAlive);
        if (kit != null) kit.Wake(0.6f);
    }

    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        Init();
        if (!Owner()) { held = false; if (rb != null) rb.isKinematic = true; return; }
        looseSince = Time.time; hotT = 0f; flameUntil = Time.time + 1f; restAt = 0f;
        if (hover) hoverUntil = Time.time + 5f;
    }

    // ---- looks --------------------------------------------------------------------------------------------------------
    public int Stage() { return roast < 0.2f ? 0 : (roast < 0.5f ? 1 : (roast < 0.85f ? 2 : 3)); }

    public void Apply()
    {
        Init();
        if (alive != shownAlive)
        {
            shownAlive = alive;
            if (body != null) body.enabled = alive;
            if (col != null) col.enabled = alive;
            if (pk != null) { if (!alive && pk.IsHeld) pk.Drop(); pk.pickupable = alive; }
            if (!alive)
            {
                if (rb != null) { if (!rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; } rb.isKinematic = true; }
                if (kit != null && kit.park != null) transform.SetPositionAndRotation(kit.park.position, kit.park.rotation);
                shownTip = -2;
            }
        }
        bool fl = alive && flaming;
        if (fl != shownFlame)
        {
            shownFlame = fl;
            if (flame != null) flame.SetActive(fl);
            if (fl && kit != null) kit.Ignited(transform.position);
        }
        if (!alive) return;
        if (tip != shownTip)
        {
            shownTip = tip;
            if (col != null) col.isTrigger = tip >= 0 || hover;   // riding a stick: no push against the stick's own collider
            if (rb != null && (tip >= 0 || hover || !Owner()))
            {
                if (!rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
                rb.isKinematic = true;
            }
        }
        if (col != null) { bool trig = tip >= 0 || hover; if (col.isTrigger != trig) col.isTrigger = trig; }
        if (Mathf.Abs(roast - shownRoast) > 0.004f)
        {
            shownRoast = roast;
            if (body != null) { body.GetPropertyBlock(mpb); mpb.SetColor("_Color", RoastColor(roast)); body.SetPropertyBlock(mpb); }
            if (puff != null) puff.localScale = puffScale * (1f + 0.12f * Mathf.Clamp01(roast / 0.5f) - 0.08f * Mathf.Clamp01((roast - 0.85f) / 0.15f));
        }
        int st = Stage();
        if (st != shownStage)
        {
            shownStage = st;
            if (pk != null)
            {
                if (st == 0) pk.InteractionText = "Marshmallow";
                else if (st == 1) pk.InteractionText = "Golden marshmallow";
                else if (st == 2) pk.InteractionText = "Toasty marshmallow";
                else pk.InteractionText = "Burnt marshmallow";
            }
        }
    }

    Color RoastColor(float r)
    {
        Color white = new Color(0.97f, 0.95f, 0.91f), golden = new Color(0.93f, 0.73f, 0.40f);
        Color brown = new Color(0.52f, 0.30f, 0.13f), black = new Color(0.07f, 0.06f, 0.05f);
        if (r < 0.35f) return Color.Lerp(white, golden, r / 0.35f);
        if (r < 0.7f) return Color.Lerp(golden, brown, (r - 0.35f) / 0.35f);
        return Color.Lerp(brown, black, Mathf.Clamp01((r - 0.7f) / 0.3f));
    }

    // ---- where it is ----------------------------------------------------------------------------------------------------
    // stuck: on its stick (every client, every frame MallowKit is awake); loose: a non-owner snaps (first) or slides to sPos
    public void Place(bool snap)
    {
        if (!alive) return;
        if (tip >= 0)
        {
            Transform s = kit != null ? kit.StickOfTip(tip) : null;
            if (s != null) transform.SetPositionAndRotation(s.TransformPoint(lPos), s.rotation * lRot);
            return;
        }
        if (Owner()) return;   // the owner's loose one is where its physics / the hand put it
        if (snap) transform.SetPositionAndRotation(sPos, sRot);
    }

    // a non-owner's loose copy: one step toward the owner's pose; false once it is there
    public bool Slide(float dt)
    {
        if (!alive || tip >= 0 || Owner()) return false;
        if (ride >= 0 && sHeld)
        {
            if (HandPose(Networking.GetOwner(gameObject), ride)) transform.SetPositionAndRotation(hp + hr * lPos, hr * lRot);
            return true;
        }
        Vector3 p = transform.position;
        if ((p - sPos).sqrMagnitude < 0.0000004f) { if (p != sPos) transform.SetPositionAndRotation(sPos, sRot); return false; }
        float k = Mathf.Clamp01(14f * dt);
        transform.SetPositionAndRotation(Vector3.Lerp(p, sPos, k), Quaternion.Slerp(transform.rotation, sRot, k));
        return true;
    }

    // ---- the owner's changes (MallowKit takes ownership first) ---------------------------------------------------------
    public void Spawn(Vector3 p, Quaternion q, bool floating)
    {
        Init();
        alive = true; tip = -1; roast = 0f; flaming = false; hover = floating; sHeld = false; ate = false; ride = -1;
        held = false; hotT = 0f; looseSince = Time.time; hoverUntil = Time.time + (kit != null ? kit.hoverSeconds : 30f); restAt = 0f;
        transform.SetPositionAndRotation(p, q);
        if (rb != null)
        {
            rb.position = p; rb.rotation = q;
            if (!rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            rb.isKinematic = floating;
            if (!floating) { rb.useGravity = true; rb.WakeUp(); }
        }
        shownTip = -2;
        Apply(); Send();
    }

    public void Despawn(bool eaten)
    {
        Init();

        if (pk != null && pk.IsHeld) pk.Drop();
        ate = eaten; alive = false; tip = -1; flaming = false; hover = false; sHeld = false; held = false; ride = -1;
        Apply(); Send();
    }

    public void StickTo(int t, Vector3 lp, Quaternion lr)
    {
        Init();
        tip = t; ride = -1; lPos = lp; lRot = lr; hover = false; restAt = 0f;
        if (rb != null) { if (!rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; } rb.isKinematic = true; }
        if (pk != null && pk.IsHeld) pk.Drop();   // out of the hand: it rides the stick now (OnDrop sees tip >= 0)
        held = false; sHeld = false;
        shownTip = -2;
        Apply(); Place(true); Send();
    }

    // off its stick (the stick burnt away, was split, went back to its pool): it falls from where it is
    public void Unstick()
    {
        Init();
        tip = -1; hover = false; looseSince = Time.time; restAt = 0f;
        if (rb != null && !held) { rb.isKinematic = false; rb.useGravity = true; rb.WakeUp(); }
        shownTip = -2;
        Apply(); Send();
    }

    // ---- pickup -----------------------------------------------------------------------------------------------------------
    public override void OnPickup()
    {
        Init();
        if (!Owner()) Networking.SetOwner(Networking.LocalPlayer, gameObject);
        held = true; sHeld = true; hover = false;
        if (tip >= 0) { tip = -1; pulledAt = Time.time; }   // pulled off its stick
        ride = -1;
        SendCustomEventDelayedFrames(nameof(_CaptureRide), 2);
        shownTip = -2; hotT = 0f;
        Apply(); Send();
        if (kit != null) kit.Wake(0.5f);
    }

    // r10: the owner notes its pose in the holding hand once (others then follow that hand)
    public void _CaptureRide()
    {
        if (!Owner() || !held || tip >= 0 || !alive || pk == null || !pk.IsHeld) return;
        sbyte h = pk.currentHand == VRC_Pickup.PickupHand.Left ? (sbyte)0 : (sbyte)1;
        if (!HandPose(Networking.LocalPlayer, h)) return;
        Quaternion inv = Quaternion.Inverse(hr);
        lPos = inv * (transform.position - hp); lRot = inv * transform.rotation; ride = h;
        Send();
    }

    // the holder's hand: the avatar's hand bone, or the tracked hand when the avatar has none (pose in hp / hr)
    Vector3 hp; Quaternion hr = Quaternion.identity;
    bool HandPose(VRCPlayerApi p, sbyte hand)
    {
        if (!Utilities.IsValid(p)) return false;
        HumanBodyBones b = hand == 0 ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
        hp = p.GetBonePosition(b); hr = p.GetBoneRotation(b);
        if (hp == Vector3.zero)
        {
            VRCPlayerApi.TrackingData td = p.GetTrackingData(hand == 0 ? VRCPlayerApi.TrackingDataType.LeftHand : VRCPlayerApi.TrackingDataType.RightHand);
            hp = td.position; hr = td.rotation;
        }
        return true;
    }

    public override void OnDrop()
    {
        Init();
        held = false;
        if (!Owner()) { if (rb != null) rb.isKinematic = true; return; }
        sHeld = false; ride = -1;
        looseSince = Time.time; restAt = 0f;
        if (tip >= 0 || !alive) { Send(); return; }   // put onto a stick by MallowKit (it dropped it from the hand)
        if (rb != null) { rb.isKinematic = false; rb.useGravity = true; rb.WakeUp(); }
        Send();
    }

    public override void OnPickupUseDown()
    {
        if (kit != null) kit.Eat(this);
    }
}
