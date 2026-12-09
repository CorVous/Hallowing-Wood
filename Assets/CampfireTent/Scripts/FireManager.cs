using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// Shared state for every fire in the world: the list of things that can burn (the forest's WoodPiece logs,
// sticks and cones, plus bought tinder), how damp each one is, the pool of fire sites, and the rules that
// igniters ask about. Fuel kinds: 0 fire starter, 1 pine cone, 2 paper towel, 3 stick (and the kindling split from
// a quarter log), 4 quarter log, 5 half log, 6 whole round (never burns: it has to be split first), 7 cardboard (the
// flattened boxes among the litter, Cor 12-02 round 6 #29: tinder about two pine cones' worth).
// Burning pieces char and glow (round 6 #30): their renderers wear Campsite/Fuel Char, and Tint() sets its _Char and
// _Ember with the same property block as the colour.
// Dampness is owned by the instance master and synced as one byte per piece every 10 s or so.
// Wooden lanterns (Cor 12-03 r28, "need to be lit with a burning object"): `lanterns` (wired by R28LanternFlame) light
// only from a flame. TryIgnite with a flame (strength 2: a match, the lighter) also lights an unlit lantern whose wick is
// within lanternReach; twice a second LanternTick lights a lantern this client owns when its wick is in a campfire's
// flames, by a burning piece, or touching another lit wooden lantern (a short array scan; the fuel list only when a
// lit fire is within 1.6 m of the wick).
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class FireManager : UdonSharpBehaviour
{
    public Campfire[] fires;
    public Transform[] fuel;
    public int[] fuelKind;
    public WoodPiece[] fuelWood;          // set for forest pieces
    public FireTinder[] fuelTinder;       // set for bought tinder
    public VRCPickup[] fuelPickup;
    public Renderer[] fuelRend;
    public Color[] fuelBase;
    public float[] wetStart;
    public Transform[] rocks;
    public Transform[] waterSources;
    public float waterRadius = 0.5f;
    public Vector3 pitPos;                // the stone fire pit counts as a rock ring
    public float pitRadius = 1.1f;
    public float rain = 1f;               // 0 dry weather, 1 steady rain
    public bool rainWetsFuel = false;     // Cor 12-03: rain doesn't soak the wood any more, it only works on the fires
    public LayerMask coverMask;
    public ParticleSystem sparkFx, fizzleFx, dirtFx;
    public AudioSource[] sfxPool;         // 3D one-shot players, moved to where the sound happens
    public AudioClip[] sfxClips;          // see the Sfx* constants
    public float[] sfxVolume;
    public float volGain = 1f;            // the player's Camp volume (set by CampVolume): times every Sfx (fire, tools, tent stakes, lanterns)
    public bool demo;
    public const int SfxIgnite = 0, SfxMatch = 1, SfxLighter = 2, SfxFlint = 3, SfxHiss = 4, SfxDig = 5, SfxStake = 6, SfxPaper = 9;   // 6..8: three stake hits
    public FireTowelRoll towel;
    public LitterManager litter;          // cardboard litter as fuel: burnt pieces leave the litter for everyone
    public int[] fuelLitter;              // the litter id of each fuel piece, -1 for the rest (may be shorter than fuel)
    int sfxAt;
    public CampLantern[] lanterns;        // r28: wooden lanterns (needsFlame), lit only by a flame
    public float lanternReach = 0.12f;    // m from the wick: a match, the lighter, another lantern's flame, a burning piece
    float lanT;

    [UdonSynced] byte[] wet;
    [HideInInspector] public int[] burnFire;   // which fire is burning each piece, -1 for none (local bookkeeping)
    float[] charV, emberV, shrinkV; byte[] shownWet; Vector3[] fuelScale;
    bool ready; float wetT, sendT; int wetAt; bool dirty;
    MaterialPropertyBlock mpb;
    float demoT, demoLogT; int demoStep; Vector3 demoSpot;
    int demoSheetA = -1, demoSheetB = -1; bool demoSheetsLogged;

    // ---- the rules, in one place so they are easy to tune ------------------------------------------------
    public float Need(int kind)       // heat a piece needs before it catches (dry)
    {
        if (kind <= 2 || kind == 7) return 3f;
        if (kind == 3) return 15f;
        if (kind == 4) return 50f;
        if (kind == 5) return 70f;
        return 99999f;
    }
    public float Power(int kind)      // heat a piece gives while it burns
    {
        if (kind == 0) return 30f;
        if (kind == 1) return 7f;
        if (kind == 2) return 6f;
        if (kind == 3) return 12f;
        if (kind == 4) return 30f;
        if (kind == 5) return 35f;
        if (kind == 7) return 14f;          // two pine cones' worth
        return 0f;
    }
    public float BurnTime(int kind)   // seconds
    {
        if (kind == 0) return 90f;
        if (kind == 1) return 40f;
        if (kind == 2) return 15f;
        if (kind == 3) return 150f;
        if (kind == 4) return 600f;
        if (kind == 5) return 900f;
        if (kind == 7) return 45f;
        return 0f;
    }
    // can this piece catch at all at its current dampness? (fire starter always can)
    public bool DryEnough(int i)
    {
        int k = fuelKind[i];
        float w = Wet(i);
        if (k == 1) return w <= 0.5f;
        if (k == 2) return w <= 0.3f;
        if (k == 7) return w <= 0.4f;
        return true;
    }

    void Start() { Init(); SendCustomEventDelayedSeconds(nameof(_HalfSecond), 0.5f); if (demo) _DemoFrame(); }

    public void Init()
    {
        if (ready) return;
        ready = true;
        int n = fuel.Length;
        if (wet == null || wet.Length != n)
        {
            wet = new byte[n];
            for (int i = 0; i < n; i++) wet[i] = rainWetsFuel ? (byte)Mathf.RoundToInt(Mathf.Clamp01(wetStart[i]) * 255f) : (byte)0;
        }
        burnFire = new int[n]; charV = new float[n]; emberV = new float[n]; shrinkV = new float[n]; shownWet = new byte[n]; fuelScale = new Vector3[n];
        for (int i = 0; i < n; i++) { burnFire[i] = -1; shownWet[i] = wet[i]; shrinkV[i] = 1f; if (fuelRend[i] != null) fuelScale[i] = fuelRend[i].transform.localScale; }
        mpb = new MaterialPropertyBlock();
        for (int i = 0; i < n; i++) Tint(i);
        Debug.Log("[Fire] manager ready: " + n + " fuel pieces, " + fires.Length + " fire sites, rain " + rain.ToString("F1"));
    }

    public override void OnDeserialization()
    {
        if (!ready) { Init(); }
        if (wet == null || wet.Length != fuel.Length) return;
        for (int i = 0; i < wet.Length; i++) if (wet[i] != shownWet[i]) { shownWet[i] = wet[i]; Tint(i); }
    }

    public float Wet(int i) { if (!ready) Init(); return wet[i] / 255f; }
    public bool Live(int i)
    {
        if (fuelWood != null && i < fuelWood.Length && fuelWood[i] != null && (!fuelWood[i].isLive || fuelWood[i].isSplit)) return false;
        return fuelRend[i] != null && fuelRend[i].gameObject.activeInHierarchy;
    }
    public bool Held(int i)
    {
        if (fuelWood != null && i < fuelWood.Length && fuelWood[i] != null && fuelWood[i].Held) return true;
        int lid = fuelLitter != null && i < fuelLitter.Length ? fuelLitter[i] : -1;
        if (lid >= 0 && litter != null && litter.HeldByAnyone(lid)) return true;   // synced hand state: remote holders too
        VRCPickup p = fuelPickup[i]; return p != null && p.IsHeld;
    }

    public void SetChar(int i, float c)
    {
        if (!ready) Init();
        if (Mathf.Abs(charV[i] - c) < 0.04f) return;
        charV[i] = c; Tint(i);
    }

    // a burning piece: how charred (0..1) and how bright its embers (0..1); the shader pulses them itself
    public void SetBurn(int i, float c, float e)
    {
        if (!ready) Init();
        if (Mathf.Abs(charV[i] - c) < 0.03f && Mathf.Abs(emberV[i] - e) < 0.05f) return;
        charV[i] = c; emberV[i] = e; Tint(i);
    }

    // out of the fire (taken out, put out, burnt up): the embers die, the char stays
    public void SetEmber(int i, float e)
    {
        if (!ready) Init();
        if (i < 0 || i >= emberV.Length || emberV[i] == e) return;
        emberV[i] = e; Tint(i);
    }

    // a pooled piece coming back as fresh wood (kindling split off a quarter): no char, no embers
    public void Fresh(Transform t)
    {
        if (!ready) Init();
        for (int i = 0; i < fuel.Length; i++)
        {
            if (fuel[i] != t) continue;
            charV[i] = 0f; emberV[i] = 0f; burnFire[i] = -1;
            Tint(i);
            return;
        }
    }

    // tinder shrinks a little as it burns away (1 whole .. 0.6 at the end)
    public void SetShrink(int i, float s)
    {
        if (!ready) Init();
        if (fuelRend[i] == null || Mathf.Abs(shrinkV[i] - s) < 0.02f) return;
        shrinkV[i] = s;
        fuelRend[i].transform.localScale = fuelScale[i] * s;
    }

    void Tint(int i)
    {
        if (fuelRend[i] == null) return;
        Color b = fuelBase[i];
        float w = wet[i] / 255f;
        // damp darkens a little; burning scorches it a little all over (Cor 12-02 #4: the fire starter blackens as it
        // burns) and the Fuel Char shader draws the char itself: black blotches that spread, cracks, embers (round 6 #30)
        Color c = Color.Lerp(Color.Lerp(b, new Color(b.r * 0.5f, b.g * 0.48f, b.b * 0.5f, 1f), w), new Color(0.07f, 0.062f, 0.055f, 1f), charV[i] * 0.3f);
        c.a = 1f;
        mpb.SetColor("_Color", c);
        mpb.SetFloat("_Char", charV[i]);
        mpb.SetFloat("_Ember", emberV[i]);
        fuelRend[i].SetPropertyBlock(mpb);
    }

    // a burnt-up piece disappears for everyone
    public void Consume(int i)
    {
        if (fuelTinder[i] != null) { fuelTinder[i].Consume(); return; }
        int lid = fuelLitter != null && i < fuelLitter.Length ? fuelLitter[i] : -1;
        if (lid >= 0 && litter != null)
        {
            // state 200 is no hand and no trash can: the litter chunk hides it for everyone (and late joiners)
            litter.Forget(lid);   // held here: let go first, so the drop can't report it back onto the ground
            litter.ChunkOf(lid).Report(lid % litter.perChunk, 200, fuel[i].position, fuel[i].rotation, false, 0);
            return;
        }
        WoodPiece w = fuelWood[i];
        if (w == null) return;
        w.Consume();
    }

    public bool Covered(Vector3 p)
    {
        return Physics.Raycast(p + Vector3.up * 0.3f, Vector3.up, 12f, coverMask, QueryTriggerInteraction.Ignore);
    }

    public bool InWater(Vector3 p)
    {
        for (int i = 0; i < waterSources.Length; i++) if (Vector3.Distance(p, waterSources[i].position) < waterRadius) return true;
        return false;
    }

    // inside the stone fire pit's ring
    public bool InPit(Vector3 p) { return HDist(p, pitPos) < pitRadius && Mathf.Abs(p.y - pitPos.y) < 1f; }

    public float HDist(Vector3 a, Vector3 b) { float x = a.x - b.x, z = a.z - b.z; return Mathf.Sqrt(x * x + z * z); }

    public Campfire FireNear(Vector3 p, float r)
    {
        Campfire best = null; float bd = r;
        for (int i = 0; i < fires.Length; i++)
        {
            if (!fires[i].lit) continue;
            float d = HDist(p, fires[i].pos);
            if (d < bd && Mathf.Abs(p.y - fires[i].pos.y) < 1.2f) { bd = d; best = fires[i]; }
        }
        return best;
    }

    public bool Ringed(Vector3 p)
    {
        if (HDist(p, pitPos) < pitRadius && Mathf.Abs(p.y - pitPos.y) < 1f) return true;
        int n = 0;
        for (int i = 0; i < rocks.Length; i++)
        {
            float d = HDist(p, rocks[i].position);
            if (d > 0.3f && d < 1.05f && Mathf.Abs(rocks[i].position.y - p.y) < 0.5f) n++;
        }
        return n >= 5;
    }

    // An igniter asks to light whatever is close to its flame or sparks.
    // strength 1 = sparks (tinder only), 2 = a flame (tinder, or dry enough sticks directly).
    public bool TryIgnite(Vector3 p, int strength, float radius)
    {
        if (!ready) Init();
        if (strength >= 2) IgniteLanterns(p);
        int best = -1; float bd = radius; bool sawDamp = false;
        for (int i = 0; i < fuel.Length; i++)
        {
            int k = fuelKind[i];
            if ((k > 3 && k != 7) || (k == 3 && strength < 2) || burnFire[i] >= 0) continue;
            if (!Live(i)) continue;
            float d = Vector3.Distance(p, fuel[i].position);
            if (d >= bd) continue;
            if (!DryEnough(i) || (k == 3 && Wet(i) > 0.3f)) { sawDamp = true; continue; }
            bd = d; best = i;
        }
        if (best < 0 || Held(best))
        {
            if (sawDamp) Fizzle(p);
            return false;
        }
        Vector3 at = fuel[best].position;
        Campfire f = null;
        // anywhere in the stone pit joins the fire already burning there (the whole ring is one fire)
        if (InPit(at)) for (int i = 0; i < fires.Length; i++) if (fires[i].lit && InPit(fires[i].pos)) { f = fires[i]; break; }
        if (f == null) f = FireNear(at, 1.0f);
        if (f == null)
        {
            // a free site: the one whose old ash bed is right here (the ash keeps growing), else one with no ash, else
            // the one with the least ash (that ash moves to the new spot and starts over)
            float bs = 1e9f;
            for (int i = 0; i < fires.Length; i++)
            {
                Campfire c = fires[i];
                if (c.lit) continue;
                float sc;
                if (c.ash > 0 && (HDist(at, c.pos) < 1f || (InPit(at) && InPit(c.pos)))) sc = 0f;
                else if (c.ash == 0) sc = 1f;
                else sc = 2f + c.ash / 255f;
                if (sc < bs) { bs = sc; f = c; }
            }
            if (f == null) { Debug.Log("[Fire] no free fire site"); return false; }
        }
        f.Ignite(best);
        return true;
    }

    // ---- wooden lanterns (r28) ------------------------------------------------------------------------------
    float Reach() { return lanternReach > 0.01f ? lanternReach : 0.12f; }

    // a flame at p (a match head, the lighter's tip): lights any unlit lantern whose wick is within reach
    void IgniteLanterns(Vector3 p)
    {
        if (lanterns == null) return;
        float r2 = Reach() * Reach();
        for (int i = 0; i < lanterns.Length; i++)
        {
            CampLantern l = lanterns[i];
            if (l == null || l.lit || !l.gameObject.activeInHierarchy) continue;
            if ((l.Wick() - p).sqrMagnitude < r2) l._Ignite();
        }
    }

    // twice a second: each unlit lantern this client owns (the holder, or whoever last had it) catches from a campfire's
    // flames, a burning piece or another lit lantern at its wick
    void LanternTick()
    {
        if (lanterns == null || lanterns.Length == 0) return;
        bool anyFire = false;
        for (int f = 0; f < fires.Length; f++) if (fires[f] != null && fires[f].lit) { anyFire = true; break; }
        float r2 = Reach() * Reach();
        for (int i = 0; i < lanterns.Length; i++)
        {
            CampLantern l = lanterns[i];
            if (l == null || l.lit || !l.gameObject.activeInHierarchy || !Networking.IsOwner(l.gameObject)) continue;
            Vector3 w = l.Wick();
            if (anyFire && InFlame(w)) { l._Ignite(); continue; }
            for (int j = 0; j < lanterns.Length; j++)
            {
                CampLantern o = lanterns[j];
                if (j == i || o == null || !o.lit || !o.gameObject.activeInHierarchy) continue;
                if ((o.Wick() - w).sqrMagnitude < r2) { l._Ignite(); break; }
            }
        }
    }

    // is w in a lit fire's flames (over its middle, up to about the flame's height) or by a burning piece?
    public bool InFlame(Vector3 w)
    {
        Campfire f = FireNear(w, 1.6f);
        if (f == null) return false;
        if (f.heat > 3f)
        {
            float size = 0.1f + 1.3f * Mathf.Pow(Mathf.Clamp01(f.heat / 100f), 0.7f);   // as Campfire draws its flames
            float dy = w.y - f.pos.y;
            if (HDist(w, f.pos) < Mathf.Max(0.15f, 0.25f * size) && dy > -0.05f && dy < 0.1f + 0.45f * size) return true;
        }
        // a burning piece (a stick poking out of the fire, held or not): its bounds box within reach of the wick
        int n = fuel.Length; float r = Reach();
        for (int i = 0; i < n; i++)
        {
            if (burnFire[i] < 0 || fuelRend[i] == null) continue;
            Bounds b = fuelRend[i].bounds;
            Vector3 c = b.center, e = b.extents;
            float dx = Mathf.Abs(w.x - c.x) - e.x, dyb = Mathf.Abs(w.y - c.y) - e.y, dz = Mathf.Abs(w.z - c.z) - e.z;
            if (dx < r && dyb < r && dz < r)
            {
                dx = Mathf.Max(dx, 0f); dyb = Mathf.Max(dyb, 0f); dz = Mathf.Max(dz, 0f);
                if (dx * dx + dyb * dyb + dz * dz < r * r) return true;
            }
        }
        return false;
    }

    // play a one-shot here on this client (every client calls this itself when it sees the synced change)
    public void Sfx(int kind, Vector3 p, float gain)
    {
        if (sfxPool == null || sfxPool.Length == 0 || sfxClips == null) return;
        if (kind == SfxStake) kind += Random.Range(0, 3);
        if (kind < 0 || kind >= sfxClips.Length || sfxClips[kind] == null) return;
        AudioSource a = sfxPool[sfxAt]; sfxAt = (sfxAt + 1) % sfxPool.Length;
        a.transform.position = p;
        a.clip = sfxClips[kind];
        a.pitch = Random.Range(0.93f, 1.07f);
        a.volume = Mathf.Clamp01(gain * (sfxVolume != null && kind < sfxVolume.Length ? sfxVolume[kind] : 1f)) * volGain;
        a.Play();
        if (demo) Debug.Log("[Fire] sfx " + kind + " gain " + gain.ToString("F2"));
    }

    public void Sparks(Vector3 p) { if (sparkFx != null) { sparkFx.transform.position = p; sparkFx.Emit(14); } }
    public void Fizzle(Vector3 p) { if (fizzleFx != null) { fizzleFx.transform.position = p; fizzleFx.Emit(3); } }
    public void DirtPuff(Vector3 p) { if (dirtFx != null) { dirtFx.transform.position = p; dirtFx.Emit(16); } }

    // r10 (12-06): no Update. The wet tick (1 Hz, owner) and the lantern tick (2 Hz) run on delayed events; the
    // scripted demo (test exports only) keeps per-frame steps through _DemoFrame.
    public void _HalfSecond()
    {
        SendCustomEventDelayedSeconds(nameof(_HalfSecond), 0.5f);
        if (!ready) Init();
        if (Networking.IsOwner(gameObject))
        {
            wetT += 0.5f; sendT += 0.5f;
            if (wetT >= 1f) { wetT = 0f; WetTick(); }
            if (dirty && sendT >= 10f) { sendT = 0f; dirty = false; RequestSerialization(); }
        }
        LanternTick();
    }

    public void _DemoFrame()
    {
        if (!demo) return;
        if (Networking.IsMaster) RunDemo();
        SendCustomEventDelayedFrames(nameof(_DemoFrame), 1);
    }

    // 20 pieces a second: out in the rain a piece gets damp, under cover it dries slowly, by a fire it dries fast
    // (within 2.8 m: the camp woodpile beside the pit dries while the fire burns)
    void WetTick()
    {
        int n = fuel.Length;
        if (n == 0) return;
        float cycle = n / 20f;
        for (int s = 0; s < 20; s++)
        {
            int i = wetAt; wetAt = (wetAt + 1) % n;
            if (!Live(i)) continue;
            float w = wet[i] / 255f, d;
            Vector3 p = fuel[i].position;
            bool byFire = false;
            for (int f = 0; f < fires.Length; f++) if (fires[f].lit && fires[f].heat > 15f && HDist(p, fires[f].pos) < 2.8f) { byFire = true; break; }
            if (burnFire[i] >= 0) d = -1f;
            else if (byFire) d = -cycle / 60f;
            else if (!rainWetsFuel || rain <= 0.05f || Covered(p)) d = -cycle / 300f;
            else
            {
                int k = fuelKind[i];
                d = rain * cycle / 400f * (k == 2 ? 8f : (k == 7 ? 4f : (k == 1 ? 2f : 1f)));
            }
            byte nb = (byte)Mathf.RoundToInt(Mathf.Clamp01(w + d) * 255f);
            if (nb != wet[i]) { wet[i] = nb; shownWet[i] = nb; dirty = true; Tint(i); }
        }
    }

    // ---- scripted test (batch export with -fireDemo): builds and lights a fire with no hands, logging as it goes
    int FirstOf(int kind, int skip)
    {
        for (int i = 0; i < fuel.Length; i++) if (fuelKind[i] == kind && Live(i) && burnFire[i] < 0) { if (skip == 0) return i; skip--; }
        return -1;
    }

    void Put(int i, Vector3 p)
    {
        if (i < 0) return;
        Networking.SetOwner(Networking.LocalPlayer, fuel[i].gameObject);
        Rigidbody rb = fuel[i].GetComponent<Rigidbody>();
        if (rb != null) { rb.velocity = Vector3.zero; rb.isKinematic = true; }
        fuel[i].position = p;
    }

    // demo camera (only with -fireDemo): for each still, puts the local player where the kit under the tarp (seen
    // from behind, clear of the chop block) or the demo fire is in view, and holds 4 s against the CampTour, logging
    // "[Fire] demo cam N name" so a script can grab stills. (A scene camera cannot take over the VRChat view, so the
    // shots are eye height, about 1.6 m, looking level.)
    int camStep; float camUntil; Vector3 camPos; Quaternion camRot;
    float ftSum; int ftN;
    const int CamShots = 7;
    float CamTime(int s) { return s == 0 ? 5f : (s == 1 ? 18f : (s == 2 ? 30f : (s == 3 ? 60f : (s == 4 ? 100f : (s == 5 ? 125f : 140f))))); }
    string CamName(int s) { return s == 0 ? "kit" : (s == 1 ? "just_lit" : (s == 2 ? "stick_fire" : (s == 3 ? "log_fire" : (s == 4 ? "logs_coals" : (s == 5 ? "after_water" : "after_dirt"))))); }

    void DemoCam()
    {
        VRCPlayerApi me = Networking.LocalPlayer;
        if (me == null) return;
        if (camStep < CamShots && demoT >= CamTime(camStep))
        {
            Vector3 look, from;
            if (camStep == 0)
            {
                // the kit's middle, from the first fire starter (still in the kit at t=5), seen from behind the kit
                look = fuel[FirstOf(0, 0)].position + new Vector3(0.75f, 0f, -0.7f);
                from = new Vector3(0.3f, 0f, -2.8f);
            }
            else
            {
                look = demoSpot;
                from = new Vector3(-0.63f, 0f, -0.78f) * (camStep <= 2 ? 2.7f : 3.2f);   // 2.7 m is as close as the fire stays in a level view
            }
            Vector3 p = look + from;
            RaycastHit hit;
            if (Physics.Raycast(new Vector3(p.x, look.y + 1.5f, p.z), Vector3.down, out hit, 6f, coverMask, QueryTriggerInteraction.Ignore)) p = hit.point; else p.y = look.y;
            camPos = p;
            camRot = Quaternion.LookRotation(new Vector3(-from.x, 0f, -from.z));
            camUntil = demoT + 4f;
            me.TeleportTo(camPos, camRot);
            Debug.Log("[Fire] demo cam " + camStep + " " + CamName(camStep));
            camStep++;
        }
        else if (demoT < camUntil && Vector3.Distance(me.GetPosition(), camPos) > 0.5f) me.TeleportTo(camPos, camRot);
    }

    void RunDemo()
    {
        demoT += Time.deltaTime; demoLogT += Time.deltaTime;
        DemoCam();
        ftSum += Time.unscaledDeltaTime; ftN++;
        if (demoLogT >= 5f && demoStep > 0)
        {
            demoLogT = 0f;
            Debug.Log("[Fire] demo t=" + demoT.ToString("F0") + " frame " + (ftSum / Mathf.Max(1, ftN) * 1000f).ToString("F1") + " ms");
            ftSum = 0f; ftN = 0;
            for (int f = 0; f < fires.Length; f++) if (fires[f].lit) Debug.Log("[Fire] demo t=" + demoT.ToString("F0") + " " + fires[f].Describe());
        }
        if (demoStep == 0 && demoT > 12f)
        {
            demoSpot = pitPos + new Vector3(3f, 0f, 3f);
            RaycastHit hit;
            if (Physics.Raycast(demoSpot + Vector3.up * 3f, Vector3.down, out hit, 8f, coverMask, QueryTriggerInteraction.Ignore)) demoSpot = hit.point;
            Put(FirstOf(0, 0), demoSpot + Vector3.up * 0.03f);
            for (int s = 0; s < 5; s++) Put(FirstOf(3, s), demoSpot + new Vector3(0.12f * Mathf.Cos(s * 1.26f), 0.05f, 0.12f * Mathf.Sin(s * 1.26f)));
            // two sheets torn off the kitchen roll, tucked against the starter
            if (towel != null)
            {
                FireTinder a = towel.DemoTear(demoSpot + new Vector3(-0.07f, 0.04f, 0.06f));
                FireTinder b = towel.DemoTear(demoSpot + new Vector3(-0.07f, 0.04f, -0.06f));
                for (int i = 0; i < fuel.Length; i++) { if (a != null && fuelTinder[i] == a) demoSheetA = i; if (b != null && fuelTinder[i] == b) demoSheetB = i; }
                if (demoSheetA >= 0) Put(demoSheetA, demoSpot + new Vector3(-0.07f, 0.04f, 0.06f));
                if (demoSheetB >= 0) Put(demoSheetB, demoSpot + new Vector3(-0.07f, 0.04f, -0.06f));
            }
            Debug.Log("[Fire] demo: laid a fire starter, 5 sticks and 2 torn towel sheets (" + demoSheetA + ", " + demoSheetB + ")");
            demoStep++;
        }
        else if (demoStep == 1 && demoT > 14f)
        {
            bool sparks = TryIgnite(demoSpot + new Vector3(0.12f, 0.05f, 0f), 1, 0.1f);
            bool flame = TryIgnite(demoSpot + Vector3.up * 0.03f, 2, 0.15f);
            Debug.Log("[Fire] demo: sparks on a stick caught=" + sparks + " (expect False), flame on the starter caught=" + flame + " (expect True)");
            demoStep++;
        }
        if (!demoSheetsLogged && demoT > 24f && demoStep >= 2)
        {
            demoSheetsLogged = true;
            bool ca = demoSheetA >= 0 && (burnFire[demoSheetA] >= 0 || !Live(demoSheetA));
            bool cb = demoSheetB >= 0 && (burnFire[demoSheetB] >= 0 || !Live(demoSheetB));
            Debug.Log("[Fire] demo: torn sheets caught " + ca + " " + cb + " (expect True True)");
        }
        if (demoStep == 2 && demoT > 45f)
        {
            int r = FirstOf(6, 0);
            if (r >= 0 && fuelWood[r] != null)
            {
                WoodPiece round = fuelWood[r];
                WoodPiece[] halves = round.splitInto;
                round.Split(Vector3.down);
                int q = 0;
                for (int h = 0; h < halves.Length; h++)
                {
                    WoodPiece[] quarters = halves[h].splitInto;
                    halves[h].Split(Vector3.down);
                    for (int k = 0; k < quarters.Length; k++)
                    {
                        Rigidbody rb = quarters[k].GetComponent<Rigidbody>();
                        if (rb != null) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; rb.isKinematic = true; }
                        quarters[k].transform.position = demoSpot + new Vector3(0.18f * Mathf.Cos(q * 1.57f), 0.12f, 0.18f * Mathf.Sin(q * 1.57f));
                        q++;
                    }
                }
                Put(FirstOf(6, 0), demoSpot + new Vector3(0f, 0.3f, 0.3f));
                Debug.Log("[Fire] demo: split a round into " + q + " quarters and laid them on, plus one whole round (expect it never to catch)");
            }
            else Debug.Log("[Fire] demo: no round to split");
            demoStep++;
        }
        else if (demoStep == 3 && demoT > 120f)
        {
            Campfire f = FireNear(demoSpot, 1.5f);
            if (f != null) { f.Douse(40f, false); Debug.Log("[Fire] demo: half a bucket of water -> " + f.Describe()); }
            demoStep++;
        }
        else if (demoStep == 4 && demoT > 135f)
        {
            Campfire f = FireNear(demoSpot, 1.5f);
            if (f != null) { f.Douse(300f, true); Debug.Log("[Fire] demo: buried in dirt -> " + f.Describe()); }
            demoStep++;
        }
        else if (demoStep == 5 && demoT > 145f)
        {
            Debug.Log("[Fire] demo done, fire still lit=" + (FireNear(demoSpot, 1.5f) != null) + " (expect False)");
            demoStep++;
        }
    }
}
