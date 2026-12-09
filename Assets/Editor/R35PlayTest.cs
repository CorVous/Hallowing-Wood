using System.Collections.Generic;
using System.IO;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using VRC.Udon;

// Play-mode (ClientSim) checks for the r35 fixes, driven from the editor (Cor 12-04 "Are you able to test those for
// me?"). Start() in Play mode hooks EditorApplication.update and runs the scenarios one after another, writing what
// it sees to mech/r35/playtest.txt. Nothing is saved (Play mode changes vanish when it ends).
public static class R35PlayTest
{
    const string Out = "D:/VRChat Worlds/Campsite/mech/r35/playtest.txt";
    static List<string> log = new List<string>();
    static System.Collections.IEnumerator run;
    static float waitUntil;

    static void L(string s) { log.Add($"[{Time.time,7:F2}] {s}"); File.WriteAllText(Out, string.Join("\n", log)); }
    static UdonBehaviour UB(UdonSharpBehaviour b) => UdonSharpEditorUtility.GetBackingUdonBehaviour(b);
    static string P(Transform t) { var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }

    public static string Start2()
    {
        if (!EditorApplication.isPlaying) return "not playing";
        log.Add("---- second pass"); 
        run = Second();
        EditorApplication.update -= Tick; EditorApplication.update += Tick;
        return "running";
    }
    static System.Collections.IEnumerator Second()
    {
        yield return 3f;
        var cc = Object.FindObjectOfType<CampCounselor>(); UB(cc).SendCustomEvent("_Claim"); yield return 1f;
        var d = Key(); while (d.MoveNext()) yield return d.Current;
        var e = Chalk(); while (e.MoveNext()) yield return e.Current;
    }

    public static string Start()
    {
        if (!EditorApplication.isPlaying) return "not playing";
        log.Clear(); L("start");
        run = All();
        EditorApplication.update -= Tick; EditorApplication.update += Tick;
        return "running";
    }

    static void Tick()
    {
        if (!EditorApplication.isPlaying) { EditorApplication.update -= Tick; return; }
        if (Time.time < waitUntil) return;
        bool more;
        try { more = run.MoveNext(); }
        catch (System.Exception e) { L("EXCEPTION " + e); more = false; }
        if (!more) { L("done"); EditorApplication.update -= Tick; return; }
        if (run.Current is float f) waitUntil = Time.time + f;
    }

    static System.Collections.IEnumerator All()
    {
        yield return 3f;   // let Start()s run
        var a = Sprint(); while (a.MoveNext()) yield return a.Current;
        var b = Cart(); while (b.MoveNext()) yield return b.Current;
        var c = Box(); while (c.MoveNext()) yield return c.Current;
        var d = Key(); while (d.MoveNext()) yield return d.Current;
        var e = Chalk(); while (e.MoveNext()) yield return e.Current;
        var f = Trash(); while (f.MoveNext()) yield return f.Current;
    }

    // ---- sprint: moveV patterns, frame by frame
    static System.Collections.IEnumerator Sprint()
    {
        var sp = Object.FindObjectOfType<SwimPlayer>(); var ub = UB(sp);
        var me = VRC.SDKBase.Networking.LocalPlayer;
        float baseWalk = me.GetWalkSpeed();
        System.Collections.IEnumerator Pattern(string name, (float v, float secs)[] steps)
        {
            ub.SetProgramVariable("moveV", 0f); yield return 1.0f;
            foreach (var (v, secs) in steps)
            {
                float until = Time.time + secs;
                while (Time.time < until) { ub.SetProgramVariable("moveV", v); yield return null; }
            }
            bool on = (bool)ub.GetProgramVariable("sprinting");
            L($"sprint '{name}': sprinting {on}, walk {me.GetWalkSpeed():F2} (base {baseWalk:F2})");
            ub.SetProgramVariable("moveV", 0f);
            float end = Time.time + 1.0f; while (Time.time < end) { ub.SetProgramVariable("moveV", 0f); yield return null; }
            L($"sprint '{name}' after 1 s at rest: sprinting {(bool)ub.GetProgramVariable("sprinting")}, walk {me.GetWalkSpeed():F2}");
        }
        var p1 = Pattern("quick double tap full stick (should sprint)", new[] { (1f, 0.12f), (0f, 0.1f), (1f, 0.6f) }); while (p1.MoveNext()) yield return p1.Current;
        var p2 = Pattern("two nudges at 0.8 (should not)", new[] { (0.8f, 0.15f), (0f, 0.15f), (0.8f, 0.6f) }); while (p2.MoveNext()) yield return p2.Current;
        var p3 = Pattern("two slow full pushes 0.35 s (should not)", new[] { (1f, 0.35f), (0f, 0.15f), (1f, 0.6f) }); while (p3.MoveNext()) yield return p3.Current;
        var p4 = Pattern("plain walking forward (should not)", new[] { (1f, 1.5f) }); while (p4.MoveNext()) yield return p4.Current;
    }

