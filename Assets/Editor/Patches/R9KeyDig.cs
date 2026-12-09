using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// Round 33 (Cor 12-04 09:28 video 19:26-21:11, items #1 and #22): "How much digging do I have to do for this key? I seem
// to be shoveling a ton and I'm not able to see the key"; "there should not be a shovel by the fairy circle"; "half the
// mushrooms". Edits the open scene (Assets/Campsite/TestForestVRC.unity) in place after R7Dig (do NOT re-run R7Lore or
// R7Dig). Idempotent. Does not save.
// Why the key was never seen (from the scene and the 19:45-20:00 frames): R7Dig laid the key on the pit's FLOOR, 24 cm
// under the terrain, in lore_brass_pit (Prop Fade, metallic 0.85). Under the terrain the pit gets no light at all: the
// terrain's shadow covers it and the Light Volumes ambient sampled under the ground is black, so the pit drew as a black
// hole (frame 80) and a metallic key in it was black too. Also the zone was 1.25 m round the middle: a load dumped just
// beside the pit (where anyone dumps) was not a scoop, so most of the shovelling counted for nothing. And R7LoreFix had
// scaled the key's mesh x1.8 (it took the key for a mushroom), but not its collider or its bit marker (tip): the grab box
// covered only the middle of the key and the bit's end sat 4 cm inside the visible key.
//  1 the dig: zone radius 1.25 -> 0.8 m (load in the middle of the ring, dump anywhere past the pit's spoil = a scoop),
//    3 scoops instead of 4 (the pit and the spoil still grow each scoop)
//  2 the key: lies ON the pit's soil rim (the crest, the side away from the spoil pile, along the rim) when the last
//    scoop is done: in the open, lit like everything else. Held still there (DigLoot, kinematic) until first picked up.
//    Its own material lore_key_brass (lore_brass, a little less metallic, a faint warm glint so it reads in the dusk
//    forest; normal render queue). Collider and bit marker fitted to the visible (x1.8) mesh, collider 1 cm bigger
//    each way for an easy VR grab. LoreKey reach 0.14 m (lock opens by itself), Use within 0.6 m, desktop Use within
//    1.6 m of the head.
//  3 the pit's soil (lore_pit_soil) gets a faint emission so its walls read as soil, not a black hole
//  4 the ring's shovel (LoreKit/Shovel, 1.9 m from the ring) switched off (the tree-bucket shovels and the roadside one
//    stay; the ring is dug with one of those)
//  5 half the mushrooms: every second one round the ring (by angle) switched off (33 -> 17); their transforms are kept
public static class R9KeyDig
{
    const string Gen = "Assets/Lore/Generated/";
    const float ZoneRadius = 0.8f;
    const int Scoops = 3;
    static List<string> log;

