using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// The line of sauce drawn on one dish: up to 60 beads, each joined to the next, lying on whatever is there.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class LabSauce : UdonSharpBehaviour
{
    public LabDish dish; public MeshRenderer skin;
    [UdonSynced] int[] beads = new int[0];
    MaterialPropertyBlock b; Vector4[] P, R, C; float[] Y; bool sending;
    const int MAX = 60;
    void Start() { _Draw(); }
    public override void OnDeserialization() { _Draw(); }
    public int Count() { return beads.Length; }
    public int LastKind() { return beads.Length == 0 ? 0 : (beads[beads.Length - 1] >> 14) & 7; }
    void Own() { if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }
    void Later() { if (sending) return; sending = true; SendCustomEventDelayedSeconds(nameof(_Send), .5f); }
    public void _Send() { sending = false; RequestSerialization(); }
    // a bead at a point of the dish (metres); fresh: not joined to the one before. False when it is too close to the last
    public bool _Add(float x, float z, int kind, bool fresh)
    {
        if (!dish.packs) { x = Mathf.Clamp(x, -dish.half.x, dish.half.x); z = Mathf.Clamp(z, -dish.half.z, dish.half.z); }
        float r = dish.packs ? dish.radius : Mathf.Max(dish.half.x, dish.half.z); int n = beads.Length; int qx = Mathf.Clamp(Mathf.RoundToInt((x / r * .5f + .5f) * 127), 0, 127), qz = Mathf.Clamp(Mathf.RoundToInt((z / r * .5f + .5f) * 127), 0, 127);
        if (n > 0 && !fresh) { int o = beads[n - 1]; float dx = ((o & 127) - qx) * r / 63.5f, dz = (((o >> 7) & 127) - qz) * r / 63.5f; if (dx * dx + dz * dz < .00008f) return false; }
        Own(); int v = qx | (qz << 7) | (kind << 14) | (fresh ? 1 << 17 : 0); if (dish.stack) { dish._Members(); v |= Mathf.Min(15, dish.nMem) << 18; } int from = n >= MAX ? 1 : 0; int[] nb = new int[n - from + 1]; for (int i = from; i < n; i++) nb[i - from] = beads[i]; nb[n - from] = v; beads = nb; Later(); _Draw(); return true;
    }
    public void _Clear() { if (beads.Length == 0) return; Own(); beads = new int[0]; Later(); _Draw(); }
    float Far(int i, float r) { int a = src[i], o = src[i - 1]; float dx = ((o & 127) - (a & 127)) * r / 63.5f, dz = (((o >> 7) & 127) - ((a >> 7) & 127)) * r / 63.5f; return Mathf.Sqrt(dx * dx + dz * dz); }
    Vector3 At(int i, float r) { int v = src[i]; return new Vector3(((v & 127) / 63.5f - 1) * r, Y[i], (((v >> 7) & 127) / 63.5f - 1) * r); }
    void Rope(int o, Vector3 m, Vector3 d, Vector4 col) { Quaternion q = Quaternion.FromToRotation(Vector3.right, d); P[o] = new Vector4(m.x, m.y, m.z, Mathf.Max(.0005f, d.magnitude)); R[o] = new Vector4(q.x, q.y, q.z, q.w); C[o] = col; }
    // drawn over a few frames, about ten beads in each; more sauce meanwhile starts another round after this one
    bool want, running; int phase, at, o, cut, n; int[] src; Vector3 before, last; float r;
    public void _Draw() { want = true; if (beads.Length == 0) skin.enabled = false; if (running) return; running = true; phase = 0; SendCustomEventDelayedFrames(nameof(_DrawStep), 1); }
    public void _DrawStep()
    {
        if (phase == 0)
        {
            if (!want) { running = false; return; } want = false; src = beads; n = src.Length; if (n == 0) { running = false; skin.enabled = false; return; }
            if (b == null) { b = new MaterialPropertyBlock(); P = new Vector4[64]; R = new Vector4[64]; C = new Vector4[64]; Y = new float[64]; skin.localBounds = new Bounds(Vector3.zero, Vector3.one * .5f); }
            r = dish.packs ? dish.radius : Mathf.Max(dish.half.x, dish.half.z); cut = Mathf.Clamp(63 / n, 1, 4); at = 0; o = 0; phase = 1;
        }
        else if (phase == 1)
        {
            int to = Mathf.Min(n, at + 10); for (; at < to; at++) { int v = src[at]; float x = ((v & 127) / 63.5f - 1) * r, z = (((v >> 7) & 127) / 63.5f - 1) * r; int l = (v >> 18) & 15; Y[at] = Mathf.Max(dish._TopAt(x, z, l), Mathf.Max(dish._TopAt(x + .004f, z, l), dish._TopAt(x, z + .004f, l)) - .002f) + .0005f; } if (at >= n) phase = 2;
        }
        // it hangs from the high spots over the gaps instead of diving into each one
        else if (phase == 2) { for (int i = 1; i < n; i++) if ((src[i] & (1 << 17)) == 0) Y[i] = Mathf.Max(Y[i], Y[i - 1] - 1.1f * Far(i, r)); phase = 3; }
        else if (phase == 3) { for (int i = n - 2; i >= 0; i--) if ((src[i + 1] & (1 << 17)) == 0) Y[i] = Mathf.Max(Y[i], Y[i + 1] - 1.1f * Far(i + 1, r)); phase = 4; at = 0; }
        else if (phase == 4)
        {   // each bead is a short rope from the one before to this one, bent through extra points while there is room for them
            int to = Mathf.Min(n, at + Mathf.Max(3, 10 / cut));
            for (; at < to; at++)
            {
                Vector3 p = At(at, r); bool fresh = at == 0 || (src[at] & (1 << 17)) != 0; Vector4 col = dish.kitchen._Sauce((src[at] >> 14) & 7, 1); if (fresh || (p - last).sqrMagnitude > .0036f) { Rope(o++, p, new Vector3(.004f, 0, 0), col); before = p; last = p; continue; }
                Vector3 next = at + 1 < n && (src[at + 1] & (1 << 17)) == 0 ? At(at + 1, r) : p, from = last;
                for (int k = 1; k <= cut; k++) { float t = k / (float)cut, t2 = t * t, t3 = t2 * t; Vector3 q = .5f * (2 * last + (p - before) * t + (2 * before - 5 * last + 4 * p - next) * t2 + (3 * last - before - 3 * p + next) * t3); Rope(o++, (from + q) * .5f, q - from, col); from = q; }
                before = last; last = p;
            }
            if (at >= n) phase = 5;
        }
        else
        {
            for (; o < 64; o++) { P[o] = Vector4.zero; R[o] = new Vector4(0, 0, 0, 1); } b.SetVectorArray("_PB", P); b.SetVectorArray("_RB", R); b.SetVectorArray("_BC", C); skin.SetPropertyBlock(b); skin.enabled = beads.Length > 0; phase = 0;
        }
        SendCustomEventDelayedFrames(nameof(_DrawStep), 1);
    }
}
