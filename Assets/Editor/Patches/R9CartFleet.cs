using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Round 33 (Cor 12-04, for the 6 PM event): three hand carts. Edited in place on the open scene; does not save.
//  - two full working copies of the finished first cart (Placeholders/PH_wagon + Placeholders/PH_wagon_handle) as
//    Placeholders/PH_wagon_2 + PH_wagon_handle_2 and PH_wagon_3 + PH_wagon_handle_3: R9Place.Clone re-points every
//    reference inside the copy (CampCart.cart/body/wheels/bed/seats/riders, each CampCartSeat's cart and station, the
//    stations' enter/exit), so each has its own handle, seats and sync; the SDK gives them network IDs at build.
//  - each stands near the first one on flat open ground, facing the same way: first tried side by side (2, 4, 6 m to
//    either side), then rings out to 16 m. A spot is taken when both wheels and the shaft tips find ground within a
//    gentle slope, it is not in water, and nothing solid (but the terrain) is in the cart's box; carts keep 2.2 m apart.
//  - cart 3 is the firewood cart: copies of a whole forest FirewoodSet (a round with its pre-placed halves and quarters,
//    as R9BoardedCabins' Firewood()) stand on end in a grid on its planks, in Woodcutting/Firewood/CartWood; registered
//    like every R9Place copy (FireManager's parallel fuel arrays, the ground watch, the sweep).
// Idempotent: an existing copy (by name) is left where it is; CartWood that already holds sets is left alone. Runs
// R9CartRig first when the first cart is not rigged yet (no bed / seat_1), so the copies come out finished.
public static class R9CartFleet
{
    public static int Copies = 2;          // carts made besides the first
    public static int WoodSets = 10;       // firewood rounds in cart 3 (the bed fits 2 x 5 of the usual rounds)
    public const string WoodHolder = "CartWood";
    static readonly LayerMask GroundMask = 1 | (1 << 11) | (1 << 23);

