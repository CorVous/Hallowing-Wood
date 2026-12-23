using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// Spoon, fork and rice spoon. In a heap it shoves the food about and, moved round, mixes it. Lifted out of a bowl (or Use
// in any dish) it carries a mouthful; at the mouth that is eaten. The rice spoon carries rice from the cooker to a dish.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LabUtensil : UdonSharpBehaviour
{
    public LabKitchen kitchen; public ItemSync isync; public ItemTick tick; public Transform tip, home; public bool ricer; public LabKind riceKind;
    public MeshFilter morsel; public MeshRenderer morselSkin;
    bool held; int food = -1; LabDish inside; Vector3 last; float path, useAt, eatAt; VRCPickup pick; Collider[] cols; MaterialPropertyBlock b; bool deep;

    void Start() { cols = GetComponents<Collider>(); pick = (VRCPickup)GetComponent(typeof(VRCPickup)); if (b == null) Show(0, 0); }
    public void _ItemOwner() { }
    public void _ItemNet() { kitchen._Ghost(cols, isync.held); int f = (isync.s0 & 255) - 1; if (food >= 0 && f < 0 && !ricer) kitchen._BiteSound(tip.position); food = f; Show(isync.s1, isync.f0); }
    void Set(int f, int cell, float cook) { food = f; isync.s0 = f + 1; isync.s1 = cell; isync.f0 = cook; isync.Send(); Show(cell, cook); }
    public override void OnPickup() { held = true; kitchen._Ghost(cols, true); isync.TakeOwn(); last = tip.position; tick.enabled = true; }
    public override void OnDrop() { held = false; kitchen._Ghost(cols, false); Leave(); }
    public void _Fresh() { food = -1; isync.s0 = 0; isync.s1 = 0; isync.f0 = 0; isync.Send(); Show(0, 0); }
    public void _Reset() { if (food < 0 && !pick.IsHeld && kitchen._AtHome(transform, home)) return; if (pick.IsHeld) pick.Drop(); food = -1; isync.s0 = 0; isync.s1 = 0; isync.f0 = 0; Show(0, 0); Rigidbody rb = GetComponent<Rigidbody>(); kitchen._Home(isync, rb, home, kitchen._Kin(isync, rb)); }

    // the mouthful: a few of the food's own pieces on the tip
    void Show(int cell, float cook)
    {
        if (b == null) b = new MaterialPropertyBlock(); morselSkin.enabled = food >= 0; if (food < 0) return; LabKind k = ricer ? riceKind : kitchen.kinds[food]; morsel.sharedMesh = k.cells; morselSkin.sharedMaterial = k.material; morselSkin.localBounds = new Bounds(Vector3.zero, Vector3.one * .3f);
        Vector4[] p = new Vector4[64], r = new Vector4[64], d = new Vector4[64]; int put = 0, n = k.centre.Length, most = ricer ? 7 : 3; for (int i = 0; i < 64; i++) r[i] = new Vector4(0, 0, 0, 1);
        int want = -1; for (int i = 0; i < n && put < most; i++)
        {
            int c = (cell + i) % n; if (want < 0) want = k.part[c]; if (k.part[c] != want) continue; float size = Mathf.Max(k.half[c].x, Mathf.Max(k.half[c].y, k.half[c].z)), w = Mathf.Min(1, (ricer ? .017f : .0095f) / size), a = put * 2.4f; float o = ricer ? .013f : .006f; if (put == 0) o = 0; Quaternion q = Quaternion.Euler(put * 40, put * 130, put * 25); p[c] = new Vector4(Mathf.Cos(a) * o, .004f + put * .0022f, Mathf.Sin(a) * o, w); r[c] = new Vector4(q.x, q.y, q.z, q.w); d[c] = new Vector4(63, 0, 0, 0); put++;
        }
        b.SetVectorArray("_PA", p); b.SetVectorArray("_RA", r); b.SetVectorArray("_PB", p); b.SetVectorArray("_RB", r); b.SetVectorArray("_CD", d); b.SetFloat("_Posed", 1); b.SetVector("_Move", new Vector4(-100, 1, 0, 0)); b.SetFloat("_Cook", cook); morselSkin.SetPropertyBlock(b);
    }
    void Leave() { if (inside == null) return; inside._Members(); for (int i = 0; i < inside.nMem; i++) inside.mem[i]._ShoveEnd(); inside = null; }

    public void _Tick()
    {
        if (!held) { tick.enabled = false; return; }
        Vector3 p = tip.position; LabDish d = kitchen._In(p); if (d != inside) { LabDish was = inside; Leave(); inside = d; path = 0; deep = false; if (d != null) d._Members(); else if (was != null && was.eatFrom && food < 0 && p.y > last.y && !ricer) Scoop(was); }
        if (d != null)
        {
            if (d.riceSource) { if (ricer && food < 0) { Set(0, Random.Range(0, 12), .6f); kitchen._PlopSound(p); kitchen._Buzz(pick.currentHand, .08f, .5f); } last = p; return; }
            float step = (p - last).magnitude; path += step; int n = d.nMem; for (int i = 0; i < n; i++) d.mem[i]._Shove(p, .03f);
            if (n > 0 && step > .0015f && Time.frameCount % 7 == 0) kitchen._Buzz(pick.currentHand, .02f, Mathf.Clamp01(step * 20) * .35f);
            if (path > .26f && n > 0) { path = 0; d._Stir(); }
        }
        last = p;
        if (food >= 0 && !ricer && Time.time > eatAt && (kitchen._Mouth() - p).sqrMagnitude < .0081f) Eat();
        if (food >= 0 && ricer && tip.up.y < .35f) Serve();
    }
    void Scoop(LabDish d)
    {
        d._Members(); if (d.nMem == 0) return; LabFood f = d.mem[(d.stirs * 3 + Time.frameCount) % d.nMem]; if (f.kind.cracks && f.cutX == 0) return; Take(f); d._Dirty();
    }
    void Take(LabFood f)
    {
        f._Blocks(); int c = 0; for (int i = 0; i < f.kind.centre.Length; i++) if (f.cellB[i] >= 0) { c = i; break; } float cook = f.cook; int id = f.kindIdx; f._Bite(false); Set(id, c, cook); eatAt = Time.time + .4f; kitchen._Buzz(pick.currentHand, .05f, .5f);
    }
    void Eat() { kitchen._BiteSound(tip.position); kitchen._Buzz(pick.currentHand, .1f, .5f); Set(-1, 0, 0); eatAt = Time.time + .5f; }
    void Serve()
    {
        LabDish d = kitchen._Under(tip.position, .5f, true); if (d == null) d = kitchen._At(tip.position, null); if (d == null || d.riceSource) return;
        if (kitchen.rice.Length == 0) { LabFood g = kitchen._Give(kitchen._KindOf(riceKind), tip.position, Quaternion.identity, d, false); if (g != null) { g.cook = .6f; g._Push(); g._Look(); kitchen._Buzz(pick.currentHand, .08f, .5f); } }
        for (int i = 0; i < kitchen.rice.Length; i++) { LabFood f = kitchen.rice[i]; if (!f.hidden) continue; f.isync.TakeOwn(); f.hidden = false; f.gone = 0; f.cook = .6f; f.sauceA = 0; f.pile = true; f.transform.position = tip.position; f._Into(d, tip.position); kitchen._Buzz(pick.currentHand, .08f, .5f); break; }
        Set(-1, 0, 0);
    }
    // use: take a mouthful from what the tip is in or on; with one on it, eat it (or serve the rice)
    public override void OnPickupUseDown()
    {
        if (Time.time < useAt) return; useAt = Time.time + .25f; if (food >= 0) { if (ricer) Serve(); else Eat(); return; }
        LabDish d = inside != null ? inside : kitchen._Under(tip.position, .3f, true); if (ricer) { if (d != null && d.riceSource) Set(0, 3, .6f); return; }
        if (d != null && d.packs) { Scoop(d); return; }
        LabFood[] all = kitchen.nearF; LabFood best = null; float bd = .02f; for (int i = 0; i < kitchen.nNearF; i++) { LabFood f = all[i]; if (f.hidden || f.Held() || (f.kind.cracks && f.cutX == 0) || (f.dish >= 0 && kitchen.dishes[f.dish].locked)) continue; float q = (f.transform.position - tip.position).sqrMagnitude; if (q < bd) { bd = q; best = f; } } if (best != null) Take(best);
    }
}
