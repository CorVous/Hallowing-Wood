using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRCLightVolumes;

// One fire site from the pool. A fire is whatever is burning in it: up to 16 pieces at once, each with its own time
// left. One number, heat, decides what can catch: tinder catches from an igniter, sticks from burning tinder, split
// logs only from a good stick fire. Heat chases the summed power of the burning pieces (plus coals, minus rain). Logs
// leave coals, which keep some heat for cooking and for relighting sticks.
// What counts as "in the fire" (Cor 12-02 #3: only one of a pile of sticks burned): a fire in the stone pit takes
// everything lying inside the pit ring (FireManager.pitRadius round the pit's centre, not just round the spot the
// tinder was lit); a fire on open ground takes Radius() round where it started. Anything touching a burning piece
// (bounds within about 0.35 m) catches from it too, at a lower heat than the fire as a whole needs, so fire creeps
// along a pile of sticks and out to a log poking over the ring.
// Ash (Cor 12-02 #5): a bed of grey ash and a few charred bits grow slowly under a fire that has really burned, and
// stay after it goes out; one synced byte. Round 6 #31 ("way too fast, it should only be complete after a full fire"):
// nothing for the first 3 minutes, full only after about 35 minutes of a good fire (a normal fire: tinder, sticks, a
// split round or two, fed for half an hour); a small fire counts for less.
// Char and embers (round 6 #30): everything burning chars a little more each moment of its burn and glows (FireManager
// SetBurn, drawn by the Fuel Char shader); out of the fire the glow dies and the char stays.
// Rain (Cor 12-02 #5): an uncovered fire in the rain hisses now and then and puffs steam, more in heavier rain and
// on a hotter fire (local to each client, nothing synced; the rain itself is FireManager.rain from the camp board).
// The owner runs the rules twice a second and syncs once a second; everyone draws flames, smoke, glow, ash and char.
// Firelight (Cor 12-03 r31, "do the campfires put out light? Because they should"): the old glow was a Unity point light
// only. The world's ground, props and fog read VRC Light Volumes lights, and Unity lights never reach the fog, so it
// barely showed. Now the fire's light is `fireLight`, a dynamic Light Volumes point light under vis (on only while the
// fire burns, like a lantern's), warm, flickering with the flames and scaled by the fire's heat and coals; it lights the
// ground, the people and props around the fire and the smoke and fog over it. Its intensity is re-sent 20 times a
// second, not every frame (each change re-ranges the light). The Unity light `glow` stays, culled to the player layers,
// for avatars whose shaders don't read Light Volumes.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class Campfire : UdonSharpBehaviour
{
    public FireManager manager;
    public int index;
    public GameObject vis;
    public ParticleSystem flame, smoke;
    public Transform flameRoot, coalDisc, scorch;    // scorch: the old ground decal, no longer drawn (kept hidden, may be null)
    public Renderer coalRend;
    public Light glow;                             // Unity light: avatars only (culling mask set by R9LightSound)
    public float glowScale = 1.5f;                 // r31: the Unity glow's intensity x this
    public PointLightVolumeInstance fireLight;     // r31: the firelight everything else sees (under vis)
    public float fireLightFull = 50f;              // its Intensity on a full fire (heat 100); set by R9LightSound
    public AudioSource crackleSmall, crackleBig;   // looping, under vis (so they stop when the fire is out)
    public float volGain = 1f;                     // the player's Camp volume (set by CampVolume): times the crackle
    public float rainDrain = 8f, coalHeat = 22f, coalLife = 480f;
    // ash bed: outside vis, so it stays after the fire is out
    public Transform ashBed;                       // a low mound, diameter 1 and peak 1.5 in its mesh
    public Renderer ashRend;
    public Transform[] debris;                     // small charred chunks, shown one by one as the ash grows
    public ParticleSystem steam;                   // under vis: rain on a hot fire
    public float ashStart = 180f, ashFull = 2100f; // seconds of real burning (at a good heat) before ash shows / when it is full

    [UdonSynced] public bool lit;
    [UdonSynced] public Vector3 pos;
    [UdonSynced] public float heat;
    [UdonSynced] public float coals;
    [UdonSynced] public bool ringed;
    [UdonSynced] public bool smolder;      // something in the fire is too big or too damp to catch yet: extra smoke
    [UdonSynced] public byte ash;          // 0 none .. 255 a full bed
    [UdonSynced] int[] bIdx;
    [UdonSynced] float[] bLeft;

    const int Slots = 16;
    int[] shown; bool ready, shownLit, sawSmolder;
    float simT, sendT, visT, ringT, shownHeat, heardHeat;
    int scanAt;
    MaterialPropertyBlock mpb, ashMpb;
    float burnSec;                          // owner: seconds of real burning behind the ash level
    int shownAsh = -1; bool openSky; float coverT;
    Vector3[] bC; float[] bE;               // owner, per Sim tick: the burning pieces' bounds centres and half sizes
    float lightT;                           // r31: time to the next firelight update

    void Start() { Init(); TickOn(); }

    void Init()
    {
        if (ready) return;
        ready = true;
        if (bIdx == null || bIdx.Length != Slots)
        {
            bIdx = new int[Slots]; bLeft = new float[Slots];
            for (int s = 0; s < Slots; s++) bIdx[s] = -1;
        }
        shown = new int[Slots];
        for (int s = 0; s < Slots; s++) shown[s] = -1;
        bC = new Vector3[Slots]; bE = new float[Slots];
        mpb = new MaterialPropertyBlock(); ashMpb = new MaterialPropertyBlock();
        vis.SetActive(false);
        if (scorch != null) scorch.gameObject.SetActive(false);
        ShowAsh();
    }

    public float Radius() { return ringed ? 0.5f : 0.75f; }

    // in the stone pit: the whole ring is the fire
    public bool InPit() { return manager.InPit(pos); }

    // the part of the ground that counts as this fire: the pit ring, or Radius() round the fire (set once per Sim tick)
    Vector3 zc; float zr;
    void Zone()
    {
        if (manager.InPit(pos)) { zc = manager.pitPos; zr = manager.pitRadius; }
        else { zc = pos; zr = Radius(); }
    }

    // how far p lies outside that zone (0 or less: inside)
    float ZoneOut(Vector3 p)
    {
        float x = p.x - zc.x, z = p.z - zc.z;
        return Mathf.Sqrt(x * x + z * z) - zr;
    }

    public int Burning()
    {
        int n = 0;
        if (bIdx == null) return 0;
        for (int s = 0; s < bIdx.Length; s++) if (bIdx[s] >= 0) n++;
        return n;
    }

    public string Describe()
    {
        return "fire " + index + " heat=" + heat.ToString("F0") + " coals=" + coals.ToString("F2") + " burning=" + Burning() + " ringed=" + ringed + " pit=" + InPit() + " smolder=" + smolder + " ash=" + ash + " lit=" + lit;
    }

    // 1 right at the fire, falling to 0 at about three radii; for the cooking system
    public float HeatAt(Vector3 p)
    {
        if (!lit) return 0f;
        float d = manager.HDist(p, pos), r = Radius();
        float k = Mathf.Clamp01(Mathf.Max(heat / 60f, coals * 0.6f));
        if (Mathf.Abs(p.y - pos.y) > 0.9f) return 0f;
        if (d < r) return k;
        return k * Mathf.Clamp01(1f - (d - r) / (2f * r));
    }

    void Own() { if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }

    int FreeSlot() { for (int s = 0; s < Slots; s++) if (bIdx[s] < 0) return s; return -1; }

    bool Add(int i)
    {
        int s = FreeSlot();
        if (s < 0) return false;
        bIdx[s] = i; bLeft[s] = manager.BurnTime(manager.fuelKind[i]);
        manager.burnFire[i] = index; shown[s] = i;
        Bounds b = manager.fuelRend[i].bounds;
        bC[s] = b.center; bE[s] = Mathf.Max(b.extents.x, b.extents.z);
        return true;
    }

    float AshSec() { return ash > 0 ? ashStart + ash / 255f * (ashFull - ashStart) : 0f; }

    // an igniter lit piece i: start a fire there, or add it to this fire
    public void Ignite(int i)
    {
        Init(); Own();
        if (!lit)
        {
            Vector3 p = manager.fuel[i].position;
            RaycastHit hit;
            if (Physics.Raycast(p + Vector3.up * 0.3f, Vector3.down, out hit, 1.5f, manager.coverMask, QueryTriggerInteraction.Ignore)) p = hit.point;
            // relit on its own old ash bed: the ash carries on growing; anywhere else this site's old ash is gone
            bool sameBed = ash > 0 && (manager.HDist(p, pos) < 1f || (manager.InPit(p) && manager.InPit(pos)));
            if (!sameBed) { ash = 0; burnSec = 0f; }
            else if (burnSec < AshSec()) burnSec = AshSec();
            lit = true; heat = 0f; coals = 0f; smolder = false; TickOn();
            pos = p;
            for (int s = 0; s < Slots; s++) bIdx[s] = -1;
            ringed = manager.Ringed(pos);
            Debug.Log("[Fire] new fire " + index + " at " + pos.ToString("F1") + " ringed=" + ringed + " pit=" + manager.InPit(pos) + " ash=" + ash);
        }
        if (Add(i)) Debug.Log("[Fire] fire " + index + " lit kind " + manager.fuelKind[i]);
        RequestSerialization();
    }

    // water or dirt poured on. Without a rock ring a fire is spread thin and goes out more easily.
    public void Douse(float amount, bool dirt)
    {
        if (!lit) return;
        Init(); Own();
        if (!ringed) amount *= 1.6f;
        heat = Mathf.Max(0f, heat - amount);
        coals = Mathf.Max(0f, coals - amount / (dirt ? 40f : 150f));   // dirt smothers the coal bed, water cools some of it
        for (int s = 0; s < Slots; s++)
        {
            int i = bIdx[s];
            if (i < 0) continue;
            int k = manager.fuelKind[i];
            if (heat <= 0.5f || manager.Need(k) > heat + 10f) Release(s);
        }
        if (heat <= 0.5f && coals < 0.02f) Out("put out");
        RequestSerialization();
    }

    void Release(int s)
    {
        int i = bIdx[s];
        if (i >= 0 && manager.burnFire[i] == index) manager.burnFire[i] = -1;
        if (i >= 0) manager.SetEmber(i, 0f);
        bIdx[s] = -1; shown[s] = -1;
    }

    void Out(string why)
    {
        for (int s = 0; s < Slots; s++) Release(s);
        lit = false; heat = 0f; coals = 0f; smolder = false;
        Debug.Log("[Fire] fire " + index + " is out: " + why + " (ash " + ash + ")");
    }

    // does p lie within about 0.35 m of something burning in this fire? (bounds centres, less half their sizes)
    bool Touching(Vector3 c, float e)
    {
        for (int s = 0; s < Slots; s++)
        {
            if (bIdx[s] < 0) continue;
            float d = 0.35f + 0.5f * (e + bE[s]);
            if ((bC[s] - c).sqrMagnitude < d * d) return true;
        }
        return false;
    }

    void Sim(float dt)
    {
        if (ash > 0 && burnSec < AshSec() - 3f) burnSec = AshSec();   // took over from another owner
        Zone();
        float target = 0f; int n = 0;
        for (int s = 0; s < Slots; s++)
        {
            int i = bIdx[s];
            if (i < 0) continue;
            int k = manager.fuelKind[i];
            Vector3 fp = manager.fuel[i].position;
            if (!manager.Live(i) || ZoneOut(fp) > 0.5f || Mathf.Abs(fp.y - pos.y) > 1f) { Release(s); continue; }   // taken out of the fire
            bLeft[s] -= dt * (ringed ? 0.75f : 1f);
            if (bLeft[s] <= 0f)
            {
                if (k >= 4 && k <= 6) coals = Mathf.Min(1f, coals + 0.1f); else if (k == 3) coals = Mathf.Min(1f, coals + 0.04f);
                Release(s);
                manager.Consume(i);
                Debug.Log("[Fire] fire " + index + " burnt up kind " + k);
                continue;
            }
            Bounds b = manager.fuelRend[i].bounds;
            bC[s] = b.center; bE[s] = Mathf.Max(b.extents.x, b.extents.z);
            target += manager.Power(k); n++;
            if (k >= 4 && k <= 6) coals = Mathf.Min(1f, coals + dt / 240f);   // burning logs build a coal bed
        }
        target += coals * coalHeat;
        if (target > 60f) target = 60f + (target - 60f) * 0.3f;   // diminishing returns: more wood mostly burns longer, not hotter
        if (ringed) target *= 1.2f;
        bool open = manager.rain > 0.05f && !manager.Covered(pos + Vector3.up * 0.7f);
        if (open) target -= rainDrain * manager.rain;
        target = Mathf.Clamp(target, 0f, 100f);
        heat = Mathf.MoveTowards(heat, target, (target > heat ? 4f : 2.5f) * dt);
        coals = Mathf.Max(0f, coals - dt / coalLife * (open ? 2f : 1f));

        // ash: only real burning counts (a hotter fire makes it faster); 0 until ashStart, full at ashFull
        if (n > 0 && heat > 8f)
        {
            burnSec += dt * Mathf.Clamp(heat / 60f, 0.2f, 1f);
            int a = Mathf.RoundToInt(Mathf.Clamp01((burnSec - ashStart) / (ashFull - ashStart)) * 255f);
            if (a > ash) ash = (byte)a;
        }

        // what else can catch now? (a slice of the fuel list each time; every piece about once a second)
        // (the manager's arrays fetched once: reading another behaviour's field costs far more than a local array read)
        Transform[] fuel = manager.fuel; int[] bf = manager.burnFire; int[] kinds = manager.fuelKind; Renderer[] rends = manager.fuelRend;
        int total = fuel.Length;
        for (int c = 0; c < 80 && total > 0; c++)
        {
            int i = scanAt; scanAt++;
            if (scanAt >= total) { scanAt = 0; smolder = sawSmolder; sawSmolder = false; }
            if (bf[i] >= 0 || rends[i] == null) continue;
            Vector3 p = fuel[i].position;
            float zo = ZoneOut(p);
            if (zo > 0.45f || Mathf.Abs(p.y - pos.y) > 0.6f) continue;   // nowhere near (cheap test first)
            if (!manager.Live(i) || manager.Held(i)) continue;
            int k = kinds[i];
            Bounds pb = rends[i].bounds;
            bool inside = zo <= 0f || ZoneOut(pb.center) <= 0f;   // a log's origin is one end: its middle counts too
            bool touch = Touching(pb.center, Mathf.Max(pb.extents.x, pb.extents.z));
            if (!inside && !touch) continue;
            float need = manager.Need(k) * (1f + 0.6f * manager.Wet(i));
            bool small = k <= 3 || k == 7;
            if (touch) need *= small ? 0.6f : 0.85f;           // flame on flame: catches from its burning neighbour
            if ((k <= 5 || k == 7) && manager.DryEnough(i) && heat >= need)
            {
                if (Add(i)) Debug.Log("[Fire] fire " + index + " caught kind " + k + " at heat " + heat.ToString("F0") + (inside ? "" : " (from a neighbour)"));
                else { sawSmolder = true; break; }   // all slots busy: try again next time round
            }
            else if (inside) sawSmolder = true;
        }

        ringT += dt;
        if (ringT >= 4f) { ringT = 0f; ringed = manager.Ringed(pos); }
        if (n == 0 && heat <= 0.5f && coals < 0.02f) Out("burnt out");
        sendT += dt;
        if (sendT >= 1f || !lit) { sendT = 0f; RequestSerialization(); }
    }

    public override void OnDeserialization() { Init(); if (lit) TickOn(); }

    // r10 (12-06): per-frame work (flicker, heat) only while lit, through ItemTick; unlit, the ash looks run 5 times a
    // second on a delayed event
    [HideInInspector] public ItemTick tick;
    bool slowLoop;
    void TickOn() { if (tick != null && !tick.enabled) tick.enabled = true; }
    public void _SlowLoop()
    {
        if (tick != null && tick.enabled) { slowLoop = false; return; }
        if (!ready) Init();
        Slow();
        SendCustomEventDelayedSeconds(nameof(_SlowLoop), 0.2f);
    }

    // was Update (r10)
    public void _Tick()
    {
        if (!ready) Init();
        float dt = Time.deltaTime;
        if (lit && Networking.IsOwner(gameObject))
        {
            simT += dt;
            if (simT >= 0.5f) { Sim(simT); simT = 0f; }
        }
        visT += dt;
        if (visT >= 0.2f) { visT = 0f; Slow(); }
        if (!lit)
        {
            if (tick != null) { tick.enabled = false; if (!slowLoop) { slowLoop = true; SendCustomEventDelayedSeconds(nameof(_SlowLoop), 0.2f); } }
            return;
        }
        shownHeat = Mathf.MoveTowards(shownHeat, heat, 10f * dt);
        float flick = 0.8f + 0.4f * Mathf.PerlinNoise(Time.time * 7f, index * 3.1f);
        glow.intensity = (shownHeat / 100f * 4f + coals * 0.6f) * flick * glowScale;
        lightT -= dt;
        if (lightT <= 0f && fireLight != null)
        {
            lightT = 0.05f;
            // a small fire already lights the ground round it (square root of the heat), coals alone a dim glow
            float k = Mathf.Sqrt(Mathf.Clamp01(shownHeat / 100f + coals * 0.15f));
            float v = fireLightFull * k * flick;
            // never 0 while lit (an Intensity of 0 takes the light out of the manager until it changes again)
            if (v < 0.01f) v = 0.01f;
            if (fireLight.Intensity != v) fireLight.Intensity = v;
        }
    }

    // the ash bed and its charred bits follow the synced level (shown whether the fire is lit or not)
    void ShowAsh()
    {
        if (ashBed == null) return;
        if (ash > 0 && transform.position != pos) transform.position = pos;
        if (shownAsh == ash) return;
        shownAsh = ash;
        float a = ash / 255f;
        ashBed.gameObject.SetActive(ash > 0);
        if (ash > 0)
        {
            float d = 0.35f + 0.7f * a;                 // 0.35 m across when it first shows, about a metre when full
            float h = 0.008f + 0.03f * a;               // 1 to 4 cm high in the middle
            ashBed.localScale = new Vector3(d, h / 1.5f, d);
            if (ashRend != null)
            {
                // fresh ash is sooty and dark; a deep bed is pale grey
                float g = Mathf.Lerp(0.45f, 1f, Mathf.Clamp01(a * 1.6f));
                ashMpb.SetColor("_Color", new Color(g, g, g, 1f));
                ashRend.SetPropertyBlock(ashMpb);
            }
        }
        if (debris != null)
            for (int j = 0; j < debris.Length; j++)
                if (debris[j] != null) debris[j].gameObject.SetActive(a >= (j + 1f) / (debris.Length + 1f));
    }

    // five times a second: everything that does not need to be smooth
    void Slow()
    {
        ShowAsh();
        if (shownLit != lit)
        {
            shownLit = lit;
            vis.SetActive(lit);
            if (lit) { manager.Sfx(FireManager.SfxIgnite, pos, 1f); heardHeat = heat; coverT = 0f; }
            else if (heardHeat > 4f) manager.Sfx(FireManager.SfxHiss, transform.position, 1f);   // put out while still hot
            if (!lit) { for (int s = 0; s < Slots; s++) { if (shown[s] >= 0) { if (manager.burnFire[shown[s]] == index) manager.burnFire[shown[s]] = -1; manager.SetEmber(shown[s], 0f); } shown[s] = -1; } shownHeat = 0f; }
        }
        if (!lit) return;
        transform.position = pos;
        // water or dirt knocks heat down far faster than rain or burning out: hiss
        if (heardHeat - heat > 6f) manager.Sfx(FireManager.SfxHiss, pos + Vector3.up * 0.1f, Mathf.Clamp01((heardHeat - heat) / 30f + 0.4f));
        heardHeat = heat;
        float h0 = shownHeat;
        for (int s = 0; s < Slots; s++)
        {
            int i = bIdx[s];
            if (shown[s] != i)
            {
                if (shown[s] >= 0) { if (manager.burnFire[shown[s]] == index) manager.burnFire[shown[s]] = -1; manager.SetEmber(shown[s], 0f); }
                if (i >= 0) manager.burnFire[i] = index;
                shown[s] = i;
            }
            if (i < 0) continue;
            float prog = Mathf.Clamp01(1f - bLeft[s] / Mathf.Max(1f, manager.BurnTime(manager.fuelKind[i])));
            // embers come up over the first part of a burn, brighter on a hotter fire (the shader makes them breathe)
            float ember = Mathf.Clamp01(prog * 5f) * Mathf.Clamp(0.4f + h0 / 70f, 0.4f, 1f);
            if (manager.fuelTinder[i] != null)
            {
                // a fire starter / paper towel blackens through its burn and shrinks a little at the end (Cor 12-02 #4)
                manager.SetBurn(i, Mathf.Clamp01(0.15f + prog * 1.05f), ember);
                manager.SetShrink(i, 1f - 0.4f * Mathf.SmoothStep(0f, 1f, (prog - 0.6f) / 0.4f));
            }
            // wood and cardboard: the char creeps in from the start of the burn and is all black near the end
            else manager.SetBurn(i, Mathf.Clamp01(0.1f + prog * 1.1f), ember);
        }
        float h = shownHeat;
        ParticleSystem.EmissionModule fe = flame.emission;
        fe.rateOverTimeMultiplier = h > 1f ? 14f + h * 0.6f : 0f;
        // tiny at heat 5, modest at 25 (one fire starter), full at 100
        float size = 0.1f + 1.3f * Mathf.Pow(Mathf.Clamp01(h / 100f), 0.7f);
        float wide = ringed ? 0.85f : 1.15f;
        flameRoot.localScale = new Vector3(size * wide, size * (ringed ? 1.15f : 0.95f), size * wide);
        glow.range = 5f + h * 0.04f;
        ParticleSystem.EmissionModule se = smoke.emission;
        se.rateOverTimeMultiplier = (smolder ? 7f : 0f) + h * 0.05f + ((h < 3f && coals > 0.05f) ? 1.5f : 0f);
        // the glowing coal bed shows only once there are coals (no dark disc under a fire-starter fire)
        float r = Radius();
        bool showCoals = coals > 0.03f;
        if (coalDisc.gameObject.activeSelf != showCoals) coalDisc.gameObject.SetActive(showCoals);
        if (showCoals)
        {
            float glowK = Mathf.Clamp01(coals + h / 200f);
            float cr = r * (0.3f + 0.7f * Mathf.Clamp01(coals * 1.3f));
            coalDisc.localScale = new Vector3(cr, 0.02f, cr);
            coalDisc.localPosition = new Vector3(0f, 0.012f + 0.03f * (ash / 255f), 0f);   // on top of the ash bed
            mpb.SetColor("_EmissionColor", new Color(0.9f, 0.22f, 0.035f) * glowK);
            coalRend.SetPropertyBlock(mpb);
        }
        // crackle: a small fire's ticking fades out as the big fire's roar comes in; coals alone tick quietly
        if (crackleSmall != null)
        {
            float k = Mathf.Clamp01(h / 100f);
            crackleSmall.volume = (Mathf.Clamp01(h / 12f) * (1f - 0.65f * Mathf.Clamp01((h - 35f) / 40f)) * 0.7f + coals * 0.12f) * volGain;
            crackleSmall.pitch = 0.95f + 0.15f * k;
            crackleBig.volume = Mathf.Clamp01((h - 25f) / 50f) * 0.85f * volGain;
            crackleBig.pitch = 0.9f + 0.15f * k;
        }
        Rain(h);
    }

    // rain on an uncovered fire: steam all along, a hiss now and then (more in heavy rain, on a hotter fire)
    void Rain(float h)
    {
        coverT -= 0.2f;
        if (coverT <= 0f) { coverT = 2f; openSky = manager.rain > 0.05f && !manager.Covered(pos + Vector3.up * 0.7f); }
        float wet = openSky ? manager.rain : 0f;
        float hot = Mathf.Clamp01(h / 50f) + coals * 0.4f;
        if (steam != null)
        {
            ParticleSystem.EmissionModule st = steam.emission;
            st.rateOverTimeMultiplier = wet > 0.05f && hot > 0.05f ? wet * hot * 6f : 0f;
        }
        if (wet > 0.05f && hot > 0.05f && Random.value < 0.05f * wet * hot)
        {
            Vector3 at = pos + new Vector3(Random.Range(-0.3f, 0.3f), 0.08f, Random.Range(-0.3f, 0.3f));
            manager.Sfx(FireManager.SfxHiss, at, Mathf.Clamp01(0.16f + 0.22f * wet * Mathf.Min(1f, hot)));
            if (steam != null) steam.Emit(6);
        }
    }
}
