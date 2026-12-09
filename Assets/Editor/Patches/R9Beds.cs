using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// Round 32 beds (Cor 12-04: "Can you also vary the beds in the cabins?" ... "Keep the pier bed though"). Applied IN
// PLACE to the open scene (Assets/Campsite/TestForestVRC.unity); does not save it. Idempotent.
// Five cabins lose R6Shack's Poly Haven day bed (BuildingsKit/<cabin>/R6Furnishings/bed) for a bed of their own;
// BuildingsKit/PierCabin keeps its day bed untouched:
//   MaintenanceShed   bed_iron    rusty iron bedstead (Poly Haven "Old Bed Frame", CC0), ticking mattress, grey army blanket
//   RangerCabin       bed_bunk    stained-pine bunk bed, end ladder, red check + olive fleece blankets
//   OldHut            bed_pallet  low weathered plank platform, hessian straw-tick mattress, crumpled brown tartan blanket
//   TrailCaretaker_1  bed_log     peeled-log bed, teal plaid wool blanket, cream sheet
//   TrailMossHut_1    bed_cot     folding camp cot, olive canvas, folded green windowpane blanket
// Furniture only: no station, no lie-down, no script. Per cabin:
//   - the old bed's pose (position, rotation, layer, static flags) is kept; anything that references the old bed
//     (U# fields, serialized MonoBehaviour fields) is nulled first, then the old bed GameObject (renderer + collider)
//     goes. A new "bed" (same name, same parent) takes its pose, seated at the old bed's bottom (the floor + 3 mm).
//   - Assets/Buildings/Furniture/<key>/<key>.fbx (one mesh, one Campsite/Prop Fade material: _albedo, _normal (set
//     to NormalMap here), _ms (R metal, G occlusion, A smoothness); 1024, crunched q50). Its col_<n> boxes become
//     BoxColliders on the bed (the old bed's layer); its mark_front marker must sit at the front (+Z): if the import
//     put it behind, the bed is turned 180 degrees about its middle so its open side still faces the room.
//   - LODGroup as the old furniture (one LOD, 1.2 % of the screen, no cross-fade).
//   - Overlap check (Physics.OverlapBox per box, 1 cm in, back faces on): walls, furniture, the deck = WARNING (the
//     bed is nudged up to 8 cm toward the room to clear them, else left and reported). Loose things in the way (the
//     hut's supplies R15Stock, tapes, lore, axes, cans, anything with a Rigidbody) are lifted out as clusters (a
//     tin with its fish, a matchbox with its matches, a potato with its pieces: everything of the same container
//     within 12 cm) and set down on the floor in front of the bed, on free floor inside the room.
//   - The floor under the four corners is measured and logged (WARNING over 3 cm).
// The log goes to the path Apply takes (default mech/r32beds/R9Beds_log.txt).
public static class R9Beds
{
    const string FurnDir = "Assets/Buildings/Furniture/";
    const string OldBedFbx = "Assets/Buildings/Furniture/bed/bed.fbx";
    const string FadeShader = "Campsite/Prop Fade";
    public const string DefaultLog = "D:/VRChat Worlds/Campsite/mech/r32beds/R9Beds_log.txt";
    static readonly string[,] Beds = {
        { "MaintenanceShed", "bed_iron" }, { "RangerCabin", "bed_bunk" }, { "OldHut", "bed_pallet" },
        { "TrailCaretaker_1", "bed_log" }, { "TrailMossHut_1", "bed_cot" } };
    // the long side as modelled (m), to catch an import at the wrong unit scale
    static readonly Dictionary<string, float> Length = new Dictionary<string, float> {
        { "bed_iron", 2.01f }, { "bed_bunk", 1.95f }, { "bed_pallet", 1.92f }, { "bed_log", 1.95f }, { "bed_cot", 1.90f } };
    static readonly string[] Fixed = { "R6Furnishings", "R6Door", "R6Deck", "R6Step", "R31Base", "R31Boards", "R31Infill", "CabinDoor", "R7Lock" };
    const float Shrink = 0.01f, Cluster = 0.12f, MaxNudge = 0.08f;
    static List<string> log;