    [MenuItem("Campsite/Patches/R9KeyDig (fairy ring key visible, half the mushrooms, no ring shovel)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        var ring = Find("LoreKit/FairyRing");
        if (ring == null) return Done("WARNING no LoreKit/FairyRing: nothing done");
        Step("key material", () => KeyMaterial(ring));
        Step("pit glow", PitGlow);
        Step("dig zone + key on the rim", () => KeyOnRim(ring));
        Step("ring shovel", RingShovel);
        Step("mushrooms", () => Mushrooms(ring));
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        return Done(null);
    }

    static string Done(string last)
    {
        if (last != null) log.Add(last);
        string s = "[R9KeyDig] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static void Step(string what, System.Action a)
    {
        try { a(); Physics.SyncTransforms(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); }
    }

    static Transform Find(string path)
    {
        var parts = path.Split('/');
        foreach (var r in EditorSceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (r.name != parts[0]) continue;
            var t = r.transform;
            for (int i = 1; i < parts.Length && t != null; i++) t = t.Find(parts[i]);
            if (t != null) return t;
        }
        return null;
    }

    static float TY(Vector3 p)
    {
        var t = Terrain.activeTerrain; if (t == null) t = Object.FindObjectOfType<Terrain>();
        return t == null ? -9999f : t.SampleHeight(p) + t.transform.position.y;
    }

    static void Push(UdonSharpBehaviour b) { if (b == null) return; UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b); }
    static void Pull(UdonSharpBehaviour b) { if (b != null) UdonSharpEditorUtility.CopyUdonToProxy(b); }

    // ================================================================================================================
    public static Material KeyBrass()
    {
        string path = Gen + "lore_key_brass.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            var src = AssetDatabase.LoadAssetAtPath<Material>(Gen + "lore_brass.mat");
            if (src == null) src = AssetDatabase.LoadAssetAtPath<Material>(Gen + "lore_brass_pit.mat");
            if (src == null) return null;
            m = new Material(src); AssetDatabase.CreateAsset(m, path);
        }
        m.renderQueue = -1;
        m.SetColor("_Color", new Color(0.86f, 0.66f, 0.33f));
        m.SetFloat("_Metallic", 0.6f); m.SetFloat("_Glossiness", 0.6f);
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", new Color(0.08f, 0.06f, 0.025f));
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    static void KeyMaterial(Transform ring)
    {
        var key = ring.Find("CabinKey");
        if (key == null) { log.Add("2 WARNING no FairyRing/CabinKey"); return; }
        var m = KeyBrass();
        if (m == null) { log.Add("2 WARNING lore_brass.mat missing: key keeps its material"); return; }
        int n = 0;
        foreach (var r in key.GetComponentsInChildren<MeshRenderer>(true)) { r.sharedMaterial = m; r.receiveShadows = true; n++; }
        AssetDatabase.SaveAssets();
        log.Add($"2 key material: {n} renderer(s) -> lore_key_brass (metallic 0.6, faint glint, render queue from the shader)");
        FitKey(key, log);
    }

    // the collider and the bit marker on the visible mesh (R7LoreFix scaled the mesh x1.8 and nothing else); LoreKey reach
    public static void FitKey(Transform key, List<string> lg)
    {
        var mf = key.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(f => f.sharedMesh != null);
        var box = key.GetComponent<BoxCollider>();
        var tip = key.Find("tip");
        if (mf == null || box == null) { lg.Add("2 WARNING key has no mesh or no BoxCollider: not fitted"); return; }
        var mt = mf.transform; var b = mf.sharedMesh.bounds;
        // the mesh in the key's own space (it is a direct child, no rotation)
        Vector3 s = mt.localScale, o = mt.localPosition;
        var c = o + Vector3.Scale(b.center, s); var size = Vector3.Scale(b.size, s);
        box.center = c;
        box.size = new Vector3(Mathf.Max(size.x, 0.03f) + 0.01f, Mathf.Max(size.y, 0.02f) + 0.01f, Mathf.Max(size.z, 0.03f) + 0.01f);
        EditorUtility.SetDirty(box);
        if (tip != null)
        {
            bool neg = tip.localPosition.z < 0f;
            tip.localPosition = new Vector3(0f, c.y, o.z + (neg ? b.min.z : b.max.z) * s.z);
            EditorUtility.SetDirty(tip);
        }
        var lk = key.GetComponent<LoreKey>();
        if (lk != null) { Pull(lk); lk.reach = 0.14f; lk.useReach = 0.6f; lk.desktopReach = 1.6f; if (lk.tip == null) lk.tip = tip; Push(lk); }
        lg.Add($"2 key fitted to its visible mesh (x{s.z:F2}): collider {box.size.x:F3} x {box.size.y:F3} x {box.size.z:F3} m, bit at z {(tip != null ? tip.localPosition.z : 0f):F3}; reach 0.14, Use 0.6, desktop 1.6"
               + (lk == null ? " (WARNING no LoreKey on it)" : lk.cabinLock == null ? " (WARNING LoreKey.cabinLock is empty)" : ""));
    }

    static void PitGlow()
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(Gen + "lore_pit_soil.mat");
        if (m == null) { log.Add("3 WARNING no lore_pit_soil.mat"); return; }
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", new Color(0.03f, 0.025f, 0.02f));
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        EditorUtility.SetDirty(m); AssetDatabase.SaveAssets();
        log.Add("3 lore_pit_soil: faint soil-coloured emission (the pit lies under the terrain: no sun, black Light Volumes)");
    }

