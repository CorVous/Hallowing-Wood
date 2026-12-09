using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// Round 9 world notes (Cor's VR test 12-03 09:29 + 09:50, triage round 7), edited in place on the open scene
// (Assets/Campsite/TestForestVRC.unity). Idempotent: a second run finds everything done and changes nothing (the fire
// rings are made once, from the scanned pits they replace). Does not save the scene.
//  #1  park signs: every wooden-post road sign's face sat 17 cm in front of its posts (CampsiteRoadProps.Sign put the
//      face at z -0.17, the posts are 10-20 cm thick at z 0): the face now rests on the posts' front (Sign_walkin by the
//      bus, the site numbers, entrance, host)
//  #2  hung buckets (LoreKit/TreeBuckets, LoreKit/CabinBuckets) hang the way gravity hangs them: bail straight up from
//      the bucket's lugs to the nail, the bucket straight under it; the nail (a 1.2 cm spike) now reaches out from the
//      bark / wall / post to the bail's top. Buckets, mounds and boxes stay where they are.
//  #3  the cart (Placeholders/PH_wagon, CampCart): stood again on its wheels on the ground under them, axle across the
//      ground, shafts resting on the ground ahead (level on flat ground); the handle back on the crossbar
//  #4  Placeholders/PH_coal (the cardboard box and the black balls) removed
//  #5  Placeholders/PH_fire_starter (the small red block) removed
//  #6  the inner tube grabs by the tube: its box collider (R6World) becomes a ring of 12 capsules along the tube
//  #7  Placeholders/SCAN_pan and Placeholders/SCAN_speaker (the stray pan and boombox by the shack) removed; the real
//      boomboxes (BuildingsKit/Woodshed/Supply/Tapes, PierCabin/R8Tape) and CookingKit/Skillet are not touched
//  #8  fire pits: every instance of the scanned stone_fire_pit (the camp's, the 15 sites' and the host's) is replaced
//      by a ring of whole Poly Haven rocks (Namaqualand Rocks 01 + Boulders 01, CC0, decimated in Blender:
//      Assets/Campsite/Props/FireRing) around an ash bed; the fire kit's 8 loose rocks (CampfireKit/Kit/rock_N, also
//      cut from the scan) get the same whole rocks. FireManager.pitPos / pitRadius / rocks stay as they were.
//  #32 the walk-in camp's shed bucket (LoreKit/CabinBuckets/CabinBucket_Woodshed + Post_Woodshed, its dig site
//      LoreKit/DigSites/Dig_CabinBucket_Woodshed with its box, note and tape) removed, out of FireShovel.sites,
//      PickupGroundWatch.all and CassetteHub.tapes (tape ids renumbered); any other cabin bucket within RoadsideM of a
//      road goes the same way (none expected: R7Dig skipped those within 15 m)
//  #33 the campground registration board: Roads/RoadProps/Kiosk and the "Campground Registration" sign
//      Roads/RoadProps/Sign_registration removed (the bear-proof trash bin stays)
public static class R9World
{
    const int PickupLayer = 13;
    const float NailR = 0.012f;
    const float RoadsideM = 20f;
    const string RingDir = "Assets/Campsite/Props/FireRing/";
    const string RingGen = RingDir + "Generated/";
    const string PitPrefab = "Assets/Campsite/Generated/stone_fire_pit.prefab";
    static readonly LayerMask GroundMask = 1 | (1 << 11) | (1 << 23);
    static readonly List<string> log = new List<string>();

    [MenuItem("Campsite/Patches/R9World (round 9 world notes)")]
    static void Menu() { Apply(); }

