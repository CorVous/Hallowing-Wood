using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// Teleport boards as a clickable map.
// r31 (Cor 12-04, 20:12 video 10:57): an overhead map beside each teleport board's list.
// r33 #19 (Cor 12-04, 13:06-13:56): "get rid of the teleport panel and make it so you can click on different spots on the
// map", "the lake seems to not be the right size in the map", "let me teleport to any cabin as well".
//  Map      Assets/Campsite/Generated/teleport_map.png (1024 px, x and z -300..300, +z up): the r31 top-down render with
//           the water redone. The r31 recolour had painted everything the RED_SIM fog washed out east of the fog line
//           blue, so the lake read about three times too big; now the lake is exactly CampsiteLayout.LakeDist < 0 (the
//           outline the scene's lake was built from) and the washed-out land is forest floor (mech/r33ui/remap.py).
//  Cabins   a teleport spot outside the door of every cabin that has none: Old hut, Ranger cabin, Mossy hut, Pier cabin
//           (the trail cabin and the supply shack had theirs). Each lands 1.8 m out from its door (further or a little
//           round if something stands there), on the ground, facing the door. Made once: a later run keeps the spot
//           where it is (move it by hand if you like).
//  Board    every TeleportBoard (each spot but the supply shack, whose camp options board has the teleports) is ONE
//           canvas now: "Teleport", a line saying to point at a place, and the map. Every other place on the map is a
//           plank with a dot and its name: point at it and click to go there (CampUIButton, as the old Go rows); its
//           dot on the map clicks too. This spot's own place is a yellow dot in a ring, "You are here", not a button.
//           Labels that would overlap move up or down a line. The list panel and the old side map are gone.
//           Pose: an old board (list + side map) is moved right so the new one sits where the pair was (same middle,
//           0.70 m wide instead of 1.13); a new spot's board gets a free place in sight of the landing, as R9Counsel did.
//  Who      counselors only (Cor: "that map should not be there if you're not a camp counselor"): every canvas and laser
//           collider of these boards goes on CampCounselor.staffCanvases / staffColliders (the r31 side maps never were,
//           so everyone saw them); entries of removed boards are dropped.
//  Walk     the boards' laser colliders on layer 17 Walkthrough (as R9TeleportWalk).
// Run R9BoardTheme after it (shapes, wood, border), then R9BoardFog. Idempotent. Does not save.
public static class R9TeleportMap
{
    const string MapPath = "Assets/Campsite/Generated/teleport_map.png";
    const string ShackSpot = "Supply shack";
    const float Half = 300f;                 // the render covers x, z in -300..300
    const float W = 700f, H = 760f;          // the board, mm
    const float MapX = 20f, MapY = 80f, MapS = 660f;
    const float OldPairShift = 0.333f;       // old list (0.46) + 0.02 + old map (0.646): the middle of the pair from the list's middle
    const int PickupLayer = 13, Foliage = 23, Walkthrough = 17;
    static readonly (string name, string building, string door)[] Cabins = {
        ("Old hut", "BuildingsKit/OldHut", "R6Door"),
        ("Ranger cabin", "BuildingsKit/RangerCabin", "R6Door"),
        ("Mossy hut", "BuildingsKit/TrailMossHut_1", "R6Door"),
        ("Pier cabin", "BuildingsKit/PierCabin", "CabinDoor"),
        // r34 (R9SpreadCabins): the two new boarded cabins ("Trail cabin" and "Old hut" moved with theirs)
        ("North cabin", "BuildingsKit/TrailCaretaker_2", "R6Door"),
        ("Fog hut", "BuildingsKit/OldHut_2", "R6Door") };
    static List<string> log;