    // ================================================================================================================
    static void KeyOnRim(Transform ring)
    {
        var ds = ring.GetComponent<DigSite>();
        var key = ring.Find("CabinKey"); var pit = ring.Find("R7DigPit");
        var rim = pit != null ? pit.Find("rim") : null;
        if (ds == null || key == null || rim == null) { log.Add("1/2 WARNING no DigSite, CabinKey or R7DigPit/rim on the ring: nothing done"); return; }
        Pull(ds);
        ds.radius = ZoneRadius; ds.scoopsNeeded = Scoops;
        if (ds.reveal == null || !ds.reveal.Contains(key.gameObject)) ds.reveal = (ds.reveal ?? new GameObject[0]).Where(g => g != null).Concat(new[] { key.gameObject }).ToArray();
        Push(ds);
        log.Add($"1 ring dig: zone radius {ZoneRadius} m (was 1.25: a load dumped beside the pit did not count), {Scoops} scoops");

        int gi = ds.grow != null ? System.Array.IndexOf(ds.grow, rim) : -1;
        Vector3 full = gi >= 0 && ds.growTo != null && gi < ds.growTo.Length ? ds.growTo[gi] : new Vector3(0.34f, 0.055f, 0.34f);
        var rimMf = rim.GetComponent<MeshFilter>();
        if (rimMf == null || rimMf.sharedMesh == null) { log.Add("2 WARNING rim has no mesh"); return; }

        // the side away from the spoil pile
        var c = pit.position;
        var pile = ring.Find("pile");
        Vector3 away = pile != null ? c - pile.position : -ring.right; away.y = 0f;
        if (away.sqrMagnitude < 1e-4f) away = Vector3.forward;
        away.Normalize();
        var along = Vector3.Cross(Vector3.up, away).normalized;

        // the rim at its full size, a temporary collider on it, rays from above
        var keepScale = rim.localScale; bool keepActive = rim.gameObject.activeSelf;
        var mc = rim.gameObject.AddComponent<MeshCollider>();
        float crestR = 0.38f; Vector3 aEnd = c, bEnd = c; float yA = c.y, yB = c.y, yMid = c.y;
        try
        {
            rim.localScale = full; rim.gameObject.SetActive(true); mc.sharedMesh = rimMf.sharedMesh;
            Physics.SyncTransforms();
            float Surf(Vector3 p)
            {
                float y = TY(p);
                var hits = Physics.RaycastAll(new Vector3(p.x, c.y + 1f, p.z), Vector3.down, 2f, ~0, QueryTriggerInteraction.Ignore);
                foreach (var h in hits) if (h.collider == mc) y = Mathf.Max(y, h.point.y);
                return y;
            }
            float best = -9999f;
            for (float r = 0.26f; r <= 0.55f; r += 0.01f) { float y = Surf(c + away * r); if (y > best) { best = y; crestR = r; } }
            // the key along the crest (the rim is round: its ends bend in a little)
            var mf = key.GetComponentsInChildren<MeshFilter>(true).First(f => f.sharedMesh != null);
            float half = mf.sharedMesh.bounds.extents.z * mf.transform.localScale.z;
            var mid = c + away * crestR;
            float bend = half * half / (2f * crestR);
            aEnd = mid - along * half * 0.9f - away * bend; bEnd = mid + along * half * 0.9f - away * bend;
            yA = Surf(aEnd); yB = Surf(bEnd); yMid = best;
        }
        finally
        {
            Object.DestroyImmediate(mc);
            rim.localScale = keepScale; rim.gameObject.SetActive(keepActive);
            Physics.SyncTransforms();
        }
        // lying on the crest: tilted from end to end, lifted so the middle does not sink
        var dir = (new Vector3(bEnd.x, yB, bEnd.z) - new Vector3(aEnd.x, yA, aEnd.z)).normalized;
        var rot = Quaternion.LookRotation(dir, Vector3.up);
        var kmf = key.GetComponentsInChildren<MeshFilter>(true).First(f => f.sharedMesh != null);
        float minY = kmf.sharedMesh.bounds.min.y * kmf.transform.localScale.y + kmf.transform.localPosition.y;
        float lineMid = (yA + yB) * 0.5f;
        float baseY = Mathf.Max(lineMid, yMid - 0.004f);
        var pos = new Vector3((aEnd.x + bEnd.x) * 0.5f, baseY - minY + 0.002f, (aEnd.z + bEnd.z) * 0.5f);
        key.SetPositionAndRotation(pos, rot);
        var rb = key.GetComponent<Rigidbody>(); if (rb != null) { rb.isKinematic = true; rb.position = pos; rb.rotation = rot; EditorUtility.SetDirty(rb); }
        var loot = key.GetComponent<DigLoot>();
        if (loot != null) { Pull(loot); loot.home = pos; loot.homeReach = 0.06f; Push(loot); }
        else log.Add("2 WARNING the key has no DigLoot: it is not held still on the rim");
        if (key.gameObject.activeSelf) key.gameObject.SetActive(false);   // DigSite reveals it on the last scoop
        EditorUtility.SetDirty(key);
        float ground = TY(pos);
        log.Add($"2 key on the rim's crest {crestR:F2} m from the middle (away from the spoil pile), at {pos:F3}: {pos.y + minY - ground:F3} m over the ground there, tilt {Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)) * Mathf.Rad2Deg:F1} deg; inactive until dug out; DigLoot home moved");
    }

    // ================================================================================================================
    static void RingShovel()
    {
        var s = Find("LoreKit/Shovel");
        if (s == null) { log.Add("4 no LoreKit/Shovel (gone already)"); return; }
        if (s.gameObject.activeSelf) { s.gameObject.SetActive(false); EditorUtility.SetDirty(s.gameObject); log.Add("4 LoreKit/Shovel (by the fairy ring) switched off"); }
        else log.Add("4 LoreKit/Shovel already off");
        var others = Object.FindObjectsOfType<FireShovel>(false).Select(f => PathOf(f.transform)).ToList();
        log.Add($"4 shovels still out: {others.Count} ({string.Join(", ", others)})");
    }

    static string PathOf(Transform t) { var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }

    static void Mushrooms(Transform ring)
    {
        var m = ring.Find("mushrooms");
        if (m == null) { log.Add("5 WARNING no FairyRing/mushrooms"); return; }
        var c = ring.position;
        var all = m.Cast<Transform>().OrderBy(t => Mathf.Atan2(t.position.z - c.z, t.position.x - c.x)).ThenBy(t => t.name).ToList();
        int on = 0, ch = 0;
        for (int i = 0; i < all.Count; i++)
        {
            bool keep = i % 2 == 0;
            if (all[i].gameObject.activeSelf != keep) { all[i].gameObject.SetActive(keep); EditorUtility.SetDirty(all[i].gameObject); ch++; }
            if (keep) on++;
        }
        log.Add($"5 mushrooms: {on} of {all.Count} on (every second one round the ring), {ch} changed");
    }
}
