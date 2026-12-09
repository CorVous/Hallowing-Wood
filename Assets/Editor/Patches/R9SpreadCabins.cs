using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// Round 34 (Cor's VR test 12-04): "these cabins need to be spread out much more across the map ... four of these cabins
// that are not related to anything else on the map ... so people can discover them around the map ... with a teleport
// to each". The two boarded supply cabins (BuildingsKit/TrailCaretaker_1 "Trail cabin" and BuildingsKit/OldHut "Old
// hut", 34 m apart on the west trail) move far apart, and two full copies of them join them, one in each quarter of the
// forest, off the trails, on level ground, far from the camp, the lake, the pier, the bus and every other building:
//   OldHut            north-west  (-199, 173)   spot "Old hut"      (moved)
//   TrailCaretaker_1  south       ( -28,-134)   spot "Trail cabin"  (moved; the spot stood 4 m from its door, it goes along)
//   TrailCaretaker_2  north-east  ( 141, 199)   spot "North cabin"  (copy of TrailCaretaker_1; R9TeleportMap makes the spot)
//   OldHut_2          south-east  ( 202,-202)   spot "Fog hut"      (copy of OldHut, in the east fog; R9TeleportMap)
// Sites: flattest 11 x 11 m windows (0.07-0.16 m of relief) from a 1 m terrain sample, away from the trails (> ~25 m),
// the river, the lake (LakeE > 2.3), everything built, inside the wrap (|x|, |z| <= 202), 230-400 m from each other.
// What belongs to a cabin moves with it as one rigid piece (turned so its door faces the camp): the hut (shell, door,
// boards, base, furniture, supplies, tape, axe, trash can), its firewood (Woodcutting/Firewood/<hut>Wood), its hung bucket
// (LoreKit/CabinBuckets/CabinBucket_<hut>, the post Post_<hut>) and bucket dig site (LoreKit/DigSites/Dig_CabinBucket_<hut>),
// and its teleport spot when that stands by the door. World-space data goes along: DigLoot.home, CabinLock.dropPos. The
// dig site, the post and the spot keep their height over the ground (the rest rides with the floor).
// Copies: R9Place.Clone (every reference inside the cabin group points at the copies) + R9Place.Register (FireManager's
// fuel arrays, LitterManager.bags, CookKitchen vessels/foods, FireShovel.sites, TentManager hammer arrays, the ground
// watch...), the copied tapes appended to CassetteHub.tapes with their new id, the copies' sounds on the volume board
// (CampVolume.sources / pushTo, same row as their originals). Synced objects get network IDs at the next build / Nid run.
// Seat: the whole cabin is raised or lowered so its floor (the trail cabin's deck top, the old hut's model floor) is
// 5 cm over the highest ground inside its walls; then R9BoardedCabins.Rebase rebuilds its plank skirt, footing and door
// steps for the new ground (lift 0 when seated right).
// Clearing: trees (Forest) with a trunk within 3 m of the cabin's footprint, forest-floor clumps, tall ground cover and
// carpet patches on it (+0.6 m), the terrain's grass/detail cells on it (+0.8 m); anything else on it is only reported.
// Litter pieces that lay on an old cabin's floor are set down on the ground where they were.
// Idempotent: a cabin already at its site is not moved again, a copy that exists is not made again; clearing and
// Rebase find nothing more to do. Does not save. Log: DefaultLog.
public static class R9SpreadCabins
{
    public const string DefaultLog = "D:/VRChat Worlds/Campsite/mech/r34cabins/R9SpreadCabins_log.txt";
    static readonly (string hut, string from, string model, string spot, float x, float z)[] Cabins = {
        ("OldHut", null, "22_abandoned_hut", "Old hut", -199f, 173f),
        ("TrailCaretaker_1", null, "36_caretaker_shack", "Trail cabin", -28f, -134f),
        ("TrailCaretaker_2", "TrailCaretaker_1", "36_caretaker_shack", "North cabin", 141f, 199f),
        ("OldHut_2", "OldHut", "22_abandoned_hut", "Fog hut", 202f, -202f) };
    static readonly Vector2 FaceToward = new Vector2(-84f, -7f);   // the camp: every door faces it
    const float FloorOver = 0.05f, TreeMargin = 3f, FloorMargin = 0.6f, DetailMargin = 0.8f;
    static readonly string[] FloorRoots = { "ForestFloor", "GroundCoverTall", "CarpetPatches" };
    static List<string> log;

