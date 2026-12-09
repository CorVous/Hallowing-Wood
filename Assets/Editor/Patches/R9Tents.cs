using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRCLightVolumes;
using Object = UnityEngine.Object;

// Round 27 (Cor 12-03): "can we have different colors of tent as well?" -> the pitchable camping tent, in five colours,
// each spawnable from the shack's one supply board like the sleeping bags. Edits the open scene
// (Assets/Campsite/TestForestVRC.unity) in place; idempotent; does not save. Needs the r27 TentManager.cs / TentPart.cs
// compiled first (new fields pool, kitSpot, kitPos, kitRot, kitOut, resetN).
//  Restore  R9Stage deleted the pitchable kit (TentKit, 208 objects). If the scene has no tent kit, Apply copies the last
//           scene that had it (git 96b168a, or the file given as oldScene) to Assets/_r27tmp/old.unity, opens it
//           additively, re-points the kit's references into that scene to the open scene's objects by hierarchy path
//           (FireManager, Light Volume Manager; the axe and the fire rocks moved into the shack's pools, so the hammer
//           lists are rebuilt below), moves TentKit into the open scene, closes the old scene unsaved and deletes the
//           temp folder.
//  Colours  TentKits/TentKit_Green, _Orange, _Blue, _Red, _Tan: the restored kit and four copies, each a complete kit (its
//           own TentManager "Tent_<colour>", bag, poles, stakes, mallet, lantern, grab tabs). The canvas (body, door,
//           sheet strips), the roll and the bag get per-colour copies of cf_tent2_body / _roll / _fly_tile (Prop Fade,
//           Generated/TentColours); poles, stakes, webbing and the floor stay as they were.
//  Shack    each colour is a one-item VRCObjectPool (Supply/CampKit/TentPools/Tent_<Colour>: the bag; the Tent prefix keeps R9PoolCounts off it) on Supply/Spawner with
//           a spot outside past the kit counter (Supply/CampKit/TentSpots, two rows on the ground, clear of colliders),
//           and a row on the one board (R9OneBoard.Apply rebuilds it), with a colour dot, moved up after the sleeping
//           bags. The bag comes out at the spot; TentManager (r27) lays the other parts out beside it and packs them
//           away (hidden, parked under the spot) when the bag goes back. In the scene every kit starts packed: the bag
//           inactive, the parts kinematic under the spot, the lantern's light off.
//  Wiring   CampCounselor.tents (Reset all tents), CampLights.lights / baseIntensity / alwaysOn (the lanterns' point
//           lights, base 10 as before; not lampLights: CampLights would switch a packed lantern's light back on under
//           the ground), Light Volume Manager point lights (+ registry order), hammer lists (every tent mallet, the
//           pooled axe blades and fire rocks), sfx = the fire kit's FireManager. No nulls left in any of those arrays.
//  Round 30 (Cor 12-03: "20 of literally everything spawnable", "the items that aren't spawned shouldn't be able to do any
//           network pull"): twenty kits TentKit_01..20 instead of one per colour (the five colour kits become 01..05 in
//           place: renamed, every reference kept; 06..20 are copies of 01). Each kit is any colour at run time:
//           TentManager.SetColour (the board's Take, after ShackSpawner.SpawnFirstFree) swaps the coloured slots this patch
//           lists (colourRenderers / colourSlots / colourFamily, every slot on a cf_tent2_body / _roll / _fly_tile
//           material) to bodyMats / rollMats / sackMats[colour]; in the scene every kit is Green. Pools Tent_01..20 (one
//           bag each; the colour pools are renamed), on the five spots round robin (kit i at spot i % 5; the shack hands
//           out the first free kit, so the first five out land on five different spots). Packed kits are dormant: in
//           the scene every part but the bag (itself inactive in its pool), the grab tabs, vis and solid are inactive;
//           the TentManager stays enabled and puts itself to sleep a couple of seconds after load (TentManager r30).
//           The per-colour board rows are gone: R9TentPicker makes the one Tent row from the Tent_NN pools.
// Every step goes to the log file given to Apply(logPath).
public static class R9Tents
{
    public const string DefaultLog = "D:/VRChat Worlds/Campsite/mech/r30tents/R9Tents_log.txt";
    public const int KitCount = 20;   // r30: twenty kits, any colour each
    internal static string KitName(int i) => "TentKit_" + (i + 1).ToString("00");
    internal static string PoolName(int i) => "Tent_" + (i + 1).ToString("00");   // "Tent" first: R9PoolCounts leaves Tent* pools alone
    const string MainScenePath = "Assets/Campsite/TestForestVRC.unity";
    const string OldCommit = "96b168a";
    const string TmpDir = "Assets/_r27tmp";
    const string GenDir = "Assets/CampfireTent/Generated";
    const string MatDir = GenDir + "/TentColours";
    const float LanternBase = 10f;   // the tent lantern's CampLights base intensity in 96b168a
    static List<string> log;

    // name, fabric colour (what the canvas should look like; also the board's dot)
    internal static readonly (string name, int hex)[] Colours = {
        ("Green", 0x3F6E36), ("Orange", 0xD2691E), ("Blue", 0x2E5C9A), ("Red", 0xB0302A), ("Tan", 0xB59B6B) };
    // the body albedo's fabric (tent_body_albedo.jpg, median of the cloth): the tint is fabric / this
    static readonly Color FabricTex = new Color(0.596f, 0.584f, 0.525f);
    static readonly string[] Families = { "cf_tent2_body", "cf_tent2_roll", "cf_tent2_fly_tile" };

