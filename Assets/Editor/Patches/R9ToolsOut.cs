using System.Collections.Generic;
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Cor 12-04 (VR playtest): "put an axe on the dock/pier", "two axes leaning up against the river bridge", "put some
// shelf-stable supplies around the drive-in camp area", "put an axe and a shovel near the buildings by the road".
// Full working copies (R9Place.Clone: references inside each copy point at the copy), registered wherever their
// originals are (the tents' hammer lists for axes, the kitchen's vessels and foods for supplies, the ground watch...).
//  Dock      one axe lying on its side on the green-light dock's planks, near an edge, the handle along the dock at a
//            slant; seated by rays onto the pier sections' colliders, both ends resting on the boards.
//  Bridge    two axes side by side leaning head up against the river bridge (the bridge nearest the "River bridge"
//            teleport spot), feet on the bank: spots are found by rays from all round the bridge; feet on the terrain,
//            out of the water, off the trail; each axe slides toward the bridge until it touches (in its upper half).
//  Roadside  an axe and the lore shovel's copy leaning on the maintenance shed by the park road (the ranger cabin if
//            the shed is missing), on the wall nearest the road that has room, away from the door.
//  Supplies  sardine tins (with their hidden fish), shelf-stable sauce bottles (R15Stock's: no mayo) and dry cup noodles
//            (the shack pool's) on five drive-in sites (Loop A): two on the picnic table, one on every other site's food
//            locker; upright, a random turn, all four corners on the top, nothing in the way. The sites' picnic tables
//            were bare meshes: each Loop A table gets a TableCollider (its LOD0 mesh, Walkthrough layer 17, as
//            R9TableColliders) so what is put back on it stays on it.
// Axes rest held still by Axe.stuck (Axe.cs, r31) until first grabbed; the shovel by DigLoot. Then R9KitchenIdx and
// R9Sauce.WireAll. Idempotent: each holder under R31Placed is filled once. Does not save.
public static class R9ToolsOut
{
    const float AxeTilt = 16f, ShovelTilt = 17f;
    static readonly string[] SupplySites = { "A2", "A5", "A8", "A11", "A14" };
    static readonly string[] SupplyKinds = { "tin", "cup", "bottle", "tin", "bottle", "cup", "tin", "bottle", "cup", "tin", "bottle", "cup", "tin" };

    public static string Apply()
    {
        R9Place.Begin();
        var log = R9Place.log;
        var axe = SourceAxe();
        var shovel = R9Place.Find("LoreKit/Shovel");
        log.Add("sources: axe " + (axe != null ? R9Place.PathOf(axe.transform) : "NONE") + ", shovel " + (shovel != null ? R9Place.PathOf(shovel) : "NONE"));
        if (axe != null)
        {
            R9Place.Try("dock", () => Dock(axe));
            R9Place.Try("bridge", () => BridgeAxes(axe));
        }
        R9Place.Try("roadside", () => Roadside(axe, shovel != null ? shovel.gameObject : null));
        bool bottles = false;
        R9Place.Try("supplies", () => bottles = Supplies());
        R9Place.Register();
        R9Place.Try("kitchen idx", () => log.Add("R9KitchenIdx: " + First(R9KitchenIdx.Apply())));
        if (bottles) R9Place.Try("sauce", () => log.Add("R9Sauce.WireAll: " + First(R9Sauce.WireAll())));
        return R9Place.End("R9ToolsOut");
    }

    static string First(string s) { if (s == null) return "null"; int i = s.IndexOf('\n'); return i < 0 ? s : s.Substring(0, i) + " ..."; }

    // a loose axe if there is one, else one of the shack's pool; it needs R9Chop's Grip
    static GameObject SourceAxe()
    {
        var axes = Object.FindObjectsOfType<Axe>(true).Where(a => a.transform.Find("Grip") != null && a.GetComponent<VRCPickup>() != null && a.transform.root.name != R9Place.HolderRoot).ToList();
        if (axes.Count == 0) { R9Place.log.Add("WARNING no Axe with a Grip (R9Chop) to copy: no axes"); return null; }
        var loose = axes.FirstOrDefault(a => !R9Place.Pooled(a.gameObject));
        return (loose != null ? loose : axes[0]).gameObject;
    }

