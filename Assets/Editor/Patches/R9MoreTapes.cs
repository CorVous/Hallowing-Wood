using System.Collections.Generic;
using System.IO;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Two more cassette tapes (Cor 12-04: "find some music of the kind that I've already asked you in the past ... have two more,
// one cassette for each cabin"): tape 25 "Let Me Call You Sweetheart" (Columbia Quartette, 1911) and tape 26 "My Wild Irish
// Rose" (Harry Macdonough & Haydn Quartet, 1909), public-domain Library of Congress National Jukebox recordings
// (Assets/Cassettes/Tools~/tapes.csv; R8Cassettes.Tapes[24], [25]). Edits the open scene (Assets/Campsite/TestForestVRC.unity)
// in place; idempotent; does not save. R8Cassettes is NOT re-run: its helpers (PrepareTapes / BuildTape / CreditsInPlace)
// make each tape exactly as it makes the others.
//  Shack    a VRCObjectPool each, BuildingsKit/Woodshed/Supply/Tapes/Tape_25 and Tape_26, one original each (Tape_NN_0, parked
//           at y -50 like the others; R9PoolCounts' "Tape_" prefix makes them 20 each when it is run next), appended to the
//           shack's ShackSpawner (pools, spots, spread copied from Tape_24's entry, counts). Their spots spot_tape_25 / _26 go
//           on the tape shelf (Supply/Tapes/Shelf) after spot_tape_24; the shelf's spots are spaced evenly again over the same
//           length so all 24 fit.
//  Board    a row each on the one supply board (Supply/Board, list content "Item_Tape_25" / "Item_Tape_26", laid out as
//           R9OneBoard's tape rows: title, label strip, performer and year, "n left", Take), then R9TentPicker.Apply() re-lays
//           the list so they sit at the end of the "Music" group.
//  Cabins   one loose copy each: 25 in BuildingsKit/TrailCaretaker_1, 26 in BuildingsKit/TrailMossHut_1 (<hut>/R31Tape/Cassette),
//           lying label up on the table top (else a bookshelf shelf within reach), at a spot found by rays against the piece's
//           own collider: level under all four corners, clear of every collider and every small colliderless prop, its top
//           edge away from the door; kinematic and held there by DigLoot until first picked up and dropped (as the dig boxes'
//           tapes), HeldGhost, on PickupGroundWatch's list.
//  Hub      CassetteHub.tapes gets the four new tapes appended (id = index; tapes already listed keep their index).
//  Credits  the credits board's music paragraph is rewritten from R8Cassettes.Tapes (now all 26).
// Every step goes to the log file given to Apply(logPath).
public static class R9MoreTapes
{
    public const string DefaultLog = "D:/VRChat Worlds/Campsite/mech/r31tapes/R9MoreTapes_log.txt";
    const int PickupLayer = 13;
    const float TX = 0.05025f, TY = 0.00355f, TZ = 0.03236f;   // the tape's half sizes (R8Cassettes)
    // the new songs (index into R8Cassettes.Tapes) and the cabin each one goes in
    static readonly (int song, string hut)[] New = { (24, "TrailCaretaker_1"), (25, "OldHut") };   // r31: 26 moved to the old hut (R9TapeToOldHut)
    static List<string> log;

    [MenuItem("Campsite/Patches/R9MoreTapes (tapes 25 and 26, one in each trail cabin)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply() { return Apply(DefaultLog); }

    public static string Apply(string logPath)
    {
        log = new List<string>();
        var scene = EditorSceneManager.GetActiveScene();
        if (R8Cassettes.Tapes.Length < 26) return Finish("[R9MoreTapes] R8Cassettes.Tapes has no tapes 25 and 26 (stage the updated R8Cassettes.cs): nothing done", logPath);
        R8Cassettes.TakeLog();   // drop anything an earlier R8Cassettes run in this session left in its log
        bool ready = R8Cassettes.PrepareTapes();
        log.AddRange(R8Cassettes.TakeLog().Select(s => "R8Cassettes: " + s));
        if (!ready) return Finish("[R9MoreTapes] " + string.Join("\n  ", log) + "\n  NOT READY: compile U# if program assets were just made, then run again", logPath);
        var hub = Object.FindObjectsOfType<CassetteHub>(true).FirstOrDefault();
        if (hub == null) return Finish("[R9MoreTapes] no CassetteHub in the open scene (R8Cassettes first): nothing done", logPath);
        Physics.SyncTransforms();

        var made = new List<CassetteTape>();
        Try("shack", () => { Shack(hub, made); return 0; });
        foreach (var (song, hut) in New)
            Try("cabin " + hut, () => { var t = Cabin(hut, song, hub); if (t != null) made.Add(t); return 0; });
        Try("hub", () => { Hub(hub, made); return 0; });
        Try("ghosts", () => { Ghosts(made); return 0; });
        Try("credits", () => { R8Cassettes.CreditsInPlace(); log.AddRange(R8Cassettes.TakeLog().Select(s => "R8Cassettes: " + s)); return 0; });

        EditorSceneManager.MarkSceneDirty(scene);
        return Finish("[R9MoreTapes] " + string.Join("\n  ", log), logPath);
    }

    static string Finish(string s, string logPath)
    {
        Debug.Log(s);
        try { if (!string.IsNullOrEmpty(logPath)) { Directory.CreateDirectory(Path.GetDirectoryName(logPath)); File.WriteAllText(logPath, s.Replace("\n  ", "\n") + "\n"); } }
        catch (System.Exception e) { Debug.LogWarning("[R9MoreTapes] log file: " + e.Message); }
        return s;
    }

    static T Try<T>(string what, System.Func<T> f)
    {
        try { return f(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); return default; }
    }

    static void Pull(UdonSharpBehaviour b) { if (b != null) UdonSharpEditorUtility.CopyUdonToProxy(b); }
    static void Push(UdonSharpBehaviour b) { if (b == null) return; UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b); }
    static string PathOf(Transform t) { var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }
    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    // a tape on `g`, as R8Cassettes makes them (its current Udon values pulled first, so nothing it does not set goes stale)
    static CassetteTape Tape(GameObject g, int song, CassetteHub hub, bool waits)
    {
        var ex = g.GetComponent<CassetteTape>(); if (ex != null) Pull(ex);
        return R8Cassettes.BuildTape(g, song, hub, waits);
    }

    static void Loot(GameObject g, float reach)
    {
        var loot = g.GetComponent<DigLoot>(); if (loot == null) loot = g.AddUdonSharpComponent<DigLoot>(); else Pull(loot);
        loot.home = g.transform.position; loot.homeReach = reach;
        Push(loot);
    }

    // ================================================================================================================ shack
    static void Shack(CassetteHub hub, List<CassetteTape> made)
    {
        var supply = GameObject.Find("BuildingsKit/Woodshed/Supply")?.transform;
        if (supply == null) { log.Add("shack: no BuildingsKit/Woodshed/Supply: no pools, no rows"); return; }
        var spawner = supply.Find("Spawner")?.GetComponent<ShackSpawner>();
        var root = supply.Find("Tapes"); var shelf = root != null ? root.Find("Shelf") : null;
        if (spawner == null || root == null || shelf == null) { log.Add("shack: no Supply/Spawner, Supply/Tapes or its Shelf: no pools, no rows"); return; }
        Pull(spawner);

        // ---- pools: one original each -----------------------------------------------------------------------------------
        var pools = new List<VRCObjectPool>();
        for (int j = 0; j < New.Length; j++)
        {
            int i = New[j].song; var t = R8Cassettes.Tapes[i];
            string pn = "Tape_" + t.n;
            var pt = root.Find(pn); if (pt == null) { pt = new GameObject(pn).transform; pt.SetParent(root, false); log.Add("shack: made pool " + pn); }
            pt.localPosition = Vector3.zero;
            var pool = R6Ens.Get<VRCObjectPool>(pt.gameObject);
            string gn = pn + "_0";
            var gt = pt.Find(gn); GameObject g;
            if (gt != null) g = gt.gameObject; else { g = new GameObject(gn); g.transform.SetParent(pt, false); }
            made.Add(Tape(g, i, hub, false));
            g.transform.SetPositionAndRotation(new Vector3(pt.position.x + (22 + j) * 0.15f, -50f, pt.position.z), Quaternion.identity);   // parked until spawned (after R8's 22)
            var list = (pool.Pool ?? new GameObject[0]).Where(x => x != null).ToList();
            if (!list.Contains(g)) list.Insert(0, g);
            pool.Pool = list.ToArray(); EditorUtility.SetDirty(pool);
            pools.Add(pool);
            log.Add($"shack: pool {pn} \"{t.title}\": {pool.Pool.Length} item(s) (R9PoolCounts makes it 20)");
        }

        // ---- spots on the tape shelf: spot_tape_25 / _26 after _24, all spaced evenly over the shelf's length -------------
        var spots = shelf.Cast<Transform>().Where(s => s.name.StartsWith("spot_tape_")).ToList();
        int Num(Transform s) { int.TryParse(s.name.Substring("spot_tape_".Length), out int v); return v; }
        var olds = spots.Where(s => New.All(nw => R8Cassettes.Tapes[nw.song].n != s.name.Substring("spot_tape_".Length))).OrderBy(Num).ToList();
        var newSpots = new List<Transform>();
        if (olds.Count < 2) { log.Add("shack: WARNING fewer than two tape spots on the shelf: new spots at the shelf's middle"); }
        foreach (var (song, _) in New)
        {
            string sn = "spot_tape_" + R8Cassettes.Tapes[song].n;
            var s = shelf.Find(sn); if (s == null) { s = new GameObject(sn).transform; s.SetParent(shelf, true); }
            newSpots.Add(s);
        }
        var all = olds.Concat(newSpots).ToList();
        if (olds.Count >= 2)
        {
            // the old row's line: its first and last spot are a pitch apart from the next, half a pitch in from the row's ends
            Vector3 p0 = olds[0].position, p1 = olds[olds.Count - 1].position;
            float L = (p1 - p0).magnitude * olds.Count / (olds.Count - 1);
            var dir = (p1 - p0).normalized; var start = (p0 + p1) / 2 - dir * L / 2;
            float pitch = L / all.Count;
            var rot = olds[olds.Count - 1].rotation;
            for (int k = 0; k < all.Count; k++)
            {
                var p = start + dir * pitch * (k + 0.5f);
                if (k < olds.Count) p.y = all[k].position.y; else p.y = p1.y;
                all[k].SetPositionAndRotation(p, k < olds.Count ? all[k].rotation : rot);
                EditorUtility.SetDirty(all[k]);
            }
            log.Add($"shack: tape shelf {all.Count} spots over {L:F2} m (pitch {pitch * 1000:F0} mm, was {L / olds.Count * 1000:F0} mm)");
        }
        else foreach (var s in newSpots) s.SetPositionAndRotation(shelf.position + Vector3.up * 0.05f, shelf.rotation);

        // ---- the spawner -------------------------------------------------------------------------------------------------
        var sp = (spawner.pools ?? new VRCObjectPool[0]).ToList();
        int n0 = sp.Count;
        var spotL = Pad(spawner.spots, n0); var spreadL = Pad(spawner.spread, n0); var countL = Pad(spawner.counts, n0);
        int refIdx = sp.FindIndex(p => p != null && p.name == "Tape_24");
        var spread = refIdx >= 0 ? spreadL[refIdx] : Vector3.zero;
        var idx = new int[New.Length];
        for (int j = 0; j < New.Length; j++)
        {
            int at = sp.IndexOf(pools[j]);
            if (at < 0) { sp.Add(pools[j]); spotL.Add(newSpots[j]); spreadL.Add(spread); countL.Add(null); at = sp.Count - 1; }
            else { spotL[at] = newSpots[j]; spreadL[at] = spread; }
            idx[j] = at;
        }
        spawner.pools = sp.ToArray(); spawner.spots = spotL.ToArray(); spawner.spread = spreadL.ToArray(); spawner.counts = countL.ToArray();
        Push(spawner);
        log.Add($"shack: spawner {n0} -> {sp.Count} pools (tapes 25, 26 at {string.Join(", ", idx)}; spread as Tape_24's {spread})");

        // ---- the board rows ----------------------------------------------------------------------------------------------
        Rows(supply, spawner, idx);
    }

    static List<T> Pad<T>(T[] a, int n) { var l = (a ?? new T[0]).ToList(); while (l.Count < n) l.Add(default); if (l.Count > n) l = l.Take(n).ToList(); return l; }

    // a row per new tape on the one board (R9OneBoard's tape row), then R9TentPicker's grouped layout
    static void Rows(Transform supply, ShackSpawner spawner, int[] idx)
    {
        var board = supply.Find("Board");
        var content = board != null ? board.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(t => t.name == "content") : null;
        if (content == null) { log.Add("board: WARNING no Supply/Board list content: no rows (R9OneBoard first)"); return; }
        var like = content.Cast<Transform>().Select(t => (RectTransform)t).FirstOrDefault(t => t.name.StartsWith("Item_Tape_"))
                   ?? content.Cast<Transform>().Select(t => (RectTransform)t).FirstOrDefault(t => t.name.StartsWith("Item_"));
        float colW = like != null ? like.sizeDelta.x : 560f, rowH = like != null ? like.sizeDelta.y : 78f;
        Pull(spawner);
        var counts = Pad(spawner.counts, spawner.pools.Length);
        for (int j = 0; j < New.Length; j++)
        {
            var t = R8Cassettes.Tapes[New[j].song];
            string rn = "Item_Tape_" + t.n;
            var old = content.Find(rn); if (old != null) Object.DestroyImmediate(old.gameObject);
            var b = CampUI.RowButton(content, rn, 0, 0, colW, rowH, CampUI.Row, CampUI.RowHover, CampUI.RowPress, 14);
            const float lx = 20; float textW = colW - lx - 236;
            var l = CampUI.Label(b.transform, "label", lx, 6, textW, 38, t.title, 25, CampUI.Ink, true);
            l.verticalOverflow = VerticalWrapMode.Truncate; l.resizeTextForBestFit = true; l.resizeTextMinSize = 15; l.resizeTextMaxSize = 25;
            var strip = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Cassettes/Labels/tape_strip_" + t.n + ".png");
            float sx = lx;
            if (strip != null) { var pic = CampUI.Box(b.transform, "strip", lx, 50, 120, 17).gameObject.AddComponent<RawImage>(); pic.texture = strip; pic.raycastTarget = false; sx = lx + 130; }
            else log.Add("board: WARNING no label strip for tape " + t.n);
            var s = CampUI.Label(b.transform, "sub", sx, 44, textW - (sx - lx), 28, t.shortPerformer + ", " + t.year, 17, CampUI.Muted, false);
            s.verticalOverflow = VerticalWrapMode.Truncate; s.resizeTextForBestFit = true; s.resizeTextMinSize = 12; s.resizeTextMaxSize = 17;
            counts[idx[j]] = CampUI.Label(b.transform, "count", colW - 224, 0, 112, rowH, "", 18, CampUI.Muted, false, TextAnchor.MiddleRight);
            var go = CampUI.Rounded(b.transform, "go", colW - 100, (rowH - 44) / 2, 88, 44, CampUI.Go, 22).transform;
            CampUI.Label(go, "text", 0, 0, 88, 44, "Take", 20, Color.white, true, TextAnchor.MiddleCenter);
            var sb = b.gameObject.AddUdonSharpComponent<ShackButton>();
            sb.spawner = spawner; sb.index = idx[j];
            UdonSharpEditorUtility.CopyProxyToUdon(sb);
            UnityEventTools.AddStringPersistentListener(b.onClick, UdonSharpEditorUtility.GetBackingUdonBehaviour(sb).SendCustomEvent, "_Click");
            foreach (var rr in b.GetComponentsInChildren<Renderer>(true)) rr.shadowCastingMode = ShadowCastingMode.Off;
            // far below every row for now: R9TentPicker keeps each group's rows in their order, so these come last in "Music"
            ((RectTransform)b.transform).anchoredPosition = new Vector2(0, -100000f - j * 100f);
            EditorUtility.SetDirty(b.gameObject);
        }
        spawner.counts = counts.ToArray(); Push(spawner);
        log.Add($"board: rows Item_Tape_25, Item_Tape_26 ({colW:F0} x {rowH:F0}), buttons -> spawner {string.Join(", ", idx)}");
        var tp = R9TentPicker.Apply();
        log.Add("R9TentPicker: " + tp.Replace("\n  ", "; "));
    }

    // ================================================================================================================ cabins
    class Cand { public Vector3 p; public Quaternion r; public float score; public string where; }

    static CassetteTape Cabin(string hutName, int song, CassetteHub hub)
    {
        var hut = GameObject.Find("BuildingsKit/" + hutName)?.transform;
        var furn = hut != null ? hut.Find("R6Furnishings") : null;
        if (furn == null) { log.Add($"{hutName}: WARNING no BuildingsKit/{hutName}/R6Furnishings: no tape"); return null; }
        var holder = hut.Find("R31Tape"); if (holder == null) { holder = new GameObject("R31Tape").transform; holder.SetParent(hut, false); }
        var gt = holder.Find("Cassette"); GameObject g;
        if (gt != null) g = gt.gameObject; else { g = new GameObject("Cassette"); g.transform.SetParent(holder, false); }
        g.SetActive(false);   // out of the way of its own search
        Physics.SyncTransforms();

        var rs = furn.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer)).ToList();
        float floorY = rs.Count > 0 ? rs.Min(r => r.bounds.min.y) : furn.position.y;
        var door = hut.GetComponentsInChildren<CabinDoor>(true).Select(d => d.transform.position).DefaultIfEmpty(hut.position).First();
        var region = rs.Count > 0 ? rs[0].bounds : new Bounds(furn.position, Vector3.one);
        foreach (var r in rs) region.Encapsulate(r.bounds);
        region.Expand(new Vector3(2f, 6f, 2f));
        // small colliderless props (lanterns, lore, the cabins' stock pieces without colliders): their render boxes are taken
        var smalls = new List<Bounds>();
        foreach (var r in Object.FindObjectsOfType<Renderer>())
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy || !(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
            var b = r.bounds; if (!b.Intersects(region)) continue;
            if (Mathf.Max(b.size.x, b.size.z) > 1.2f || r.GetComponentInParent<Collider>() != null) continue;
            smalls.Add(b);
        }

        var cands = new List<Cand>();
        foreach (var pieceName in new[] { "table", "bookshelf" })
        {
            var piece = furn.Find(pieceName); if (piece == null) continue;
            var col = piece.GetComponent<Collider>(); var mr = piece.GetComponent<MeshRenderer>();
            if (col == null || mr == null) { log.Add($"{hutName}: {pieceName} has no collider or renderer: skipped"); continue; }
            bool shelf = pieceName == "bookshelf"; var bb = mr.bounds;
            const float step = 0.03f;
            for (float x = bb.min.x + 0.02f; x < bb.max.x; x += step)
                for (float z = bb.min.z + 0.02f; z < bb.max.z; z += step)
                {
                    var from = new Vector3(x, bb.max.y + 0.3f, z);
                    for (int lvl = 0; lvl < (shelf ? 10 : 1); lvl++)
                    {
                        if (!col.Raycast(new Ray(from, Vector3.down), out var h, from.y - bb.min.y + 0.1f)) break;
                        from = h.point - Vector3.up * 0.003f;
                        if (h.normal.y < 0.9f) continue;
                        if (!shelf && h.point.y < bb.max.y - 0.06f) continue;                 // the table's top only
                        if (h.point.y > floorY + 1.75f || h.point.y < floorY + 0.25f) continue; // within reach, not the plinth
                        float clear = col.Raycast(new Ray(h.point + Vector3.up * 0.003f, Vector3.up), out var up, 3f) ? up.distance : 3f;
                        if (clear < (shelf ? 0.1f : 0.25f)) continue;                          // room for a hand
                        var away = h.point - door; away.y = 0; if (away.sqrMagnitude < 1e-4f) away = hut.forward;
                        foreach (float turn in new[] { 0f, 90f, 180f, 270f })
                        {
                            var rot = Quaternion.Euler(0, turn, 0) * Quaternion.LookRotation(away.normalized, Vector3.up);   // label up, its top away from the door first
                            if (!Fits(h.point, rot, col, smalls)) continue;
                            // table: near the middle of its top; shelf: near chest height; both: breathing room from neighbours
                            float roomy = Physics.OverlapBox(h.point + Vector3.up * (TY + 0.004f), new Vector3(TX + 0.05f, TY + 0.002f, TZ + 0.05f), rot, ~0, QueryTriggerInteraction.Ignore)
                                .Any(c => c != col) || smalls.Any(q => q.Intersects(new Bounds(h.point + Vector3.up * 0.02f, new Vector3(2 * TX + 0.1f, 0.03f, 2 * TX + 0.1f)))) ? -0.6f : 0f;
                            float score = shelf ? -1f - Mathf.Abs(h.point.y - (floorY + 1.15f)) : 1f - 0.8f * Flat(h.point - bb.center);
                            score += roomy - turn / 900f;
                            cands.Add(new Cand { p = h.point, r = rot, score = score, where = pieceName });
                            break;
                        }
                    }
                }
        }
        g.SetActive(true);
        Cand best = cands.OrderByDescending(c => c.score).FirstOrDefault();
        var tape = Tape(g, song, hub, true);
        if (best == null)
        {
            var tb = furn.Find("table")?.GetComponent<Renderer>();
            var c = tb != null ? new Vector3(tb.bounds.center.x, tb.bounds.max.y, tb.bounds.center.z) : furn.position;
            log.Add($"{hutName}: WARNING no clear level spot on its table or shelves: tape at the table's middle top {c}");
            best = new Cand { p = c, r = Quaternion.identity, where = "table middle (fallback)" };
        }
        g.transform.SetPositionAndRotation(best.p + Vector3.up * (TY + 0.0015f), best.r);
        Physics.SyncTransforms();
        Loot(g, 0.06f);
        EditorUtility.SetDirty(g);
        var t = R8Cassettes.Tapes[song];
        log.Add($"{hutName}: \"{t.title}\" on the {best.where} at {g.transform.position:F3} ({cands.Count} candidate spots; floor {floorY:F2}, {g.transform.position.y - floorY:F2} m up), {PathOf(g.transform)}");
        return tape;
    }

    // the tape lying flat at `p` (on the surface) turned `rot`: every corner and the middle on `col`, level, and its box
    // clear of every collider and small prop
    static bool Fits(Vector3 p, Quaternion rot, Collider col, List<Bounds> smalls)
    {
        foreach (var d in new[] { Vector2.zero, new Vector2(-1, -1), new Vector2(1, -1), new Vector2(-1, 1), new Vector2(1, 1) })
        {
            var q = p + rot * new Vector3(d.x * (TX + 0.01f), 0, d.y * (TZ + 0.01f));
            if (!col.Raycast(new Ray(q + Vector3.up * 0.04f, Vector3.down), out var hh, 0.08f)) return false;
            if (hh.normal.y < 0.85f || Mathf.Abs(hh.point.y - p.y) > 0.006f) return false;
        }
        var c = p + Vector3.up * (TY + 0.004f);
        var ext = new Vector3(TX + 0.008f, TY + 0.002f, TZ + 0.008f);
        if (Physics.OverlapBox(c, ext, rot, ~0, QueryTriggerInteraction.Ignore).Any(o => o != col)) return false;
        // the turned box's world-aligned bounds, a little bigger (and taller: nothing hanging just over it)
        Vector3 ax = rot * Vector3.right, ay = rot * Vector3.up, az = rot * Vector3.forward;
        var we = new Vector3(Mathf.Abs(ax.x) * ext.x + Mathf.Abs(ay.x) * ext.y + Mathf.Abs(az.x) * ext.z,
                             Mathf.Abs(ax.y) * ext.x + Mathf.Abs(ay.y) * ext.y + Mathf.Abs(az.y) * ext.z,
                             Mathf.Abs(ax.z) * ext.x + Mathf.Abs(ay.z) * ext.y + Mathf.Abs(az.z) * ext.z);
        var box = new Bounds(c, we * 2f);
        box.Expand(new Vector3(0.02f, 0.06f, 0.02f));
        if (smalls.Any(q => q.Intersects(box))) return false;
        return true;
    }

    // ================================================================================================================ hub
    static void Hub(CassetteHub hub, List<CassetteTape> made)
    {
        Pull(hub);
        var list = (hub.tapes ?? new CassetteTape[0]).ToList(); int before = list.Count;
        foreach (var t in made) if (t != null && !list.Contains(t)) list.Add(t);
        hub.tapes = list.ToArray(); Push(hub);
        foreach (var t in made)
        {
            if (t == null) continue;
            int id = list.IndexOf(t);
            Pull(t); t.id = id; t.hub = hub; Push(t);
        }
        log.Add($"hub: tapes {before} -> {list.Count}; ids " + string.Join(", ", made.Where(t => t != null).Select(t => PathOf(t.transform) + "=" + list.IndexOf(t))));
    }

    // HeldGhost on each new tape (solid while not held, lifted out of the ground on drop), all on the ground watch list
    static void Ghosts(List<CassetteTape> made)
    {
        var watchGo = GameObject.Find("PickupGroundWatch");
        var watch = watchGo != null ? watchGo.GetComponent<HeldGhost>() : null;
        if (watch == null) { log.Add("WARNING no PickupGroundWatch: new tapes have no HeldGhost"); return; }
        Pull(watch);
        var list = (watch.all ?? new HeldGhost[0]).Where(x => x != null).ToList(); int before = list.Count, added = 0;
        foreach (var t in made)
        {
            if (t == null) continue; var g = t.gameObject;
            var hg = g.GetComponent<HeldGhost>();
            if (hg == null) { hg = g.AddUdonSharpComponent<HeldGhost>(); added++; } else Pull(hg);
            hg.solid = g.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger).ToArray();
            hg.terrain = watch.terrain; hg.terrainMask = watch.terrainMask; hg.groundMask = watch.groundMask;
            Push(hg);
            if (!list.Contains(hg)) list.Add(hg);
        }
        if (list.Count != before) { watch.all = list.ToArray(); Push(watch); }
        log.Add($"HeldGhost: {added} added, ground watch list {before} -> {list.Count}");
    }
}
