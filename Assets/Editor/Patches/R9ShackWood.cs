using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

// Cor 12-04 (VR playtest): "I don't see any firewood in the supply shack." A small stack of firewood rounds on the shack's
// floor (BuildingsKit/Woodshed), in a corner: full working copies of the existing firewood sets (Woodcutting/Firewood/
// FirewoodSet_N: the round and its hidden halves and quarters, R9Chop's grain axis and eighths pool kept), under
// Woodcutting/Firewood/ShackStack. Two rows of three rounds lying on their sides, ends out from the wall, the upper row
// straight on the lower (their box colliders stack flat, so nothing rolls or pops at load). The corner is picked from the
// room's four (the walls found by rays from the deck's middle), with the stack along either wall: its box clear of
// every collider (furnishings, shelves, the walls), at least 0.35 m from every spawn spot of the shack's spawners (the
// kit's spots now lie on this floor, R9ShackInside) and from the board (Supply/Board), and as far from the door as can
// be. Every piece is registered like its original: FireManager's fuel arrays (together), the ground watch.
// Idempotent: the stack is made once. Does not save.
public static class R9ShackWood
{
    const int Across = 3, Rows = 2;
    const float Gap = 0.012f;         // between neighbouring rounds
    const float Inset = 0.04f;        // off the walls

    public static string Apply()
    {
        R9Place.Begin();
        R9Place.Try("stack", Stack);
        R9Place.Register();
        return R9Place.End("R9ShackWood");
    }

