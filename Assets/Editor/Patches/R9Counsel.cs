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

// Round 7 (Cor's VR test 12-03 09:50, notes #28-#31, #34-#36): camp counselors, the supply shack's boards, the shed's
// floor, the credits board. Edits the open scene (Assets/Campsite/TestForestVRC.unity) in place; idempotent (what it
// builds is found by name and rebuilt the same way, what it moves is moved to the same place). Does not save the scene.
//  #28 the shack's spawner board (Woodshed/Supply/Board) moves left on the back wall, clear of the wall's middle post
//      (the post stands at the wall's middle, model x 0; the board now spans model x -1.25..-0.12, the tape board on the
//      right half stays where it is).
//  #29 camp counselors: CampCounselor (Manual sync: counselor player ids + locked) on Woodshed/Supply/Counselor, and a
//      counselor board on the shed's right wall by the door: "Claim camp counselor" while the role is open; for
//      counselors: who the counselors are, Unlock / Lock, Reset all tents (#36). The shed's boards and the teleport
//      boards are shown and laser-clickable only on counselors' clients.
//  #30 the shed's plank deck (R6Shack's box) was built inside out (every face wound inward): its triangles are turned
//      the right way in place (r6_Woodshed_deck, and the same box meshes at the trail caretaker shack and the moss hut).
//  #31 the camp options board (LightsKit/DayNightSwitch/Board: night, rain, teleports) moves onto the shed's left wall,
//      without its posts and roof; counselors only.
//  #34 the credits board is rebuilt beside the walk-in site sign (Roads/RoadProps/Sign_walkin), one scrolling column of
//      cards (models, boulder scans, free assets), each card's entries in two columns; the texts are kept from the
//      board in the scene (whatever other patches added).
//  #35 every teleport spot (LightsKit/TeleportSpots, the bus stop = spawn included) gets a small floating teleport
//      board listing all the other spots and the supply shack (a new spot inside the shed); counselors only.
//  #36 Reset all tents: TentManager._CounselorReset on every tent (SendCustomEvent, two presses).
public static class R9Counsel
{
    const int PickupLayer = 13, Foliage = 23;
    const string ScriptDir = "Assets/Counselor/Scripts/";
    static readonly List<string> log = new List<string>();
    static readonly List<Canvas> staffCanvases = new List<Canvas>();
    static readonly List<Collider> staffColliders = new List<Collider>();

    public static string Apply()
    {
        log.Clear(); staffCanvases.Clear(); staffColliders.Clear();
        var scene = EditorSceneManager.GetActiveScene();
        Physics.SyncTransforms();

        Try("decks", FlipDecks);
        Transform supply = null; bool shedOk = false;
        Try("shed", () => shedOk = Shed(out supply));
        Try("teleport boards", TeleportBoards);
        Try("credits", Credits);
        if (shedOk) Try("counselor", () => Counselor(supply));
        else log.Add("WARNING the shed was not set up: no counselor board, the boards stay visible to everyone");

        EditorSceneManager.MarkSceneDirty(scene);
        string s = "[R9Counsel] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    [MenuItem("Campsite/Patches/R9Counsel (camp counselors, shack boards, credits)")]
    static void Menu() { Apply(); }

    static void Try(string what, System.Action a)
    {
        try { a(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); }
    }

    // ================================================================================================================
    // #30 the decks: R6Shack's BoxMesh wound every face inward
    // ================================================================================================================
    static void FlipDecks()
    {
        var paths = AssetDatabase.FindAssets("r6_ t:Mesh", new[] { "Assets/Buildings/Generated" }).Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => p.EndsWith("_deck.asset") || p.Contains("_step")).ToList();
        int flipped = 0; var ok = new List<string>();
        foreach (var p in paths)
        {
            var m = AssetDatabase.LoadAssetAtPath<Mesh>(p); if (m == null) continue;
            var v = m.vertices; var t = m.triangles; var c = m.bounds.center;
            double out_ = 0;
            for (int i = 0; i < t.Length; i += 3)
            {
                var n = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
                var mid = (v[t[i]] + v[t[i + 1]] + v[t[i + 2]]) / 3f - c;
                out_ += Vector3.Dot(n, mid);
            }
            if (out_ >= 0) { ok.Add(m.name); continue; }
            for (int i = 0; i < t.Length; i += 3) { int k = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = k; }
            m.triangles = t; m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
            EditorUtility.SetDirty(m); AssetDatabase.SaveAssetIfDirty(m);
            flipped++; log.Add($"deck: {m.name} was inside out ({t.Length / 3} triangles turned outward)");
        }
        if (flipped == 0) log.Add($"decks: {ok.Count} box meshes already face outward ({string.Join(", ", ok)})");
    }

