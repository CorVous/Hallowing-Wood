using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

// Bucket: dip it in water to fill it with water; push it down into the ground to scoop it full of dirt (Cor 12-02 #8,
// about half a second of pushing, with a rumble and the dig sound; only an empty or part-dirt bucket takes dirt, and a
// bucket with dirt in it doesn't take water: they don't mix); or shovel dirt into it. Tip it over to pour. Water knocks a fire down and
// leaves the wood; dirt smothers faster and also kills the coals. Desktop: hold Use to pour.
// Looks (Cor 12-03 "make the bucket water and dirt look better", wired by R6Cart): water is a see-through rippling
// surface (Campsite/Bucket Water) that stays level in the world, sloshes a little when the bucket is swung and is clipped
// to the bucket's inside (a tapered cylinder, handed to the shader each frame); dirt is a lumpy soil mound (Poly Haven
// farm_soil) that rises with the fill and fits the taper. Pouring streams water drops or soil crumbs from the low side of
// the rim. Without `dirtMound` (not patched yet) the old tinted disc shows both.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class FireBucket : UdonSharpBehaviour
{

    // 12-06 ItemSync (Cor: one item sync script, a type script for the rest): driver checks go through the item's ItemSync
    ItemSync isync; bool isyncSought;
    ItemSync ISync() { if (!isyncSought) { isyncSought = true; isync = GetComponent<ItemSync>(); } return isync; }
    bool IOwn() { ItemSync s = ISync(); return s != null ? s.Mine() : Networking.IsOwner(gameObject); }
    void ITake() { ItemSync s = ISync(); if (s != null) s.TakeOwn(); else if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }
    public FireManager manager;
    public Transform contents;            // the water surface (a disc inside the bucket that rises with the fill)
    public Renderer contentsRend;
    public ParticleSystem pourFx;         // the water stream
    public float height = 0.26f, pourSeconds = 1.5f, waterPower = 70f, dirtPower = 90f;
    public float scoopSeconds = 0.5f, scoopDepth = 0.03f;   // pushing the bucket this far below the ground fills it with dirt in this long
    [Header("Looks")]
    public Transform dirtMound;           // the soil mound, shown for dirt (`contents` then shows only water)
    public ParticleSystem pourDirtFx;     // soil crumbs
    public float floorY = 0.025f, innerBottom = 0.128f, innerTop = 0.146f;   // the inside, bucket space: floor height, radius at the floor and at the rim
    public float moundHeight = 0.045f;
    public float sloshHz = 1.6f, sloshDamping = 0.18f, sloshMax = 0.35f;     // the water's wobble: frequency, damping ratio, most tilt (rise over run)
    // synced through ItemSync (12-06): s0 content, s1 pouring, f0 amount (Push: on a change, the amount at most 4 times a second)
    public int content;      // 0 empty, 1 water, 2 dirt
    public float amount;
    bool pouring;
    float pushedAt;
    public void _ItemNet() { ItemSync s = ISync(); if (s == null || s.Mine()) return; content = s.s0; pouring = s.s1 != 0; amount = s.f0; }
    public void _ItemOwner() { }
    void Push()
    {
        ItemSync s = ISync(); if (s == null) return;
        int po = pouring ? 1 : 0;
        float d = Mathf.Abs(s.f0 - amount);
        if (s.s0 == content && s.s1 == po && d == 0f) return;
        if (s.s0 == content && s.s1 == po && d < 0.15f && Time.time - pushedAt < 0.25f) return;
        if (!s.Mine()) return;
        s.s0 = content; s.s1 = po; s.f0 = amount; pushedAt = Time.time; s.Send();
    }
    VRCPickup pickup; bool useHeld; float pending, sendT; MaterialPropertyBlock mpb; int shownContent = -1;
    bool scooping; float buzzT; Vector3 groundHit;
    int shownKind; bool wasWater; Vector3 lastPos, lastVel, slosh, sloshVel;

    void Start()
    {
        pickup = (VRCPickup)GetComponent(typeof(VRCPickup)); mpb = new MaterialPropertyBlock();
    }

    bool Mine() { return pickup != null && pickup.IsHeld && pickup.currentPlayer == Networking.LocalPlayer; }

    public Vector3 Rim() { return transform.position + transform.up * height; }

    public override void OnPickup() { ITake(); }
    public override void OnPickupUseDown() { useHeld = true; }
    public override void OnPickupUseUp() { useHeld = false; }
    public override void OnDrop() { useHeld = false; if (IOwn()) pouring = false; }

    public void AddDirt(float a)
    {
        if (content == 1 && amount > 0.05f) return;
        if (pickup != null && pickup.IsHeld && !Mine())
        {
            SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(NetAddDirt));
            return;
        }
        ITake();
        content = 2; amount = Mathf.Min(1f, amount + a);
        Debug.Log("[Fire] bucket dirt " + amount.ToString("F2"));
    }

    // a shovel load tipped into a bucket someone else holds: their client (the owner) adds it, so their hold and sync stay
    // theirs (no leading underscore: VRChat refuses network events on _-named methods)
    public void NetAddDirt()
    {
        if (!IOwn() || (content == 1 && amount > 0.05f)) return;
        content = 2; amount = Mathf.Min(1f, amount + 0.34f);
    }

    void Update()
    {
        Push();
        Looks(Time.deltaTime);
        if (!Mine())
        {
            if (pouring && IOwn()) pouring = false;
            return;
        }
        float dt = Time.deltaTime;
        // fill with water by dipping the bucket into a water source
        if (content != 2 || amount < 0.02f)
        {
            if (amount < 1f && manager.InWater(transform.position)) { content = 1; amount = 1f; Networking.LocalPlayer.PlayHapticEventInHand(pickup.currentHand, 0.15f, 0.5f, 80f); Debug.Log("[Fire] bucket filled with water"); }
        }
        Scoop(dt);
        bool tip = useHeld || Vector3.Dot(transform.up, Vector3.up) < 0.2f;
        pouring = tip && amount > 0.01f;
        if (!pouring) { Flush(); return; }
        float used = Mathf.Min(amount, dt / pourSeconds);
        amount -= used;
        pending += used * (content == 2 ? dirtPower : waterPower);
        sendT += dt;
        if (sendT >= 0.25f || amount <= 0.01f) Flush();
        if (amount <= 0.01f) { amount = 0f; content = 0; pouring = false; }
    }

    // ---- looks (every client) ------------------------------------------------------------------------------------
    void Looks(float dt)
    {
        bool has = amount > 0.01f;
        if (dirtMound == null)
        {
            // not patched yet: the old tinted disc for both
            if (contents.gameObject.activeSelf != has) contents.gameObject.SetActive(has);
            if (has)
            {
                contents.localPosition = new Vector3(0f, 0.02f + amount * (height - 0.05f), 0f);
                if (shownContent != content)
                {
                    shownContent = content;
                    mpb.SetColor("_Color", content == 1 ? new Color(0.25f, 0.4f, 0.55f) : new Color(0.25f, 0.17f, 0.1f));
                    contentsRend.SetPropertyBlock(mpb);
                }
            }
            Pour(pouring ? 1 : 0);
            return;
        }
        bool water = has && content == 1, dirt = has && content == 2;
        if (contents.gameObject.activeSelf != water) contents.gameObject.SetActive(water);
        if (dirtMound.gameObject.activeSelf != dirt) dirtMound.gameObject.SetActive(dirt);
        float level = floorY + amount * (height - 0.04f - floorY);
        if (water) Water(level, dt);
        wasWater = water;
        if (dirt)
        {
            float r = Mathf.Lerp(innerBottom, innerTop, Mathf.Clamp01((level - floorY) / Mathf.Max(0.01f, height - floorY)));
            dirtMound.localPosition = new Vector3(0f, level - moundHeight * 0.4f, 0f);
            dirtMound.localScale = new Vector3(r * 1.96f, moundHeight, r * 1.96f);
        }
        Pour(pouring ? (content == 2 && pourDirtFx != null ? 2 : 1) : 0);
    }

    // the water: level in the world (plus the slosh), through the fill point on the bucket's axis, clipped to the inside
    void Water(float level, float dt)
    {
        Vector3 pos = transform.position;
        if (!wasWater || dt < 0.0001f) { lastPos = pos; lastVel = Vector3.zero; slosh = Vector3.zero; sloshVel = Vector3.zero; }
        else
        {
            Vector3 vel = (pos - lastPos) / dt;
            Vector3 acc = Vector3.ClampMagnitude((vel - lastVel) / dt, 30f);
            lastVel = vel; lastPos = pos;
            // swung one way, the surface leans as if gravity tipped the other way: normal = up + a / g, reached by a damped spring
            Vector3 target = new Vector3(acc.x, 0f, acc.z) / 9.81f;
            float w = 6.2832f * sloshHz;
            sloshVel += ((target - slosh) * (w * w) - sloshVel * (2f * sloshDamping * w)) * dt;
            slosh = Vector3.ClampMagnitude(slosh + sloshVel * dt, sloshMax);
        }
        contents.SetPositionAndRotation(transform.TransformPoint(new Vector3(0f, level, 0f)), Quaternion.FromToRotation(Vector3.up, (Vector3.up + slosh).normalized));
        float sc = transform.lossyScale.x;
        Vector3 b = transform.TransformPoint(new Vector3(0f, floorY, 0f)), ax = transform.up;
        mpb.SetVector("_BucketBase", new Vector4(b.x, b.y, b.z, innerBottom * sc));
        mpb.SetVector("_BucketAxis", new Vector4(ax.x, ax.y, ax.z, innerTop * sc));
        mpb.SetFloat("_BucketLen", (height - floorY) * sc);
        contentsRend.SetPropertyBlock(mpb);
    }

    // 0 none, 1 water, 2 dirt: start/stop the matching stream and keep it at the low side of the rim
    void Pour(int kind)
    {
        if (kind != shownKind)
        {
            if (shownKind == 1 && pourFx != null) pourFx.Stop();
            if (shownKind == 2 && pourDirtFx != null) pourDirtFx.Stop();
            if (kind == 1 && pourFx != null) pourFx.Play();
            if (kind == 2 && pourDirtFx != null) pourDirtFx.Play();
            shownKind = kind;
        }
        if (kind == 0 || dirtMound == null) return;
        ParticleSystem fx = kind == 2 ? pourDirtFx : pourFx;
        if (fx == null) return;
        Vector3 low = Vector3.ProjectOnPlane(Vector3.down, transform.up);
        if (low.sqrMagnitude < 0.01f) low = Vector3.ProjectOnPlane(transform.forward, Vector3.up);   // desktop: held upright, poured forward
        low = low.sqrMagnitude > 1e-6f ? low.normalized : Vector3.forward;
        fx.transform.SetPositionAndRotation(Rim() + low * (innerTop * transform.lossyScale.x), Quaternion.LookRotation((low + Vector3.down * 0.3f).normalized));
    }

    // scoop dirt: the bucket's bottom (or its rim, when it's pushed in sideways) below the ground under it, away from
    // fires and water, upright enough not to be pouring
    void Scoop(float dt)
    {
        bool can = (content != 1 || amount < 0.02f) && amount < 1f && Vector3.Dot(transform.up, Vector3.up) > 0.2f && !manager.InWater(transform.position);
        bool inGround = can && (Below(transform.position) || Below(Rim())) && manager.FireNear(groundHit, 0.8f) == null;
        Vector3 ground = groundHit;
        if (!inGround) { if (scooping) { scooping = false; Debug.Log("[Fire] bucket dirt " + amount.ToString("F2")); } return; }
        if (!scooping)
        {
            scooping = true; buzzT = 0f;
            manager.Sfx(FireManager.SfxDig, ground, 0.8f);
            manager.DirtPuff(ground);
        }
        content = 2;
        amount = Mathf.Min(1f, amount + dt / scoopSeconds);
        buzzT -= dt;
        if (buzzT <= 0f) { buzzT = 0.12f; Networking.LocalPlayer.PlayHapticEventInHand(pickup.currentHand, 0.1f, 0.6f, 60f); }
        if (amount >= 1f)
        {
            scooping = false;
            Networking.LocalPlayer.PlayHapticEventInHand(pickup.currentHand, 0.2f, 0.9f, 60f);
            manager.DirtPuff(ground);
            Debug.Log("[Fire] bucket scooped full of dirt");
        }
    }

    // p pushed at least scoopDepth below the ground (terrain or anything in the cover mask) right under it
    bool Below(Vector3 p)   // sets groundHit (U# has no ref/out parameters)
    {
        RaycastHit hit;
        if (!Physics.Raycast(p + Vector3.up * 0.6f, Vector3.down, out hit, 1.2f, manager.coverMask, QueryTriggerInteraction.Ignore)) return false;
        if (p.y > hit.point.y - scoopDepth) return false;
        groundHit = hit.point; return true;
    }

    void Flush()
    {
        sendT = 0f;
        if (pending <= 0f) return;
        Vector3 p = Rim();
        RaycastHit hit;
        if (Physics.Raycast(p, Vector3.down, out hit, 3f, manager.coverMask, QueryTriggerInteraction.Ignore)) p = hit.point;
        Campfire f = manager.FireNear(p, 1.1f);
        if (f != null) f.Douse(pending, content == 2);
        pending = 0f;
    }
}