    // ---- cart: a log and a tape in the bed, pull 4 m, let go
    static System.Collections.IEnumerator Cart()
    {
        var cart = Object.FindObjectsOfType<CampCart>().FirstOrDefault(c => c.name == "PH_wagon_handle");
        if (cart == null) { L("cart: no PH_wagon_handle"); yield break; }
        var ub = UB(cart); var root = cart.cart; var handle = cart.transform;
        var log0 = Object.FindObjectsOfType<WoodPiece>().FirstOrDefault(w => w.name.StartsWith("log_round") && w.gameObject.activeInHierarchy && w.GetComponent<Rigidbody>() != null && !w.transform.IsChildOf(root) && Vector3.Distance(w.transform.position, root.position) < 400f);
        var tape = Object.FindObjectsOfType<VRC.SDK3.Components.VRCObjectSync>().FirstOrDefault(o => o.name == "Cassette" && o.gameObject.activeInHierarchy);
        if (log0 == null || tape == null) { L($"cart: no log ({log0 != null}) or tape ({tape != null})"); yield break; }
        var bed = (Transform)ub.GetProgramVariable("bed") ?? root;
        Vector3 at = bed.TransformPoint(new Vector3(-0.2f, 0.35f, 0f)), at2 = bed.TransformPoint(new Vector3(0.2f, 0.3f, 0.2f));
        foreach (var (t, p) in new[] { (log0.transform, at), (tape.transform, at2) })
        {
            var rb = t.GetComponent<Rigidbody>(); rb.isKinematic = false; rb.velocity = Vector3.zero; t.position = p; rb.position = p; rb.WakeUp();
        }
        L($"cart: put {P(log0.transform)} and {P(tape.transform)} in the bed of {root.name} at {root.position:F2}");
        yield return 2.5f;
        Vector3 lLog = root.InverseTransformPoint(log0.transform.position), lTape = root.InverseTransformPoint(tape.transform.position);
        L($"cart: settled in bed local log {lLog:F2} tape {lTape:F2}");
        ub.SendCustomEvent("_onPickup");
        yield return null;
        Vector3 dir = handle.position - root.position; dir.y = 0; dir.Normalize();
        float end = Time.time + 3f; Vector3 h0 = handle.position; Vector3 r0 = root.position;
        while (Time.time < end) { handle.position = h0 + dir * (1.4f * (3f - (end - Time.time))); yield return null; }
        int carried = (int)ub.GetProgramVariable("carryN");
        L($"cart: pulled {Vector3.Distance(h0, handle.position):F2} m, cart moved {Vector3.Distance(r0, root.position):F2}; carrying {carried}; log kinematic {log0.GetComponent<Rigidbody>().isKinematic}");
        Vector3 lLog2 = root.InverseTransformPoint(log0.transform.position), lTape2 = root.InverseTransformPoint(tape.transform.position);
        L($"cart: while pulled, bed local log {lLog2:F2} (moved {Vector3.Distance(lLog, lLog2):F3}) tape {lTape2:F2} (moved {Vector3.Distance(lTape, lTape2):F3})");
        ub.SendCustomEvent("_onDrop");
        yield return 3f;
        Vector3 lLog3 = root.InverseTransformPoint(log0.transform.position), lTape3 = root.InverseTransformPoint(tape.transform.position);
        L($"cart: let go: carrying {(int)ub.GetProgramVariable("carryN")}, log kinematic {log0.GetComponent<Rigidbody>().isKinematic}, tape kinematic {tape.GetComponent<Rigidbody>().isKinematic}; bed local log {lLog3:F2} tape {lTape3:F2}; cart at {root.position:F2}");
    }

