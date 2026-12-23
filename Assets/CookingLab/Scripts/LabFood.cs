using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// One food. Its whole state is small: which baked cuts are made, how cooked, how much is eaten, and which dish it is in.
// Everything seen (slices, dice, a heap in a pan) is worked out from that on every client. No per-frame work: poses go to
// the shader once and it moves the pieces.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LabFood : UdonSharpBehaviour
{
    public LabKitchen kitchen; public LabKind kind; public ItemSync isync; public int id;
    public MeshRenderer skin; public MeshFilter filter; public BoxCollider box;
    public int homeDish = -1, homePx = 8, homePz = 8, homeYaw; public bool homeHidden; public Transform home;
    public LabFood other;   // what this leaves behind when cut: the bare cob, the top of a bun. Hidden until then

    public LabFood twin; public bool rest_;   // twin: the share of this that goes along when a dish is too small for all of it; rest_: this is such a share

    [HideInInspector] public int kindIdx, reg = -1, liveAt = -1, nearAt = -1; [HideInInspector] public float freeAt = -9, slowT; [HideInInspector] public bool lost, far;   // the kitchen's books; lost: its dish is not there (yet) on this client

    // ---- state (packed into ItemSync s0, s1, f0) ----
    [HideInInspector] public int cutX, cutZ, dish = -1, gone;
    [HideInInspector] public int order, sauceK, sauceA, px, pz, yaw; [HideInInspector] public bool pile, hidden, parted;
    [HideInInspector] public float cook;

    // ---- blocks: pieces that move as one (see _Blocks) ----
    [HideInInspector] public int bN, bLo, bHi; [HideInInspector] public Vector3[] bMid, bHalf; [HideInInspector] public int[] cellB;
    [HideInInspector] public Vector4[] PA, RA, PB, RB, CD;
    bool ready, first = true, shown; VRCPickup pick; Rigidbody rb; MaterialPropertyBlock mpb; LabDish into; float sentCook, biteAt; int landTries; bool inHand;
    Vector3 pileHalf;

    public void Init()
    {
        if (ready) return; ready = true;
        bMid = new Vector3[64]; bHalf = new Vector3[64]; cellB = new int[64]; PA = new Vector4[64]; RA = new Vector4[64]; PB = new Vector4[64]; RB = new Vector4[64]; CD = new Vector4[64];
        for (int i = 0; i < 64; i++) { RA[i] = new Vector4(0, 0, 0, 1); RB[i] = RA[i]; }
        pick = (VRCPickup)GetComponent(typeof(VRCPickup)); rb = GetComponent<Rigidbody>(); mpb = new MaterialPropertyBlock();
        dish = homeDish; px = homePx; pz = homePz; yaw = homeYaw; hidden = homeHidden; kindIdx = kitchen._KindOf(kind); Pack(); kitchen._FoodMoved(this); freeAt = -9;
    }
    void Start() { Init(); if (first) { first = false; _Seat(); } }

    // ---- state in and out ----------------------------------------------------------------------------------------------
    public void _Push() { Pack(); isync.Send(); }
    void Pack()
    {
        isync.s0 = (cutX & 1023) | ((cutZ & 1023) << 10) | (((dish + 1) & 63) << 20) | ((gone & 31) << 26) | (rest_ ? 1 << 31 : 0);
        isync.s1 = (order & 1023) | ((sauceK & 7) << 10) | ((sauceA & 7) << 13) | ((px & 15) << 16) | ((pz & 15) << 20) | ((yaw & 15) << 24) | (pile ? 1 << 28 : 0) | (hidden ? 1 << 29 : 0) | (parted ? 1 << 30 : 0);
        isync.f0 = Mathf.Round(cook * 1000) + 4096 * ((dish + 1) >> 6) + 65536 * kindIdx; sentCook = cook;   // a float holds whole numbers up to 16 million exactly: cook, the high bits of the dish, the kind
    }
    public void _ItemOwner() { }
    public void _ItemNet()
    {
        // ItemSync has just laid this at its stored pose, which is where it was let go and not where its dish is now. Back on its seat
        // first, or the pieces count as last seen at that old place and glide in from there (Cor 12-22: food jumped away and back for others)
        int a = isync.s0, b = isync.s1; float f = isync.f0; Init(); isync.s0 = a; isync.s1 = b; isync.f0 = f; if (dish >= 0 && into != null) Place();
        if (a == 0 && b == 0 && f == 0) return; int fq = Mathf.RoundToInt(f), nk = fq >> 16; bool other_ = nk != kindIdx; if (other_) _Be(nk); rest_ = a < 0;
        int cx = a & 1023, cz = (a >> 10) & 1023, g = (a >> 26) & 31; bool cutNow = !other_ && (cx != cutX || cz != cutZ), npt = (b & (1 << 30)) != 0, ate = !other_ && g > gone && npt == parted; parted = npt;
        int nd = (((a >> 20) & 63) | (((fq >> 12) & 15) << 6)) - 1; bool moved = other_ || nd != dish || cx != cutX || cz != cutZ || g != gone;
        cutX = cx; cutZ = cz; gone = g; int no = b & 1023, nx = (b >> 16) & 15, nz = (b >> 20) & 15, ny = (b >> 24) & 15; bool np = (b & (1 << 28)) != 0, nh = (b & (1 << 29)) != 0;
        moved = moved || no != order || nx != px || nz != pz || ny != yaw || np != pile || nh != hidden || first;
        sauceK = (b >> 10) & 7; sauceA = (b >> 13) & 7; order = no; px = nx; pz = nz; yaw = ny; pile = np; hidden = nh; cook = (fq & 4095) * .001f; dish = nd < kitchen.dishes.Length ? nd : -1;
        if (!first) { if (cutNow && (cx | cz) != 0) kitchen._CutSound(kind.sound, transform.position); if (ate) kitchen._BiteSound(transform.position); }
        first = false;
        if (dish >= 0 && isync.chunk != null && isync.chunk.rider != null) isync.chunk.rider.Remove(isync);
        box.isTrigger = dish >= 0 || isync.held; if (moved) _Seat(); else { if (dish >= 0) Place(); _Look(); }
    }

    // from a few steps away a mesh with far fewer triangles does
    public void _Far(bool on) { if (far == on) return; far = on; if (filter.sharedMesh != null) filter.sharedMesh = Shape(shown); }
    Mesh Shape(bool cells) { if (cells || kind.whole == null) return far && kind.cellsFar != null ? kind.cellsFar : kind.cells; return far && kind.wholeFar != null ? kind.wholeFar : kind.whole; }
    public bool Whole() { return cutX == 0 && cutZ == 0; }
    public bool Diced() { return !kind.hasLoose && cutZ != 0; }
    // broth, rice and noodles are always in pieces
    public bool Pieces() { return kind.whole == null || !Whole(); }

    // ---- where it is ---------------------------------------------------------------------------------------------------
    void Place()
    {
        if (into == null) return;
        if (into.packs) { transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity); return; }
        float h = pile ? pileHalf.y : kind.bodyHalf.y; Quaternion q = Quaternion.Euler(0, yaw * 22.5f, 0); if (into.stand && !pile) { q = q * Quaternion.Euler(0, 0, 90); h = kind.bodyHalf.x; }
        transform.SetLocalPositionAndRotation(new Vector3((px - 7.5f) / 7.5f * into.half.x, h - into.sink, (pz - 7.5f) / 7.5f * into.half.z), q);
    }

    // put it where its state says, keep the pieces where they were seen last, and let them glide to their new places
    public void _Seat()
    {
        Init(); kitchen._FoodMoved(this); Matrix4x4 old = transform.localToWorldMatrix; Quaternion oq = transform.rotation;
        LabDish was = into; into = dish >= 0 && !hidden ? kitchen.dishes[dish] : null; lost = into != null && !into.gameObject.activeInHierarchy; if (lost) { into = null; lostAt = Time.time; }
        Transform par = into != null ? into.anchor : kitchen.items; if (transform.parent != par) transform.SetParent(par, true);
        if (!PileLay()) pileHalf = kind.bodyHalf;
        if (into != null || hidden || lost) rb.isKinematic = true;
        Place();
        skin.enabled = !hidden && !lost && (into == null || !into._Shut()); box.enabled = !hidden && !lost && (into == null || into.grab || kind.core); box.isTrigger = into != null || inHand || isync.held; pick.pickupable = !hidden && !lost && (into == null || kind.core || (into.grab && !into.locked));
        bool heap = into != null && into.packs; box.size = pile || heap ? pileHalf * 2 : kind.bodyHalf * 2; if (heap) { box.size = new Vector3(.05f, .04f, .05f); }
        bool cells = !hidden && (Pieces() || gone > 0 || heap);
        if (cells && shown) { Matrix4x4 m = transform.worldToLocalMatrix * old; Quaternion q = Quaternion.Inverse(transform.rotation) * oq; Shift(m, q); }
        if (cells && !shown) { for (int i = 0; i < kind.centre.Length; i++) { Vector3 c = kind.centre[i]; PB[i] = new Vector4(c.x, c.y, c.z, 0); RB[i] = new Vector4(0, 0, 0, 1); } if (kind.whole != null) { Matrix4x4 m = transform.worldToLocalMatrix * old; Quaternion q = Quaternion.Inverse(transform.rotation) * oq; Shift(m, q); } }
        if (cells != shown || filter.sharedMesh == null) { shown = cells; filter.sharedMesh = Shape(cells); if (cells) skin.localBounds = new Bounds(Vector3.zero, Vector3.one * .55f); else skin.localBounds = new Bounds(Vector3.zero, kind.bodyHalf * 2.1f); }
        if (cells) { for (int i = 0; i < 64; i++) { PA[i] = PB[i]; RA[i] = RB[i]; } Upload(0); }
        _Look();
        if (was != null && was != into && was.packs) was._Dirty();
        if (hidden) return;
        if (heap) into._Dirty(); else if (cells) { if (PileLay()) kitchen.packer._Food(this); else Row(); }
    }
    // its dish is switched off here. Often it is only late in coming on; if not, whoever drives the food lets it drop
    float lostAt;
    public void _Lost() { if (dish >= 0 && kitchen.dishes[dish].gameObject.activeInHierarchy) { _Seat(); return; } if (Time.time - lostAt > 4 && isync.Mine()) { if (kind.whole == null || kitchen.dishes[dish].lidClosed != null) _Vanish(); else _Out(transform.position); } }
    // ---- one food can become any other (kitchen._Give) ---------------------------------------------------------------------
    public void _Be(int k)
    {
        Init(); if (k == kindIdx || k < 0 || k >= kitchen.kinds.Length) return; kindIdx = k; kind = kitchen.kinds[k]; skin.sharedMaterial = kind.material; filter.sharedMesh = null; shown = false; vol = 0; pileHalf = kind.bodyHalf; if (kind.label.Length > 0) pick.InteractionText = kind.label; rb.mass = kind.mass;
    }
    public void _Clean(int k) { _Be(k); cutX = 0; cutZ = 0; gone = 0; cook = 0; sauceA = 0; sauceK = 0; order = 0; pile = false; parted = false; rest_ = false; dish = -1; shown = false; filter.sharedMesh = null; vol = 0; hover = false; }
    public void _Vanish() { isync.TakeOwn(); if (pick.IsHeld) pick.Drop(); inHand = false; kitchen._Unhold(this); hidden = true; dish = -1; gone = 0; Pack(); isync.rest = true; isync.SetKinematic(true); _Seat(); }
    // as it was put into the world, and nobody has moved it
    public bool _Untouched() { return !homeHidden && cutX == 0 && cutZ == 0 && gone == 0 && dish == homeDish && home != null && (transform.position - home.position).sqrMagnitude < .01f; }
    public bool _Still() { return rb.isKinematic || rb.IsSleeping(); }
    // out of the marshmallow bag it waits in the air for a hand, half a minute at most
    bool hover;
    public void _Hover() { hover = true; isync.SetKinematic(true); SendCustomEventDelayedSeconds(nameof(_HoverEnd), 30); }
    public void _HoverEnd() { if (!hover || hidden || dish >= 0 || inHand || !isync.Mine()) return; hover = false; isync.SetKinematic(false); isync.FlagDiscontinuity(); }
    bool PileLay() { return pile && Pieces(); }
    void Shift(Matrix4x4 m, Quaternion q)
    {
        int n = kind.centre.Length;
        for (int i = 0; i < n; i++) { Vector4 p = PB[i]; float w = p.w; p = m.MultiplyPoint3x4(p); p.w = w; PB[i] = p; Vector4 r = RB[i]; Quaternion k = q * new Quaternion(r.x, r.y, r.z, r.w); RB[i] = new Vector4(k.x, k.y, k.z, k.w); }
    }

    // ---- which pieces move together ------------------------------------------------------------------------------------
    // a block is what lies between two cuts; loose bits (kernels, shreds, crumbs) take over from a slice once it falls apart
    public void _Blocks() { rowAt = -1; _BlocksBegin(); while (!_BlocksSome(64)) { } }
    int[] slot, segX, segZ; int bAt, seen;
    public void _BlocksBegin()
    {
        Init(); int nx = kind.planeX.Length + 1, nz = kind.planeZ.Length + 1; bN = 0; seen = 0; bAt = 0; if (slot == null) { slot = new int[256]; segX = new int[16]; segZ = new int[16]; } System.Array.Clear(slot, 0, 256); int s = 0; for (int i = 0; i < nx; i++) { segX[i] = s; if (((cutX >> i) & 1) != 0) s++; } s = 0; for (int i = 0; i < nz; i++) { segZ[i] = s; if (((cutZ >> i) & 1) != 0) s++; }
    }
    // the next few cells; true when done
    public bool _BlocksSome(int count)
    {
        int n = kind.centre.Length; bool dice = Diced(); int to = Mathf.Min(n, bAt + count);
        int[] ix = kind.ix, iy = kind.iy, iz = kind.iz, part = kind.part; Vector3[] c = kind.centre, e = kind.half; bool solid = kind.whole != null, egg = kind.cracks, leaf = kind.tears && (cutX & 512) != 0 && kind.hasLoose, cored = (cutZ & 512) != 0;
        for (int i = bAt; i < to; i++)
        {
            int p = part[i], x = ix[i], b = -1; bool on; float open = 0;
            if (!solid) on = true;
            else if (egg) on = cutX == 0 ? p == 0 : (cutX & 2) == 0 ? p == 1 : p == 3;
            else if (leaf) on = p == 2;
            else { bool loose = kind.hasLoose && ((cutZ >> x) & 1) != 0; on = loose ? p == 1 || (p == 5 && !cored) : (p == 0 || (p == 4 && !dice)); if (kind.flatCut && (cutX & 6) != 0) on = on && iy[i] == ((cutX & 2) != 0 ? 0 : 1); }
            if (on)
            {
                if (p == 0 || p == 4)
                {
                    int z = iz[i], y = iy[i]; bool cy = dice || (kind.flatCut && cutX != 0);
                    int key = segX[x] + 16 * (kind.hasLoose ? 0 : segZ[z]) + 64 * (cy ? y : 0);
                    if (kind.flatCut) { key = cy ? 64 * y : 0; }
                    b = slot[key] - 1;
                    if (!kind.flatCut) { if (((cutX >> x) & 1) != 0) open += 1; if (x > 0 && ((cutX >> (x - 1)) & 1) != 0) open += 2; if (!kind.hasLoose) { if (((cutZ >> z) & 1) != 0) open += 16; if (z > 0 && ((cutZ >> (z - 1)) & 1) != 0) open += 32; } }
                    if (cy) open += 12;
                    if (b < 0) { b = bN++; slot[key] = b + 1; bMid[b] = c[i]; bHalf[b] = e[i]; }
                    else { Vector3 lo = Vector3.Min(bMid[b] - bHalf[b], c[i] - e[i]), hi = Vector3.Max(bMid[b] + bHalf[b], c[i] + e[i]); bMid[b] = (lo + hi) * .5f; bHalf[b] = (hi - lo) * .5f; }
                }
                else if (egg && p == 1) { if (bN == 0) { bN = 1; bMid[0] = c[i]; bHalf[0] = new Vector3(.046f, .012f, .046f); } b = 0; }
                else { b = bN++; bMid[b] = c[i]; bHalf[b] = e[i]; }
                seen++;
            }
            cellB[i] = b; Vector4 d = CD[i]; d.x = open; CD[i] = d;
        }
        bAt = to; if (to < n) return false;
        bLo = 0; bHi = bN; if (gone == 0) return true;
        // eaten or gone elsewhere: from the first piece on; of a share that came along, from the last piece back
        if (bN >= 6) { if (rest_) bHi = (31 - gone) * bN / 31; else bLo = Mathf.Max(1, gone * bN / 31); for (int i = 0; i < n; i++) { int b = cellB[i]; if (b >= 0 && (b < bLo || b >= bHi)) cellB[i] = -1; } }
        else { int take = Mathf.Max(1, gone * seen / 31), k = 0; for (int i = 0; i < n && k < take; i++) if (cellB[i] >= 0) { cellB[i] = -1; k++; } }
        return true;
    }

    // cut but not yet picked up: the slices lie as they fell from the knife, a little apart
    // The cut is felt and heard at once; the slices part over the next few frames, a share of the pieces in each
    int rowAt; bool rowing, rowB; Vector4[] NB, NR; float vol;
    void Row() { if (NB == null) { NB = new Vector4[64]; NR = new Vector4[64]; } rowAt = -1; if (rowing) return; rowing = true; SendCustomEventDelayedFrames(nameof(_RowStep), 1); }
    public void _RowStep()
    {
        if (hidden || !shown || PileLay() || (into != null && into.packs)) { rowing = false; return; }
        if (rowAt < 0) { _BlocksBegin(); rowAt = 0; rowB = true; }
        if (rowB) { if (_BlocksSome(24)) rowB = false; }
        else if (RowSome(20)) { rowing = false; for (int i = 0; i < 64; i++) { PB[i] = NB[i]; RB[i] = NR[i]; } _Go(.16f, .004f, .0f); Weigh(); return; }
        SendCustomEventDelayedFrames(nameof(_RowStep), 1);
    }
    // how much there is of it, for the room in a dish
    void Weigh() { vol = 0; for (int i = bLo; i < bHi; i++) { Vector3 h = bHalf[i]; vol += h.x * h.y * h.z * 8; } }
    public float _Vol() { if (vol > 0 && !Whole()) return vol; Vector3 h = kind.bodyHalf; return h.x * h.y * h.z * 4.4f; }
    public void _SetVol(float v) { vol = v; }
    bool RowSome(int count)
    {
        int n = kind.centre.Length, to = Mathf.Min(n, rowAt + count), all = 0; bool plain = kind.flatCut || kind.cracks || (cutX & 512) != 0; if (!plain) for (int k = 0; k < kind.planeX.Length; k++) all += (cutX >> k) & 1;
        for (int i = rowAt; i < to; i++)
        {
            int b = cellB[i]; Vector3 c = kind.centre[i]; Vector4 d = CD[i]; d.y = 0; d.z = 0; d.w = 0; CD[i] = d; if (b < 0) { NB[i] = new Vector4(c.x, c.y, c.z, 0); NR[i] = new Vector4(0, 0, 0, 1); continue; }
            Vector3 m = bMid[b]; float r = kitchen._Rnd(id * 7 + b), r2 = kitchen._Rnd(id * 13 + b * 3); int seg = plain ? 0 : segX[kind.ix[i]];
            Quaternion q = Quaternion.identity; Vector3 p = m + new Vector3((seg - all * .5f) * .0045f, 0, cutZ != 0 && !kind.hasLoose ? m.z * .14f : 0);
            bool small = bHalf[b].y < kind.bodyHalf.y * .7f;
            if (small && !kind.flatCut)
            {   // bits and dice drop to the board
                p.y = -kind.bodyHalf.y + bHalf[b].y + (m.y > 0 ? bHalf[b].y * 1.7f : 0); p.x += (r - .5f) * .012f; p.z = m.z * 1.25f + (r2 - .5f) * .014f; q = Quaternion.Euler((r - .5f) * 24, (r2 - .5f) * 70, (r2 - .5f) * 20);
                if (kind.part[i] == 1 || kind.part[i] == 5) { p.y = -kind.bodyHalf.y + bHalf[b].y * .8f + .006f * (b % 3); p.x += (r2 - .5f) * .02f; }
            }
            if (kind.flatCut && cutX != 0 && m.y > 0) p.y = -kind.bodyHalf.y + bHalf[b].y;
            if (kind.cracks) p.y = -kind.bodyHalf.y + .012f;
            Vector3 o = p + q * (c - m); NB[i] = new Vector4(o.x, o.y, o.z, 1); NR[i] = new Vector4(q.x, q.y, q.z, q.w);
        }
        rowAt = to; return to >= n;
    }

    // the packer has laid the blocks: bp/bq by block, in this food's space
    Vector3 lo, hi;
    public bool _LaidSome(Vector3[] bp, Quaternion[] bq, float[] bShade, int from, int a, int count)
    {
        int n = kind.centre.Length, to = Mathf.Min(n, a + count); if (a == 0) { lo = Vector3.one; hi = -lo; } float late = Mathf.Min(1, cook) * .28f;
        for (int i = a; i < to; i++)
        {
            int b = cellB[i]; if (b < 0 || bShade[from + b] < 0) { Vector4 z = PB[i]; z.w = 0; PB[i] = z; continue; }
            Quaternion q = bq[from + b]; Vector3 at = bp[from + b], p = at + q * (kind.centre[i] - bMid[b]); PB[i] = new Vector4(p.x, p.y, p.z, 1); RB[i] = new Vector4(q.x, q.y, q.z, q.w);
            float r = kitchen._Rnd(id * 5 + i); Vector4 d = CD[i]; d.y = kitchen._Rnd(id * 3 + b) * .12f; d.z = (r - .5f) * late; d.w = bShade[from + b]; CD[i] = d; Vector3 x = bHalf[b] * .8f; lo = Vector3.Min(lo, at - x); hi = Vector3.Max(hi, at + x);
        }
        return to >= n;
    }
    public void _LaidEnd(float seconds, float hop, bool heap)
    {
        int n = kind.centre.Length; if (hi.x < lo.x) { lo = Vector3.one * -.01f; hi = -lo; } if (into != null && into.packs) { Vector4 g = into.glaze; mpb.SetVector("_Juice", g); }
        if (!heap) { pileHalf = Vector3.Max((hi - lo) * .5f, Vector3.one * .012f); Vector3 mid = (lo + hi) * .5f; for (int i = 0; i < n; i++) { Vector4 p = PB[i]; p.x -= mid.x; p.y -= mid.y; p.z -= mid.z; PB[i] = p; } box.size = pileHalf * 2; if (into != null) Place(); }
        else { box.center = Vector3.zero; if (into.grab || kind.core) { box.center = (lo + hi) * .5f; box.size = (hi - lo) + Vector3.one * .008f; } }
        if (!heap) box.center = Vector3.zero;
        _Go(seconds, hop, 0);
    }
    void _Go(float seconds, float hop, float spare) { Upload(1); mpb.SetVector("_Move", new Vector4(Time.timeSinceLevelLoad, seconds, hop, 0)); skin.SetPropertyBlock(mpb); for (int i = 0; i < 64; i++) { PA[i] = PB[i]; RA[i] = RB[i]; } }
    void Upload(int go) { mpb.SetVectorArray("_PA", PA); mpb.SetVectorArray("_RA", RA); mpb.SetVectorArray("_PB", PB); mpb.SetVectorArray("_RB", RB); mpb.SetVectorArray("_CD", CD); if (go == 0) mpb.SetVector("_Move", new Vector4(-100, 1, 0, 0)); }

    // ---- look: cook, sauce, juices -------------------------------------------------------------------------------------
    public void _Look()
    {
        Init(); mpb.SetFloat("_Posed", shown ? 1 : 0); mpb.SetFloat("_Cook", cook);
        mpb.SetVector("_Coat", sauceA > 0 ? kitchen._Sauce(sauceK, sauceA / 7f * .62f + .12f) : Vector4.zero);
        if (into != null && into.packs && !into.stack) mpb.SetVector("_Juice", into.glaze); else { Color j = kind.juice; mpb.SetVector("_Juice", new Vector4(j.r, j.g, j.b, kind.juiciness * Mathf.Clamp01(cook * 1.4f) * .7f)); }
        skin.SetPropertyBlock(mpb);
    }
    public void _Shove(Vector3 world, float radius) { Vector3 p = transform.InverseTransformPoint(world); mpb.SetVector("_Push", new Vector4(p.x, p.y, p.z, radius)); skin.SetPropertyBlock(mpb); }
    public void _ShoveEnd() { mpb.SetVector("_Push", new Vector4(0, -100, 0, .03f)); skin.SetPropertyBlock(mpb); }
    public void _Toss(float up) { mpb.SetVector("_Toss", new Vector4(Time.timeSinceLevelLoad, up, bN > 3 ? 1.5f : .5f, 0)); skin.SetPropertyBlock(mpb); }

    // ---- cutting ----------------------------------------------------------------------------------------------------------
    // a knife came down at p (this food's space) with its edge along dir. True when something was cut
    public bool _Cut(Vector3 p, Vector3 dir)
    {
        if (kind.whole == null || (kind.cracks && cutX != 0) || (cutX & 512) != 0) return false;
        if (kind.cracks) { _Crack(); return true; }
        int nx = kind.planeX.Length, nz = kind.planeZ.Length; int x = cutX, z = cutZ;
        if (kind.flatCut) { if (cutX != 0) return false; x = 3; }
        else if (pile) { if (!Next(p.x)) return false; return true; }
        else
        {
            bool across = Mathf.Abs(dir.z) >= Mathf.Abs(dir.x) * .8f; int best = -1; float bd = .02f; 
            if (across) for (int i = 0; i < nx; i++) if (((x >> i) & 1) == 0) { float d = Mathf.Abs(kind.planeX[i] - p.x); if (d < bd) { bd = d; best = i; } }
            if (best >= 0) { x |= 1 << best; if (kind.falls) z = Fall(x, z); }
            else if (kind.hasLoose) { for (int i = 0; i <= nx; i++) { float lo = i == 0 ? -kind.bodyHalf.x : kind.planeX[i - 1], hi = i == nx ? kind.bodyHalf.x : kind.planeX[i]; bool hit = across ? p.x > lo - .006f && p.x < hi + .006f : true; if (hit && Single(x, i)) z |= 1 << i; } }
            else { bd = .03f; for (int i = 0; i < nz; i++) if (((z >> i) & 1) == 0) { float d = Mathf.Abs(kind.planeZ[i] - p.z); if (d < bd) { bd = d; best = i; } } if (best >= 0) z |= 1 << best; }
        }
        if (x == cutX && z == cutZ) return false; Apply(x, z); return true;
    }
    bool Single(int x, int i) { return (i == 0 || ((x >> (i - 1)) & 1) != 0) && (i == kind.planeX.Length || ((x >> i) & 1) != 0); }
    int Fall(int x, int z) { for (int i = 0; i <= kind.planeX.Length; i++) if (Single(x, i)) z |= 1 << i; return z; }
    void Apply(int x, int z) { isync.TakeOwn(); cutX = x; cutZ = z; if (kind.flatCut) Leave(4, 1); _Push(); _Seat(); kitchen._CutSound(kind.sound, transform.position); }
    // the part that comes away as a food of its own, beside this one or where this one lay
    void Leave(int cuts, int beside)
    {
        LabFood o = other != null ? other : kitchen._Spare(kind.leaves); if (o == null || !o.hidden) return; o.isync.TakeOwn(); o.cutX = cuts; o.cutZ = 0; o.cook = cook; o.gone = 0; o.sauceA = 0; o.pile = false; o.hidden = false; o.dish = dish; o.order = order; o.yaw = yaw; o.pz = pz; o.px = px;
        Vector3 at = transform.position; if (beside != 0) { float w = kind.bodyHalf.x * 2.1f; if (dish >= 0 && into != null) { int s = Mathf.CeilToInt(w / Mathf.Max(.01f, into.half.x) * 7.5f); o.px = Mathf.Clamp(px + s <= 15 ? px + s : px - s, 0, 15); o.yaw = 0; } else at += Vector3.right * w; }
        else if (into != null && !into.packs) { o.pz = 14; o.yaw = 0; }   // a cob rolls to the back of the board
        o.transform.SetPositionAndRotation(at, transform.rotation); o._Shown(at, dish < 0);
    }
    public void _Shown(Vector3 at, bool loose) { _Push(); _Seat(); if (loose) { rb.position = at; isync.SetKinematic(false); isync.FlagDiscontinuity(); } else { isync.rest = true; isync.SetKinematic(true); } }
    // all kernels off: the cob stays where it is when they go
    void Core() { if ((other == null && kind.leaves < 0) || kind.flatCut || !kind.hasLoose || (cutZ & 512) != 0) return; int all = (2 << kind.planeX.Length) - 1; if ((cutZ & all) != all) return; Leave((1 << kind.planeX.Length) - 1, 0); cutZ |= 512; }

    // the next cut in order, nearest to x (desktop, and chopping a heap)
    public bool Next(float at)
    {
        if (kind.whole == null || (cutX & 512) != 0) return false; if (kind.cracks) { if (cutX != 0) return false; _Crack(); return true; }
        if (kind.flatCut) { if (cutX != 0) return false; Apply(3, 0); return true; }
        int best = -1; float bd = 9; for (int i = 0; i < kind.planeX.Length; i++) if (((cutX >> i) & 1) == 0) { float d = Mathf.Abs(kind.planeX[i] - at); if (d < bd) { bd = d; best = i; } }
        if (best >= 0) { int x = cutX | (1 << best); Apply(x, kind.falls ? Fall(x, cutZ) : cutZ); return true; }
        if (kind.hasLoose) { for (int i = 0; i <= kind.planeX.Length; i++) if (((cutZ >> i) & 1) == 0) { Apply(cutX, cutZ | (1 << i)); return true; } return false; }
        for (int i = 0; i < kind.planeZ.Length; i++) if (((cutZ >> i) & 1) == 0) { Apply(cutX, cutZ | (1 << i)); return true; }
        return false;
    }
    public void _Crack()
    {
        LabDish d = kitchen._Under(transform.position, .45f, true); if (d == null || !d.packs) return;
        isync.TakeOwn(); if (pick.IsHeld) pick.Drop(); inHand = false; kitchen._Unhold(this); cutX = 1; kitchen._CrackAt(transform.position); _Into(d, transform.position);
    }
    // use in hand: tear the lettuce or mince apart, crack the egg
    public override void OnPickupUseDown()
    {
        if (kind.cracks && cutX == 0) { _Crack(); return; }
        if (kind.tears && kind.whole != null) { if (cutX == 0 && kind.hasLoose && !kind.falls) { Apply(512, 0); return; } if (kind.falls && Whole()) { int all = (1 << kind.planeX.Length) - 1; Apply(all, all * 2 + 1); } }
    }

    // ---- moving -------------------------------------------------------------------------------------------------------------
    public override void OnPickup()
    {
        inHand = true; hover = false; isync.TakeOwn(); if (dish >= 0 || (!Whole() && !pile)) { Core(); if (!Whole()) pile = true; dish = -1; _Push(); _Seat(); }
        rb.isKinematic = false; isync.kin = false; box.isTrigger = true; kitchen._Hold(this);
    }
    public override void OnDrop() { inHand = false; box.isTrigger = dish >= 0; kitchen._Unhold(this); landTries = 0; Land(); }
    void Land()
    {
        if (!isync.Mine() || pick.IsHeld || dish >= 0) return; LabDish d = kitchen._At(transform.position, this);
        if (d != null) { _Into(d, transform.position); return; }
        if (landTries == 0 && kitchen.ground != null) { if (cols == null) { cols = new Collider[1]; cols[0] = box; } kitchen.ground.SettleOnGround(transform, cols); }
        landTries++; if (landTries < 6) SendCustomEventDelayedSeconds(nameof(_Land), .15f);
    }
    Collider[] cols;
    public void _Land() { Land(); }
    // into a dish (the caller drives this food)
    public void _Into(LabDish d, Vector3 at)
    {
        isync.TakeOwn(); if (d.id != dish) Core(); order = d._NextOrder(); Vector3 p = d.anchor.InverseTransformPoint(at); Vector3 f = d.anchor.InverseTransformDirection(transform.right);
        px = Mathf.Clamp(Mathf.RoundToInt(p.x / Mathf.Max(.001f, d.half.x) * 7.5f + 7.5f), 0, 15); pz = Mathf.Clamp(Mathf.RoundToInt(p.z / Mathf.Max(.001f, d.half.z) * 7.5f + 7.5f), 0, 15);
        yaw = Mathf.RoundToInt(Mathf.Atan2(-f.z, f.x) * Mathf.Rad2Deg / 22.5f) & 15; if (d.stick) { px = d._FreeSpot(); pz = 7; yaw = 0; }
        dish = d.id; if (d.packs && !Whole()) pile = true; if (isync.held) { isync.held = false; isync.ride = -1; }
        Pack(); isync.rest = true; isync.SetKinematic(true); _Seat(); kitchen._PlopSound(transform.position);
    }
    public bool _Splits() { return !rest_ && (twin != null ? twin.hidden : kitchen._FreeCount() > 0) && gone == 0 && pile && bN >= 6; }
    // s of 31 parts go into another dish as the twin, the rest stays
    public void _Share(LabDish d, Vector3 at, int s)
    {
        LabFood t = twin != null ? twin : kitchen._Spare(kindIdx); if (t == null) return; isync.TakeOwn(); t.isync.TakeOwn(); t._From(this); t.rest_ = true; float v = _Vol(); t._SetVol(v * s / 31f); vol = v * (31 - s) / 31f; t.gone = 31 - s; t._Into(d, at); gone = s; parted = true; _Push(); kitchen._FoodMoved(this); if (into != null) into._Dirty();
    }
    // the same pieces at the same places
    public void _From(LabFood f)
    {
        Init(); cutX = f.cutX; cutZ = f.cutZ; cook = f.cook; sauceK = f.sauceK; sauceA = f.sauceA; pile = true; hidden = false; parted = false; transform.SetPositionAndRotation(f.transform.position, f.transform.rotation);
        System.Array.Copy(f.PB, PB, 64); System.Array.Copy(f.RB, RB, 64); System.Array.Copy(f.CD, CD, 64); shown = true; filter.sharedMesh = Shape(true); skin.localBounds = new Bounds(Vector3.zero, Vector3.one * .55f); vol = 0;
    }
    // out of a dish, free in the world
    public void _Out(Vector3 at)
    {
        isync.TakeOwn(); Core(); if (!Whole()) pile = true; dish = -1; _Push(); _Seat(); transform.position = at; rb.position = at; isync.SetKinematic(false); isync.FlagDiscontinuity();
    }
    public bool Held() { return inHand; }

    // ---- eating: a mouthful goes; true when nothing is left -----------------------------------------------------------------
    public int _Bites() { return Mathf.Clamp(Mathf.RoundToInt(kind.bodyHalf.x * 90), 2, 9); }
    public bool _Bite(bool heard)
    {
        isync.TakeOwn(); gone = Mathf.Min(31, gone + Mathf.CeilToInt(31f / _Bites())); bool done = gone >= 31; if (done) { if (pick.IsHeld) pick.Drop(); hidden = true; dish = -1; gone = 0; isync.SetKinematic(true); }
        _Push(); _Seat(); if (heard) kitchen._BiteSound(transform.position); return done;
    }
    // held food near my mouth (kitchen, a few times a second while held)
    public void _NearMouth(Vector3 mouth) { if (Time.time < biteAt || (kind.cracks && cutX == 0)) return; Vector3 p = box.ClosestPoint(mouth); if ((p - mouth).sqrMagnitude > .0036f) return; biteAt = Time.time + .75f; _Bite(true); kitchen._Buzz(pick.currentHand, .1f, .6f); }

    // ---- heat (kitchen, twice a second on every client; only the driver sends, now and then) ---------------------------------------
    public void _Heat(float h, float dt)
    {
        if (hidden || (kind.cracks && cutX == 0)) return; bool wet = into != null && into.level > 0; if (h < .05f) { if (isync.Mine() && Mathf.Abs(cook - sentCook) > .03f) _Push(); return; }
        float c = cook + dt * h / kind.cookSeconds; if (wet) c = Mathf.Max(cook, Mathf.Min(c, 1.02f)); c = Mathf.Min(c, 2.4f); if (Mathf.Abs(c - cook) < 1e-5f) return; cook = c; _Look();
        if (isync.Mine() && cook - sentCook > .15f) _Push();
    }

    public void _Reset()
    {
        if (cutX == 0 && cutZ == 0 && gone == 0 && sauceA == 0 && cook == 0 && !pile && hidden == homeHidden && !pick.IsHeld && (hidden || (dish == homeDish && (dish < 0 ? home == null || kitchen._AtHome(transform, home) : px == homePx && pz == homePz && yaw == homeYaw)))) return;
        if (pick.IsHeld) pick.Drop(); cutX = 0; cutZ = 0; gone = 0; sauceA = 0; sauceK = 0; cook = 0; pile = false; parted = false; hidden = homeHidden; dish = homeDish; px = homePx; pz = homePz; yaw = homeYaw; order = id;
        Pack(); kitchen._Home(isync, rb, dish < 0 ? home : null, dish >= 0 || hidden); _Seat(); if (dish < 0 && !hidden) rb.Sleep();
    }
}