    public static string Apply()
    {
        log.Clear();
        var scene = EditorSceneManager.GetActiveScene();
        Step("#1 signs", Signs);
        Step("#4 #5 #7 placeholders", Placeholders);
        Step("#32 woodshed bucket", ShedBucket);
        Step("#2 buckets", Buckets);
        Step("#3 cart", Cart);
        Step("#6 inner tube", InnerTube);
        Step("#8 fire rings", FireRings);
        Step("#33 registration", Registration);
        EditorSceneManager.MarkSceneDirty(scene);
        string s = "[R9World] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static void Step(string what, System.Action a)
    {
        try { a(); Physics.SyncTransforms(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); }
    }

    // ---- helpers ------------------------------------------------------------------------------------------------------
    static GameObject FindPath(string path)
    {
        var parts = path.Split('/');
        foreach (var r in EditorSceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (r.name != parts[0]) continue;
            var t = r.transform;
            for (int i = 1; i < parts.Length && t != null; i++) t = t.Find(parts[i]);
            if (t != null) return t.gameObject;
        }
        return null;
    }

    static Bounds LocalBounds(Transform root, IEnumerable<Renderer> rs)
    {
        bool any = false; var lb = new Bounds();
        foreach (var r in rs)
        {
            var b = r.bounds;
            for (int k = 0; k < 8; k++)
            {
                var p = root.InverseTransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)));
                if (!any) { lb = new Bounds(p, Vector3.zero); any = true; } else lb.Encapsulate(p);
            }
        }
        return lb;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-8f ? v.normalized : Vector3.forward; }

    static Terrain terrain;
    static float TerrainY(Vector3 p)
    {
        if (terrain == null) { terrain = Terrain.activeTerrain; if (terrain == null) terrain = Object.FindObjectOfType<Terrain>(); }
        return terrain != null ? terrain.SampleHeight(p) + terrain.transform.position.y : float.NaN;
    }

    // Remove a scene object and every U# reference into it. Arrays of HeldGhost (the ground watch), DigSite (the shovels)
    // and CassetteTape (the hub; ids renumbered after) lose the slot; any other array keeps its length (parallel arrays
    // stay aligned) with the slot nulled; single fields are nulled.
    static readonly System.Type[] Shrink = { typeof(HeldGhost), typeof(DigSite), typeof(CassetteTape) };
    static int Remove(GameObject dying, string label)
    {
        if (dying == null) return 0;
        var set = new HashSet<Object>();
        foreach (var t in dying.GetComponentsInChildren<Transform>(true)) { set.Add(t.gameObject); foreach (var c in t.GetComponents<Component>()) if (c != null) set.Add(c); }
        int n = 0; bool tapes = false;
        var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var who = new List<string>();
        foreach (var b in Object.FindObjectsOfType<UdonSharpBehaviour>(true))
        {
            if (b == null || set.Contains(b)) continue;
            bool changed = false;
            foreach (var f in b.GetType().GetFields(flags))
            {
                if (typeof(Object).IsAssignableFrom(f.FieldType))
                {
                    var v = f.GetValue(b) as Object;
                    if (v != null && set.Contains(v)) { f.SetValue(b, null); changed = true; n++; }
                }
                else if (f.FieldType.IsArray && typeof(Object).IsAssignableFrom(f.FieldType.GetElementType()))
                {
                    var arr = f.GetValue(b) as System.Array; if (arr == null) continue;
                    var et = f.FieldType.GetElementType();
                    bool shrink = Shrink.Contains(et);
                    bool hit = false; var keep = new List<object>();
                    for (int i = 0; i < arr.Length; i++)
                    {
                        var o = arr.GetValue(i) as Object;
                        if (o != null && set.Contains(o)) { hit = true; n++; if (!shrink) keep.Add(null); }
                        else keep.Add(arr.GetValue(i));
                    }
                    if (!hit) continue;
                    var na = System.Array.CreateInstance(et, keep.Count);
                    for (int i = 0; i < keep.Count; i++) na.SetValue(keep[i], i);
                    f.SetValue(b, na); changed = true;
                    if (et == typeof(CassetteTape)) tapes = true;
                }
            }
            if (changed) { UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b); who.Add(b.name + "." + b.GetType().Name); }
        }
        Object.DestroyImmediate(dying);
        if (tapes)
            foreach (var hub in Object.FindObjectsOfType<CassetteHub>(true))
            {
                if (hub.tapes == null) continue;
                for (int k = 0; k < hub.tapes.Length; k++)
                    if (hub.tapes[k] != null && hub.tapes[k].id != k) { hub.tapes[k].id = k; UdonSharpEditorUtility.CopyProxyToUdon(hub.tapes[k]); EditorUtility.SetDirty(hub.tapes[k]); }
            }
        log.Add($"  removed {label}" + (n > 0 ? $" ({n} references dropped: {string.Join(", ", who.Distinct())})" : "") + (tapes ? ", tape ids renumbered" : ""));
        return 1;
    }

    // ================================================================================================================
    // #1 the park signs' faces onto their posts
    // ================================================================================================================
    static void Signs()
    {
        var rp = FindPath("Roads/RoadProps");
        if (rp == null) { log.Add("#1 WARNING no Roads/RoadProps"); return; }
        int signs = 0, faces = 0; float maxGap = 0f;
        foreach (Transform s in rp.transform)
        {
            if (!s.name.StartsWith("Sign_")) continue;
            // wooden park posts carry a box collider; the metal road-sign posts have none
            var posts = s.Cast<Transform>().Where(c => c.name == "post" && c.GetComponent<BoxCollider>() != null).ToList();
            if (posts.Count == 0) continue;
            float z = -posts.Max(p => Mathf.Abs(p.localScale.z)) * 0.5f - 0.002f;   // the sign mesh's back is at its z 0
            bool any = false;
            foreach (Transform f in s)
            {
                if (f.name == "post" || f.GetComponent<MeshFilter>() == null) continue;
                var lp = f.localPosition;
                if (Mathf.Abs(lp.z - z) < 1e-4f) continue;
                maxGap = Mathf.Max(maxGap, Mathf.Abs(lp.z - z));
                f.localPosition = new Vector3(lp.x, lp.y, z); EditorUtility.SetDirty(f); faces++; any = true;
            }
            if (any) signs++;
        }
        log.Add(faces > 0 ? $"#1 {faces} sign faces on {signs} wooden-post signs moved back onto their posts (gap was up to {maxGap * 100f:F0} cm)" : "#1 sign faces already on their posts");
    }

    // ================================================================================================================
    // #4 #5 #7 leftover placeholders
    // ================================================================================================================
    static void Placeholders()
    {
        int n = 0;
        foreach (var p in new[] { "Placeholders/PH_coal", "Placeholders/PH_fire_starter", "Placeholders/SCAN_pan", "Placeholders/SCAN_speaker" })
        {
            var g = FindPath(p);
            if (g == null) continue;
            n += Remove(g, p);
        }
        if (n == 0) log.Add("#4 #5 #7 placeholders already gone");
        else log.Add($"#4 #5 #7 {n} placeholders removed (cardboard box + balls, red block, stray pan, stray boombox)");
    }

    // ================================================================================================================
    // #32 no bucket at the walk-in camp's shed nor by a road
    // ================================================================================================================
    static float RoadDist(float x, float z)
    {
        float m = CampsiteRoads.Edge(x, z);
        foreach (var r in CampsiteRoads.Roads) m = Mathf.Min(m, r.line.Dist(x, z) - r.half);
        return m;
    }

    static void ShedBucket()
    {
        var kit = FindPath("LoreKit");
        if (kit == null) { log.Add("#32 WARNING no LoreKit"); return; }
        var cb = kit.transform.Find("CabinBuckets"); var ds = kit.transform.Find("DigSites");
        var gone = new List<string>(); var kept = new List<string>();
        var cabins = new List<string>();
        if (cb != null)
            foreach (Transform t in cb)
                if (t.name.StartsWith("CabinBucket_")) cabins.Add(t.name.Substring("CabinBucket_".Length));
        if (!cabins.Contains("Woodshed") && (ds == null || ds.Find("Dig_CabinBucket_Woodshed") == null) && (cb == null || cb.Find("Post_Woodshed") == null)) gone.Add("(Woodshed already gone)");
        else if (!cabins.Contains("Woodshed")) cabins.Add("Woodshed");
        foreach (var cabin in cabins)
        {
            var bucket = cb != null ? cb.Find("CabinBucket_" + cabin) : null;
            var at = bucket != null ? bucket.position : Vector3.zero;
            float road = bucket != null ? RoadDist(at.x, at.z) : 0f;
            bool go = cabin == "Woodshed" || road <= RoadsideM;
            if (!go) { kept.Add($"{cabin} ({(road >= 90f ? "over 20" : road.ToString("F0"))} m from a road)"); continue; }
            Remove(bucket != null ? bucket.gameObject : null, "LoreKit/CabinBuckets/CabinBucket_" + cabin);
            var post = cb != null ? cb.Find("Post_" + cabin) : null; Remove(post != null ? post.gameObject : null, "LoreKit/CabinBuckets/Post_" + cabin);
            var dig = ds != null ? ds.Find("Dig_CabinBucket_" + cabin) : null; Remove(dig != null ? dig.gameObject : null, "LoreKit/DigSites/Dig_CabinBucket_" + cabin + " (mound, box, note, tape)");
            gone.Add(cabin + (cabin == "Woodshed" ? " (Cor)" : $" ({road:F0} m from a road)"));
        }
        log.Add($"#32 cabin buckets removed: {string.Join(", ", gone)}; kept (away from roads): {(kept.Count > 0 ? string.Join(", ", kept) : "none")}");
    }

    // ================================================================================================================
    // #2 the hung buckets hang straight
    // ================================================================================================================
    static void Buckets()
    {
        var kit = FindPath("LoreKit");
        if (kit == null) { log.Add("#2 WARNING no LoreKit"); return; }
        int done = 0, already = 0; var notes = new List<string>(); float maxLen = 0f;
        foreach (var boxName in new[] { "TreeBuckets", "CabinBuckets" })
        {
            var box = kit.transform.Find(boxName);
            if (box == null) { notes.Add("no LoreKit/" + boxName); continue; }
            foreach (Transform h in box)
            {
                if (!h.name.StartsWith("HungBucket_") && !h.name.StartsWith("CabinBucket_")) continue;
                var bucket = h.Find("bucket"); var bail = bucket != null ? bucket.Find("bail") : null; var nail = h.Find("nail");
                if (bail == null || nail == null) { notes.Add(h.name + ": no bail or nail"); continue; }
                var bmf = bail.GetComponent<MeshFilter>();
                float reach = (bmf != null && bmf.sharedMesh != null ? bmf.sharedMesh.bounds.max.y : 0.224f) - 0.008f;   // the bail's inner top over its pivot
                var pivot = h.InverseTransformPoint(bail.position);   // the lug axis' middle, holder space
                float yNail = pivot.y + reach - 0.0045f;
                bool upright = Quaternion.Angle(bail.localRotation, Quaternion.identity) < 0.05f;
                if (upright && Mathf.Abs(nail.localPosition.y - yNail) < 0.002f) { already++; continue; }
                // the nail's end in the bark / wall / post: kept, 3 cm deeper (the bark there is 15 cm higher than before)
                var inner = h.InverseTransformPoint(nail.position - nail.up * nail.lossyScale.y);
                foreach (var bn in new[] { "bail", "bail_lod1" }) { var b = bucket.Find(bn); if (b != null) { b.localRotation = Quaternion.identity; EditorUtility.SetDirty(b); } }
                float z0 = Mathf.Min(inner.z, pivot.z - 0.05f) - 0.03f, z1 = pivot.z + 0.018f;
                nail.localRotation = Quaternion.Euler(90f, 0f, 0f);   // its length (+y) along the holder's +z, away from the bark
                nail.localPosition = new Vector3(pivot.x, yNail, (z0 + z1) * 0.5f);
                nail.localScale = new Vector3(NailR, (z1 - z0) * 0.5f, NailR);
                EditorUtility.SetDirty(nail);
                maxLen = Mathf.Max(maxLen, z1 - z0);
                var lg = h.GetComponent<LODGroup>(); if (lg != null) lg.RecalculateBounds();
                done++;
            }
        }
        log.Add($"#2 {done} hung buckets now hang straight (bail up, nail to the bail's top, longest nail {maxLen * 100f:F0} cm), {already} already straight" + (notes.Count > 0 ? "; " + string.Join("; ", notes) : ""));
    }

    // ================================================================================================================
    // #3 the cart on its wheels
    // ================================================================================================================
    static float Ground(Vector3 p, float refY, Collider[] own)
    {
        float best = float.NaN;
        foreach (var h in Physics.RaycastAll(new Vector3(p.x, refY + 1.0f, p.z), Vector3.down, 4f, GroundMask, QueryTriggerInteraction.Ignore))
        {
            if (own.Contains(h.collider) || h.normal.y < 0.3f) continue;
            if (float.IsNaN(best) || h.point.y > best) best = h.point.y;
        }
        if (float.IsNaN(best)) best = TerrainY(p);
        return best;
    }

    static void Cart()
    {
        var ph = FindPath("Placeholders/PH_wagon"); var hg = FindPath("Placeholders/PH_wagon_handle");
        var cc = hg != null ? hg.GetComponent<CampCart>() : null;
        if (ph == null || cc == null) { log.Add("#3 WARNING no Placeholders/PH_wagon or no CampCart on PH_wagon_handle"); return; }
        var root = ph.transform;
        var own = ph.GetComponentsInChildren<Collider>(true).Concat(hg.GetComponentsInChildren<Collider>(true)).ToArray();
        Physics.SyncTransforms();
        var fwd = Flat(root.forward); var right = Vector3.Cross(Vector3.up, fwd).normalized;
        var at = root.position; float r = cc.wheelRadius, half = cc.halfTrack;
        float gl = Ground(at - right * half, at.y - r, own), gr = Ground(at + right * half, at.y - r, own);
        if (float.IsNaN(gl) || float.IsNaN(gr)) { log.Add("#3 WARNING no ground under the cart's wheels: not moved"); return; }
        var na = new Vector3(at.x, (gl + gr) * 0.5f + r, at.z);
        var ax = (right * 2f * half + Vector3.up * (gr - gl)).normalized;
        var q = Quaternion.LookRotation(fwd, Vector3.Cross(fwd, ax));
        // the shafts' ends rest on the ground ahead (CampCart.RestLift)
        float lift = 0f;
        float tipG = Ground(na + fwd * cc.tipLocal.z, na.y - r, own);
        if (!float.IsNaN(tipG))
        {
            float tr = cc.tipLocal.magnitude, phiT = Mathf.Atan2(cc.tipLocal.y, cc.tipLocal.z);
            lift = Mathf.Clamp((Mathf.Asin(Mathf.Clamp((tipG - na.y) / tr, -1f, 1f)) - phiT) * Mathf.Rad2Deg, -25f, 25f);
        }
        var nr = q * Quaternion.AngleAxis(-lift, Vector3.right);
        float moved = (na - at).magnitude, turned = Quaternion.Angle(nr, root.rotation);
        string before = $"axle {at.y:F3}, roll {Vector3.SignedAngle(Flat(root.right), root.right, root.forward):F1}, pitch {-Mathf.Asin(Mathf.Clamp(root.forward.y, -1f, 1f)) * Mathf.Rad2Deg:F1}";
        if (moved < 0.002f && turned < 0.2f) { log.Add($"#3 cart already on its wheels ({before}; wheels' ground {gl:F3} / {gr:F3})"); return; }
        root.SetPositionAndRotation(na, nr); EditorUtility.SetDirty(root);
        hg.transform.SetPositionAndRotation(root.TransformPoint(cc.gripLocal), root.rotation); EditorUtility.SetDirty(hg.transform);
        Physics.SyncTransforms();
        // the body box's bottom corners against the ground (report only)
        string sunk = "";
        if (cc.body is BoxCollider bc)
        {
            float worst = 0f;
            for (int k = 0; k < 4; k++)
            {
                var c = bc.center + Vector3.Scale(bc.size * 0.5f, new Vector3((k & 1) == 0 ? -1 : 1, -1, (k & 2) == 0 ? -1 : 1));
                var w = root.TransformPoint(c); float g = Ground(w, w.y, own);
                if (!float.IsNaN(g)) worst = Mathf.Max(worst, g - w.y);
            }
            if (worst > 0.01f) sunk = $"; NOTE the body box's lowest corner is {worst * 100f:F0} cm under the ground (the wheels decide its height)";
        }
        log.Add($"#3 cart stood on its wheels: was {before}; now axle {na.y:F3} (wheels' ground {gl:F3} / {gr:F3}), roll {Mathf.Atan2(gr - gl, 2f * half) * Mathf.Rad2Deg:F1}, shafts {lift:F1} deg (moved {moved * 100f:F0} cm, turned {turned:F1} deg), handle on the crossbar{sunk}");
    }

    // ================================================================================================================
    // #6 the inner tube grabs by the tube
    // ================================================================================================================
    const int TubeCaps = 12;
    static void InnerTube()
    {
        var g = FindPath("Placeholders/PH_innertube");
        if (g == null) { log.Add("#6 WARNING no Placeholders/PH_innertube"); return; }
        var tube = g.transform.Find("tube"); var tr = tube != null ? tube.GetComponent<Renderer>() : null;
        if (tr == null) { log.Add("#6 WARNING no PH_innertube/tube renderer"); return; }
        var old = g.transform.Find("grab_ring");
        var lb = LocalBounds(g.transform, new[] { tr });
        float minor = lb.extents.y, major = Mathf.Min(lb.extents.x, lb.extents.z) - minor;
        if (major < minor * 0.8f) { log.Add($"#6 WARNING the tube is not a flat ring in its own space ({lb.size}): collider kept"); return; }
        int removed = 0;
        foreach (var c in g.GetComponents<Collider>()) { Object.DestroyImmediate(c); removed++; }
        if (old != null) Object.DestroyImmediate(old.gameObject);
        var ring = new GameObject("grab_ring"); ring.layer = PickupLayer;
        ring.transform.SetParent(g.transform, false); ring.transform.localPosition = lb.center;
        var caps = new List<Collider>();
        float chord = 2f * major * Mathf.Sin(Mathf.PI / TubeCaps);
        for (int i = 0; i < TubeCaps; i++)
        {
            float a = i * 2f * Mathf.PI / TubeCaps;
            var s = new GameObject("grab_" + i); s.layer = PickupLayer;
            s.transform.SetParent(ring.transform, false);
            s.transform.localPosition = new Vector3(Mathf.Cos(a) * major, 0f, Mathf.Sin(a) * major);
            s.transform.localRotation = Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f);   // its +z along the ring's tangent
            var cap = s.AddComponent<CapsuleCollider>(); cap.direction = 2; cap.radius = minor; cap.height = chord + 2f * minor;
            caps.Add(cap);
        }
        var hg = g.GetComponent<HeldGhost>();
        if (hg != null) { hg.solid = caps.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(hg); EditorUtility.SetDirty(hg); }
        log.Add($"#6 inner tube: {removed} box collider(s) -> {TubeCaps} capsules along the tube (ring {major * 2f:F2} m across, tube {minor * 2f:F2} m thick), HeldGhost.solid {(hg != null ? "rewired" : "MISSING")}");
    }

    // ================================================================================================================
    // #8 fire rings of whole rocks
    // ================================================================================================================
    static readonly string[] RockNames = { "ringrock_a0", "ringrock_b0", "ringrock_a1", "ringrock_a2", "ringrock_b1", "ringrock_a3" };
    static Dictionary<string, Mesh> rocks0, rocks1;
    static Material matA, matB, matAsh;
    static Mesh ashMesh;

    static Material RockMat(string name)
    {
        string path = RingDir + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Campsite/Prop Fade")); AssetDatabase.CreateAsset(m, path); }
        m.shader = Shader.Find("Campsite/Prop Fade");
        m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(RingDir + name + "_albedo.jpg")); m.color = Color.white;
        var nrm = AssetDatabase.LoadAssetAtPath<Texture2D>(RingDir + name + "_normal.jpg");
        if (nrm != null) { m.SetTexture("_BumpMap", nrm); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP"); }
        m.SetFloat("_Glossiness", 0.15f); m.SetFloat("_Metallic", 0f);
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    static bool RingAssets()
    {
        string fbx = RingDir + "fire_ring_rocks.fbx";
        var mi = AssetImporter.GetAtPath(fbx) as ModelImporter;
        if (mi == null) { log.Add("#8 WARNING " + fbx + " not imported: no fire rings"); return false; }
        if (mi.materialImportMode != ModelImporterMaterialImportMode.None || !mi.isReadable || mi.importAnimation || mi.importCameras || mi.importLights || mi.meshCompression != ModelImporterMeshCompression.Off)
        {
            mi.materialImportMode = ModelImporterMaterialImportMode.None; mi.isReadable = true; mi.importAnimation = false; mi.importCameras = false; mi.importLights = false;
            mi.meshCompression = ModelImporterMeshCompression.Off; mi.SaveAndReimport();
        }
        foreach (var n in new[] { "fr_rocks_a_normal.jpg", "fr_rocks_b_normal.jpg" })
        {
            var ti = AssetImporter.GetAtPath(RingDir + n) as TextureImporter;
            if (ti != null && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); }
        }
        var meshes = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Mesh>().ToList();
        rocks0 = new Dictionary<string, Mesh>(); rocks1 = new Dictionary<string, Mesh>();
        foreach (var n in RockNames)
        {
            var m0 = meshes.FirstOrDefault(m => m.name == n); var m1 = meshes.FirstOrDefault(m => m.name == n + "_lod1");
            if (m0 == null) { log.Add($"#8 WARNING {n} not in {fbx}: no fire rings"); return false; }
            rocks0[n] = m0; rocks1[n] = m1 != null ? m1 : m0;
        }
        // Blender: origin at each rock's bottom centre, up = Unity +y (bake_space_transform). Check one.
        var b = rocks0["ringrock_b0"].bounds;
        if (b.min.y < -0.02f || b.size.y > Mathf.Max(b.size.x, b.size.z)) log.Add($"#8 WARNING ringrock_b0 bounds {b.min} .. {b.max}: the FBX's up axis looks wrong (expected y from 0, flattest)");
        matA = RockMat("fr_rocks_a"); matB = RockMat("fr_rocks_b");
        matAsh = AssetDatabase.LoadAssetAtPath<Material>("Assets/CampfireTent/Generated/cf_k_ash.mat");
        ashMesh = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/CampfireTent/Generated/cf_mound.asset");
        if (!AssetDatabase.IsValidFolder(RingGen.TrimEnd('/'))) AssetDatabase.CreateFolder(RingDir.TrimEnd('/'), "Generated");
        return true;
    }

    static Mesh SaveMesh(Mesh m, string name)
    {
        string path = RingGen + name + ".asset";
        var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (old == null) { AssetDatabase.CreateAsset(m, path); return m; }
        old.Clear(); EditorUtility.CopySerialized(m, old); old.name = name; Object.DestroyImmediate(m); EditorUtility.SetDirty(old);
        return old;
    }

    static int Hash(string s) { unchecked { int h = 17; foreach (char c in s) h = h * 31 + c; return h & 0x7fffffff; } }

    // the rocks of one ring, ring-root space; returns the ring's LOD0 / LOD1 meshes (submesh 0 rocks a, 1 boulders b)
    static void BuildRing(string name, Vector3 centre, float s, out Mesh lod0, out Mesh lod1, out int count, out float rc)
    {
        float ro = 0.724f * s;                 // the scan's outer radius (1.449 m across at scale 1)
        rc = ro - 0.14f * s;                   // the rocks' middles
        count = Mathf.Max(7, Mathf.RoundToInt(2f * Mathf.PI * rc / (0.31f * s)));
        var rnd = new System.Random(Hash(name));
        float R() => (float)rnd.NextDouble();
        var a0 = new List<CombineInstance>(); var b0 = new List<CombineInstance>(); var a1 = new List<CombineInstance>(); var b1 = new List<CombineInstance>();
        float turn0 = R() * 360f;
        for (int k = 0; k < count; k++)
        {
            string n = RockNames[(k + (int)(R() * 2f)) % RockNames.Length];
            var mesh = rocks0[n]; var mb = mesh.bounds;
            bool longX = mb.size.x >= mb.size.z;
            float L = (0.28f + 0.07f * R()) * s;
            float sc = L / Mathf.Max(mb.size.x, mb.size.z);
            sc = Mathf.Min(sc, 0.22f * s / Mathf.Max(mb.size.y, 0.01f));   // no rock taller than 22 cm (at scale 1)
            float a = (turn0 + k * 360f / count + (R() - 0.5f) * 8f) * Mathf.Deg2Rad;
            var radial = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)); var tangent = new Vector3(-radial.z, 0f, radial.x);
            var pos = radial * (rc + (R() - 0.5f) * 0.04f * s);
            // its long side along the ring, a little yaw, a lean in or out
            var yaw = Quaternion.LookRotation(longX ? -radial : tangent, Vector3.up);   // looking along -radial its +x is the tangent
            var rot = Quaternion.AngleAxis((R() - 0.5f) * 24f, Vector3.up) * yaw * Quaternion.Euler((R() - 0.5f) * 10f, R() < 0.5f ? 0f : 180f, (R() - 0.5f) * 10f);
            // seated: the lowest ground under its long side, a fifth of its height under it
            var wp = centre + pos;
            float half = L * 0.5f, gy = Mathf.Min(TerrainY(wp), Mathf.Min(TerrainY(wp + tangent * half), TerrainY(wp - tangent * half)));
            float h = mb.size.y * sc;
            pos.y = gy - centre.y - 0.2f * h;
            var mtx = Matrix4x4.TRS(pos, rot, Vector3.one * sc);
            bool isB = n.Contains("_b");
            (isB ? b0 : a0).Add(new CombineInstance { mesh = mesh, transform = mtx });
            (isB ? b1 : a1).Add(new CombineInstance { mesh = rocks1[n], transform = mtx });
        }
        lod0 = Join(a0, b0, name + "_lod0"); lod1 = Join(a1, b1, name + "_lod1");
    }

    static Mesh Join(List<CombineInstance> a, List<CombineInstance> b, string name)
    {
        var parts = new List<CombineInstance>();
        foreach (var g in new[] { a, b })
        {
            var m = new Mesh { indexFormat = IndexFormat.UInt32 };
            if (g.Count > 0) m.CombineMeshes(g.ToArray(), true, true);
            parts.Add(new CombineInstance { mesh = m, transform = Matrix4x4.identity });
        }
        var outM = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
        outM.CombineMeshes(parts.ToArray(), false, false);
        // (no indexFormat change after CombineMeshes: it drops the index buffer)
        outM.RecalculateBounds();
        foreach (var p in parts) Object.DestroyImmediate(p.mesh);
        return SaveMesh(outM, name);
    }

    static void FireRings()
    {
        if (!RingAssets()) return;
        // the rings are built from the scanned pits they replace; once those are gone a run changes nothing
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PitPrefab);
        // the scanned pits still in the scene
        var pits = new List<GameObject>();
        foreach (var r in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            foreach (var t in r.GetComponentsInChildren<Transform>(true))
            {
                var g = t.gameObject;
                if (!PrefabUtility.IsAnyPrefabInstanceRoot(g)) continue;
                if (prefab != null ? PrefabUtility.GetCorrespondingObjectFromSource(g) != prefab : !g.name.Contains("fire_pit") && !g.name.EndsWith("_firering")) continue;
                pits.Add(g);
            }
        int made = 0, rebuilt = 0, far = 0, tris = 0; var gaps = new List<float>();
        string campLine = "";
        var jobs = new List<(string name, Transform parent, Vector3 c, float s, int layer, GameObject old)>();
        foreach (var p in pits)
        {
            var pos = p.transform.position;
            if (Mathf.Abs(pos.x) > 1000f || Mathf.Abs(pos.z) > 1000f) { far++; continue; }   // a stray copy far outside the map
            jobs.Add((p.name + "_rocks", p.transform.parent, pos, p.transform.lossyScale.x, p.layer, p));
        }
        foreach (var j in jobs)
        {
            var c = j.c; float ty = TerrainY(c);
            if (j.old != null && !float.IsNaN(ty)) gaps.Add(j.old.transform.position.y - ty);
            if (!float.IsNaN(ty)) c.y = ty;
            // an earlier run's ring of the same name: replaced
            if (j.parent != null) for (int i = j.parent.childCount - 1; i >= 0; i--) { var ch = j.parent.GetChild(i); if (ch.name == j.name && ch.gameObject != j.old) { Object.DestroyImmediate(ch.gameObject); rebuilt++; } }
            BuildRing(j.name, c, j.s, out var m0, out var m1, out int count, out float rc);
            var root = new GameObject(j.name); root.layer = j.layer;
            root.transform.SetParent(j.parent, false); root.transform.SetPositionAndRotation(c, Quaternion.identity); root.transform.localScale = Vector3.one;
            var mats = m0.subMeshCount > 1 ? new[] { matA, matB } : new[] { matA };
            var r0 = Part(root.transform, "rocks_lod0", m0, mats, ShadowCastingMode.On, j.layer);
            var r1 = Part(root.transform, "rocks_lod1", m1, mats, ShadowCastingMode.Off, j.layer);
            var lods0 = new List<Renderer> { r0 }; var lods1 = new List<Renderer> { r1 };
            if (ashMesh != null && matAsh != null)
            {   // the ash bed inside the ring (the Campfire's own ash still appears where a fire has burned)
                float bedR = rc - 0.15f * j.s;
                var bed = Part(root.transform, "ash_bed", ashMesh, new[] { matAsh }, ShadowCastingMode.Off, j.layer);
                bed.transform.localPosition = new Vector3(0f, 0.006f, 0f);
                bed.transform.localScale = new Vector3(bedR * 2f, 0.02f, bedR * 2f);
                bed.transform.localRotation = Quaternion.Euler(0f, Hash(j.name) % 360, 0f);
                lods0.Add(bed);
            }
            var lg = root.AddComponent<LODGroup>();
            lg.SetLODs(new[] { new LOD(0.02f, lods0.ToArray()), new LOD(0.005f, lods1.ToArray()) });
            lg.fadeMode = LODFadeMode.CrossFade; lg.animateCrossFading = true; lg.RecalculateBounds();
            if (j.old != null) Object.DestroyImmediate(j.old);
            made++; tris += m0.triangles.Length / 3;
            if (j.name.StartsWith("stone_fire_pit")) campLine = $"; camp ring {count} rocks at {rc:F2} m (outer {rc + 0.14f * j.s:F2} m)";
        }
        int kitRocks = KitRocks();
        var mgr = Object.FindObjectOfType<FireManager>(true);
        log.Add($"#8 {made} fire rings of whole rocks made ({tris / Mathf.Max(made, 1)} tris each at LOD0, + ash bed), {pits.Count - far} scanned pits replaced, {rebuilt} stale rings replaced, {far} far-away copy left alone" + campLine
                + (gaps.Count > 0 ? $"; the scans sat {gaps.Min():F2}..{gaps.Max():F2} m off the terrain" : "")
                + $"; {kitRocks} loose kit rocks now whole rocks"
                + (mgr != null ? $"; FireManager pit ({mgr.pitPos.x:F1}, {mgr.pitPos.z:F1}) r {mgr.pitRadius:F2}, {(mgr.rocks != null ? mgr.rocks.Length : 0)} rocks wired (unchanged)" : "; WARNING no FireManager"));
    }

    static Renderer Part(Transform parent, string name, Mesh mesh, Material[] mats, ShadowCastingMode shadows, int layer)
    {
        var g = new GameObject(name); g.layer = layer;
        g.transform.SetParent(parent, false);
        g.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = g.AddComponent<MeshRenderer>(); r.sharedMaterials = mats; r.shadowCastingMode = shadows; r.receiveShadows = true;
        return r;
    }

    // the fire kit's loose rocks (pickups the fire counts as a ring): the same whole rocks, each the size it was
    static int KitRocks()
    {
        var kit = FindPath("CampfireKit/Kit");
        if (kit == null) return 0;
        int n = 0;
        for (int i = 0; i < 32; i++)
        {
            var root = kit.transform.Find("rock_" + i); if (root == null) continue;
            var vis = root.Find("rock_" + i); var bc = root.GetComponent<BoxCollider>();
            var mf = vis != null ? vis.GetComponent<MeshFilter>() : null; var mr = vis != null ? vis.GetComponent<MeshRenderer>() : null;
            if (mf == null || mr == null || bc == null) continue;
            string nm = RockNames[(i * 5 + 1) % RockNames.Length];
            var mesh = rocks0[nm]; var b = mesh.bounds;
            float L = Mathf.Max(bc.size.x, bc.size.z);   // the old stone's long side (the collider fits it; this run keeps it)
            float sc = L / Mathf.Max(b.size.x, b.size.z);
            vis.localRotation = Quaternion.identity; vis.localScale = Vector3.one * sc; vis.localPosition = -b.center * sc;
            mf.sharedMesh = mesh; mr.sharedMaterials = new[] { nm.Contains("_b") ? matB : matA };
            bc.center = Vector3.zero; bc.size = b.size * sc;
            EditorUtility.SetDirty(vis); EditorUtility.SetDirty(mf); EditorUtility.SetDirty(mr); EditorUtility.SetDirty(bc);
            n++;
        }
        return n;
    }

    // ================================================================================================================
    // #33 the registration board
    // ================================================================================================================
    static void Registration()
    {
        int n = 0;
        foreach (var p in new[] { "Roads/RoadProps/Kiosk", "Roads/RoadProps/Sign_registration" })
        {
            var g = FindPath(p); if (g == null) continue;
            n += Remove(g, p);
        }
        log.Add(n > 0 ? $"#33 registration board removed ({n} objects: the kiosk and its Campground Registration sign; the trash bin stays)" : "#33 registration board already gone");
    }
}
