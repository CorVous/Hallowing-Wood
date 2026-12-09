using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// Round 31 (Cor's VR test 12-03, 25:38): "the trash can should show the individual pieces of trash in them, and kind of
// be, like, you can't take the trash out, and it's just packed in with all the rest of the trash. And then the camp
// counselor should be able to empty it." Edits the open scene (Assets/Campsite/TestForestVRC.unity) in place;
// idempotent; does not save the scene. Needs the r31 LitterBag / LitterChunk / LitterManager / CampCounselor compiled.
//   Cans      every can in LitterManager.bags (the pool's copies too) gets an empty child "Packed" at its origin: the
//             pieces put in it ride there (LitterBag.packRoot). The old heap mesh (LitterBag.body) is switched off and
//             stays off (heap = false), and upside down no longer shakes trash out (spill = false). The packing's floor
//             (floorY) is measured from the can's own model: its lowest point + 6.5 cm.
//   Home      every LitterChunk gets homePos / homeRot: where each piece lies in the scene now. Emptied cans send their
//             pieces back there (not synced: the same on every client).
//   Board     the counselor board (CampCounselor's board canvas, the shed's right wall by the door) grows 15 cm downward
//             (its top stays put) and its counselor card gets a third row, "Empty the trash cans" (CounselorButton ->
//             CampCounselor._EmptyTrash -> LitterManager._EmptyCans). CampCounselor.litter / trashSub / trashGo wired.
// r33 #7 (Cor 12-04, 4:17: delete the trash, and one specific can): the row is now one can at a time: "Can near the bus
//             stop" (the nearest named place: every teleport spot, R9TeleportMap's cabins included), "n pieces in it",
//             < and > plates to go through the cans that have trash, and Empty (asks twice) -> CampCounselor._EmptyTrash
//             -> LitterManager._EmptyCan(can): that can's pieces leave the world for good. CampCounselor.trashLabel /
//             trashPrev / trashNext / places / placeNames wired. Needs the r33 CampCounselor / LitterManager /
//             LitterChunk compiled. Run R9TeleportMap first (its cabin spots become places), R9BoardTheme after.
public static class R9TrashCans
{
    const float RowY = 482f, RowH = 140f, BoardH = 650f;
    const string ScriptDir = "Assets/Counselor/Scripts/";

