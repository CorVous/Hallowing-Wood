using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

// A condiment bottle that drizzles sauce on food (Cor 12-03 round 23: "do the condiments put condiments on food?" ...
// "yes to sauce drizzling, and make it like, squiggly pattern").
// Hold it and keep Use (the trigger) pressed: it squeezes. Everyone hears it and sees a thin stream of sauce leave the
// nozzle (network events PourOn / PourOff, no synced variables: the bottle's pose is its VRCObjectSync's). Meanwhile the
// holder's client looks straight down from the nozzle for food: the topmost food whose top is there (a sandwich's top
// layer, a patty on bread, diced bits spread in a bowl), else an open bowl or plate, and locks onto the first one it
// finds. While the trigger stays down (at most `maxPour` seconds) it traces where the nozzle passes over that top. On
// letting go the trace becomes one drizzle: a squiggle ribbon laid along the way the bottle moved, from where it
// started to where it stopped, over the top (a squeeze without moving is a short squiggle along the top's long side,
// where the nozzle was). The drizzle is packed into 21 bits (SauceBook) and sent to the food's (or dish's) owner as
// one network event with an int (NetSauce), who keeps up to 3 per food in one synced long (the oldest goes first) and
// every client draws them, so they stay on the food when it is picked up, stacked or cooked, and late joiners see them.
// Bottles never run out. kind: 1 ketchup, 2 mustard, 3 BBQ, 4 mayo, 5 hot sauce, 6 Tobasko (SauceBook.colors).
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class CondimentBottle : UdonSharpBehaviour
{
    public CookKitchen kitchen;
    public int kind = 1;
    public Transform nozzle;          // the tip of the bottle (the bottle's own up points out of it)
    public AudioSource squirtSource;
    public AudioClip[] squirtClips;
    public ParticleSystem stream;     // the sauce stream out of the nozzle (along the bottle's up, then falling)
    public float reach = 0.35f;       // how far under the nozzle food is found
    public float maxPour = 1.6f;      // seconds of one squeeze

    const int MaxPts = 48;
    bool held, pouring;
    float pourT, sampleT, nextSound, lastOn, nextScan;
    CookFood food; CookVessel dish;
    Vector3[] pts;                    // the trace, in the target's own space
    int nPts;
    Vector3 tC; float tHL, tHS, tYaw; // the target's top frame (its own space), as SauceBook draws on it

    [HideInInspector] public ItemTick tick;   // r10 (12-05 perf): frames only while in use (see ItemTick)
    void TickOn() { if (tick != null && !tick.enabled) tick.enabled = true; }
    void TickOff() { if (tick != null && tick.enabled) tick.enabled = false; }
    void Start() { pts = new Vector3[MaxPts]; }

    public override void OnPickup() { held = true; }
    public override void OnDrop() { held = false; if (pouring) EndPour(); }
    public override void OnPickupUseDown() { if (held && !pouring) BeginPour(); }
    public override void OnPickupUseUp() { if (pouring) EndPour(); }

    void BeginPour()
    {
        pouring = true; TickOn(); pourT = 0f; sampleT = 0f; nPts = 0; food = null; dish = null; nextScan = 0f;
        if (pts == null) pts = new Vector3[MaxPts];
        SendCustomNetworkEvent(NetworkEventTarget.All, nameof(PourOn));
        Sample();
    }

    // was Update (r10): runs only while pouring
    public void _Tick()
    {
        if (!pouring) { TickOff(); return; }
        pourT += Time.deltaTime; sampleT += Time.deltaTime;
        if (sampleT >= 0.03f) { sampleT = 0f; Sample(); }
        if (pourT >= maxPour) EndPour();
    }

    // where the nozzle is over the target now (finds and locks a target first)
    void Sample()
    {
        if (kitchen == null || nozzle == null) return;
        Vector3 p = nozzle.position;
        Transform tr = null;
        if (food == null && dish == null)
        {
            // looking for something to drizzle on: a few times a second, not every sample
            if (Time.time < nextScan) return;
            nextScan = Time.time + 0.1f;
            food = FoodUnder(p);
            if (food == null) dish = DishUnder(p);
        }
        if (food != null)
        {
            if (!food.alive) return;
            food.SauceFrame();
            tC = food.sC; tHL = food.sHL; tHS = food.sHS; tYaw = food.sYaw; tr = food.transform;
        }
        else if (dish != null)
        {
            dish.SauceFrame();
            tC = dish.sC; tHL = dish.sHL; tHS = dish.sHS; tYaw = 0f; tr = dish.transform;
        }
        if (tr == null || nPts >= MaxPts) return;
        // over the top (with a little slack): into the trace, in the target's own space
        Vector3 l = tr.InverseTransformPoint(p);
        Vector3 q = Quaternion.Inverse(Quaternion.Euler(0f, tYaw, 0f)) * (l - tC);
        float u = q.x / Mathf.Max(tHL, 0.005f), v = q.z / Mathf.Max(tHS, 0.005f);
        if (u * u + v * v > 1.6f) return;
        pts[nPts] = l; nPts++;
    }

    void EndPour()
    {
        pouring = false;
        SendCustomNetworkEvent(NetworkEventTarget.All, nameof(PourOff));
        if ((food == null && dish == null) || nPts == 0) { Debug.Log("[Cook] " + name + " squeezed on nothing"); return; }
        // the trace in the top's frame: where it started, where it ended
        Quaternion inv = Quaternion.Inverse(Quaternion.Euler(0f, tYaw, 0f));
        Vector3 a = inv * (pts[0] - tC), b = inv * (pts[nPts - 1] - tC);
        // the farthest point from the start counts as the end when the bottle came back (a back-and-forth)
        float far = (b - a).sqrMagnitude;
        for (int i = 1; i < nPts - 1; i++)
        {
            Vector3 c = inv * (pts[i] - tC);
            float d = (c - a).sqrMagnitude;
            if (d > far * 1.6f) { far = d; b = c; }
        }
        float hl = Mathf.Max(tHL, 0.005f), hs = Mathf.Max(tHS, 0.005f);
        Vector3 mid = (a + b) * 0.5f, dir = b - a; dir.y = 0f;
        float span = Mathf.Max(hl, hs) * 2f;
        float len = dir.magnitude;
        float ang;
        if (len < 0.012f) { ang = 0f; len = span * 0.55f; }                    // a squeeze on the spot: along the long side
        else ang = Mathf.Atan2(-dir.z, dir.x) * Mathf.Rad2Deg;                   // degrees about up, 0 = +X (Euler yaw)
        int b5 = Mathf.RoundToInt(Mathf.Repeat(ang, 180f) / 180f * 32f) & 31;
        int l4 = Mathf.Clamp(Mathf.RoundToInt(len / span * 16f) - 1, 0, 15);
        int u4 = Mathf.Clamp(Mathf.RoundToInt((Mathf.Clamp(mid.x / hl, -1f, 1f) + 1f) * 7.5f), 0, 15);
        int v4 = Mathf.Clamp(Mathf.RoundToInt((Mathf.Clamp(mid.z / hs, -1f, 1f) + 1f) * 7.5f), 0, 15);
        int packed = (kind & 7) | (Random.Range(0, 2) << 3) | (b5 << 4) | (l4 << 9) | (u4 << 13) | (v4 << 17);
        if (food != null)
        {
            food.SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(CookFood.NetSauce), packed);
            Debug.Log("[Cook] " + name + " drizzled on " + food.name + " (" + nPts + " points, " + (len * 100f).ToString("F1") + " cm)");
        }
        else
        {
            dish.SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(CookVessel.NetSauce), packed);
            Debug.Log("[Cook] " + name + " drizzled into " + dish.name);
        }
    }

    // the topmost food whose sauce top lies under the nozzle
    CookFood FoodUnder(Vector3 p)
    {
        CookFood[] fs = kitchen.foods;
        if (fs == null || kitchen.live == null) return null;
        int[] live = kitchen.live; int ln = kitchen.liveN;   // r31: only the foods that are out
        CookFood best = null; float bestY = -99999f;
        for (int j = 0; j < ln; j++)
        {
            CookFood f = fs[live[j]];
            if (f == null) continue;
            Vector3 o = f.transform.position;   // cheap first: anything far off is skipped before its top is worked out
            if (Mathf.Abs(o.x - p.x) > 0.3f || Mathf.Abs(o.z - p.z) > 0.3f || o.y > p.y + 0.2f || o.y < p.y - reach - 0.3f) continue;
            if (!f.TakesSauce()) continue;
            Vector3 t = f.SauceTopWorld();
            float dy = p.y - t.y;
            if (dy < -0.03f || dy > reach) continue;
            float r = f.SauceReach();
            float dx = p.x - t.x, dz = p.z - t.z;
            if (dx * dx + dz * dz > r * r) continue;
            if (t.y > bestY) { bestY = t.y; best = f; }
        }
        return best;
    }

    // an open bowl or plate under the nozzle (nearest middle)
    CookVessel DishUnder(Vector3 p)
    {
        CookVessel[] vs = kitchen.vessels;
        if (vs == null || kitchen.vlive == null) return null;
        int[] vlive = kitchen.vlive; int vn = kitchen.vliveN;   // r31: only the dishes that are out
        CookVessel best = null; float bestD = 99999f;
        for (int j = 0; j < vn; j++)
        {
            CookVessel v = vs[vlive[j]];
            if (v == null || !v.TakesSauce()) continue;
            Vector3 t = v.SauceTopWorld();
            float dy = p.y - t.y;
            if (dy < -0.03f || dy > reach) continue;
            float r = v.SauceReach();
            float dx = p.x - t.x, dz = p.z - t.z, d = dx * dx + dz * dz;
            if (d > r * r || d >= bestD) continue;
            bestD = d; best = v;
        }
        return best;
    }

    // every client: the squeeze sound and the stream
    public void PourOn()
    {
        if (squirtSource != null && squirtClips != null && squirtClips.Length > 0 && Time.time >= nextSound)
        {
            nextSound = Time.time + 0.25f;
            squirtSource.pitch = Random.Range(0.9f, 1.15f);
            squirtSource.PlayOneShot(squirtClips[Random.Range(0, squirtClips.Length)], Random.Range(0.75f, 0.95f));
        }
        if (stream != null) stream.Play();
        lastOn = Time.time;
        SendCustomEventDelayedSeconds(nameof(PourTimeout), maxPour + 1.5f);
    }

    public void PourOff()
    {
        if (stream != null) stream.Stop();   // stops emitting; the drops in the air fall on
    }

    // a lost PourOff (the holder left) never leaves a stream running
    public void PourTimeout() { if (!pouring && Time.time - lastOn >= maxPour + 1.4f) PourOff(); }
}
