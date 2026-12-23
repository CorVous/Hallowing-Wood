using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// Knows every food and dish of one cooking spot: finds the dish under a point, warms what is on the fire twice a second,
// plays the sounds, and puts everything back when the bell is rung.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LabKitchen : UdonSharpBehaviour
{
    public LabFood[] foods; public LabDish[] dishes; public LabFood[] rice; public UdonSharpBehaviour[] extras; public LabPacker packer; public Transform items, fire; public ItemTick tick;
    public Color[] sauces; public AudioSource[] voices; public AudioClip[] chopHard, chopSoft; public AudioClip bite, sip, plop, peel, crack; public ParticleSystem shells; public LineRenderer stream;
    public float floorY = -2, fireRadius = .6f;
    LabFood[] held = new LabFood[4]; int nHeld, voice, reset = -1, slowAt, clipAt; float heldAt, streamAt; Vector3 eggLast; float[] slowT = new float[10]; [HideInInspector] public int foodVer;   // goes up when any food changes its dish: dishes count their food again only then

    void Start() { for (int i = 0; i < foods.Length; i++) foods[i].Init(); SendCustomEventDelayedSeconds(nameof(_Slow), 1); SendCustomEventDelayedSeconds(nameof(_Clips), 1.5f); }
    // sounds load one at a time beforehand, not in the frame of the first cut
    public void _Clips() { AudioClip c = null; int h = chopHard.Length; if (clipAt < h) c = chopHard[clipAt]; else if (clipAt < h * 2) c = chopSoft[clipAt - h]; else if (clipAt == h * 2) c = bite; else if (clipAt == h * 2 + 1) c = sip; else if (clipAt == h * 2 + 2) c = plop; else if (clipAt == h * 2 + 3) c = peel; else if (clipAt == h * 2 + 4) c = crack; else return; clipAt++; if (c != null) c.LoadAudioData(); SendCustomEventDelayedSeconds(nameof(_Clips), .15f); }
    // a held thing passes through others: a spoon must not push the pan off the fire
    public void _Ghost(Collider[] c, bool on) { if (c == null) return; for (int i = 0; i < c.Length; i++) c[i].isTrigger = on; }
    public float _Rnd(int s) { float v = Mathf.Sin(s * 12.9898f + 4.1f) * 43758.547f; return v - Mathf.Floor(v); }
    public Vector4 _Sauce(int k, float a) { Color c = sauces[Mathf.Clamp(k, 0, sauces.Length - 1)]; return new Vector4(c.r, c.g, c.b, a); }

    // ---- finding dishes ---------------------------------------------------------------------------------------------------
    bool Over(LabDish d, Vector3 l, float more) { if (d.packs) { float r = d.radius + more; return l.x * l.x + l.z * l.z < r * r; } return Mathf.Abs(l.x) < d.half.x + more && Mathf.Abs(l.z) < d.half.z + more; }
    // the dish a food let go here belongs to
    public LabDish _At(Vector3 p, LabFood f)
    {
        LabDish best = null; float by = 9; float low = f == null ? 0 : f.kind.bodyHalf.y; for (int i = 0; i < dishes.Length; i++) { LabDish d = dishes[i]; if (!d.accept || (d.lidClosed != null && !d.lidOff)) continue; Vector3 l = d.anchor.InverseTransformPoint(p); if (d.anchor.up.y < .6f && !d.stick) continue; if (l.y - low > .1f || l.y < -.05f || !Over(d, l, d.stick ? .02f : .005f)) continue; if (l.y < by) { by = l.y; best = d; } }
        return best;
    }
    public LabDish _Under(Vector3 p, float reach, bool packs) { return Below(p, reach, packs, null); }
    public LabDish _UnderBut(Vector3 p, float reach, LabDish not) { return Below(p, reach, false, not); }
    LabDish Below(Vector3 p, float reach, bool packs, LabDish not)
    {
        LabDish best = null; float by = 9; for (int i = 0; i < dishes.Length; i++) { LabDish d = dishes[i]; if (d == not || d.stick || !d.accept || (packs && !d.packs) || d.anchor.up.y < .7f || (d.lidClosed != null && !d.lidOff)) continue; Vector3 l = d.anchor.InverseTransformPoint(p); if (l.y < -.03f || l.y > reach || !Over(d, l, .025f)) continue; if (l.y < by) { by = l.y; best = d; } }
        return best;
    }
    // the heap a spoon's tip is in
    public LabDish _In(Vector3 p) { for (int i = 0; i < dishes.Length; i++) { LabDish d = dishes[i]; if (!d.packs && !d.riceSource) continue; Vector3 l = d.anchor.InverseTransformPoint(p); if (l.y > -.03f && l.y < d.depth + .035f && Over(d, l, -.004f)) return d; } return null; }

    // ---- fire ----------------------------------------------------------------------------------------------------------------
    public float _Fire(Vector3 p) { Vector3 d = p - fire.position; float r = Mathf.Sqrt(d.x * d.x + d.z * d.z); if (r > fireRadius || d.y < -.25f || d.y > 1) return 0; return Mathf.Clamp01((fireRadius - r) / (fireRadius * .5f)) * Mathf.Clamp01(1.25f - Mathf.Max(0, d.y - .1f) * 1.7f); }
    // a tenth of everything each time, so all of it twice a second
    public void _Slow()
    {
        SendCustomEventDelayedSeconds(nameof(_Slow), .05f); int k = slowAt; slowAt = (k + 1) % 10; float now = Time.time, dt = Mathf.Min(1, now - slowT[k]); slowT[k] = now;
        for (int i = k; i < dishes.Length; i += 10) { LabDish d = dishes[i]; d._Warm(dt); if (d.isync != null && d.anchor.position.y < floorY && d.isync.Mine()) d._Reset(); }
        VRCPlayerApi me = Networking.LocalPlayer; Vector3 eye = me != null ? me.GetPosition() : Vector3.zero;
        for (int i = k; i < foods.Length; i += 10) { LabFood f = foods[i]; if (f.hidden) continue; Vector3 p = f.transform.position; float ex = p.x - eye.x, ez = p.z - eye.z; f._Far(ex * ex + ez * ez > 6.25f); float h = f.dish >= 0 && !dishes[f.dish].stick ? dishes[f.dish].heat : _Fire(p); if (h > .05f || f.cook > 0) f._Heat(h, dt); if (p.y < floorY && f.isync.Mine()) f._Reset(); }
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
    bool Rim(Vector3 p) { for (int i = 0; i < dishes.Length; i++) { LabDish d = dishes[i]; if (!d.packs) continue; Vector3 l = d.anchor.InverseTransformPoint(p); if (Mathf.Abs(l.y - d.depth) > .035f) continue; if (Mathf.Abs(Mathf.Sqrt(l.x * l.x + l.z * l.z) - d.radius) < .03f) return true; } return false; }

    // ---- sounds and feel ---------------------------------------------------------------------------------------------------------
    public void _Play(AudioClip c, Vector3 at, float vol, float pitch) { if (c == null) return; AudioSource s = voices[voice]; voice = (voice + 1) % voices.Length; s.transform.position = at; s.pitch = pitch * Random.Range(.94f, 1.07f); s.PlayOneShot(c, vol); }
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