    [MenuItem("Campsite/Patches/R9TrashCans (trash packed in the cans, counselor empties them)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        var log = new List<string>();
        var mgr = Object.FindObjectsOfType<LitterManager>(true).FirstOrDefault();
        if (mgr == null) return "[R9TrashCans] no LitterManager in the scene: nothing done";

        // ---- cans ----
        int cans = 0, made = 0;
        if (mgr.bags != null)
            foreach (var bag in mgr.bags)
            {
                if (bag == null) continue;
                cans++;
                var pr = bag.transform.Find("Packed");
                if (pr == null)
                {
                    pr = new GameObject("Packed").transform; pr.SetParent(bag.transform, false); made++;
                    pr.gameObject.layer = bag.gameObject.layer;
                }
                pr.localPosition = Vector3.zero; pr.localRotation = Quaternion.identity; pr.localScale = Vector3.one;
                bag.packRoot = pr;
                bag.heap = false; bag.spill = false;
                if (bag.body != null) { bag.body.gameObject.SetActive(false); EditorUtility.SetDirty(bag.body.gameObject); }
                // the floor: the can model's lowest point (its renderers but the heap), in can space
                float low = float.MaxValue;
                foreach (var mf in bag.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null || (bag.body != null && mf.transform.IsChildOf(bag.body))) continue;
                    var b = mf.sharedMesh.bounds;
                    for (int k = 0; k < 8; k++)
                    {
                        var c = b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                        low = Mathf.Min(low, bag.transform.InverseTransformPoint(mf.transform.TransformPoint(c)).y);
                    }
                }
                bag.floorY = low < float.MaxValue ? Mathf.Clamp(low + 0.065f, -0.43f, -0.3f) : -0.41f;
                bag.perLayer = 6; bag.layerHeight = 0.055f; bag.fit = 0.13f;
                bag.ringRadius = Mathf.Clamp(bag.mouthRadius - bag.fit * 0.5f - 0.012f, 0.05f, 0.09f);
                UdonSharpEditorUtility.CopyProxyToUdon(bag); EditorUtility.SetDirty(bag);
            }
        var b0 = mgr.bags != null ? mgr.bags.FirstOrDefault(x => x != null) : null;
        log.Add($"{cans} cans: Packed child ({made} new), heap off, no spilling" + (b0 != null ? $"; packing floor {b0.floorY:F3} m under the rim, ring {b0.ringRadius:F3} m, {b0.perLayer} a layer ({Mathf.CeilToInt(mgr.bagCapacity / (float)b0.perLayer)} layers for {mgr.bagCapacity})" : ""));

        // ---- home poses ----
        int pieces = 0, chunks = 0;
        if (mgr.chunks != null)
            foreach (var ch in mgr.chunks)
            {
                if (ch == null || ch.items == null) continue;
                chunks++;
                ch.homePos = ch.items.Select(t => t != null ? t.position : Vector3.zero).ToArray();
                ch.homeRot = ch.items.Select(t => t != null ? t.rotation : Quaternion.identity).ToArray();
                pieces += ch.items.Length;
                UdonSharpEditorUtility.CopyProxyToUdon(ch); EditorUtility.SetDirty(ch);
            }
        log.Add($"home poses: {pieces} pieces in {chunks} chunks");

        // ---- counselor board row ----
        var cc = Object.FindObjectsOfType<CampCounselor>(true).FirstOrDefault();
        if (cc == null) log.Add("WARNING no CampCounselor: no Empty the trash cans row");
        else if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(ScriptDir + "CounselorButton.asset") == null) log.Add("WARNING no CounselorButton program asset: no row");
        else if (cc.boardCanvas == null || cc.staffCard == null) log.Add("WARNING CampCounselor has no board canvas / counselor card (run R9Counsel first): no row");
        else log.Add(Row(cc, mgr));

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        string s = "[R9TrashCans] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static string Row(CampCounselor cc, LitterManager mgr)
    {
        var ui = (RectTransform)cc.boardCanvas.transform;
        float w = ui.sizeDelta.x, h = ui.sizeDelta.y;
        string grew = "";
        if (h < BoardH - 0.5f)
        {   // grow downward: the canvas is centred on its transform, so it moves down half the growth (1 unit = 1 mm)
            float d = BoardH - h;
            ui.sizeDelta = new Vector2(w, BoardH);
            ui.localPosition -= ui.localRotation * Vector3.up * (d * 0.5f * ui.localScale.y);
            var bc = ui.GetComponent<BoxCollider>(); if (bc != null) bc.size = new Vector3(bc.size.x, BoardH, bc.size.z);
            foreach (Transform t in ui)
            {   // the board's background and its two cards (all full height from the top-left)
                var rt = t as RectTransform;
                if (rt != null && Mathf.Abs(rt.sizeDelta.y - h) < 1f) rt.sizeDelta = new Vector2(rt.sizeDelta.x, BoardH);
            }
            grew = $"board {h:F0} -> {BoardH:F0} mm tall (top kept); ";
        }

        var staff = cc.staffCard.transform;
        var old = staff.Find("EmptyTrash"); if (old != null) Object.DestroyImmediate(old.gameObject);
        bool wasOn = cc.staffCard.activeSelf;
        // a plank (not a button itself): < label / sub > and the Empty plate
        var row = CampUI.Rounded(staff, "EmptyTrash", 24, RowY, w - 48, RowH, CampUI.Row, 20).transform;
        float rw = w - 48;
        Button Plate(Transform parent, string name, float x, float y, float pw, float ph, string text, string ev, Color col)
        {
            var im = CampUI.Rounded(parent, name, x, y, pw, ph, col, ph / 2, true);
            var b = im.gameObject.AddComponent<Button>();
            b.targetGraphic = im; b.transition = Selectable.Transition.ColorTint;
            var c = b.colors; c.normalColor = Color.white; c.highlightedColor = new Color(1.25f, 1.25f, 1.25f); c.pressedColor = new Color(0.8f, 0.8f, 0.8f);
            c.selectedColor = Color.white; c.disabledColor = Color.white; c.colorMultiplier = 1.3f; c.fadeDuration = 0.08f; b.colors = c;
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            CampUI.Label(im.transform, "text", 0, 0, pw, ph, text, 28, Color.white, true, TextAnchor.MiddleCenter);
            var cb = b.gameObject.AddUdonSharpComponent<CounselorButton>();
            cb.counselor = cc; cb.eventName = ev;
            UdonSharpEditorUtility.CopyProxyToUdon(cb);
            UnityEventTools.AddStringPersistentListener(b.onClick, UdonSharpEditorUtility.GetBackingUdonBehaviour(cb).SendCustomEvent, "_Click");
            return b;
        }
        // (the arrows' plates are named "mute" so R9BoardTheme gives them the plate shape with cream lettering)
        var prev = Plate(row, "mute", 16, (RowH - 64) / 2, 56, 64, "<", "_TrashPrev", CampUI.PillOff);
        var label = CampUI.Label(row, "label", 86, 18, rw - 86 - 72 - 196, 56, "Trash cans", 32, CampUI.Ink, true);
        label.resizeTextForBestFit = true; label.resizeTextMinSize = 22; label.resizeTextMaxSize = 32;
        var sub = CampUI.Label(row, "sub", 86, 78, rw - 86 - 72 - 196, 40, "Every can is empty", 24, CampUI.Muted, false);
        sub.resizeTextForBestFit = true; sub.resizeTextMinSize = 16; sub.resizeTextMaxSize = 24;
        var next = Plate(row, "mute", rw - 196 - 66, (RowH - 64) / 2, 56, 64, ">", "_TrashNext", CampUI.PillOff);
        next.gameObject.name = "mute"; prev.gameObject.name = "mute";
        var emptyB = Plate(row, "go", rw - 180, 38, 152, 64, "Empty", "_EmptyTrash", CampUI.Go);
        var go = emptyB.transform.Find("text").GetComponent<Text>();
        cc.staffCard.SetActive(wasOn);

        // named places for "Can near ...": every teleport spot (the cabins R9TeleportMap added among them)
        var spots = GameObject.Find("LightsKit/TeleportSpots");
        var pl = new List<Transform>(); var pn = new List<string>();
        if (spots != null)
            foreach (Transform t in spots.transform) { pl.Add(t); pn.Add("the " + char.ToLowerInvariant(t.name[0]) + t.name.Substring(1)); }

        UdonSharpEditorUtility.CopyUdonToProxy(cc);
        cc.litter = mgr; cc.trashSub = sub; cc.trashGo = go; cc.trashLabel = label;
        cc.trashPrev = prev.gameObject; cc.trashNext = next.gameObject;
        cc.places = pl.ToArray(); cc.placeNames = pn.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(cc); EditorUtility.SetDirty(cc);
        return grew + $"counselor card: one-can trash row at {RowY} mm (< > _TrashPrev/_TrashNext, Empty _EmptyTrash: deletes that can's trash), {pl.Count} named places: {string.Join(", ", pn)}";
    }
}
