using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

// Skillet (kind 0), bowl (1), plate or tray (2), cutting board (3), egg carton (4) or cup of instant noodles (5): a
// pickup that food sits in. Syncs its own pose and how much cooked rice is in it; food that sits in it follows it on
// every client. Dropping the skillet onto a bowl or plate, or tipping the board over one, slides its food in. A carton
// holds its eggs in fixed cups (`slots`, local points) and takes nothing but `only` food (Cor 12-02 #12: the eggs sit
// in its cups).
// Rice (Cor 12-02 #13): the rice spoon serves scoops from the rice cooker; each AddRice (sent to the owner) is one more
// scoop, shown as the `riceMound` dome growing; turning the dish upside down empties it.
//
// Round 9 (Cor's 12-03 VR notes):
//  #17 cup noodles: Use while holding a cup peels its lid off (or puts it back). With the lid off, bits and slices let
//      go over it drop into the broth and fan out in it (they "mix in"). Tip the open cup over a bowl and the ramen
//      pours in: the broth and noodles (`ramenShow`, synced `ramen`) and everything in it go into the bowl, and the cup
//      is empty. Tipped right over anywhere else it spills (the broth is gone, the bits fall out). A bowl with ramen in
//      it shows it, and food put in it floats at the broth (`ramenLift`); turning the bowl over empties it, like rice.
//  Ramen round 2 (Cor 12-03: "the ramen needs boiling water poured in it to cook it, or else it doesn't pour out or
//      anything or look cooked"): a cup's `ramen` is now 2 dry (a dry noodle brick), 4 cold water on it (nothing
//      happens), 3 soaking in boiling water (steam; the brick softens and the noodles and broth come up over
//      `soakSeconds`), 1 ready ramen (pours into a bowl, takes bits as soup), 0 empty. Only a ready cup takes food or
//      pours. The water comes from the cooking pot (`holdsWater`): dip it in the lake (FireManager.InWater) or pour a
//      bucket of water into it (a FireBucket pouring water over it), set it on the fire, and after `boilSeconds` of
//      full heat it boils (bubbles, steam; synced `water`: 0 none, 1 water, 2 boiling, it cools back off the fire).
//      Tip the held pot over an open dry cup and it fills it (boiling: it cooks, cold: it doesn't); tipped right over
//      anywhere else the water is gone. One int per pot and per cup; the soak and the heat are timed on each client.
//  #27 the skillet is only grabbed by its handle: its pickup box is the handle, and in VR (where the pickup laser
//      reaches as far as `proximity`, so a hand at the pan pointing at the handle took it from there) its proximity is
//      `vrProximity`, so the hand has to be at the handle itself.
//
// Round 23 (Cor 12-03, condiment bottles): a bowl or plate squirted into with nothing on it under the nozzle takes the
// drizzle itself (network event NetSauce to the owner, up to 3 in the synced long `sauce`, drawn by SauceBook on its
// floor, over any rice); turning it over empties it, like rice.
//
// r31b (Cor 12-04: "Should probably optimize the food in general"): a dish that is just standing there sleeps, like
// food (CookFood). Awake (the old per-frame work) while held, for a second after anything happens to it (picked up, let
// go, synced in with a new pose, rice / ramen / sauce / water / lid), while it moves (a fall, the owner's pose sliding in
// on other clients), while a cup soaks and always for the water pot. Asleep it takes a look every ~0.5 s (moved by
// something else? then it wakes). `movedAt` says when its pose last changed: the food in it follows only then. The
// skillet's sizzle / steam / smoke goes quiet (no per-frame work) while there is nothing to hear or see, and only looks
// for food in the pan while the pan is near a lit fire.
[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
public class CookVessel : UdonSharpBehaviour
{
    public CookKitchen kitchen;
    public int kind;
    public float innerRadius = 0.1f, surfaceY = 0.03f;
    public Vector3[] slots;             // carton cups: where each egg sits (local); empty for an open dish
    public string only = "";            // food kind this holder takes ("" = any)
    public Transform riceMound;         // bowls, plates, skillet: the cooked-rice dome (mesh 0.05 m radius, 0.025 m high)
    public int riceMax = 4;
    public AudioSource sizzle;          // skillet only: louder the hotter it is while food is in it (Cor 12-02 round 3)
    public float sizzleVolume = 0.55f;
    public float volGain = 1f;          // the player's Camp volume (set by CampVolume): times the sizzle's target, so it fades to it
    public Vector2 halfSize;            // cutting board: half its top's size (local x, z); food lies anywhere on it
    // skillet (Cor 12-02 round 6 #21 "visual feedback while cooking"): steam rises while food in it is heating, more the
    // hotter it is, and smoke once something in it is burning. Every client works it out (no sync).
    public ParticleSystem steam, smoke;
    public float steamRate = 14f, smokeRate = 8f;
    float sizzleT, sizzleTarget, steamTarget, smokeTarget, steamNow, smokeNow;

    [Header("Ramen (#17)")]
    public GameObject ramenShow;        // the broth and noodles in a cup or a bowl
    public float ramenLift = 0.012f;    // how far over surfaceY food floats while there is ramen in it
    public GameObject lidClosed, lidOpen;   // a cup's lid, on / peeled back
    public float mouthY = 0.09f;        // a cup: the height of its rim (local), where it pours from

    [Header("Water and dry noodles (ramen round 2)")]
    public bool holdsWater;             // the cooking pot
    public GameObject waterShow;        // the pot's water / the water in a cup
    public ParticleSystem bubbles;      // the pot boiling
    public float boilSeconds = 25f, soakSeconds = 40f;
    public GameObject dryShow;          // a cup's dry noodle brick
    public ParticleSystem cupSteam;     // a cup soaking
    public FireManager fireManager;     // the lake / water sources (InWater)
    public FireBucket[] buckets;        // buckets that can pour water into the pot

    [Header("Grab (#27)")]
    public float vrProximity;           // > 0: the pickup's reach for players in VR

    [UdonSynced] Vector3 syncPos;
    [UdonSynced] Quaternion syncRot = Quaternion.identity;
    // r10 (Cor 12-05: held items must follow other players' hands smoothly): while held, which of the owner's hands
    // (0 left, 1 right, -1 none) and the pose in that hand bone. Others put the dish on that bone every frame through
    // rideTick (an ItemTickLate, on only while someone else holds it), instead of easing to the synced pose.
    [UdonSynced] sbyte ride = -1; [UdonSynced] Vector3 rOff; [UdonSynced] Quaternion rRot = Quaternion.identity;
    [HideInInspector] public ItemTickLate rideTick;
    [UdonSynced] public int rice;
    [UdonSynced] public int ramen;
    [UdonSynced] public bool lidOff;
    [UdonSynced] public int water;      // the pot: 0 none, 1 water, 2 boiling
    [UdonSynced] public long sauce;     // round 23: up to 3 drizzles, 21 bits each (SauceBook)

    [Header("Sauce (round 23)")]
    public SauceBook sauceBook;
    public Transform sauceRoot;         // bowls and plates: the 3 drizzle renderers
    long shownSauce; float shownSauceLift = -1f;
    [HideInInspector] public Vector3 sC;   // the top frame SauceFrame works out (a bottle reads it)
    [HideInInspector] public float sHL, sHS;
    float temp, soakT; int shownWater = -1, seenRamen = -1; float shownSoak = -1f; bool tempInit;
    int shownRice = -1, shownRamen = -1; int shownLid = -1;
    bool held;
    [HideInInspector] public bool pendingRamen;   // ramen on its way in (the pour sets it while the food lands)
    [HideInInspector] public int pendingRice;     // r25b: scoops on their way in (MoveContents sets it while the food lands)

    // r31: this dish's index in kitchen.vessels (looked up once), and the kitchen's list of dishes that are on
    // (`kitchenIdx` is written by the R9KitchenIdx patch, so a world load does not search 1,500 entries 1,500 times)
    public int kitchenIdx = -1;
    int myIdx = -2;
    public int MyIdx()
    {
        if (myIdx != -2) return myIdx;
        if (kitchen == null) return -1;
        if (kitchenIdx >= 0 && kitchenIdx < kitchen.vessels.Length && kitchen.vessels[kitchenIdx] == this) myIdx = kitchenIdx;
        else myIdx = kitchen.IndexOfVessel(this);
        return myIdx;
    }
    void OnEnable() { if (kitchen != null) kitchen._VesselOn(MyIdx()); Wake(); }
    void OnDisable() { if (kitchen != null) kitchen._VesselOff(MyIdx()); }

    // ---- r31b sleep ---------------------------------------------------------------------------------------------------
    [HideInInspector] public float movedAt = -99f;   // last time its pose changed (food in it follows for half a second after)
    float wakeUntil, nextTick;
    bool hasSizzle, hasRice, hasRamen, hasSauce, quiet;   // null checks are Udon calls: done once

    public void Wake()
    {
        float t = Time.time + 1f;
        if (t > wakeUntil) wakeUntil = t;
        if (rideTick != null && !rideTick.enabled) rideTick.enabled = true;
    }

    // r10 (12-05 perf): no Update of its own. rideTick (ItemTickLate) runs _Tick while it is awake, held or in someone
    // else's hand; asleep it is switched off and _Poll looks every ~0.5 s (what the old asleep Update did).
    bool polling;
    void Poll()
    {
        if (polling) return;
        polling = true;
        SendCustomEventDelayedSeconds(nameof(_Poll), 0.4f + (MyIdx() % 11) * 0.02f);
    }
    public void _Poll()
    {
        polling = false;
        if (rideTick != null && rideTick.enabled) return;
        Looks();
        if (held || Time.time < wakeUntil || Stirred()) { Wake(); return; }
        Poll();
    }

    // the cheap "show what the synced state says" part of the old Update (all compare-and-skip)
    void Looks()
    {
        if (hasRice && rice != shownRice) ShowRice();
        if (kind == 5) CupLooks();
        else if (hasRamen && ramen != shownRamen) { shownRamen = ramen; ramenShow.SetActive(ramen > 0); }
        if (holdsWater && water != shownWater) PotLooks();
        if (kind == 5 && (lidOff ? 1 : 0) != shownLid) ShowLid();
        if (hasSauce && (sauce != shownSauce || (sauce != 0 && Mathf.Abs(RiceLift() - shownSauceLift) > 0.001f))) DrawSauce();
    }

    // asleep, every ~0.5 s: has it moved? (the owner's: since the pose it was last seen at, moved by something else;
    // anyone else's: not yet where the owner has it). The owner compares with its own last pose, not syncPos, which
    // OnPreSerialization keeps refreshing.
    Vector3 lastP; Quaternion lastQ = Quaternion.identity;
    bool Stirred()
    {
        if (Networking.IsOwner(gameObject)) return (transform.position - lastP).sqrMagnitude > 0.000001f || Quaternion.Angle(transform.rotation, lastQ) > 0.1f;
        return (transform.position - syncPos).sqrMagnitude > 0.000001f || Quaternion.Angle(transform.rotation, syncRot) > 0.1f;
    }

    // other clients: a new pose (or a new rice / ramen / sauce state) came in
    public override void OnDeserialization()
    {
        Looks();
        if (ride >= 0 && !Networking.IsOwner(gameObject)) { Wake(); return; }
        if ((transform.position - syncPos).sqrMagnitude > 0.000001f || Quaternion.Angle(transform.rotation, syncRot) > 0.1f) Wake();
    }

    // the owner's pose goes out as it is when sent (it is no longer copied every frame while asleep)
    public override void OnPreSerialization() { syncPos = transform.position; syncRot = transform.rotation; }

    void Start()
    {
        syncPos = transform.position; syncRot = transform.rotation; lastP = syncPos; lastQ = syncRot;
        hasSizzle = sizzle != null; hasRice = riceMound != null; hasRamen = ramenShow != null; hasSauce = sauceRoot != null;
        Wake();
        nextTick = Time.time + (MyIdx() % 23) * 0.02f;
        if (vrProximity > 0f)
        {
            VRCPlayerApi me = Networking.LocalPlayer;
            VRCPickup pk = (VRCPickup)GetComponent(typeof(VRCPickup));
            if (me != null && pk != null && me.IsUserInVR()) pk.proximity = vrProximity;
        }
    }

    // was Update (r10: called by rideTick while awake)
    public void _Tick()
    {
        if (hasSizzle) Sizzle();
        float now = Time.time;
        // r31b: the water pot (fills, heats, pours every frame) and a soaking cup (its soak is timed every frame on every
        // client) never sleep. r10: nor a pan that can sizzle (its sound follows the food's heat); a dish in someone
        // else's hand stays awake for _LateTick
        if (!held && ride < 0 && now >= wakeUntil && !holdsWater && !hasSizzle && !(kind == 5 && ramen == 3))
        {
            Looks();
            if (Stirred()) Wake();
            else { if (rideTick != null) rideTick.enabled = false; Poll(); return; }
        }
        Looks();
        if (Networking.IsOwner(gameObject))
        {
            Vector3 p = transform.position; Quaternion q = transform.rotation;
            if (p != lastP || q != lastQ)
            {
                // moving (held, falling, set down by a script): the food in it follows, and it stays awake
                lastP = p; lastQ = q; syncPos = p; syncRot = q; movedAt = now;
                float t = now + 0.5f; if (t > wakeUntil) wakeUntil = t;
            }
            if (transform.up.y < -0.3f)
            {
                if (rice > 0) rice = 0;                       // tipped out
                if (sauce != 0) sauce = 0;
                if (ramen > 0 && kind != 5) ramen = 0;
            }
            if (kind == 5 && held && lidOff) PourCheck();
            if (kind == 5 && ramen == 3 && soakT >= soakSeconds) ramen = 1;   // the noodles are done
            if (holdsWater) PotTick();
            return;
        }
        // r10: in someone else's hand: _LateTick puts it there
        if (ride >= 0) { float w0 = now + 0.5f; if (w0 > wakeUntil) wakeUntil = w0; return; }
        // r25b #13: not ours (it may have been handed over mid-fall): no physics here, the owner's pose leads
        if (!rbLooked) { rbLooked = true; bodyRb = GetComponent<Rigidbody>(); }
        if (bodyRb != null && !bodyRb.isKinematic) bodyRb.isKinematic = true;
        // r31b: slide to the owner's pose until it is there (0.1 mm, ~0.03 degrees), then snap and stop
        Vector3 cp = transform.position; Quaternion cr = transform.rotation;
        if ((cp - syncPos).sqrMagnitude < 0.00000001f && Mathf.Abs(Quaternion.Dot(cr, syncRot)) > 0.9999999f)
        {
            if (cp != syncPos || cr != syncRot) { transform.SetPositionAndRotation(syncPos, syncRot); movedAt = now; }
            return;
        }
        float k = Mathf.Clamp01(12f * Time.deltaTime);
        transform.SetPositionAndRotation(Vector3.Lerp(cp, syncPos, k), Quaternion.Slerp(cr, syncRot, k));
        movedAt = now;
        float w = now + 0.5f; if (w > wakeUntil) wakeUntil = w;
    }

    Rigidbody bodyRb; bool rbLooked;

    // r25b #14: the pot's heat is this client's own: taking it (back) over, start from what the synced water says
    public override void OnOwnershipTransferred(VRCPlayerApi player) { tempInit = false; Wake(); }

    // every client works it out for itself: heat at the pan and whether any food sits in it (or on bread in it)
    void Sizzle()
    {
        sizzleT -= Time.deltaTime;
        if (sizzleT <= 0f)
        {
            sizzleT = 0.25f;
            if (kitchen == null || kitchen.foods == null) return;
            int idx = MyIdx(); bool food = false; float burnt = 0f;
            int nf = kitchen.foods.Length;
            int[] live = kitchen.live; int ln = kitchen.liveN;   // r31: only the foods that are out
            // r31b: the heat first (no lit fire anywhere: none, without asking every campfire); off the heat nothing in
            // the pan matters (every target below is heat times something), so the foods are not looked through
            float h = kitchen.anyHeat ? kitchen.HeatAt(transform.position) : 0f;
            if (h <= 0f) ln = 0;
            for (int j = 0; j < ln; j++)
            {
                CookFood f = kitchen.foods[live[j]];
                if (f == null || !f.alive) continue;
                bool inIt = f.vesselIdx == idx || (f.baseIdx >= 0 && f.baseIdx < nf && kitchen.foods[f.baseIdx] != null && kitchen.foods[f.baseIdx].vesselIdx == idx);
                if (!inIt) continue;
                food = true; burnt = Mathf.Max(burnt, f.cook);
            }
            float heat = food ? Mathf.Clamp01(h * 1.5f) : 0f;
            sizzleTarget = heat * sizzleVolume;
            steamTarget = heat * steamRate * Mathf.Clamp01(1.9f - burnt);              // steam fades as it dries out
            smokeTarget = heat * smokeRate * Mathf.Clamp01((burnt - 1.35f) / 0.6f);    // smoke as it burns
            if (holdsWater && water > 0)
            {
                // water in the pot: a little steam while it heats, a lot (and a soft rumble) once it boils
                steamTarget = Mathf.Max(steamTarget, water == 2 ? steamRate : steamRate * 0.25f * Mathf.Clamp01(h * 1.5f));
                if (water == 2) sizzleTarget = Mathf.Max(sizzleTarget, sizzleVolume * 0.35f);
            }
            if (sizzleTarget > 0f || steamTarget > 0f || smokeTarget > 0f) quiet = false;
        }
        // r31b: silent, no steam, no smoke, and nothing coming: nothing to do until the next look
        if (quiet) return;
        float v = Mathf.MoveTowards(sizzle.volume, sizzleTarget * volGain, Time.deltaTime * 0.8f);
        if (v != sizzle.volume) sizzle.volume = v;
        if (v > 0.001f && !sizzle.isPlaying) sizzle.Play();
        else if (v <= 0.001f && sizzle.isPlaying) sizzle.Stop();
        steamNow = Emit(steam, steamNow, steamTarget);
        smokeNow = Emit(smoke, smokeNow, smokeTarget);
        // everything has come down to nothing (and Emit / the lines above stopped what was playing): go quiet
        if (v <= 0f && steamNow <= 0f && smokeNow <= 0f && sizzleTarget <= 0f && steamTarget <= 0f && smokeTarget <= 0f) quiet = true;
    }

    // ramp the emission toward the target (set only while it changes), start / stop the system at the ends
    float Emit(ParticleSystem ps, float now, float target)
    {
        if (ps == null) return 0f;
        float r = now;
        if (now != target)
        {
            r = Mathf.MoveTowards(now, target, Time.deltaTime * 10f);
            ParticleSystem.EmissionModule em = ps.emission;
            em.rateOverTimeMultiplier = r;
        }
        if (r > 0.01f && !ps.isPlaying) ps.Play();
        else if (r <= 0.01f && ps.isPlaying) ps.Stop();
        return r;
    }

    void Own() { if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }

    // food let go over it may go in (a closed noodle cup takes nothing)
    public bool Accepts() { return kind != 5 || (lidOff && ramen == 1); }

    // ---- rice -------------------------------------------------------------------------------------------------------
    // one more scoop; the spoon sends it to whoever owns this dish (no ownership grab, so nobody's held bowl is pulled away)
    public void AddRice() { if (riceMound != null && rice < riceMax) rice++; Wake(); }

    public bool TakesRice() { return riceMound != null; }

    // ---- round 23 sauce ---------------------------------------------------------------------------------------------
    public bool TakesSauce() { return sauceBook != null && sauceRoot != null && (kind == 1 || kind == 2); }

    public Vector3 SauceTopWorld() { return transform.TransformPoint(new Vector3(0f, surfaceY + RiceLift(), 0f)); }

    public float SauceReach()
    {
        float r = halfSize.x > 0f ? Mathf.Max(halfSize.x, halfSize.y) : innerRadius * 0.8f;
        return r * transform.lossyScale.x;
    }

    // where drizzles go: the floor (over any rice), in this dish's own space
    public void SauceFrame()
    {
        sC = new Vector3(0f, surfaceY + RiceLift() + 0.001f, 0f);
        sHL = halfSize.x > 0f ? halfSize.x * 0.75f : innerRadius * 0.6f;
        sHS = halfSize.x > 0f ? halfSize.y * 0.75f : innerRadius * 0.6f;
        // r33: over a rice ball, the drizzle stays on its top
        float rr = RiceBallRadius();
        if (rr > 0f) { sHL = Mathf.Min(sHL, rr * 0.5f); sHS = Mathf.Min(sHS, rr * 0.5f); }
    }

    void DrawSauce()
    {
        shownSauce = sauce; shownSauceLift = RiceLift();
        if (sauceBook == null) return;
        if (sauce == 0) { sauceBook.Hide(sauceRoot); return; }
        SauceFrame();
        sauceBook.Draw(sauceRoot, sauce, sC, sHL, sHS, 0f, 0f);
    }

    // a bottle's drizzle with no food under it (sent to the owner): 21 bits, see SauceBook
    [NetworkCallable]
    public void NetSauce(int drizzle)
    {
        if (!Networking.IsOwner(gameObject) || !TakesSauce()) return;
        sauce = sauceBook.Add(sauce, drizzle);
        Wake();
        Debug.Log("[Cook] sauce " + (drizzle & 7) + " into " + name + " (" + sauceBook.Count(sauce) + ")");
    }

    // ---- r33 (Cor 12-04 VOD 7:35-9:17, 24:21): rice is a rounded ball, food sits on it and on the dish's real floor ----
    // Scoop k is a ball of rice (the rice_mound dome, made upright and 0.1 m across x 0.025 m high by the R9RiceShapes
    // patch) 3 cm in radius, growing 7 mm a scoop, 0.8 as high as it is wide; in a curved bowl its base sits where the
    // bowl's wall is that wide, so it fills the bottom and domes up out of it. `floorProfile` (R9RiceShapes, measured
    // from each dish's mesh) is the height of the dish's inside over surfaceY at innerRadius * i / (n - 1): food is laid
    // on that curve, not on a flat floor that cut through a bowl's wall.
    public float[] floorProfile;

    float RiceRadius(int k) { return Mathf.Min(innerRadius * 0.85f, 0.03f + 0.007f * (k - 1)); }
    float RiceHeight(int k) { return RiceRadius(k) * 0.8f; }
    // the ball's base over the dish's origin
    float RiceBase(int k) { return surfaceY + FloorAt(RiceRadius(k) * 0.9f); }

    // the dish's inside at distance d from its middle, over surfaceY (0 for a flat dish, a board, a pan)
    public float FloorAt(float d)
    {
        if (floorProfile == null || floorProfile.Length < 2 || innerRadius <= 0f) return 0f;
        int n = floorProfile.Length;
        float x = Mathf.Clamp01(d / innerRadius) * (n - 1);
        int i = Mathf.Min(n - 2, (int)x);
        return Mathf.Lerp(floorProfile[i], floorProfile[i + 1], x - i);
    }

    int RiceNow() { return riceMound == null ? 0 : Mathf.Min(riceMax, rice + pendingRice); }   // r25b: rice on its way in counts
    public float RiceBallRadius() { int rc = RiceNow(); return rc > 0 ? RiceRadius(rc) : 0f; }

    // where food lies at distance d from the middle, over surfaceY: the dish's floor, the rice ball over it, the broth
    public float SurfaceAt(float d)
    {
        float l = FloorAt(d);
        int rc = RiceNow();
        if (rc > 0)
        {
            float r = RiceRadius(rc);
            if (d < r) { float q = d / r; l = Mathf.Max(l, RiceBase(rc) - surfaceY + RiceHeight(rc) * Mathf.Sqrt(1f - q * q) - 0.002f); }
        }
        if (ramenShow != null && (ramen > 0 || pendingRamen)) l = Mathf.Max(l, ramenLift);
        return l;
    }

    // how far above the dish floor food put in the middle now should sit (on the rice, or floating in the ramen)
    public float RiceLift() { return SurfaceAt(0f); }

    // an eating spoon's bowl at p is in this dish's rice
    public bool InRice(Vector3 p)
    {
        int rc = RiceNow();
        if (rc <= 0) return false;
        Vector3 lp = transform.InverseTransformPoint(p);
        float d = Mathf.Sqrt(lp.x * lp.x + lp.z * lp.z);
        return d < RiceRadius(rc) + 0.015f && lp.y < surfaceY + SurfaceAt(d) + 0.025f && lp.y > RiceBase(rc) - 0.03f;
    }

    // r33: an eating spoon ate a scoop's worth (sent to whoever owns this dish)
    public void RemoveRice() { if (rice > 0) rice--; Wake(); }

    void ShowRice()
    {
        shownRice = rice;
        riceMound.gameObject.SetActive(rice > 0);
        if (rice <= 0) return;
        riceMound.localPosition = new Vector3(0f, RiceBase(rice), 0f);
        float r = RiceRadius(rice) / 0.05f;
        riceMound.localScale = new Vector3(r, RiceHeight(rice) / 0.025f, r);
    }

    // ---- ramen (#17) ------------------------------------------------------------------------------------------------
    public bool TakesRamen() { return ramenShow != null && kind == 1; }

    // food in it floats in broth (no piling up into a tower)
    public bool Liquid() { return kind == 5 || (ramenShow != null && (ramen > 0 || pendingRamen)); }

    // the cup's ramen poured in (sent to whoever owns this bowl)
    public void AddRamen() { if (ramenShow != null) ramen = 1; Wake(); }

    void ShowLid()
    {
        shownLid = lidOff ? 1 : 0;
        if (lidClosed != null) lidClosed.SetActive(!lidOff);
        if (lidOpen != null) lidOpen.SetActive(lidOff);
    }

    // a held open cup tipped: over a bowl it pours into it, tipped right over anywhere else it spills
    void PourCheck()
    {
        if (transform.up.y > 0.25f || ramen >= 2) return;   // dry or still soaking: nothing comes out
        int idx = MyIdx();
        bool any = ramen > 0 || kitchen.CountIn(idx) > 0;
        if (!any) return;
        Vector3 mouth = transform.TransformPoint(new Vector3(0f, mouthY, 0f));
        CookVessel to = kitchen.BowlUnder(mouth, this);
        if (to != null)
        {
            bool r = ramen > 0 && to.TakesRamen();
            to.pendingRamen = r;   // the bits land floating in the broth that is coming
            kitchen.MoveContents(this, to);
            to.pendingRamen = false;
            if (ramen > 0) { ramen = 0; if (r) to.SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(CookVessel.AddRamen)); }
            Debug.Log("[Cook] poured " + name + " into " + to.name);
            return;
        }
        if (transform.up.y < -0.2f)
        {
            ramen = 0;
            kitchen.SpillContents(this);
            Debug.Log("[Cook] spilled " + name);
        }
    }

    // ---- water and dry noodles (ramen round 2) ------------------------------------------------------------------------
    // the pot's owner: fill it (dipped in the lake, or a bucket of water poured over it), heat it, pour it
    void PotTick()
    {
        if (!tempInit) { tempInit = true; temp = water == 2 ? 1f : 0f; }
        float dt = Time.deltaTime;
        if (water == 0)
        {
            temp = 0f;
            bool fill = fireManager != null && held && fireManager.InWater(transform.position);
            if (!fill && buckets != null)
                for (int i = 0; i < buckets.Length && !fill; i++)
                {
                    FireBucket b = buckets[i];
                    if (b == null || b.content != 1 || b.amount < 0.02f) continue;
                    object po = b.GetProgramVariable("pouring");   // the bucket's own synced flag (private there)
                    if (po == null || !(bool)po) continue;
                    Vector3 r = b.Rim(), q = transform.position;
                    float d = Mathf.Sqrt((r.x - q.x) * (r.x - q.x) + (r.z - q.z) * (r.z - q.z));
                    fill = d < innerRadius + 0.15f && r.y > q.y && r.y < q.y + 0.9f;
                }
            if (fill) { water = 1; Debug.Log("[Cook] " + name + " filled with water"); }
            return;
        }
        // heat: up to boiling in boilSeconds at full heat, cooling back off the fire
        float heat = transform.up.y > 0.7f ? kitchen.HeatAt(transform.position) : 0f;
        if (heat > 0.2f) temp = Mathf.Min(1.2f, temp + dt * heat / boilSeconds);
        else temp = Mathf.Max(0f, temp - dt / 60f);
        if (water == 1 && temp >= 1f) { water = 2; Debug.Log("[Cook] " + name + " boiling"); }
        else if (water == 2 && temp < 0.85f) water = 1;
        if (!held || transform.up.y > 0.35f) return;
        // tipped: the low side of the rim over an open dry (or cold-watered) cup fills it
        Vector3 low = Vector3.ProjectOnPlane(Vector3.down, transform.up);
        low = low.sqrMagnitude > 1e-6f ? low.normalized : Vector3.forward;
        Vector3 lip = transform.TransformPoint(new Vector3(0f, mouthY, 0f)) + low * innerRadius;
        CookVessel cup = kitchen.CupUnder(lip);
        if (cup != null)
        {
            cup.SendCustomNetworkEvent(NetworkEventTarget.Owner, water == 2 ? nameof(CookVessel.AddHotWater) : nameof(CookVessel.AddColdWater));
            Debug.Log("[Cook] " + name + " poured " + (water == 2 ? "boiling" : "cold") + " water into " + cup.name);
            water = 0; temp = 0f;
            return;
        }
        if (transform.up.y < -0.1f) { water = 0; temp = 0f; Debug.Log("[Cook] " + name + " spilled its water"); }
    }

    void PotLooks()
    {
        shownWater = water;
        if (waterShow != null) waterShow.SetActive(water > 0);
        if (bubbles != null) { if (water == 2 && !bubbles.isPlaying) bubbles.Play(); else if (water != 2 && bubbles.isPlaying) bubbles.Stop(); }
    }

    // a dry cup takes water (the pot's owner sends it to whoever owns the cup)
    public bool TakesWater() { return kind == 5 && lidOff && (ramen == 2 || ramen == 4); }
    public void AddHotWater() { if (kind == 5 && (ramen == 2 || ramen == 4)) ramen = 3; Wake(); }
    public void AddColdWater() { if (kind == 5 && ramen == 2) ramen = 4; Wake(); }

    // every client: dry brick / cold water / soaking (the brick sinks and softens, the noodles and broth come up) / ready
    void CupLooks()
    {
        if (ramen != seenRamen) { seenRamen = ramen; soakT = 0f; shownSoak = -1f; }
        if (ramen == 3) soakT += Time.deltaTime;
        float p = ramen == 3 ? Mathf.Clamp01(soakT / soakSeconds) : (ramen == 1 ? 1f : 0f);
        if (ramen == shownRamen && Mathf.Abs(p - shownSoak) < 0.02f) return;
        shownRamen = ramen; shownSoak = p;
        bool soak = ramen == 3;
        if (dryShow != null)
        {
            dryShow.SetActive(ramen == 2 || ramen == 4 || (soak && p < 0.75f));
            dryShow.transform.localScale = new Vector3(1f, soak ? 1f - 0.6f * p : 1f, 1f);
        }
        if (waterShow != null) waterShow.SetActive(ramen == 4 || (soak && p < 0.6f));
        if (ramenShow != null) ramenShow.SetActive(ramen == 1 || (soak && p >= 0.6f));
        if (cupSteam != null) { if (soak && !cupSteam.isPlaying) cupSteam.Play(); else if (!soak && cupSteam.isPlaying) cupSteam.Stop(); }
    }

    // Use while holding a cup: peel the lid off / put it back
    public override void OnPickupUseDown()
    {
        if (kind != 5) return;
        Own(); lidOff = !lidOff; Wake();
    }

    // while you hold a dish its colliders are off for you, so your other hand grabs the food in it instead of the dish
    // again (Cor 12-02 round 3); others still see and grab nothing different (their copy is untouched)
    public override void OnPickup() { Own(); held = true; ride = -1; SetGrabbable(false); Wake(); movedAt = Time.time; SendCustomEventDelayedFrames(nameof(_CaptureRide), 2); }

    // r10: the owner notes the dish's pose in the holding hand once (others then follow that hand)
    public void _CaptureRide()
    {
        if (!held || !Networking.IsOwner(gameObject)) return;
        VRCPickup pk = (VRCPickup)GetComponent(typeof(VRCPickup));
        if (pk == null || !pk.IsHeld) return;
        sbyte h = pk.currentHand == VRC_Pickup.PickupHand.Left ? (sbyte)0 : (sbyte)1;
        if (!HandPose(Networking.LocalPlayer, h)) return;
        Quaternion inv = Quaternion.Inverse(hr);
        rOff = inv * (transform.position - hp); rRot = inv * transform.rotation; ride = h;   // continuous sync sends it
    }

    public void _LateTick()
    {
        if (ride < 0 || Networking.IsOwner(gameObject)) return;
        if (HandPose(Networking.GetOwner(gameObject), ride)) transform.SetPositionAndRotation(hp + hr * rOff, hr * rRot);
        movedAt = Time.time;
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

    void SetGrabbable(bool on)
    {
        Collider[] cs = GetComponents<Collider>();
        for (int i = 0; i < cs.Length; i++) cs[i].enabled = on;
    }

    public override void OnDrop()
    {
        held = false; Wake(); movedAt = Time.time;
        if (Networking.IsOwner(gameObject)) ride = -1;
        SetGrabbable(true);
        // r25b #15: taken out of our hand by someone else (they own it now): their client decides where it goes
        if (!Networking.IsOwner(gameObject))
        {
            Rigidbody orb = GetComponent<Rigidbody>();
            if (orb != null) orb.isKinematic = true;
            return;
        }
        // the skillet let go over a bowl or plate, or the board tipped over one: the food slides in (r25b: only when
        // there is something in it; an empty pan let go near a bowl stays where it was let go)
        if (kitchen != null && (kind == 0 || (kind == 3 && transform.up.y < 0.6f)))
        {
            CookVessel to = kitchen.VesselNear(transform.position, this, 0.12f);
            if (to != null && (to.kind == 1 || to.kind == 2) && (rice > 0 || kitchen.CountIn(MyIdx()) > 0))
            {
                kitchen.MoveContents(this, to);
                transform.position = to.transform.position + new Vector3(-0.35f, 0.2f, 0f);
                Settle();   // tipped out over a bowl: set it down beside it
            }
        }
        // r25b: the colliders were off while held, so a HeldGhost that ran its drop before this found nothing to lift
        // out of the ground; settle again now they are on (a no-op when nothing sank)
        HeldGhost hg = GetComponent<HeldGhost>();
        if (hg != null) hg.SettleSelf();
        // the pan has no physics: it stays exactly where it's let go, at any angle (Cor 12-02 round 3: "so that people can
        // just set it wherever"); bowls and plates fall and land with normal physics
        Rigidbody rb = GetComponent<Rigidbody>();
        if (kind == 0 || rb == null)
        {
            if (rb != null) rb.isKinematic = true;
            syncPos = transform.position; syncRot = transform.rotation;
            return;
        }
        rb.isKinematic = false; rb.useGravity = true; rb.WakeUp();
        fallStart = Time.time;
        if (!falling) { falling = true; SendCustomEventDelayedSeconds(nameof(FallTick), 0.2f); }
    }

    float fallStart; bool falling;

    public void FallTick()
    {
        Wake();
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb == null || !Networking.IsOwner(gameObject)) { falling = false; return; }
        VRCPickup pk = (VRCPickup)GetComponent(typeof(VRCPickup));
        if (pk != null && pk.IsHeld) { falling = false; return; }
        float age = Time.time - fallStart;
        bool still = age > 0.4f && rb.velocity.sqrMagnitude < 0.0025f && rb.angularVelocity.sqrMagnitude < 0.05f;
        if (still || rb.IsSleeping() || age > 5f || transform.position.y < -100f)
        {
            falling = false; rb.isKinematic = true;
            syncPos = transform.position; syncRot = transform.rotation;
            return;
        }
        SendCustomEventDelayedSeconds(nameof(FallTick), 0.2f);
    }

    // rest on whatever is below, upright (scripted demo)
    public void Settle()
    {
        RaycastHit hit;
        if (Physics.Raycast(transform.position + Vector3.up * 0.05f, Vector3.down, out hit, 3f, kitchen.groundMask))
            transform.position = hit.point;
        transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        syncPos = transform.position; syncRot = transform.rotation;
        Wake(); movedAt = Time.time;
    }

    public void DemoMove(Vector3 p)
    {
        Own(); transform.position = p + Vector3.up * 0.2f; Settle();
        Debug.Log("[Cook] moved " + name);
    }
}