    // the packed kit laid out beside the bag (96b168a's TentParts layout round the bag, x/z in the spot's frame, y = height
    // above the ground), per homeParts: bag, pole 0, pole 1, stakes 0-3, mallet, lantern
    static readonly Vector3[] KitPos = {
        new Vector3(0f, 0.13f, 0f), new Vector3(0.5f, 0.05f, -0.4f), new Vector3(0.5f, 0.05f, -0.25f),
        new Vector3(0.8f, 0.16f, 0.2f), new Vector3(0.92f, 0.16f, 0.2f), new Vector3(1.04f, 0.16f, 0.2f), new Vector3(1.16f, 0.16f, 0.2f),
        new Vector3(0.95f, 0.05f, -0.35f), new Vector3(1.2f, 0.27f, -0.3f) };
    static readonly Quaternion[] KitRot = {
        Quaternion.identity, new Quaternion(0f, 0f, 0.7071068f, 0.7071068f), new Quaternion(0f, 0f, 0.7071068f, 0.7071068f),
        Quaternion.identity, Quaternion.identity, Quaternion.identity, Quaternion.identity,
        new Quaternion(0.5f, 0.5f, -0.5f, 0.5f), Quaternion.identity };

    [MenuItem("Campsite/Patches/R9Tents (twenty pitchable tents, colour picked on the shack board)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply() { return Apply(DefaultLog, null); }
    public static string Apply(string logPath) { return Apply(logPath, null); }

    // oldScene: a copy of 96b168a's TestForestVRC.unity on disk; null = extract it with git
    public static string Apply(string logPath, string oldScene)
    {
        log = new List<string>();
        if (EditorApplication.isPlayingOrWillChangePlaymode) return Finish("[R9Tents] in Play mode: nothing done", logPath);
        var main = SceneManager.GetSceneByPath(MainScenePath);
        if (!main.IsValid() || !main.isLoaded) return Finish("[R9Tents] " + MainScenePath + " is not open: nothing done", logPath);
        if (SceneManager.GetActiveScene() != main) SceneManager.SetActiveScene(main);

        // 1. the kits: restored once, then twenty (the old colour kits renamed to the first five)
        var kits = Try("kits", () => Kits(main, oldScene));
        if (kits == null || kits.Count == 0) return Finish("[R9Tents] " + string.Join("\n  ", log) + "\n  FAILED: no tent kit, nothing else done", logPath);

        var shed = Find(main, "BuildingsKit/Woodshed");
        var supply = shed != null ? shed.Find("Supply") : null;
        var campKit = supply != null ? supply.Find("CampKit") : null;
        var spawner = supply != null ? supply.Find("Spawner")?.GetComponent<ShackSpawner>() : null;
        if (campKit == null || spawner == null) return Finish("[R9Tents] " + string.Join("\n  ", log) + "\n  FAILED: no BuildingsKit/Woodshed/Supply/CampKit or Supply/Spawner", logPath);
        Physics.SyncTransforms();

        // 2. per kit: colour (Green in the scene, all five wired for run time), spot (round robin), pool, fields, packed state
        var spots = Try("spots", () => Spots(campKit, kits)) ?? new Transform[0];
        var pools = new List<VRCObjectPool>();
        for (int k = 0; k < kits.Count; k++)
        {
            int kk = k;
            Try("colour " + kits[k].name, () => { Recolour(kits[kk], 0); return 0; });
            var pool = Try("pool " + kits[k].name, () => Pool(campKit, kits[kk], kk));
            if (pool != null) pools.Add(pool);
            Try("kit " + kits[k].name, () => { Configure(kits[kk], kk, pool, spots.Length > 0 ? spots[kk % spots.Length] : null); return 0; });
        }
        Try("old pools", () => { OldPools(campKit, pools); return 0; });
        Try("hammers", () => { Hammers(kits, campKit); return 0; });
        AssetDatabase.SaveAssets();

        // 3. what R9Stage unwired: the counselors' reset, the lantern lights
        Try("counselor", () => { Counselor(kits); return 0; });
        Try("lights", () => { Lights(kits); return 0; });
        Try("light volumes", () => { LightVolumes(kits); return 0; });

        // 4. the shack: pools on Supply/Spawner, the one board rebuilt, the tent rows dotted and moved up
        Try("spawner", () => { AddPools(spawner, pools); return 0; });
        var boardLog = string.IsNullOrEmpty(logPath) ? null : Path.Combine(Path.GetDirectoryName(logPath), "R9OneBoard_r27_log.txt").Replace('\\', '/');
        Try("board", () => { var s = R9OneBoard.Apply(boardLog); log.Add("R9OneBoard.Apply: " + s.Split('\n').Last().Trim() + (boardLog != null ? " (full log " + boardLog + ")" : "")); return 0; });
        // (r30: no per-colour rows any more; R9OneBoard made Item_Tent_01..20, R9TentPicker folds them into the one Tent row)
        Try("tent picker", () => { log.Add(R9TentPicker.Apply().Replace("\n", "\n  ")); return 0; });   // Cor 12-04: one Tent row with a colour choice

        Try("references", () => { References(main, kits); return 0; });
        Try("counts", () => { Counts(kits); return 0; });
        EditorSceneManager.MarkSceneDirty(main);
        return Finish("[R9Tents] " + string.Join("\n  ", log), logPath);
    }

    static string Finish(string s, string logPath)
    {
        Debug.Log(s);
        try { if (!string.IsNullOrEmpty(logPath)) { Directory.CreateDirectory(Path.GetDirectoryName(logPath)); File.WriteAllText(logPath, s.Replace("\n  ", "\n") + "\n"); } }
        catch (System.Exception e) { Debug.LogWarning("[R9Tents] log file: " + e.Message); }
        return s;
    }

    static T Try<T>(string what, System.Func<T> f)
    {
        try { return f(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); return default; }
    }

    static string ProjectRoot => Path.GetDirectoryName(Application.dataPath).Replace('\\', '/');
    static string PathOf(Transform t) { var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }
    static GameObject RootIn(Scene s, string name) => s.GetRootGameObjects().FirstOrDefault(r => r.name == name);
    static Transform Find(Scene s, string path)
    {
        var parts = path.Split('/'); var r = RootIn(s, parts[0]); if (r == null) return null;
        var t = r.transform;
        for (int i = 1; i < parts.Length && t != null; i++) t = t.Find(parts[i]);
        return t;
    }
    static Transform FindDeep(Transform t, string name)
    {
        foreach (var c in t.GetComponentsInChildren<Transform>(true)) if (c.name == name) return c;
        return null;
    }
    static void Pull(UdonSharpBehaviour b) { if (b != null) UdonSharpEditorUtility.CopyUdonToProxy(b); }
    static void Push(UdonSharpBehaviour b) { if (b == null) return; UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b); }
    internal static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);