    // ---- dig box: dig a site out, carry the shut box, open it elsewhere, carry it with the tape inside, set down
    static System.Collections.IEnumerator Box()
    {
        var site = Object.FindObjectsOfType<DigSite>().FirstOrDefault(s => s.name == "Dig_HungBucket_00") ?? Object.FindObjectsOfType<DigSite>().FirstOrDefault(s => s.GetComponentInChildren<DigBoxCarry>() != null);
        var carry = site != null ? site.GetComponentInChildren<DigBoxCarry>() : null;
        if (carry == null) { L("box: no site with a DigBoxCarry"); yield break; }
        var sub = UB(site); var cub = UB(carry);
        var pk = carry.GetComponent<VRC.SDK3.Components.VRCPickup>();
        L($"box: {P(carry.transform)} pickupable before dig {pk.pickupable}");
        int need = (int)sub.GetProgramVariable("scoopsNeeded");
        for (int i = 0; i < need + 1; i++) { sub.SendCustomEvent("Scoop"); yield return 0.3f; }
        L($"box: after {need} scoops: done {(int)sub.GetProgramVariable("scoops") >= need}, pickupable {pk.pickupable}");
        var tape = carry.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Cassette");
        Vector3 p0 = carry.transform.position;
        cub.SendCustomEvent("_onPickup"); yield return null;
        float end = Time.time + 1.5f; while (Time.time < end) { carry.transform.position = p0 + new Vector3(2.5f, 1.2f, 0.5f) * (1.5f - (end - Time.time)) / 1.5f; yield return null; }
        cub.SendCustomEvent("_onDrop"); yield return 2f;
        L($"box: carried shut 2.6 m and set down: at {carry.transform.position:F2} (moved {Vector3.Distance(p0, carry.transform.position):F2} m), up {Vector3.Dot(carry.transform.up, Vector3.up):F2}; tape {(tape != null ? (tape.IsChildOf(carry.transform) ? "inside, rode along" : "NOT in the box") : "none")}");
        sub.SendCustomEvent("OpenBox"); yield return 1.5f;
        L($"box: opened: tape parent {(tape != null ? tape.parent.name : "-")} (box contents moved out: {(tape != null && !tape.IsChildOf(carry.transform))})");
        if (tape != null)
        {
            var trb = tape.GetComponent<Rigidbody>(); bool kin0 = trb != null && trb.isKinematic;
            Vector3 p1 = carry.transform.position;
            cub.SendCustomEvent("_onPickup"); yield return null;
            end = Time.time + 1.5f; while (Time.time < end) { carry.transform.position = p1 + new Vector3(-1.5f, 0.8f, 1.0f) * (1.5f - (end - Time.time)) / 1.5f; yield return null; }
            L($"box: carried open: tape riding {tape.IsChildOf(carry.transform)}, kinematic {trb?.isKinematic}");
            cub.SendCustomEvent("_onDrop"); yield return 2.5f;
            L($"box: set down open: tape riding {tape.IsChildOf(carry.transform)}, kinematic before {kin0} now {trb?.isKinematic}, tape {Vector3.Distance(tape.position, carry.transform.position):F2} m from the box");
        }
    }

