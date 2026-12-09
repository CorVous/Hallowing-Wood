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
using VRC.SDK3.Components;
using VRC.SDKBase;
using Object = UnityEngine.Object;

// Footsteps in the forest (Cor 12-03: "make it so that camp counselor can make it so that specific people in the
// instance can hear random footsteps in the forest very rarely"). Edits the open scene (Assets/Campsite/TestForestVRC.unity)
// in place; idempotent (what it builds is found by name and rebuilt the same way); does not save the scene.
// Needs FootstepHaunt and HauntButton compiled (Assets/Counselor/Scripts/*.asset) and R9Counsel's CampCounselor.
//   Logic   BuildingsKit/Woodshed/Supply/Haunt: FootstepHaunt (Manual sync: the chosen player ids), wired to the
//           CampCounselor, the FootstepPlayer (clips, surface map, terrain collider) and CampVolume (Footsteps level).
//           Its child "Steps" is one 3D AudioSource + VRC Spatial Audio Source, set like the footstep pool's sources
//           (FootstepPlayer.pool[0]: near / far / gain), that only a chosen player's own client plays.
//   Where   indoorMin / indoorMax: a box round every building under BuildingsKit (its renderers, without the shack's
//           Supply and without pickups; +1 m round, 1 m under, 2 m over); seats: every VRCStation (where the player
//           sits). A run only starts outside all of them.
//   Board   Supply/HauntBoard on the shed's right wall, beside the counselor board toward the back (6 cm gap, tops level):
//           a title, a line on what it does, how many hear them, and 24 player rows in two columns (name + On / Off
//           pill; HauntButton -> FootstepHaunt._Toggle(slot)). Colours from CampUI's palette (the patch passes them to
//           FootstepHaunt for the pills). Counselor-only: its canvas and laser collider join CampCounselor's
//           staffCanvases / staffColliders (the old board's entries out first).
// Re-run it after R9Counsel if that is ever run again (R9Counsel rebuilds the staff lists from its own boards only).
public static class R9Haunt
{
    const string ScriptDir = "Assets/Counselor/Scripts/";
    const int PickupLayer = 13;
    const int Cols = 2, PerCol = 12, Slots = Cols * PerCol;
    const float BW = 0.64f, BH = 0.98f;                              // metres
    const float Pad = 24f, RowH = 58f, RowStep = 66f, RowsTop = 176f; // millimetres on the canvas
    static List<string> log;

