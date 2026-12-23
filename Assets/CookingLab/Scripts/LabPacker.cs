using System.Diagnostics;
using UdonSharp;
using UnityEngine;

// Lays pieces into a heap: big ones first with the small ones filling the gaps, each lying flat on the slope under it, on a
// height map of the dish. One for the whole kitchen; a job is cut into small steps and spread over frames, and the same
// dish packs the same way on every client.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LabPacker : UdonSharpBehaviour
{
    public LabKitchen kitchen; public float budget = .45f;
    const int MAX = 1024, G = 26, GG = 676;
    LabDish[] qDish = new LabDish[64]; LabFood[] qFood = new LabFood[64]; int qa, qb;
    LabFood[] foods = new LabFood[16]; int[] from = new int[17]; int nf, n, at, sub, stage, lastK; LabDish dish; bool busy;
    int[] bf = new int[MAX]; Vector3[] mid = new Vector3[MAX], e = new Vector3[MAX], pos = new Vector3[MAX]; Quaternion[] rot = new Quaternion[MAX]; float[] key = new float[MAX], shade = new float[MAX]; int[] item = new int[MAX];
    float[] H = new float[GG], layers = new float[GG * 17]; float R, mix, fold, water, scale; int seed, level; bool stack, soup, hasBed;
    Stopwatch sw = new Stopwatch();
    float vol, volBed, lift, kMin, kMax, hk; int hold, hj, nIt; int[] cnt = new int[130], bk = new int[MAX]; [HideInInspector] public int worstStage, lastStage; [HideInInspector] public float worstMs; [HideInInspector] public int frames; [HideInInspector] public float[] stepMs = new float[12], stepSum = new float[12], stepN = new float[12], frameMs = new float[2048];

    public void _Dish(LabDish d) { for (int i = qa; i != qb; i = (i + 1) & 63) if (qDish[i] == d) return; qDish[qb] = d; qFood[qb] = null; qb = (qb + 1) & 63; Wake(); }
    public void _Food(LabFood f) { for (int i = qa; i != qb; i = (i + 1) & 63) if (qFood[i] == f) return; qDish[qb] = null; qFood[qb] = f; qb = (qb + 1) & 63; Wake(); }
    void Wake() { if (busy) return; busy = true; SendCustomEventDelayedFrames(nameof(_Step), 1); }
    float Rnd(int s) { float v = Mathf.Sin(s * 12.9898f + seed * 7.137f) * 43758.547f; return v - Mathf.Floor(v); }

    public void _Step()
    {
        sw.Reset(); sw.Start(); frames++; float t0 = 0, t = 0; int st = stage;
        while (t < budget)
        {
            st = stage; if (stage == 0) { if (qa == qb) { busy = false; break; } Begin(); } else Work();
            t = (float)sw.Elapsed.TotalMilliseconds; if (t - t0 > stepMs[st]) stepMs[st] = t - t0; stepSum[st] += t - t0; stepN[st] += 1; t0 = t;
        }
        t = (float)sw.Elapsed.TotalMilliseconds; if (t > worstMs) { worstMs = t; worstStage = st; } frameMs[frames & 2047] = t; lastStage = st;
        if (busy) SendCustomEventDelayedFrames(nameof(_Step), 1);
    }
    void Next(int s) { stage = s; at = 0; sub = 0; }
    void Work()
    {
        if (stage == 1) { if (at >= G) Next(2); else Row(at++); }
        else if (stage == 2)
        {   // what each food is in now: a few cells at a time
            if (at >= nf) { from[nf] = n; Next(3); return; } LabFood f = foods[at];
            if (sub == 0) { f._BlocksBegin(); sub = 1; } else if (f._BlocksSome(12)) { from[at] = n; at++; sub = 0; }
        }
        else if (stage == 3) { if (at >= nf) { Order(); Next(4); } else { if (sub == 0) from[at] = n; if (Gather(at, sub, 10)) { at++; sub = 0; } else sub += 10; } }
        else if (stage == 4) SortSome();
        else if (stage == 5) { if (at >= nIt) Next(6); else PlaceOne(item[at++]); }
        else if (stage == 6) { if (at >= n) Next(7); else Bury(at++); }
        else if (stage == 7)
        {
            if (at >= nf) { Next(8); return; } LabFood f = foods[at]; if (dish == null ? f.dish >= 0 && kitchen.dishes[f.dish].packs : f.dish != dish.id) { at++; sub = 0; return; }
            if (f._LaidSome(pos, rot, shade, from[at], sub, 10)) { sub = -1; Next2(); } else sub += 10;
        }
        else if (stage == 9) { LabFood f = foods[at]; f._LaidEnd(dish == null ? .14f : dish.stirred ? .3f : .34f, dish == null ? 0 : dish.stirred ? .006f : .02f, dish != null); at++; sub = 0; stage = 7; }
        else if (stage == 8) { if (dish == null) { stage = 0; return; } if (at == 0) { if (stack) System.Array.Copy(H, 0, layers, level * GG, GG); dish._Packed(H, layers, stack ? level : 0, G, R); at = 1; } else { if (dish.sauce != null) dish.sauce._Draw(); stage = 0; } }
    }
    void Next2() { stage = 9; }
    // By key, a few at a time and without garbage: into 128 boxes, then each to its exact place among its neighbours
    void SortSome()
    {
        if (sub == 0) { System.Array.Clear(cnt, 0, 130); at = 0; sub = 1; }
        else if (sub == 1) { int to = Mathf.Min(n, at + 30); float k = 127.99f / Mathf.Max(1e-4f, kMax - kMin); for (; at < to; at++) { if (bf[at] < 0) continue; int b = (int)((key[at] - kMin) * k); bk[at] = b; cnt[b + 1]++; } if (at >= n) { at = 1; sub = 2; } }
        else if (sub == 2) { int to = Mathf.Min(129, at + 43); for (; at < to; at++) cnt[at] += cnt[at - 1]; if (at >= 129) { at = 0; sub = 3; } }
        else if (sub == 3) { int to = Mathf.Min(n, at + 30); for (; at < to; at++) { if (bf[at] < 0) continue; int b = bk[at], c = cnt[b]; item[c] = at; cnt[b] = c + 1; } if (at >= n) { at = 1; hj = -1; sub = 4; nIt = cnt[127]; } }
        else for (int m = 0; m < 30; m++)
        {
            if (hj < 0) { if (at >= nIt) { lastK = -1; level = 0; Next(5); return; } hold = item[at]; hk = key[hold]; hj = at; }
            if (hj > 0 && key[item[hj - 1]] > hk) { item[hj] = item[hj - 1]; hj--; } else { item[hj] = hold; hj = -1; at++; }
        }
    }

    void Begin()
    {
        dish = qDish[qa]; LabFood one = qFood[qa]; qa = (qa + 1) & 63; n = 0; nf = 0; vol = 0; volBed = 0; kMin = 1e9f; kMax = -1e9f; stack = false; soup = false; hasBed = false; water = 0; lift = 0; fold = 0; Next(2);
        if (dish == null)
        {
            foods[0] = one; nf = 1; seed = one.id * 31 + 5; mix = 1; Vector3 b = one.kind.bodyHalf; R = Mathf.Pow(b.x * b.y * b.z * 8, 1 / 3f) * .82f + .012f; if (one.kind.whole == null) R = .055f; scale = G * .5f / R; System.Array.Clear(H, 0, GG); return;
        }
        dish._Members(); dish._Glaze(); nf = Mathf.Min(16, dish.nMem); for (int i = 0; i < nf; i++) foods[i] = dish.mem[i];
        // two turns of the spoon mix it; two more in a dish with rice fold the rice in as well
        seed = dish.id * 17 + dish.stirs * 5; mix = Mathf.Clamp01(dish.stirs / 2f); fold = Mathf.Clamp01((dish.stirs - 2) / 2f); R = dish.radius; scale = G * .5f / R; stack = dish.stack; water = dish._WaterY(); soup = water > 0; stage = 1;
    }
    // the inside of the dish, a row at a time
    void Row(int z)
    {
        float fr = dish.floorRadius, dep = dish.depth, cv = dish.curve, w = 1 / Mathf.Max(.001f, R - fr), v = ((z + .5f) / G * 2 - 1) * R, k = 2f * R / G; int g = z * G; for (int x = 0; x < G; x++) { float u = (x + .5f) * k - R, r = Mathf.Sqrt(u * u + v * v); H[g + x] = r <= fr ? 0 : Mathf.Pow(Mathf.Min(1, (r - fr) * w), cv) * dep; }
    }
    // true when the last block of this food is in
    float fv; bool Gather(int k, int a, int count)
    {
        LabFood f = foods[k]; LabKind kd = f.kind; if (a == 0) fv = 0; int c = f.bN, z = Mathf.Min(c, a + count); bool starch = kd.starch, bed = starch && kd.whole == null; Vector3[] bh = f.bHalf, bm = f.bMid;
        for (int i = a; i < z && n < MAX; i++)
        {
            if (i < f.bLo || i >= f.bHi) { bf[n] = -1; shade[n] = -1; n++; continue; }   // eaten, or in another dish
            Vector3 h = bh[i]; float v8 = h.x * h.y * h.z * 8, size = Mathf.Pow(v8, 1 / 3f) * .5f, r = Rnd(n * 3 + 1); fv += v8; bf[n] = k; e[n] = h; if (bed) { volBed += v8; hasBed = true; } else vol += v8;
            // the order things lie in: starch first, big before small, what was added later on top until it is stirred in
            if (stack) key[n] = f.order * 10 + r * 3 - (bed ? 400 : 0);
            else key[n] = -Mathf.Min(size, .012f) * 260 * (.7f + .6f * r) + (starch ? -40 * (1 - fold) : 0) + (1 - mix) * k * 3.2f + (kd.cracks ? 6 * r : 0) + (kd.onTop && mix < .3f ? 25 : 0) - (h.x > .03f && h.z > .03f ? 12 : 0);
            float kn = key[n]; if (kn < kMin) kMin = kn; if (kn > kMax) kMax = kn; n++;
        }
        if (z < c && n < MAX) return false; f._SetVol(fv); return true;
    }
    void Order() { if (dish != null && !stack && !soup && hasBed) lift = Mathf.Min(.42f, volBed * 1400) * dish.depth; }

    void PlaceOne(int i)
    {
        Vector3 h = e[i]; int k = bf[i]; LabFood f = foods[k]; LabKind kd = f.kind; bool starch = kd.starch, bits = kd.whole == null, bed = starch && bits;
        // what the sauce between two layers lies on: the top as it was with that many things in the dish
        if (stack && k != lastK) { System.Array.Copy(H, 0, layers, level * GG, GG); level++; lastK = k; }
        shade[i] = 0; float a = h.x, b = h.y, c = h.z, r1 = Rnd(i * 5 + 2), r2 = Rnd(i * 5 + 3), r3 = Rnd(i * 5 + 4); Quaternion q = Quaternion.identity;
        // always on its flattest side
        if (a < b * .9f && a <= c) { q = Quaternion.Euler(0, 0, 90); float t = a; a = b; b = t; } else if (c < b * .9f) { q = Quaternion.Euler(90, 0, 0); float t = c; c = b; b = t; }
        bool wide = a > .03f && c > .03f, leaf = kd.tears && kd.onTop && wide, curd = kd.cracks && !wide; float yaw = r2 * 6.2832f, cy = Mathf.Cos(yaw), sy = Mathf.Sin(yaw), rr = (a + c) * .5f, jig = stack ? 2 : wide ? 3 : 9;
        float free = Mathf.Max(0, R * .96f - rr * (bed ? (kd.tears ? 1.05f : .55f) : kd.hasLoose ? 1.15f : .9f)), span = free, best = 99, bx = 0, bz = 0, bt = 0, cx = 0, cz = 0, pull = .16f; int tries = wide ? 2 : bed ? 5 : 4; bool centre = wide && (stack ? rr > .04f : rr > R * .42f);
        if (dish != null)
        {
            if (wide && !stack) free = Mathf.Min(free, Mathf.Max(0, dish.floorRadius * .94f - rr * .85f));
            if (hasBed && !bed && !stack) free = Mathf.Min(free, R * Mathf.Lerp(.74f, .96f, fold) - rr * .6f);
            if (free < 0) free = 0; span = free; if (bed) pull = .04f; if (nf > 1 && !bed && !stack && mix < 1) { float sa = k * 2.4f + seed, sr = (1 - mix) * .52f * R; cx = Mathf.Cos(sa) * sr; cz = Mathf.Sin(sa) * sr; span = free * Mathf.Lerp(.62f, 1, mix); }
            if (stack && !bed) span = Mathf.Min(free, .026f); if (curd) { span *= .55f; pull = .5f; }
        }
        float ax = cy * a * .7f, az = -sy * a * .7f, dx1 = sy * c * .7f, dz1 = cy * c * .7f, h1 = 0, h2 = 0, h3 = 0, h4 = 0;
        for (int t = 0; t < tries; t++)
        {
            float u = Rnd(i * 11 + t * 2), v = Rnd(i * 11 + t * 2 + 1) * 6.2832f, d = Mathf.Sqrt(u) * span, x = cx + Mathf.Cos(v) * d, z = cz + Mathf.Sin(v) * d; if (centre) { x = (u - .5f) * .008f; z = (r3 - .5f) * .008f; }
            float m = Mathf.Sqrt(x * x + z * z); if (m > free) { x *= free / m; z *= free / m; m = free; }
            // how high it would lie: the middle and four points of its foot
            float w0 = At(x, z), w1 = At(x + ax, z + az), w2 = At(x - ax, z - az), w3 = At(x + dx1, z + dz1), w4 = At(x - dx1, z - dz1), top = Mathf.Max(w0, Mathf.Max((w1 + w2) * .5f, (w3 + w4) * .5f)), cost = top + m * m / R * pull;
            if (cost < best) { best = cost; bx = x; bz = z; bt = top; h1 = w1; h2 = w2; h3 = w3; h4 = w4; }
        }
        // it leans the way the food under it slopes, never enough to stand up
        float lx = 0, lz = 0; if (!stack && !leaf) { lx = Mathf.Clamp((h1 - h2) / (a * 1.4f), -.42f, .42f); lz = Mathf.Clamp((h3 - h4) / (c * 1.4f), -.42f, .42f); if (wide) { lx *= .4f; lz *= .4f; } }
        q = Quaternion.Euler(0, yaw * Mathf.Rad2Deg, 0) * Quaternion.Euler(-lz * 57 + (r3 - .5f) * jig, 0, lx * 57 + (r1 - .5f) * jig) * q;
        float y = bt + b * (leaf ? .3f : bed ? .42f : bits ? .62f : curd ? .45f : kd.hasLoose && !wide ? .5f : .82f); if (soup && Rnd(i * 7) < (bits ? .5f : .75f)) y = Mathf.Max(y, water - b * .25f);
        pos[i] = new Vector3(bx, y, bz); rot[i] = q;
        float up = leaf ? bt + .0012f : y + b * (bed ? .5f : bits ? .45f : curd ? .5f : .74f), lip = leaf ? bt + .0009f : y + b * .1f, r8 = Mathf.Max(rr, R / G * .8f), outer = r8 * r8, inner = outer * .5f; int x0 = Mathf.Max(0, (int)((bx - r8 + R) * scale)), x1 = Mathf.Min(G - 1, (int)((bx + r8 + R) * scale)), z0 = Mathf.Max(0, (int)((bz - r8 + R) * scale)), z1 = Mathf.Min(G - 1, (int)((bz + r8 + R) * scale)); float inv = 1 / scale;
        for (int z = z0; z <= z1; z++) { float dz = (z + .5f) * inv - R - bz; int g = z * G + x0; for (int x = x0; x <= x1; x++, g++) { float dx = (x + .5f) * inv - R - bx, dd = dx * dx + dz * dz; if (dd > outer) continue; float to = dd < inner ? up : lip; if (H[g] < to) H[g] = to; } }
    }
    float At(float x, float z) { int gx = (int)((x + R) * scale), gz = (int)((z + R) * scale); if (gx < 0) gx = 0; else if (gx > G - 1) gx = G - 1; if (gz < 0) gz = 0; else if (gz > G - 1) gz = G - 1; float v = H[gz * G + gx]; return v < lift ? lift : v; }
    // darker the deeper it lies under the others
    void Bury(int i) { if (shade[i] < 0) return; Vector3 p = pos[i]; float over = At(p.x, p.z) - (p.y + e[i].y * .7f); shade[i] = Mathf.Clamp01(over / .022f) * .8f; }
}
