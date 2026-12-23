using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// A sauce bottle, or a carton or bucket of something wet. Turned over, or while Use is held, it pours: sauce draws a line
// where it lands, broth and water fill the dish below.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LabBottle : UdonSharpBehaviour
{
    public LabKitchen kitchen; public ItemSync isync; public ItemTick tick; public Transform nozzle, home; public int sauce; public bool wet; public int liquid; public float slant = .35f; public Color colour; public LineRenderer line; public AudioSource sound; public AudioClip[] squirts;
    bool held, use, on, fresh; float nextAt; LabDish under; int look; VRCPickup pick; Collider[] cols;
    void Start() { if (sound != null && sound.clip != null) sound.clip.LoadAudioData(); for (int i = 0; i < squirts.Length; i++) squirts[i].LoadAudioData(); cols = GetComponents<Collider>(); pick = (VRCPickup)GetComponent(typeof(VRCPickup)); line.enabled = false; }
    public void _ItemOwner() { }
    public void _ItemNet() { kitchen._Ghost(cols, isync.held); bool o = isync.s0 == 1; if (o != on) { on = o; line.enabled = o; Sound(); if (o) tick.enabled = true; } }
    public override void OnPickup() { held = true; kitchen._Ghost(cols, true); use = false; isync.TakeOwn(); tick.enabled = true; }
    public override void OnDrop() { held = false; kitchen._Ghost(cols, false); use = false; Flow(false); }
    public override void OnPickupUseDown() { use = true; }
    public override void OnPickupUseUp() { use = false; }
    public void _Fresh() { on = false; line.enabled = false; Sound(); isync.s0 = 0; isync.Send(); }
    public void _Reset() { if (!on && !pick.IsHeld && kitchen._AtHome(transform, home)) return; if (pick.IsHeld) pick.Drop(); if (on) { on = false; line.enabled = false; Sound(); } isync.s0 = 0; Rigidbody rb = GetComponent<Rigidbody>(); kitchen._Home(isync, rb, home, kitchen._Kin(isync, rb)); }
    void Sound() { if (sound == null) return; if (!on) { if (wet) sound.Stop(); return; } if (squirts.Length > 0) { sound.clip = squirts[Random.Range(0, squirts.Length)]; sound.pitch = Random.Range(.92f, 1.08f); } sound.Play(); }
    void Flow(bool o) { if (o == on) return; on = o; fresh = true; line.enabled = o; isync.s0 = o ? 1 : 0; isync.Send(); Sound(); }
    public void _Tick()
    {
        if (!held && !(on && !isync.Mine())) { if (on) Flow(false); tick.enabled = false; return; }
        if (held) Flow(use || Vector3.Dot(nozzle.up, Vector3.down) > slant); if (!on) return;
        Vector3 a = nozzle.position; if (look-- <= 0) { look = 2; under = kitchen._Under(a, .8f, false); } LabDish d = under; Vector3 l = Vector3.zero; float drop = .45f; if (d != null) { l = d.anchor.InverseTransformPoint(a); drop = l.y - (wet ? d._WaterY() : d._Top(l.x, l.z)); }
        Vector3 e = kitchen._Arc(line, a, nozzle.up, wet ? .55f : .3f, a.y - Mathf.Max(.01f, drop), wet ? .004f : .0012f); if (d != null) l = d.anchor.InverseTransformPoint(e); if (wet) kitchen._Splash(e, colour, 2);
        if (Time.time < nextAt) return; nextAt = Time.time + (wet ? .16f : .035f); if (!held) { if (wet && d != null && d.holds) d._FillHere(liquid); return; } if (d == null) { Loose(e); fresh = true; return; }
        if (wet) { if (d.holds) d._Fill(liquid); } else if (d.sauce != null) { if (d.sauce._Add(l.x, l.z, sauce, fresh)) { fresh = false; kitchen._Buzz(pick.currentHand, .02f, .2f); } }
    }
    // straight onto food that lies in no dish
    float looseAt; int looseI; void Loose(Vector3 e) { if (wet || Time.time < looseAt) return; int n = kitchen.nNearF; if (looseI >= n) looseI = 0; int to = Mathf.Min(n, looseI + 10); for (int i = looseI; i < to; i++) { LabFood f = kitchen.nearF[i]; if (f.hidden || f.dish >= 0) continue; Vector3 d = f.transform.position - e; if (d.x * d.x + d.z * d.z < .003f && d.y < .1f && d.y > -.5f) { f.isync.TakeOwn(); f.sauceK = sauce; f.sauceA = Mathf.Min(7, f.sauceA + 1); f._Push(); f._Look(); looseAt = Time.time + .3f; return; } } looseI = to; }
}