    // ================================================================================================================ kits
    static List<GameObject> Kits(Scene main, string oldScene)
    {
        var container = RootIn(main, "TentKits");
        if (container == null) { container = new GameObject("TentKits"); SceneManager.MoveGameObjectToScene(container, main); log.Add("made TentKits"); }
        var ct = container.transform;

        // r30: the r27 colour kits become the first five numbered ones (renamed in place, so every reference stays)
        for (int k = 0; k < Colours.Length && k < KitCount; k++)
        {
            var old = ct.Find("TentKit_" + Colours[k].name);
            if (old == null || ct.Find(KitName(k)) != null) continue;
            old.name = KitName(k); EditorUtility.SetDirty(old.gameObject);
            log.Add($"TentKit_{Colours[k].name} -> {KitName(k)} (renamed)");
        }

        // the template: a kit already here, a stray TentKit root, or the one restored from 96b168a
        GameObject template = Enumerable.Range(0, KitCount).Select(k => ct.Find(KitName(k))).Where(t => t != null).Select(t => t.gameObject).FirstOrDefault();
        if (template == null)
        {
            var stray = RootIn(main, "TentKit");
            if (stray != null) { template = stray; log.Add("TentKit: found in the scene (not restored again)"); }
            else template = Restore(main, oldScene);
            if (template.GetComponentInChildren<TentManager>(true) == null) throw new System.Exception("the kit has no TentManager");
            template.transform.SetParent(ct, true);
            template.name = KitName(0);
        }
        var kits = new List<GameObject>();
        for (int k = 0; k < KitCount; k++)
        {
            var t = ct.Find(KitName(k));
            if (t == null)
            {
                var copy = Object.Instantiate(template, ct);
                copy.name = KitName(k);
                t = copy.transform;
                log.Add($"{KitName(k)}: copied from {template.name}");
            }
            else log.Add($"{KitName(k)}: already here");
            var tm = t.GetComponentInChildren<TentManager>(true);
            if (tm != null && tm.gameObject.name != PoolName(k)) tm.gameObject.name = PoolName(k);
            kits.Add(t.gameObject);
        }
        return kits;
    }