    [MenuItem("Campsite/Patches/R9CartFleet (r33: three carts, one loaded with firewood)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        var pre = "";
        var ph0 = R9Place.Find("Placeholders/PH_wagon");
        var hd0 = R9Place.Find("Placeholders/PH_wagon_handle");
        if (ph0 == null || hd0 == null) return "[R9CartFleet] WARNING: no Placeholders/PH_wagon + PH_wagon_handle: nothing done";
        if (ph0.Find("bed") == null || ph0.Find("seat_1") == null) pre = R9CartRig.Apply() + "\n";

        R9Place.Begin();
        var log = R9Place.log;
        var src = hd0.GetComponent<CampCart>();
        if (src == null) { log.Add("WARNING PH_wagon_handle has no CampCart"); return pre + R9Place.End("R9CartFleet"); }
        R9Place.Pull(src);

        for (int k = 2; k < 2 + Copies; k++)
        {
            int kk = k;
            R9Place.Try("cart " + kk, () => MakeCopy(ph0, hd0, src, kk));
        }
        var c3 = R9Place.Find("Placeholders/PH_wagon_3");
        var h3 = R9Place.Find("Placeholders/PH_wagon_handle_3");
        if (c3 != null && h3 != null) R9Place.Try("firewood cart", () => Firewood(c3, h3.GetComponent<CampCart>()));
        else log.Add("WARNING no PH_wagon_3: no firewood cart");
        R9Place.Register();
        return pre + R9Place.End("R9CartFleet");
    }

    // ---- a copy of the first cart, placed ------------------------------------------------------------------------------
    static void MakeCopy(Transform ph0, Transform hd0, CampCart src, int k)
    {
        var log = R9Place.log;
        string rn = "PH_wagon_" + k, hn = "PH_wagon_handle_" + k;
        var have = ph0.parent.Find(rn);
        if (have != null) { log.Add($"{rn}: there already at ({have.position.x:F1}, {have.position.y:F2}, {have.position.z:F1}): left as it is"); return; }
        R9Place.Clone(new[] { ph0.gameObject, hd0.gameObject }, ph0.parent, new[] { rn, hn }, out var made);
        var root = made[0].transform; var handle = made[1];
        var cart = handle.GetComponent<CampCart>();
        R9Place.Pull(cart);
        if (cart == null || cart.cart != root) { log.Add($"WARNING {rn}: the copy's CampCart does not point at its own cart: removed"); R9Place.Discard(made); return; }
        var own = root.GetComponentsInChildren<Collider>(true).Concat(handle.GetComponentsInChildren<Collider>(true)).ToArray();

        Vector3 o = ph0.position;
        Vector3 fwd = Flat(Vector3.Cross(ph0.right, Vector3.up)); if (Vector3.Dot(fwd, ph0.forward) < 0f) fwd = -fwd;
        Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
        var tries = new List<Vector3>();
        foreach (float d in new[] { 2.2f, -2.2f, 4.4f, -4.4f, 6.6f, -6.6f }) tries.Add(o + right * d);
        for (float r = 3f; r <= 16f; r += 1.5f)
            for (int a = 0; a < 24; a++) { float t = a * Mathf.PI * 2f / 24f; tries.Add(o + new Vector3(Mathf.Cos(t), 0f, Mathf.Sin(t)) * r); }

        var others = Object.FindObjectsOfType<CampCart>(true).Where(c => c != cart && c.cart != null).Select(c => c.cart.position).ToList();
        string why = "";
        foreach (var p in tries)
        {
            if (others.Any(q => new Vector2(q.x - p.x, q.z - p.z).magnitude < 2.2f)) continue;
            if (R9Place.InWater(p.x, p.z)) continue;
            if (!Stand(root, cart, p, fwd, own, out why)) continue;
            if (!Clear(root, own, out why)) continue;
            handle.transform.SetPositionAndRotation(root.TransformPoint(cart.gripLocal), root.rotation);
            EditorUtility.SetDirty(root); EditorUtility.SetDirty(handle.transform);
            Physics.SyncTransforms();
            log.Add($"{rn} + {hn}: a copy of the first cart at ({root.position.x:F1}, {root.position.y:F2}, {root.position.z:F1}), {Vector3.Distance(Flat0(root.position), Flat0(o)):F1} m from it, same heading");
            return;
        }
        log.Add($"WARNING {rn}: no flat open spot within 16 m of the first cart (last: {why}): removed");
        R9Place.Discard(made);
    }

    // stands the cart's axle middle at (p.x, p.z) heading `f`: wheels on the ground, shaft tips resting on it (as R6Cart)
    internal static bool Stand(Transform root, CampCart cart, Vector3 p, Vector3 f, Collider[] own, out string why)
    {
        why = "";
        Vector3 right = new Vector3(f.z, 0f, -f.x);
        float half = cart.halfTrack, r = cart.wheelRadius;
        float gl = Ground(p - right * half, own), gr = Ground(p + right * half, own);
        if (float.IsNaN(gl) || float.IsNaN(gr)) { why = "no ground under a wheel"; return false; }
        if (Mathf.Abs(gl - gr) > 0.1f) { why = "too steep across"; return false; }
        float gb = Ground(p - f * 0.5f, own);
        if (float.IsNaN(gb) || Mathf.Abs(gb - (gl + gr) * 0.5f) > 0.15f) { why = "uneven behind"; return false; }
        var at = new Vector3(p.x, (gl + gr) * 0.5f + r, p.z);
        Vector3 ax = (right * 2f * half + Vector3.up * (gr - gl)).normalized;
        Quaternion q = Quaternion.LookRotation(f, Vector3.Cross(f, ax));
        var tip = cart.tipLocal;
        float tipG = Ground(at + f * tip.z, own);
        if (float.IsNaN(tipG)) { why = "no ground under the shaft tips"; return false; }
        float mid = Ground(at + f * tip.z * 0.5f, own);
        if (float.IsNaN(mid) || Mathf.Abs(mid - (gl + gr) * 0.5f) > 0.25f) { why = "a bump under the shafts"; return false; }
        float tr = new Vector2(tip.y, tip.z).magnitude, phiT = Mathf.Atan2(tip.y, tip.z);
        float lift = (Mathf.Asin(Mathf.Clamp((tipG - at.y) / tr, -1f, 1f)) - phiT) * Mathf.Rad2Deg;
        if (Mathf.Abs(lift) > 8f) { why = $"shafts would rest at {lift:F0} deg"; return false; }
        root.SetPositionAndRotation(at, q * Quaternion.AngleAxis(-lift, Vector3.right));
        Physics.SyncTransforms();
        return true;
    }

    // nothing solid but the terrain in the cart's box (wheels to rails, back board to shaft tips)
    internal static bool Clear(Transform root, Collider[] own, out string why)
    {
        why = "";
        var hits = Physics.OverlapBox(root.TransformPoint(new Vector3(0f, 0.25f, 0.75f)), new Vector3(0.65f, 0.45f, 1.4f), root.rotation, ~((1 << 9) | (1 << 10)), QueryTriggerInteraction.Ignore)
            .Where(c => !own.Contains(c) && !(c is TerrainCollider)).ToArray();
        if (hits.Length == 0) return true;
        why = "in the way: " + string.Join(", ", hits.Take(3).Select(c => c.name));
        return false;
    }

    static float Ground(Vector3 p, Collider[] own)
    {
        var hs = Physics.RaycastAll(new Vector3(p.x, p.y + 30f, p.z), Vector3.down, 80f, GroundMask, QueryTriggerInteraction.Ignore);
        float best = float.NaN;
        foreach (var h in hs)
        {
            if (own.Contains(h.collider) || h.normal.y < 0.3f) continue;
            if (float.IsNaN(best) || h.point.y > best) best = h.point.y;
        }
        return best;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-8f ? v.normalized : Vector3.forward; }
    static Vector3 Flat0(Vector3 v) { v.y = 0f; return v; }

    // ---- cart 3: firewood rounds standing on end on its planks ------------------------------------------------------
    static void Firewood(Transform root, CampCart cart)
    {
        var log = R9Place.log;
        var fwRoot = R9Place.Find("Woodcutting/Firewood");
        if (fwRoot == null) { log.Add("WARNING no Woodcutting/Firewood: no firewood in cart 3"); return; }
        var holder = R9Place.HolderUnder(fwRoot, WoodHolder, out bool fresh);
        if (!fresh) { log.Add($"cart 3's firewood is there already ({holder.childCount} sets in {R9Place.PathOf(holder)}): left as it is"); return; }
        var bed = root.Find("bed");
        var floor = bed != null ? bed.Find("floor") : null;
        var fc = floor != null ? floor.GetComponent<BoxCollider>() : null;
        if (fc == null) { log.Add("WARNING cart 3 has no bed/floor (run R9CartRig): no firewood"); return; }
        float hx = fc.size.x * 0.5f, hz = fc.size.z * 0.5f;

        Transform tmpl = null; WoodPiece round = null;
        foreach (Transform t in fwRoot)
        {
            if (!t.name.StartsWith("FirewoodSet_")) continue;
            var rw = t.GetComponentsInChildren<WoodPiece>(true).FirstOrDefault(w => w.name.StartsWith("log_round"));
            if (rw == null || rw.GetComponent<BoxCollider>() == null) continue;
            R9Place.Pull(rw);
            if (rw.isLive && !rw.isSplit) { tmpl = t; round = rw; break; }
        }
        if (tmpl == null) { log.Add("WARNING no whole FirewoodSet_N (a live round with a BoxCollider) to copy: no firewood in cart 3"); return; }
        var bx = round.GetComponent<BoxCollider>();
        var gax = round.lengthAxis.sqrMagnitude > 0.01f ? round.lengthAxis.normalized : Vector3.forward;
        int la = Mathf.Abs(gax.x) > Mathf.Abs(gax.y) && Mathf.Abs(gax.x) > Mathf.Abs(gax.z) ? 0 : (Mathf.Abs(gax.y) > Mathf.Abs(gax.z) ? 1 : 2);
        var ls = round.transform.lossyScale;
        float len = bx.size[la] * Mathf.Abs(ls[la]), dia = Mathf.Max(bx.size[(la + 1) % 3] * Mathf.Abs(ls[(la + 1) % 3]), bx.size[(la + 2) % 3] * Mathf.Abs(ls[(la + 2) % 3]));
        var up = Vector3.zero; up[la] = 1f;

        // a grid on the planks, rounds `dia` across with 4 cm between, filled from the front (shaft end) back
        float pitch = dia + 0.04f;
        int nx = Mathf.Max(1, Mathf.FloorToInt((2f * hx - 0.02f) / pitch)), nz = Mathf.Max(1, Mathf.FloorToInt((2f * hz - 0.04f) / pitch));
        var spots = new List<Vector3>();
        for (int iz = 0; iz < nz; iz++)
            for (int ix = 0; ix < nx; ix++)
                spots.Add(new Vector3((ix - (nx - 1) * 0.5f) * pitch, 0f, ((nz - 1) * 0.5f - iz) * pitch));
        int want = Mathf.Min(WoodSets, spots.Count);
        Physics.SyncTransforms();
        int made = 0;
        for (int k = 0; k < want; k++)
        {
            var map = R9Place.Clone(new[] { tmpl.gameObject }, holder, new[] { $"FirewoodSet_Cart_{k}" }, out var mades);
            var cr = (WoodPiece)map[round];
            var rotRound = bed.rotation * Quaternion.Euler(0f, 35f + 70f * k, 0f) * Quaternion.FromToRotation(up, Vector3.up);
            var target = bed.TransformPoint(spots[k] + Vector3.up * (len / 2f + 0.004f));
            var oldRot = cr.transform.rotation; var oldBox = cr.transform.TransformPoint(bx.center);
            var delta = rotRound * Quaternion.Inverse(oldRot);
            foreach (var w in mades[0].GetComponentsInChildren<WoodPiece>(true))
            {
                var t = w.transform;
                t.SetPositionAndRotation(target + delta * (t.position - oldBox), delta * t.rotation);
                var rb = t.GetComponent<Rigidbody>(); if (rb != null) { rb.position = t.position; rb.rotation = t.rotation; }
                EditorUtility.SetDirty(t);
            }
            made++;
        }
        Physics.SyncTransforms();
        log.Add($"cart 3 ({root.name}): {made} firewood sets (copies of {tmpl.name}: a round {dia:F2} m across, {len:F2} m long, standing on end, with its halves and quarters) on its planks ({nx} x {nz} grid), in {R9Place.PathOf(holder)}");
    }
}
