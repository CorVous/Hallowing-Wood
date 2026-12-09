using UdonSharp;
using UnityEngine;

// Sauce drizzles (Cor 12-03 round 23: condiment bottles put sauce on food, "make it like, squiggly pattern"). One of these
// in the scene (under the kitchen, "R23SauceBook") holds the shared look: a set of pre-made squiggle ribbon meshes
// (made by the R9Sauce patch: a glossy bead of sauce wiggling along local +X, lying on local y = 0, in `lens.Length`
// lengths x `amps.Length` widths x 2 phases), one Campsite/Prop Fade material, and a colour per sauce kind.
// Food (CookFood) and dishes (CookVessel) keep their sauce as one synced long: up to 3 drizzles of 21 bits each,
// oldest first (bits 0-20, 21-41, 42-62). One drizzle (made by CondimentBottle from the way the bottle moved):
//   bits 0-2 kind (0 none, 1 ketchup, 2 mustard, 3 BBQ, 4 mayo, 5 hot sauce, 6 Tobasko), bit 3 phase,
//   bits 4-8 its direction over the top (0..31 = 0..180 degrees from the top's long axis),
//   bits 9-12 its length ((n + 1) / 16 of the top's longer size), bits 13-16 / 17-20 its middle across the top's
//   long / short half size (0..15 = -1..1).
// They call Draw with their sauce root (a child with 3 MeshFilter + MeshRenderer children) and where the top is; every
// client draws the same thing from the same long. No sync of its own.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class SauceBook : UdonSharpBehaviour
{
    public Mesh[] meshes;        // (lengthIdx * amps.Length + ampIdx) * 2 + phase
    public float[] lens;         // the meshes' lengths (m), shortest first
    public float[] amps;         // their wiggle half widths (m), narrowest first
    public Color[] colors;       // per kind, [0] unused
    public string[] names;       // per kind, for the log

    MaterialPropertyBlock mpb;

    public const int Bits = 21;
    public const long Mask = (1L << 21) - 1L;

    public int Count(long packed)
    {
        int n = 0;
        for (int i = 0; i < 3; i++) if (((packed >> (Bits * i)) & 7L) != 0L) n++;
        return n;
    }

    // one more drizzle: into the first free slot, or the oldest goes when all 3 are taken
    public long Add(long packed, int drizzle)
    {
        long d = (long)drizzle & Mask;
        int n = Count(packed);
        if (n < 3) return packed | (d << (Bits * n));
        return (packed >> Bits) | (d << (Bits * 2));
    }

    // root: the sauce holder (its children d0..d2); c: the middle of the top (root space); hl, hs: half the top's length
    // and width (root space); yaw: the top's long axis (degrees about root up, 0 = +X); cook: the food's cook amount
    public void Draw(Transform root, long packed, Vector3 c, float hl, float hs, float yaw, float cook)
    {
        if (root == null) return;
        if (mpb == null) mpb = new MaterialPropertyBlock();
        bool any = false;
        int n = root.childCount;
        hl = Mathf.Max(hl, 0.008f); hs = Mathf.Max(hs, 0.006f);
        float span = Mathf.Max(hl, hs) * 2f;
        Quaternion top = Quaternion.Euler(0f, yaw, 0f);
        for (int i = 0; i < 3; i++)
        {
            if (i >= n) break;
            Transform d = root.GetChild(i);
            int b = (int)((packed >> (Bits * i)) & Mask);
            int kind = b & 7;
            if (kind == 0 || colors == null || kind >= colors.Length || meshes == null || meshes.Length == 0 || lens == null || amps == null)
            {
                if (d.gameObject.activeSelf) d.gameObject.SetActive(false);
                continue;
            }
            int phase = (b >> 3) & 1, dir = (b >> 4) & 31, l4 = (b >> 9) & 15, u4 = (b >> 13) & 15, v4 = (b >> 17) & 15;
            float ang = dir * (180f / 32f), ar = ang * Mathf.Deg2Rad;
            // how far the top reaches along the drizzle and across it (an ellipse through its half sizes)
            float ca = Mathf.Cos(ar), sa = Mathf.Sin(ar);
            float along = 1f / Mathf.Sqrt((ca * ca) / (hl * hl) + (sa * sa) / (hs * hs));
            float across = 1f / Mathf.Sqrt((sa * sa) / (hl * hl) + (ca * ca) / (hs * hs));
            // the middle, kept inside the top so the drizzle stays on it
            float mu = (u4 / 7.5f - 1f) * 0.75f, mv = (v4 / 7.5f - 1f) * 0.75f;
            float mr = Mathf.Sqrt(mu * mu + mv * mv);
            if (mr > 0.75f) { mu *= 0.75f / mr; mv *= 0.75f / mr; mr = 0.75f; }
            float room = 1f - mr * 0.6f;
            float L = Mathf.Min((l4 + 1) / 16f * span, 2f * along * 0.92f * room);
            L = Mathf.Max(L, 0.012f);
            int li = 0; float best = 999f;
            for (int k = 0; k < lens.Length; k++)
            {
                float e = Mathf.Abs(Mathf.Log(L / lens[k]));
                if (e < best) { best = e; li = k; }
            }
            float s = Mathf.Clamp(L / lens[li], 0.5f, 1.4f);
            // the wiggle: about a fifth of the length, never wider than the top across it
            float wantA = Mathf.Min(L * 0.22f, across * 0.8f * room - 0.003f) / s;
            int ai = 0;
            for (int k = 0; k < amps.Length; k++) if (amps[k] <= wantA) ai = k;
            int mi = (li * amps.Length + ai) * 2 + phase;
            if (mi >= meshes.Length) mi = meshes.Length - 1;
            MeshFilter mf = d.GetComponent<MeshFilter>();
            MeshRenderer mrd = d.GetComponent<MeshRenderer>();
            if (mf == null || mrd == null) continue;
            mf.sharedMesh = meshes[mi];
            Quaternion r = top * Quaternion.Euler(0f, ang, 0f);
            d.localRotation = r;
            // later drizzles a hair higher, so crossing ones never flicker
            d.localPosition = c + top * new Vector3(mu * hl, 0.0002f + 0.0006f * i, mv * hs);
            d.localScale = new Vector3(s, s, s);
            // cooked: a little darker, then browned (Cor: "sauce darkens a little when cooked is fine")
            Color col = colors[kind];
            float dk = Mathf.Clamp01((cook - 0.6f) / 1.4f) * 0.5f;
            col = Color.Lerp(col, new Color(col.r * 0.45f, col.g * 0.38f, col.b * 0.32f, 1f), dk);
            col.a = 1f;
            mpb.Clear(); mpb.SetColor("_Color", col); mrd.SetPropertyBlock(mpb);
            if (!d.gameObject.activeSelf) d.gameObject.SetActive(true);
            any = true;
        }
        if (root.gameObject.activeSelf != any) root.gameObject.SetActive(any);
    }

    public void Hide(Transform root) { if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false); }
}