    [MenuItem("Campsite/Patches/R9Beds (a different bed in five cabins; the pier cabin keeps its day bed)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply() { return Apply(DefaultLog); }

    public static string Apply(string logPath)
    {
        log = new List<string>();
        var kit = Root("BuildingsKit");
        if (kit == null) return Finish("[R9Beds] no BuildingsKit in the open scene: nothing done", logPath);
        bool backfaces = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;   // one-sided wall sheets must stop the checks from inside
        try
        {
            for (int i = 0; i < Beds.GetLength(0); i++)
            {
                string hn = Beds[i, 0], key = Beds[i, 1];
                var hut = kit.Find(hn);
                if (hut == null) { log.Add(hn + ": not in the scene, skipped"); continue; }
                try { Cabin(hut, key); }
                catch (System.Exception e) { log.Add(hn + ": FAILED " + e.Message); Debug.LogException(e); }
            }
            var pier = kit.Find("PierCabin/R6Furnishings/bed");
            log.Add(pier != null ? "PierCabin: day bed left as it is (Cor: keep the pier bed)" : "PierCabin: no R6Furnishings/bed (left alone)");
        }
        finally { Physics.queriesHitBackfaces = backfaces; }
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(kit.gameObject.scene);
        return Finish("[R9Beds] " + string.Join("\n  ", log), logPath);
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
            catch (System.Exception e) { Debug.LogWarning("[R9Beds] log file: " + e.Message); }
        }
        return s;
    }

    static Transform Root(string name)
    {
        var sc = EditorSceneManager.GetActiveScene();
        foreach (var g in sc.GetRootGameObjects()) if (g.name == name) return g.transform;
        return null;
    }

    // =================================================================================================================
    class Model { public Mesh mesh; public List<Bounds> cols = new List<Bounds>(), chks = new List<Bounds>(); public Bounds? front; public float unit = 1f; public Material mat; public float frontSign = 1f; }

    static void Cabin(Transform hut, string key)
    {
        string hn = hut.name;
        var furn = hut.Find("R6Furnishings");
        if (furn == null) { log.Add(hn + ": WARNING no R6Furnishings: skipped"); return; }
        var m = LoadModel(key);
        if (m == null) return;
        var old = furn.Find("bed");
        if (old == null) { log.Add(hn + ": WARNING no R6Furnishings/bed: no pose to take, skipped"); return; }
        var mf = old.GetComponent<MeshFilter>();
        string have = mf != null && mf.sharedMesh != null ? AssetDatabase.GetAssetPath(mf.sharedMesh) : "";
        GameObject bed;
        if (have == FurnDir + key + "/" + key + ".fbx")
        {
            bed = old.gameObject;
            Dress(bed, m);
            log.Add($"{hn}: already {key}: material, colliders and LOD refreshed, pose kept at {bed.transform.position:F3}");
        }
        else
        {
            if (have != OldBedFbx) log.Add($"{hn}: note: the bed there was '{have}', not the day bed; replaced all the same");
            // the old pose: the old mesh's bottom sat on the floor (+3 mm)
            var pos = old.position; var rot = old.rotation; int layer = old.gameObject.layer;
            var flags = GameObjectUtility.GetStaticEditorFlags(old.gameObject);
            float oldBottom = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds.min.y * old.lossyScale.y : 0f;
            int idx = old.GetSiblingIndex();
            int scrubbed = Scrub(old.gameObject);
            Undo.DestroyObjectImmediate(old.gameObject);
            bed = new GameObject("bed"); Undo.RegisterCreatedObjectUndo(bed, "R9Beds");
            bed.transform.SetParent(furn, false); bed.transform.SetSiblingIndex(idx);
            bed.layer = layer; GameObjectUtility.SetStaticEditorFlags(bed, flags);
            bed.transform.localScale = Vector3.one * m.unit;
            // the front marker must be at +Z: else turn the bed half round
            bool turned = m.front.HasValue && m.front.Value.center.z < 0f;
            bed.transform.rotation = turned ? rot * Quaternion.Euler(0f, 180f, 0f) : rot;
            float newBottom = m.mesh.bounds.min.y * m.unit;
            bed.transform.position = pos + Vector3.up * (oldBottom - newBottom);
            Dress(bed, m);
            log.Add($"{hn}: day bed out ({scrubbed} reference(s) scrubbed), {key} in at {bed.transform.position:F3}" + (turned ? " (turned 180: the import put its front behind)" : "") +
                    $", {m.mesh.triangles.Length / 3} tris, {m.cols.Count} box collider(s) on layer {LayerMask.LayerToName(layer)} ({layer})");
        }
        Physics.SyncTransforms();
        Fit(hut, bed, m);
        Physics.SyncTransforms();
        Clear(hut, bed, m);
        Floor(hut, bed, m);
    }

    static Model LoadModel(string key)
    {
        string path = FurnDir + key + "/" + key + ".fbx";
        var mi = AssetImporter.GetAtPath(path) as ModelImporter;
        if (mi == null) { log.Add($"{key}: WARNING {path} not imported: copy the staged files first"); return null; }
        if (mi.materialImportMode != ModelImporterMaterialImportMode.None || mi.importAnimation || mi.animationType != ModelImporterAnimationType.None || !mi.isReadable || mi.addCollider)
        {
            mi.materialImportMode = ModelImporterMaterialImportMode.None; mi.importAnimation = false; mi.animationType = ModelImporterAnimationType.None;
            mi.isReadable = true; mi.addCollider = false; mi.SaveAndReimport();
        }
        var meshes = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().ToList();
        var m = new Model();
        m.mesh = meshes.FirstOrDefault(x => x.name == key) ?? meshes.Where(x => !x.name.StartsWith("col_") && !x.name.StartsWith("chk_") && x.name != "mark_front").OrderByDescending(x => x.vertexCount).FirstOrDefault();
        if (m.mesh == null) { log.Add($"{key}: WARNING no mesh in {path}"); return null; }
        foreach (var x in meshes.Where(x => x.name.StartsWith("col_")).OrderBy(x => x.name)) m.cols.Add(x.bounds);
        foreach (var x in meshes.Where(x => x.name.StartsWith("chk_")).OrderBy(x => x.name)) m.chks.Add(x.bounds);
        var fm = meshes.FirstOrDefault(x => x.name == "mark_front"); if (fm != null) m.front = fm.bounds;
        if (m.front.HasValue && m.front.Value.center.z < 0f) m.frontSign = -1f;
        if (!m.front.HasValue) log.Add($"{key}: WARNING no mark_front in the FBX: its front is taken as +Z");
        if (m.cols.Count == 0) log.Add($"{key}: WARNING no col_ boxes in the FBX: the bed gets one box round its mesh");
        if (m.cols.Count == 0) m.cols.Add(m.mesh.bounds);
        var b = m.mesh.bounds; float got = Mathf.Max(b.size.x, b.size.z), want = Length[key];
        if (got > 0 && Mathf.Abs(got / want - 1f) > 0.2f) { m.unit = want / got; log.Add($"{key}: imported {got:F3} long, expected {want:F2}: scaled x{m.unit:G3}"); }
        m.mat = BedMat(key);
        return m;
    }

    static void Dress(GameObject bed, Model m)
    {
        var mf = R6Ens.Get<MeshFilter>(bed); mf.sharedMesh = m.mesh;
        var mr = R6Ens.Get<MeshRenderer>(bed); mr.sharedMaterials = new[] { m.mat }; mr.shadowCastingMode = ShadowCastingMode.On; mr.receiveShadows = true;
        foreach (var c in bed.GetComponents<Collider>()) Undo.DestroyObjectImmediate(c);
        foreach (var b in m.cols)
        {
            var bc = Undo.AddComponent<BoxCollider>(bed); bc.center = b.center; bc.size = b.size; bc.isTrigger = false;
        }
        var lod = R6Ens.Get<LODGroup>(bed);
        lod.SetLODs(new[] { new LOD(0.012f, new Renderer[] { mr }) }); lod.fadeMode = LODFadeMode.None; lod.animateCrossFading = false; lod.RecalculateBounds();
        EditorUtility.SetDirty(bed);
    }

    // ---- the boxes in the world ---------------------------------------------------------------------------------------
    struct OBox { public Vector3 c, half; public Quaternion r; }
    static IEnumerable<OBox> Boxes(GameObject bed, Model m, bool withChecks)
    {
        var t = bed.transform;
        foreach (var b in withChecks ? m.cols.Concat(m.chks) : m.cols)
        {
            var half = Vector3.Scale(b.extents, t.lossyScale) - Vector3.one * Shrink;
            yield return new OBox { c = t.TransformPoint(b.center), half = Vector3.Max(half, Vector3.one * 0.002f), r = t.rotation };
        }
    }

    static bool IsBed(Collider c, GameObject bed) => c.transform == bed.transform || c.transform.IsChildOf(bed.transform);

    // a loose thing: under the hut but not in its fixed parts (model, furniture, door, deck, ...), or anything on a Rigidbody
    static Transform Loose(Transform t, Transform hut)
    {
        var rb = t.GetComponentInParent<Rigidbody>();
        if (t.IsChildOf(hut))
        {
            Transform top = t; while (top.parent != null && top.parent != hut) top = top.parent;
            if (top.parent != hut) return null;
            if (Fixed.Contains(top.name) || (top.name.Length > 0 && char.IsDigit(top.name[0]))) return null;
            // the item: the child of the container (R15Stock/<item>, R31Tape/<item>, ...); a container with no children is the item
            Transform item = t; while (item.parent != null && item.parent != top) item = item.parent;
            return item == top ? top : item;
        }
        return rb != null ? rb.transform : null;
    }

    // ---- walls and furniture: nudge the bed off them (up to MaxNudge toward the room), else report -----------------
    static void Fit(Transform hut, GameObject bed, Model m)
    {
        Undo.RecordObject(bed.transform, "R9Beds");
        var start = bed.transform.position;
        var right = bed.transform.right; var fwd = bed.transform.forward * m.frontSign;   // toward the room
        var tries = new List<Vector3> { Vector3.zero };
        for (float d = 0.02f; d <= MaxNudge + 1e-4f; d += 0.02f)
        {
            tries.Add(fwd * d); tries.Add(right * d); tries.Add(-right * d); tries.Add(fwd * d + right * d); tries.Add(fwd * d - right * d);
        }
        List<string> firstHits = null;
        foreach (var off in tries)
        {
            bed.transform.position = start + off; Physics.SyncTransforms();
            var hits = Blocking(hut, bed, m);
            if (firstHits == null) firstHits = hits;
            if (hits.Count == 0)
            {
                if (off != Vector3.zero) { log.Add($"{hut.name}: the bed touched {string.Join(", ", firstHits)}: nudged {off.magnitude * 100f:F0} cm to clear it"); }
                else log.Add($"{hut.name}: clear of the walls and furniture");
                bed.transform.position = start + off;
                return;
            }
        }
        bed.transform.position = start;
        log.Add($"{hut.name}: WARNING the bed touches {string.Join(", ", firstHits)} and no nudge up to {MaxNudge * 100f:F0} cm clears it: left at the old bed's spot");
    }

    static List<string> Blocking(Transform hut, GameObject bed, Model m)
    {
        var res = new List<string>();
        foreach (var b in Boxes(bed, m, true))
            foreach (var c in Physics.OverlapBox(b.c, b.half, b.r, ~0, QueryTriggerInteraction.Ignore))
            {
                if (IsBed(c, bed) || c is TerrainCollider) continue;
                if (Loose(c.transform, hut) != null) continue;
                string n = Path(c.transform, hut);
                if (!res.Contains(n)) res.Add(n);
            }
        return res;
    }

    // ---- loose things in the bed's way: moved as clusters to free floor in front of it ------------------------------
    static void Clear(Transform hut, GameObject bed, Model m)
    {
        var boxes = Boxes(bed, m, true).ToList();
        var items = new HashSet<Transform>();
        foreach (var b in boxes)
            foreach (var c in Physics.OverlapBox(b.c, b.half, b.r, ~0, QueryTriggerInteraction.Ignore))
            {
                if (IsBed(c, bed)) continue;
                var it = Loose(c.transform, hut); if (it != null) items.Add(it);
            }
        // colliderless loose renderers (fish in a tin, a match's head, a label) inside a box
        foreach (var r in hut.GetComponentsInChildren<Renderer>(false))
        {
            if (r.transform.IsChildOf(bed.transform) || r is ParticleSystemRenderer || !r.enabled) continue;
            var it = Loose(r.transform, hut); if (it == null || items.Contains(it)) continue;
            if (boxes.Any(b => Hits(b, r.bounds))) items.Add(it);
        }
        if (items.Count == 0) { log.Add($"{hut.name}: nothing loose in the new bed's way"); return; }
        // clusters: same container, within Cluster of each other (a tin and its fish, a matchbox and its matches)
        var left = new List<Transform>(items); var clusters = new List<List<Transform>>();
        while (left.Count > 0)
        {
            var cl = new List<Transform> { left[0] }; left.RemoveAt(0);
            for (int k = 0; k < cl.Count; k++)
            {
                var sibs = cl[k].parent != null ? cl[k].parent.Cast<Transform>() : Enumerable.Empty<Transform>();
                foreach (var s in sibs.ToList())
                {
                    if (cl.Contains(s)) continue;
                    if ((Centre(s) - Centre(cl[k])).magnitude < Cluster) { cl.Add(s); left.Remove(s); }
                }
            }
            clusters.Add(cl);
        }
        int slot = 0;
        foreach (var cl in clusters)
        {
            Bounds? bb = null; foreach (var t in cl) { var b = RBounds(t); if (b.HasValue) { if (bb.HasValue) { var x = bb.Value; x.Encapsulate(b.Value); bb = x; } else bb = b; } }
            if (!bb.HasValue) { log.Add($"{hut.name}: WARNING {cl[0].name}: no renderer to measure, left"); continue; }
            if (!Place(hut, bed, m, cl, bb.Value, ref slot)) log.Add($"{hut.name}: WARNING no free floor in front of the bed for {Names(cl)}: left where it was (inside the bed)");
        }
    }

    static bool Place(Transform hut, GameObject bed, Model m, List<Transform> cl, Bounds bb, ref int slot)
    {
        var t = bed.transform;
        float fs = m.frontSign;
        float front = (fs > 0 ? m.cols.Concat(m.chks).Max(b => b.max.z) : -m.cols.Concat(m.chks).Min(b => b.min.z)) * t.lossyScale.z;
        var xs = new[] { 0f, -0.3f, 0.3f, -0.6f, 0.6f, -0.85f, 0.85f };
        var fromC = t.position + Vector3.up * 0.15f;
        for (int k = 0; k < 4; k++)
            for (int i = 0; i < xs.Length; i++)
            {
                int n = (i + slot) % xs.Length;
                var spot = t.TransformPoint(new Vector3(xs[n] / t.lossyScale.x, 0f, fs * (front + 0.14f + 0.12f * k) / t.lossyScale.z));
                if (!FloorAt(hut, bed, cl, spot, out float fy)) continue;
                var delta = new Vector3(spot.x - bb.center.x, fy + 0.004f - bb.min.y, spot.z - bb.center.z);
                var nb = new Bounds(bb.center + delta, bb.size);
                // in the room (no wall between the bed's middle and the spot) and nothing else there
                var a = new Vector3(fromC.x, fy + 0.15f, fromC.z); var e = new Vector3(nb.center.x, fy + 0.15f, nb.center.z);
                if (Physics.Linecast(a, e, out var lh, ~0, QueryTriggerInteraction.Ignore) && !IsBed(lh.collider, bed) && !cl.Any(c => lh.collider.transform.IsChildOf(c))) continue;
                var half = new Vector3(nb.extents.x, nb.extents.y - 0.003f, nb.extents.z);
                var probe = nb.center + Vector3.up * 0.006f;
                bool busy = Physics.OverlapBox(probe, half, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)
                    .Any(c => !(c is TerrainCollider) && !cl.Any(x => c.transform.IsChildOf(x)));
                if (busy) continue;
                if (hut.GetComponentsInChildren<Renderer>(false).Any(r => !(r is ParticleSystemRenderer) && r.enabled && !cl.Any(x => r.transform.IsChildOf(x)) && Loose(r.transform, hut) != null && r.bounds.Intersects(nb))) continue;
                foreach (var tr in cl) { Undo.RecordObject(tr, "R9Beds"); tr.position += delta; }
                log.Add($"{hut.name}: moved {Names(cl)} out of the bed's way to the floor in front of it ({delta.magnitude:F2} m)");
                slot = n + 1;
                Physics.SyncTransforms();
                return true;
            }
        return false;
    }

    // the floor under a spot: the first non-loose, non-bed surface below 0.6 m over the bed's bottom, near the bed's floor
    static bool FloorAt(Transform hut, GameObject bed, List<Transform> cl, Vector3 spot, out float y)
    {
        y = 0f; float bedFloor = bed.GetComponent<Renderer>().bounds.min.y;
        var hits = Physics.RaycastAll(new Vector3(spot.x, bedFloor + 0.6f, spot.z), Vector3.down, 1.2f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance);
        foreach (var h in hits)
        {
            if (IsBed(h.collider, bed) || Loose(h.collider.transform, hut) != null) continue;
            if (h.normal.y < 0.8f) return false;
            if (Mathf.Abs(h.point.y - bedFloor) > 0.06f) return false;   // a table top or a hole, not the floor
            y = h.point.y; return true;
        }
        return false;
    }

    // ---- the floor under the corners --------------------------------------------------------------------------------
    static void Floor(Transform hut, GameObject bed, Model m)
    {
        var t = bed.transform; var b = m.mesh.bounds;
        float bottom = t.TransformPoint(new Vector3(0, b.min.y, 0)).y;
        var gaps = new List<string>(); bool bad = false;
        foreach (var (x, z) in new[] { (b.min.x + 0.05f, b.min.z + 0.05f), (b.max.x - 0.05f, b.min.z + 0.05f), (b.min.x + 0.05f, b.max.z - 0.05f), (b.max.x - 0.05f, b.max.z - 0.05f) })
        {
            var p = t.TransformPoint(new Vector3(x, b.min.y, z));
            var hit = Physics.RaycastAll(p + Vector3.up * 0.3f, Vector3.down, 0.8f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance)
                .FirstOrDefault(h => !IsBed(h.collider, bed) && Loose(h.collider.transform, hut) == null);
            if (hit.collider == null) { gaps.Add("none"); bad = true; continue; }
            float g = bottom - hit.point.y; gaps.Add($"{g * 100f:+0.0;-0.0} cm");
            if (Mathf.Abs(g) > 0.03f) bad = true;
        }
        log.Add($"{hut.name}: {(bad ? "WARNING " : "")}floor under the corners: bottom minus floor {string.Join(", ", gaps)}");
    }

    // ---- helpers ------------------------------------------------------------------------------------------------------
    static bool Hits(OBox b, Bounds wb)
    {
        // the world AABB's corners into the box's frame -> an AABB there, against the box
        var inv = Quaternion.Inverse(b.r); Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
        for (int i = 0; i < 8; i++)
        {
            var c = new Vector3((i & 1) == 0 ? wb.min.x : wb.max.x, (i & 2) == 0 ? wb.min.y : wb.max.y, (i & 4) == 0 ? wb.min.z : wb.max.z);
            var l = inv * (c - b.c); lo = Vector3.Min(lo, l); hi = Vector3.Max(hi, l);
        }
        return lo.x < b.half.x && hi.x > -b.half.x && lo.y < b.half.y && hi.y > -b.half.y && lo.z < b.half.z && hi.z > -b.half.z;
    }

    static Bounds? RBounds(Transform t)
    {
        Bounds? bb = null;
        foreach (var r in t.GetComponentsInChildren<Renderer>(false))
        {
            if (r is ParticleSystemRenderer || !r.enabled) continue;
            if (bb.HasValue) { var x = bb.Value; x.Encapsulate(r.bounds); bb = x; } else bb = r.bounds;
        }
        return bb;
    }

    static Vector3 Centre(Transform t) { var b = RBounds(t); return b.HasValue ? b.Value.center : t.position; }

    static string Names(List<Transform> cl) => string.Join(" + ", cl.Select(c => c.name));

    static string Path(Transform t, Transform hut)
    {
        var n = new List<string>();
        for (var p = t; p != null && p != hut; p = p.parent) n.Add(p.name);
        n.Reverse(); return (hut == null || t.IsChildOf(hut) ? "" : "(outside) ") + string.Join("/", n);
    }

    // null every serialized reference to the old bed (its GameObject or components) before it goes
    static int Scrub(GameObject dying)
    {
        var set = new HashSet<Object>();
        foreach (var t in dying.GetComponentsInChildren<Transform>(true)) { set.Add(t.gameObject); foreach (var c in t.GetComponents<Component>()) if (c != null) set.Add(c); }
        int n = 0;
        foreach (var mb in Object.FindObjectsOfType<MonoBehaviour>(true))
        {
            if (mb == null || set.Contains(mb)) continue;
            if (mb is UdonSharpBehaviour usb)
            {
                bool changed = false;
                var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                foreach (var f in usb.GetType().GetFields(flags))
                {
                    if (typeof(Object).IsAssignableFrom(f.FieldType))
                    {
                        var v = f.GetValue(usb) as Object;
                        if (v != null && set.Contains(v)) { f.SetValue(usb, null); changed = true; n++; }
                    }
                    else if (f.FieldType.IsArray && typeof(Object).IsAssignableFrom(f.FieldType.GetElementType()))
                    {
                        var arr = f.GetValue(usb) as System.Array; if (arr == null) continue;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            var o = arr.GetValue(i) as Object;
                            if (o != null && set.Contains(o)) { arr.SetValue(null, i); changed = true; n++; }
                        }
                    }
                }
                if (changed) { UdonSharpEditorUtility.CopyProxyToUdon(usb); EditorUtility.SetDirty(usb); log.Add($"  {Path(usb.transform, null)}.{usb.GetType().Name} referenced the old bed: nulled"); }
                continue;
            }
            var so = new SerializedObject(mb); var it = so.GetIterator(); bool ch = false; bool enter = true;
            while (it.Next(enter))
            {
                // skip into arrays of plain data (Udon's serialized bytes) and strings: only object references matter
                enter = it.propertyType != SerializedPropertyType.String && !(it.isArray && !it.arrayElementType.StartsWith("PPtr"));
                if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                var v = it.objectReferenceValue;
                if (v != null && set.Contains(v)) { it.objectReferenceValue = null; ch = true; n++; }
            }
            if (ch) { so.ApplyModifiedProperties(); log.Add($"  {Path(mb.transform, null)}.{mb.GetType().Name} referenced the old bed: nulled"); }
        }
        return n;
    }