    // ============================================================================================================ frames
    // the axe's handle (butt -> head) and edge directions in its own space, from R9Chop's Grip (+Z up the handle, +X the edge)
    static void AxeFrame(GameObject axe, out Vector3 ga, out Vector3 ge)
    {
        var grip = axe.transform.Find("Grip");
        ga = grip.localRotation * Vector3.forward; ge = grip.localRotation * Vector3.right;
    }
    // head up, handle leaning on the wall, the edge along the wall (the head's flat cheek toward it)
    static System.Func<Vector3, Quaternion> AxeLean(GameObject axe)
    {
        AxeFrame(axe, out var ga, out var ge);
        float s = Mathf.Sin(AxeTilt * Mathf.Deg2Rad), c = Mathf.Cos(AxeTilt * Mathf.Deg2Rad);
        return N => Quaternion.LookRotation(Vector3.up * c - N * s, Vector3.Cross(Vector3.up, N)) * Quaternion.Inverse(Quaternion.LookRotation(ga, ge));
    }
    // blade down (its tip on the ground), handle top on the wall, blade face outward (as R9TreeShovels)
    static System.Func<Vector3, Quaternion> ShovelLean()
    {
        float s = Mathf.Sin(ShovelTilt * Mathf.Deg2Rad), c = Mathf.Cos(ShovelTilt * Mathf.Deg2Rad);
        return N => Quaternion.LookRotation((-Vector3.up * c + N * s).normalized, N);
    }

