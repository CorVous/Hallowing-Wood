using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// r31 (Cor 12-03): "a board by the bus with volume sliders". Each player's own levels for five rows: Master, Music
// (boomboxes / cassettes), Nature (ambience, rain, lake, river, swimming, splashes, underwater), Camp (cooking, fire,
// tools, dig boxes, cabin lock, tent stakes, lanterns) and Footsteps (yours and everyone's). Avatars and voices are not
// touched. Edits the open scene (Assets/Campsite/TestForestVRC.unity) in place; idempotent; does not save.
//  CampVolume  VolumeKit/CampVolume (U# CampVolume, one in the scene). Wired here, each run from scratch:
//       pushTo   every U# behaviour whose class has a public float `volGain` (AmbiencePlayer, SwimPlayer: Nature;
//                Campfire, FireManager, CookVessel with a sizzle: Camp; FootstepPlayer: Footsteps). Those scripts set
//                their own sources' volume, times volGain; every AudioSource they hold is theirs, left alone below.
//       sources  every other AudioSource in the scene (boomboxes, sauce bottles, the knives, dig boxes, the cabin lock,
//                the swim splashes are SwimPlayer's): only Play / PlayOneShot is called on them, so CampVolume sets
//                their volume = the scene's volume (sourceBase, read now) x the row's gain. The row comes from the U#
//                class that holds the source (Boombox: Music; CondimentBottle, CookKnife, SardineTin, CabinLock, DigBox:
//                Camp), else from its path (Ambience / Swim / Lake / River: Nature, Boombox / Cassette: Music, else
//                Camp, listed as guessed in the log).
//       rain     RED_SIM GPU Rain's managers (by type name: paid package, not in git): SoundVolume = its scene value
//                (rainBase) x Nature. Their own sources are left to them.
//  Board   VolumeKit/VolumeBoard, beside the credits board by the bus (CampCreditsBoard), on the side nearer the bus stop
//          teleport spot, turned toward the bus stop (at most 25 degrees off the credits board), clear of solid things
//          and off the footpath. A run after the first keeps the board's pose (move it by hand if you like) and rebuilds
//          its face: two wooden posts and a backing board (road_wood.mat, as the credits board), and a 1.0 x 0.8 m dark
//          canvas (CampUI): "Volume", a line saying it is just for you, and one row per group: the name, a slider (drag
//          it with the laser), the percent, and a Mute pill. Slider On Value Changed -> CampVolumeRow._Changed, Mute On
//          Click -> CampVolumeRow._Mute (SendCustomEvent).
// Run it after the other r31 patches, so sources they add are picked up (run it again after any later patch that adds
// sounds). Every step goes to the log file.
public static class R9Volume
{
    public const string DefaultLog = "D:/VRChat Worlds/Campsite/mech/r31vol/R9Volume_log.txt";
    const int Foliage = 23, Pickup = 13;
    const float BoardW = 1.0f, BoardH = 0.8f, CY = 1.3f;   // face size and centre height (m)
    const float CreditsW = 1.8f;                            // CampCreditsBoard's face width
    static readonly string[] RowNames = { "Master", "Music", "Nature", "Camp", "Footsteps" };
    static List<string> log;

    // classes with volGain, and their row (any other class with volGain: Camp, warned)
    static readonly Dictionary<string, int> PushRow = new Dictionary<string, int> {
        { "AmbiencePlayer", CampVolume.Nature }, { "SwimPlayer", CampVolume.Nature },
        { "Campfire", CampVolume.Camp }, { "FireManager", CampVolume.Camp }, { "CookVessel", CampVolume.Camp },
        { "FootstepPlayer", CampVolume.Footsteps } };
    // classes that only Play / PlayOneShot their sources, and their row
    static readonly Dictionary<string, int> HolderRow = new Dictionary<string, int> {
        { "Boombox", CampVolume.Music },
        { "CondimentBottle", CampVolume.Camp }, { "CookKnife", CampVolume.Camp }, { "SardineTin", CampVolume.Camp },
        { "CabinLock", CampVolume.Camp }, { "DigBox", CampVolume.Camp }, { "CabinBoards", CampVolume.Camp },
        { "FootstepHaunt", CampVolume.Footsteps } };   // r31: the haunt sets its own volume per step (x footsteps); this only matches it in between

