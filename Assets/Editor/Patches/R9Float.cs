using System.Collections.Generic;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Round 18 floats (Cor 12-03: "can you make the pool noodle and innertube float on water? as well as have the innertube
// be able to be sat in?"), edited in place on the open scene (Assets/Campsite/TestForestVRC.unity). Runs after R6World
// (the tube and noodle are synced pickups) and R9World (the tube's grab_ring of capsules). Idempotent: a second run
// finds everything and only re-wires the same values. Does not save the scene.
//  - Placeholders/PH_innertube: a CampFloat on the root (buoyancy on the lake, drift, spin, shore push; owner simulates),
//    and a seat child "float_seat" in the hole: trigger box (Interact "Sit in the tube"), VRCStation (ImmobilizeForVehicle,
//    seated; enter point in the hole a little back of centre facing +z so the legs go over the front rim; exit point
//    placed at runtime by CampFloat), CampFloatSeat.
//  - Placeholders/PH_pool_noodle: a CampFloat on the root, kept level along its length (its capsule's axis), riding
//    half in the water. Its VRCPhysBone is left as R6World made it: Udon cannot change PhysBone settings at runtime,
//    and lying level (its rest pose) the ends barely droop (gravityFalloff 0.7), so it floats nearly straight and its
//    ends sway a little with the bob.
// Both read the lake from the scene's SwimPlayer (waterLevel + its depth grid).
public static class R9Float
{
    const int PickupLayer = 13;
    static readonly LayerMask GroundMask = 1 | (1 << 11) | (1 << 23);
    static readonly List<string> log = new List<string>();

    [MenuItem("Campsite/Patches/R9Float (inner tube + noodle float, tube seat)")]
    static void Menu() { Apply(); }

    public static string Apply()
    {
        log.Clear();
        var scene = EditorSceneManager.GetActiveScene();
        var swim = Object.FindObjectOfType<SwimPlayer>(true);
        if (swim == null) log.Add("WARNING no SwimPlayer in the scene: the floats will not know the lake");
        Step("tube", () => Tube(swim));
        Step("noodle", () => Noodle(swim));
        EditorSceneManager.MarkSceneDirty(scene);
        string s = "[R9Float] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static void Step(string what, System.Action a)
    {
        try { a(); }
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

    static Transform Child(Transform parent, string name)
    {
        var t = parent.Find(name);
        if (t == null) { t = new GameObject(name).transform; t.SetParent(parent, false); }
        t.gameObject.layer = PickupLayer;
        return t;
    }

    static Bounds LocalBounds(Transform root, Renderer r)
    {
        var b = r.bounds; var lb = new Bounds(); bool any = false;
        for (int k = 0; k < 8; k++)
        {
            var p = root.InverseTransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)));
            if (!any) { lb = new Bounds(p, Vector3.zero); any = true; } else lb.Encapsulate(p);
        }
        return lb;
    }

    static T AddU<T>(GameObject g, out bool added) where T : UdonSharpBehaviour
    {
        var b = g.GetComponent<T>(); added = b == null;
        if (b == null) b = g.AddUdonSharpComponent<T>();
        return b;
    }

    // ---- the inner tube --------------------------------------------------------------------------------------------------
    static void Tube(SwimPlayer swim)
    {
        var g = FindPath("Placeholders/PH_innertube");
        if (g == null) { log.Add("tube: WARNING no Placeholders/PH_innertube"); return; }
        var tube = g.transform.Find("tube"); var tr = tube != null ? tube.GetComponent<Renderer>() : null;
        if (tr == null) { log.Add("tube: WARNING no PH_innertube/tube renderer"); return; }
        if (g.GetComponent<Rigidbody>() == null || g.GetComponent<VRCPickup>() == null) { log.Add("tube: WARNING not a pickup with a Rigidbody (run R6World first)"); return; }
        if (g.transform.Find("grab_ring") == null) log.Add("tube: note, no grab_ring (R9World #6 not run): floats on whatever collider it has");
        var lb = LocalBounds(g.transform, tr);
        float minor = lb.extents.y, major = Mathf.Min(lb.extents.x, lb.extents.z) - minor;
        if (major < minor * 0.8f) { log.Add($"tube: WARNING not a flat ring in its own space ({lb.size}): nothing done"); return; }

        // ---- the float ----
        var f = AddU<CampFloat>(g, out bool addedF);
        f.swim = swim;
        f.floatCenter = lb.center;
        f.halfThick = minor;
        f.outerRadius = major + minor;
        f.rideFree = 0.35f; f.rideSeated = -0.2f;
        f.band = 2f * minor + 0.1f;
        f.damping = 3.2f; f.waterDrag = 0.8f;
        f.bobAmp = 0.015f; f.bobPeriod = 3.4f; f.tiltDeg = 3f; f.spinDeg = 4f;
        f.driftAccel = 0.025f; f.keepDepth = 0.6f; f.shorePush = 0.35f;
        f.righting = 12f; f.rightingDamp = 3.5f;
        f.keep = 0; f.levelAxis = Vector3.right;
        f.paddleSpeed = 0.7f; f.exitUnder = 0.3f;
        f.groundMask = GroundMask;

        // ---- the seat in the hole ----
        var seat = Child(g.transform, "float_seat");
        seat.localPosition = lb.center; seat.localRotation = Quaternion.identity; seat.localScale = Vector3.one;
        var box = R6Ens.Get<BoxCollider>(seat.gameObject);
        box.isTrigger = true;
        float hole = Mathf.Max(0.1f, (major - minor) * 2f * 0.9f);
        box.center = Vector3.zero; box.size = new Vector3(hole, 2f * minor, hole);
        var enter = Child(seat, "enter");
        enter.localPosition = new Vector3(0f, -minor * 0.5f, -major * 0.2f); enter.localRotation = Quaternion.identity;
        var exit = Child(seat, "exit");
        exit.localPosition = new Vector3(0f, -minor, major + minor + 0.35f); exit.localRotation = Quaternion.identity;   // CampFloat moves it at runtime
        var st = R6Ens.Get<VRCStation>(seat.gameObject);
        st.PlayerMobility = VRC.SDKBase.VRCStation.Mobility.ImmobilizeForVehicle; st.seated = true;
        st.disableStationExit = false; st.canUseStationFromStation = false;
        st.stationEnterPlayerLocation = enter; st.stationExitPlayerLocation = exit;
        EditorUtility.SetDirty(st);
        f.seatEnter = enter; f.seatExit = exit;
        UdonSharpEditorUtility.CopyProxyToUdon(f); EditorUtility.SetDirty(f);

        var sb = AddU<CampFloatSeat>(seat.gameObject, out bool addedS);
        sb.station = st; sb.tube = f;
        UdonSharpEditorUtility.CopyProxyToUdon(sb); EditorUtility.SetDirty(sb);
        var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(sb);
        if (ub != null) { ub.interactText = "Sit in the tube"; ub.proximity = 2f; EditorUtility.SetDirty(ub); }

        log.Add($"tube: CampFloat {(addedF ? "added" : "re-wired")} (ring {2f * (major + minor):F2} m across, tube {2f * minor:F2} m thick, " +
                $"hole {2f * (major - minor):F2} m), seat + station {(addedS ? "added" : "re-wired")}, lake {(swim != null ? swim.waterLevel.ToString("F2") : "MISSING")}");
    }

    // ---- the pool noodle -------------------------------------------------------------------------------------------------
    static void Noodle(SwimPlayer swim)
    {
        var g = FindPath("Placeholders/PH_pool_noodle");
        if (g == null) { log.Add("noodle: WARNING no Placeholders/PH_pool_noodle"); return; }
        var cc = g.GetComponent<CapsuleCollider>();
        if (cc == null || g.GetComponent<Rigidbody>() == null) { log.Add("noodle: WARNING no capsule collider / Rigidbody on the root (run R6World first)"); return; }
        var axis = cc.direction == 0 ? Vector3.right : cc.direction == 1 ? Vector3.up : Vector3.forward;
        var f = AddU<CampFloat>(g, out bool addedF);
        f.swim = swim;
        f.floatCenter = cc.center;
        f.halfThick = cc.radius;
        f.outerRadius = cc.height * 0.5f;
        f.rideFree = 0.1f; f.rideSeated = 0.1f;          // foam: about half in the water
        f.band = 2f * cc.radius + 0.1f;
        f.damping = 4f; f.waterDrag = 0.9f;
        f.bobAmp = 0.01f; f.bobPeriod = 2.9f; f.tiltDeg = 2.5f; f.spinDeg = 5f;
        f.driftAccel = 0.03f; f.keepDepth = 0.35f; f.shorePush = 0.35f;
        f.righting = 10f; f.rightingDamp = 3f;
        f.keep = 1; f.levelAxis = axis;
        f.seatEnter = null; f.seatExit = null;
        f.groundMask = GroundMask;
        UdonSharpEditorUtility.CopyProxyToUdon(f); EditorUtility.SetDirty(f);
        log.Add($"noodle: CampFloat {(addedF ? "added" : "re-wired")} ({cc.height:F2} m long, {2f * cc.radius:F3} m thick, kept level along local {(cc.direction == 0 ? "x" : cc.direction == 1 ? "y" : "z")}), PhysBone unchanged");
    }
}