    [MenuItem("Campsite/Patches/R9SpreadCabins (r34: four boarded cabins spread over the forest)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply() { return Apply(DefaultLog); }

    public static string Apply(string logPath)
    {
        log = new List<string>();
        R9Place.Begin();
        var kit = R9Place.Root("BuildingsKit");
        if (kit == null) return Finish("[R9SpreadCabins] no BuildingsKit: nothing done", logPath);
        if (R9Place.Terr() == null) return Finish("[R9SpreadCabins] no terrain: nothing done", logPath);
        bool back = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        try
        {
            // the old floors' footprints (for the litter left on them), before anything moves
            var oldRects = new List<(Transform hut, Rect r, Matrix4x4 w2l, float floor)>();
            foreach (var c in Cabins.Where(x => x.from == null))
            {
                var h = kit.transform.Find(c.hut); if (h == null) continue;
                var m = h.Find(c.model); if (m == null) continue;
                oldRects.Add((h, LocalRect(h, m), h.worldToLocalMatrix, FloorNow(h, m)));
            }

            // ---- copies (made where their original stands now, then moved like the others)
            var fresh = new List<(string hut, Dictionary<Object, Object> map)>();
            foreach (var c in Cabins.Where(x => x.from != null))
                Try("copy " + c.hut, () => { var map = Copy(kit.transform, c.hut, c.from); if (map != null) fresh.Add((c.hut, map)); });
            if (fresh.Count > 0)
            {
                Try("registration", R9Place.Register);
                foreach (var l in R9Place.log) log.Add("R9Place: " + l);
                Try("tapes", () => Tapes(fresh.Select(f => kit.transform.Find(f.hut)).Where(t => t != null).ToList()));
                Try("volume board", () => Volume(fresh.Select(f => f.map).ToList()));
            }

            // ---- move each to its site, seated on the ground
            Physics.SyncTransforms();
            foreach (var c in Cabins) Try("move " + c.hut, () => Move(kit.transform, c.hut, c.model, c.spot, new Vector2(c.x, c.z), c.from == null));
            Physics.SyncTransforms();
            Try("old floors' litter", () => Litter(oldRects));

            // ---- clear the ground under each, then its skirt and steps for the new ground
            foreach (var c in Cabins) Try("clear " + c.hut, () => Clear(kit.transform, c.hut, c.model));
            Physics.SyncTransforms();
            foreach (var c in Cabins) Try("rebase " + c.hut, () => log.Add(R9BoardedCabins.Rebase(c.hut)));
            Physics.SyncTransforms();
            Try("check", () => Check(kit.transform));
        }
        finally { Physics.queriesHitBackfaces = back; }
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(kit.scene);
        return Finish("[R9SpreadCabins] " + string.Join("\n  ", log), logPath);
    }

    static string Finish(string s, string logPath)
    {
        Debug.Log(s);
        if (!string.IsNullOrEmpty(logPath))
        {
            try
            {
                var dir = System.IO.Path.GetDirectoryName(logPath);
                if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllText(logPath, s.Replace("\n", System.Environment.NewLine));
            }
            catch (System.Exception e) { Debug.LogWarning("[R9SpreadCabins] log file: " + e.Message); }
        }
        return s;
    }

    static void Try(string what, System.Action a)
    {
        try { a(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); }
    }

    // ================================================================================================== what belongs to a hut
    static Transform Spot(string name) => R9Place.Find("LightsKit/TeleportSpots/" + name);

    // (root, keeps its height over the ground)
    static List<(Transform t, bool ground)> Belongings(Transform kit, string hn, bool withPost)
    {
        var l = new List<(Transform, bool)>();
        var hut = kit.Find(hn); if (hut == null) return l;
        l.Add((hut, false));
        var wood = R9Place.Find("Woodcutting/Firewood/" + hn + "Wood"); if (wood != null) l.Add((wood, false));
        var bucket = R9Place.Find("LoreKit/CabinBuckets/CabinBucket_" + hn); if (bucket != null) l.Add((bucket, false));
        var dig = R9Place.Find("LoreKit/DigSites/Dig_CabinBucket_" + hn); if (dig != null) l.Add((dig, true));
        if (withPost) { var post = R9Place.Find("LoreKit/CabinBuckets/Post_" + hn); if (post != null) l.Add((post, true)); }
        return l;
    }

    // ================================================================================================== copies
    static Dictionary<Object, Object> Copy(Transform kit, string hn, string from)
    {
        if (kit.Find(hn) != null) { log.Add($"{hn}: there already (copy made before): not copied again"); return null; }
        var src = Belongings(kit, from, false);
        if (src.Count == 0) { log.Add($"{hn}: WARNING no {from} to copy"); return null; }
        var srcGos = src.Select(s => s.t.gameObject).ToArray();
        var names = src.Select(s => s.t == kit.Find(from) ? hn : s.t.name.Replace(from, hn)).ToArray();
        var map = R9Place.Clone(srcGos, kit, names, out var made);
        for (int i = 0; i < made.Length; i++)
        {
            if (i > 0) made[i].transform.SetParent(srcGos[i].transform.parent, true);
            made[i].transform.SetSiblingIndex(srcGos[i].transform.GetSiblingIndex() + 1);
            // the cabin's own names inside (Axe_<hut>, TrashCan_<hut>, FirewoodSet_<hut>_k)
            foreach (var t in made[i].GetComponentsInChildren<Transform>(true))
                if (t != made[i].transform && t.name.Contains(from) && !t.name.Contains(hn)) t.name = t.name.Replace(from, hn);
        }
        int beh = made.Sum(m => m.GetComponentsInChildren<UdonSharpBehaviour>(true).Length);
        log.Add($"{hn}: full copy of {from}: {string.Join(", ", made.Select(m => R9Place.PathOf(m.transform)))} ({beh} U# behaviours, references inside re-pointed)");
        return map;
    }

    // a copied tape is a tape of its own: appended to CassetteHub.tapes, its id the new index
    static void Tapes(List<Transform> huts)
    {
        var hub = Object.FindObjectsOfType<CassetteHub>(true).FirstOrDefault(h => h.gameObject.scene.IsValid());
        var tapes = new List<CassetteTape>();
        foreach (var h in huts)
        {
            tapes.AddRange(h.GetComponentsInChildren<CassetteTape>(true));
            var dig = R9Place.Find("LoreKit/DigSites/Dig_CabinBucket_" + h.name);
            if (dig != null) tapes.AddRange(dig.GetComponentsInChildren<CassetteTape>(true));
        }
        if (tapes.Count == 0) { log.Add("tapes: none in the copies"); return; }
        if (hub == null) { log.Add($"tapes: WARNING no CassetteHub: {tapes.Count} copied tapes not registered (they share their originals' ids)"); return; }
        R9Place.Pull(hub);
        var list = (hub.tapes ?? new CassetteTape[0]).ToList(); int before = list.Count;
        foreach (var t in tapes)
        {
            if (list.Contains(t)) continue;
            R9Place.Pull(t);
            int old = t.id; t.id = list.Count; t.hub = hub; list.Add(t); R9Place.Push(t);
            log.Add($"tapes: {R9Place.PathOf(t.transform)} \"{t.title}\" id {old} -> {t.id}");
        }
        hub.tapes = list.ToArray(); R9Place.Push(hub);
        log.Add($"tapes: CassetteHub.tapes {before} -> {list.Count}");
    }

    // the copies' sounds on the volume board, on their originals' rows
    static void Volume(List<Dictionary<Object, Object>> maps)
    {
        var cv = Object.FindObjectsOfType<CampVolume>(true).FirstOrDefault(c => c.gameObject.scene.IsValid());
        if (cv == null) { log.Add("volume board: WARNING no CampVolume: the copies' sounds are not on it"); return; }
        R9Place.Pull(cv);
        var src = (cv.sources ?? new AudioSource[0]).ToList(); var row = (cv.sourceRow ?? new int[0]).ToList(); var bas = (cv.sourceBase ?? new float[0]).ToList();
        var push = (cv.pushTo ?? new VRC.Udon.UdonBehaviour[0]).ToList(); var prow = (cv.pushRow ?? new int[0]).ToList();
        int s0 = src.Count, p0 = push.Count, n = Mathf.Min(src.Count, Mathf.Min(row.Count, bas.Count)), pn = Mathf.Min(push.Count, prow.Count);
        foreach (var map in maps)
        {
            for (int i = 0; i < n; i++)
                if (src[i] != null && map.TryGetValue(src[i], out var c) && c is AudioSource a && a != null && !src.Contains(a)) { src.Add(a); row.Add(row[i]); bas.Add(bas[i]); }
            for (int i = 0; i < pn; i++)
                if (push[i] != null && map.TryGetValue(push[i], out var c) && c is VRC.Udon.UdonBehaviour u && u != null && !push.Contains(u)) { push.Add(u); prow.Add(prow[i]); }
        }
        if (src.Count != s0 && (row.Count != src.Count || bas.Count != src.Count)) { log.Add("volume board: WARNING sources/sourceRow/sourceBase were not the same length: not changed"); return; }
        cv.sources = src.ToArray(); cv.sourceRow = row.ToArray(); cv.sourceBase = bas.ToArray();
        cv.pushTo = push.ToArray(); cv.pushRow = prow.ToArray();
        R9Place.Push(cv);
        log.Add($"volume board: sources {s0} -> {src.Count}, pushTo {p0} -> {push.Count} (the copies on their originals' rows)");
    }

    // ================================================================================================== move
    static Bounds ModelBounds(Transform model)
    {
        var rs = model.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer) && r.enabled).ToArray();
        var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    // the model's footprint in the hut's space (x, z): every vertex of its meshes
    static Rect LocalRect(Transform hut, Transform model)
    {
        float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
        foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            var m = hut.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            foreach (var v in mf.sharedMesh.vertices) { var p = m.MultiplyPoint3x4(v); x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x); z0 = Mathf.Min(z0, p.z); z1 = Mathf.Max(z1, p.z); }
        }
        return Rect.MinMaxRect(x0, z0, x1, z1);
    }

    static bool In(Rect r, Vector3 local, float margin) =>
        local.x >= r.xMin - margin && local.x <= r.xMax + margin && local.z >= r.yMin - margin && local.z <= r.yMax + margin;

    // world y of the floor: the trail cabin's deck top, or the model's own floor under the room's middle
    static float FloorNow(Transform hut, Transform model)
    {
        var deck = hut.Find("R6Deck");
        var dc = deck != null ? deck.GetComponent<Collider>() : null;
        if (dc != null) return dc.bounds.max.y;
        Physics.SyncTransforms();
        var mb = ModelBounds(model);
        var furn = hut.Find("R6Furnishings");
        Vector3 c = mb.center;
        if (furn != null && R9Place.RBounds(furn, out var fb)) c = fb.center;
        var ray = new Ray(new Vector3(c.x, mb.min.y + 1.2f, c.z), Vector3.down);
        float best = float.MaxValue;
        foreach (var col in model.GetComponentsInChildren<Collider>(true).Where(x => x.enabled && !x.isTrigger))
            if (col.Raycast(ray, out var h, 1.25f) && h.distance < best) best = h.distance;
        return best < float.MaxValue ? mb.min.y + 1.2f - best : mb.min.y;
    }

    // highest and lowest ground inside the walls (the footprint less 0.3 m), 0.25 m grid
    static (float max, float min) GroundUnder(Transform hut, Rect r)
    {
        float gMax = float.MinValue, gMin = float.MaxValue;
        for (float x = r.xMin + 0.3f; x <= r.xMax - 0.3f + 1e-3f; x += 0.25f)
            for (float z = r.yMin + 0.3f; z <= r.yMax - 0.3f + 1e-3f; z += 0.25f)
            {
                float g = R9Place.TY(hut.TransformPoint(new Vector3(x, 0, z)));
                gMax = Mathf.Max(gMax, g); gMin = Mathf.Min(gMin, g);
            }
        return (gMax, gMin);
    }

    // world-space fields carried along: DigLoot.home, CabinLock.dropPos
    static int MoveFields(Transform root, System.Func<Vector3, Vector3> f)
    {
        int n = 0;
        foreach (var loot in root.GetComponentsInChildren<DigLoot>(true)) { R9Place.Pull(loot); loot.home = f(loot.home); R9Place.Push(loot); n++; }
        foreach (var lk in root.GetComponentsInChildren<CabinLock>(true)) { R9Place.Pull(lk); lk.dropPos = f(lk.dropPos); R9Place.Push(lk); n++; }
        return n;
    }

    static void MoveRoot(Transform t, Vector3 pivot, Quaternion q, Vector3 to)
    {
        System.Func<Vector3, Vector3> f = p => to + q * (p - pivot);
        t.SetPositionAndRotation(f(t.position), q * t.rotation);
        MoveFields(t, f);
        EditorUtility.SetDirty(t);
    }

    static void Move(Transform kit, string hn, string modelName, string spotName, Vector2 site, bool carrySpot)
    {
        var hut = kit.Find(hn); if (hut == null) { log.Add($"{hn}: WARNING not in the scene: not moved"); return; }
        var model = hut.Find(modelName); var door = hut.Find("R6Door");
        if (model == null || door == null) { log.Add($"{hn}: WARNING no {modelName} or no R6Door: not moved"); return; }
        var mb = ModelBounds(model);
        var at = new Vector2(mb.center.x, mb.center.z);
        if ((at - site).magnitude < 1.0f) { log.Add($"{hn}: at its site already ({mb.center.x:F1}, {mb.center.z:F1}): not moved again"); return; }

        var parts = Belongings(kit, hn, true);
        var spot = carrySpot ? Spot(spotName) : null;
        if (spot != null && (new Vector2(spot.position.x, spot.position.z) - at).magnitude > 12f)
        { log.Add($"{hn}: spot {spotName} stands {(new Vector2(spot.position.x, spot.position.z) - at).magnitude:F0} m from it: not carried"); spot = null; }
        if (spot != null) parts.Add((spot, true));
        // heights over the ground of what stands on the ground
        var over = parts.Where(p => p.ground).ToDictionary(p => p.t, p => p.t.position.y - R9Place.TY(p.t.position));

        // turn about the model's middle so the door faces the camp, the middle onto the site
        var d0 = door.position - mb.center; d0.y = 0f;
        var want = new Vector3(FaceToward.x - site.x, 0f, FaceToward.y - site.y);
        float turn = d0.sqrMagnitude > 1e-4f ? Vector3.SignedAngle(d0, want, Vector3.up) : 0f;
        var q = Quaternion.AngleAxis(turn, Vector3.up);
        var pivot = new Vector3(mb.center.x, 0f, mb.center.z);
        var to = new Vector3(site.x, 0f, site.y);
        float oldFloor = FloorNow(hut, model);
        var oldG = GroundUnder(hut, LocalRect(hut, model));
        foreach (var p in parts) MoveRoot(p.t, pivot, q, to);
        Physics.SyncTransforms();

        // seat: the floor 5 cm over the highest ground inside the walls
        var rect = LocalRect(hut, model);
        var (gMax, gMin) = GroundUnder(hut, rect);
        float floor = FloorNow(hut, model);
        float dy = gMax + FloorOver - floor;
        foreach (var p in parts.Where(x => !x.ground)) MoveRoot(p.t, Vector3.zero, Quaternion.identity, Vector3.up * dy);
        foreach (var p in parts.Where(x => x.ground))
        {
            float d = R9Place.TY(p.t.position) + over[p.t] - p.t.position.y;
            MoveRoot(p.t, Vector3.zero, Quaternion.identity, Vector3.up * d);
        }
        // a carried spot gets a new board (R9TeleportMap places it clear of the new surroundings)
        if (spot != null) { var b = spot.Find("TeleportBoard"); if (b != null) { Object.DestroyImmediate(b.gameObject); log.Add($"{hn}: spot {spotName}'s old board removed (R9TeleportMap makes a new one)"); } }
        Physics.SyncTransforms();
        log.Add($"{hn}: moved {(new Vector2(site.x, site.y) - at).magnitude:F0} m from ({at.x:F1}, {at.y:F1}) to ({site.x:F1}, {site.y:F1}), turned {turn:+0;-0} deg (door toward the camp); "
              + $"floor {floor + dy:F2} was {oldFloor - oldG.max:+0.00;-0.00} m over its highest ground, now {FloorOver:+0.00} (ground relief under it {gMax - gMin:F2} m, was {oldG.max - oldG.min:F2}); "
              + $"carried: {string.Join(", ", parts.Select(p => R9Place.PathOf(p.t)))}");
    }

    // litter that lay on an old cabin's floor: set down on the ground where it was
    static void Litter(List<(Transform hut, Rect r, Matrix4x4 w2l, float floor)> olds)
    {
        int n = 0;
        foreach (var ch in Object.FindObjectsOfType<LitterChunk>(true))
        {
            if (ch.items == null) continue;
            R9Place.Pull(ch); bool any = false;
            for (int k = 0; k < ch.items.Length; k++)
            {
                var it = ch.items[k]; if (it == null) continue;
                foreach (var o in olds)
                {
                    var l = o.w2l.MultiplyPoint3x4(it.position);
                    if (!In(o.r, l, 0.3f)) continue;
                    if (!R9Place.RBounds(it, out var b)) break;
                    float g = R9Place.TY(it.position);
                    float d = g + 0.003f - b.min.y;
                    if (Mathf.Abs(d) < 0.01f || b.min.y < o.floor - 0.15f) break;   // on the ground already, or not on the floor
                    it.position += Vector3.up * d; EditorUtility.SetDirty(it);
                    if (ch.pos != null && k < ch.pos.Length) ch.pos[k] = it.position;
                    if (ch.homePos != null && k < ch.homePos.Length) ch.homePos[k] = it.position;
                    any = true; n++;
                    log.Add($"litter {R9Place.PathOf(it)}: lay on {o.hut.name}'s old floor, set down {d:+0.00;-0.00} m onto the ground");
                    break;
                }
            }
            if (any) R9Place.Push(ch);
        }
        log.Add($"old floors' litter: {n} pieces set down");
    }

    // ================================================================================================== clear the ground
    static void Clear(Transform kit, string hn, string modelName)
    {
        var hut = kit.Find(hn); if (hut == null) return;
        var model = hut.Find(modelName); if (model == null) return;
        var r = LocalRect(hut, model);
        var w2l = hut.worldToLocalMatrix;
        var mine = new HashSet<Transform>(Belongings(kit, hn, true).Select(p => p.t));
        int trees = 0, floor = 0;
        var forest = R9Place.Root("Forest");
        if (forest != null)
            foreach (var t in forest.transform.Cast<Transform>().ToList())
                if (In(r, w2l.MultiplyPoint3x4(t.position), TreeMargin)) { Object.DestroyImmediate(t.gameObject); trees++; }
        foreach (var rn in FloorRoots)
        {
            var root = R9Place.Root(rn); if (root == null) continue;
            foreach (var t in root.transform.Cast<Transform>().ToList())
            {
                if (t.GetComponentInChildren<UdonSharpBehaviour>(true) != null) continue;
                if (!R9Place.RBounds(t, out var b)) continue;
                var pts = new[] { b.center, new Vector3(b.min.x, 0, b.min.z), new Vector3(b.min.x, 0, b.max.z), new Vector3(b.max.x, 0, b.min.z), new Vector3(b.max.x, 0, b.max.z) };
                int inside = pts.Count(p => In(r, w2l.MultiplyPoint3x4(new Vector3(p.x, hut.position.y, p.z)), FloorMargin));
                float ex = Mathf.Max(b.size.x, b.size.z);
                if (inside > 0 && (ex < 2.5f || inside >= 2)) { Object.DestroyImmediate(t.gameObject); floor++; }
            }
        }
        int cells = Details(hut, r);
        // anything else on the footprint: reported, left alone
        var others = new List<string>();
        foreach (var g in kit.gameObject.scene.GetRootGameObjects())
        {
            if (g.name == "Forest" || FloorRoots.Contains(g.name) || g.GetComponent<Terrain>() != null) continue;
            foreach (var rr in g.GetComponentsInChildren<Renderer>(false))
            {
                if (rr is ParticleSystemRenderer || !rr.enabled) continue;
                var b = rr.bounds; if (b.size.x > 40f || b.size.z > 40f) continue;
                if (mine.Any(m => rr.transform.IsChildOf(m))) continue;
                if (!In(r, w2l.MultiplyPoint3x4(b.center), 0.3f)) continue;
                if (b.max.y < R9Place.TY(b.center) - 0.05f) continue;   // under the ground
                others.Add(R9Place.PathOf(rr.transform));
            }
        }
        log.Add($"{hn}: cleared {trees} trees (trunk within {TreeMargin} m), {floor} floor clumps/patches, {cells} grass cells"
              + (others.Count > 0 ? $"; WARNING also on its footprint (left): {string.Join(", ", others.Distinct().Take(12))}" : "; nothing else on its footprint"));
    }

    // the terrain's detail (grass, ferns) cells on the footprint (+0.8 m), all layers
    static int Details(Transform hut, Rect r)
    {
        var terrain = R9Place.Terr(); var td = terrain.terrainData;
        int res = td.detailResolution; var tp = terrain.transform.position; var size = td.size;
        var corners = new[] { new Vector3(r.xMin, 0, r.yMin), new Vector3(r.xMin, 0, r.yMax), new Vector3(r.xMax, 0, r.yMin), new Vector3(r.xMax, 0, r.yMax) }.Select(c => hut.TransformPoint(c)).ToArray();
        float wx0 = corners.Min(c => c.x) - 2f, wx1 = corners.Max(c => c.x) + 2f, wz0 = corners.Min(c => c.z) - 2f, wz1 = corners.Max(c => c.z) + 2f;
        int I(float w, float o, float s) => Mathf.Clamp(Mathf.FloorToInt((w - o) / s * res), 0, res - 1);
        int x0 = I(wx0, tp.x, size.x), x1 = I(wx1, tp.x, size.x), z0 = I(wz0, tp.z, size.z), z1 = I(wz1, tp.z, size.z);
        int w = x1 - x0 + 1, h = z1 - z0 + 1, n = 0;
        var w2l = hut.worldToLocalMatrix;
        var mask = new bool[h, w];
        for (int j = 0; j < h; j++) for (int i = 0; i < w; i++)
        {
            float x = tp.x + (x0 + i + 0.5f) / res * size.x, z = tp.z + (z0 + j + 0.5f) / res * size.z;
            mask[j, i] = In(r, w2l.MultiplyPoint3x4(new Vector3(x, hut.position.y, z)), DetailMargin);
        }
        for (int l = 0; l < td.detailPrototypes.Length; l++)
        {
            var map = td.GetDetailLayer(x0, z0, w, h, l); bool ch = false;
            for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) if (mask[j, i] && map[j, i] != 0) { map[j, i] = 0; ch = true; n++; }
            if (ch) td.SetDetailLayer(x0, z0, l, map);
        }
        if (n > 0) EditorUtility.SetDirty(td);
        return n;
    }

    // ================================================================================================== check
    static void Check(Transform kit)
    {
        var pts = new List<(string n, Vector2 p)>();
        foreach (var c in Cabins)
        {
            var hut = kit.Find(c.hut); var model = hut != null ? hut.Find(c.model) : null;
            if (model == null) { log.Add($"check {c.hut}: WARNING missing"); continue; }
            var b = ModelBounds(model); var p = new Vector2(b.center.x, b.center.z);
            pts.Add((c.hut, p));
            var (gMax, gMin) = GroundUnder(hut, LocalRect(hut, model));
            float fl = FloorNow(hut, model);
            var spot = Spot(c.spot);
            string sp = spot != null ? $"spot {c.spot} {(new Vector2(spot.position.x, spot.position.z) - p).magnitude:F1} m from it" : $"spot {c.spot} not made yet (R9TeleportMap)";
            var boards = hut.Find("R31Boards") != null ? hut.Find("R31Boards").GetComponent<CabinBoards>() : null;
            var cd = hut.Find("R6Door") != null ? hut.Find("R6Door").GetComponent<CabinDoor>() : null;
            if (cd != null) R9Place.Pull(cd);
            string wired = boards != null && cd != null && cd.boardedBy == boards ? "door boarded by its own planks" : "WARNING door/boards not wired to each other";
            log.Add($"check {c.hut}: at ({p.x:F1}, {p.y:F1}), floor {fl - gMax:+0.00;-0.00} m over the highest ground (relief {gMax - gMin:F2} m); camp {CampsiteLayout.CampDist(p.x, p.y):F0} m, "
                  + $"lake shore {CampsiteLayout.LakeDist(p.x, p.y):F0} m, trail/road {CampsiteLayout.TrailDist(p.x, p.y):F0}+ m, river {CampsiteLayout.River.Dist(p.x, p.y):F0}+ m; {sp}; {wired}"
                  + (Mathf.Abs(p.x) > 255f || Mathf.Abs(p.y) > 255f ? "; WARNING near the wrap line" : ""));
        }
        for (int i = 0; i < pts.Count; i++) for (int j = i + 1; j < pts.Count; j++)
            log.Add($"check: {pts[i].n} - {pts[j].n} {(pts[i].p - pts[j].p).magnitude:F0} m");
    }
}