    [MenuItem("Campsite/Patches/R9Volume (volume board by the bus)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply() { return Apply(DefaultLog); }

    public static string Apply(string logPath)
    {
        log = new List<string>();
        var scene = EditorSceneManager.GetActiveScene();
        // the staged script edits must be in and compiled first: without volGain their sources would be counted as nobody's
        var missing = new[] { typeof(AmbiencePlayer), typeof(SwimPlayer), typeof(Campfire), typeof(FireManager), typeof(CookVessel), typeof(FootstepPlayer) }
            .Where(t => t.GetField("volGain", BindingFlags.Instance | BindingFlags.Public) == null).Select(t => t.Name).ToList();
        if (missing.Count > 0) return Finish("[R9Volume] no volGain field yet on " + string.Join(", ", missing) + ": merge the staged scripts and let U# compile, then run again. Nothing done", logPath);
        var kit = Root("VolumeKit");
        if (kit == null) { kit = new GameObject("VolumeKit"); log.Add("made VolumeKit"); }
        var cvT = kit.transform.Find("CampVolume");
        if (cvT == null) { cvT = new GameObject("CampVolume").transform; cvT.SetParent(kit.transform, false); log.Add("made VolumeKit/CampVolume"); }
        var cv = cvT.GetComponent<CampVolume>();
        if (cv == null) { cv = cvT.gameObject.AddUdonSharpComponent<CampVolume>(); log.Add("added CampVolume"); }
        Physics.SyncTransforms();

        CampVolumeRow[] rows = Try("board", () => Board(kit.transform, cv)) ?? new CampVolumeRow[0];
        Try("wiring", () => { Wire(cv, rows, kit.transform); return 0; });

        EditorSceneManager.MarkSceneDirty(scene);
        return Finish("[R9Volume] " + string.Join("\n  ", log), logPath);
    }

    static string Finish(string s, string logPath)
    {
        Debug.Log(s);
        try { if (!string.IsNullOrEmpty(logPath)) { Directory.CreateDirectory(Path.GetDirectoryName(logPath)); File.WriteAllText(logPath, s.Replace("\n  ", "\n") + "\n"); } }
        catch (System.Exception e) { Debug.LogWarning("[R9Volume] log file: " + e.Message); }
        return s;
    }

    static T Try<T>(string what, System.Func<T> f)
    {
        try { return f(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); return default; }
    }

    static string PathOf(Transform t) { var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }
    static GameObject Root(string name) => EditorSceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(r => r.name == name);
    static Transform Find(string path)
    {
        var parts = path.Split('/'); var r = Root(parts[0]); if (r == null) return null;
        var t = r.transform;
        for (int i = 1; i < parts.Length && t != null; i++) t = t.Find(parts[i]);
        return t;
    }

    // ================================================================================================================ wiring
    static void Wire(CampVolume cv, CampVolumeRow[] rows, Transform kit)
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var all = Object.FindObjectsOfType<UdonSharpBehaviour>(true).Where(b => b != null && b.gameObject.scene.IsValid()).ToList();

        // every AudioSource a U# behaviour holds, and which class holds it
        var holder = new Dictionary<AudioSource, string>();
        var handled = new HashSet<AudioSource>();   // held by a class with volGain: that script sets its volume
        var push = new List<VRC.Udon.UdonBehaviour>(); var pushRow = new List<int>();
        var pushCount = new Dictionary<string, int>();
        foreach (var b in all)
        {
            var type = b.GetType();
            var held = new List<AudioSource>();
            for (var t = type; t != null && t != typeof(UdonSharpBehaviour); t = t.BaseType)
                foreach (var f in t.GetFields(F | BindingFlags.DeclaredOnly))
                {
                    if (f.FieldType == typeof(AudioSource)) { var a = f.GetValue(b) as AudioSource; if (a != null) held.Add(a); }
                    else if (f.FieldType == typeof(AudioSource[])) { var arr = f.GetValue(b) as AudioSource[]; if (arr != null) held.AddRange(arr.Where(a => a != null)); }
                }
            foreach (var a in held) if (!holder.ContainsKey(a)) holder[a] = type.Name;
            var gainField = type.GetField("volGain", BindingFlags.Instance | BindingFlags.Public);
            if (gainField == null || gainField.FieldType != typeof(float)) continue;
            foreach (var a in held) handled.Add(a);
            if (held.Count == 0) continue;   // e.g. a CookVessel without a sizzle: nothing to push
            int row;
            if (!PushRow.TryGetValue(type.Name, out row)) { row = CampVolume.Camp; log.Add($"WARNING {type.Name} has volGain but no row here: Camp ({PathOf(b.transform)})"); }
            var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(b);
            if (ub == null) { log.Add($"WARNING no UdonBehaviour behind {type.Name} at {PathOf(b.transform)}"); continue; }
            push.Add(ub); pushRow.Add(row);
            pushCount[type.Name] = (pushCount.TryGetValue(type.Name, out var n) ? n : 0) + 1;
        }

        // RED_SIM rain managers (by name), and their own sources
        var rain = new List<VRC.Udon.UdonBehaviour>(); var rainBase = new List<float>();
        var rainSources = new HashSet<AudioSource>();
        foreach (var m in Object.FindObjectsOfType<MonoBehaviour>(true).Where(m => m != null && m.GetType().Name == "RainParticleManager" && m.gameObject.scene.IsValid()))
        {
            VRC.Udon.UdonBehaviour ub = m is UdonSharpBehaviour usb ? UdonSharpEditorUtility.GetBackingUdonBehaviour(usb) : null;
            if (ub == null) ub = m.GetComponent<VRC.Udon.UdonBehaviour>();
            if (ub == null || rain.Contains(ub)) continue;
            var sv = m.GetType().GetField("SoundVolume", BindingFlags.Instance | BindingFlags.Public);
            float baseV = sv != null && sv.FieldType == typeof(float) ? (float)sv.GetValue(m) : 0.65f;
            rain.Add(ub); rainBase.Add(baseV);
            // its two voices (hidden fields) and anything under the manager's own object
            foreach (var a in m.transform.GetComponentsInChildren<AudioSource>(true)) rainSources.Add(a);
            foreach (var fn in new[] { "DrizzleSource", "DownpourSource" })
            {
                var fv = m.GetType().GetField(fn, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var a = fv != null ? fv.GetValue(m) as AudioSource : null;
                if (a != null) rainSources.Add(a);
            }
            log.Add($"rain: {PathOf(m.transform)} SoundVolume {baseV:F2} x Nature");
        }
        if (rain.Count == 0) log.Add("rain: no RainParticleManager in the scene (RED_SIM missing?): rain sound not on the board");

        // every other source: its volume is set by CampVolume
        var src = new List<AudioSource>(); var srcRow = new List<int>(); var srcBase = new List<float>();
        var guessed = new List<string>(); var byRow = new int[CampVolume.Rows]; var byHolder = new Dictionary<string, int>();
        foreach (var a in Object.FindObjectsOfType<AudioSource>(true).Where(a => a != null && a.gameObject.scene.IsValid()).OrderBy(a => PathOf(a.transform)))
        {
            if (handled.Contains(a) || rainSources.Contains(a) || a.transform.IsChildOf(kit)) continue;
            int row; string h;
            string path = PathOf(a.transform);
            if (holder.TryGetValue(a, out h) && HolderRow.TryGetValue(h, out row)) { }
            else
            {
                string p = path.ToLowerInvariant();
                row = p.Contains("ambience") || p.Contains("swim") || p.Contains("lake") || p.Contains("river") ? CampVolume.Nature
                    : p.Contains("boombox") || p.Contains("cassette") || p.Contains("tape") ? CampVolume.Music : CampVolume.Camp;
                h = h ?? "no script";
                guessed.Add($"{path} ({h}): {RowNames[row]}");
            }
            src.Add(a); srcRow.Add(row); srcBase.Add(a.volume);
            byRow[row]++; byHolder[h] = (byHolder.TryGetValue(h, out var n) ? n : 0) + 1;
        }

        UdonSharpEditorUtility.CopyUdonToProxy(cv);
        cv.rows = rows;
        cv.pushTo = push.ToArray(); cv.pushRow = pushRow.ToArray();
        cv.sources = src.ToArray(); cv.sourceRow = srcRow.ToArray(); cv.sourceBase = srcBase.ToArray();
        cv.rain = rain.ToArray(); cv.rainBase = rainBase.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(cv); EditorUtility.SetDirty(cv);

        log.Add($"volGain scripts: {push.Count} ({string.Join(", ", pushCount.Select(kv => kv.Key + " " + kv.Value + " -> " + RowNames[PushRow.TryGetValue(kv.Key, out var r) ? r : CampVolume.Camp]))}), "
                + $"their {handled.Count} sources left to them");
        log.Add($"sources set by CampVolume: {src.Count} (" + string.Join(", ", Enumerable.Range(0, CampVolume.Rows).Where(i => byRow[i] > 0).Select(i => RowNames[i] + " " + byRow[i]))
                + "; by holder: " + string.Join(", ", byHolder.Select(kv => kv.Key + " " + kv.Value)) + ")");
        if (guessed.Count > 0) log.Add($"row guessed from the path for {guessed.Count}:\n    " + string.Join("\n    ", guessed));
        log.Add($"rain managers: {rain.Count}, their {rainSources.Count} sources left to them");
    }

    // ================================================================================================================ board
    static CampVolumeRow[] Board(Transform kit, CampVolume cv)
    {
        var root = kit.Find("VolumeBoard");
        if (root == null)
        {
            root = new GameObject("VolumeBoard").transform; root.SetParent(kit, false);
            Place(root);
        }
        else
        {
            log.Add($"board: kept its pose {root.position:F2}, face rebuilt");
            foreach (Transform c in root.Cast<Transform>().ToList()) Object.DestroyImmediate(c.gameObject);
            foreach (var c in root.GetComponents<Component>()) if (!(c is Transform)) Object.DestroyImmediate(c);
        }

        // posts, backing board, a little roof: the credits board's build, smaller
        var wood = AssetDatabase.LoadAssetAtPath<Material>("Assets/Road/Generated/road_wood.mat");
        if (wood == null) log.Add("board: WARNING no Assets/Road/Generated/road_wood.mat: default material on the wood");
        void Part(string n, Vector3 pos, Vector3 size)
        {
            var c = GameObject.CreatePrimitive(PrimitiveType.Cube); c.name = n; Object.DestroyImmediate(c.GetComponent<Collider>());
            c.transform.SetParent(root, false); c.transform.localPosition = pos; c.transform.localScale = size;
            if (wood != null) c.GetComponent<Renderer>().sharedMaterial = wood;
            GameObjectUtility.SetStaticEditorFlags(c, StaticEditorFlags.BatchingStatic);
        }
        float top = CY + BoardH / 2;
        Part("post_l", new Vector3(-BoardW / 2 - 0.07f, (top + 0.1f) / 2, 0.03f), new Vector3(0.09f, top + 0.1f, 0.09f));
        Part("post_r", new Vector3(BoardW / 2 + 0.07f, (top + 0.1f) / 2, 0.03f), new Vector3(0.09f, top + 0.1f, 0.09f));
        Part("board", new Vector3(0, CY, 0), new Vector3(BoardW + 0.1f, BoardH + 0.08f, 0.04f));
        Part("roof", new Vector3(0, top + 0.08f, -0.01f), new Vector3(BoardW + 0.3f, 0.04f, 0.18f));
        // solid, but its front stays behind the canvas (z -0.0225): the laser must reach the canvas's own collider first
        var col = root.gameObject.AddComponent<BoxCollider>(); col.center = new Vector3(0, (top + 0.1f) / 2, 0.025f); col.size = new Vector3(BoardW + 0.3f, top + 0.1f, 0.07f);

        float W = BoardW * 1000, H = BoardH * 1000;
        var ui = CampUI.Canvas(root, "UI", W, H, true);
        ui.localPosition = new Vector3(0, CY, -0.0225f);
        var cvs = ui.transform;
        CampUI.Rounded(cvs, "bg", 0, 0, W, H, CampUI.Bg, 40);
        CampUI.Label(cvs, "title", 40, 26, 400, 72, "Volume", 52, CampUI.Ink, true);
        // r33 (Cor): no "just for you, kept for your next visit" line

        const float top0 = 116, rowH = 118, gap = 12, masterGap = 24, cardX = 24;
        float cardW = W - cardX * 2;
        var rows = new CampVolumeRow[CampVolume.Rows];
        float y = top0;
        for (int i = 0; i < CampVolume.Rows; i++)
        {
            var card = CampUI.Rounded(cvs, "Row_" + RowNames[i], cardX, y, cardW, rowH, i == CampVolume.Master ? CampUI.Row : CampUI.Card, 20).transform;
            y += rowH + (i == CampVolume.Master ? masterGap : gap);
            CampUI.Label(card, "name", 28, 0, 180, rowH, RowNames[i], 30, CampUI.Ink, true);

            // the slider: a transparent hit area as tall as the row's middle, a thin track, the blue fill, a white knob
            const float sx = 210, sw = 450, sh = 64, knob = 44, track = 14;
            var srt = CampUI.Box(card, "slider", sx, (rowH - sh) / 2, sw, sh);
            var hit = srt.gameObject.AddComponent<Image>(); hit.color = new Color(0, 0, 0, 0); hit.raycastTarget = true;
            CampUI.Rounded(srt, "track", 0, (sh - track) / 2, sw, track, CampUI.PillOff, track / 2);
            var fillArea = CampUI.Box(srt, "fill area", knob / 2, (sh - track) / 2, sw - knob, track);   // the knob centre's travel
            var fill = CampUI.Rounded(fillArea, "fill", 0, 0, 10, track, CampUI.Go, track / 2);
            var fr = fill.rectTransform; fr.anchorMin = Vector2.zero; fr.anchorMax = new Vector2(1, 1); fr.pivot = new Vector2(0.5f, 0.5f);
            fr.offsetMin = new Vector2(-knob / 2, 0); fr.offsetMax = Vector2.zero;   // from the track's left end to the knob's centre
            var handleArea = CampUI.Box(srt, "handle area", knob / 2, (sh - knob) / 2, sw - knob, knob);
            var hnd = CampUI.Rounded(handleArea, "knob", 0, 0, knob, knob, CampUI.Knob, knob / 2, true);
            var hr = hnd.rectTransform; hr.anchorMin = new Vector2(1, 0); hr.anchorMax = new Vector2(1, 1); hr.pivot = new Vector2(0.5f, 0.5f);
            hr.anchoredPosition = Vector2.zero; hr.sizeDelta = new Vector2(knob, 0);
            var slider = srt.gameObject.AddComponent<Slider>();
            slider.fillRect = fr; slider.handleRect = hr; slider.targetGraphic = hnd;
            slider.direction = Slider.Direction.LeftToRight; slider.minValue = 0; slider.maxValue = 1; slider.wholeNumbers = false; slider.value = CampVolume.Default;   // r33: the middle = the sounds as mixed
            slider.navigation = new Navigation { mode = Navigation.Mode.None };
            slider.transition = Selectable.Transition.ColorTint;
            var sc = slider.colors; sc.normalColor = Color.white; sc.highlightedColor = new Color(0.88f, 0.92f, 1f); sc.pressedColor = new Color(0.78f, 0.85f, 1f);
            sc.selectedColor = Color.white; sc.disabledColor = Color.white; sc.colorMultiplier = 1; sc.fadeDuration = 0.08f; slider.colors = sc;

            var pct = CampUI.Label(card, "percent", 670, 0, 112, rowH, "50%", 28, CampUI.Ink, true, TextAnchor.MiddleRight);

            // the mute pill: its colour is the row's to set (muted: amber), the button only tints it on hover / press
            const float mw = 128, mh = 52;
            var pill = CampUI.Rounded(card, "mute", cardW - 24 - mw, (rowH - mh) / 2, mw, mh, CampUI.PillOff, mh / 2, true);
            var mb = pill.gameObject.AddComponent<Button>();
            mb.targetGraphic = pill; mb.transition = Selectable.Transition.ColorTint;
            var mc = mb.colors; mc.normalColor = Color.white; mc.highlightedColor = new Color(1.25f, 1.25f, 1.25f); mc.pressedColor = new Color(0.8f, 0.8f, 0.8f);
            mc.selectedColor = Color.white; mc.disabledColor = Color.white; mc.colorMultiplier = 1.3f; mc.fadeDuration = 0.08f; mb.colors = mc;
            mb.navigation = new Navigation { mode = Navigation.Mode.None };
            var mt = CampUI.Label(pill.transform, "text", 0, 0, mw, mh, "Mute", 22, CampUI.Ink, true, TextAnchor.MiddleCenter);

            var r = card.gameObject.AddUdonSharpComponent<CampVolumeRow>();
            r.vol = cv; r.row = i; r.slider = slider; r.percent = pct; r.muteBg = pill; r.muteText = mt; r.fill = fill;
            r.onColor = CampUI.Go; r.offColor = CampUI.PillOff; r.mutedPill = CampUI.Accent; r.openPill = CampUI.PillOff; r.mutedInk = CampUI.Bg; r.openInk = CampUI.Ink;
            UdonSharpEditorUtility.CopyProxyToUdon(r); EditorUtility.SetDirty(r);
            var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(r);
            UnityEventTools.AddStringPersistentListener(slider.onValueChanged, ub.SendCustomEvent, "_Changed");
            UnityEventTools.AddStringPersistentListener(mb.onClick, ub.SendCustomEvent, "_Mute");
            rows[i] = r;
        }
        foreach (var rr in root.GetComponentsInChildren<Renderer>(true)) rr.shadowCastingMode = ShadowCastingMode.Off;
        log.Add($"board: {W:F0} x {H:F0} mm canvas, {CampVolume.Rows} rows ({string.Join(", ", RowNames)}), bottom of the last row at {y - gap:F0} mm");
        return rows;
    }

    // beside the credits board, on the side nearer the bus stop spot, facing the people coming off the bus
    static void Place(Transform root)
    {
        var credits = Root(CampCreditsBoard.Name)?.transform;
        var stop = Find("LightsKit/TeleportSpots/Bus stop");
        if (credits == null)
        {
            var at = stop != null ? stop.position + stop.forward * 3f : Vector3.zero;
            root.SetPositionAndRotation(new Vector3(at.x, Ground(at.x, at.z), at.z), stop != null ? Quaternion.LookRotation(Flat(stop.forward)) : Quaternion.identity);
            log.Add($"board: WARNING no {CampCreditsBoard.Name}: stood 3 m in front of the bus stop spot at {root.position:F2}: move it by hand");
            return;
        }
        Vector3 cf = Flat(credits.forward), cr = Flat(credits.right);
        float firstSide = stop != null && Vector3.Dot(stop.position - credits.position, cr) > 0 ? 1f : -1f;
        int mask = ~(1 << Foliage | 1 << Pickup);
        float half = CreditsW / 2 + 0.12f + BoardW / 2 + 0.12f;   // the two boards' faces and posts side by side
        Vector3 best = Vector3.zero; Quaternion bestRot = credits.rotation; float bestScore = -1e9f; string bestWhy = "";
        foreach (float side in new[] { firstSide, -firstSide })
            foreach (float gap in new[] { 0.5f, 0.8f, 0.3f, 1.2f, 1.6f, 2.2f })
                foreach (float fwd in new[] { 0f, -0.3f, 0.3f })
                {
                    var p = credits.position + cr * side * (half + gap) + cf * fwd;
                    p.y = Ground(p.x, p.z);
                    // facing: away from the bus stop spot (its readable side toward it), never more than 25 degrees off the credits board
                    Vector3 face = cf;
                    if (stop != null) { var away = Flat(p - stop.position); if (away.sqrMagnitude > 1e-4f) face = Vector3.RotateTowards(cf, away.normalized, 25f * Mathf.Deg2Rad, 0f); }
                    var rot = Quaternion.LookRotation(face);
                    var hits = Physics.OverlapBox(p + Vector3.up * 1.1f, new Vector3(BoardW / 2 + 0.25f, 0.95f, 0.35f), rot, mask, QueryTriggerInteraction.Ignore)
                                      .Where(c => !(c is TerrainCollider) && !c.transform.IsChildOf(root)).ToList();
                    if (hits.Count > 0) continue;
                    float path = CampsiteLayout.Footpath.Dist(p.x, p.z);
                    if (path < 1.2f) continue;
                    float slope = Mathf.Abs(Ground(p.x + 0.5f, p.z) - Ground(p.x - 0.5f, p.z)) + Mathf.Abs(Ground(p.x, p.z + 0.5f) - Ground(p.x, p.z - 0.5f));
                    float score = -gap - Mathf.Abs(fwd) - slope * 4f - (side == firstSide ? 0f : 1.5f);
                    if (score > bestScore) { bestScore = score; best = p; bestRot = rot; bestWhy = $"{(side == firstSide ? "bus-stop side" : "far side")}, gap {gap:F1} m, {fwd:+0.0;-0.0;0} m fore/aft, footpath {path:F1} m"; }
                }
        if (bestScore < -1e8f)
        {
            best = credits.position + cr * firstSide * (half + 0.5f); best.y = Ground(best.x, best.z); bestRot = credits.rotation;
            bestWhy = "WARNING no clear spot: stood at the default beside the credits board, check it";
        }
        root.SetPositionAndRotation(best, bestRot);
        log.Add($"board: placed at {best:F2} facing {root.forward:F2} ({bestWhy}); credits board at {credits.position:F2}"
                + (stop != null ? $", bus stop spot {Vector3.Distance(Flat(best), Flat(stop.position)):F1} m away" : ", no bus stop spot found"));
    }

    static Vector3 Flat(Vector3 v) { v.y = 0; return v; }

    // terrain height, or whatever stands there (pavement, pad), as the credits board does
    static float Ground(float x, float z)
    {
        var t = Terrain.activeTerrain;
        float y = t != null ? t.SampleHeight(new Vector3(x, 0, z)) + t.transform.position.y : 0f;
        if (Physics.Raycast(new Vector3(x, y + 3, z), Vector3.down, out var hit, 6f, ~(1 << Foliage | 1 << Pickup), QueryTriggerInteraction.Ignore)) y = Mathf.Max(y, hit.point.y);
        return y;
    }
}