    [MenuItem("Campsite/Patches/R9TeleportMap (clickable teleport maps, a teleport at every cabin)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        var root = GameObject.Find("LightsKit/TeleportSpots"); if (root == null) return "[R9TeleportMap] no LightsKit/TeleportSpots";
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>("Assets/Lights/Scripts/CampUIButton.asset") == null)
            return "[R9TeleportMap] no Assets/Lights/Scripts/CampUIButton.asset: nothing done";
        var imp = (TextureImporter)AssetImporter.GetAtPath(MapPath);
        if (imp == null) return "[R9TeleportMap] no " + MapPath;
        if (imp.textureType != TextureImporterType.Sprite || imp.maxTextureSize != 1024 || imp.mipmapEnabled != true)
        { imp.textureType = TextureImporterType.Sprite; imp.maxTextureSize = 1024; imp.mipmapEnabled = true; imp.SaveAndReimport(); }
        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(MapPath);
        Physics.SyncTransforms();

        // ---- cabin spots
        foreach (var c in Cabins) Try("spot " + c.name, () => CabinSpot(root.transform, c.name, c.building, c.door));
        Physics.SyncTransforms();

        // ---- boards
        var places = root.transform.Cast<Transform>().ToList();
        var canvases = new List<Canvas>(); var colliders = new List<Collider>();
        int made = 0;
        foreach (var spot in places)
        {
            if (spot.name == ShackSpot) { var o = spot.Find("TeleportBoard"); if (o != null) Object.DestroyImmediate(o.gameObject); continue; }
            Try("board " + spot.name, () =>
            {
                var cv = Board(spot, places, sprite);
                if (cv != null) { canvases.Add(cv); var col = cv.GetComponent<Collider>(); if (col != null) colliders.Add(col); made++; }
            });
        }

        // ---- counselors only
        var cc = Object.FindObjectsOfType<CampCounselor>(true).FirstOrDefault();
        if (cc == null) log.Add("WARNING no CampCounselor: the teleport boards show to everyone");
        else
        {
            UdonSharpEditorUtility.CopyUdonToProxy(cc);
            int cb = cc.staffCanvases?.Length ?? 0, lb = cc.staffColliders?.Length ?? 0;
            var cl = (cc.staffCanvases ?? new Canvas[0]).Where(x => x != null).ToList();
            var ll = (cc.staffColliders ?? new Collider[0]).Where(x => x != null).ToList();
            foreach (var x in canvases) if (!cl.Contains(x)) cl.Add(x);
            foreach (var x in colliders) if (!ll.Contains(x)) ll.Add(x);
            cc.staffCanvases = cl.ToArray(); cc.staffColliders = ll.ToArray();
            UdonSharpEditorUtility.CopyProxyToUdon(cc); EditorUtility.SetDirty(cc);
            log.Add($"counselor-only: staff canvases {cb} -> {cl.Count}, colliders {lb} -> {ll.Count} (removed boards' entries dropped)");
        }

        EditorSceneManager.MarkSceneDirty(root.scene);
        string s = $"[R9TeleportMap] {made} map boards, {places.Count} places\n  " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static void Try(string what, System.Action a)
    {
        try { a(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); }
    }

    static Transform FindPath(string path)
    {
        var parts = path.Split('/');
        var r = EditorSceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == parts[0]);
        if (r == null) return null;
        var t = r.transform;
        for (int i = 1; i < parts.Length && t != null; i++) t = t.Find(parts[i]);
        return t;
    }

