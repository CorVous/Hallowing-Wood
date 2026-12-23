using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// Anything food can lie in or on. Two sorts: a dish that packs (pan, pot, bowl, plate) heaps its food by itself; a flat
// one (board, tray, carton, tin, stick) keeps each food where it was put. Held at a slant it lets its food slide off, one
// thing after another; a flick upward tosses it. Costs nothing while nobody holds it.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LabDish : UdonSharpBehaviour
{
    public LabKitchen kitchen; public ItemSync isync; public int id; public Transform anchor; public ItemTick tick; public LabSauce sauce;
    [Header("Shape (metres, from the anchor on its floor)")]
    public bool packs = true, stack, stand, stick; public float radius = .1f, floorRadius = .08f, depth = .04f, curve = 2, sink; public Vector3 half = new Vector3(.1f, .02f, .1f);
    [Header("What it does")]
    public bool accept = true, grab, holds, tips = true, tosses, eatFrom, riceSource, locked; public Transform home;
    public Transform water; public Renderer waterSkin; public float waterTop = .05f, waterLow = .05f; public AudioSource sizzle, boil; public ParticleSystem steam, smoke;
    public GameObject lidClosed, lidOpen;

    [Header("What a packet holds until it is opened: a kind of food, where each lies (metres) and how it is turned")]
    public int fillKind = -1; public Vector3[] fillAt; public float[] fillYaw; [HideInInspector] public bool filled;
    [Header("A stick from the forest: only while it is still a stick")] public WoodPiece wood;
    [HideInInspector] public int liveAt = -1, nearAt = -1, nAll; [HideInInspector] public LabFood[] all; [HideInInspector] public bool stale = true; [HideInInspector] public float slowT, hotUntil;
    [HideInInspector] public int stirs, level, liquid, tosses_; [HideInInspector] public bool lidOff; [HideInInspector] public bool stirred; [HideInInspector] public Vector4 glaze;
    [HideInInspector] public LabFood[] mem; [HideInInspector] public int nMem; [HideInInspector] public float heat;
    bool ready, held; VRCPickup pick; Collider[] cols; Rigidbody rb; float pourAt, wetAt, biteAt, lastY, vy, peak, peakAt; float[] top, layers; int tg, tl; bool soon; float tr; MaterialPropertyBlock wb; bool first = true;

    // a closed lid hides what is inside
    public bool _Shut() { return lidClosed != null && !lidOff; }
    public void Init() { if (ready) return; ready = true; mem = new LabFood[16]; pick = (VRCPickup)GetComponent(typeof(VRCPickup)); rb = GetComponent<Rigidbody>(); cols = GetComponents<Collider>(); wb = new MaterialPropertyBlock(); }
    void Start() { Init(); _Show(); }
    void OnEnable() { if (kitchen != null) kitchen._DishOn(this); }
    void OnDisable() { if (kitchen != null) kitchen._DishOff(this); }
    public bool _Usable() { return wood == null || (wood.isLive && !wood.isSplit); }
    // opened: what it holds becomes real food
    public void _Open()
    {
        if (filled || fillKind < 0) return; filled = true; _Own(); for (int i = 0; i < fillAt.Length; i++) kitchen._Give(fillKind, anchor.TransformPoint(fillAt[i]), anchor.rotation * Quaternion.Euler(0, fillYaw[i], 0), this, false); _Push();
    }
    // as new, for whoever just took it from the shack
    public void _Fresh() { Init(); _Own(); _Empty(); stirs = 0; level = 0; liquid = 0; lidOff = false; filled = false; hotUntil = 0; heat = 0; if (sauce != null) sauce._Clear(); _Push(); _Show(); LabTin t = GetComponent<LabTin>(); if (t != null) t._Reset(); else if (lidClosed == null) _Open(); }
    public bool _Empty() { bool any = nAll > 0; for (int i = nAll - 1; i >= 0; i--) if (i < nAll) all[i]._Vanish(); return any; }

    public void _Push() { if (isync == null) return; Pack(); isync.Send(); }
    void Pack() { isync.s0 = (stirs & 255) | ((level & 15) << 8) | ((liquid & 7) << 12) | ((tosses_ & 15) << 15) | (lidOff ? 1 << 19 : 0) | (1 << 20) | (filled ? 1 << 21 : 0); }
    // the level while something runs in or out: now and then, the others pour along by themselves
    void Soon(float s) { if (soon) return; soon = true; SendCustomEventDelayedSeconds(nameof(_PushSoon), s); }
    public void _PushSoon() { soon = false; if (isync != null && isync.Mine()) _Push(); }
    public void _ItemOwner() { }
    public void _ItemNet()
    {
        Init(); kitchen._Ghost(cols, isync.held); int a = isync.s0; if (a == 0) return; int s = a & 255, l = (a >> 8) & 15, t = (a >> 15) & 15; bool mixed = s != stirs, up = t != tosses_; stirs = s; bool wet = l != level; level = l; liquid = (a >> 12) & 7; tosses_ = t; lidOff = (a & (1 << 19)) != 0; filled = (a & (1 << 21)) != 0;
        if (up && !first) Fling(2f); if (mixed || wet) { stirred = mixed; if (packs) _Dirty(); } first = false; _Show();
    }
    public void _Own() { if (isync != null) isync.TakeOwn(); }

    // ---- what is in it -------------------------------------------------------------------------------------------------
    public void _Members()
    {
        Init(); if (!stale) return; stale = false; nMem = 0;
        for (int i = 0; i < nAll && nMem < 16; i++) { LabFood f = all[i]; int j = nMem++; while (j > 0 && mem[j - 1].order > f.order) { mem[j] = mem[j - 1]; j--; } mem[j] = f; }
    }
    public void _Add(LabFood f) { if (all == null) all = new LabFood[8]; if (nAll == all.Length) { LabFood[] b = new LabFood[nAll * 2 + 8]; System.Array.Copy(all, b, nAll); all = b; } all[nAll++] = f; stale = true; }
    public void _Remove(LabFood f) { for (int i = 0; i < nAll; i++) if (all[i] == f) { all[i] = all[--nAll]; all[nAll] = null; break; } stale = true; }
    public int _NextOrder() { _Members(); return nMem == 0 ? 1 : mem[nMem - 1].order + 1; }
    public int _FreeSpot() { _Members(); bool a = false; for (int i = 0; i < nMem; i++) if (mem[i].px < 8) a = true; return a ? 13 : 2; }
    // how much more goes in before the heap would be too high; what does not fit stays where it is
    bool Bed(LabFood f) { return f.kind.starch && f.kind.whole == null; }
    public float _Free()
    {
        if (!packs || stack || isync == null) return 9; _Members(); if (nMem >= 16) return 0; float v = 0; bool bed = false; for (int i = 0; i < nMem; i++) { LabFood m = mem[i]; if (Bed(m)) bed = true; else v += m._Vol(); }
        float r = bed ? radius * .8f : radius; return 3.1416f * r * r * (depth * (bed ? .45f : .6f) + radius * .25f) * 1.15f - v;
    }
    // what slides out next, and how many of its 31 parts: all of it, or when not everything fits an equal share of each food
    LabFood Slides(LabDish to)
    {
        share = 31; int i = nMem - 1; if (to == null) { while (i >= 0 && mem[i].kind.core) i--; return i < 0 ? null : mem[i]; }
        float free = to._Free(), all = 0, fresh = 0; for (int k = 0; k < nMem; k++) { LabFood m = mem[k]; if (m.kind.core || Bed(m)) continue; all += m._Vol(); if (m._Splits()) fresh += m._Vol(); }
        float q = fresh > 0 ? free / fresh : 1; if (free >= all * .97f) q = 1;
        for (; i >= 0; i--)
        {
            LabFood m = mem[i]; if (m.kind.core) continue; if (Bed(m) || free >= all * .97f || (fresh <= 0 && free > m._Vol())) return m;
            if (fresh > 0 && q > .12f && m._Splits()) { share = Mathf.Clamp(Mathf.RoundToInt(q * 31), 4, 31); return m; }
        }
        return null;
    }
    int share;
    public void _Dirty() { if (packs) kitchen.packer._Dish(this); }
    public float _WaterY() { return level > 0 ? Mathf.Lerp(waterLow, waterTop, level / 15f) : 0; }
    public Color _Liquid()
    {
        Color c = liquid == 2 ? new Color(.92f, .9f, .84f) : liquid == 1 ? new Color(.66f, .16f, .05f) : new Color(.45f, .68f, .88f); if (mem == null) return c;
        for (int i = 0; i < nMem; i++) if (mem[i].kind.soup && liquid == 0) c = Color.Lerp(new Color(.45f, .68f, .88f), new Color(.8f, .5f, .14f), Mathf.Clamp01(.35f + mem[i].cook));   // noodles make a broth
        for (int i = 0; i < nMem; i++) { LabFood f = mem[i]; if (f == null) continue; c = Color.Lerp(c, f.kind.juice, f.kind.juiciness * Mathf.Clamp01(f.cook) * .45f); if (f.sauceA > 0) { Vector4 s = kitchen._Sauce(f.sauceK, 1); c = Color.Lerp(c, new Color(s.x, s.y, s.z), f.sauceA * .06f); } }
        return c;
    }
    public void _Packed(float[] H, float[] L, int l, int g, float r) { if (top == null) top = new float[H.Length]; System.Array.Copy(H, top, H.Length); if (stack) { if (layers == null) layers = new float[L.Length]; System.Array.Copy(L, layers, (l + 1) * H.Length); tl = l; } tg = g; tr = r; stirred = false; _Show(); }
    // one meal, one sauce: the juices of everything in here run together and wet all of it
    public void _Glaze()
    {
        if (level > 0) { Color l = _Liquid(); glaze = new Vector4(l.r, l.g, l.b, .45f); return; } if (stack || nMem == 0) { glaze = Vector4.zero; return; }
        Color c = Color.black; float w = 0; for (int i = 0; i < nMem; i++) { LabFood f = mem[i]; float a = f.kind.juiciness * Mathf.Clamp01(f.cook * 1.4f); c += f.kind.juice * a; w += a; if (f.sauceA > 0) { a = f.sauceA * .12f; Vector4 s = kitchen._Sauce(f.sauceK, 1); c += new Color(s.x, s.y, s.z) * a; w += a; } }
        if (w < .001f) { glaze = Vector4.zero; return; } glaze = new Vector4(c.r / w, c.g / w, c.b / w, Mathf.Clamp(w / nMem * 1.5f, .12f, .75f));
    }
    // the height of the food at a point when only the first few things lay there
    public float _TopAt(float x, float z, int l)
    {
        if (!stack || layers == null || nMem == 0 || l >= tl) return _Top(x, z); int gx = Mathf.Clamp((int)((x / tr * .5f + .5f) * tg), 0, tg - 1), gz = Mathf.Clamp((int)((z / tr * .5f + .5f) * tg), 0, tg - 1); return layers[l * tg * tg + gz * tg + gx];
    }
    // how high the food stands at a point of the dish
    public float _Top(float x, float z)
    {
        if (packs) { if (top == null || nMem == 0) return 0; int gx = Mathf.Clamp((int)((x / tr * .5f + .5f) * tg), 0, tg - 1), gz = Mathf.Clamp((int)((z / tr * .5f + .5f) * tg), 0, tg - 1); bool bed = true; for (int i = 0; i < nMem; i++) if (!mem[i].kind.starch) bed = false; return top[gz * tg + gx] + (bed ? .006f : 0); }
        float h = -sink; _Members(); for (int i = 0; i < nMem; i++) { LabFood f = mem[i]; Vector3 p = f.transform.localPosition, b = f.box.size * .5f; float r = Mathf.Max(b.x, b.z), dx = p.x - x, dz = p.z - z, q = (dx * dx + dz * dz) / (r * r); if (q < 1) h = Mathf.Max(h, p.y + b.y * Mathf.Sqrt(1 - q * q)); } return h;
    }

    public void _Show()
    {
        Init(); if (lidClosed != null) { lidClosed.SetActive(!lidOff); lidOpen.SetActive(lidOff); _Members(); for (int i = 0; i < nMem; i++) mem[i].skin.enabled = lidOff && !mem[i].hidden; }
        if (water == null) return; bool on = level > 0; if (water.gameObject.activeSelf != on) water.gameObject.SetActive(on); if (!on) return;
        float y = _WaterY(), t = depth > 0 ? Mathf.Sqrt(Mathf.Clamp01(y / depth)) : 1, r = Mathf.Lerp(floorRadius, radius, t); water.localPosition = new Vector3(0, y, 0); water.localScale = new Vector3(r * 2, 1, r * 2); _Members(); wb.SetColor("_Color", _Liquid()); waterSkin.SetPropertyBlock(wb);
    }

    // ---- stirring, tossing --------------------------------------------------------------------------------------------------
    public void _Stir()
    {
        _Own(); _Members(); bool only = nMem > 0; for (int i = 0; i < nMem; i++) if (!mem[i].kind.starch) only = false; if (!only) { stirs = (stirs + 1) & 255; if (stirs == 0) stirs = 6; } Coat(); for (int i = 0; i < nMem; i++) { LabFood f = mem[i]; if (f.kind.cracks && f.cutX == 1 && f.cook < .85f) { f.isync.TakeOwn(); f.cutX = 3; f._Push(); f._Seat(); } }
        stirred = true; _Push(); _Dirty(); _Show();
    }
    // drizzled sauce goes onto whatever lies here
    void Coat()
    {
        if (sauce == null || sauce.Count() == 0 || nMem == 0) return; int add = Mathf.Clamp(sauce.Count() / 5 + 1, 1, 7), k = sauce.LastKind();
        for (int i = 0; i < nMem; i++) { LabFood f = mem[i]; f.isync.TakeOwn(); f.sauceK = k; f.sauceA = Mathf.Min(7, f.sauceA + add); f._Push(); f._Look(); } sauce._Clear();
    }
    void Fling(float up) { _Members(); for (int i = 0; i < nMem; i++) mem[i]._Toss(up); }

    // ---- in the hand ----------------------------------------------------------------------------------------------------------
    public override void OnPickup() { if (wood != null) { kitchen._NearD(this, true); return; } held = true; Init(); kitchen._NearD(this, true); kitchen._Ghost(cols, true); _Own(); lastY = anchor.position.y; vy = 0; peak = 0; pourAt = Time.time + .3f; tick.enabled = true; }
    public override void OnDrop() { if (wood != null) return; held = false; kitchen._Ghost(cols, false); }
    public override void OnPickupUseDown() { if (lidClosed == null) return; _Own(); lidOff = !lidOff; kitchen._Play(kitchen.peel, transform.position, .5f, 1.3f); if (lidOff) _Open(); _Push(); _Show(); }
    public void _Tick()
    {
        if (!held) { tick.enabled = false; return; }
        float dt = Mathf.Max(Time.deltaTime, .001f), up = anchor.up.y, y = anchor.position.y, v = (y - lastY) / dt; lastY = y; vy = Mathf.Lerp(vy, v, .5f);
        if (tosses && up > .75f) { if (vy > peak) { peak = vy; peakAt = Time.time; } else if (peak > .85f && vy < peak * .4f) { if (Time.time - peakAt < .25f) Toss(Mathf.Clamp(peak * 1.25f, 1.2f, 3f)); peak = 0; } else if (Time.time - peakAt > .3f) peak = 0; }
        if (lidClosed != null && !lidOff) return;
        if (tips && !locked && up < .64f && Time.time > pourAt) { pourAt = Time.time + Mathf.Lerp(.16f, .34f, Mathf.Clamp01(up / .64f)); Spill(); }
        if (holds && level < 15 && up > .3f && kitchen.waters != null && Time.time > dipAt) { dipAt = Time.time + .1f; if (kitchen.waters.InWater(anchor.position)) { _Fill(0); _Fill(0); } }   // dipped in the lake
        if (level > 0 && up < .8f && Time.time > wetAt) { wetAt = Time.time + .1f; Pour(); }
        if (eatFrom && Time.time > biteAt) { Vector3 m = kitchen._Mouth(); Vector3 l = anchor.InverseTransformPoint(m); if (l.y > -.03f && l.y < .13f && l.x * l.x + l.z * l.z < (radius + .05f) * (radius + .05f)) { biteAt = Time.time + .8f; Eat(); } }
    }
    float dipAt;
    void Toss(float up) { _Members(); if (nMem == 0) return; tosses_ = (tosses_ + 1) & 15; Fling(up); kitchen._Buzz(pick.currentHand, .08f, .7f); SendCustomEventDelayedSeconds(nameof(_Landed), up * .16f); }
    public void _Landed() { kitchen._PlopSound(anchor.position); kitchen._Buzz(pick.currentHand, .06f, .5f); _Stir(); }
    Vector3 Lip() { Vector3 u = anchor.up, d = Vector3.down - u * Vector3.Dot(Vector3.down, u); d = d.sqrMagnitude > .001f ? d.normalized : anchor.forward; Vector3 l = anchor.InverseTransformDirection(d); float r = packs ? radius : Mathf.Min(half.x / Mathf.Max(.01f, Mathf.Abs(l.x)), half.z / Mathf.Max(.01f, Mathf.Abs(l.z))); return anchor.position + d * r + u * depth; }
    void Spill()
    {
        _Members(); if (nMem == 0) return; Coat(); Vector3 lip = Lip(); LabDish to = kitchen._UnderBut(lip, .7f, this); LabFood f = Slides(to); if (f == null) { pourAt = Time.time + .5f; return; } if (f.kind.cracks && f.cutX == 0 && stand) return; kitchen._Buzz(pick.currentHand, .05f, .4f);
        if (to != null) { int s = Mathf.Min(2, stirs); if (to.packs && to.stirs < s) { to._Own(); to.stirs = s; to._Push(); } if (share < 31) { f._Share(to, lip, share); return; } f._Into(to, lip); } else f._Out(lip + Vector3.down * .02f); if (!packs) return; _Dirty(); if (nMem <= 1) { stirs = 0; _Push(); }
    }
    void Pour() { _Own(); Vector3 lip = Lip(); LabDish to = kitchen._UnderBut(lip, .7f, this); level--; if (to != null && to.holds && to.level < 15) { if (hotUntil > Time.time) to._Hot(); to._Fill(liquid); } kitchen._Stream(lip, (lip - anchor.position - anchor.up * depth).normalized, to == null ? lip.y - .5f : to.anchor.position.y + to._WaterY(), _Liquid()); Soon(.3f); _Show(); if (level == 0) _Dirty(); }
    // boiling water softens dry noodles in a cup that is on no fire
    public void _Hot() { hotUntil = Time.time + 60; _Members(); for (int i = 0; i < nMem; i++) mem[i].isync.TakeOwn(); }
    public void _Fill(int kind) { _Own(); if (_FillHere(kind)) Soon(.8f); }
    // the same on the clients that only watch the bottle: the level sent later puts it right
    public bool _FillHere(int kind) { int l = level, q = liquid; if (level == 0 || kind != 0) liquid = kind; if (level < 15) level++; if (l == level && q == liquid) return false; _Show(); if ((level & 1) == 1) _Dirty(); return true; }
    void Eat() { _Members(); if (nMem > 0) { mem[nMem - 1]._Bite(true); kitchen._Buzz(pick.currentHand, .1f, .6f); if (packs) _Dirty(); } else if (level > 0) { _Own(); level--; _Push(); _Show(); kitchen._Play(kitchen.sip, anchor.position, .5f, 1); } }

    // ---- on the fire (kitchen, twice a second) ---------------------------------------------------------------------------------
    public void _Warm(float dt)
    {
        heat = isync == null ? 0 : kitchen._Fire(anchor.position); if (heat > .05f && packs) { _Members(); _Glaze(); } if (heat > .3f && level > 0) hotUntil = Time.time + 60; if (sizzle == null) return; float wet = 0, burn = 0; if (heat > .05f || sizzle.isPlaying) { _Members(); for (int i = 0; i < nMem; i++) { wet = Mathf.Max(wet, .45f + mem[i].kind.juiciness * .5f); burn = Mathf.Max(burn, mem[i].cook - 1.65f); } }
        float fry = level > 0 ? 0 : heat * wet * Mathf.Min(1, .5f + nMem * .17f), hot = level > 0 ? heat : 0; Loud(sizzle, fry * .55f * kitchen.volGain); if (boil != null) Loud(boil, hot * .5f * kitchen.volGain);
        if (steam != null) Rate(steam, level > 0 ? hot * 14 : fry * 7); if (smoke != null) Rate(smoke, burn > 0 ? Mathf.Min(14, burn * 30) : 0); if (level > 0 && heat > .05f) _Show();
    }
    void Loud(AudioSource s, float v) { if (v > .02f) { if (!s.isPlaying) s.Play(); s.volume = Mathf.Lerp(s.volume, v, .5f); } else if (s.isPlaying) { s.volume *= .4f; if (s.volume < .02f) s.Stop(); } }
    void Rate(ParticleSystem p, float r) { ParticleSystem.EmissionModule e = p.emission; if (r > .1f) { e.rateOverTimeMultiplier = r; if (!p.isPlaying) p.Play(); } else if (p.isPlaying) p.Stop(); }

    public void _Reset()
    {
        if (isync == null || (stirs == 0 && level == 0 && !lidOff && (sauce == null || sauce.Count() == 0) && (pick == null || !pick.IsHeld) && (home == null || kitchen._AtHome(transform, home)))) return; if (pick != null && pick.IsHeld) pick.Drop(); stirs = 0; level = 0; liquid = 0; lidOff = false; if (sauce != null) sauce._Clear(); Pack(); kitchen._Home(isync, rb, home, kitchen._Kin(isync, rb)); _Show(); _Dirty();
    }
}
