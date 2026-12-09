using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Components;

// Round 33 hand cart (Cor 12-04, for the 6 PM event), edited in place on the open scene. Runs on EVERY cart in the scene
// (every CampCart: the first one and any copies R9CartFleet made). Idempotent: a second run finds everything there and
// only re-wires. Does not save the scene. Never re-run R6Cart after this (it would wire the old body box and one seat).
//  1 the seats' click box is invisible: the cushion is switched off and each seat object carries an empty renderer
//    (a one-point mesh, no materials), so VRChat outlines that instead of drawing the collider's box; the seat still
//    has its trigger box for Interact;
//  2 the grab bar moves to the shaft tips (measured from the cart's own mesh: the front-most vertices) and is invisible
//    the same way; its trigger box stays (a little taller, reaching over the ground the tips rest on);
//    CampCart.gripLocal / tipLocal / gripHalfWidth follow;
//  3 four seats in the bed (2 x 2), each a station with CampCartSeat; CampCart.seats / riders wired (riders counted);
//  4 the bed: `bed` (the planks' frame, measured from the mesh: they slope ~12 degrees down toward the shafts), with a
//    thin floor collider on the Pickup layer (players do not collide with it; pickups lie on it, also while the body is a
//    trigger) and the cart's body box moved under the planks (tilted with them, Default layer, CampCart.body), so cargo
//    let go after a pull is never inside a solid box. The old box on PH_wagon itself is switched off (kept).
//    CampCart's cargo box (bedBoxCenter/Half) covers the bed up to 0.66 m over the planks.
public static class R9CartRig
{
    public const int PickupLayer = 13;
    const string NoHighlightPath = "Assets/Campsite/Props/Wagon/cart_nohighlight.asset";
    // the seats in the bed's frame (x across, z along the planks from their middle, + toward the shafts)
    public static readonly Vector2[] SeatXZ = { new Vector2(-0.2f, -0.45f), new Vector2(0.2f, -0.45f), new Vector2(-0.2f, 0.25f), new Vector2(0.2f, 0.25f) };
    const float SitHeight = 0.12f;                    // the station's enter point over the planks (as the old cushion seat)
    const float ExitSide = 1.06f, ExitY = -0.29f;     // cart space: beside the cart, just over the ground
    const float BodyHalfW = 0.49f, BodyDepth = 0.30f; // the solid box under the planks
    const float CargoHalfH = 0.33f;
    static List<string> log;