    // ================================================================================================================ spots
    static void CabinSpot(Transform root, string name, string buildingPath, string doorName)
    {
        if (root.Find(name) != null) { log.Add($"spot {name}: there already, kept at {root.Find(name).position:F1}"); return; }
        var b = FindPath(buildingPath);
        if (b == null) { log.Add($"spot {name}: WARNING no {buildingPath}: no spot"); return; }
        var door = b.Find(doorName);
        var rs = b.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer)).ToArray();
        Vector3 ctr = b.position;
        if (rs.Length > 0) { var bb = rs[0].bounds; foreach (var r in rs) bb.Encapsulate(r.bounds); ctr = bb.center; }
        Vector3 from = door != null ? door.position : b.position + b.forward * 3f;
        var outDir = from - ctr; outDir.y = 0;
        if (outDir.sqrMagnitude < 0.01f) outDir = b.forward; outDir.y = 0; outDir.Normalize();
        Vector3 best = Vector3.zero; bool ok = false; string how = "";
        foreach (float d in new[] { 1.8f, 2.4f, 3.0f, 3.8f })
        {
            foreach (float ang in new[] { 0f, 20f, -20f, 40f, -40f })
            {
                var dir = Quaternion.Euler(0, ang, 0) * outDir;
                var p = from + dir * d;
                float g = GroundAt(p.x, p.z, from.y + 1.2f);
                if (g < -9000f) continue;
                p.y = g + 0.02f;
                if (Mathf.Abs(p.y - from.y) > 2.5f) continue;                       // a drop or a bank, not the doorstep
                if (CampsiteLayout.LakeE(p.x, p.z) < 1.02f) continue;               // in the lake
                bool blocked = Physics.OverlapCapsule(p + Vector3.up * 0.45f, p + Vector3.up * 1.6f, 0.3f, ~(1 << PickupLayer | 1 << Foliage), QueryTriggerInteraction.Ignore)
                    .Any(c => !(c is TerrainCollider));
                if (blocked) continue;
                best = p; ok = true; how = $"{d:F1} m out from {(door != null ? door.name : "the building's front")}{(ang != 0 ? $", turned {ang:+0;-0}" : "")}";
                break;
            }
            if (ok) break;
        }
        if (!ok) { best = from + outDir * 1.8f; best.y = GroundAt(best.x, best.z, from.y + 1.2f) + 0.02f; how = "WARNING nothing clear found: 1.8 m out from the door anyway, check it"; }
        var t = new GameObject(name).transform; t.SetParent(root, false);
        var face = from - best; face.y = 0;
        t.SetPositionAndRotation(best, Quaternion.LookRotation(face.sqrMagnitude > 1e-4f ? face.normalized : -outDir, Vector3.up));
        log.Add($"spot {name}: made at {best:F1} ({how}), facing the door");
    }

    // ================================================================================================================ board
    static Canvas Board(Transform spot, List<Transform> places, Sprite sprite)
    {
        var board = spot.Find("TeleportBoard");
        string pose;
        if (board == null)
        {
            Physics.SyncTransforms();
            var (pos, rot, how) = TeleportPlace(spot, H / 1000f);
            board = new GameObject("TeleportBoard").transform; board.SetParent(spot, false);
            board.SetPositionAndRotation(pos, rot);
            pose = "new, " + how;
        }
        else if (board.Find("Map") != null && board.Find("Map").GetComponent<Canvas>() != null)
        {   // the r31 pair (list + side map): the new board takes the pair's middle
            board.position += board.right * OldPairShift;
            pose = $"moved {OldPairShift:F2} m right to the old pair's middle";
        }
        else pose = "kept";
        foreach (Transform c in board.Cast<Transform>().ToList()) Object.DestroyImmediate(c.gameObject);
        foreach (var c in board.GetComponents<Component>()) if (!(c is Transform)) Object.DestroyImmediate(c);

        var ui = CampUI.Canvas(board, "UI", W, H, true);
        var cv = ui.transform;
        CampUI.Rounded(cv, "bg", 0, 0, W, H, CampUI.Bg, 30);
        CampUI.Label(cv, "title", 26, 14, 300, 56, "Teleport", 34, CampUI.Ink, true);
        var hint = CampUI.Label(cv, "hint", W - 26 - 360, 14, 360, 56, "Point at a place to go there", 20, CampUI.Muted, false, TextAnchor.MiddleRight);
        hint.raycastTarget = false;
        CampUI.Rounded(cv, "mapframe", MapX - 4, MapY - 4, MapS + 8, MapS + 8, CampUI.Card, 14);
        var img = CampUI.Box(cv, "map", MapX, MapY, MapS, MapS).gameObject.AddComponent<Image>();
        img.sprite = sprite; img.preserveAspect = true; img.raycastTarget = false;

        // markers: dots first, labels after (labels on top); a label that would overlap one already placed moves a line
        var taken = new List<Rect>();
        var order = places.OrderBy(p => p == spot ? 1 : 0).ThenBy(p => p.name).ToList();
        var dots = new List<(Transform p, float x, float y)>();
        foreach (var p in order)
        {
            var w = p.position;
            float u = Mathf.Clamp01((w.x + Half) / (2 * Half)), v = Mathf.Clamp01(1f - (w.z + Half) / (2 * Half));
            dots.Add((p, MapX + u * MapS, MapY + v * MapS));
        }
        foreach (var (p, x, y) in dots) taken.Add(new Rect(x - 12, y - 12, 24, 24));
        int buttons = 0;
        foreach (var (p, x, y) in dots)
        {
            bool here = p == spot;
            string text = here ? "You are here" : p.name;
            const float lh = 40f, fs = 21f;
            float lw = Mathf.Clamp(text.Length * 11.5f + 34f, 90f, 260f);
            // which side, which line: the first spot that stays on the map and clear of earlier labels
            Rect r = default; bool found = false;
            bool rightFirst = x < MapX + MapS * 0.62f;
            foreach (float dy in new[] { 0f, -44f, 44f, -88f, 88f, -132f, 132f })
            {
                foreach (bool right in new[] { rightFirst, !rightFirst })
                {
                    float lx = right ? x + 16f : x - 16f - lw, ly = y - lh / 2 + dy;
                    if (lx < MapX + 4 || lx + lw > MapX + MapS - 4 || ly < MapY + 4 || ly + lh > MapY + MapS - 4) continue;
                    var cand = new Rect(lx, ly, lw, lh);
                    if (taken.Any(t => t.Overlaps(cand) && !(t.width < 30 && t.Contains(new Vector2(x, y))))) continue;
                    r = cand; found = true; break;
                }
                if (found) break;
            }
            if (!found) { r = new Rect(Mathf.Clamp(x + 16f, MapX + 4, MapX + MapS - 4 - lw), Mathf.Clamp(y - lh / 2, MapY + 4, MapY + MapS - 4 - lh), lw, lh); log.Add($"{spot.name}: label {p.name} overlaps (no free line)"); }
            taken.Add(r);

            if (here)
            {
                CampUI.Rounded(cv, "here_ring", x - 15, y - 15, 30, 30, CampUI.Ink, 15);
                CampUI.Rounded(cv, "here_dot", x - 9, y - 9, 18, 18, CampUI.Accent, 9);
                var pill = CampUI.Rounded(cv, "here_label", r.x, r.y, r.width, r.height, CampUI.Card, 12).transform;
                CampUI.Label(pill, "label", 0, 0, r.width, r.height, text, (int)fs, CampUI.Accent, true, TextAnchor.MiddleCenter).raycastTarget = false;
                continue;
            }
            // the dot (a button too) and the name plank (the main button)
            var d = CampUI.Rounded(cv, "dot_" + p.name, x - 10, y - 10, 20, 20, CampUI.Ink, 10, true);
            Bind(d.gameObject.AddComponent<Button>(), d, p, CampUI.Ink, CampUI.Accent);
            var b = CampUI.RowButton(cv, "Place_" + p.name, r.x, r.y, r.width, r.height, CampUI.Row, CampUI.RowHover, CampUI.RowPress, 12);
            CampUI.Label(b.transform, "label", 0, 0, r.width, r.height, text, (int)fs, CampUI.Ink, true, TextAnchor.MiddleCenter).raycastTarget = false;
            Bind(b, null, p, CampUI.Row, CampUI.RowHover);
            buttons++;
        }

        ui.gameObject.layer = Walkthrough;   // players walk through, the laser still hits it (R9TeleportWalk)
        foreach (var rr in board.GetComponentsInChildren<Renderer>(true)) rr.shadowCastingMode = ShadowCastingMode.Off;
        log.Add($"{spot.name}: board {pose} at {board.position:F2}, {buttons} places to click");
        return ui.GetComponent<Canvas>();
    }

    static void Bind(Button b, Image im, Transform target, Color normal, Color hover)
    {
        if (im != null)
        {
            b.targetGraphic = im; b.transition = Selectable.Transition.ColorTint;
            var cb = b.colors; cb.normalColor = Color.white; cb.highlightedColor = new Color(1.25f, 1.1f, 0.8f); cb.pressedColor = new Color(0.8f, 0.8f, 0.8f);
            cb.selectedColor = Color.white; cb.disabledColor = Color.white; cb.colorMultiplier = 1.3f; cb.fadeDuration = 0.08f; b.colors = cb;
            b.navigation = new Navigation { mode = Navigation.Mode.None };
        }
        var ub = b.gameObject.AddUdonSharpComponent<CampUIButton>();
        ub.target = target;
        UdonSharpEditorUtility.CopyProxyToUdon(ub);
        UnityEventTools.AddStringPersistentListener(b.onClick, UdonSharpEditorUtility.GetBackingUdonBehaviour(ub).SendCustomEvent, "_Click");
    }

    // a free spot ahead and to the side of where you land, facing you, its middle 1.25 m over the landing height (R9Counsel)
    static (Vector3, Quaternion, string) TeleportPlace(Transform spot, float h)
    {
        float tw = W / 1000f;
        var f = spot.forward; f.y = 0; f = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
        var r = Vector3.Cross(Vector3.up, f);
        var eye = spot.position + Vector3.up * 1.5f;
        var cands = new[] { (1.0f, 1.1f, "front right"), (-1.0f, 1.1f, "front left"), (1.4f, 0.4f, "right"), (-1.4f, 0.4f, "left"),
                            (1.5f, 1.5f, "front right, further"), (-1.5f, 1.5f, "front left, further"), (1.1f, -0.5f, "behind right"), (-1.1f, -0.5f, "behind left") };
        foreach (var (x, z, how) in cands)
        {
            var p = spot.position + r * x + f * z; p.y = spot.position.y + 1.25f;
            var face = p - eye; face.y = 0; var rot = Quaternion.LookRotation(face.normalized, Vector3.up);
            float ground = GroundAt(p.x, p.z, p.y + 1f);
            if (ground > p.y - h / 2 - 0.15f) continue;
            bool clear = !Physics.OverlapBox(p, new Vector3(tw / 2 + 0.1f, h / 2 + 0.1f, 0.15f), rot, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore)
                .Any(c => !(c is TerrainCollider));
            if (!clear) continue;
            if (Physics.Linecast(eye, p, ~(1 << PickupLayer | 1 << Foliage), QueryTriggerInteraction.Ignore)) continue;
            return (p, rot, how);
        }
        { var p = spot.position + r * 1.0f + f * 1.1f; p.y = spot.position.y + 1.25f; var face = p - eye; face.y = 0;
          return (p, Quaternion.LookRotation(face.normalized, Vector3.up), "WARNING no clear place, front right anyway: check it"); }
    }

    static float GroundAt(float x, float z, float from)
    {
        var t = Terrain.activeTerrain;
        float y = t != null ? t.SampleHeight(new Vector3(x, 0, z)) + t.transform.position.y : -1e4f;
        if (Physics.Raycast(new Vector3(x, from, z), Vector3.down, out var hit, 30f, ~(1 << Foliage | 1 << PickupLayer), QueryTriggerInteraction.Ignore)) y = Mathf.Max(y, hit.point.y);
        return y;
    }
}