    // ---- 96b168a's TentKit into the open scene --------------------------------------------------------------------------
    static GameObject Restore(Scene main, string oldScene)
    {
        if (!AssetDatabase.IsValidFolder(TmpDir)) AssetDatabase.CreateFolder("Assets", "_r27tmp");
        string tmp = TmpDir + "/old.unity", full = ProjectRoot + "/" + tmp;
        if (!string.IsNullOrEmpty(oldScene)) { File.Copy(oldScene, full, true); log.Add("old scene: copied " + oldScene); }
        else GitShow(full);
        AssetDatabase.ImportAsset(tmp, ImportAssetOptions.ForceSynchronousImport);
        Scene old = default;
        try
        {
            old = EditorSceneManager.OpenScene(tmp, OpenSceneMode.Additive);
            var kit = RootIn(old, "TentKit");
            if (kit == null) throw new System.Exception("no TentKit root in the old scene");
            var moved = new HashSet<Object>();
            foreach (var c in kit.GetComponentsInChildren<Component>(true)) { if (c == null) continue; moved.Add(c); moved.Add(c.gameObject); }
            int remapped = 0, nulled = 0; var gone = new SortedSet<string>();
            foreach (var mb in kit.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null) continue;
                var so = new SerializedObject(mb); var it = so.GetIterator(); bool ch = false;
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var o = it.objectReferenceValue; if (o == null || moved.Contains(o)) continue;
                    var go = o is Component oc ? oc.gameObject : o as GameObject;
                    if (go == null || go.scene != old) continue;
                    var cp = Counterpart(main, o);
                    it.objectReferenceValue = cp; ch = true;
                    if (cp != null) remapped++; else { nulled++; gone.Add(PathOf(go.transform)); }
                }
                if (ch) so.ApplyModifiedPropertiesWithoutUndo();
            }
            log.Add($"restored TentKit from {(string.IsNullOrEmpty(oldScene) ? "git " + OldCommit : "the given scene")}: {kit.GetComponentsInChildren<Transform>(true).Length} objects; "
                    + $"{remapped} references into the old scene re-pointed by path, {nulled} cleared (not in this scene: {string.Join(", ", gone)}; the hammer lists are rebuilt)");
            SceneManager.MoveGameObjectToScene(kit, main);
            return kit;
        }
        finally
        {
            if (old.IsValid()) EditorSceneManager.CloseScene(old, true);
            AssetDatabase.DeleteAsset(TmpDir);
            log.Add("old scene closed unsaved, " + TmpDir + " deleted");
        }
    }

    static void GitShow(string full)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("git", $"-C \"{ProjectRoot}\" show {OldCommit}:{MainScenePath}")
        { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        var err = new System.Text.StringBuilder();
        using (var p = System.Diagnostics.Process.Start(psi))
        {
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) err.AppendLine(e.Data); };
            p.BeginErrorReadLine();
            using (var fs = File.Create(full)) p.StandardOutput.BaseStream.CopyTo(fs);
            p.WaitForExit();
            if (p.ExitCode != 0) throw new System.Exception("git show " + OldCommit + " failed: " + err);
        }
        log.Add($"old scene: git show {OldCommit}:{MainScenePath} -> {full} ({new FileInfo(full).Length / 1048576} MB)");
    }

    static Object Counterpart(Scene main, Object o)
    {
        var comp = o as Component; var g = comp != null ? comp.gameObject : o as GameObject;
        if (g == null) return null;
        var mt = Find(main, PathOf(g.transform)); if (mt == null) return null;
        if (comp == null) return mt.gameObject;
        var cs = g.GetComponents(comp.GetType()); int idx = System.Array.IndexOf(cs, comp);
        var mcs = mt.GetComponents(comp.GetType());
        return idx >= 0 && idx < mcs.Length ? mcs[idx] : null;
    }

    // ================================================================================================================ colour
    static Material ColourMat(string family, int k, Color c)
    {
        if (!AssetDatabase.IsValidFolder(MatDir)) AssetDatabase.CreateFolder(GenDir, "TentColours");
        string path = $"{MatDir}/{family}_{Colours[k].name.ToLower()}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            var src = AssetDatabase.LoadAssetAtPath<Material>($"{GenDir}/{family}.mat");
            if (src == null) throw new System.Exception("no " + GenDir + "/" + family + ".mat");
            m = new Material(src) { name = Path.GetFileNameWithoutExtension(path) };
            AssetDatabase.CreateAsset(m, path);
        }
        if (m.GetColor("_Color") != c) { m.SetColor("_Color", c); EditorUtility.SetDirty(m); }
        return m;
    }

    // colour k's three materials, in Families order (body, roll, sack)
    static Material[] MatsFor(int k)
    {
        var fabric = Hex(Colours[k].hex);
        // the body albedo is a light grey cloth: tint = wanted / cloth (over 1 where needed; the shader multiplies)
        var body = new Color(fabric.r / FabricTex.r, fabric.g / FabricTex.g, fabric.b / FabricTex.b, 1f);
        var roll = new Color(Mathf.Clamp01(fabric.r * 1.1f), Mathf.Clamp01(fabric.g * 1.1f), Mathf.Clamp01(fabric.b * 1.1f), 1f);
        var sack = new Color(fabric.r * 0.62f, fabric.g * 0.62f, fabric.b * 0.62f, 1f);
        return new[] { ColourMat(Families[0], k, body), ColourMat(Families[1], k, roll), ColourMat(Families[2], k, sack) };
    }

    static int FamilyOf(Material m) => m == null ? -1 : System.Array.FindIndex(Families, f => m.name == f || m.name.StartsWith(f + "_"));

    // r30: every renderer slot of the kit on a coloured family, and the five colours' materials, for TentManager.SetColour
    static void ColourWire(GameObject kit, TentManager tm)
    {
        var R = new List<Renderer>(); var S = new List<int>(); var F = new List<int>();
        foreach (var r in kit.GetComponentsInChildren<Renderer>(true))
        {
            var ms = r.sharedMaterials;
            for (int i = 0; i < ms.Length; i++) { int f = FamilyOf(ms[i]); if (f >= 0) { R.Add(r); S.Add(i); F.Add(f); } }
        }
        var all = Enumerable.Range(0, Colours.Length).Select(MatsFor).ToArray();
        tm.colourRenderers = R.ToArray(); tm.colourSlots = S.ToArray(); tm.colourFamily = F.ToArray();
        tm.bodyMats = all.Select(m => m[0]).ToArray(); tm.rollMats = all.Select(m => m[1]).ToArray(); tm.sackMats = all.Select(m => m[2]).ToArray();
        tm.colour = 0;
        log.Add($"{kit.name}: {R.Count} coloured slots ({F.Count(f => f == 0)} body, {F.Count(f => f == 1)} roll, {F.Count(f => f == 2)} sack), {Colours.Length} colours wired");
    }

    static void Recolour(GameObject kit, int k)
    {
        var m3 = MatsFor(k);
        var mats = new Dictionary<string, Material> { { Families[0], m3[0] }, { Families[1], m3[1] }, { Families[2], m3[2] } };
        int n = 0;
        foreach (var r in kit.GetComponentsInChildren<Renderer>(true))
        {
            var ms = r.sharedMaterials; bool ch = false;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i] == null) continue;
                string fam = Families.FirstOrDefault(f => ms[i].name == f || ms[i].name.StartsWith(f + "_"));
                if (fam == null || ms[i] == mats[fam]) continue;
                ms[i] = mats[fam]; ch = true;
            }
            if (ch) { r.sharedMaterials = ms; EditorUtility.SetDirty(r); n++; }
        }
        log.Add($"{kit.name}: {Colours[k].name} canvas #{Colours[k].hex:X6} in the scene, {n} renderers re-pointed");
    }

    // ================================================================================================================ spots
    // two rows on the ground past the kit counter (3 + 2 spots, 2.1 m apart, 1.6 m between rows), pushed further out
    // while anything solid is in a spot's footprint; kept once made. r30: still five (named by the r27 colours); the
    // twenty kits share them round robin
    const int SpotCount = 5;
    static Transform[] Spots(Transform campKit, List<GameObject> kits)
    {
        var root = campKit.Find("TentSpots"); if (root == null) { root = new GameObject("TentSpots").transform; root.SetParent(campKit, false); log.Add("made Supply/CampKit/TentSpots"); }
        var outv = new Transform[SpotCount];
        var counter = campKit.Find("KitCounter");
        Vector3 basePos, outDir;
        if (counter != null) { basePos = counter.position; outDir = counter.forward; }
        else { var sh = campKit.parent; basePos = sh.position; outDir = -sh.right; log.Add("spots: WARNING no CampKit/KitCounter, measured from Supply"); }
        outDir.y = 0; outDir.Normalize();
        var q = Quaternion.LookRotation(outDir, Vector3.up);
        Vector3 right = q * Vector3.right;
        var mask = kits[0].GetComponentInChildren<TentManager>(true).groundMask;
        float Ground(Vector3 p)
        {
            if (Physics.Raycast(new Vector3(p.x, basePos.y + 6f, p.z), Vector3.down, out var h, 20f, mask, QueryTriggerInteraction.Ignore)) return h.point.y;
            if (Physics.Raycast(new Vector3(p.x, basePos.y + 6f, p.z), Vector3.down, out h, 20f, ~0, QueryTriggerInteraction.Ignore)) return h.point.y;
            return basePos.y - 0.85f;
        }
        bool Clear(Vector3 centre, out string what)
        {
            what = null;
            var hits = Physics.OverlapBox(centre + Vector3.up * 0.65f, new Vector3(0.95f, 0.5f, 0.5f), q, ~0, QueryTriggerInteraction.Ignore);
            foreach (var c in hits)
            {
                if (c is TerrainCollider) continue;
                if (kits.Any(kt => c.transform.IsChildOf(kt.transform))) continue;
                what = PathOf(c.transform); return false;
            }
            return true;
        }
        float dist = 2.6f; int pushed = 0; string blocker = null;
        for (int tries = 0; tries < 10; tries++)
        {
            bool ok = true;
            for (int k = 0; k < SpotCount && ok; k++)
            {
                if (root.Find("spot_" + Colours[k].name + "Tent") != null) continue;
                var c = Centre(k, dist);
                c.y = Ground(c);
                if (!Clear(c, out var w)) { ok = false; blocker = w; }
            }
            if (ok) break;
            dist += 0.5f; pushed++;
        }
        Vector3 Centre(int k, float d)
        {
            int row = k < 3 ? 0 : 1; float col = row == 0 ? k - 1 : (k - 3) - 0.5f;
            return basePos + outDir * (d + row * 1.6f) + q * Vector3.right * (col * 2.1f);
        }
        for (int k = 0; k < SpotCount; k++)
        {
            string name = "spot_" + Colours[k].name + "Tent";
            var s = root.Find(name);
            if (s != null) { outv[k] = s; log.Add($"{name}: kept at {s.position:F2}"); continue; }
            var c = Centre(k, dist);
            var o = c - right * 0.5f + outDir * 0.1f;   // the bag: the kit's parts lie to its right
            o.y = Ground(o) + 0.15f;
            s = new GameObject(name).transform; s.SetParent(root, true);
            s.SetPositionAndRotation(o, q);
            outv[k] = s;
            log.Add($"{name}: {o:F2}, facing away from the shack (the bag unrolls that way)");
        }
        if (pushed > 0) log.Add($"spots: pushed out {pushed * 0.5f:F1} m (last in the way: {blocker})");
        return outv;
    }

    // ================================================================================================================ pool
    static VRCObjectPool Pool(Transform campKit, GameObject kit, int k)
    {
        var tm = kit.GetComponentInChildren<TentManager>(true);
        if (tm.bag == null) throw new System.Exception("no bag on " + PathOf(tm.transform));
        var root = campKit.Find("TentPools"); if (root == null) { root = new GameObject("TentPools").transform; root.SetParent(campKit, false); }
        string name = PoolName(k);   // "Tent" first: R9PoolCounts leaves Tent* pools at their one bag
        var pt = root.Find(name); bool fresh = pt == null;
        if (fresh)
        {
            // r30: the r27 colour pool that holds this bag is renamed (the spawner's arrays keep pointing at it)
            var had = root.Cast<Transform>().Select(t => t.GetComponent<VRCObjectPool>())
                .FirstOrDefault(p => p != null && p.Pool != null && p.Pool.Contains(tm.bag.gameObject));
            if (had != null) { log.Add($"pool {had.name} -> {name} (renamed)"); had.name = name; pt = had.transform; fresh = false; EditorUtility.SetDirty(had.gameObject); }
            else { pt = new GameObject(name).transform; pt.SetParent(root, false); }
        }
        var pool = R6Ens.Get<VRCObjectPool>(pt.gameObject);
        pool.Pool = new[] { tm.bag.gameObject }; EditorUtility.SetDirty(pool);
        log.Add($"pool {PathOf(pt)}: {(fresh ? "made" : "kept")}, its one item {PathOf(tm.bag.transform)}");
        return pool;
    }

    // ================================================================================================================ fields
    static void Configure(GameObject kit, int k, VRCObjectPool pool, Transform spot)
    {
        var tm = kit.GetComponentInChildren<TentManager>(true);
        Pull(tm);
        var parts = new List<TentPart> { tm.bag, tm.poles[0], tm.poles[1], tm.stakes[0], tm.stakes[1], tm.stakes[2], tm.stakes[3], tm.mallet, tm.lantern };
        if (parts.Any(p => p == null)) throw new System.Exception("a part is missing on " + PathOf(tm.transform));
        tm.homeParts = parts.ToArray();
        if (tm.homeKinematic == null || tm.homeKinematic.Length != parts.Count) tm.homeKinematic = new bool[parts.Count];   // 96b168a: all free
        if (tm.homePos == null || tm.homePos.Length != parts.Count) tm.homePos = parts.Select(p => p.transform.position).ToArray();
        if (tm.homeRot == null || tm.homeRot.Length != parts.Count) tm.homeRot = parts.Select(p => p.transform.rotation).ToArray();
        tm.kitPos = KitPos.ToArray(); tm.kitRot = KitRot.ToArray();
        tm.pool = pool; tm.kitSpot = spot; tm.parkDepth = 3f;
        tm.demo = false;
        var fm = Object.FindObjectsOfType<FireManager>(true).OrderBy(f => f.name == "FireManager" ? 0 : 1).FirstOrDefault();
        if (fm != null) tm.sfx = fm; else log.Add($"{kit.name}: WARNING no FireManager: no click / thunk sounds");
        if (tm.lifts == null) tm.lifts = new TentLift[0];
        ColourWire(kit, tm);
        tm.sleepAfter = 2f; tm.sleepCap = 10f;
        Push(tm);

        // packed in the scene: the bag in its pool (inactive) at the spot, the rest kinematic under the spot, the
        // grab tabs there too, the lantern's light off; nothing of it shows before TentManager's first frame
        if (spot != null)
        {
            var park = spot.position + Vector3.down * tm.parkDepth;
            for (int i = 1; i < parts.Count; i++)
            {
                var t = parts[i].transform;
                t.SetPositionAndRotation(park + Vector3.right * (0.2f * i), spot.rotation);
                var rb = t.GetComponent<Rigidbody>(); if (rb != null) rb.isKinematic = true;
            }
            foreach (var g in new[] { tm.roll, tm.corner, tm.zip }) if (g != null) g.transform.SetPositionAndRotation(park, spot.rotation);
            tm.bag.transform.SetPositionAndRotation(spot.position, spot.rotation);
            var brb = tm.bag.GetComponent<Rigidbody>(); if (brb != null) brb.isKinematic = false;
        }
        tm.bag.gameObject.SetActive(false);
        var light = tm.lantern.transform.Find("light"); if (light != null) light.gameObject.SetActive(false);
        if (tm.vis != null) tm.vis.gameObject.SetActive(false);
        if (tm.solid != null) tm.solid.gameObject.SetActive(false);
        // r30 dormant: every part but the bag, and the grab tabs, start inactive (no ObjectSync, no pickup until the bag
        // comes out); the TentManager stays enabled so it starts normally and puts itself to sleep a couple of seconds in
        for (int i = 1; i < parts.Count; i++) parts[i].gameObject.SetActive(false);
        foreach (var g in new[] { tm.roll, tm.corner, tm.zip }) if (g != null) g.gameObject.SetActive(false);
        if (tm.lifts != null) foreach (var l in tm.lifts) if (l != null) l.gameObject.SetActive(false);
        if (tm.stakeGhosts != null) foreach (var g in tm.stakeGhosts) if (g != null) g.SetActive(false);
        if (tm.poleBend != null) foreach (var b in tm.poleBend) if (b != null) b.gameObject.SetActive(false);
        tm.gameObject.SetActive(true);
        var tmUb = UdonSharpEditorUtility.GetBackingUdonBehaviour(tm); if (tmUb != null) tmUb.enabled = true;
        int pushed = 0;
        foreach (var u in kit.GetComponentsInChildren<UdonSharpBehaviour>(true)) { UdonSharpEditorUtility.CopyProxyToUdon(u); EditorUtility.SetDirty(u); pushed++; }
        foreach (var t in kit.GetComponentsInChildren<Transform>(true)) EditorUtility.SetDirty(t.gameObject);
        log.Add($"{kit.name}: {tm.name} wired (pool, spot {(spot != null ? spot.name : "none")}, {parts.Count} parts, layout beside the bag), packed and dormant: bag in the pool, parts parked {tm.parkDepth} m under the spot and inactive, grab tabs inactive, lantern light off; {pushed} U# behaviours pushed");
    }

    // every tent mallet (own first: the desktop Use hits with index 0), the pooled axe blades and fire rocks
    static void Hammers(List<GameObject> kits, Transform campKit)
    {
        var mallets = kits.Select(g => g.GetComponentInChildren<TentManager>(true).mallet).ToList();
        Transform Head(TentPart m) => m.transform.Find("mallet_head") ?? (m.head != null ? m.head : m.transform);
        var extraH = new List<Transform>(); var extraP = new List<VRCPickup>();
        var axe = campKit.Find("Axe");
        if (axe != null) foreach (var pk in axe.GetComponentsInChildren<VRCPickup>(true)) { extraH.Add(FindDeep(pk.transform, "Blade") ?? pk.transform); extraP.Add(pk); }
        else log.Add("hammers: WARNING no CampKit/Axe pool");
        int axes = extraH.Count;
        var rocks = campKit.Find("FireRocks");
        if (rocks != null) foreach (var pk in rocks.GetComponentsInChildren<VRCPickup>(true)) { extraH.Add(pk.transform); extraP.Add(pk); }
        else log.Add("hammers: WARNING no CampKit/FireRocks pool");
        for (int k = 0; k < kits.Count; k++)
        {
            var tm = kits[k].GetComponentInChildren<TentManager>(true);
            Pull(tm);
            var order = new List<TentPart> { mallets[k] }; order.AddRange(mallets.Where((m, i) => i != k));
            var heads = order.Select(Head).Concat(extraH).ToList();
            var pks = order.Select(m => m.GetComponent<VRCPickup>()).Concat(extraP).ToList();
            for (int i = heads.Count - 1; i >= 0; i--) if (heads[i] == null || pks[i] == null) { heads.RemoveAt(i); pks.RemoveAt(i); }
            tm.hammerHeads = heads.ToArray(); tm.hammerPickups = pks.ToArray();
            Push(tm);
        }
        log.Add($"hammers: {mallets.Count} tent mallets + {axes} axe blade(s) + {extraH.Count - axes} fire rocks on every tent (own mallet first)");
    }

    // ================================================================================================================ wiring
    static void Counselor(List<GameObject> kits)
    {
        var cc = Object.FindObjectsOfType<CampCounselor>(true).FirstOrDefault();
        if (cc == null) { log.Add("counselor: WARNING no CampCounselor: no Reset all tents"); return; }
        Pull(cc);
        var list = (cc.tents ?? new VRC.Udon.UdonBehaviour[0]).Where(u => u != null).ToList(); int before = cc.tents != null ? cc.tents.Length : 0;
        foreach (var g in kits)
        {
            var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(g.GetComponentInChildren<TentManager>(true));
            if (ub != null && !list.Contains(ub)) list.Add(ub);
        }
        cc.tents = list.ToArray(); Push(cc);
        log.Add($"counselor: CampCounselor.tents {before} -> {list.Count} (Reset all tents packs every colour back into the shack)");
    }

    static void Lights(List<GameObject> kits)
    {
        var cl = Object.FindObjectsOfType<CampLights>(true).FirstOrDefault();
        if (cl == null) { log.Add("lights: WARNING no CampLights"); return; }
        Pull(cl);
        int n0 = cl.lights != null ? cl.lights.Length : 0;
        var L = new List<PointLightVolumeInstance>(); var B = new List<float>(); var A = new List<bool>();
        for (int i = 0; i < n0; i++)
        {
            if (cl.lights[i] == null) continue;
            L.Add(cl.lights[i]); B.Add(cl.baseIntensity != null && i < cl.baseIntensity.Length ? cl.baseIntensity[i] : cl.lights[i].Intensity);
            A.Add(cl.alwaysOn != null && i < cl.alwaysOn.Length && cl.alwaysOn[i]);
        }
        int added = 0;
        foreach (var g in kits)
        {
            var pl = g.GetComponentInChildren<TentManager>(true).lantern.GetComponentInChildren<PointLightVolumeInstance>(true);
            if (pl == null || L.Contains(pl)) continue;
            L.Add(pl); B.Add(LanternBase); A.Add(false); added++;
        }
        cl.lights = L.ToArray(); cl.baseIntensity = B.ToArray(); cl.alwaysOn = A.ToArray();
        var lamps = (cl.lampLights ?? new GameObject[0]).ToList();
        int lampsBefore = lamps.Count;
        lamps.RemoveAll(x => x == null || kits.Any(kt => x.transform.IsChildOf(kt.transform)));
        if (lamps.Count != lampsBefore) cl.lampLights = lamps.ToArray();
        Push(cl);
        log.Add($"lights: CampLights.lights {n0} -> {L.Count} ({added} tent lanterns, base {LanternBase}; parallel baseIntensity / alwaysOn kept in step); lampLights {lampsBefore} -> {lamps.Count} (tent lanterns stay off that list: it would switch a packed lantern's light on under the ground)");
    }

    static void LightVolumes(List<GameObject> kits)
    {
        var m = Object.FindObjectsOfType<LightVolumeManager>(true).FirstOrDefault();
        if (m == null) { log.Add("light volumes: WARNING no LightVolumeManager"); return; }
        Pull(m);
        var list = (m.PointLightVolumeInstances ?? new PointLightVolumeInstance[0]).Where(p => p != null).ToList();
        int before = m.PointLightVolumeInstances != null ? m.PointLightVolumeInstances.Length : 0, added = 0;
        var mine = new List<PointLightVolumeInstance>();
        foreach (var g in kits)
        {
            var pl = g.GetComponentInChildren<TentManager>(true).lantern.GetComponentInChildren<PointLightVolumeInstance>(true);
            if (pl == null) continue;
            mine.Add(pl);
            if (!list.Contains(pl)) { list.Add(pl); added++; }
            Pull(pl); pl.LightVolumeManager = m; Push(pl);
        }
        m.PointLightVolumeInstances = list.ToArray(); Push(m);
        var backend = System.AppDomain.CurrentDomain.GetAssemblies().SelectMany(a => { try { return a.GetTypes(); } catch { return new System.Type[0]; } })
            .FirstOrDefault(t => t.Name == "LightVolumeManagerEditorBackend");
        var sync = backend?.GetMethod("SynchronizeRegistryMetadata", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (sync != null) sync.Invoke(null, new object[] { m });
        else for (int i = 0; i < list.Count; i++) if (list[i].RegistryOrder != i) { list[i].RegistryOrder = i; Push(list[i]); }
        foreach (var pl in mine) Push(pl);
        Push(m);
        log.Add($"light volumes: point lights {before} -> {list.Count} ({added} tent lanterns), registry order {(sync != null ? "resynced" : "set by hand")}");
    }

    // ================================================================================================================ shack
    static void AddPools(ShackSpawner sp, List<VRCObjectPool> pools)
    {
        Pull(sp);
        var P = (sp.pools ?? new VRCObjectPool[0]).ToList(); var S = (sp.spots ?? new Transform[0]).ToList(); var D = (sp.spread ?? new Vector3[0]).ToList();
        while (S.Count < P.Count) S.Add(null); while (D.Count < P.Count) D.Add(Vector3.zero);
        int before = P.Count, added = 0;
        foreach (var pool in pools)
        {
            var tm = pool.Pool[0].GetComponent<TentPart>().tent;
            int i = P.IndexOf(pool);
            if (i < 0) { P.Add(pool); S.Add(tm.kitSpot); D.Add(Vector3.zero); added++; }
            else { S[i] = tm.kitSpot; D[i] = Vector3.zero; }
        }
        sp.pools = P.ToArray(); sp.spots = S.ToArray(); sp.spread = D.ToArray();
        if (sp.counts == null || sp.counts.Length != P.Count) { var c = (sp.counts ?? new Text[0]).ToList(); while (c.Count < P.Count) c.Add(null); sp.counts = c.Take(P.Count).ToArray(); }
        Push(sp);
        log.Add($"Supply/Spawner: pools {before} -> {P.Count} ({added} tent colours added)");
    }

    // r30: tent pools under TentPools that hold no kit's bag any more (none expected: the colour pools are renamed) come
    // off the spawner and go; their board rows go with R9OneBoard's rebuild
    static void OldPools(Transform campKit, List<VRCObjectPool> keep)
    {
        var root = campKit.Find("TentPools"); if (root == null) return;
        var stale = root.Cast<Transform>().Select(t => t.GetComponent<VRCObjectPool>()).Where(p => p != null && !keep.Contains(p)).ToList();
        if (stale.Count == 0) { log.Add("old pools: none"); return; }
        var sp = Object.FindObjectsOfType<ShackSpawner>(true).FirstOrDefault(x => x.pools != null && x.pools.Any(p => stale.Contains(p)));
        if (sp != null)
        {
            Pull(sp);
            var keepIdx = Enumerable.Range(0, sp.pools.Length).Where(i => !stale.Contains(sp.pools[i])).ToList();
            T[] Take<T>(T[] a) => a == null ? null : keepIdx.Where(i => i < a.Length).Select(i => a[i]).ToArray();
            sp.pools = Take(sp.pools); sp.spots = Take(sp.spots); sp.spread = Take(sp.spread); sp.counts = Take(sp.counts);
            Push(sp);
        }
        foreach (var p in stale) { log.Add($"old pool {p.name}: removed (held no kit's bag)"); Object.DestroyImmediate(p.gameObject); }
    }

    // r30: anything outside the kits that points into a kit (beyond the lists rebuilt above) is logged, so a list that
    // knows only the first kits shows up (HeldGhost.all, a ground watch...). Read only.
    static void References(Scene main, List<GameObject> kits)
    {
        var inKit = new Dictionary<GameObject, int>();
        for (int k = 0; k < kits.Count; k++) foreach (var t in kits[k].GetComponentsInChildren<Transform>(true)) inKit[t.gameObject] = k;
        var known = new HashSet<string> { "CampCounselor.tents", "CampLights.lights", "CampLights.tent", "LightVolumeManager.PointLightVolumeInstances", "ShackSpawner.pools", "VRCObjectPool.Pool" };
        var found = new SortedDictionary<string, SortedSet<int>>();
        foreach (var root in main.GetRootGameObjects())
            foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null || inKit.ContainsKey(mb.gameObject)) continue;
                var it = new SerializedObject(mb).GetIterator();
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference || it.objectReferenceValue == null) continue;
                    var o = it.objectReferenceValue;
                    var go = o is Component c ? c.gameObject : o as GameObject;
                    if (go == null || !inKit.TryGetValue(go, out int k)) continue;
                    string field = it.propertyPath.Split('.')[0];
                    string key = mb.GetType().Name + "." + field;
                    if (known.Contains(key)) continue;
                    key = PathOf(mb.transform) + " " + key;
                    if (!found.TryGetValue(key, out var ks)) found[key] = ks = new SortedSet<int>();
                    ks.Add(k + 1);
                }
            }
        if (found.Count == 0) { log.Add("references: nothing else outside the kits points into them"); return; }
        foreach (var kv in found)
            log.Add($"references: {kv.Key} -> kits {string.Join(",", kv.Value)}{(kv.Value.Count < kits.Count ? "  (NOT all twenty: check)" : "")}");
    }

    // ================================================================================================================ load
    static void Counts(List<GameObject> kits)
    {
        int sync = 0, ub = 0, manual = 0, pickups = 0, lights = 0, objs = 0;
        foreach (var g in kits)
        {
            sync += g.GetComponentsInChildren<VRCObjectSync>(true).Length;
            ub += g.GetComponentsInChildren<VRC.Udon.UdonBehaviour>(true).Length;
            manual += g.GetComponentsInChildren<TentManager>(true).Length;
            pickups += g.GetComponentsInChildren<VRCPickup>(true).Length;
            lights += g.GetComponentsInChildren<PointLightVolumeInstance>(true).Length;
            objs += g.GetComponentsInChildren<Transform>(true).Length;
        }
        // what is live while every kit is packed (the scene state): components on active objects
        int aSync = 0, aUb = 0, aPick = 0;
        foreach (var g in kits)
        {
            aSync += g.GetComponentsInChildren<VRCObjectSync>(false).Length;
            aPick += g.GetComponentsInChildren<VRCPickup>(false).Length;
            aUb += g.GetComponentsInChildren<VRC.Udon.UdonBehaviour>(false).Length;
        }
        log.Add($"load: {kits.Count} kits = {objs} objects, {ub} UdonBehaviours (network IDs), {sync} VRCObjectSync, {manual} Manual-sync TentManagers, "
                + $"{kits.Count} one-item pools, {pickups} pickups, {lights} point lights (on only while that kit is out).");
        log.Add($"load, all packed (scene state): {aSync} VRCObjectSync and {aPick} pickups on active objects (expect 0), {aUb} UdonBehaviours on active objects "
                + $"(expect {kits.Count}: the TentManagers, Manual sync, which send nothing unless something changes and disable themselves ~2 s after load)");
    }
}