    // ================================================================================================================
    // the shed: model frame (R6Shack's "-x,z,-y": model (x, y, z up) -> the model root's local (-x, z, -y), x1.15)
    // ================================================================================================================
    static Transform inst; static float floorY;
    static Vector3 W(float x, float y, float z) => inst.TransformPoint(new Vector3(-x, z, -y));
    static Vector3 Dir(float x, float y) { var d = inst.TransformDirection(new Vector3(-x, 0, -y)); d.y = 0; return d.normalized; }
    static Vector2 Model(Vector3 world) { var l = inst.InverseTransformPoint(world); return new Vector2(-l.x, -l.z); }

    static bool Shed(out Transform supply)
    {
        supply = null;
        var shed = GameObject.Find("BuildingsKit/Woodshed")?.transform;
        if (shed == null) { log.Add("shed: no BuildingsKit/Woodshed"); return false; }
        inst = shed.Find("07_old_wooden_shed");
        supply = shed.Find("Supply");
        var pivot = shed.Find("R6Door");
        if (inst == null || supply == null) { log.Add("shed: no model or no Supply under the woodshed"); return false; }
        if (pivot != null && Vector3.Distance(pivot.position, W(1.07f, -1.285f, 0)) > 0.12f)
        { log.Add($"shed: WARNING the model frame does not match (door hinge {Vector3.Distance(pivot.position, W(1.07f, -1.285f, 0)):F2} m off): nothing moved"); return false; }
        var deck = shed.Find("R6Deck")?.GetComponent<Renderer>();
        floorY = deck != null ? deck.bounds.max.y : W(0, 0, 0).y;
        Physics.SyncTransforms();

        // #28 the spawner board: the back wall's left half (the wall's middle post at model x 0)
        var board = supply.Find("Board");
        if (board != null)
        {
            var was = Model(board.position);
            WallBoard(board, new Vector2(-0.69f, 1.29f), new Vector2(0, 1), 1.5f, 1.3f, 0.8f);
            var now = Model(board.position);
            log.Add($"shack board: model x {was.x:F2} -> {now.x:F2} (spans {now.x - 0.565f:F2}..{now.x + 0.565f:F2}; the post is at -0.04..0.04)");
            Staff(board);
        }
        else log.Add("shack board: WARNING no Supply/Board");
        var tapes = supply.Find("TapeBoard");
        if (tapes != null)
        {
            var m = Model(tapes.position); float hw = 0.52f / 1.15f;
            log.Add($"tape board: stays, spans model x {m.x - hw:F2}..{m.x + hw:F2}{(m.x - hw < 0.05f ? " (WARNING over the post)" : ", clear of the post")}");
            Staff(tapes);
        }

        // #31 the camp options board onto the left wall, front half (over the log stack, beside the counter)
        var opt = GameObject.Find("LightsKit/DayNightSwitch/Board")?.transform;
        if (opt != null)
        {
            int parts = 0;
            foreach (var n in new[] { "post_l", "post_r", "board", "roof" })
                for (var c = opt.Find(n); c != null; c = opt.Find(n)) { Object.DestroyImmediate(c.gameObject); parts++; }
            foreach (var bc in opt.GetComponents<Collider>()) { Object.DestroyImmediate(bc); parts++; }
            var ui = opt.Find("UI"); if (ui != null) { ui.localPosition = Vector3.zero; ui.localRotation = Quaternion.identity; }
            WallBoard(opt, new Vector2(-1.46f, -0.58f), new Vector2(-1, 0), 1.5f, 1.2f, 0.9f);
            log.Add($"options board: on the shed's left wall at {opt.position:F2}{(parts > 0 ? $" ({parts} posts / roof / board parts removed)" : "")}");
            Staff(opt);
        }
        else log.Add("options board: WARNING no LightsKit/DayNightSwitch/Board");

        // a teleport spot inside the shed, facing the boards on the back wall
        var spots = GameObject.Find("LightsKit/TeleportSpots")?.transform;
        if (spots != null)
        {
            var t = spots.Find(ShackSpot); if (t == null) { t = new GameObject(ShackSpot).transform; t.SetParent(spots, false); }
            var p = W(0.35f, -0.55f, 0); p.y = floorY + 0.02f;
            t.SetPositionAndRotation(p, Quaternion.LookRotation(Dir(0, 1), Vector3.up));
        }
        return true;
    }

