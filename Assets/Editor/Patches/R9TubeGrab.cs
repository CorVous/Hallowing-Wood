using System.Collections.Generic;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Round 33 #4 (Cor's 12-04 09:28 video 27:33): "I still cannot grab the inner tube ... the grab for the inner tube should
// be the shape of the inner tube, the whole shape, not just a square, and then the sit ... a little rectangle a little
// bit above the inner tube, and make sure both of those float on the water."
//
// Why it could not be grabbed: R9World #6 / R9Float measured the tube from its renderer's world AABB taken back into the
// tube's space, which came out far too big (ring radius 0.915 m, outer 1.07 m). The mesh (Generated/ph_torus: R 1.0,
// r 0.35) at the child's scale 0.45 is a ring of radius 0.45 m, rubber 0.1575 m thick, 1.215 m across. So the twelve
// grab capsules sat in a ring OUTSIDE the visible rubber (their inner edge at 0.76 m), and the seat's Interact box
// (R9TubeSeat: 1.085 m square at the tube's own height) covered nearly the whole tube: a hand or pointer on the rubber
// found the seat box ("Sit in the tube", the square outline in the video) or nothing.
//
// For every inner tube in the scene (the CampFloat with keep 0 and a "tube" + "float_seat" child: Placeholders/PH_innertube
// and the shack's pool copies, BuildingsKit/Woodshed/Supply/CampKit/InnerTubes/*), measured from the MESH bounds
// through the child's local transform (exact, no AABB inflation):
//  - grab_ring: rebuilt as 16 capsules ON the rubber (radius = the rubber's, centres on the ring), non-trigger, layer
//    Pickup, children of the pickup root that holds the Rigidbody + VRCPickup (a compound: any capsule grabs the tube).
//    HeldGhost.solid is re-pointed at them (they go ghost while held, solid when dropped). Any collider left on the root
//    itself is removed.
//  - float_seat (VRCStation + CampFloatSeat, Interact "Sit in the tube"): its trigger box shrinks to a small flat box
//    0.36 x 0.08 x 0.36 m hovering a hand's width above the hole (bottom 0.10 m above the top of the rubber), so rays at the
//    rubber never cross it. The seat object stays at the ring's centre, so the station's enter/exit points keep their
//    meaning; they are re-placed for the real size.
//  - CampFloat: floatCenter / halfThick / outerRadius / band from the real size (halfThick was already right, so it
//    floats exactly as before; outerRadius only places the on-land exit point).
// Floating is unchanged: CampFloat on the root rides the lake (SwimPlayer.waterLevel + depth grid) and the seat and grab
// ring are its children, so both float with it. (The river is not a float surface: CampFloat only reads the lake.)
// Idempotent: a second run measures the same mesh and rebuilds the same ring. Does not save.
public static class R9TubeGrab
{
    const int PickupLayer = 13;
    const int Caps = 16;
    const float SeatSide = 0.36f, SeatThick = 0.08f, SeatGap = 0.10f;

    [MenuItem("Campsite/Patches/R9TubeGrab (r33: inner tube grab ring on the rubber, small sit box above)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        var log = new List<string>();
        var scene = EditorSceneManager.GetActiveScene();
        int done = 0;
        string first = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            foreach (var f in root.GetComponentsInChildren<CampFloat>(true))
            {
                if (f.keep != 0) continue;
                var g = f.gameObject;
                var tube = g.transform.Find("tube");
                var seat = g.transform.Find("float_seat");
                if (tube == null || seat == null) continue;
                string r = Tube(g, f, tube, seat);
                if (r.StartsWith("WARNING")) log.Add(g.name + ": " + r);
                else { done++; if (first == null) first = r; }
            }
        }
        if (first != null) log.Insert(0, first);
        log.Add(done + " inner tubes rebuilt");
        EditorSceneManager.MarkSceneDirty(scene);
        return "[R9TubeGrab] " + string.Join("\n  ", log);
    }