    // ---- the fairy ring: three scoops bring the key up on the rim
    static System.Collections.IEnumerator Key()
    {
        var ringGo = GameObject.Find("LoreKit/FairyRing");
        var key = ringGo != null ? ringGo.GetComponentsInChildren<LoreKey>(true).FirstOrDefault() : null;
        var site = ringGo != null ? ringGo.GetComponentInChildren<DigSite>(true) : null;
        if (site == null && ringGo != null) site = ringGo.GetComponentInParent<DigSite>();
        L($"key: ring {ringGo != null}, key {(key != null ? P(key.transform) : "-")}, site {(site != null ? P(site.transform) : "-")}");
        if (key == null || site == null) { L($"key: key {key != null} ring site {site != null}"); yield break; }
        var sub = UB(site);
        L($"key: before: active {key.gameObject.activeInHierarchy}");
        int need = (int)sub.GetProgramVariable("scoopsNeeded");
        for (int i = 0; i < need; i++) { sub.SendCustomEvent("Scoop"); yield return 0.4f; }
        yield return 1f;
        var ter = Terrain.activeTerrain; float g = ter.SampleHeight(key.transform.position) + ter.transform.position.y;
        var r = key.GetComponentInChildren<Renderer>();
        L($"key: after {need} scoops: active {key.gameObject.activeInHierarchy}, {key.transform.position.y - g:F3} m over the ground, renderer on {r != null && r.enabled}, material {(r != null ? r.sharedMaterial.name : "-")}");
        // the padlock: a key copy from the pool, tip put to the keyhole (Unlock is what the key calls)
        var lk = Object.FindObjectOfType<CabinLock>(); var lub = UB(lk);
        float reach = key.reach;
        L($"key: padlock {P(lk.transform)} unlocked {(bool)lub.GetProgramVariable("unlocked")}; key reach {reach:F2} m, use reach {key.useReach:F2} m, tip-to-keyhole now {Vector3.Distance(key.tip.position, lk.keyhole.position):F1} m");
        lub.SendCustomEvent("Unlock"); yield return 2f;
        var door = lk.door;
        L($"key: after Unlock: unlocked {(bool)lub.GetProgramVariable("unlocked")}, padlock at {lk.padlock.position:F2}, door locked {(door != null ? UB(door).GetProgramVariable("locked") : "-")}");
    }

    // ---- chalkboard: the slates' colliders are not part of the board's grab
    static System.Collections.IEnumerator Chalk()
    {
        var g = GameObject.Find("StageCamp/Chalkboard/standing_chalkboard_01");
        if (g == null) { L("chalk: no board"); yield break; }
        var body = g.GetComponent<Rigidbody>();
        foreach (var n in new[] { "Face_0/UI", "Face_1/UI" })
        {
            var c = g.transform.Find(n)?.GetComponent<Collider>();
            L($"chalk: {n} collider attached to {(c != null && c.attachedRigidbody != null ? c.attachedRigidbody.name : "none")} (board body {body?.name}); part of the grab: {c != null && c.attachedRigidbody == body}");
        }
        var grabCols = g.GetComponentsInChildren<Collider>(true).Where(c => c.attachedRigidbody == body).Select(c => c.name);
        L("chalk: colliders in the board's grab: " + string.Join(", ", grabCols));
        yield break;
    }

    // ---- counselor trash panel: no second can armed while "Done" shows
    static System.Collections.IEnumerator Trash()
    {
        var cc = Object.FindObjectOfType<CampCounselor>(); var ub = UB(cc);
        ub.SendCustomEvent("_Claim"); yield return 1f;
        ub.SetProgramVariable("trashShowingDone", true);
        ub.SetProgramVariable("trashArmed", false);
        ub.SendCustomEvent("_EmptyTrash"); yield return 0.2f;
        L($"trash: press during Done: armed {(bool)ub.GetProgramVariable("trashArmed")} (should be False)");
        ub.SetProgramVariable("trashShowingDone", false);
        ub.SendCustomEvent("_EmptyTrash"); yield return 0.2f;
        L($"trash: press after Done: armed {(bool)ub.GetProgramVariable("trashArmed")} (True if a can with trash is selected, else no can to empty)");
    }
}
