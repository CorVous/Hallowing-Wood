using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Cor 12-04 (20:12 video, 26:52; again 18:06 "can you board up the pier cabins windows?"): the pier cabin's two windows
// are boarded up like the trail cabin's and the old hut's doors (R9BoardedCabins): planks nailed across the outside, a
// CabinBoards on each window (no door), so an axe knocks them off the same way (two good hits a plank, or one hard one).
//   Side window  (the long wall, by the wall lamp): 0.72 x 0.60 m, one fixed pane; 4 planks.
//   Gable window (the end wall): 1.32 x 0.82 m, two casement leaves that stood open outward (one at 27 deg, one at
//                61 deg) and would poke through the planks: both are swung shut about their hinges first; 5 planks.
// Behind the planks the glass stays. An invisible box in each opening keeps anyone from climbing in once the planks are
// off (the cabin is locked: the key and padlock of R7Lore).
// Numbers: measured in Blender on the 19_log_cabin FBX (mech/r33win/win9.py, win10.py; rays against the logs and the
// frames, the wall line fitted from the logs above and below each opening). Blender (x, y, z) -> the model's local
// (-x, z, -y), as R7Lore calibrated. Idempotent: the R33* objects are rebuilt each run; a leaf already shut is left.
// Does not save the scene.
public static class R9PierWindows
{
    const string Gen = "Assets/Buildings/Generated/";
    const string PlankMatPath = "Assets/Campsite/Generated/prop_modular_wooden_pier_planks.mat";
    const string ProgramAsset = "Assets/Buildings/Scripts/CabinBoards.asset";
    public const string DefaultLog = "D:/VRChat Worlds/Campsite/mech/r33win/R9PierWindows_log.txt";
    const float PlankW = 0.15f, PlankT = 0.025f;

    class Win
    {
        public string name;
        public Vector3 centre, outDir;   // Blender: on the fitted wall line, at the opening's mid height; outward
        public float w, h, face;         // the opening; what stands out furthest where the planks lie (from the wall line)
        public Vector3[] planks;         // Blender centres
        public float[] tilt;
        public float len;
    }

    static readonly Win[] Wins = {
        new Win { name = "Side", centre = new Vector3(-1.5551f, -0.3321f, 1.15f), outDir = new Vector3(-0.8318f, -0.555f, 0f),
            w = 0.72f, h = 0.60f, face = 0.025f, len = 0.98f, tilt = new[] { 3f, -5f, 2f, -3f },
            planks = new[] { new Vector3(-1.5998f, -0.3331f, 0.925f), new Vector3(-1.5964f, -0.3453f, 1.075f),
                             new Vector3(-1.5864f, -0.3531f, 1.225f), new Vector3(-1.5831f, -0.3653f, 1.375f) } },
        new Win { name = "Gable", centre = new Vector3(-0.5931f, 1.5305f, 1.17f), outDir = new Vector3(-0.5344f, 0.8452f, 0f),
            w = 1.32f, h = 0.82f, face = 0.146f, len = 1.58f, tilt = new[] { 3f, -5f, 2f, -3f, 4f },
            planks = new[] { new Vector3(-0.6576f, 1.6774f, 0.835f), new Vector3(-0.6699f, 1.6743f, 1.0025f),
                             new Vector3(-0.6779f, 1.6645f, 1.17f), new Vector3(-0.6902f, 1.6615f, 1.3375f),
                             new Vector3(-0.6982f, 1.6517f, 1.505f) } },
    };

    // the gable window's leaves (FBX node name prefixes), their hinge and free edge in Blender, and the line they shut on
    // (hinge to hinge, 1.28 m: the two leaves are 0.625 and 0.64 m)
    static readonly string[] Leaf4 = { "Plane004", "Box117", "Box118", "Box119", "Box120", "Box121", "Box122" };
    static readonly string[] Leaf3 = { "Plane003", "Box111", "Box112", "Box113", "Box114", "Box115", "Box116" };
    static readonly Vector3 H4 = new Vector3(-1.02f, 1.14f, 1.19f), F4 = new Vector3(-0.71f, 1.68f, 1.19f);
    static readonly Vector3 H3 = new Vector3(0.05f, 1.85f, 1.19f), F3 = new Vector3(-0.52f, 2.14f, 1.19f);