    const string ShackSpot = "Supply shack";

    // a board's face 3.5 cm in front of the wall: `at` a point of the wall line (model), `into` the model direction into
    // the wall, `h` the face's middle over the floor. Rays from 0.9 m inside, the nearest hit on the shed's model.
    static void WallBoard(Transform board, Vector2 at, Vector2 into, float h, float w, float hgt)
    {
        var dir = Dir(into.x, into.y); var side = Vector3.Cross(Vector3.up, dir);
        var c = W(at.x, at.y, 0); c.y = floorY + h;
        var o = c - dir * 0.9f; float best = float.MaxValue; int n = 0;
        foreach (float dx in new[] { -0.3f, 0f, 0.3f })
            foreach (float dy in new[] { -0.3f, 0.3f })
            {
                var s = o + side * (dx * w) + Vector3.up * (dy * hgt);
                foreach (var hit in Physics.RaycastAll(s, dir, 2f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore))
                    if (hit.collider.transform.IsChildOf(inst)) { best = Mathf.Min(best, hit.distance); n++; }
            }
        var face = best < 2f ? o + dir * (best - 0.035f) : c - dir * 0.035f;
        if (best >= 2f) log.Add($"WARNING {board.name}: no wall found by ray, placed on the model's wall line");
        board.SetPositionAndRotation(face, Quaternion.LookRotation(dir, Vector3.up));   // the canvas is read from its -Z side
    }

    // a counselor-only board: its canvases and their laser colliders
    static void Staff(Transform root)
    {
        foreach (var cv in root.GetComponentsInChildren<Canvas>(true))
        {
            if (!staffCanvases.Contains(cv)) staffCanvases.Add(cv);
            foreach (var col in cv.GetComponents<Collider>()) if (!staffColliders.Contains(col)) staffColliders.Add(col);
        }
    }

    // ================================================================================================================
    // #29 #36 the counselor board and its logic
    // ================================================================================================================
    const float CW = 0.9f, CH = 0.5f;
    static void Counselor(Transform supply)
    {
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(ScriptDir + "CampCounselor.asset") == null
            || AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(ScriptDir + "CounselorButton.asset") == null)
        { log.Add("counselor: WARNING no program assets " + ScriptDir + "CampCounselor.asset / CounselorButton.asset (make them and compile first): not built"); return; }

        var logicT = supply.Find("Counselor"); if (logicT == null) { logicT = new GameObject("Counselor").transform; logicT.SetParent(supply, false); }
        var cc = logicT.GetComponent<CampCounselor>(); if (cc == null) cc = logicT.gameObject.AddUdonSharpComponent<CampCounselor>();

        var old = supply.Find("CounselorBoard"); if (old != null) Object.DestroyImmediate(old.gameObject);
        var board = new GameObject("CounselorBoard").transform; board.SetParent(supply, false);
        WallBoard(board, new Vector2(1.46f, -0.58f), new Vector2(1, 0), 1.45f, CW, CH);
        var ui = CampUI.Canvas(board, "UI", CW * 1000, CH * 1000, true);
        var cv = ui.transform;
        CampUI.Rounded(cv, "bg", 0, 0, CW * 1000, CH * 1000, CampUI.Bg, 36);

        void Bind(Button b, string ev)
        {
            var cb = b.gameObject.AddUdonSharpComponent<CounselorButton>();
            cb.counselor = cc; cb.eventName = ev;
            UdonSharpEditorUtility.CopyProxyToUdon(cb);
            var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(cb);
            UnityEventTools.AddStringPersistentListener(b.onClick, ub.SendCustomEvent, "_Click");
        }
        (Text label, Text sub, Text go) Row(Transform parent, string name, float y, string label, string sub, string go, Color goColor, Color goInk, string ev)
        {
            var b = CampUI.RowButton(parent, name, 24, y, CW * 1000 - 48, 140, CampUI.Row, CampUI.RowHover, CampUI.RowPress, 20);
            var l = CampUI.Label(b.transform, "label", 28, 18, 560, 56, label, 36, CampUI.Ink, true);
            var s = CampUI.Label(b.transform, "sub", 28, 78, 560, 40, sub, 24, CampUI.Muted, false);
            var pill = CampUI.Rounded(b.transform, "go", CW * 1000 - 48 - 180, 38, 152, 64, goColor, 32).transform;
            var g = CampUI.Label(pill, "text", 0, 0, 152, 64, go, 28, goInk, true, TextAnchor.MiddleCenter);
            Bind(b, ev);
            return (l, s, g);
        }

