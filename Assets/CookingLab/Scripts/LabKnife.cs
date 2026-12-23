using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// The knife really cuts: while held, the edge is swept from where it was last frame, so a fast chop can't pass through
// unseen. Pressed deep enough into a food it makes the nearest baked cut at that place and angle; a light touch does not.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LabKnife : UdonSharpBehaviour
{
    public LabKitchen kitchen; public ItemSync isync; public ItemTick tick; public Transform heel, point, home;   // the two ends of the edge
    [Tooltip("how far through a food counts as a cut, from its top")] public float press = .42f;
    LabFood[] near = new LabFood[3]; int nNear, look; bool[] armed = new bool[3]; bool held; Vector3 lastA, lastB; float cool; VRCPickup pick; Collider[] cols;

    void Start() { cols = GetComponents<Collider>(); pick = (VRCPickup)GetComponent(typeof(VRCPickup)); }
    public void _ItemOwner() { }
    public void _ItemNet() { kitchen._Ghost(cols, isync.held); }
    public override void OnPickup() { held = true; kitchen._Ghost(cols, true); isync.TakeOwn(); lastA = heel.position; lastB = point.position; look = 0; nNear = 0; tick.enabled = true; }
    public override void OnDrop() { held = false; kitchen._Ghost(cols, false); }
    public void _Reset() { if (!pick.IsHeld && kitchen._AtHome(transform, home)) return; if (pick.IsHeld) pick.Drop(); Rigidbody rb = GetComponent<Rigidbody>(); kitchen._Home(isync, rb, home, kitchen._Kin(isync, rb)); }

    // the three foods nearest the blade, looked for a few at a time: once round takes six frames
    LabFood a, b, c; float da, db, dc;
    void Look(Vector3 at)
    {
        LabFood[] all = kitchen.nearF; int most = kitchen.nNearF; if (look == 0) { a = null; b = null; c = null; da = .05f; db = .05f; dc = .05f; } int to = Mathf.Min(most, look + 9);
        for (int i = look; i < to; i++) { LabFood f = all[i]; if (f.hidden || f.Held() || f.kind.whole == null || (f.dish >= 0 && (kitchen.dishes[f.dish].packs || kitchen.dishes[f.dish].locked || kitchen.dishes[f.dish].stand))) continue; float d = (f.transform.position - at).sqrMagnitude; if (d < da) { c = b; dc = db; b = a; db = da; a = f; da = d; } else if (d < db) { c = b; dc = db; b = f; db = d; } else if (d < dc) { c = f; dc = d; } }
        look = to; if (to < most) return; look = 0; bool a0 = Was(a), a1 = Was(b), a2 = Was(c); near[0] = a; near[1] = b; near[2] = c; armed[0] = a0; armed[1] = a1; armed[2] = a2; nNear = a == null ? 0 : b == null ? 1 : c == null ? 2 : 3;
    }
    bool Was(LabFood f) { for (int i = 0; i < nNear; i++) if (near[i] == f) return armed[i]; return true; }

    public void _Tick()
    {
        if (!held) { tick.enabled = false; return; }
        Vector3 A = heel.position, B = point.position; Look((A + B) * .5f);
        for (int i = 0; i < nNear; i++) if (Try(i, A, B)) { cool = Time.time + .07f; break; }
        lastA = A; lastB = B;
    }
    bool Try(int i, Vector3 A, Vector3 B)
    {
        LabFood f = near[i]; if (f == null || f.Held()) return false; Transform t = f.transform; Vector3 a = t.InverseTransformPoint(A), b = t.InverseTransformPoint(B), a0 = t.InverseTransformPoint(lastA), b0 = t.InverseTransformPoint(lastB);
        Vector3 up = t.InverseTransformDirection(Vector3.up), h = f.box.size * .5f, hb = Vector3.Max(h, f.kind.bodyHalf); float tall = Mathf.Abs(up.x) * h.x + Mathf.Abs(up.y) * h.y + Mathf.Abs(up.z) * h.z, line = tall * (1 - 2 * press); bool clear = true;
        for (int k = 0; k <= 4; k++)
        {
            float s = k * .25f; Vector3 p = Vector3.Lerp(a, b, s), q = Vector3.Lerp(a0, b0, s); float y = Vector3.Dot(p, up), y0 = Vector3.Dot(q, up);
            // where the edge went through the line
            Vector3 c = p; if (y0 > line && y < line) c = Vector3.Lerp(q, p, (y0 - line) / (y0 - y)); if (Mathf.Abs(c.x) > hb.x + .008f || Mathf.Abs(c.z) > hb.z + .008f || (Mathf.Abs(up.y) < .7f && Mathf.Abs(c.y) > hb.y + .008f)) continue;
            if (y < line + tall * .35f) clear = false; if (y >= line || y < -tall - .09f || !armed[i] || Time.time < cool) continue;
            armed[i] = false; if (f._Cut(c, b - a)) { kitchen._Buzz(pick.currentHand, f.kind.sound == 0 ? .05f : .08f, f.kind.sound == 0 ? 1 : f.kind.sound == 1 ? .8f : .45f); return true; } kitchen._Buzz(pick.currentHand, .03f, .25f); return false;
        }
        if (clear) armed[i] = true; return false;
    }
    // desktop: the next cut on the food under the blade
    public override void OnPickupUseDown()
    {
        Vector3 m = (heel.position + point.position) * .5f; LabFood best = null; float bd = .09f; LabFood[] all = kitchen.nearF;
        for (int i = 0; i < kitchen.nNearF; i++) { LabFood f = all[i]; if (f.hidden || f.Held() || (f.dish >= 0 && (kitchen.dishes[f.dish].packs || kitchen.dishes[f.dish].locked || kitchen.dishes[f.dish].stand))) continue; Vector3 d = f.transform.position - m; if (d.y > .06f || d.y < -.45f) continue; float q = d.x * d.x + d.z * d.z + d.y * d.y * .15f; if (q < bd) { bd = q; best = f; } }
        if (best != null && best.Next(best.transform.InverseTransformPoint(m).x)) kitchen._Buzz(pick.currentHand, .06f, .8f);
    }
}
