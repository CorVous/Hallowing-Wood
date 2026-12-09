using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// r36 marshmallows (Cor 12-04: "marshmallow bags that dispense marshmallows that you stick onto any stick, and even the
// fire ones, and be able to roast them on the fire"). Not synced itself; it runs every timed look for the shared set of
// marshmallows (Marshmallow, 40) so they need no Update of their own:
//  - a tick, 4 times a second (10 while you hold a stick, a marshmallow or a bag, or any marshmallow rides a stick): your
//    hands (GetPickupInHand), the marshmallows you own (roast from CookKitchen.HeatAt at their own position, catch fire,
//    fall and come to rest, go stale), and the interactions done by the local player:
//      a held marshmallow brought to a stick's tip goes onto it (Physics.OverlapSphere for sticks, then their tips),
//      a held stick's tip poked into a loose marshmallow (lying, or floating at a bag's mouth) takes it onto the stick,
//      a held marshmallow, or one on a stick you hold, at your mouth (VR, ~15 cm from the head) is eaten,
//      VR: your free hand at the mouth of a bag you hold takes one out (it floats there to be grabbed).
//  - a follow loop (MallowFollow's PostLateUpdate, switched on only while needed): marshmallows on a stick that moved
//    take the stick's pose every frame, and non-owners' loose ones slide to the owner's pose.
// Sticks: `sticks` is every FireManager fuel piece of kind 3 (the forest sticks and the split kindling: they still count
// while burning in a fire) plus every shop roasting stick; two tips each (`tips`/`tipDirs`, local, the two ends of the
// longest axis; a roasting stick has its fork end twice). Filled by the R9Mallow patch (re-run it after R9PoolCounts).
// A stick that stops being one (burnt up: WoodPiece.isLive false; a pooled piece split; a roasting stick put back in its
// pool: inactive) drops its marshmallows where they are (their owner does it within a tick).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class MallowKit : UdonSharpBehaviour
{
    public CookKitchen kitchen;
    public FireManager fire;
    public Marshmallow[] mallows;
    public Transform[] sticks;
    public WoodPiece[] stickWood;        // per stick: its WoodPiece (null for a roasting stick)
    public Vector3[] tips;               // 2 per stick, in the stick's local space
    public Vector3[] tipDirs;            // 2 per stick: outward along the stick, local
    public Transform park;               // where marshmallows not in play wait
    public GameObject follow;            // MallowFollow's object: active only while something has to follow every frame
    public AudioSource eatSource;        // a small bite sound (one-shot, moved to the bite)
    public LayerMask stickMask = -1;     // layers the sticks' colliders are on

    [Header("Feel")]
    public float stickReach = 0.045f;    // m from a stick's tip to the marshmallow's middle to put it on
    public float pokeReach = 0.06f;      // a held stick poking a loose one: a little more forgiving
    public float mouthReach = 0.15f;     // m from the head: eaten
    public float roastRate = 0.05f;      // roast per second at heat 1 (golden ~0.35, brown ~0.7, burnt 1)
    public float hotHeat = 0.8f;         // heat that counts as the hot middle
    public float hotSeconds = 4f;        // that long in the hot middle: it catches fire
    public float flameSeconds = 3f;      // burns this long, then it is burnt
    public float hoverSeconds = 30f;     // out of the bag: floats this long before it falls
    public float looseSeconds = 240f;    // loose and nobody holds it: gone after this (back to the set)
    public int perTip = 2;               // marshmallows on one tip
    public float eatVolume = 0.5f;

    float lastTick, followUntil, nextDispense;
    VRC_Pickup handPk0, handPk1; int handStick0 = -1, handStick1 = -1; MallowBag handBag0, handBag1;

    void Start()
    {
        if (follow != null) follow.SetActive(false);
        lastTick = Time.time;
        SendCustomEventDelayedSeconds(nameof(_Tick), 1.5f);
        Wake(2f);   // a late joiner: put what is on sticks onto them
    }

    // ---- lookups --------------------------------------------------------------------------------------------------------
    public Transform StickOfTip(int t)
    {
        int s = t / 2;
        if (t < 0 || sticks == null || s >= sticks.Length) return null;
        return sticks[s];
    }

    public bool StickLive(int s)
    {
        if (sticks == null || s < 0 || s >= sticks.Length || sticks[s] == null) return false;
        if (!sticks[s].gameObject.activeInHierarchy) return false;
        WoodPiece w = stickWood != null && s < stickWood.Length ? stickWood[s] : null;
        if (w != null && (!w.isLive || w.isSplit)) return false;
        return true;
    }

    int IndexOfStick(Transform t)
    {
        if (t == null || sticks == null) return -1;
        for (int i = 0; i < sticks.Length; i++) if (sticks[i] == t) return i;
        return -1;
    }

    int CountOnTip(int t, Marshmallow except)
    {
        int n = 0;
        for (int i = 0; i < mallows.Length; i++) { Marshmallow m = mallows[i]; if (m != null && m != except && m.alive && m.tip == t) n++; }
        return n;
    }

    // ---- the follow loop ------------------------------------------------------------------------------------------------
    public void Wake(float s)
    {
        float t = Time.time + s;
        if (t > followUntil) followUntil = t;
        if (follow != null && !follow.activeSelf) follow.SetActive(true);
    }

    public void _Frame()
    {
        float now = Time.time, dt = Time.deltaTime;
        bool more = false;
        for (int i = 0; i < mallows.Length; i++)
        {
            Marshmallow m = mallows[i];
            if (m == null || !m.alive) continue;
            if (m.tip >= 0)
            {
                Transform s = StickOfTip(m.tip);
                if (s == null) continue;
                m.Place(false);
                Vector3 sp = s.position;
                if ((sp - m.lastStick).sqrMagnitude > 0.000001f) { m.lastStick = sp; more = true; }
            }
            else if (m.Slide(dt)) more = true;
        }
        if (more) { float t = now + 0.3f; if (t > followUntil) followUntil = t; }
        if (now >= followUntil && follow != null) follow.SetActive(false);
    }

    // ---- the tick -------------------------------------------------------------------------------------------------------
    public void _Tick()
    {
        float now = Time.time, dt = Mathf.Min(0.5f, now - lastTick);
        lastTick = now;
        bool fast = Look(now, dt);
        SendCustomEventDelayedSeconds(nameof(_Tick), fast ? 0.1f : 0.25f);
    }

    int HandStick(VRC_Pickup pk, int hand)
    {
        if (hand == 0) { if (pk == handPk0) return handStick0; } else if (pk == handPk1) return handStick1;
        int s = -1; MallowBag bag = null;
        if (pk != null)
        {
            Transform t = pk.transform;
            s = IndexOfStick(t);
            if (s < 0) bag = pk.GetComponent<MallowBag>();
        }
        if (hand == 0) { handPk0 = pk; handStick0 = s; handBag0 = bag; } else { handPk1 = pk; handStick1 = s; handBag1 = bag; }
        return s;
    }

    bool Look(float now, float dt)
    {
        VRCPlayerApi me = Networking.LocalPlayer;
        if (me == null || mallows == null) return false;
        VRC_Pickup pl = me.GetPickupInHand(VRC_Pickup.PickupHand.Left), pr = me.GetPickupInHand(VRC_Pickup.PickupHand.Right);
        int sl = HandStick(pl, 0), sr = HandStick(pr, 1);
        if (sl >= 0 && !StickLive(sl)) sl = -1;
        if (sr >= 0 && !StickLive(sr)) sr = -1;
        bool vr = me.IsUserInVR();
        Vector3 head = me.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        float mouth2 = mouthReach * mouthReach;
        bool fast = sl >= 0 || sr >= 0 || handBag0 != null || handBag1 != null;
        bool heat = kitchen != null && kitchen.anyHeat;

        // VR: the free hand at the mouth of a bag held in the other hand takes one out
        if (vr && now >= nextDispense)
        {
            if (handBag0 != null && pr == null) BagReach(handBag0, me.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position);
            else if (handBag1 != null && pl == null) BagReach(handBag1, me.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand).position);
        }

        for (int i = 0; i < mallows.Length; i++)
        {
            Marshmallow m = mallows[i];
            if (m == null || !m.alive) continue;
            bool own = m.Owner();
            Vector3 p = m.transform.position;
            if (m.tip >= 0)
            {
                fast = true;
                int s = m.tip / 2;
                if (!StickLive(s)) { if (own) { m.Unstick(); Debug.Log("[Mallow] " + m.name + " fell off: its stick is gone"); } continue; }
                Vector3 sp = sticks[s].position;
                if ((sp - m.lastStick).sqrMagnitude > 0.000001f) { m.lastStick = sp; Wake(0.5f); }
                if ((s == sl || s == sr) && (p - head).sqrMagnitude < mouth2) { EatIt(m, me, s == sl ? VRC_Pickup.PickupHand.Left : VRC_Pickup.PickupHand.Right); continue; }
            }
            else if (m.held)
            {
                fast = true;
                VRC_Pickup mp = m.Pickup();
                if ((p - head).sqrMagnitude < mouth2 && vr) { EatIt(m, me, mp != null ? mp.currentHand : VRC_Pickup.PickupHand.None); continue; }
                if (now - m.pulledAt > 1.5f && HeldOnto(m, me)) continue;
            }
            else if (!m.sHeld)
            {
                // a stick held here poked into it: onto the stick
                if (now - m.pulledAt > 1.5f && ((sl >= 0 && Poke(m, sl, me)) || (sr >= 0 && Poke(m, sr, me)))) continue;
                if (own && Loose(m, now, p)) continue;
            }
            if (own && (heat || m.flaming)) Roast(m, now, dt, heat);
        }
        return fast;
    }

    // ---- loose and resting (owner) --------------------------------------------------------------------------------------
    // true when it was taken out of play
    bool Loose(Marshmallow m, float now, Vector3 p)
    {
        if (p.y < -40f) { m.Despawn(false); return true; }
        if (m.hover)
        {
            if (now >= m.hoverUntil) { m.hover = false; m.Unstick(); }   // falls from where it floated
            return false;
        }
        if (now - m.looseSince > looseSeconds) { m.Despawn(false); Debug.Log("[Mallow] " + m.name + " went stale"); return true; }
        Rigidbody rb = m.Body();
        if (rb == null || rb.isKinematic) return false;
        if ((p - m.sentPos).sqrMagnitude > 0.0001f) m.Send();   // falling: its pose goes out every tick
        if (rb.IsSleeping() || rb.velocity.sqrMagnitude < 0.0004f)
        {
            if (m.restAt <= 0f) m.restAt = now;
            else if (now - m.restAt > 0.6f) { rb.isKinematic = true; m.Send(); }   // at rest: kinematic, last pose out
        }
        else m.restAt = 0f;
        return false;
    }

    // ---- roasting (owner) -----------------------------------------------------------------------------------------------
    void Roast(Marshmallow m, float now, float dt, bool heat)
    {
        float before = m.roast;
        if (m.flaming)
        {
            m.roast = Mathf.Min(1f, m.roast + 0.3f * dt);
            if (now >= m.flameUntil) { m.flaming = false; m.roast = 1f; m.Apply(); m.Send(); Debug.Log("[Mallow] " + m.name + " burnt out"); return; }
            if (Mathf.Floor(m.roast * 20f) != Mathf.Floor(before * 20f)) { m.Apply(); m.Send(); }
            return;
        }
        float h = heat ? kitchen.HeatAt(m.transform.position) : 0f;
        if (h <= 0f) { m.hotT = Mathf.Max(0f, m.hotT - dt); return; }
        m.roast = Mathf.Min(1f, m.roast + roastRate * h * dt);
        if (h >= hotHeat) m.hotT += dt; else m.hotT = Mathf.Max(0f, m.hotT - 0.5f * dt);
        if (m.roast < 1f && (m.hotT > hotSeconds || (m.roast >= 0.9f && h > 0.25f)))
        {
            m.flaming = true; m.flameUntil = now + flameSeconds; m.hotT = 0f;
            m.Apply(); m.Send();
            Debug.Log("[Mallow] " + m.name + " caught fire");
            return;
        }
        m.Apply();   // here: smooth; others see steps of 0.05
        if (Mathf.Floor(m.roast * 20f) != Mathf.Floor(before * 20f)) m.Send();
    }

    // ---- onto a stick ---------------------------------------------------------------------------------------------------
    bool Attach(Marshmallow m, int t, VRCPlayerApi me)
    {
        int k = CountOnTip(t, m);
        if (k >= perTip) return false;
        Transform s = StickOfTip(t);
        if (s == null) return false;
        Vector3 tw = s.TransformPoint(tips[t]);
        Vector3 d = s.TransformDirection(tipDirs[t]);
        if (d.sqrMagnitude < 1e-8f) d = s.right;
        d = d.normalized;
        Vector3 c = tw - d * (0.018f + 0.034f * k);
        Quaternion r = Quaternion.FromToRotation(Vector3.up, d);
        if (!m.Owner()) Networking.SetOwner(me, m.gameObject);
        m.lastStick = s.position;
        m.StickTo(t, s.InverseTransformPoint(c), Quaternion.Inverse(s.rotation) * r);
        Wake(0.6f);
        Debug.Log("[Mallow] " + m.name + " onto " + s.name + " tip " + (t % 2));
        return true;
    }

    // a held marshmallow at a stick's tip
    bool HeldOnto(Marshmallow m, VRCPlayerApi me)
    {
        Vector3 p = m.transform.position;
        Collider[] hits = Physics.OverlapSphere(p, stickReach + 0.04f, stickMask.value, QueryTriggerInteraction.Ignore);
        if (hits == null) return false;
        float r2 = stickReach * stickReach;
        for (int h = 0; h < hits.Length; h++)
        {
            Collider c = hits[h];
            if (c == null) continue;
            Transform t = c.attachedRigidbody != null ? c.attachedRigidbody.transform : c.transform;
            int s = IndexOfStick(t);
            if (s < 0 || !StickLive(s)) continue;
            for (int e = 0; e < 2; e++)
            {
                int ti = s * 2 + e;
                if ((sticks[s].TransformPoint(tips[ti]) - p).sqrMagnitude < r2 && Attach(m, ti, me)) return true;
            }
        }
        return false;
    }

    // a stick held here: its tip at a loose marshmallow
    bool Poke(Marshmallow m, int s, VRCPlayerApi me)
    {
        Vector3 p = m.transform.position;
        float r2 = pokeReach * pokeReach;
        for (int e = 0; e < 2; e++)
        {
            int ti = s * 2 + e;
            if ((sticks[s].TransformPoint(tips[ti]) - p).sqrMagnitude < r2) return Attach(m, ti, me);
        }
        return false;
    }

    // ---- eating ---------------------------------------------------------------------------------------------------------
    // desktop (and VR): Use while holding it
    public void Eat(Marshmallow m)
    {
        if (m == null || !m.alive || !m.held) return;
        VRCPlayerApi me = Networking.LocalPlayer;
        if (me == null) return;
        VRC_Pickup mp = m.Pickup();
        EatIt(m, me, mp != null ? mp.currentHand : VRC_Pickup.PickupHand.None);
    }

    void EatIt(Marshmallow m, VRCPlayerApi me, VRC_Pickup.PickupHand hand)
    {
        if (!m.Owner()) Networking.SetOwner(me, m.gameObject);
        Vector3 p = m.transform.position;
        int st = m.Stage();
        m.Despawn(true);
        PlayEat(p);
        if (me.IsUserInVR() && hand != VRC_Pickup.PickupHand.None) me.PlayHapticEventInHand(hand, 0.12f, 0.35f, 90f);
        Debug.Log("[Mallow] ate " + m.name + " (stage " + st + ")");
    }

    public void PlayEat(Vector3 p)
    {
        if (eatSource == null || eatSource.clip == null) return;
        eatSource.transform.position = p;
        eatSource.PlayOneShot(eatSource.clip, eatVolume * (fire != null ? fire.volGain : 1f));
    }

    public void Ignited(Vector3 p)
    {
        if (fire != null) fire.Sfx(FireManager.SfxIgnite, p, 0.35f);
    }

    // ---- the bag --------------------------------------------------------------------------------------------------------
    void BagReach(MallowBag bag, Vector3 hand)
    {
        Transform mouth = bag.mouth != null ? bag.mouth : bag.transform;
        if ((hand - mouth.position).sqrMagnitude > 0.01f) return;   // 10 cm
        // one at a time: not while one already floats there
        for (int i = 0; i < mallows.Length; i++)
        {
            Marshmallow m = mallows[i];
            if (m != null && m.alive && m.hover && m.tip < 0 && (m.transform.position - mouth.position).sqrMagnitude < 0.0225f) return;
        }
        Dispense(mouth);
    }

    public void Dispense(Transform mouth)
    {
        float now = Time.time;
        if (now < nextDispense || mallows == null || mallows.Length == 0) return;
        nextDispense = now + 0.6f;
        VRCPlayerApi me = Networking.LocalPlayer;
        if (me == null) return;
        Marshmallow m = null;
        int n = mallows.Length, start = Random.Range(0, n);   // two players taking at once rarely pick the same one
        for (int k = 0; k < n && m == null; k++) { Marshmallow c = mallows[(start + k) % n]; if (c != null && !c.alive) m = c; }
        if (m == null)
        {
            // every one is out: the loose one nobody holds that is farthest from here comes back
            float bd = -1f;
            for (int i = 0; i < n; i++)
            {
                Marshmallow c = mallows[i];
                if (c == null || !c.alive || c.tip >= 0 || c.sHeld || c.held) continue;
                float d = (c.transform.position - mouth.position).sqrMagnitude;
                if (d > bd) { bd = d; m = c; }
            }
        }
        if (m == null)
        {
            // still none: one left on a stick far away (over 6 m) that nobody here holds
            float bd = 36f;
            for (int i = 0; i < n; i++)
            {
                Marshmallow c = mallows[i];
                if (c == null || !c.alive || c.tip < 0) continue;
                int s = c.tip / 2;
                if (s == handStick0 || s == handStick1) continue;
                WoodPiece w = stickWood != null && s < stickWood.Length ? stickWood[s] : null;
                if (w != null && w.Held) continue;
                float d = (c.transform.position - mouth.position).sqrMagnitude;
                if (d > bd) { bd = d; m = c; }
            }
        }
        if (m == null) { Debug.Log("[Mallow] every marshmallow is held or on a stick nearby"); return; }
        Networking.SetOwner(me, m.gameObject);
        m.Spawn(mouth.position + mouth.up * 0.02f, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), true);
        Wake(0.5f);
        Debug.Log("[Mallow] " + m.name + " out of the bag");
    }
}