        // for everyone while the role is open
        var claim = CampUI.Box(cv, "claim", 0, 0, CW * 1000, CH * 1000);
        CampUI.Label(claim, "title", 40, 28, 820, 60, "Camp counselor", 46, CampUI.Ink, true);
        CampUI.Label(claim, "body", 40, 96, 820, 150, "Counselors look after the supply shack, the camp options and the teleport boards at every teleport spot.", 27, CampUI.Muted, false, TextAnchor.UpperLeft, 1.05f);
        Row(claim, "Claim", 336, "Claim camp counselor", "Opens the shack's boards for you", "Claim", CampUI.Go, Color.white, "_Claim");

        // for counselors
        var staff = CampUI.Box(cv, "staff", 0, 0, CW * 1000, CH * 1000);
        CampUI.Label(staff, "title", 40, 24, 820, 56, "You're a camp counselor", 40, CampUI.Ink, true);
        var status = CampUI.Label(staff, "status", 40, 80, 820, 60, "No counselors yet", 24, CampUI.Muted, false, TextAnchor.UpperLeft);
        status.verticalOverflow = VerticalWrapMode.Truncate; status.resizeTextForBestFit = true; status.resizeTextMinSize = 16; status.resizeTextMaxSize = 24;
        var lk = Row(staff, "Lock", 170, "Let others claim it", "Shows the claim button again", "Unlock", CampUI.Go, Color.white, "_ToggleLock");
        var rs = Row(staff, "ResetTents", 326, "Reset all tents", "Takes every tent down, for everyone", "Reset", CampUI.Accent, CampUI.Bg, "_ResetTents");
        staff.gameObject.SetActive(false);

        // wire
        var tents = Object.FindObjectsOfType<TentManager>(true).Select(t => UdonSharpEditorUtility.GetBackingUdonBehaviour(t)).Where(u => u != null).ToArray();
        cc.staffCanvases = staffCanvases.Where(c => c != null).ToArray();
        cc.staffColliders = staffColliders.Where(c => c != null).ToArray();
        cc.boardCanvas = ui.GetComponent<Canvas>(); cc.boardCollider = ui.GetComponent<Collider>();
        cc.claimCard = claim.gameObject; cc.staffCard = staff.gameObject;
        cc.status = status; cc.lockLabel = lk.label; cc.lockSub = lk.sub; cc.lockGo = lk.go;
        cc.resetLabel = rs.label; cc.resetGo = rs.go; cc.tents = tents;
        UdonSharpEditorUtility.CopyProxyToUdon(cc); EditorUtility.SetDirty(cc);
        foreach (var r in board.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.Off;
        log.Add($"counselor: CampCounselor on Supply/Counselor, board on the shed's right wall by the door at {board.position:F2}; "
                + $"{cc.staffCanvases.Length} counselor-only canvases ({cc.staffColliders.Length} laser colliders), {tents.Length} tent(s) for Reset");
        if (tents.Length == 0) log.Add("counselor: WARNING no TentManager in the scene: Reset all tents does nothing");
    }