    static List<string> log;
    static Transform inst;

    static Vector3 W(Vector3 b) => inst.TransformPoint(new Vector3(-b.x, b.z, -b.y));
    static Vector3 Dir(Vector3 b) => inst.TransformDirection(new Vector3(-b.x, b.z, -b.y)).normalized;

    [MenuItem("Campsite/Patches/R9PierWindows (pier cabin: windows boarded up, axe knocks the planks off)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply() { return Apply(DefaultLog); }

    public static string Apply(string logPath)
    {
        log = new List<string>();
        var cabGo = GameObject.Find("BuildingsKit/PierCabin");
        if (cabGo == null) return Finish("[R9PierWindows] no BuildingsKit/PierCabin: nothing done", logPath);
        var cab = cabGo.transform;
        inst = cab.Find("19_log_cabin"); if (inst == null && cab.childCount > 0) inst = cab.GetChild(0);
        if (inst == null) return Finish("[R9PierWindows] PierCabin has no model child: nothing done", logPath);
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(ProgramAsset) == null)
            return Finish("[R9PierWindows] no program asset " + ProgramAsset + ": nothing done", logPath);
        var plankMat = AssetDatabase.LoadAssetAtPath<Material>(PlankMatPath);
        if (plankMat == null) return Finish("[R9PierWindows] no " + PlankMatPath + ": nothing done", logPath);
        var hitClips = new[] { "stake_hit_0", "stake_hit_1", "stake_hit_2" }.Select(n => AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/CampfireTent/Audio/" + n + ".ogg")).Where(c => c != null).ToArray();
        var offClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Cooking/Audio/chop_1.ogg");
        if (hitClips.Length == 0) log.Add("WARNING no stake_hit clips: the planks are silent");

        // clean
        int gone = 0;
        foreach (Transform c in cab.Cast<Transform>().ToList())
            if (c.name.StartsWith("R33Window")) { Object.DestroyImmediate(c.gameObject); gone++; }
        log.Add($"clean: {gone} old R33Window objects removed");

        // the gable window's open leaves, shut
        var hingeLine = (W(H3) - W(H4)); hingeLine.y = 0f; hingeLine.Normalize();
        ShutLeaf("left leaf", Leaf4, W(H4), W(F4), hingeLine);
        ShutLeaf("right leaf", Leaf3, W(H3), W(F3), -hingeLine);

        foreach (var win in Wins) Board(cab, win, plankMat, hitClips, offClip);

        // the new sources on the volume board's Camp row, as R9Volume lists CabinBoards' sources (not re-run: it would
        // rebuild the board's face that R9BoardTheme restyled)
        AddToVolume(cab);

        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(cab.gameObject.scene);
        return Finish("[R9PierWindows] " + string.Join("\n  ", log), logPath);
    }

    static void ShutLeaf(string what, string[] prefixes, Vector3 hinge, Vector3 free, Vector3 shutDir)
    {
        var parts = inst.GetComponentsInChildren<Transform>(true)
            .Where(t => t != inst && prefixes.Any(p => t.name == p || t.name.StartsWith(p + "_") || t.name.StartsWith(p + " "))).ToList();
        if (parts.Count == 0) { log.Add($"{what}: WARNING no parts named {prefixes[0]}..: not shut"); return; }
        // top-level ones only (a part under another part turns with it)
        parts = parts.Where(t => !parts.Any(o => o != t && t.IsChildOf(o))).ToList();
        var pane = parts.FirstOrDefault(t => t.name.StartsWith(prefixes[0]));
        var rend = pane != null ? pane.GetComponent<Renderer>() : null;
        float leafLen = Vector3.Distance(new Vector3(hinge.x, 0, hinge.z), new Vector3(free.x, 0, free.z));
        Vector3 shutMid = hinge + shutDir * leafLen / 2f;
        if (rend != null)
        {
            var c = rend.bounds.center;
            if (Vector2.Distance(new Vector2(c.x, c.z), new Vector2(shutMid.x, shutMid.z)) < 0.06f) { log.Add($"{what}: already shut"); return; }
        }
        var cur = free - hinge; cur.y = 0f;
        float ang = Vector3.SignedAngle(cur, shutDir, Vector3.up);
        foreach (var t in parts)
        {
            Undo.RecordObject(t, "shut leaf");
            t.RotateAround(hinge, Vector3.up, ang);
            EditorUtility.SetDirty(t);
            if (PrefabUtility.IsPartOfPrefabInstance(t)) PrefabUtility.RecordPrefabInstancePropertyModifications(t);
        }
        string after = "";
        if (rend != null) { var c = rend.bounds.center; after = $", pane centre {Vector2.Distance(new Vector2(c.x, c.z), new Vector2(shutMid.x, shutMid.z)):F3} m from where it should shut"; }
        log.Add($"{what}: {parts.Count} parts turned {ang:F1} deg about the hinge{after}");
    }

    static void Board(Transform cab, Win win, Material plankMat, AudioClip[] hitClips, AudioClip offClip)
    {
        Vector3 outW = Dir(win.outDir); outW.y = 0f; outW.Normalize();
        var root = new GameObject("R33WindowBoards_" + win.name).transform;
        root.SetParent(cab, false);
        root.SetPositionAndRotation(W(win.centre), Quaternion.LookRotation(outW, Vector3.up));
        root.gameObject.layer = 0;

        var planks = new List<Transform>(); var cols = new List<Collider>();
        int[] isl = { 0, 2, 4, 1, 3 };
        for (int i = 0; i < win.planks.Length; i++)
        {
            var mb = new R9BoardedCabins.MeshB();
            R9BoardedCabins.AddPlank(mb, Vector3.zero, Vector3.right, Vector3.up, Vector3.forward, win.len, PlankW + 0.01f, PlankT, isl[i % isl.Length]);
            var go = new GameObject("Plank" + i); go.transform.SetParent(root, false); go.layer = 0;
            go.transform.localPosition = root.InverseTransformPoint(W(win.planks[i]));
            go.transform.localRotation = Quaternion.Euler(0f, 0f, win.tilt[i]);
            go.AddComponent<MeshFilter>().sharedMesh = R9BoardedCabins.SaveMesh(mb.Build(), Gen + "r33_PierCabin_" + win.name + "_plank" + i + ".asset");
            var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = plankMat; mr.shadowCastingMode = ShadowCastingMode.On;
            var bc = go.AddComponent<BoxCollider>();
            bc.size = new Vector3(win.len, PlankW + 0.01f, 0.06f); bc.center = new Vector3(0f, 0f, 0.015f);   // a little proud, for the blade
            planks.Add(go.transform); cols.Add(bc);
        }
        var snd = root.gameObject.AddComponent<AudioSource>();
        snd.playOnAwake = false; snd.loop = false; snd.spatialBlend = 1f; snd.rolloffMode = AudioRolloffMode.Linear;
        snd.minDistance = 1f; snd.maxDistance = 18f; snd.dopplerLevel = 0f; snd.volume = 1f;
        var cb = root.gameObject.AddUdonSharpComponent<CabinBoards>();
        cb.door = null; cb.planks = planks.ToArray(); cb.plankColliders = cols.ToArray();
        cb.plankThick = PlankT; cb.sound = snd; cb.hitClips = hitClips; cb.offClip = offClip;
        // a plank knocked off lands on what is under it (CabinBoards.groundMask): the pier deck may walk on another layer
        Physics.SyncTransforms();
        var start = W(win.planks[0]) + outW * 0.35f + Vector3.up * 0.3f;
        string under;
        if (Physics.Raycast(start, Vector3.down, out var hit, 4f, cb.groundMask, QueryTriggerInteraction.Ignore))
            under = $"lands on {hit.collider.name} {start.y - 0.3f - hit.point.y:F2} m down";
        else if (Physics.Raycast(start, Vector3.down, out hit, 4f, ~0, QueryTriggerInteraction.Ignore))
        {
            cb.groundMask |= 1 << hit.collider.gameObject.layer;
            under = $"lands on {hit.collider.name} (layer {hit.collider.gameObject.layer}, added to its ground mask) {start.y - 0.3f - hit.point.y:F2} m down";
        }
        else under = "WARNING nothing under it within 4 m: a plank knocked off drops 2 m and goes";
        R9Place.Push(cb);

        // the opening stays shut to bodies once the planks are off (a sibling, so an axe hit on it is no plank hit)
        var block = new GameObject("R33WindowBlock_" + win.name).transform;
        block.SetParent(cab, false); block.gameObject.layer = 0;
        block.SetPositionAndRotation(W(win.centre) - outW * 0.08f, root.rotation);
        var bb = block.gameObject.AddComponent<BoxCollider>(); bb.size = new Vector3(win.w, win.h, 0.04f);

        float above = Vector3.Dot(W(win.planks[0]) - W(win.centre), outW);
        log.Add($"{win.name} window: {planks.Count} planks {win.len:F2} m long across {win.w:F2} x {win.h:F2} m, {above:F3} m out from the wall line, CabinBoards (no door) + an invisible box in the opening; a plank knocked off {under}");
    }

    // a still of each boarded window from outside, side by side (mech/r33win/unity_windows.png)
    public static string Shot()
    {
        var cab = GameObject.Find("BuildingsKit/PierCabin"); if (cab == null) return "no cabin";
        var roots = cab.transform.Cast<Transform>().Where(t => t.name.StartsWith("R33WindowBoards_")).ToList();
        var tex = new Texture2D(1200 * Mathf.Max(1, roots.Count), 900, TextureFormat.RGB24, false);
        for (int k = 0; k < roots.Count; k++)
        {
            var r = roots[k];
            var go = new GameObject("WinCam"); var cam = go.AddComponent<Camera>(); cam.nearClipPlane = 0.02f; cam.fieldOfView = 55;
            var rt = new RenderTexture(1200, 900, 24); cam.targetTexture = rt;
            cam.transform.position = r.position + r.forward * 2.4f + r.right * 0.9f + Vector3.up * 0.25f; cam.transform.LookAt(r.position);
            cam.Render(); cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, 1200, 900), 1200 * k, 0);
            RenderTexture.active = null; cam.targetTexture = null; Object.DestroyImmediate(rt); Object.DestroyImmediate(go);
        }
        tex.Apply();
        System.IO.File.WriteAllBytes("D:/VRChat Worlds/Campsite/mech/r33win/unity_windows.png", tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        return "shot " + roots.Count + " windows";
    }

    static void AddToVolume(Transform cab)
    {
        var cv = Object.FindObjectsOfType<CampVolume>(true).FirstOrDefault(c => c.gameObject.scene.IsValid());
        if (cv == null) { log.Add("WARNING no CampVolume: the window boards' sound is not on the volume board"); return; }
        UdonSharpEditorUtility.CopyUdonToProxy(cv);
        var src = (cv.sources ?? new AudioSource[0]).ToList(); var row = (cv.sourceRow ?? new int[0]).ToList(); var bas = (cv.sourceBase ?? new float[0]).ToList();
        // drop the ones that went with the old R33 objects (destroyed: null now), keeping the three lists in step
        for (int i = src.Count - 1; i >= 0; i--) if (src[i] == null && i < row.Count && i < bas.Count) { src.RemoveAt(i); row.RemoveAt(i); bas.RemoveAt(i); }
        int added = 0;
        foreach (Transform c in cab)
        {
            if (!c.name.StartsWith("R33WindowBoards_")) continue;
            var a = c.GetComponent<AudioSource>();
            if (a == null || src.Contains(a)) continue;
            src.Add(a); row.Add(CampVolume.Camp); bas.Add(a.volume); added++;
        }
        cv.sources = src.ToArray(); cv.sourceRow = row.ToArray(); cv.sourceBase = bas.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(cv); EditorUtility.SetDirty(cv);
        log.Add($"volume board: {added} window-board sources on the Camp row ({src.Count} sources in all)");
    }

    static string Finish(string s, string logPath)
    {
        Debug.Log(s);
        try
        {
            var dir = System.IO.Path.GetDirectoryName(logPath);
            if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(logPath, s.Replace("\n", System.Environment.NewLine));
        }
        catch (System.Exception e) { Debug.LogWarning("[R9PierWindows] log file: " + e.Message); }
        return s;
    }
}
