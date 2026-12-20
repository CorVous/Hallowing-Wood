using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;

// One piece of food. Its forms (whole, piece, diced...) are child roots; only the current one is shown. The owner cooks
// it and syncs (manual): form, cook, what it sits on (dish vesselIdx or bread slice baseIdx) and where, chops, sauce.
// Every client places food that sits on something from that thing's own pose. Attached food has a trigger collider so
// a falling dish never collides with its own contents.
// Sleeps when idle: per-frame work only while held, cooking, sliding, or for a second after a change (Wake); asleep it
// polls every ~0.5 s. Food on a dish or slice follows it only while that moved in the last half second (movedAt).
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class CookFood : UdonSharpBehaviour
{
    public CookKitchen kitchen;
    public string kind = "";     // potato, egg, breadslice... (an egg carton only takes "egg")
    public GameObject[] forms;
    public bool[] spreadForm;    // diced bits spread over a bowl, pan or plate; others pile where dropped
    public int[] knifeNext;      // form after the knife's chops, -1 for none
    public int[] handNext;       // form after a hand action (Use while held), -1 for none
    public float[] formHeight;
    public Vector3[] boxCenter;  // the pickup box per form (local), so a slice is not grabbed by the whole's box
    public Vector3[] boxSize;
    public Color rawColor = Color.white, cookedColor = Color.white;
    public float speed = 1f, coalChar = 1f;
    public bool cookShader;      // materials are Campsite/Cook Food: set _Cook instead of _Color
    public int chopsNeeded = 3;  // knife chops on the board per stage
    public bool isBase;          // a bread slice: food dropped on it stays on it
    public float spreadRadius = 0.035f;   // a base: how far diced bits on it spread out
    public string[] formNames;   // per form, the hover text; "" keeps the pickup's own
    public string[] cookWords;   // 4 words (raw, done, browned, burnt) put in front of the name as it cooks
    public float wilt;           // 0..1: the form shrinks and flattens this much when done

    [Header("Sauce")]
    public SauceBook sauceBook;  // the shared drizzle look
    public Transform sauceRoot;  // child holding the 3 drizzle renderers (not part of any form)
    public Vector4[] sauceTop;   // per form, in the form root's space: middle of its top (x, y, z); w: a bit's top over its origin
    public Vector3[] sauceSpan;  // per form: half length, half width of the top, its long axis (degrees about up, 0 = +X)

    [Header("Pieces")]
    public CookFood[] split;     // the other pieces of this whole (hidden until form 0 is cut or torn)
    public int splitForm = 1;    // the form this one takes then (its own piece)
    public Vector3[] splitOffset;// where each piece lands, in this food's local frame: [0] this one, [k + 1] split[k]
    public int spawnForm = 1;    // a piece: its form when it appears

    [UdonSynced] public int form;
    [UdonSynced] public float cook;
    [UdonSynced] public int vesselIdx = -1;
    [UdonSynced] public int baseIdx = -1;
    [UdonSynced] public Vector3 localPos;
    [UdonSynced] Quaternion localRot = Quaternion.identity;
    [UdonSynced] Vector3 syncPos;
    [UdonSynced] Quaternion syncRot = Quaternion.identity;
    [UdonSynced] public bool alive = true;
    [UdonSynced] public int chops;
    [UdonSynced] public long sauce;   // up to 3 drizzles, 21 bits each (SauceBook)
    // held: the owner's hand (0 left, 1 right, -1 none), pose in that hand bone in localPos / localRot; others follow it
    [UdonSynced] sbyte ride = -1;

    Renderer[] rends; MaterialPropertyBlock mpb;
    Transform[] pieces; Vector3[] home; int[] pieceForm;
    int shownForm = -1, laidVessel = -2, laidForm = -1, laidBase = -2; float shownCook = -1f;
    int labelForm = -1, labelStage = -1;
    bool held, shownAlive = true, shownTrigger;
    BoxCollider box; Rigidbody rb; VRCPickup pickup;
    float nextSend; Vector3 sentPos;
    bool noPile;   // pieces appearing from a cut lie where they fell, not stacked on their neighbours
    // sauce: what is drawn, and how the shown form is laid out (Layout)
    long shownSauce; int sauceForm = -1, sauceLay, sauceLayShown = -1, sauceMode; float sauceCook = -9f, sauceY, sauceRad;
    [HideInInspector] public Vector3 sC;   // the top frame SauceFrame works out (a bottle reads it)
    [HideInInspector] public float sHL, sHS, sYaw;

    // index in kitchen.foods, prefilled by an editor patch so a world load does not search for it
    public int kitchenIdx = -1;
    int myIdx = -2;
    // 12-19: reading another script's array of objects costs time for every element in it (Udon checks each one);
    // the kitchen's two arrays never change, so each food fetches them once
    CookVessel[] kVessels; CookFood[] kFoods;
    CookVessel[] KV() { if (kVessels == null) kVessels = kitchen.vessels; return kVessels; }
    CookFood[] KF() { if (kFoods == null) kFoods = kitchen.foods; return kFoods; }
    public int MyIdx()
    {
        if (myIdx != -2) return myIdx;
        if (kitchen == null) return -1;
        if (kitchenIdx >= 0 && kitchenIdx < KF().Length && KF()[kitchenIdx] == this) myIdx = kitchenIdx;
        else myIdx = kitchen.IndexOfFood(this);
        return myIdx;
    }
    void OnEnable() { if (kitchen != null) kitchen._FoodOn(MyIdx()); Wake(); }
    void OnDisable() { if (kitchen != null) kitchen._FoodOff(MyIdx()); }

    float wakeUntil, tNow;
    // No Update: ItemTickLate runs _Tick / _LateTick while awake, held, or riding something that moves; asleep it is
    // off and _Poll looks every ~0.5 s. A dead (hidden) piece costs nothing.
    [HideInInspector] public ItemTickLate tick;
    bool polling;
    void TickOn() { if (tick != null && !tick.enabled) tick.enabled = true; }
    void Poll()
    {
        if (polling) return;
        polling = true;
        SendCustomEventDelayedSeconds(nameof(_Poll), 0.4f + (MyIdx() % 11) * 0.02f);
    }
    bool Riding()
    {
        Sits();
        if (fvOk && tNow - fv.movedAt <= 0.5f) return true;
        if (fbOk && (tNow - fb.movedAt <= 0.5f || (fb.fvOk && tNow - fb.fv.movedAt <= 0.5f))) return true;
        return false;
    }
    public void _Poll()
    {
        polling = false;
        if (!alive || (tick != null && tick.enabled)) return;
        tNow = Time.time;
        if (held || tNow < wakeUntil || alive != shownAlive || Riding() || Stirred()) { Wake(); return; }
        Upkeep(); Visuals();
        Poll();
    }
    [HideInInspector] public float movedAt = -99f;   // last time this food's pose was set (riders on a slice follow while it moves)
    // what it sits on, looked up once per change of vesselIdx / baseIdx (not three array reads through the kitchen a frame)
    [HideInInspector] public CookVessel fv;
    [HideInInspector] public bool fvOk;
    CookFood fb; bool fbOk; int fvIdx = -9, fbIdx = -9;
    float hMul = 1f;   // HeatRate's char multiplier (U# has no out parameters)

    // run the full per-frame work for the next second
    public void Wake()
    {
        float t = Time.time + 1f;
        if (t > wakeUntil) wakeUntil = t;
        TickOn();
    }

    void Sits()
    {
        if (vesselIdx != fvIdx)
        {
            fvIdx = vesselIdx;
            fv = (kitchen != null && vesselIdx >= 0 && vesselIdx < KV().Length) ? KV()[vesselIdx] : null;
            fvOk = fv != null;
        }
        if (baseIdx != fbIdx)
        {
            fbIdx = baseIdx;
            fb = (kitchen != null && baseIdx >= 0 && baseIdx < KF().Length) ? KF()[baseIdx] : null;
            fbOk = fb != null;
        }
    }

    // asleep, every ~0.5 s: is there a reason to wake? (moved by something else, or near a lit fire)
    bool Stirred()
    {
        bool owner = Networking.IsOwner(gameObject);
        if (!Attached())
        {
            Vector3 p = transform.position;
            if (owner) { if ((p - sentPos).sqrMagnitude > 0.0004f) return true; }   // moved since last sent
            else if ((p - syncPos).sqrMagnitude > 0.000001f) return true;           // not where the owner put it
        }
        return owner && HeatRate() > 0f;
    }

    // asleep: the collider / kinematic upkeep _Tick does when not held (a no-op when nothing changed)
    void Upkeep()
    {
        bool trig = Attached();
        if (box != null && box.isTrigger != trig) box.isTrigger = trig;
        if (trig && rb != null && !rb.isKinematic) rb.isKinematic = true;
    }

    public override void OnDeserialization() { Wake(); }
    public override void OnOwnershipTransferred(VRCPlayerApi player) { Wake(); }

    // the owner's loose pose goes out as it is when sent (it is no longer copied every frame while asleep)
    public override void OnPreSerialization()
    {
        if (!Attached()) { syncPos = transform.position; syncRot = transform.rotation; }
    }

    void Start()
    {
        Renderer[] all = GetComponentsInChildren<Renderer>(true);
        if (sauceRoot == null) rends = all;
        else
        {
            // the drizzles have their own colour (SauceBook): not tinted by the cook colour
            int m = 0;
            for (int i = 0; i < all.Length; i++) if (all[i].transform.parent != sauceRoot) m++;
            rends = new Renderer[m]; m = 0;
            for (int i = 0; i < all.Length; i++) if (all[i].transform.parent != sauceRoot) { rends[m] = all[i]; m++; }
        }
        mpb = new MaterialPropertyBlock();
        box = GetComponent<BoxCollider>(); rb = GetComponent<Rigidbody>();
        pickup = (VRCPickup)GetComponent(typeof(VRCPickup));
        int n = 0;
        for (int f = 0; f < forms.Length; f++) n += forms[f].transform.childCount;
        pieces = new Transform[n]; home = new Vector3[n]; pieceForm = new int[n];
        int k = 0;
        for (int f = 0; f < forms.Length; f++)
        {
            Transform r = forms[f].transform;
            for (int c = 0; c < r.childCount; c++) { pieces[k] = r.GetChild(c); home[k] = pieces[k].localPosition; pieceForm[k] = f; k++; }
        }
        if (localRot.x == 0f && localRot.y == 0f && localRot.z == 0f && localRot.w == 0f) localRot = Quaternion.identity;
        syncPos = transform.position; syncRot = transform.rotation; sentPos = syncPos;
        shownAlive = !alive;   // the first _Tick applies it
        Wake();
    }

    public bool IsSpread() { return spreadForm[form]; }
    public float Height() { return formHeight[form]; }
    public bool Attached() { return vesselIdx >= 0 || baseIdx >= 0; }

    // where this food is right now, worked out from what it sits on (so a rider follows a base that sits in a dish in
    // the same frame, whatever order the behaviours run in)
    public Vector3 PosNow()
    {
        if (vesselIdx >= 0 && vesselIdx < KV().Length && KV()[vesselIdx] != null) return KV()[vesselIdx].transform.TransformPoint(localPos);
        return transform.position;
    }

    public Quaternion RotNow()
    {
        if (vesselIdx >= 0 && vesselIdx < KV().Length && KV()[vesselIdx] != null) return KV()[vesselIdx].transform.rotation * localRot;
        return transform.rotation;
    }

    public void _Tick()
    {
        if (alive != shownAlive) ShowAlive();
        if (!alive) { if (tick != null) tick.enabled = false; return; }
        float now = Time.time; tNow = now;
        if (!held && ride < 0 && now >= wakeUntil)
        {
            // asleep: riding a dish that moves keeps the frames for _LateTick; otherwise the ticks stop and _Poll looks
            if (Riding()) return;
            if (Stirred()) Wake();
            else { Upkeep(); Visuals(); if (tick != null) tick.enabled = false; Poll(); return; }
        }
        movedAt = now;   // awake: riders on this slice follow it
        bool owner = Networking.IsOwner(gameObject);
        if (!Attached())
        {
            if (owner)
            {
                syncPos = transform.position; syncRot = transform.rotation;
                // held, or moved by something else (physics, the ground watchdog): send the pose, ~10 times a second
                if (((held && ride < 0) || (!held && (syncPos - sentPos).sqrMagnitude > 0.0004f)) && Time.time >= nextSend) { nextSend = Time.time + 0.1f; sentPos = syncPos; RequestSerialization(); }
            }
            else if (ride < 0)
            {
                if (rb != null && !rb.isKinematic) rb.isKinematic = true;
                float k = Mathf.Clamp01(12f * Time.deltaTime);
                transform.SetPositionAndRotation(Vector3.Lerp(transform.position, syncPos, k), Quaternion.Slerp(transform.rotation, syncRot, k));
            }
        }
        if (!held)
        {
            bool trig = Attached();
            if (box != null && box.isTrigger != trig) box.isTrigger = trig;
            if (trig && rb != null && !rb.isKinematic) rb.isKinematic = true;
        }
        // cooking keeps it awake; off the heat it falls asleep within ~0.6 s
        if (owner && !held && Heat(Time.deltaTime)) { float t = now + 0.6f; if (t > wakeUntil) wakeUntil = t; }
        Visuals();
    }

    // after pickups and dishes have moved: follow the hand, fork or what it sits on (only while awake or that moved)
    public void _LateTick()
    {
        if (!alive) return;
        // on a fork: the owner keeps it on the tines; everyone else follows the owner's hand (ride)
        if (spearTip != null)
        {
            if (!Networking.IsOwner(gameObject)) { spearTip = null; }
            else
            {
                Quaternion tr = spearTip.rotation;
                transform.SetPositionAndRotation(spearTip.position + tr * spearPos, tr * spearRot);
                if (ride < 0 && HandPose(Networking.LocalPlayer, spearHand))
                {
                    Quaternion inv = Quaternion.Inverse(hr);
                    localPos = inv * (transform.position - hp); localRot = inv * transform.rotation; ride = spearHand;
                    RequestSerialization();
                }
                movedAt = tNow;
                return;
            }
        }
        if (held && Networking.IsOwner(gameObject))
        {
            if (ride < 0 && pickup != null && pickup.IsHeld)
            {
                sbyte h = pickup.currentHand == VRC_Pickup.PickupHand.Left ? (sbyte)0 : (sbyte)1;
                if (HandPose(Networking.LocalPlayer, h))
                {
                    Quaternion inv = Quaternion.Inverse(hr);
                    localPos = inv * (transform.position - hp); localRot = inv * transform.rotation; ride = h;
                    RequestSerialization();
                }
            }
            return;
        }
        if (ride >= 0 && !Networking.IsOwner(gameObject))
        {
            if (HandPose(Networking.GetOwner(gameObject), ride)) transform.SetPositionAndRotation(hp + hr * localPos, hr * localRot);
            movedAt = tNow;
            return;
        }
        Sits();
        if (fvOk)
        {
            if (!held && tNow >= wakeUntil && tNow - fv.movedAt > 0.5f) return;
            Transform v = fv.transform;
            transform.SetPositionAndRotation(v.TransformPoint(localPos), v.rotation * localRot);
            movedAt = tNow;
        }
        else if (fbOk)
        {
            if (!held && tNow >= wakeUntil && tNow - fb.movedAt > 0.5f && !(fb.fvOk && tNow - fb.fv.movedAt <= 0.5f)) return;
            Quaternion br = fb.RotNow();
            transform.SetPositionAndRotation(fb.PosNow() + br * localPos, br * localRot);
            movedAt = tNow;
        }
    }

    // the holder's hand: the avatar's hand bone, or the tracked hand when the avatar has none
    // (U# has no out parameters: the pose lands in hp / hr)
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

    void ShowAlive()
    {
        shownAlive = alive;
        if (box != null) box.enabled = alive;
        if (pickup != null) pickup.pickupable = alive;
        if (!alive) { for (int f = 0; f < forms.Length; f++) forms[f].SetActive(false); shownForm = -1; if (sauceBook != null) sauceBook.Hide(sauceRoot); shownSauce = -1; }
    }

    float CutMul() { return form == 0 ? 1f : (spreadForm[form] ? 2.4f : 1.6f); }

    // how fast it cooks where it is now (0: not cooking); hMul is the char multiplier once past done
    float HeatRate()
    {
        hMul = 1f;
        if (!kitchen.anyHeat) return 0f;
        float rate = 0f;
        if (vesselIdx >= 0)
        {
            CookVessel v = vesselIdx < KV().Length ? KV()[vesselIdx] : null;
            if (v != null && v.kind == 0) { rate = 0.075f * kitchen.HeatAt(v.transform.position); hMul = 0.7f; }
        }
        else if (baseIdx >= 0)
        {
            // on a slice of bread in the pan: a little less heat than the bread itself
            CookFood b = baseIdx < KF().Length ? KF()[baseIdx] : null;
            if (b != null && b.vesselIdx >= 0 && b.vesselIdx < KV().Length && KV()[b.vesselIdx] != null && KV()[b.vesselIdx].kind == 0) { rate = 0.045f * kitchen.HeatAt(b.transform.position); hMul = 0.6f; }
        }
        else if (kitchen.OnCoals(transform.position))
        {
            rate = 0.06f; hMul = coalChar;
        }
        return rate;
    }

    // true while it is cooking
    bool Heat(float dt)
    {
        float rate = HeatRate(), charMul = hMul;
        if (rate <= 0f) return false;
        float dc = rate * speed * CutMul() * dt;
        if (cook > 1f) dc *= charMul;
        float before = cook;
        cook = Mathf.Min(2.4f, cook + dc);
        // a cook step worth showing (others see it change in steps of 0.05)
        if (Mathf.Floor(cook * 20f) != Mathf.Floor(before * 20f)) RequestSerialization();
        return true;
    }

    // raw -> cooked -> browned -> charred (materials without the Cook Food shader)
    Color CookColor(float c)
    {
        if (c <= 1f) return Color.Lerp(rawColor, cookedColor, c);
        Color brown = Color.Lerp(cookedColor, new Color(0.48f, 0.29f, 0.13f), 0.45f);
        if (c <= 1.5f) return Color.Lerp(cookedColor, brown, (c - 1f) / 0.5f);
        return Color.Lerp(brown, new Color(0.1f, 0.08f, 0.07f), Mathf.Clamp01((c - 1.5f) / 0.8f));
    }

    void Visuals()
    {
        bool newForm = form != shownForm;
        if (newForm)
        {
            for (int f = 0; f < forms.Length; f++) forms[f].SetActive(f == form);
            shownForm = form;
            if (box != null && boxSize != null && form < boxSize.Length && boxSize[form].sqrMagnitude > 0f) { box.center = boxCenter[form]; box.size = boxSize[form]; }
        }
        if (vesselIdx != laidVessel || form != laidForm || baseIdx != laidBase) Layout();
        if (form != labelForm || CookStage() != labelStage) Label();
        if (newForm || Mathf.Abs(cook - shownCook) > 0.01f) Wilt();
        if (Mathf.Abs(cook - shownCook) > 0.01f)
        {
            if (cookShader)
            {
                for (int i = 0; i < rends.Length; i++) { rends[i].GetPropertyBlock(mpb); mpb.SetFloat("_Cook", cook); rends[i].SetPropertyBlock(mpb); }
            }
            else
            {
                Color c = CookColor(cook);
                for (int i = 0; i < rends.Length; i++) { rends[i].GetPropertyBlock(mpb); mpb.SetColor("_Color", c); rends[i].SetPropertyBlock(mpb); }
            }
            shownCook = cook;
        }
        if (sauceRoot != null && (sauce != shownSauce || (sauce != 0 && (form != sauceForm || sauceLay != sauceLayShown || Mathf.Abs(cook - sauceCook) > 0.04f)))) DrawSauce();
    }

    bool SpreadIn(int vi) { return vi >= 0 && vi < KV().Length && KV()[vi] != null && spreadForm[form] && KV()[vi].kind != 3; }

    bool SpreadOnBase() { return vesselIdx < 0 && baseIdx >= 0 && baseIdx < KF().Length && KF()[baseIdx] != null && spreadForm[form]; }

    // spread forms fan out over a bowl, pan, plate or bread slice (same pattern on every client, turned a little per
    // food so two foods' bits don't sit on each other); on the board or loose the pieces keep their cluster. The bits of
    // a spread form are all laid at the lowest one's height (no bit stacked on another).
    void Layout()
    {
        laidVessel = vesselIdx; laidForm = form; laidBase = baseIdx;
        bool inDish = SpreadIn(vesselIdx), onBread = !inDish && SpreadOnBase();
        float rad = inDish ? KV()[vesselIdx].innerRadius * 0.8f : (onBread ? KF()[baseIdx].spreadRadius : 0f);
        // in a dish the bits follow its floor (a bowl curves up) and sit on top of a rice ball, not over the whole dish
        CookVessel lv = inDish ? KV()[vesselIdx] : null;
        float mid = 0f;
        if (lv != null)
        {
            float rr = lv.RiceBallRadius();
            if (rr > 0f && !lv.Liquid()) rad = Mathf.Min(rad, rr * 0.75f);
            if (lv.kind == 1 && lv.floorProfile != null && lv.floorProfile.Length > 1) rad = Mathf.Min(rad, lv.innerRadius * 0.65f);   // the bowl's walls are steep further out
            mid = lv.SurfaceAt(0f);
        }
        int total = 0; float low = 999f;
        for (int k = 0; k < pieces.Length; k++) if (pieceForm[k] == form) { total++; low = Mathf.Min(low, home[k].y); }
        float turn = (inDish || onBread) ? (MyIdx() % 7) * 0.9f : 0f;
        bool flat = spreadForm[form];
        int i = 0;
        for (int k = 0; k < pieces.Length; k++)
        {
            if (pieceForm[k] != form) continue;
            if (inDish || onBread)
            {
                float a = i * 2.39996f + turn, r = rad * Mathf.Sqrt((i + 0.5f) / total);
                float yk = inDish ? Mathf.Min(low, 0.012f) + (lv != null ? lv.SurfaceAt(r) - mid : 0f) : low;
                pieces[k].localPosition = new Vector3(Mathf.Cos(a) * r, yk, Mathf.Sin(a) * r);
            }
            else pieces[k].localPosition = flat ? new Vector3(home[k].x, low, home[k].z) : home[k];
            i++;
        }
        // where a drizzle goes on this layout (1: spread over the dish or slice, 2: a flat cluster, 0: as built)
        sauceMode = (inDish || onBread) ? 1 : (flat ? 2 : 0);
        sauceY = inDish ? Mathf.Min(low, 0.012f) : low; sauceRad = rad; sauceLay++;
    }

    public bool TakesSauce() { return sauceBook != null && sauceRoot != null && alive && form >= 0 && form < forms.Length; }

    // the middle of the shown form's top, in world space (a bottle looks for it under its nozzle)
    public Vector3 SauceTopWorld() { SauceFrame(); return transform.TransformPoint(sC); }

    // how far from that middle (horizontally) the nozzle may be
    public float SauceReach() { SauceFrame(); return Mathf.Max(sHL * transform.lossyScale.x, 0.02f) + 0.015f; }

    // where the drizzles go on the shown form, in this food's own space: sC, sHL, sHS, sYaw
    public void SauceFrame()
    {
        int f = form;
        if (f < 0 || f >= forms.Length) f = 0;
        Vector4 t = (sauceTop != null && f < sauceTop.Length) ? sauceTop[f] : new Vector4(0f, (formHeight != null && f < formHeight.Length) ? formHeight[f] : 0.02f, 0f, 0.01f);
        Vector3 sp = (sauceSpan != null && f < sauceSpan.Length) ? sauceSpan[f] : new Vector3(0.025f, 0.018f, 0f);
        float hl = sp.x, hs = sp.y, yaw = sp.z;
        Vector3 c;
        if (sauceMode == 1) { c = new Vector3(0f, sauceY + t.w, 0f); hl = Mathf.Max(sauceRad * 0.85f, 0.015f); hs = hl; yaw = 0f; }
        else if (sauceMode == 2) c = new Vector3(t.x, sauceY + t.w, t.z);
        else c = new Vector3(t.x, t.y, t.z);
        Transform fr = forms[f].transform;
        float k = fr.lossyScale.x / Mathf.Max(0.0001f, transform.lossyScale.x);
        sC = transform.InverseTransformPoint(fr.TransformPoint(c));
        sHL = hl * k; sHS = hs * k; sYaw = yaw;
    }

    void DrawSauce()
    {
        shownSauce = sauce; sauceForm = form; sauceCook = cook; sauceLayShown = sauceLay;
        if (sauceBook == null || sauceRoot == null) return;
        if (sauce == 0 || !alive) { sauceBook.Hide(sauceRoot); return; }
        SauceFrame();
        sauceBook.Draw(sauceRoot, sauce, sC, sHL, sHS, sYaw, cook);
    }

    // a bottle's drizzle (sent to the owner): 21 bits, see SauceBook
    [NetworkCallable]
    public void NetSauce(int drizzle)
    {
        if (!Networking.IsOwner(gameObject) || !alive || sauceRoot == null || sauceBook == null) return;
        sauce = sauceBook.Add(sauce, drizzle);
        Wake();
        RequestSerialization();
        Debug.Log("[Cook] sauce " + (drizzle & 7) + " on " + name + " (" + sauceBook.Count(sauce) + ")");
    }

    int CookStage() { return cook < 0.75f ? 0 : (cook < 1.4f ? 1 : (cook < 1.9f ? 2 : 3)); }

    void Label()
    {
        labelForm = form; labelStage = CookStage();
        if (pickup == null || formNames == null || form >= formNames.Length) return;
        string n = formNames[form];
        if (n == null || n.Length == 0) return;
        if (cookWords != null && labelStage < cookWords.Length && cookWords[labelStage] != null && cookWords[labelStage].Length > 0)
            n = cookWords[labelStage] + n.Substring(0, 1).ToLower() + n.Substring(1);
        pickup.InteractionText = n;
    }

    void Wilt()
    {
        if (wilt <= 0f || form < 0 || form >= forms.Length) return;
        float w = Mathf.Clamp01(cook) * wilt;
        forms[form].transform.localScale = new Vector3(1f - 0.25f * w, 1f - w, 1f - 0.25f * w);
    }

    void Own() { if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }

    void Sync() { Wake(); if (Networking.IsOwner(gameObject)) { syncPos = transform.position; syncRot = transform.rotation; sentPos = syncPos; RequestSerialization(); } }

    public override void OnPickup()
    {
        Own(); held = true; falling = false; ride = -1;
        vesselIdx = -1; baseIdx = -1;
        Sync();
    }

    // let go: onto a bread slice or into a dish right there, or it falls and lands with normal physics; once it rests,
    // the owner syncs where it ended up
    public override void OnDrop()
    {
        held = false; Wake();
        if (ride >= 0 && Networking.IsOwner(gameObject)) { ride = -1; RequestSerialization(); }
        // taken out of our hand by someone else (they own it now): their client puts it down, not ours
        if (!Networking.IsOwner(gameObject)) { if (rb != null) rb.isKinematic = true; return; }
        if (Settle()) return;
        DropPhysics();
    }

    // onto a slice (not when this is a slice already carrying food: no sandwich on a sandwich), else into a dish
    bool Settle()
    {
        CookFood b = (isBase && kitchen.HasRiders(this)) ? null : kitchen.BaseFor(this, 0.065f);
        if (b != null) { AttachToBase(b); return true; }
        CookVessel v = kitchen.VesselFor(this, 0.06f);
        if (v != null && AttachTo(v)) return true;
        return false;
    }

    void DropPhysics()
    {
        if (rb == null) { Place(); return; }
        rb.isKinematic = false; rb.useGravity = true; rb.WakeUp();
        fallStart = Time.time;
        Sync();
        if (!falling) { falling = true; SendCustomEventDelayedSeconds(nameof(FallTick), 0.2f); }
    }

    float fallStart; bool falling;

    public void FallTick()
    {
        if (held || rb == null || !Networking.IsOwner(gameObject) || Attached()) { falling = false; return; }
        float age = Time.time - fallStart;
        bool still = age > 0.4f && rb.velocity.sqrMagnitude < 0.0025f && rb.angularVelocity.sqrMagnitude < 0.05f;
        if (still || rb.IsSleeping() || age > 5f || transform.position.y < -100f)
        {
            falling = false;
            rb.isKinematic = true;
            if (!Settle()) Sync();
            return;
        }
        Sync();
        SendCustomEventDelayedSeconds(nameof(FallTick), 0.2f);
    }

    public override void OnPickupUseDown() { Hand(); }

    // Fork (CookFork): the fork's holder takes the food over and it rides the tines; eaten = `alive` off, synced.
    Transform spearTip; Vector3 spearPos; Quaternion spearRot = Quaternion.identity; sbyte spearHand;
    public bool Speared() { return spearTip != null; }

    // true when p is within pad of this food's box (a food that is out, not held, not on a fork or in someone's hand)
    public bool Touches(Vector3 p, float pad)
    {
        if (!alive || held || ride >= 0 || box == null || !box.enabled) return false;
        Bounds b = box.bounds;
        Vector3 d = p - b.center, e = b.extents;
        return Mathf.Abs(d.x) <= e.x + pad && Mathf.Abs(d.y) <= e.y + pad && Mathf.Abs(d.z) <= e.z + pad;
    }

    public Vector3 Middle() { return box != null ? box.bounds.center : transform.position; }

    public void Spear(Transform tip, int hand)
    {
        Own(); held = true; falling = false; ride = -1;
        vesselIdx = -1; baseIdx = -1;
        spearTip = tip; spearHand = (sbyte)hand;
        Quaternion inv = Quaternion.Inverse(tip.rotation);
        spearPos = inv * (transform.position - Middle());   // its middle on the tip
        spearRot = inv * transform.rotation;
        if (rb != null) rb.isKinematic = true;
        if (box != null) box.isTrigger = true;
        if (pickup != null) pickup.pickupable = false;
        Sync();
    }

    public void Unspear()
    {
        if (spearTip == null) return;
        spearTip = null;
        if (pickup != null) pickup.pickupable = alive;
        held = false; Wake();
        if (!Networking.IsOwner(gameObject)) return;
        if (ride >= 0) { ride = -1; RequestSerialization(); }
        if (Settle()) return;
        DropPhysics();
    }

    public void Eat()
    {
        spearTip = null; held = false;
        if (!Networking.IsOwner(gameObject)) return;
        ride = -1; vesselIdx = -1; baseIdx = -1; alive = false;
        RequestSerialization(); Wake();
        Debug.Log("[Cook] ate " + name);
    }

    // snap onto the surface below, upright
    void Place()
    {
        if (Settle()) return;
        float lift = box != null ? transform.position.y - box.bounds.min.y : 0f;
        RaycastHit hit;
        if (Physics.Raycast(transform.position + Vector3.up * 0.05f, Vector3.down, out hit, 3f, kitchen.groundMask))
            transform.position = hit.point + Vector3.up * lift;
        transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        Sync();
    }

    // upright on the thing below, keeping this food's turn about the vertical
    Quaternion YawIn(Quaternion frame)
    {
        Quaternion rel = Quaternion.Inverse(frame) * transform.rotation;
        return Quaternion.Euler(0f, rel.eulerAngles.y, 0f);
    }

    // false when it does not fit (a carton with every cup taken)
    public bool AttachTo(CookVessel v)
    {
        int idx = kitchen.IndexOfVessel(v);
        if (idx < 0) return false;
        Vector3 lp = v.transform.InverseTransformPoint(transform.position);
        float yHere = lp.y;
        if (v.slots != null && v.slots.Length > 0)
        {
            int s = kitchen.FreeSlot(idx, this, lp);
            if (s < 0) return false;
            lp = v.slots[s];   // into the nearest free cup
        }
        else if (spreadForm[form] && v.kind != 3) lp = new Vector3(0f, v.surfaceY + v.RiceLift() + 0.004f * kitchen.CountSpread(idx, this), 0f);
        else
        {
            Vector2 xz = new Vector2(lp.x, lp.z);
            if (v.halfSize.x > 0f)
            {
                xz.x = Mathf.Clamp(xz.x, -v.halfSize.x * 0.85f, v.halfSize.x * 0.85f);
                xz.y = Mathf.Clamp(xz.y, -v.halfSize.y * 0.85f, v.halfSize.y * 0.85f);
            }
            else
            {
                float lim = v.innerRadius * 0.55f;
                // with a rice ball in the dish, on top of the ball
                float rr = v.RiceBallRadius();
                if (rr > 0f && !v.Liquid()) lim = Mathf.Min(lim, rr * 0.45f);
                if (xz.magnitude > lim) xz = xz.normalized * lim;
            }
            // the dish's real floor (a bowl curves up), or the rice ball, right where it lands
            float floorY = v.surfaceY + v.SurfaceAt(xz.magnitude);
            // a fresh piece keeps the height the knife left it at (lettuce leaves lie on each other); others pile up
            lp = new Vector3(xz.x, noPile ? Mathf.Max(yHere, floorY) : floorY + kitchen.PileHeight(idx, this, xz, floorY), xz.y);
        }
        Own();
        localRot = YawIn(v.transform.rotation);
        localPos = lp; vesselIdx = idx; baseIdx = -1;
        if (rb != null) rb.isKinematic = true;
        Sync();
        return true;
    }

    // on a bread slice: on top of it and of whatever is already on it near there
    public void AttachToBase(CookFood b)
    {
        if (b == null) return;
        int bi = kitchen.IndexOfFood(b);
        if (bi < 0) return;
        Quaternion br = b.RotNow();
        Vector3 lp = Quaternion.Inverse(br) * (transform.position - b.PosNow());
        Vector2 xz = new Vector2(lp.x, lp.z);
        if (spreadForm[form]) xz = Vector2.zero;   // diced bits spread out over the whole slice from its middle
        else if (xz.magnitude > 0.035f) xz = xz.normalized * 0.035f;
        lp = new Vector3(xz.x, b.Height() + kitchen.StackHeight(bi, this, xz), xz.y);
        Own();
        localRot = YawIn(br);
        localPos = lp; baseIdx = bi; vesselIdx = -1;
        if (rb != null) rb.isKinematic = true;
        Sync();
    }

    public void MoveInto(CookVessel v, Vector3 worldPoint)
    {
        Own(); vesselIdx = -1; baseIdx = -1; transform.position = worldPoint;
        if (!AttachTo(v)) Place();
    }

    public void DemoInto(CookVessel v) { MoveInto(v, v.transform.position + Vector3.up * 0.1f); }

    // ---- the knife ------------------------------------------------------------------------------------------------
    public bool Cuttable() { return alive && knifeNext[form] >= 0; }

    // one knife chop on the board (the knife holder's client calls it): every `chopsNeeded` chops is one stage
    public void Chop()
    {
        if (!Cuttable()) return;
        Own(); chops++;
        if (chops >= chopsNeeded) { chops = 0; Stage(knifeNext[form]); }
        Sync();
    }

    // a whole stage at once (scripted demo)
    public void Cut()
    {
        if (!Cuttable()) return;
        Own(); chops = 0; Stage(knifeNext[form]);
        Sync();
        Debug.Log("[Cook] cut " + name + " -> form " + form);
    }

    public void Hand()
    {
        int next = handNext[form];
        if (next < 0) return;
        Own(); Stage(next);
        Sync();
        Debug.Log("[Cook] hand " + name + " -> form " + form);
    }

    // into the next form: a whole with pieces splits into them, otherwise this one changes, re-seated where it lies
    void Stage(int next)
    {
        if (form == 0 && split != null && split.Length > 0) { Split(); return; }
        form = next;
        Reseat();
    }

    // re-seated where it lies after a cut (no hop up onto whatever lies next to it)
    void Reseat()
    {
        if (vesselIdx >= 0 && vesselIdx < KV().Length && KV()[vesselIdx] != null)
        {
            CookVessel v = KV()[vesselIdx]; vesselIdx = -1; transform.position = v.transform.TransformPoint(localPos);
            noPile = true; AttachTo(v); noPile = false;
        }
        else if (baseIdx >= 0 && baseIdx < KF().Length && KF()[baseIdx] != null) { CookFood b = KF()[baseIdx]; baseIdx = -1; AttachToBase(b); }
    }

    // out of a cup tipped over nothing: it falls
    public void Spill()
    {
        Own(); vesselIdx = -1; baseIdx = -1;
        DropPhysics();
    }

    // the whole becomes its pieces: this one turns into the first, the others appear where the knife left them
    // (on the board they lie in it; cut or torn in the hand, they drop)
    void Split()
    {
        Vector3 p0 = transform.position; Quaternion r0 = transform.rotation;
        CookVessel v = (vesselIdx >= 0 && vesselIdx < KV().Length) ? KV()[vesselIdx] : null;
        for (int k = 0; k < split.Length; k++)
        {
            CookFood s = split[k];
            if (s == null || s.alive) continue;
            Vector3 off = splitOffset != null && k + 1 < splitOffset.Length ? splitOffset[k + 1] : Vector3.zero;
            s.SpawnAt(p0 + r0 * off, r0, v, cook);
        }
        form = splitForm; chops = 0;
        Vector3 mine = p0 + r0 * (splitOffset != null && splitOffset.Length > 0 ? splitOffset[0] : Vector3.zero);
        if (v != null) { vesselIdx = -1; transform.SetPositionAndRotation(mine, r0); noPile = true; bool ok = AttachTo(v); noPile = false; if (!ok) DropPhysics(); }
        else if (baseIdx >= 0) Reseat();
        else if (!held) { transform.SetPositionAndRotation(mine, r0); DropPhysics(); }
        Debug.Log("[Cook] split " + name + " into " + (split.Length + 1) + " pieces");
    }

    // a piece appearing (called on the cutter's client, which takes it)
    public void SpawnAt(Vector3 p, Quaternion r, CookVessel v, float c)
    {
        Own();
        alive = true; form = spawnForm; cook = c; chops = 0; vesselIdx = -1; baseIdx = -1; sauce = 0;
        transform.SetPositionAndRotation(p, r);
        noPile = true; bool ok = v != null && AttachTo(v); noPile = false;
        if (!ok) DropPhysics();
        Sync();
    }

    public string Describe()
    {
        Vector3 p = transform.position;
        return "food " + name + " form=" + form + " cook=" + cook.ToString("F2") + " vessel=" + vesselIdx + " base=" + baseIdx + " alive=" + alive + " sauce=" + sauce
            + " pos=" + p.x.ToString("F2") + "," + p.y.ToString("F2") + "," + p.z.ToString("F2")
            + " owner=" + (Networking.IsOwner(gameObject) ? "me" : "other");
    }
}