    // ================================================================================================================
    // #35 a small teleport board at every teleport spot
    // ================================================================================================================
    const float TW = 0.46f;
    static void TeleportBoards()
    {
        var spots = GameObject.Find("LightsKit/TeleportSpots")?.transform;
        if (spots == null) { log.Add("teleport boards: no LightsKit/TeleportSpots"); return; }
        var all = spots.Cast<Transform>().ToList();
        // the shack spot last
        all = all.Where(t => t.name != ShackSpot).Concat(all.Where(t => t.name == ShackSpot)).ToList();
        int made = 0; var notes = new List<string>();
        foreach (var spot in all)
        {
            var old = spot.Find("TeleportBoard"); if (old != null) Object.DestroyImmediate(old.gameObject);
            if (spot.name == ShackSpot) continue;                // the options board in the shed has the teleports
            var others = all.Where(t => t != spot).ToList();
            float h = 24 + 60 + others.Count * 78 + 16;
            Physics.SyncTransforms();
            var (pos, rot, how) = TeleportPlace(spot, h / 1000f);
            var board = new GameObject("TeleportBoard").transform; board.SetParent(spot, false);
            board.SetPositionAndRotation(pos, rot);
            var ui = CampUI.Canvas(board, "UI", TW * 1000, h, true);
            var cv = ui.transform;
            CampUI.Rounded(cv, "bg", 0, 0, TW * 1000, h, CampUI.Bg, 28);
            CampUI.Label(cv, "title", 28, 20, TW * 1000 - 56, 56, "Teleport", 34, CampUI.Ink, true);
            for (int i = 0; i < others.Count; i++)
            {
                var b = CampUI.RowButton(cv, "Teleport_" + i, 14, 84 + i * 78, TW * 1000 - 28, 70, CampUI.Row, CampUI.RowHover, CampUI.RowPress, 16);
                var l = CampUI.Label(b.transform, "label", 20, 0, TW * 1000 - 28 - 120, 70, others[i].name, 26, CampUI.Ink, true);
                l.resizeTextForBestFit = true; l.resizeTextMinSize = 18; l.resizeTextMaxSize = 26;
                var go = CampUI.Rounded(b.transform, "go", TW * 1000 - 28 - 96, 13, 82, 44, CampUI.Go, 22).transform;
                CampUI.Label(go, "text", 0, 0, 82, 44, "Go", 22, Color.white, true, TextAnchor.MiddleCenter);
                var cb = b.gameObject.AddUdonSharpComponent<CampUIButton>();
                cb.target = others[i];
                UdonSharpEditorUtility.CopyProxyToUdon(cb);
                UnityEventTools.AddStringPersistentListener(b.onClick, UdonSharpEditorUtility.GetBackingUdonBehaviour(cb).SendCustomEvent, "_Click");
            }
            foreach (var r in board.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.Off;
            Staff(board);
            made++; notes.Add($"{spot.name} ({how})");
        }
        log.Add($"teleport boards: {made} ({string.Join(", ", notes)}), each listing the {all.Count - 1} other spots");
    }

    // a free spot ahead and to the side of where you land, facing you, its middle 1.25 m over the landing height
    static (Vector3, Quaternion, string) TeleportPlace(Transform spot, float h)
    {
        var f = spot.forward; f.y = 0; f = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
        var r = Vector3.Cross(Vector3.up, f);
        var eye = spot.position + Vector3.up * 1.5f;
        var cands = new[] { (0.85f, 0.95f, "front right"), (-0.85f, 0.95f, "front left"), (1.2f, 0.35f, "right"), (-1.2f, 0.35f, "left"),
                            (1.3f, 1.3f, "front right, further"), (-1.3f, 1.3f, "front left, further"), (0.9f, -0.4f, "behind right"), (-0.9f, -0.4f, "behind left") };
        foreach (var (x, z, how) in cands)
        {
            var p = spot.position + r * x + f * z; p.y = spot.position.y + 1.25f;
            var face = p - eye; face.y = 0; var rot = Quaternion.LookRotation(face.normalized, Vector3.up);
            float ground = GroundAt(p.x, p.z, p.y + 1f);
            if (ground > p.y - h / 2 - 0.25f) continue;          // the ground or a step comes up under it
            bool clear = !Physics.OverlapBox(p, new Vector3(TW / 2 + 0.1f, h / 2 + 0.1f, 0.15f), rot, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore)
                .Any(c => !(c is TerrainCollider));
            if (!clear) continue;
            // in sight of the landing spot
            if (Physics.Linecast(eye, p, ~(1 << PickupLayer | 1 << Foliage), QueryTriggerInteraction.Ignore)) continue;
            return (p, rot, how);
        }
        { var p = spot.position + r * 0.85f + f * 0.95f; p.y = spot.position.y + 1.25f; var face = p - eye; face.y = 0;
          return (p, Quaternion.LookRotation(face.normalized, Vector3.up), "WARNING no clear place, front right anyway"); }
    }

    static float GroundAt(float x, float z, float from)
    {
        var t = Terrain.activeTerrain;
        float y = t != null ? t.SampleHeight(new Vector3(x, 0, z)) + t.transform.position.y : -1e4f;
        if (Physics.Raycast(new Vector3(x, from, z), Vector3.down, out var hit, 30f, ~(1 << Foliage | 1 << PickupLayer), QueryTriggerInteraction.Ignore)) y = Mathf.Max(y, hit.point.y);
        return y;
    }

    // ================================================================================================================
    // #34 the credits board beside the walk-in site sign, scrolling
    // ================================================================================================================
    const float BW = 1.7f, BH = 1.25f, BCY = 1.45f;
    class Section { public string key, head, body, foot; }

    static void Credits()
    {
        var sign = GameObject.Find("Sign_walkin")?.transform;
        if (sign == null) { log.Add("credits: no Sign_walkin in the scene: board left as it is"); return; }

        // the texts as they stand in the scene (other patches add to them), else the kit's own
        var defaults = new[] {
            new Section { key = "models", head = "Models, CC BY 4.0 (Sketchfab)", body = CampCreditsBoard.ModelsText() },
            new Section { key = "boulders", head = "Boulder scans, CC BY 4.0 (Sketchfab)", body = CampCreditsBoard.BouldersText(), foot = CampCreditsBoard.ByNote },
            new Section { key = "free", head = "Free assets, sounds and tools", body = CampCreditsBoard.FreeText() } };
        string title = "Credits", thanks = "Thank you to everyone who shared the work this campsite is built from.";
        var olds = Object.FindObjectsOfType<Transform>(true).Where(t => t.parent == null && t.name == CampCreditsBoard.Name).ToList();
        int kept = 0;
        if (olds.Count > 0)
        {
            var o = olds[0];
            Text Find(Transform root, string name) => root.GetComponentsInChildren<Text>(true).FirstOrDefault(x => x.name == name);
            var tt = o.Find("UI/title")?.GetComponent<Text>(); if (tt != null) title = tt.text;
            var th = o.Find("UI/thanks")?.GetComponent<Text>(); if (th != null) thanks = th.text;
            foreach (var s in defaults)
            {
                var card = o.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == "card_" + s.key);
                if (card == null) continue;
                var head = Find(card, "head"); if (head != null) s.head = head.text;
                var body = Find(card, "body");
                var a = Find(card, "col_a"); var b = Find(card, "col_b");
                if (body != null) { s.body = body.text; kept++; }
                else if (a != null) { s.body = a.text + (b != null && b.text.Length > 0 ? "\n\n" + b.text : ""); kept++; }
                var foot = Find(card, "foot"); if (foot != null) s.foot = foot.text;
            }
        }
        foreach (var o in olds) Object.DestroyImmediate(o.gameObject);
        Physics.SyncTransforms();

        // where: in line with the sign, beside it (its face 1.1 m wide), off the footpath
        var right = sign.right; right.y = 0; right.Normalize(); var fwd = sign.forward; fwd.y = 0; fwd.Normalize();
        int mask = ~(1 << Foliage | 1 << PickupLayer);
        Vector3 best = Vector3.zero; float bestScore = -1e9f; string bestHow = "";
        var rot = Quaternion.LookRotation(fwd, Vector3.up);
        foreach (float d in new[] { 1.95f, 2.3f, 2.7f, 3.2f, -1.95f, -2.3f, -2.7f, -3.2f })
            foreach (float back in new[] { 0f, 0.5f, -0.5f, 1.0f })
            {
                var p = sign.position + right * d + fwd * back;
                float y = GroundAt(p.x, p.z, p.y + 3f); p.y = y;
                if (Physics.OverlapBox(p + Vector3.up * 1.25f, new Vector3(BW / 2 + 0.25f, 0.95f, 0.35f), rot, mask, QueryTriggerInteraction.Ignore).Any(c => !(c is TerrainCollider))) continue;
                if (CampsiteLayout.Footpath.Dist(p.x, p.z) < 1.4f) continue;
                float slope = Mathf.Abs(GroundAt(p.x + 0.5f, p.z, y + 3) - GroundAt(p.x - 0.5f, p.z, y + 3)) + Mathf.Abs(GroundAt(p.x, p.z + 0.5f, y + 3) - GroundAt(p.x, p.z - 0.5f, y + 3));
                float score = -Mathf.Abs(d) * 0.5f - (d < 0 ? 0.3f : 0f) - Mathf.Abs(back) * 0.8f - slope * 4f;
                if (score > bestScore) { bestScore = score; best = p; bestHow = $"{(d > 0 ? "right" : "left")} of the sign, {Mathf.Abs(d):F2} m{(back != 0 ? $", {back:+0.0;-0.0} m back" : "")}"; }
            }
        if (bestScore < -1e8f) { best = sign.position + right * 1.95f; best.y = GroundAt(best.x, best.z, best.y + 3f); bestHow = "WARNING no clear spot, right of the sign anyway"; }

        var root = new GameObject(CampCreditsBoard.Name).transform;
        root.SetPositionAndRotation(best, rot);
        var wood = AssetDatabase.LoadAssetAtPath<Material>("Assets/Road/Generated/road_wood.mat");
        void Part(string n, Vector3 pos, Vector3 size)
        {
            var c = GameObject.CreatePrimitive(PrimitiveType.Cube); c.name = n; Object.DestroyImmediate(c.GetComponent<Collider>());
            c.transform.SetParent(root, false); c.transform.localPosition = pos; c.transform.localScale = size;
            if (wood != null) c.GetComponent<Renderer>().sharedMaterial = wood;
            GameObjectUtility.SetStaticEditorFlags(c, StaticEditorFlags.BatchingStatic);
        }
        float top = BCY + BH / 2;
        foreach (var (n, sx) in new[] { ("post_l", -1f), ("post_r", 1f) })
        {   // each post down to the ground under it (and 0.2 m into it)
            var at = root.TransformPoint(new Vector3(sx * (BW / 2 + 0.07f), 0, 0.03f));
            float bottom = Mathf.Min(GroundAt(at.x, at.z, at.y + 3f), best.y) - best.y - 0.2f, ptop = top + 0.1f;
            Part(n, new Vector3(sx * (BW / 2 + 0.07f), (ptop + bottom) / 2, 0.03f), new Vector3(0.09f, ptop - bottom, 0.09f));
        }
        Part("board", new Vector3(0, BCY, 0), new Vector3(BW + 0.1f, BH + 0.08f, 0.04f));
        Part("roof", new Vector3(0, top + 0.08f, -0.01f), new Vector3(BW + 0.3f, 0.04f, 0.18f));
        var col = root.gameObject.AddComponent<BoxCollider>(); col.center = new Vector3(0, (top + 0.1f) / 2, 0.03f); col.size = new Vector3(BW + 0.3f, top + 0.1f, 0.1f);

        // the face: header, then a scroll view of cards
        var ui = CampUI.Canvas(root, "UI", BW * 1000, BH * 1000, true);
        ui.localPosition = new Vector3(0, BCY, -0.0225f);
        var cv = ui.transform;
        float W = BW * 1000, H = BH * 1000;
        CampUI.Rounded(cv, "bg", 0, 0, W, H, CampUI.Bg, 40);
        CampUI.Label(cv, "title", 48, 28, 900, 80, title, 64, CampUI.Ink, true);
        CampUI.Label(cv, "thanks", 48, 106, W - 96, 40, thanks, 28, CampUI.Muted, false);
        const float top0 = 166, pad = 24, bar = 16, gap = 14;
        float viewH = H - top0 - pad, viewW = W - pad * 2 - bar - gap;
        var view = CampUI.Box(cv, "view", pad, top0, viewW, viewH);
        var vim = view.gameObject.AddComponent<Image>(); vim.color = new Color(0, 0, 0, 0); vim.raycastTarget = true;   // what the laser drags
        view.gameObject.AddComponent<RectMask2D>();
        var content = new GameObject("content", typeof(RectTransform)).GetComponent<RectTransform>(); content.gameObject.layer = view.gameObject.layer;
        content.SetParent(view, false);
        content.anchorMin = new Vector2(0, 1); content.anchorMax = new Vector2(1, 1); content.pivot = new Vector2(0.5f, 1);
        content.anchoredPosition = Vector2.zero; content.sizeDelta = new Vector2(0, viewH);
        var vl = content.gameObject.AddComponent<VerticalLayoutGroup>();
        vl.spacing = 20; vl.childControlWidth = true; vl.childControlHeight = true; vl.childForceExpandWidth = true; vl.childForceExpandHeight = false;
        var fit = content.gameObject.AddComponent<ContentSizeFitter>(); fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        int entries = 0;
        foreach (var s in defaults)
        {
            var card = CampUI.Rounded(content, "card_" + s.key, 0, 0, viewW, 100, CampUI.Card, 28);
            var cl = card.gameObject.AddComponent<VerticalLayoutGroup>();
            cl.padding = new RectOffset(36, 36, 28, 32); cl.spacing = 14;
            cl.childControlWidth = true; cl.childControlHeight = true; cl.childForceExpandWidth = true; cl.childForceExpandHeight = false;
            var head = CampUI.Label(card.transform, "head", 0, 0, 100, 48, s.head, 32, CampUI.Ink, true);
            head.gameObject.AddComponent<LayoutElement>().minHeight = 44;
            var div = CampUI.Rect(card.transform, "divider", 0, 0, 100, 2, CampUI.Divider);
            var dle = div.gameObject.AddComponent<LayoutElement>(); dle.minHeight = 2; dle.preferredHeight = 2;
            var cols = CampUI.Box(card.transform, "cols", 0, 0, 100, 100);
            var hl = cols.gameObject.AddComponent<HorizontalLayoutGroup>();
            hl.spacing = 56; hl.childControlWidth = true; hl.childControlHeight = true; hl.childForceExpandWidth = true; hl.childForceExpandHeight = false;
            var paras = s.body.Replace("\r", "").Split(new[] { "\n\n" }, System.StringSplitOptions.RemoveEmptyEntries).ToList();
            entries += paras.Count;
            // two columns about equally long (by lines, roughly)
            int total = paras.Sum(p => 1 + p.Length / 48), acc = 0, split = paras.Count;
            for (int i = 0; i < paras.Count; i++) { acc += 1 + paras[i].Length / 48; if (acc * 2 >= total) { split = i + 1; break; } }
            foreach (var (n, txt) in new[] { ("col_a", string.Join("\n\n", paras.Take(split))), ("col_b", string.Join("\n\n", paras.Skip(split))) })
            {
                var t = CampUI.Label(cols, n, 0, 0, 100, 100, txt, 24, CampUI.Muted, false, TextAnchor.UpperLeft, 1.08f, true);
                var le = t.gameObject.AddComponent<LayoutElement>(); le.preferredWidth = 1; le.flexibleWidth = 1;
            }
            if (!string.IsNullOrEmpty(s.foot))
            {
                var ft = CampUI.Label(card.transform, "foot", 0, 0, 100, 40, s.foot, 21, CampUI.Muted, false, TextAnchor.UpperLeft, 1.05f);
                ft.color = new Color(CampUI.Muted.r, CampUI.Muted.g, CampUI.Muted.b, 0.8f);
            }
        }

        // the scrollbar on the right, the scroll view
        var track = CampUI.Rounded(cv, "scrollbar", W - pad - bar, top0, bar, viewH, CampUI.Divider, 8, true);
        var area = CampUI.Box(track.transform, "area", 0, 0, bar, viewH);
        area.anchorMin = Vector2.zero; area.anchorMax = Vector2.one; area.pivot = new Vector2(0.5f, 0.5f); area.anchoredPosition = Vector2.zero; area.sizeDelta = Vector2.zero;
        var handle = CampUI.Rounded(area, "handle", 0, 0, bar, 100, CampUI.Muted, 8, true);
        var hr = handle.rectTransform; hr.anchorMin = Vector2.zero; hr.anchorMax = Vector2.one; hr.pivot = new Vector2(0.5f, 0.5f); hr.anchoredPosition = Vector2.zero; hr.sizeDelta = Vector2.zero;
        var sb = track.gameObject.AddComponent<Scrollbar>();
        sb.handleRect = hr; sb.targetGraphic = handle; sb.direction = Scrollbar.Direction.BottomToTop; sb.navigation = new Navigation { mode = Navigation.Mode.None };
        var sbc = sb.colors; sbc.normalColor = Color.white; sbc.highlightedColor = new Color(1.15f, 1.15f, 1.15f); sbc.pressedColor = new Color(1.3f, 1.3f, 1.3f); sbc.selectedColor = Color.white; sbc.colorMultiplier = 1; sb.colors = sbc;
        var sr = cv.gameObject.AddComponent<ScrollRect>();
        sr.content = content; sr.viewport = view; sr.horizontal = false; sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped; sr.inertia = true; sr.decelerationRate = 0.12f; sr.scrollSensitivity = 40f;
        sr.verticalScrollbar = sb; sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

        // does it need the scroll bar?
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
        float contentH = LayoutUtility.GetPreferredHeight(content);
        if (contentH <= viewH + 1f)
        {
            Object.DestroyImmediate(sr); Object.DestroyImmediate(track.gameObject);
            view.sizeDelta = new Vector2(W - pad * 2, viewH);
            log.Add($"credits: everything fits ({contentH:F0} of {viewH:F0} mm): no scroll bar");
        }
        else log.Add($"credits: {contentH:F0} mm of cards in a {viewH:F0} mm view: scrolls (drag the cards or the bar on the right with the laser)");
        content.anchoredPosition = Vector2.zero;
        foreach (var r in root.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = ShadowCastingMode.Off;
        log.Add($"credits: board rebuilt beside the walk-in site sign ({bestHow}) at {best:F1}, {entries} paragraphs in 3 cards ({kept}/3 texts kept from the scene)");
    }
}