    // ---- material: Campsite/Prop Fade from <key>_albedo.jpg / _normal.jpg / _ms.png (R metal, G occlusion, A smooth) -
    static void Tex(string path, bool normal, bool linear, int max)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter; if (ti == null) { log.Add("WARNING texture not imported: " + path); return; }
        bool ch = false;
        if (normal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ch = true; }
        if (linear && ti.sRGBTexture) { ti.sRGBTexture = false; ch = true; }
        if (!ti.streamingMipmaps) { ti.streamingMipmaps = true; ch = true; }
        if (ti.maxTextureSize != max || !ti.crunchedCompression || ti.compressionQuality != 50 || ti.textureCompression != TextureImporterCompression.Compressed)
        { ti.maxTextureSize = max; ti.crunchedCompression = true; ti.compressionQuality = 50; ti.textureCompression = TextureImporterCompression.Compressed; ch = true; }
        if (ch) ti.SaveAndReimport();
    }

    static Material BedMat(string key)
    {
        string dir = FurnDir + key + "/", path = dir + key + ".mat";
        string a = dir + key + "_albedo.jpg", n = dir + key + "_normal.jpg", ms = dir + key + "_ms.png";
        Tex(a, false, false, 1024); Tex(n, true, true, 1024); Tex(ms, false, true, 1024);
        var sh = Shader.Find(FadeShader); if (sh == null) { sh = Shader.Find("Standard"); log.Add("WARNING shader " + FadeShader + " not found: Standard"); }
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh; m.enableInstancing = true; m.color = Color.white;
        m.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(a);
        m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(n)); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP");
        var mst = AssetDatabase.LoadAssetAtPath<Texture2D>(ms);
        m.SetTexture("_MetallicGlossMap", mst); m.EnableKeyword("_METALLICGLOSSMAP"); m.SetFloat("_GlossMapScale", 1f);
        m.SetTexture("_OcclusionMap", mst); m.SetFloat("_OcclusionStrength", 1f); m.EnableKeyword("_PROPFADE_OCCLUSION");
        if (m.mainTexture == null || mst == null) log.Add($"{key}: WARNING textures missing in {dir}");
        EditorUtility.SetDirty(m);
        return m;
    }
}