    [MenuItem("Campsite/Patches/R9CartRig (r33: invisible seats + bar at the shaft tips, 4 seats, cargo rides)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        if (UdonSharpProgramAsset.GetProgramAssetForClass(typeof(CampCart)) == null || UdonSharpProgramAsset.GetProgramAssetForClass(typeof(CampCartSeat)) == null)
            return "[R9CartRig] WARNING: CampCart / CampCartSeat program assets missing: nothing done";
        var carts = Object.FindObjectsOfType<CampCart>(true).OrderBy(c => c.name).ToArray();
        if (carts.Length == 0) return "[R9CartRig] WARNING: no CampCart in the scene: nothing done";
        var noHi = NoHighlightMesh();
        foreach (var c in carts)
        {
            try { RigOne(c, noHi); }
            catch (System.Exception e) { log.Add($"{c.name}: FAILED {e.Message}"); Debug.LogException(e); }
        }
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        var s = "[R9CartRig] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static Transform Child(Transform parent, string name, int layer)
    {
        var t = parent.Find(name);
        if (t == null) { t = new GameObject(name).transform; t.SetParent(parent, false); }
        t.gameObject.layer = layer;
        return t;
    }

    static T Need<T>(GameObject g) where T : Component { var c = g.GetComponent<T>(); return c != null ? c : g.AddComponent<T>(); }

    // a mesh with one triangle on a single point: an "empty" renderer for VRChat's interact outline to use
    static Mesh NoHighlightMesh()
    {
        var m = AssetDatabase.LoadAssetAtPath<Mesh>(NoHighlightPath);
        if (m != null) return m;
        m = new Mesh { name = "cart_nohighlight" };
        m.vertices = new[] { Vector3.zero, Vector3.zero, Vector3.zero };
        m.triangles = new[] { 0, 1, 2 };
        m.RecalculateBounds();
        AssetDatabase.CreateAsset(m, NoHighlightPath);
        AssetDatabase.SaveAssets();
        log.Add("made " + NoHighlightPath);
        return m;
    }

    static void NoHighlight(GameObject g, Mesh m)
    {
        var mf = Need<MeshFilter>(g); mf.sharedMesh = m;
        var mr = Need<MeshRenderer>(g);
        mr.sharedMaterials = new Material[0];
        mr.enabled = true;
        mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false;
        mr.lightProbeUsage = LightProbeUsage.Off; mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        mr.allowOcclusionWhenDynamic = false;
        GameObjectUtility.SetStaticEditorFlags(g, 0);
        EditorUtility.SetDirty(mf); EditorUtility.SetDirty(mr);
    }

    // ---- measured from the cart's body mesh, in cart space ------------------------------------------------------------
    struct Geo { public float tipZ, tipY, tipLow, tipHalf; public Vector3 floorC; public Quaternion floorQ; public float hx, hz; public bool tipMeasured, floorMeasured; }

    static Geo Measure(Transform root)
    {
        // fallbacks: the 12-04 scene's numbers (Prop_Wagon at 0.62 m per model unit, upright)
        var g = new Geo { tipZ = 2.006f, tipY = -0.295f, tipLow = -0.331f, tipHalf = 0.46f,
            floorC = new Vector3(0f, -0.005f, 0.335f), floorQ = Quaternion.LookRotation(new Vector3(0f, -0.2f, 0.98f).normalized, new Vector3(0f, 0.98f, 0.2f).normalized), hx = 0.41f, hz = 0.81f };
        var wm = root.Find("wagon_model");
        var mf = wm != null ? wm.GetComponent<MeshFilter>() : null;
        var mesh = mf != null ? mf.sharedMesh : null;
        if (mesh == null) { log.Add($"{root.name}: WARNING no wagon_model mesh: measured numbers from 12-04 used"); return g; }
        var m = root.worldToLocalMatrix * mf.transform.localToWorldMatrix;
        var v = mesh.vertices.Select(p => m.MultiplyPoint3x4(p)).ToArray();
        var tris = mesh.triangles;
        if (v.Length == 0) return g;

        // the shaft tips: the front-most vertices
        float zMax = v.Max(p => p.z);
        var near = v.Where(p => p.z > zMax - 0.05f).ToArray();
        if (zMax > 1.4f && zMax < 3f && near.Length >= 4)
        {
            g.tipZ = zMax; g.tipLow = near.Min(p => p.y); g.tipY = (near.Min(p => p.y) + near.Max(p => p.y)) * 0.5f;
            g.tipHalf = Mathf.Clamp(near.Max(p => Mathf.Abs(p.x)), 0.2f, 0.7f);
            g.tipMeasured = true;
        }
        else log.Add($"{root.name}: WARNING front-most vertex at z {zMax:F2} looks wrong: 12-04 tip numbers used");

        // the bed's planks: the big upward faces inside the rails
        var faces = new List<(float a, Vector3 n, Vector3 c, int i)>();
        for (int i = 0; i + 2 < tris.Length; i += 3)
        {
            Vector3 a = v[tris[i]], b = v[tris[i + 1]], c = v[tris[i + 2]];
            var cr = Vector3.Cross(b - a, c - a); float area = cr.magnitude * 0.5f;
            if (area < 0.05f) continue;
            var n = cr.normalized; var mid = (a + b + c) / 3f;
            if (n.y < 0.9f || Mathf.Abs(mid.x) > 0.395f || mid.z < -1f || mid.z > 1.6f) continue;
            faces.Add((area, n, mid, i));
        }
        if (faces.Count >= 4)
        {
            float A = faces.Sum(f => f.a);
            var N = faces.Aggregate(Vector3.zero, (s, f) => s + f.n * f.a).normalized;
            var C = faces.Aggregate(Vector3.zero, (s, f) => s + f.c * f.a) / A;
            var fwd = Vector3.ProjectOnPlane(Vector3.forward, N).normalized;
            var q = Quaternion.LookRotation(fwd, N);
            var inv = Quaternion.Inverse(q);
            float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            foreach (var f in faces) for (int k = 0; k < 3; k++)
                {
                    var p = inv * (v[tris[f.i + k]] - C);
                    x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x); z0 = Mathf.Min(z0, p.z); z1 = Mathf.Max(z1, p.z);
                }
            g.floorC = C + q * new Vector3((x0 + x1) * 0.5f, 0f, (z0 + z1) * 0.5f);
            g.floorQ = q; g.hx = Mathf.Clamp((x1 - x0) * 0.5f, 0.25f, 0.5f); g.hz = Mathf.Clamp((z1 - z0) * 0.5f, 0.4f, 1.0f);
            g.floorMeasured = true;
        }
        else log.Add($"{root.name}: WARNING found {faces.Count} plank faces: 12-04 bed numbers used");
        return g;
    }

    // ---- one cart --------------------------------------------------------------------------------------------------------
    static void RigOne(CampCart cart, Mesh noHi)
    {
        R9Place.Pull(cart);
        var root = cart.cart;
        if (root == null) { log.Add($"{cart.name}: WARNING CampCart.cart not set: skipped"); return; }
        var handle = cart.gameObject;
        var g = Measure(root);
        int lay = root.gameObject.layer;

        // ---- the bed: planks' frame, Pickup-layer floor, solid body under the planks ----------------------------------
        var bed = Child(root, "bed", lay);
        bed.localPosition = g.floorC; bed.localRotation = g.floorQ; bed.localScale = Vector3.one;
        var floor = Child(bed, "floor", PickupLayer);
        floor.localPosition = Vector3.zero; floor.localRotation = Quaternion.identity; floor.localScale = Vector3.one;
        var fc = Need<BoxCollider>(floor.gameObject);
        fc.isTrigger = false; fc.center = new Vector3(0f, -0.02f, 0f); fc.size = new Vector3(2f * g.hx, 0.04f, 2f * g.hz);
        var bodyT = Child(bed, "body", lay);
        bodyT.localPosition = Vector3.zero; bodyT.localRotation = Quaternion.identity; bodyT.localScale = Vector3.one;
        var bc = Need<BoxCollider>(bodyT.gameObject);
        bc.isTrigger = false; bc.center = new Vector3(0f, -BodyDepth * 0.5f, 0f); bc.size = new Vector3(2f * BodyHalfW, BodyDepth, 2f * g.hz);
        foreach (var t in new[] { bed, floor, bodyT }) { GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0); EditorUtility.SetDirty(t.gameObject); }
        var old = root.GetComponent<BoxCollider>();
        string oldNote = "";
        if (old != null && old.enabled) { old.enabled = false; EditorUtility.SetDirty(old); oldNote = ", old body box on the root switched off"; }
        cart.body = bc;
        cart.bed = bed;
        cart.bedBoxCenter = new Vector3(0f, CargoHalfH, 0f);
        cart.bedBoxHalf = new Vector3(g.hx, CargoHalfH, g.hz);
        cart.maxCarry = 10;
        cart.carryMask = ~((1 << 9) | (1 << 10));

        // ---- the grab bar at the shaft tips ------------------------------------------------------------------------
        cart.gripLocal = new Vector3(0f, g.tipY, g.tipZ - 0.04f);
        cart.tipLocal = new Vector3(0f, g.tipLow, g.tipZ);
        cart.gripHalfWidth = g.tipHalf;
        var hc = Need<BoxCollider>(handle);
        hc.isTrigger = true; hc.center = new Vector3(0f, 0.06f, 0f); hc.size = new Vector3(2f * g.tipHalf + 0.14f, 0.26f, 0.22f);
        EditorUtility.SetDirty(hc);
        NoHighlight(handle, noHi);
        handle.transform.SetPositionAndRotation(root.TransformPoint(cart.gripLocal), root.rotation);
        EditorUtility.SetDirty(handle.transform);

        // ---- the seats --------------------------------------------------------------------------------------------------
        var seats = new List<CampCartSeat>(); var enters = new List<Transform>();
        int added = 0;
        for (int i = 0; i < SeatXZ.Length; i++)
        {
            string name = i == 0 ? "seat" : "seat_" + i;
            var seat = Child(root, name, lay);
            var fp = g.floorC + g.floorQ * new Vector3(SeatXZ[i].x, 0f, SeatXZ[i].y);   // on the planks, cart space
            seat.localPosition = fp; seat.localRotation = Quaternion.identity; seat.localScale = Vector3.one;
            var cushion = seat.Find("cushion");
            if (cushion != null && cushion.gameObject.activeSelf) { cushion.gameObject.SetActive(false); EditorUtility.SetDirty(cushion.gameObject); }
            var col = Need<BoxCollider>(seat.gameObject);
            col.isTrigger = true; col.center = new Vector3(0f, 0.3f, 0f); col.size = new Vector3(0.36f, 0.55f, 0.42f);
            var enter = Child(seat, "enter", lay); enter.localPosition = new Vector3(0f, SitHeight, 0f); enter.localRotation = Quaternion.identity;
            var exit = Child(seat, "exit", lay);
            float side = SeatXZ[i].x < 0f ? -1f : 1f;
            exit.position = root.TransformPoint(new Vector3(side * ExitSide, ExitY, fp.z)); exit.rotation = root.rotation;
            var st = Need<VRCStation>(seat.gameObject);
            st.PlayerMobility = VRC.SDKBase.VRCStation.Mobility.ImmobilizeForVehicle; st.seated = true; st.disableStationExit = false; st.canUseStationFromStation = false;
            st.stationEnterPlayerLocation = enter; st.stationExitPlayerLocation = exit;
            EditorUtility.SetDirty(st);
            NoHighlight(seat.gameObject, noHi);
            GameObjectUtility.SetStaticEditorFlags(seat.gameObject, 0);
            var sb = seat.GetComponent<CampCartSeat>();
            if (sb == null) { sb = seat.gameObject.AddUdonSharpComponent<CampCartSeat>(); added++; }
            else R9Place.Pull(sb);
            sb.station = st; sb.cart = cart;
            R9Place.Push(sb);
            var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(sb);
            if (ub != null) { ub.interactText = "Sit in the cart"; ub.proximity = 2f; EditorUtility.SetDirty(ub); }
            seats.Add(sb); enters.Add(enter);
            EditorUtility.SetDirty(seat.gameObject);
        }
        cart.seats = seats.ToArray(); cart.riders = enters.ToArray(); cart.rider = enters[0];
        R9Place.Push(cart);
        Physics.SyncTransforms();

        float slope = Vector3.Angle(g.floorQ * Vector3.up, Vector3.up);
        log.Add($"{root.name} / {handle.name}: grab bar at the shaft tips ({cart.gripLocal.x:F2}, {cart.gripLocal.y:F2}, {cart.gripLocal.z:F2}) {(g.tipMeasured ? "measured" : "FALLBACK")}, half width {g.tipHalf:F2}; " +
                $"bed {(g.floorMeasured ? "measured" : "FALLBACK")} {2f * g.hx:F2} x {2f * g.hz:F2} m at ({g.floorC.x:F2}, {g.floorC.y:F2}, {g.floorC.z:F2}) sloping {slope:F1} deg; " +
                $"{seats.Count} seats ({added} new), cushion off, no highlight boxes{oldNote}");
    }
}