    static string Tube(GameObject g, CampFloat f, Transform tube, Transform seat)
    {
        var mf = tube.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return "WARNING no tube mesh";
        if (g.GetComponent<Rigidbody>() == null || g.GetComponent<VRCPickup>() == null) return "WARNING no Rigidbody / VRCPickup on the root";

        // the mesh's bounds in the root's space, through the child's own transform (no world AABB on the way)
        var m = g.transform.worldToLocalMatrix * tube.localToWorldMatrix;
        var mb = mf.sharedMesh.bounds;
        var lb = new Bounds(m.MultiplyPoint3x4(mb.center), Vector3.zero);
        for (int k = 0; k < 8; k++)
            lb.Encapsulate(m.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1))));
        float minor = lb.extents.y, major = Mathf.Min(lb.extents.x, lb.extents.z) - minor;
        if (minor < 0.02f || major < minor * 0.8f) return $"WARNING not a flat ring in its own space ({lb.size:F3}): nothing done";

        // ---- the grab ring on the rubber ----
        foreach (var c in g.GetComponents<Collider>()) Object.DestroyImmediate(c);
        var ring = g.transform.Find("grab_ring");
        if (ring == null) { ring = new GameObject("grab_ring").transform; ring.SetParent(g.transform, false); }
        for (int i = ring.childCount - 1; i >= 0; i--) Object.DestroyImmediate(ring.GetChild(i).gameObject);
        foreach (var c in ring.GetComponents<Collider>()) Object.DestroyImmediate(c);
        ring.gameObject.layer = PickupLayer;
        ring.localPosition = lb.center; ring.localRotation = Quaternion.identity; ring.localScale = Vector3.one;
        ring.gameObject.SetActive(true);
        var caps = new Collider[Caps];
        float chord = 2f * major * Mathf.Sin(Mathf.PI / Caps);
        for (int i = 0; i < Caps; i++)
        {
            float a = i * 2f * Mathf.PI / Caps;
            var s = new GameObject("grab_" + i); s.layer = PickupLayer;
            s.transform.SetParent(ring, false);
            s.transform.localPosition = new Vector3(Mathf.Cos(a) * major, 0f, Mathf.Sin(a) * major);
            s.transform.localRotation = Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f);   // +z along the ring's tangent
            var cap = s.AddComponent<CapsuleCollider>();
            cap.direction = 2; cap.radius = minor; cap.height = chord + 2f * minor; cap.isTrigger = false;
            caps[i] = cap;
        }
        var hg = g.GetComponent<HeldGhost>();
        if (hg != null) { hg.solid = caps; UdonSharpEditorUtility.CopyProxyToUdon(hg); EditorUtility.SetDirty(hg); }

        // ---- the sit box: small, flat, a little above the hole ----
        seat.gameObject.layer = PickupLayer;
        seat.localPosition = lb.center; seat.localRotation = Quaternion.identity; seat.localScale = Vector3.one;
        foreach (var c in seat.GetComponents<Collider>()) if (!(c is BoxCollider)) Object.DestroyImmediate(c);
        var box = seat.GetComponent<BoxCollider>(); if (box == null) box = seat.gameObject.AddComponent<BoxCollider>();
        box.isTrigger = true; box.enabled = true;
        box.center = new Vector3(0f, minor + SeatGap + SeatThick * 0.5f, 0f);
        box.size = new Vector3(SeatSide, SeatThick, SeatSide);
        EditorUtility.SetDirty(box);
        // nothing under the seat may be a solid collider (it would push the rider / the tube)
        foreach (var c in seat.GetComponentsInChildren<Collider>(true)) if (c != box) Object.DestroyImmediate(c);
        var enter = seat.Find("enter"); var exit = seat.Find("exit");
        if (enter != null) { enter.localPosition = new Vector3(0f, -minor * 0.5f, -major * 0.2f); enter.localRotation = Quaternion.identity; }
        if (exit != null) { exit.localPosition = new Vector3(0f, -minor, major + minor + 0.35f); exit.localRotation = Quaternion.identity; }
        var sb = seat.GetComponent<CampFloatSeat>();
        if (sb != null)
        {
            var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(sb);
            if (ub != null) { ub.interactText = "Sit in the tube"; ub.proximity = 2f; EditorUtility.SetDirty(ub); }
        }

        // ---- the float, from the real size ----
        f.floatCenter = lb.center;
        f.halfThick = minor;
        f.outerRadius = major + minor;
        f.band = 2f * minor + 0.1f;
        UdonSharpEditorUtility.CopyProxyToUdon(f); EditorUtility.SetDirty(f);

        // ---- the pickup itself ----
        var pk = g.GetComponent<VRCPickup>();
        pk.pickupable = true; if (pk.proximity < 2f) pk.proximity = 2f;
        EditorUtility.SetDirty(pk);
        g.layer = PickupLayer;
        foreach (var t in g.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = PickupLayer;

        return $"tube: rubber ring radius {major:F3} m, rubber {2f * minor:F3} m thick, {2f * (major + minor):F2} m across; {Caps} grab capsules on it; " +
               $"sit box {SeatSide} x {SeatThick} m, bottom {SeatGap} m over the rubber; CampFloat outerRadius {f.outerRadius:F3}";
    }
}
