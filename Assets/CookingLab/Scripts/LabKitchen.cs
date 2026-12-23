using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// Knows every food and dish there is, in one kitchen or a whole camp: finds the dish under a point, warms what is on the fire twice a second,
// plays the sounds, and puts everything back when the bell is rung.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LabKitchen : UdonSharpBehaviour
{
    public LabFood[] foods; public LabDish[] dishes; public LabFood[] rice; public UdonSharpBehaviour[] extras; public LabPacker packer; public Transform items, fire; public ItemTick tick;
    public Color[] sauces; public AudioSource[] voices; public AudioClip[] chopHard, chopSoft; public AudioClip bite, sip, plop, peel, crack; public ParticleSystem shells; public LineRenderer stream;
    public float floorY = -2, fireRadius = .6f;
    [Header("A whole camp (all empty in the test kitchen)")]
    public LabKind[] kinds;                          // every food there is; a food says which one it is by its index here
    public LabFood[] spares;                         // foods nobody uses yet: any of them can become any kind (_Give)
    public Campfire[] campfires; public FireManager waters; public FireBucket[] buckets; public HeldGhost ground; public float volGain = 1;
    LabFood[] held = new LabFood[4]; int nHeld, voice, reset = -1, slowAt, clipAt; float heldAt, streamAt; Vector3 eggLast;

    void Start() { Ready(); Fires(); for (int i = 0; i < foods.Length; i++) foods[i].Init(); SendCustomEventDelayedSeconds(nameof(_Slow), 1); SendCustomEventDelayedSeconds(nameof(_Clips), 1.5f); }
    // sounds load one at a time beforehand, not in the frame of the first cut
    public void _Clips() { AudioClip c = null; int h = chopHard.Length; if (clipAt < h) c = chopHard[clipAt]; else if (clipAt < h * 2) c = chopSoft[clipAt - h]; else if (clipAt == h * 2) c = bite; else if (clipAt == h * 2 + 1) c = sip; else if (clipAt == h * 2 + 2) c = plop; else if (clipAt == h * 2 + 3) c = peel; else if (clipAt == h * 2 + 4) c = crack; else return; clipAt++; if (c != null) c.LoadAudioData(); SendCustomEventDelayedSeconds(nameof(_Clips), .15f); }
    // a held thing passes through others: a spoon must not push the pan off the fire. Let go inside the ground it is lifted out first
    public void _Ghost(Collider[] c, bool on) { if (c == null) return; if (!on && ground != null && c.Length > 0 && c[0].isTrigger) { ItemSync s = c[0].GetComponent<ItemSync>(); if (s != null && s.Mine()) ground.SettleOnGround(c[0].transform, c); } for (int i = 0; i < c.Length; i++) c[i].isTrigger = on; }
    public float _Rnd(int s) { float v = Mathf.Sin(s * 12.9898f + 4.1f) * 43758.547f; return v - Mathf.Floor(v); }
    public Vector4 _Sauce(int k, float a) { Color c = sauces[Mathf.Clamp(k, 0, sauces.Length - 1)]; return new Vector4(c.r, c.g, c.b, a); }

    // ---- what is out, and what is near me --------------------------------------------------------------------------------
    // Everything a hand does looks only at what lies within a few metres of the player. Foods report here when they appear,
    // go or change their dish, dishes when they are switched on or off.
    const float NEAR = 25; const int MOST = 128;
    LabFood[] liveF; LabDish[] liveD; int nLiveF, nLiveD; [HideInInspector] public LabFood[] nearF; [HideInInspector] public LabDish[] nearD; [HideInInspector] public int nNearF, nNearD;
    void Ready() { if (liveF != null) return; liveF = new LabFood[foods.Length]; liveD = new LabDish[dishes.Length]; nearF = new LabFood[MOST]; nearD = new LabDish[MOST]; }
    public int _KindOf(LabKind k) { for (int i = 0; i < kinds.Length; i++) if (kinds[i] == k) return i; return 0; }
    bool Close(Vector3 p) { VRCPlayerApi me = Networking.LocalPlayer; return me == null || (p - me.GetPosition()).sqrMagnitude < NEAR; }
    void NearF(LabFood f, bool on)
    {
        if (on == f.nearAt >= 0) return; if (on) { if (nNearF < MOST) { f.nearAt = nNearF; nearF[nNearF++] = f; } return; }
        LabFood l = nearF[--nNearF]; nearF[f.nearAt] = l; l.nearAt = f.nearAt; nearF[nNearF] = null; f.nearAt = -1;
    }
    public void _NearD(LabDish d, bool on)
    {
        if (on == d.nearAt >= 0) return; if (on) { if (nNearD < MOST) { d.nearAt = nNearD; nearD[nNearD++] = d; } return; }
        LabDish l = nearD[--nNearD]; nearD[d.nearAt] = l; l.nearAt = d.nearAt; nearD[nNearD] = null; d.nearAt = -1;
    }
    public void _DishOn(LabDish d) { Ready(); if (d.liveAt < 0) { d.liveAt = nLiveD; liveD[nLiveD++] = d; } if (Close(d.transform.position)) _NearD(d, true); }
    LabDish[] gone = new LabDish[16]; int nGone;
    // switched off with food in it: the food must not vanish with it. Nothing can be moved out in the same frame
    public void _DishOff(LabDish d) { _NearD(d, false); if (d.liveAt >= 0) { LabDish l = liveD[--nLiveD]; liveD[d.liveAt] = l; l.liveAt = d.liveAt; d.liveAt = -1; } if (d.nAll > 0 && nGone < 16) { gone[nGone++] = d; if (nGone == 1) SendCustomEventDelayedFrames(nameof(_FreeGone), 1); } }
    public void _FreeGone() { for (int i = 0; i < nGone; i++) { LabDish d = gone[i]; gone[i] = null; if (d == null || d.gameObject.activeInHierarchy) continue; for (int k = d.nAll - 1; k >= 0; k--) d.all[k]._Seat(); } nGone = 0; }
    // a food changed its dish, its order in it, or whether it is there at all
    public void _FoodMoved(LabFood f)
    {
        Ready(); int d = f.hidden ? -1 : f.dish; if (f.reg != d) { if (f.reg >= 0) dishes[f.reg]._Remove(f); if (d >= 0) dishes[d]._Add(f); f.reg = d; } else if (d >= 0) dishes[d].stale = true;
        if (f.hidden) { NearF(f, false); if (f.liveAt >= 0) { LabFood l = liveF[--nLiveF]; liveF[f.liveAt] = l; l.liveAt = f.liveAt; f.liveAt = -1; f.freeAt = Time.time; } }
        else { if (f.liveAt < 0) { f.liveAt = nLiveF; liveF[nLiveF++] = f; } if (Close(f.transform.position)) NearF(f, true); }
    }

    // ---- foods that become what is asked for ---------------------------------------------------------------------------------
    public int _FreeCount() { return foods.Length - nLiveF; }
    // one nobody uses, already of this kind and still hidden. Two players asking at once start at different places
    public LabFood _Spare(int k)
    {
        int n = spares == null ? 0 : spares.Length; if (n == 0 || k < 0) return null; VRCPlayerApi me = Networking.LocalPlayer; int s = me == null ? 0 : me.playerId * 29 % n; LabFood f = null;
        for (int i = 0; i < n && f == null; i++) { LabFood c = spares[(s + i) % n]; if (c.hidden && Time.time - c.freeAt > 3) f = c; }
        if (f == null)
        {   // all in use: the one lying about farthest from me, not in anyone's hand or dish
            float bd = 9; Vector3 p = me == null ? Vector3.zero : me.GetPosition(); for (int i = 0; i < nLiveF; i++) { LabFood c = liveF[i]; if (c.dish >= 0 || c.isync.held || c.Held()) continue; float q = (c.transform.position - p).sqrMagnitude; if (q > bd) { bd = q; f = c; } }
            if (f == null) return null; f._Vanish();
        }
        f.isync.TakeOwn(); f._Clean(k); return f;
    }
    public LabFood _Give(int k, Vector3 at, Quaternion turn, LabDish d, bool hover)
    {
        LabFood f = _Spare(k); if (f == null) return null; f.hidden = false; f.pile = f.kind.whole == null; f.transform.SetPositionAndRotation(at, turn); if (d != null) f._Into(d, at); else { f._Out(at); if (hover) f._Hover(); } return f;
    }
    // the shack's "put everything back": loose food goes, a few pieces at a time. What lies in the cabins untouched stays
    int clearAt = -1;
    public void _ClearAll() { if (clearAt >= 0) return; clearAt = nLiveF; _ClearStep(); }
    public void _ClearStep() { for (int m = 0; m < 3 && clearAt > 0; m++) { clearAt--; if (clearAt >= nLiveF) continue; LabFood f = liveF[clearAt]; if (!f.isync.held && !f.Held() && !f._Untouched()) { if (f.homeHidden) f._Vanish(); else f._Reset(); } } if (clearAt > 0) SendCustomEventDelayedSeconds(nameof(_ClearStep), .03f); else clearAt = -1; }

    // ---- finding dishes ---------------------------------------------------------------------------------------------------
    bool Over(LabDish d, Vector3 l, float more) { if (d.packs) { float r = d.radius + more; return l.x * l.x + l.z * l.z < r * r; } return Mathf.Abs(l.x) < d.half.x + more && Mathf.Abs(l.z) < d.half.z + more; }
    // the dish a food let go here belongs to
    public LabDish _At(Vector3 p, LabFood f)
    {
        LabDish best = null; float by = 9; float low = f == null ? 0 : f.kind.bodyHalf.y; for (int i = 0; i < nNearD; i++) { LabDish d = nearD[i]; if (!d.accept || (d.lidClosed != null && !d.lidOff) || !d._Usable()) continue; Vector3 l = d.anchor.InverseTransformPoint(p); if (d.anchor.up.y < .6f && !d.stick) continue; if (l.y - low > .1f || l.y < -.05f || !Over(d, l, d.stick ? .02f : .005f)) continue; if (l.y < by) { by = l.y; best = d; } }
        return best;
    }
    public LabDish _Under(Vector3 p, float reach, bool packs) { return Below(p, reach, packs, null); }
    public LabDish _UnderBut(Vector3 p, float reach, LabDish not) { return Below(p, reach, false, not); }
    LabDish Below(Vector3 p, float reach, bool packs, LabDish not)
    {
        LabDish best = null; float by = 9; for (int i = 0; i < nNearD; i++) { LabDish d = nearD[i]; if (d == not || d.stick || !d.accept || (packs && !d.packs) || d.anchor.up.y < .7f || (d.lidClosed != null && !d.lidOff)) continue; Vector3 l = d.anchor.InverseTransformPoint(p); if (l.y < -.03f || l.y > reach || !Over(d, l, .025f)) continue; if (l.y < by) { by = l.y; best = d; } }
        return best;
    }
    // the heap a spoon's tip is in
    public LabDish _In(Vector3 p) { for (int i = 0; i < nNearD; i++) { LabDish d = nearD[i]; if (!d.packs && !d.riceSource) continue; Vector3 l = d.anchor.InverseTransformPoint(p); if (l.y > -.03f && l.y < d.depth + .035f && Over(d, l, -.004f)) return d; } return null; }

    // ---- fire ----------------------------------------------------------------------------------------------------------------
    // the campfires that burn, looked up four times a second
    Vector3[] fireP = new Vector3[8]; float[] fireR = new float[8], fireK = new float[8]; int nFire; float fireAt;
    void Fires() { nFire = 0; if (campfires == null) return; for (int i = 0; i < campfires.Length && nFire < 8; i++) { Campfire c = campfires[i]; if (c == null || !c.lit) continue; fireP[nFire] = c.pos; fireR[nFire] = c.Radius() * 1.2f; fireK[nFire] = Mathf.Clamp01(Mathf.Max(c.heat / 60f, c.coals * .6f)); nFire++; } }
    public float _Fire(Vector3 p)
    {
        if (campfires == null || campfires.Length == 0) return OneFire(p); float h = 0;
        for (int i = 0; i < nFire; i++) { Vector3 d = p - fireP[i]; float r = fireR[i], q = d.x * d.x + d.z * d.z; if (q > r * r || d.y < -.3f || d.y > .95f) continue; h = Mathf.Max(h, fireK[i] * Mathf.Clamp01((r - Mathf.Sqrt(q)) / (r * .4f)) * Mathf.Clamp01(1.25f - Mathf.Max(0, d.y - .15f) * 1.2f)); }
        return h;
    }
    float OneFire(Vector3 p) { Vector3 d = p - fire.position; float r = Mathf.Sqrt(d.x * d.x + d.z * d.z); if (r > fireRadius || d.y < -.25f || d.y > 1) return 0; return Mathf.Clamp01((fireRadius - r) / (fireRadius * .5f)) * Mathf.Clamp01(1.25f - Mathf.Max(0, d.y - .1f) * 1.7f); }
    // Twenty times a second a few things each: what is near me comes round twice a second, the rest of the camp in its turn.
    // Each keeps the time it was last looked at, so it cooks the same however often that is
    int nearDAt, nearFAt, farDAt, farFAt, bucketAt;
    public void _Slow()
    {
        SendCustomEventDelayedSeconds(nameof(_Slow), .05f); float now = Time.time; if (now > fireAt) { fireAt = now + .25f; Fires(); }
        VRCPlayerApi me = Networking.LocalPlayer; eye = me != null ? me.GetPosition() : Vector3.zero;
        for (int n = (nNearD + 9) / 10; n > 0; n--) { if (nearDAt >= nNearD) nearDAt = 0; if (nNearD > 0) Dish(nearD[nearDAt++], now); }
        for (int n = (nNearF + 9) / 10; n > 0; n--) { if (nearFAt >= nNearF) nearFAt = 0; if (nNearF > 0) Food(nearF[nearFAt++], now); }
        for (int n = Mathf.Min(9, nLiveD); n > 0; n--) { if (farDAt >= nLiveD) farDAt = 0; LabDish d = liveD[farDAt++]; Vector3 p = d.transform.position - eye; bool c = p.sqrMagnitude < NEAR; if (c != d.nearAt >= 0) _NearD(d, c); if (!c) Dish(d, now); }
        for (int n = Mathf.Min(7, nLiveF); n > 0; n--) { if (farFAt >= nLiveF) farFAt = 0; LabFood f = liveF[farFAt++]; Vector3 p = f.transform.position - eye; bool c = p.sqrMagnitude < NEAR; if (c != f.nearAt >= 0) NearF(f, c); if (!c) Food(f, now); }
        if (buckets != null && buckets.Length > 0) for (int n = 0; n < 7; n++)
        {   // a camp bucket tipped over a pot fills it
            if (bucketAt >= buckets.Length) bucketAt = 0; FireBucket b = buckets[bucketAt++]; if (b == null || b.amount < .01f || !b._PoursWater()) continue; LabDish d = _Under(b.Rim(), .9f, false); if (d != null && d.holds) { d._Fill(0); d._Fill(0); }
        }
    }
    Vector3 eye;
    void Dish(LabDish d, float now)
    {
        float dt = Mathf.Min(2, now - d.slowT); d.slowT = now; if (d.wood != null) return; if (d.heat > 0 || nFire > 0 || campfires == null || campfires.Length == 0) d._Warm(dt);
        if (ground == null && d.isync != null && d.anchor.position.y < floorY && d.isync.Mine()) d._Reset();
    }
    void Food(LabFood f, float now)
    {
        float dt = Mathf.Min(2, now - f.slowT); f.slowT = now; if (f.lost) { f._Lost(); return; } Vector3 p = f.transform.position; float ex = p.x - eye.x, ez = p.z - eye.z; bool far = ex * ex + ez * ez > 6.25f; if (far != f.far) f._Far(far);
        LabDish d = f.dish >= 0 ? dishes[f.dish] : null; if (d != null && !d._Usable()) { if (f.isync.Mine()) f._Out(p); return; }
        float h = d != null && !d.stick ? (d.hotUntil > now ? Mathf.Max(d.heat, .5f) : d.heat) : _Fire(p); if (h > .05f || f.cook > 0) f._Heat(h, dt);
        if (d == null && !f.isync.held && f.isync.Mine() && !f._Still()) { if (ground == null) { if (p.y < floorY) f._Reset(); } else { float y = ground.TerrainY(p.x, p.z); if (y > -9999 && p.y < y - .3f) f._Out(new Vector3(p.x, y + .05f, p.z)); } }
    }

    // ---- food in my hands ------------------------------------------------------------------------------------------------------
    public void _Hold(LabFood f) { for (int i = 0; i < nHeld; i++) if (held[i] == f) return; if (nHeld < 4) held[nHeld++] = f; eggLast = f.transform.position; tick.enabled = true; }
    public void _Unhold(LabFood f) { for (int i = 0; i < nHeld; i++) if (held[i] == f) { held[i] = held[--nHeld]; held[nHeld] = null; return; } }
    public Vector3 _Mouth() { VRCPlayerApi me = Networking.LocalPlayer; if (me == null) return Vector3.up * -99; VRCPlayerApi.TrackingData h = me.GetTrackingData(VRCPlayerApi.TrackingDataType.Head); return h.position + h.rotation * new Vector3(0, -.075f, .06f); }
    public void _Tick()
    {
        if (stream.enabled && Time.time > streamAt) stream.enabled = false; if (nHeld == 0) { if (!stream.enabled) tick.enabled = false; return; }
        for (int i = nHeld - 1; i >= 0; i--)
        {
            LabFood f = held[i]; if (f == null) continue;
            if (f.kind.cracks && f.cutX == 0) { Vector3 p = f.transform.position; float v = (p - eggLast).magnitude / Mathf.Max(.001f, Time.deltaTime); eggLast = p; if (v > .35f && Rim(p)) { f._Crack(); break; } }
        }
        if (Time.time < heldAt) return; heldAt = Time.time + .1f; Vector3 m = _Mouth(); for (int i = nHeld - 1; i >= 0; i--) if (held[i] != null) held[i]._NearMouth(m);
    }
    bool Rim(Vector3 p) { for (int i = 0; i < nNearD; i++) { LabDish d = nearD[i]; if (!d.packs) continue; Vector3 l = d.anchor.InverseTransformPoint(p); if (Mathf.Abs(l.y - d.depth) > .035f) continue; if (Mathf.Abs(Mathf.Sqrt(l.x * l.x + l.z * l.z) - d.radius) < .03f) return true; } return false; }

    // ---- sounds and feel ---------------------------------------------------------------------------------------------------------
    public void _Play(AudioClip c, Vector3 at, float vol, float pitch) { if (c == null) return; AudioSource s = voices[voice]; voice = (voice + 1) % voices.Length; s.transform.position = at; s.pitch = pitch * Random.Range(.94f, 1.07f); s.PlayOneShot(c, vol * volGain); }
    public void _CutSound(int sound, Vector3 at) { AudioClip[] l = sound < 2 ? chopHard : chopSoft; if (l.Length > 0) _Play(l[Random.Range(0, l.Length)], at, sound == 0 ? .9f : .65f, sound == 0 ? 1.22f : sound == 1 ? 1 : .8f); }
    public void _BiteSound(Vector3 at) { _Play(bite, at, .6f, 1); }
    public void _PlopSound(Vector3 at) { _Play(plop, at, .35f, 1); }
    public void _CrackAt(Vector3 at) { _Play(crack, at, .8f, 1.5f); shells.transform.position = at; shells.Emit(9); }
    public void _Buzz(VRC_Pickup.PickupHand h, float seconds, float strength) { VRCPlayerApi me = Networking.LocalPlayer; if (me != null && h != VRC_Pickup.PickupHand.None) me.PlayHapticEventInHand(h, seconds, strength, 120); }
    // what is poured leaves the lip the way the lip points, then falls: a curve down to height y, a little sway that grows on the way,
    // and drops where it lands. Returns where that is. (Cor 12-22: pouring should look more real; it was a straight line)
    public ParticleSystem splash; public Renderer splashSkin; MaterialPropertyBlock splashBlock; float splashAt;
    public Vector3 _Arc(LineRenderer line, Vector3 a, Vector3 dir, float speed, float y, float sway)
    {
        Vector3 v = new Vector3(dir.x, 0, dir.z); float h = v.magnitude; v = h > .001f ? v / h * (speed * Mathf.Clamp01(h * 1.5f)) : Vector3.zero; float s = Mathf.Max(0, -dir.y) * speed;
        float drop = Mathf.Max(.01f, a.y - y), T = (-s + Mathf.Sqrt(s * s + 19.62f * drop)) / 9.81f; Vector3 side = h > .001f ? new Vector3(-v.z, 0, v.x).normalized : Vector3.right, p = a; float now = Time.time * 23f;
        line.positionCount = 10; for (int i = 0; i < 10; i++) { float k = i / 9f, t = T * k; p = a + v * t + Vector3.down * (s * t + 4.905f * t * t) + side * (Mathf.Sin(now + i * 1.7f) * sway * k * k); line.SetPosition(i, p); }
        return p;
    }
    public void _Splash(Vector3 at, Color c, int n) { if (splash == null || Time.time < splashAt) return; splashAt = Time.time + .07f; if (splashBlock == null) splashBlock = new MaterialPropertyBlock(); splashBlock.SetColor("_Tint", c); splashSkin.SetPropertyBlock(splashBlock); splash.transform.position = at; splash.Emit(n); }
    public void _Stream(Vector3 a, Vector3 dir, float y, Color c) { stream.enabled = true; streamAt = Time.time + .16f; stream.startColor = c; stream.endColor = c; Vector3 e = _Arc(stream, a, dir, .5f, y, .004f); _Splash(e, c, 3); tick.enabled = true; }

    // ---- the bell: what was used goes back, one thing at a time over two seconds, each in one send ------------------------------------------------------------------------
    public void _Restock() { if (reset >= 0) return; reset = 0; _RestockStep(); }
    public void _RestockStep()
    {
        int all = dishes.Length + foods.Length + extras.Length; if (reset < all) { if (reset < dishes.Length) dishes[reset]._Reset(); else if (reset < dishes.Length + foods.Length) foods[reset - dishes.Length]._Reset(); else extras[reset - dishes.Length - foods.Length].SendCustomEvent("_Reset"); }
        reset++; if (reset < all) SendCustomEventDelayedSeconds(nameof(_RestockStep), .018f); else reset = -1;
    }
    public bool _AtHome(Transform t, Transform home) { return (t.position - home.position).sqrMagnitude < .0004f && Quaternion.Angle(t.rotation, home.rotation) < 5; }
    // back to its place and at rest there. SetKinematic sends the pose and the state together
    public void _Home(ItemSync s, Rigidbody rb, Transform home, bool kin)
    {
        s.TakeOwn(); s.held = false; s.ride = -1; s.carried = false; if (home != null) { s.transform.SetPositionAndRotation(home.position, home.rotation); if (rb != null) { rb.position = home.position; rb.rotation = home.rotation; } }
        if (rb != null && !rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; } s.rest = true; s.SetKinematic(kin); if (rb != null && !kin) rb.Sleep();
    }
    public bool _Kin(ItemSync s, Rigidbody rb) { return s.moved ? s.kin : rb != null && rb.isKinematic; }
}