    // ============================================================================================================ helpers
    // lowers `root` onto `surf` (rays down from its vertices), then tips it about its first touch so its far end rests too
    static bool DropOnto(Transform root, List<Collider> surf)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            if (!Lowest(root, surf, out float c0, out Vector3 p0)) return false;
            root.position -= Vector3.up * (c0 - 0.003f);
            if (pass == 1) break;
            // the far end: the lowest gap among the vertices more than half the length away from the touch
            Physics.SyncTransforms();
            var vs = R9Place.Verts(root, 500);
            float len = vs.Max(v => Flat(v - p0));
            float best = float.MaxValue; Vector3 pb = p0;
            foreach (var v in vs)
            {
                if (Flat(v - p0) < len * 0.5f) continue;
                if (Gap(v, surf, out float g) && g < best) { best = g; pb = v; }
            }
            if (best == float.MaxValue || best < 0.004f) break;
            var dir = pb - p0; dir.y = 0f;
            var k = Vector3.Cross(Vector3.up, dir.normalized);
            root.RotateAround(p0, k, Mathf.Atan2(best - 0.003f, dir.magnitude) * Mathf.Rad2Deg);
        }
        return true;
    }
    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }
    static bool Gap(Vector3 v, List<Collider> surf, out float g)
    {
        g = float.MaxValue; var ray = new Ray(v + Vector3.up, Vector3.down);
        foreach (var c in surf) if (c != null && c.Raycast(ray, out var h, 3f)) g = Mathf.Min(g, h.distance - 1f);
        return g < float.MaxValue;
    }
    static bool Lowest(Transform root, List<Collider> surf, out float gap, out Vector3 at)
    {
        Physics.SyncTransforms();
        gap = float.MaxValue; at = Vector3.zero;
        foreach (var v in R9Place.Verts(root, 500)) if (Gap(v, surf, out float g) && g < gap) { gap = g; at = v; }
        return gap < float.MaxValue;
    }

    // places on the outside of `wall` (colliders, bounds b): rays from all round toward it, `height` over the ground
    // just outside; the hit point and its outward normal (level), for side faces only
    static List<(Vector3 p, Vector3 n)> WallSpots(List<Collider> wall, Bounds b, float stepDeg, float height)
    {
        var res = new List<(Vector3, Vector3)>();
        float R = Mathf.Max(b.extents.x, b.extents.z) + 3f;
        for (float a = 0; a < 360f; a += stepDeg)
        {
            var d = new Vector3(Mathf.Cos(a * Mathf.Deg2Rad), 0f, Mathf.Sin(a * Mathf.Deg2Rad));
            var o = b.center + d * R;
            var e = b.ClosestPoint(new Vector3(o.x, b.center.y, o.z)) + d * 0.8f;
            o.y = R9Place.TY(e) + height;
            var ray = new Ray(o, -d);
            float best = float.MaxValue; RaycastHit bh = default;
            foreach (var c in wall) if (c != null && c.Raycast(ray, out var h, R * 2f) && h.distance < best) { best = h.distance; bh = h; }
            if (best == float.MaxValue) continue;
            var n = bh.normal; n.y = 0f;
            if (n.magnitude < 0.6f) continue;
            res.Add((bh.point, n.normalized));
        }
        return res;
    }

    // the foot area (half a metre out from the wall) is open ground: terrain, dry, not a trail, road or path
    static bool GoodFoot(Vector3 p, Vector3 n, out string why)
    {
        var f = p + n * 0.45f;
        why = "";
        if (R9Place.InWater(f.x, f.z)) { why = "water"; return false; }
        if (CampsiteRoads.PavedEdge(f.x, f.z) < 0.8f) { why = "road"; return false; }
        if (CampsiteLayout.Trail.Dist(f.x, f.z) < 1.4f || CampsiteLayout.Footpath.Dist(f.x, f.z) < 1.2f || CampsiteLayout.Spur.Dist(f.x, f.z) < 1.2f) { why = "trail"; return false; }
        if (!R9Place.TerrainFirst(f.x, f.z)) { why = "not on the terrain"; return false; }
        if (R9Place.TNormal(f.x, f.z).y < 0.8f) { why = "steep"; return false; }
        return true;
    }

    // leans `item` at the first of `spots` (in order) that works; its position, or false
    static bool LeanAtFirst(GameObject item, System.Func<Vector3, Quaternion> rot, IEnumerable<(Vector3 p, Vector3 n)> spots, List<Collider> wall, float startOut,
                            System.Func<Vector3, Vector3, bool> extra, out Vector3 foot, out Vector3 normal, out string note)
    {
        foot = normal = Vector3.zero; note = "";
        var why = new Dictionary<string, int>(); void No(string k) { why[k] = why.TryGetValue(k, out int c) ? c + 1 : 1; }
        foreach (var (p, n) in spots)
        {
            if (!GoodFoot(p, n, out string w)) { No(w); continue; }
            if (extra != null && !extra(p, n)) { No("rule"); continue; }
            if (!R9Place.Lean(item.transform, rot, p, n, 0.45f + startOut, wall, out string lw)) { No(lw.Contains("tip") ? "would tip" : lw.Contains("off the wall") ? "stands off" : "no wall"); continue; }
            if (!R9Place.ClearAlong(item.transform, wall)) { No("something in the way"); continue; }
            foot = item.transform.position; normal = n; note = lw;
            return true;
        }
        note = "no spot; turned down: " + string.Join(", ", why.Select(kv => kv.Key + " " + kv.Value));
        return false;
    }

    static void Settle(GameObject g)
    {
        var rb = g.GetComponent<Rigidbody>(); if (rb != null) { rb.position = g.transform.position; rb.rotation = g.transform.rotation; }
    }

    // ============================================================================================================ dock
    static void Dock(GameObject axeSrc)
    {
        var log = R9Place.log;
        var holder = R9Place.Holder("DockAxe", out bool fresh);
        if (!fresh) { log.Add("dock: already has its axe"); return; }
        var dock = Object.FindObjectsOfType<Transform>(true).FirstOrDefault(t => t.name == "GreenLightDock");
        if (dock == null) { log.Add("dock: WARNING no GreenLightDock"); return; }
        var sections = dock.GetComponentsInChildren<LODGroup>(true).Where(l => l.name.StartsWith("modular_wooden_pier")).Select(l => l.transform).ToList();
        var cols = dock.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger && c.enabled).ToList();
        if (sections.Count == 0 || cols.Count == 0) { log.Add("dock: WARNING no pier sections with colliders"); return; }
        var shore = new Vector3(CampsiteLayout.GreenDockShore.x, 0f, CampsiteLayout.GreenDockShore.y);
        Vector3 Mid(Transform s) { R9Place.RBounds(s, out var b); return b.center; }
        sections = sections.OrderBy(s => Flat(Mid(s) - shore)).ToList();
        var axis = Mid(sections[sections.Count - 1]) - Mid(sections[0]); axis.y = 0f;
        if (axis.sqrMagnitude < 0.01f) axis = Vector3.forward;
        axis.Normalize();
        var side = Vector3.Cross(Vector3.up, axis);
        var avoid = dock.GetComponentsInChildren<Transform>(true).Where(t => t.name == "GreenLightPost" || t.name == "stand").Select(t => t.position).ToList();
        var tp = GameObject.Find("Green-light dock"); if (tp != null) avoid.Add(tp.transform.position);

        var g = R9Place.CloneOne(axeSrc, holder, "Axe_dock"); g.SetActive(true);
        AxeFrame(g, out var ga, out var ge);
        var gn = Vector3.Cross(ga, ge);
        var own = new HashSet<Collider>(g.GetComponentsInChildren<Collider>(true));
        var order = Enumerable.Range(1, Mathf.Max(1, sections.Count - 1)).Select(i => Mathf.Min(i, sections.Count - 1)).Concat(new[] { 0 }).Distinct().ToList();
        foreach (int si in order)
            foreach (int sgn in new[] { 1, -1 })
            {
                var c = Mid(sections[si]);
                float top = c.y + 3f;
                // the deck's half width at this section: rays down stepping out to the side until the boards end
                float half = 0f, deckY = float.NegativeInfinity;
                for (float d = 0f; d < 3.5f; d += 0.05f)
                {
                    var q = c + side * sgn * d;
                    var ray = new Ray(new Vector3(q.x, top, q.z), Vector3.down);
                    float bd = float.MaxValue; RaycastHit bh = default;
                    foreach (var col in cols) if (col.Raycast(ray, out var h, 10f) && h.distance < bd) { bd = h.distance; bh = h; }
                    if (bd == float.MaxValue || bh.normal.y < 0.9f) break;
                    if (d == 0f) deckY = bh.point.y; else if (Mathf.Abs(bh.point.y - deckY) > 0.08f) break;
                    half = d;
                }
                if (half < 0.6f) continue;
                var spot = c + side * sgn * (half - 0.38f) + axis * 0.4f * sgn;
                if (avoid.Any(a => Flat(a - spot) < 1.4f)) continue;
                var along = Quaternion.AngleAxis(sgn * 22f, Vector3.up) * axis;
                g.transform.rotation = Quaternion.LookRotation(along, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(ga, gn));
                g.transform.position = new Vector3(spot.x, deckY + 0.4f, spot.z);
                Physics.SyncTransforms();
                // the axe's middle over the spot
                R9Place.RBounds(g.transform, out var ab); g.transform.position += new Vector3(spot.x - ab.center.x, 0f, spot.z - ab.center.z);
                if (!DropOnto(g.transform, cols)) continue;
                Physics.SyncTransforms();
                R9Place.RBounds(g.transform, out ab);
                // on the boards all along (no end over the water) and nothing else there
                var dv = R9Place.Verts(g.transform, 200);
                int over = dv.Count(v => Gap(v, cols, out float gg) && gg < 0.12f);   // (a ray may slip between two boards)
                if (over < dv.Count * 0.85f) continue;
                var hits = Physics.OverlapBox(ab.center + Vector3.up * 0.02f, ab.extents, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
                if (hits.Any(x => !own.Contains(x) && !cols.Contains(x))) continue;
                Settle(g); R9Place.PinAxe(g);
                log.Add($"dock: Axe_dock on {sections[si].name} #{si} ({R9Place.PathOf(dock)}), {half - 0.38f:F2} m out from the dock's middle, at {g.transform.position:F2}");
                return;
            }
        R9Place.Discard(new[] { g });
        log.Add("dock: WARNING no free spot on the planks found: no axe");
    }

    // ============================================================================================================ bridge
    static void BridgeAxes(GameObject axeSrc)
    {
        var log = R9Place.log;
        var holder = R9Place.Holder("BridgeAxes", out bool fresh);
        if (!fresh) { log.Add("bridge: already has its axes"); return; }
        var bridges = R9Place.Find("Bridges");
        if (bridges == null || bridges.childCount == 0) { log.Add("bridge: WARNING no Bridges"); return; }
        var tpSpot = Object.FindObjectsOfType<Transform>(true).FirstOrDefault(t => t.name == "River bridge");
        var bridge = bridges.Cast<Transform>().OrderBy(b => tpSpot != null ? Flat(b.position - tpSpot.position) : (b.name == "Bridge_1" ? 0f : 1f)).First();
        var wall = bridge.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger && c.enabled).ToList();
        if (wall.Count == 0 || !R9Place.RBounds(bridge, out var bb)) { log.Add($"bridge: WARNING {bridge.name} has no collider"); return; }
        var spots = new List<(Vector3 p, Vector3 n)>();
        foreach (float h in new[] { 0.9f, 0.6f, 1.2f }) spots.AddRange(WallSpots(wall, bb, 4f, h));
        // nearest the trail first: by the bridge's ends, on the bank beside where people step on
        spots = spots.OrderBy(s => Mathf.Abs(CampsiteLayout.Trail.Dist(s.p.x, s.p.z) - 2.2f)).ToList();
        var rot = AxeLean(axeSrc);
        var a1 = R9Place.CloneOne(axeSrc, holder, "Axe_bridge_1"); a1.SetActive(true);
        if (!LeanAtFirst(a1, rot, spots, wall, 0.3f, null, out var f1, out var n1, out string note1))
        {
            R9Place.Discard(new[] { a1 }); log.Add($"bridge: WARNING {bridge.name}: {note1}: no axes"); return;
        }
        Settle(a1); R9Place.PinAxe(a1);
        log.Add($"bridge: Axe_bridge_1 against {bridge.name} at {f1:F2} ({note1})");
        // the second beside it: rays at the same wall half a metre either side, then any other spot near
        var t = Vector3.Cross(Vector3.up, n1);
        var near = new List<(Vector3 p, Vector3 n)>();
        foreach (float off in new[] { 0.55f, -0.55f, 0.75f, -0.75f, 0.95f, -0.95f })
        {
            var o = f1 + t * off + n1 * 1.2f; o.y = R9Place.TY(o) + 0.9f;
            var ray = new Ray(o, -n1); float best = float.MaxValue; RaycastHit bh = default;
            foreach (var c in wall) if (c.Raycast(ray, out var h, 4f) && h.distance < best) { best = h.distance; bh = h; }
            if (best == float.MaxValue) continue;
            var n = bh.normal; n.y = 0f; if (n.magnitude < 0.6f) continue;
            near.Add((bh.point, n.normalized));
        }
        near.AddRange(spots.Where(s => Flat(s.p - f1) > 0.45f && Flat(s.p - f1) < 1.6f && Vector3.Angle(s.n, n1) < 30f));
        var a2 = R9Place.CloneOne(axeSrc, holder, "Axe_bridge_2"); a2.SetActive(true);
        if (!LeanAtFirst(a2, rot, near, wall, 0.3f, (p, n) => Vector3.Angle(n, n1) < 30f, out var f2, out _, out string note2))
        {
            R9Place.Discard(new[] { a2 }); log.Add($"bridge: WARNING second axe: {note2}: only one"); return;
        }
        Settle(a2); R9Place.PinAxe(a2);
        log.Add($"bridge: Axe_bridge_2 at {f2:F2}, {Flat(f2 - f1):F2} m from the first ({note2})");
    }

    // ============================================================================================================ roadside
    static void Roadside(GameObject axeSrc, GameObject shovelSrc)
    {
        var log = R9Place.log;
        var holder = R9Place.Holder("RoadsideTools", out bool fresh);
        if (!fresh) { log.Add("roadside: already has its tools"); return; }
        Transform bld = null;
        foreach (var n in new[] { "BuildingsKit/MaintenanceShed", "BuildingsKit/RangerCabin" }) { bld = R9Place.Find(n); if (bld != null) break; }
        if (bld == null) { log.Add("roadside: WARNING no MaintenanceShed / RangerCabin"); return; }
        var wall = bld.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger && c.enabled && c.gameObject.layer != R9Place.PickupLayer).ToList();
        if (wall.Count == 0 || !R9Place.RBounds(bld, out var bb)) { log.Add($"roadside: WARNING {bld.name} has no collider"); return; }
        var doors = bld.GetComponentsInChildren<Transform>(true).Where(t => t.name.ToLower().Contains("door")).Select(t => R9Place.RBounds(t, out var db) ? db.center : t.position).ToList();
        var spots = new List<(Vector3 p, Vector3 n)>();
        foreach (float h in new[] { 0.9f, 1.2f }) spots.AddRange(WallSpots(wall, bb, 3f, h));
        // the wall nearest the road first (seen from it), never by the door
        spots = spots.Where(s => doors.All(d => Flat(d - s.p) > 1.8f)).OrderBy(s => CampsiteRoads.PavedEdge(s.p.x, s.p.z)).ToList();
        log.Add($"roadside: {bld.name}, {spots.Count} wall spots away from {doors.Count} door parts");
        Vector3 f1 = Vector3.zero, n1 = Vector3.zero; bool first = false;
        if (axeSrc != null)
        {
            var a = R9Place.CloneOne(axeSrc, holder, "Axe_roadside"); a.SetActive(true);
            if (LeanAtFirst(a, AxeLean(axeSrc), spots, wall, 0.3f, null, out f1, out n1, out string note))
            {
                Settle(a); R9Place.PinAxe(a); first = true;
                log.Add($"roadside: Axe_roadside against {bld.name} at {f1:F2}, {CampsiteRoads.PavedEdge(f1.x, f1.z):F1} m off the road ({note})");
            }
            else { R9Place.Discard(new[] { a }); log.Add($"roadside: WARNING axe: {note}"); }
        }
        if (shovelSrc != null)
        {
            var s = R9Place.CloneOne(shovelSrc, holder, "Shovel_roadside"); s.SetActive(true);
            IEnumerable<(Vector3 p, Vector3 n)> order = spots;
            if (first) order = spots.Where(x => Flat(x.p - f1) > 0.5f && Vector3.Angle(x.n, n1) < 30f).OrderBy(x => Flat(x.p - f1)).Concat(spots);
            if (LeanAtFirst(s, ShovelLean(), order, wall, 0.35f, null, out var f2, out _, out string note))
            {
                Settle(s); R9Place.Pin(s);
                foreach (var fs in s.GetComponents<FireShovel>()) R9Place.Push(fs);
                log.Add($"roadside: Shovel_roadside at {f2:F2}" + (first ? $", {Flat(f2 - f1):F2} m from the axe" : "") + $" ({note})");
            }
            else { R9Place.Discard(new[] { s }); log.Add($"roadside: WARNING shovel: {note}"); }
        }
    }

    // ============================================================================================================ supplies
    static bool InStock(Transform t) { for (var p = t; p != null; p = p.parent) if (p.name == "R15Stock") return true; return false; }

    static bool Supplies()
    {
        var log = R9Place.log;
        var holder = R9Place.Holder("DriveInSupplies", out bool fresh);
        if (!fresh) { log.Add("supplies: already out"); return false; }
        var rp = R9Place.Find("Roads/RoadProps");
        if (rp == null) { log.Add("supplies: WARNING no Roads/RoadProps"); return false; }
        // sources: R15Stock's tins (with their fish) and bottles; the shack pool's cup noodles
        var tins = Object.FindObjectsOfType<SardineTin>(true).Where(s => InStock(s.transform)).ToList();
        foreach (var s in tins) R9Place.Pull(s);
        var bottles = Object.FindObjectsOfType<Transform>(true).Where(t => t.name.StartsWith("R15 bottle") && InStock(t)).GroupBy(t => BottleKind(t.name)).Select(g => g.First().gameObject).ToList();
        var cupPool = Object.FindObjectsOfType<VRCObjectPool>(true).FirstOrDefault(p => p.name == "CupNoodles");
        var cups = new List<GameObject>();
        if (cupPool != null && cupPool.Pool != null)
        {
            var hidden = cupPool.transform.Find("hidden");
            foreach (var c in cupPool.Pool.Where(x => x != null))
            {
                bool deps = false;
                if (hidden != null)
                    foreach (var mb in c.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        if (mb == null) continue;
                        var it = new SerializedObject(mb).GetIterator();
                        while (it.Next(true)) if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue is Component oc && oc.transform.IsChildOf(hidden)) { deps = true; break; }
                        if (deps) break;
                    }
                if (!deps) cups.Add(c);
            }
        }
        log.Add($"supplies: sources {tins.Count} tins, {bottles.Count} bottle kinds ({string.Join(", ", bottles.Select(b => BottleKind(b.name)))}), {cups.Count} cups without hidden parts");

        // every Loop A picnic table: a collider of its own (it was a bare mesh)
        int tablesFixed = 0;
        foreach (Transform t in rp)
        {
            if (!(t.name.StartsWith("A") && t.name.EndsWith("_table"))) continue;
            if (t.GetComponentsInChildren<Collider>(true).Any(c => !c.isTrigger)) continue;
            var lg = t.GetComponent<LODGroup>();
            var mfs = lg != null && lg.GetLODs().Length > 0 ? lg.GetLODs()[0].renderers.Where(r => r != null).Select(r => r.GetComponent<MeshFilter>()).Where(m => m != null) : t.GetComponentsInChildren<MeshFilter>(true);
            int n = 0;
            foreach (var mf in mfs)
            {
                if (mf.sharedMesh == null) continue;
                var g = new GameObject("TableCollider_" + n++) { layer = R9Place.Walkthrough };
                g.transform.SetParent(mf.transform, false);
                g.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
            }
            if (n > 0) tablesFixed++;
        }
        Physics.SyncTransforms();
        log.Add($"supplies: {tablesFixed} Loop A picnic tables given a TableCollider (layer {R9Place.Walkthrough})");

        var rng = new System.Random(3105);
        int k = 0, put = 0; var missed = new List<string>(); bool anyBottle = false;
        int tinN = 0, cupN = 0, botN = 0;
        for (int si = 0; si < SupplySites.Length; si++)
        {
            var site = SupplySites[si];
            var table = rp.Find(site + "_table"); var locker = rp.Find(site + "_food_locker");
            var surfaces = new List<(string what, Transform t, int n)>();
            if (table != null) surfaces.Add(("table", table, 2));
            if (locker != null && si % 2 == 0) surfaces.Add(("food locker", locker, 1));
            if (surfaces.Count == 0) { missed.Add(site + " (not in the scene)"); continue; }
            foreach (var (what, st, count) in surfaces)
            {
                // the locker's rolled lid edge is the top that shows (3.5 cm over the body's box): it gets a box of its own
                var lid = what == "food locker" ? st.Find("lid_edge") : null;
                if (lid != null && lid.GetComponent<Collider>() == null) { lid.gameObject.AddComponent<BoxCollider>(); Physics.SyncTransforms(); log.Add($"supplies: {site}_food_locker/lid_edge given a BoxCollider"); }
                var cols = st.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger && c.enabled).ToList();
                if (cols.Count == 0 || !R9Place.RBounds(st, out var area)) { missed.Add($"{site} {what} (no collider)"); continue; }
                var taken = new List<Vector3>();
                for (int j = 0; j < count; j++)
                {
                    string kind = SupplyKinds[k % SupplyKinds.Length]; k++;
                    GameObject[] srcs; string[] names;
                    if (kind == "tin" && tins.Count > 0)
                    {
                        var s = tins[tinN % tins.Count]; tinN++;
                        srcs = new[] { s.gameObject }.Concat((s.fish ?? new CookFood[0]).Where(f => f != null).Select(f => f.gameObject)).ToArray();
                        names = new[] { $"R31 sardine tin {tinN}" }.Concat(Enumerable.Range(0, srcs.Length - 1).Select(q => $"R31 sardine tin {tinN} fish {(char)('a' + q)}")).ToArray();
                    }
                    else if (kind == "cup" && cups.Count > 0)
                    {
                        var c = cups[cupN % cups.Count]; cupN++;
                        srcs = new[] { c }; names = new[] { $"R31 cup noodles {cupN}" };
                    }
                    else if (bottles.Count > 0)
                    {
                        var b = bottles[botN % bottles.Count]; botN++;
                        srcs = new[] { b }; names = new[] { $"R31 bottle {botN} {BottleKind(b.name)}" }; anyBottle = true;
                    }
                    else { missed.Add($"{site} {kind} (no source)"); continue; }
                    R9Place.Clone(srcs, holder, names, out var made);
                    made[0].SetActive(true);
                    foreach (var f in made[0].GetComponents<CookFood>()) { R9Place.Pull(f); if (f.alive && (f.vesselIdx != -1 || f.baseIdx != -1)) { f.vesselIdx = -1; f.baseIdx = -1; R9Place.Push(f); } }
                    if (R9Place.PutOn(made[0], cols, area, rng, taken, 0.2f, out string where))
                    {
                        Settle(made[0]); put++;
                        log.Add($"supplies: {made[0].name} on {site}'s {what} {where}");
                    }
                    else { R9Place.Discard(made); missed.Add($"{site} {what} {kind}: {where}"); }
                }
            }
        }
        log.Add($"supplies: {put} put out" + (missed.Count > 0 ? "; NOT PUT: " + string.Join("; ", missed) : ""));
        return anyBottle;
    }

    // "R15 bottle 2 tobasko" -> "tobasko"
    static string BottleKind(string n)
    {
        var parts = n.Split(' ');
        return parts.Length > 3 ? string.Join(" ", parts.Skip(3)) : n;
    }
}