    static void Stack()
    {
        var log = R9Place.log;
        var shed = R9Place.Find("BuildingsKit/Woodshed");
        var fw = R9Place.Find("Woodcutting/Firewood");
        if (shed == null || fw == null) { log.Add("WARNING no BuildingsKit/Woodshed or Woodcutting/Firewood: nothing done"); return; }
        var holder = R9Place.HolderUnder(fw, "ShackStack", out bool fresh);
        if (!fresh) { log.Add($"the shack's stack is there already ({holder.childCount} sets): left as it is"); return; }
        var deck = shed.Find("R6Deck"); var door = shed.Find("R6Door");
        if (deck == null) { log.Add("WARNING no Woodshed/R6Deck: nothing done"); return; }

        // the sets to copy: each one's round
        var sets = fw.Cast<Transform>().Where(t => t.name.StartsWith("FirewoodSet_")).ToList();
        var rounds = new List<(Transform set, WoodPiece round)>();
        foreach (var s in sets)
        {
            var r = s.GetComponentsInChildren<WoodPiece>(true).FirstOrDefault(w => w.name.StartsWith("log_round"));
            if (r != null && r.GetComponent<BoxCollider>() != null) rounds.Add((s, r));
        }
        if (rounds.Count == 0) { log.Add("WARNING no FirewoodSet_N with a log_round (BoxCollider) to copy: nothing done"); return; }

        // each round's box in its own space: the box axis nearest the grain is its length, the next one is up
        var dims = new List<(Transform set, WoodPiece round, BoxCollider box, int la, int ua, float len, float h, float w)>();
        foreach (var (s, r) in rounds)
        {
            R9Place.Pull(r);
            var bx = r.GetComponent<BoxCollider>();
            var gax = r.lengthAxis.sqrMagnitude > 0.01f ? r.lengthAxis.normalized : Vector3.forward;
            int la = Mathf.Abs(gax.x) > Mathf.Abs(gax.y) && Mathf.Abs(gax.x) > Mathf.Abs(gax.z) ? 0 : (Mathf.Abs(gax.y) > Mathf.Abs(gax.z) ? 1 : 2);
            int ua = (la + 1) % 3, wa = (la + 2) % 3;
            var sc = r.transform.lossyScale;
            dims.Add((s, r, bx, la, ua, bx.size[la] * Mathf.Abs(sc[la]), bx.size[ua] * Mathf.Abs(sc[ua]), bx.size[wa] * Mathf.Abs(sc[wa])));
        }
        // the most alike rounds first (a neat stack), the biggest box sets the spacing
        var med = dims.OrderBy(d => d.h).ElementAt(dims.Count / 2);
        dims = dims.OrderBy(d => Mathf.Abs(d.h - med.h) + Mathf.Abs(d.len - med.len)).ToList();
        var use = Enumerable.Range(0, Across * Rows).Select(i => dims[i % dims.Count]).ToList();
        float wid = use.Max(d => Mathf.Max(d.w, d.h)), hUp = use.Max(d => d.h), len = use.Max(d => d.len);
        Vector3 Ax(int i) { var v = Vector3.zero; v[i] = 1f; return v; }
        float W = Across * wid + (Across - 1) * Gap, D = len, H = Rows * hUp + 0.01f;
        log.Add($"rounds: boxes up to {wid:F2} wide x {hUp:F2} high x {len:F2} long; stack {W:F2} x {D:F2} x {H:F2} m from {dims.Count} sets");

        // the room: deck top, the shed's yaw, the walls by rays from the deck's middle
        Physics.SyncTransforms();
        var dr = deck.GetComponentsInChildren<Renderer>(true); var db = dr[0].bounds; foreach (var r in dr) db.Encapsulate(r.bounds);
        float floorY = db.max.y;
        var q = Quaternion.Euler(0f, shed.eulerAngles.y, 0f);
        var c0 = new Vector3(db.center.x, floorY, db.center.z);
        var deckCols = new HashSet<Collider>(deck.GetComponentsInChildren<Collider>(true));
        float Wall(Vector3 dir)
        {
            float best = 6f;
            foreach (float hgt in new[] { 0.3f, 0.7f })
                foreach (var h in Physics.RaycastAll(c0 + Vector3.up * hgt, dir, 6f, ~(1 << R9Place.PickupLayer), QueryTriggerInteraction.Ignore))
                    if (!deckCols.Contains(h.collider) && !(h.collider is TerrainCollider) && !UnderFurnishings(h.collider.transform) && !UnderSupply(h.collider.transform)) best = Mathf.Min(best, h.distance);
            return best;
        }
        float xp = Wall(q * Vector3.right), xn = Wall(q * Vector3.left), zp = Wall(q * Vector3.forward), zn = Wall(q * Vector3.back);
        log.Add($"room: floor y {floorY:F2}, walls +x {xp:F2} -x {xn:F2} +z {zp:F2} -z {zn:F2} m from the deck's middle");

        // what to keep clear of
        var spots = new List<Vector3>();
        foreach (var sp in Object.FindObjectsOfType<ShackSpawner>(true))
        {
            R9Place.Pull(sp);
            if (sp.spots == null) continue;
            for (int i = 0; i < sp.spots.Length; i++)
            {
                var s = sp.spots[i]; if (s == null) continue;
                if (Vector3.Distance(s.position, c0) > 8f) continue;
                spots.Add(s.position);
                // the four spawn places either side of the spot
                if (sp.spread != null && i < sp.spread.Length) for (int k = 0; k < 4; k++) spots.Add(s.position + s.rotation * (sp.spread[i] * (k - 1.5f)));
            }
        }
        foreach (var holderName in new[] { "Supply/CampKit/KitSpots", "Supply/CampKit/OneBoardSpots", "Supply/Spots" })
        {
            var t = shed.Find(holderName); if (t != null) foreach (Transform s in t) spots.Add(s.position);
        }
        var board = shed.Find("Supply/Board");
        Bounds boardB = default; bool hasBoard = board != null && R9Place.RBounds(board, out boardB);
        Vector3 doorP = door != null ? door.position : c0 + q * Vector3.forward * 99f;

        // the four corners, the stack along either wall
        var tries = new List<(float score, Vector3 centre, Quaternion rot, string name)>();
        var why = new List<string>();
        foreach (float inset in new[] { Inset, Inset + 0.08f })
        foreach (int sx in new[] { 1, -1 })
            foreach (int sz in new[] { 1, -1 })
                foreach (bool alongX in new[] { true, false })
                {
                    float ex = alongX ? W : D, ez = alongX ? D : W;      // the stack's size in the shed's x / z
                    float wx = sx > 0 ? xp : xn, wz = sz > 0 ? zp : zn;
                    var local = new Vector3(sx * (wx - inset - ex / 2f), 0f, sz * (wz - inset - ez / 2f));
                    var centre = c0 + q * local;
                    string name = $"corner {(sx > 0 ? "+x" : "-x")}{(sz > 0 ? "+z" : "-z")} along {(alongX ? "x" : "z")} inset {inset:F2}";
                    var half = new Vector3(ex / 2f, H / 2f, ez / 2f);
                    var hits = Physics.OverlapBox(centre + Vector3.up * (H / 2f + 0.02f), half - new Vector3(0.01f, 0.01f, 0.01f), q, ~0, QueryTriggerInteraction.Ignore)
                        .Where(h => !deckCols.Contains(h) && !(h is TerrainCollider)).ToList();
                    if (hits.Count > 0) { why.Add(name + ": " + string.Join("/", hits.Select(h => h.name).Distinct().Take(3))); continue; }
                    // 2D distance from a point to the stack's footprint
                    float Dist(Vector3 p) { var l = Quaternion.Inverse(q) * (p - centre); float dx = Mathf.Max(0f, Mathf.Abs(l.x) - ex / 2f), dz = Mathf.Max(0f, Mathf.Abs(l.z) - ez / 2f); return Mathf.Sqrt(dx * dx + dz * dz); }
                    float spotD = spots.Count > 0 ? spots.Min(Dist) : 9f;
                    if (spotD < 0.18f) {   // (r31: 0.35 left no corner free once the kit moved onto the floor)
                     why.Add($"{name}: {spotD:F2} m from a spawn spot"); continue; }
                    if (hasBoard)
                    {
                        var bp = boardB.ClosestPoint(new Vector3(centre.x, boardB.center.y, centre.z));
                        if (Dist(new Vector3(bp.x, centre.y, bp.z)) < 0.35f) { why.Add(name + ": under the board"); continue; }
                    }
                    float doorD = Dist(doorP);
                    if (doorD < 1.0f) { why.Add($"{name}: {doorD:F2} m from the door"); continue; }
                    var rot = q * Quaternion.LookRotation(alongX ? Vector3.forward : Vector3.right, Vector3.up);   // the stack's local x along the wall
                    tries.Add((doorD + Mathf.Min(spotD, 1.5f) * 0.5f - inset, centre, rot, name));
                }
        if (tries.Count == 0) { log.Add("WARNING no corner has room for the stack: " + string.Join("; ", why)); return; }
        var pick = tries.OrderByDescending(t => t.score).First();
        log.Add($"stack at {pick.name} ({pick.centre:F2}); " + (why.Count > 0 ? "turned down: " + string.Join("; ", why) : "every corner had room"));

        // the rounds: grain across the stack (ends out from the wall), each upper one straight on the one under it
        var along = pick.rot * Vector3.right; var across = pick.rot * Vector3.forward;
        int n = 0; var colTop = new float[Across];
        for (int row = 0; row < Rows; row++)
            for (int i = 0; i < Across; i++)
            {
                var d = use[n];
                var map = R9Place.Clone(new[] { d.set.gameObject }, holder, new[] { $"FirewoodSet_shack_{n}" }, out var made);
                var cr = (WoodPiece)map[d.round];
                var rotRound = Quaternion.LookRotation(across, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(Ax(d.la), Ax(d.ua)));
                float y0 = row == 0 ? 0.003f : colTop[i] + 0.002f;
                var target = pick.centre + along * ((i - (Across - 1) / 2f) * (wid + Gap)) + Vector3.up * (y0 + d.h / 2f);
                colTop[i] = y0 + d.h;
                // the whole set (the round and its hidden pieces) turned and moved so the round's box centre lands on the target
                var oldRot = cr.transform.rotation; var oldBox = cr.transform.TransformPoint(d.box.center);
                var delta = rotRound * Quaternion.Inverse(oldRot);
                foreach (var w in made[0].GetComponentsInChildren<WoodPiece>(true))
                {
                    var t = w.transform;
                    t.SetPositionAndRotation(target + delta * (t.position - oldBox), delta * t.rotation);
                    var rb = t.GetComponent<Rigidbody>(); if (rb != null) { rb.position = t.position; rb.rotation = t.rotation; }
                    EditorUtility.SetDirty(t);
                }
                n++;
            }
        log.Add($"{n} firewood sets copied into {R9Place.PathOf(holder)} ({Rows} rows of {Across})");
    }

    static bool UnderFurnishings(Transform t) { for (var p = t; p != null; p = p.parent) if (p.name == "R6Furnishings") return true; return false; }
    static bool UnderSupply(Transform t) { for (var p = t; p != null; p = p.parent) if (p.name == "Supply") return true; return false; }
}