    [MenuItem("Campsite/Patches/R9Haunt (counselors choose who hears footsteps in the forest)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(ScriptDir + "FootstepHaunt.asset") == null
            || AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(ScriptDir + "HauntButton.asset") == null)
            return Finish("[R9Haunt] no program assets " + ScriptDir + "FootstepHaunt.asset / HauntButton.asset (make them and compile first): nothing done");
        var cc = Object.FindObjectsOfType<CampCounselor>(true).FirstOrDefault();
        if (cc == null) return Finish("[R9Haunt] no CampCounselor in the scene (R9Counsel first): nothing done, the board would be open to everyone");
        var fp = Object.FindObjectsOfType<FootstepPlayer>(true).FirstOrDefault();
        if (fp == null) return Finish("[R9Haunt] no FootstepPlayer in the scene: nothing done");
        var vol = Object.FindObjectsOfType<CampVolume>(true).FirstOrDefault();
        if (vol == null) log.Add("WARNING no CampVolume: the steps follow FootstepPlayer.volGain instead");

        var shed = GameObject.Find("BuildingsKit/Woodshed")?.transform;
        var supply = shed != null ? shed.Find("Supply") : cc.transform.parent;
        if (supply == null) return Finish("[R9Haunt] no BuildingsKit/Woodshed/Supply: nothing done");
        Physics.SyncTransforms();

        // ---- logic ----
        var hT = supply.Find("Haunt");
        if (hT == null) { hT = new GameObject("Haunt").transform; hT.SetParent(supply, false); log.Add("made Supply/Haunt"); }
        var h = hT.GetComponent<FootstepHaunt>();
        if (h == null) h = hT.gameObject.AddUdonSharpComponent<FootstepHaunt>();
        else UdonSharpEditorUtility.CopyUdonToProxy(h);
        var src = Source(hT, fp);

        // ---- the board ----
        UdonSharpEditorUtility.CopyUdonToProxy(cc);
        var oldCanv = new List<Canvas>(); var oldCols = new List<Collider>();
        var old = supply.Find("HauntBoard");
        if (old != null)
        {
            oldCanv.AddRange(old.GetComponentsInChildren<Canvas>(true));
            oldCols.AddRange(old.GetComponentsInChildren<Collider>(true));
            Object.DestroyImmediate(old.gameObject);
        }
        var board = new GameObject("HauntBoard").transform; board.SetParent(supply, false);
        Place(board, shed, cc);
        var ui = CampUI.Canvas(board, "UI", BW * 1000, BH * 1000, true);
        Build(ui, h);
        foreach (var r in board.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.Off;
        Clash(board, shed);

        // ---- where a run may start ----
        Indoors(h);
        h.seats = Object.FindObjectsOfType<VRC.SDK3.Components.VRCStation>(true)
            .Select(s => s.stationEnterPlayerLocation != null ? s.stationEnterPlayerLocation.position : s.transform.position).ToArray();
        log.Add($"seats: {h.seats.Length} stations (no run within {h.seatClear} m of one)");

        // ---- wire ----
        h.counselor = cc; h.steps = fp; h.campVolume = vol; h.source = src;
        if (h.chosen == null) h.chosen = new int[0];
        h.onColor = CampUI.Go; h.offColor = CampUI.PillOff; h.onInk = CampUI.Knob; h.offInk = CampUI.Muted;
        UdonSharpEditorUtility.CopyProxyToUdon(h); EditorUtility.SetDirty(h);

        // counselor-only: the old board's entries out, the new canvas and collider in
        var canv = (cc.staffCanvases ?? new Canvas[0]).Where(c => c != null && !oldCanv.Contains(c)).ToList();
        var coll = (cc.staffColliders ?? new Collider[0]).Where(c => c != null && !oldCols.Contains(c)).ToList();
        int cb = canv.Count, lb = coll.Count;
        foreach (var c in board.GetComponentsInChildren<Canvas>(true))
        {
            if (!canv.Contains(c)) canv.Add(c);
            foreach (var k in c.GetComponents<Collider>()) if (!coll.Contains(k)) coll.Add(k);
        }
        cc.staffCanvases = canv.ToArray(); cc.staffColliders = coll.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(cc); EditorUtility.SetDirty(cc);
        log.Add($"counselor-only: staff canvases {cb} -> {canv.Count}, laser colliders {lb} -> {coll.Count}");
        log.Add($"timing: first run {h.firstMinMinutes}-{h.firstMaxMinutes} min after being chosen, then every {h.minMinutes}-{h.maxMinutes} min "
                + $"(again in {h.retrySeconds} s when not out in the forest); {h.stepsMin}-{h.stepsMax} steps from {h.distMin}-{h.distMax} m behind");

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        return Finish("[R9Haunt] " + string.Join("\n  ", log));
    }

    static string Finish(string s) { Debug.Log(s); return s; }

    // ================================================================================================================ sound
    // one 3D source set like FootstepPlayer's pool (R9LightSound's near / far / gain)
    static AudioSource Source(Transform parent, FootstepPlayer fp)
    {
        var t = parent.Find("Steps");
        if (t == null) { t = new GameObject("Steps").transform; t.SetParent(parent, false); }
        var a = t.GetComponent<AudioSource>(); if (a == null) a = t.gameObject.AddComponent<AudioSource>();
        var like = fp.pool != null ? fp.pool.FirstOrDefault(x => x != null) : null;
        a.playOnAwake = false; a.loop = false; a.priority = 150; a.dopplerLevel = 0f; a.spatialBlend = 1f;
        a.rolloffMode = AudioRolloffMode.Logarithmic;
        a.minDistance = like != null ? like.minDistance : 2.5f;
        a.maxDistance = like != null ? like.maxDistance : 24f;
        a.outputAudioMixerGroup = like != null ? like.outputAudioMixerGroup : null;
        var sp = t.GetComponent<VRCSpatialAudioSource>(); if (sp == null) sp = t.gameObject.AddComponent<VRCSpatialAudioSource>();
        var spl = like != null ? like.GetComponent<VRCSpatialAudioSource>() : null;
        sp.EnableSpatialization = true; sp.VolumetricRadius = 0f; sp.UseAudioSourceVolumeCurve = false;
        sp.Gain = spl != null ? spl.Gain : 0f;
        sp.Near = spl != null ? spl.Near : a.minDistance;
        sp.Far = spl != null ? spl.Far : a.maxDistance;
        EditorUtility.SetDirty(a); EditorUtility.SetDirty(sp);
        log.Add($"source: Supply/Haunt/Steps, near {sp.Near} / far {sp.Far} m, gain {sp.Gain} dB" + (like == null ? " (WARNING no footstep pool source to copy: defaults)" : " (as the footstep pool)"));
        return a;
    }

    // ================================================================================================================ the board
    static void Build(RectTransform ui, FootstepHaunt h)
    {
        var cv = ui.transform;
        float W = BW * 1000, H = BH * 1000;
        CampUI.Rounded(cv, "bg", 0, 0, W, H, CampUI.Bg, 36);
        CampUI.Label(cv, "title", 40, 24, W - 80, 52, "Footsteps in the forest", 38, CampUI.Ink, true);
        CampUI.Label(cv, "body", 40, 78, W - 80, 52, "Players turned on sometimes hear someone walk up behind them in the woods. Only they hear it.",
                     21, CampUI.Muted, false, TextAnchor.UpperLeft, 1.0f);
        var status = CampUI.Label(cv, "status", 40, 132, W - 80, 32, "Nobody hears them right now", 22, CampUI.Ink, false);

        float colW = (W - Pad * (Cols + 1)) / Cols;
        var rows = new GameObject[Slots]; var names = new Text[Slots]; var pills = new Image[Slots]; var pillText = new Text[Slots];
        for (int i = 0; i < Slots; i++)
        {
            int col = i / PerCol, row = i % PerCol;   // down the left column first, then the right
            float x = Pad + col * (colW + Pad), y = RowsTop + row * RowStep;
            var b = CampUI.RowButton(cv, "Slot_" + i, x, y, colW, RowH, CampUI.Row, CampUI.RowHover, CampUI.RowPress, 16);
            const float pw = 84f, ph = 36f;
            var name = CampUI.Label(b.transform, "name", 16, 0, colW - 16 - pw - 12 - 8, RowH, "", 23, CampUI.Ink, false);
            name.verticalOverflow = VerticalWrapMode.Truncate; name.horizontalOverflow = HorizontalWrapMode.Wrap;
            name.resizeTextForBestFit = true; name.resizeTextMinSize = 14; name.resizeTextMaxSize = 23;
            var pill = CampUI.Rounded(b.transform, "pill", colW - 12 - pw, (RowH - ph) / 2, pw, ph, CampUI.PillOff, ph / 2);
            var pt = CampUI.Label(pill.transform, "text", 0, 0, pw, ph, "Off", 20, CampUI.Muted, true, TextAnchor.MiddleCenter);

            var hb = b.gameObject.AddUdonSharpComponent<HauntButton>();
            hb.haunt = h; hb.slot = i;
            UdonSharpEditorUtility.CopyProxyToUdon(hb);
            var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(hb);
            UnityEventTools.AddStringPersistentListener(b.onClick, ub.SendCustomEvent, "_Click");

            b.gameObject.SetActive(false);   // FootstepHaunt shows the rows players sit in
            rows[i] = b.gameObject; names[i] = name; pills[i] = pill; pillText[i] = pt;
        }
        h.slotRows = rows; h.slotNames = names; h.slotPills = pills; h.slotPillText = pillText; h.status = status;
        log.Add($"board: {BW * 100:F0} x {BH * 100:F0} cm, {Slots} player rows ({Cols} columns of {PerCol}), HauntButton _Click on each");
    }

    // ---- where: the shed's right wall, beside the counselor board toward the back (R9Counsel's model frame) ----------
    static Transform inst; static float floorY;
    static Vector3 W(float x, float y, float z) => inst.TransformPoint(new Vector3(-x, z, -y));
    static Vector3 Dir(float x, float y) { var d = inst.TransformDirection(new Vector3(-x, 0, -y)); d.y = 0; return d.normalized; }
    static Vector2 Model(Vector3 world) { var l = inst.InverseTransformPoint(world); return new Vector2(-l.x, -l.z); }

    static void Place(Transform board, Transform shed, CampCounselor cc)
    {
        var ccUi = cc.boardCanvas != null ? (RectTransform)cc.boardCanvas.transform : null;
        inst = shed != null ? shed.Find("07_old_wooden_shed") : null;
        if (inst == null)
        {   // no shed model: beside the counselor board as it hangs
            if (ccUi == null) { board.localPosition = Vector3.zero; log.Add("WARNING no shed model and no counselor board: the board is at Supply's origin, move it by hand"); return; }
            float cw = ccUi.sizeDelta.x * ccUi.lossyScale.x;
            board.SetPositionAndRotation(ccUi.position - ccUi.right * (cw * 0.5f + 0.06f + BW * 0.5f), ccUi.rotation);
            log.Add($"WARNING no shed model: the board hangs beside the counselor board at {board.position:F2}, check it is on the wall");
            return;
        }
        var deck = shed.Find("R6Deck")?.GetComponent<Renderer>();
        floorY = deck != null ? deck.bounds.max.y : W(0, 0, 0).y;

        // along the wall (model y): just past the counselor board's back edge; tops level
        float along = 0.40f, h = 1.25f, unit = Mathf.Max(0.01f, inst.lossyScale.x), half = BW * 0.5f / unit;   // model units (the model is scaled)
        if (ccUi != null)
        {
            var m = Model(ccUi.position);
            float cw = ccUi.sizeDelta.x * ccUi.lossyScale.x, ch = ccUi.sizeDelta.y * ccUi.lossyScale.y;
            // the counselor board is by the door (model y -1.285): this one goes on its other side, toward the back (+model y)
            along = m.y + (cw * 0.5f + 0.06f + BW * 0.5f) / unit;
            float top = ccUi.position.y + ch * 0.5f;
            h = top - BH * 0.5f - floorY;
        }
        else log.Add("WARNING CampCounselor has no board canvas: the board goes at model y 0.40 on the right wall");
        WallBoard(board, new Vector2(1.46f, along), new Vector2(1, 0), h, BW, BH);
        log.Add($"placed: the shed's right wall, model y {along - half:F2}..{along + half:F2} (the counselor board is toward the door), "
                + $"middle {h:F2} m over the floor, at {board.position:F2}");
        if (along + half > 1.2f) log.Add("WARNING the board reaches past model y 1.2: it may run into the back corner");
    }

    // a board's face 3.5 cm in front of the wall (R9Counsel.WallBoard): rays from 0.9 m inside, the nearest hit on the model
    static void WallBoard(Transform board, Vector2 at, Vector2 into, float h, float w, float hgt)
    {
        var dir = Dir(into.x, into.y); var side = Vector3.Cross(Vector3.up, dir);
        var c = W(at.x, at.y, 0); c.y = floorY + h;
        var o = c - dir * 0.9f; float best = float.MaxValue, far = 0f; int n = 0;
        foreach (float dx in new[] { -0.45f, -0.3f, -0.15f, 0f, 0.15f, 0.3f, 0.45f })
            foreach (float dy in new[] { -0.3f, 0.3f })
            {
                var s = o + side * (dx * w) + Vector3.up * (dy * hgt);
                float hit = float.MaxValue;
                foreach (var rh in Physics.RaycastAll(s, dir, 2f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore))
                    if (rh.collider.transform.IsChildOf(inst)) hit = Mathf.Min(hit, rh.distance);
                if (hit < 2f) { best = Mathf.Min(best, hit); far = Mathf.Max(far, hit); n++; }
            }
        var face = best < 2f ? o + dir * (best - 0.035f) : c - dir * 0.035f;
        if (best >= 2f) log.Add($"WARNING {board.name}: no wall found by ray, placed on the model's wall line");
        else if (far - best > 0.03f) log.Add($"note: the wall behind the board is uneven ({(far - best) * 100:F0} cm, a post or beam): the board sits on the nearest part");
        if (best < 2f && n < 14) log.Add($"WARNING only {n} of 14 rays found the wall: part of the board may hang past it");
        board.SetPositionAndRotation(face, Quaternion.LookRotation(dir, Vector3.up));   // the canvas is read from its -Z side
    }

    // anything else in the board's space (a shelf, a lamp, another board)?
    static void Clash(Transform board, Transform shed)
    {
        var b = new Bounds(board.position - board.forward * 0.06f, Vector3.zero);
        foreach (var k in new[] { -1f, 1f })
            foreach (var j in new[] { -1f, 1f })
                foreach (var d in new[] { -0.12f, 0.03f })
                    b.Encapsulate(board.position + board.right * (k * BW * 0.5f) + Vector3.up * (j * BH * 0.5f) + board.forward * d);
        var hits = new List<string>();
        foreach (var r in Object.FindObjectsOfType<Renderer>())
        {
            if (r == null || !r.enabled || r.transform.IsChildOf(board) || (inst != null && r.transform.IsChildOf(inst))) continue;
            if (r is ParticleSystemRenderer) continue;
            if (r.bounds.Intersects(b)) hits.Add(r.name + (r.transform.parent != null ? " (" + r.transform.parent.name + ")" : ""));
        }
        if (hits.Count > 0) log.Add($"WARNING {hits.Count} thing(s) overlap the board's space: {string.Join(", ", hits.Take(8))}");
        else log.Add("nothing else in the board's space");
    }

    // ================================================================================================================ indoors
    static void Indoors(FootstepHaunt h)
    {
        var kit = GameObject.Find("BuildingsKit");
        var lo = new List<Vector3>(); var hi = new List<Vector3>(); var said = new List<string>();
        if (kit == null) { log.Add("WARNING no BuildingsKit: no building boxes (only stations and the surface map keep runs out of buildings)"); }
        else
            foreach (Transform bld in kit.transform)
            {
                bool any = false; var bb = new Bounds();
                foreach (var r in bld.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer) continue;
                    if (Under(r.transform, bld, "Supply") || r.GetComponentInParent<VRC_Pickup>(true) != null) continue;
                    if (!any) { bb = r.bounds; any = true; } else bb.Encapsulate(r.bounds);
                }
                if (!any) continue;
                if (bb.size.x > 45f || bb.size.z > 45f) { said.Add($"{bld.name} SKIPPED ({bb.size.x:F0} x {bb.size.z:F0} m: too big to be one building)"); continue; }
                lo.Add(new Vector3(bb.min.x - 1f, bb.min.y - 1f, bb.min.z - 1f));
                hi.Add(new Vector3(bb.max.x + 1f, bb.max.y + 2f, bb.max.z + 1f));
                said.Add($"{bld.name} {bb.size.x + 2:F0} x {bb.size.z + 2:F0} m");
            }
        h.indoorMin = lo.ToArray(); h.indoorMax = hi.ToArray();
        log.Add($"buildings: {lo.Count} boxes (" + string.Join(", ", said) + ")");
    }

    static bool Under(Transform t, Transform root, string childName)
    {
        for (var p = t; p != null && p != root; p = p.parent) if (p.parent == root && p.name == childName) return true;
        return false;
    }
}
