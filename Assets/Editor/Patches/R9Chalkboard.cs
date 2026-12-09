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

// Round 31 (Cor's VR test 12-03, 26:15): "the camp counselor should be able to click on the chalkboard so that they can
// write text on it". Edits the open scene (Assets/Campsite/TestForestVRC.unity) in place; idempotent; does not save.
// Needs CampChalkboard (new U#, Assets/Counselor/Scripts/CampChalkboard.asset) and the r31 CampCounselor compiled.
//   Board    the camp's standing chalkboard (Poly Haven "Standing Chalkboard 01", CC0, already in
//            Assets/Campsite/Scans) was taken out of camp by R9Stage (round 20), so the scene has none. It comes back
//            as StageCamp/Chalkboard at its old spot (world x -85.6, z 0.8, on the ground), turned to face the camp's
//            picnic table; if something stands there it moves to the nearest clear spot within 3 m. Once it exists the
//            patch never moves it again (move it by hand freely). Same model, materials and size (1.6 m tall) as before.
//   Writing  each slate face (found from the model's board triangles: the A-frame has two) gets a world-space canvas
//            just in front of it with one uGUI InputField over the whole slate, white chalk-coloured Lato (no
//            handwriting font in the project), best-fit size, top-left. onEndEdit -> CampChalkboard._EndEdit, which
//            syncs the text (Manual, 300 letters at most) for everyone.
//   Who      the faces' laser colliders join CampCounselor.staffColliders (on only on counselors' clients), so only a
//            counselor's laser can click the board and open VRChat's keyboard; everyone reads it.
// r33 #11 (Cor's VR test 12-04, 30:13: "the chalkboard doesn't look right at all ... a handwritten font"): the writing
//            floated in the air, upright through the middle of the A-frame (frames 121-123: "hello" above the board).
//            The slate search took every material with "board" in its name, and "standing_chalkBOARD_01_frame" has
//            it too, so the frame's triangles joined the slates: the face came out vertical, the whole board's height.
//            Now only the "_board" material counts, and only triangles on the outside of each leaf (the inner sides of
//            the A are skipped): each face lies on its slate, tilted with it (about 12 degrees), 0.82 x 1.2 m. The chalk
//            is Caveat SemiBold (OFL, the cassette labels' hand, Assets/Counselor/Fonts) in chalk white, a little bigger.
// r33 #14 (2:10, "the camp counselor can move the chalkboard"): the faces now live under the model, and the model is a
//            counselor-only pickup (ChalkboardGrab, new U#: Assets/Counselor/Scripts/ChalkboardGrab.asset): a kinematic
//            Rigidbody, a VRCPickup (auto hold) and a VRCObjectSync; the grab collider is a bar along the top of the
//            frame on the Pickup layer and a CampCounselor staff collider (only counselors can reach it). Let go, the
//            board stands back up on the ground where it was dropped. The faces' canvases go to layer 17 Walkthrough.
public static class R9Chalkboard
{
    const string ScriptDir = "Assets/Counselor/Scripts/";
    const string ScanDir = "Assets/Campsite/Scans/standing_chalkboard_01/";
    const float Size = 1.6f;
    static readonly Vector3 OldSpot = new Vector3(-85.6f, 0f, 0.8f);
    static readonly Color Chalk = new Color(0.95f, 0.95f, 0.92f, 0.92f);
    const string ChalkFont = "Assets/Counselor/Fonts/Caveat-SemiBold.ttf";
    const int Walkthrough = 17;
    const int PickupLayer = 13, MaxLength = 300;
    static List<string> log;

    struct Face { public Vector3 c, n, up; public float w, h; }

    [MenuItem("Campsite/Patches/R9Chalkboard (counselors write on the camp chalkboard)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(ScriptDir + "CampChalkboard.asset") == null)
            return "[R9Chalkboard] no program asset " + ScriptDir + "CampChalkboard.asset (make it and compile first): nothing done";
        var cc = Object.FindObjectsOfType<CampCounselor>(true).FirstOrDefault();
        if (cc == null) log.Add("WARNING no CampCounselor: the board will take nobody's writing");

        // ---- the board ----
        var cb = Object.FindObjectsOfType<CampChalkboard>(true).FirstOrDefault();
        Transform root = cb != null ? cb.transform : null;
        if (root == null)
        {
            var stage = GameObject.Find("StageCamp");
            root = stage != null ? stage.transform.Find("Chalkboard") : null;
        }
        bool placed = false;
        if (root == null)
        {
            var stage = GameObject.Find("StageCamp");
            root = new GameObject("Chalkboard").transform;
            if (stage != null) root.SetParent(stage.transform, true);
            placed = true;
        }
        var model = root.Find("standing_chalkboard_01");
        if (model == null)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(ScanDir + "standing_chalkboard_01.fbx");
            if (src == null) return Finish("[R9Chalkboard] missing " + ScanDir + "standing_chalkboard_01.fbx: nothing done");
            var g = (GameObject)Object.Instantiate(src, root, false); g.name = "standing_chalkboard_01";
            model = g.transform;
            Dress(model);
        }
        if (placed) Place(root, model);
        else log.Add($"board kept where it stands: {root.position:F2}, yaw {root.eulerAngles.y:F0}");

        // ---- the writing faces ----
        if (cb == null) cb = root.GetComponent<CampChalkboard>();
        if (cb == null) cb = root.gameObject.AddUdonSharpComponent<CampChalkboard>();
        var oldCols = new List<Collider>();
        foreach (var holderParent in new[] { root, model })
            foreach (Transform t in holderParent.Cast<Transform>().ToArray())
                if (t.name.StartsWith("Face_")) { oldCols.AddRange(t.GetComponentsInChildren<Collider>(true)); Object.DestroyImmediate(t.gameObject); }
        var font = AssetDatabase.LoadAssetAtPath<Font>(ChalkFont);
        if (font == null) log.Add("WARNING no " + ChalkFont + ": chalk in Lato");
        Physics.SyncTransforms();
        var faces = Faces(model);
        if (faces.Count == 0)
        {
            log.Add("WARNING no slate faces found in the model's mesh: one face from its bounds instead");
            faces.Add(BoundsFace(model, root));
        }
        var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(cb);
        var fields = new List<InputField>(); var cols = new List<Collider>();
        for (int k = 0; k < faces.Count; k++)
        {
            var f = faces[k];
            var holder = new GameObject("Face_" + k).transform; holder.SetParent(model, false);   // r33: rides with the model
            holder.SetPositionAndRotation(f.c + f.n * 0.004f, Quaternion.LookRotation(-f.n, f.up));   // read from the -Z side (+n)
            float ls = model.lossyScale.x; holder.localScale = Vector3.one / Mathf.Max(ls, 1e-4f);    // 1 world unit: the canvas is in mm
            float wmm = f.w * 1000f, hmm = f.h * 1000f, m = Mathf.Min(wmm, hmm) * 0.06f;
            var ui = CampUI.Canvas(holder, "UI", wmm, hmm, true);
            var hit = CampUI.Rect(ui, "slate", 0, 0, wmm, hmm, new Color(1f, 1f, 1f, 0f)); hit.raycastTarget = true;   // what the laser clicks
            var txt = CampUI.Label(ui, "chalk", m, m, wmm - 2 * m, hmm - 2 * m, "", Mathf.RoundToInt(hmm * 0.1f), Chalk, false, TextAnchor.UpperLeft, 0.95f);
            txt.font = font != null ? font : CampUI.Lato(false);
            // Caveat is a narrow hand with short lowercase: a size up from Lato's for the same reading size
            txt.resizeTextForBestFit = true; txt.resizeTextMinSize = 16; txt.resizeTextMaxSize = Mathf.RoundToInt(hmm * 0.13f);   // r35 (Cor: "make the text size dynamic to fit"): min 16 so 300 characters always fit (a bigger max made long text vanish: font atlas)
            ui.gameObject.layer = Walkthrough;
            txt.verticalOverflow = VerticalWrapMode.Truncate; txt.supportRichText = false;
            var field = hit.gameObject.AddComponent<InputField>();
            field.textComponent = txt; field.targetGraphic = hit; field.transition = Selectable.Transition.None;
            field.navigation = new Navigation { mode = Navigation.Mode.None };
            field.lineType = InputField.LineType.MultiLineSubmit;   // wraps; Enter (or closing the keyboard) finishes
            field.characterLimit = MaxLength;
            field.customCaretColor = true; field.caretColor = Chalk; field.caretWidth = 3;
            field.selectionColor = new Color(1f, 1f, 1f, 0.25f);
            field.text = cb.message ?? "";
            UnityEventTools.AddStringPersistentListener(field.onEndEdit, ub.SendCustomEvent, "_EndEdit");
            fields.Add(field);
            var col = ui.GetComponent<Collider>(); if (col != null) cols.Add(col);
            // r35: its own kinematic body, so the slate's collider is not part of the board's grab (pointing at it writes)
            var frb = ui.GetComponent<Rigidbody>(); if (frb == null) frb = ui.gameObject.AddComponent<Rigidbody>();
            frb.isKinematic = true; frb.useGravity = false; frb.interpolation = RigidbodyInterpolation.None;
            log.Add($"face {k}: {f.w:F2} x {f.h:F2} m slate, facing {Mathf.Atan2(f.n.x, f.n.z) * Mathf.Rad2Deg:F0} deg, tilted {Mathf.Asin(Mathf.Clamp(f.n.y, -1f, 1f)) * Mathf.Rad2Deg:F0} deg");
        }
        foreach (var r in root.GetComponentsInChildren<Renderer>(true)) if (!r.transform.IsChildOf(model)) r.shadowCastingMode = ShadowCastingMode.Off;

        // ---- r33: counselors can move it
        Collider grabCol = null;
        try { grabCol = Grab(model, faces, cc); } catch (System.Exception e) { log.Add("grab: FAILED " + e.Message); Debug.LogException(e); }
        if (grabCol != null) cols.Add(grabCol);

        cb.counselor = cc; cb.fields = fields.ToArray(); cb.maxLength = MaxLength;
        if (cb.message == null) cb.message = "";
        UdonSharpEditorUtility.CopyProxyToUdon(cb); EditorUtility.SetDirty(cb);

        if (cc != null)
        {
            var list = (cc.staffColliders ?? new Collider[0]).Where(c => c != null && !oldCols.Contains(c)).ToList();
            foreach (var c in cols) if (!list.Contains(c)) list.Add(c);
            cc.staffColliders = list.ToArray();
            UdonSharpEditorUtility.CopyProxyToUdon(cc); EditorUtility.SetDirty(cc);
            log.Add($"CampCounselor.staffColliders: {list.Count} (the board's {cols.Count} face(s) among them)");
        }

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        return Finish("[R9Chalkboard] " + string.Join("\n  ", log));
    }

    static string Finish(string s) { Debug.Log(s); return s; }

    // the scan's materials (the same ones it wore before R9Stage took it out), 1.6 m tall, standing on the root's origin
    static void Dress(Transform model)
    {
        foreach (var r in model.GetComponentsInChildren<MeshRenderer>(true))
        {
            r.sharedMaterials = r.sharedMaterials.Select(m0 =>
            {
                string mn = m0 != null ? m0.name.Split(' ')[0] : "standing_chalkboard_01";
                var m = AssetDatabase.LoadAssetAtPath<Material>("Assets/Campsite/Generated/scan_" + mn + ".mat");
                if (m == null) log.Add("WARNING no Assets/Campsite/Generated/scan_" + mn + ".mat: kept the model's own");
                return m != null ? m : m0;
            }).ToArray();
            r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }
        foreach (var c in model.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        model.localEulerAngles = new Vector3(-90, 0, 0); model.localPosition = Vector3.zero;
        var b = BoundsOf(model);
        model.localScale *= Size / Mathf.Max(b.size.x, b.size.y, b.size.z, 1e-4f);
        b = BoundsOf(model);
        model.position += model.parent.position - new Vector3(b.center.x, b.min.y, b.center.z);
    }

    static Bounds BoundsOf(Transform t)
    {
        Bounds b = default; bool any = false;
        foreach (var r in t.GetComponentsInChildren<Renderer>(true)) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
        return b;
    }

    // first run: the old spot on the ground, facing the camp's picnic table, moved to a clear spot nearby if needed
    static void Place(Transform root, Transform model)
    {
        var table = GameObject.Find("ForestFloor/wooden_picnic_table") ?? GameObject.Find("StageCamp/StageTable") ?? GameObject.Find("CookingKit/Table");
        Vector3 at = OldSpot; string why = "";
        for (int ring = 0; ring <= 4; ring++)
        {
            bool done = false;
            int n = ring == 0 ? 1 : 8;
            for (int k = 0; k < n && !done; k++)
            {
                float a = k * Mathf.PI * 2f / n;
                var p = OldSpot + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * (ring * 0.75f);
                if (!Ground(p, out var gp)) continue;
                var face = Facing(gp, table);
                if (Blocked(gp, face, root)) { why = " (the old spot was taken)"; continue; }
                at = gp; root.SetPositionAndRotation(gp, face); done = true;
            }
            if (done) break;
            if (ring == 4) { Ground(OldSpot, out at); root.SetPositionAndRotation(at, Facing(at, table)); why = " (WARNING no clear spot within 3 m: placed on the old spot anyway)"; }
        }
        log.Add($"board placed at {root.position:F2}, yaw {root.eulerAngles.y:F0}, facing {(table != null ? table.name : "nothing (no picnic table found)")}{why}");
    }

    static Quaternion Facing(Vector3 p, GameObject table)
    {
        if (table == null) return Quaternion.identity;
        var d = table.transform.position - p; d.y = 0;
        return d.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(d.normalized) : Quaternion.identity;
    }

    static bool Ground(Vector3 p, out Vector3 gp)
    {
        gp = p;
        var hits = Physics.RaycastAll(new Vector3(p.x, 300f, p.z), Vector3.down, 600f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore);
        if (hits.Length == 0) return false;
        // the ground: the highest hit that is a wide surface (terrain, ground mesh), not a prop
        float best = float.MinValue;
        foreach (var h in hits)
        {
            var sz = h.collider.bounds.size;
            if (!(h.collider is TerrainCollider) && Mathf.Max(sz.x, sz.z) < 8f) continue;
            if (h.point.y > best) { best = h.point.y; gp = h.point; }
        }
        return best > float.MinValue;
    }

    static bool Blocked(Vector3 gp, Quaternion face, Transform self)
    {
        var half = new Vector3(0.5f, 0.6f, 0.45f);
        foreach (var c in Physics.OverlapBox(gp + Vector3.up * 0.85f, half, face, ~0, QueryTriggerInteraction.Ignore))
        {
            if (c.transform.IsChildOf(self) || c is TerrainCollider) continue;
            var sz = c.bounds.size;
            if (Mathf.Max(sz.x, sz.z) >= 8f) continue;   // ground pieces
            return true;
        }
        return false;
    }

    // the slate faces: the board submesh's triangles (material name has "board"), split by which way they face along the
    // board's main horizontal axis and which side of the middle they lie on; each side with enough area is one face
    static List<Face> Faces(Transform model)
    {
        var faces = new List<Face>();
        var A = new List<Vector3>(); var N = new List<Vector3>(); var Ar = new List<float>(); var C = new List<Vector3>();
        var verts = new List<Vector3[]>();
        foreach (var mr in model.GetComponentsInChildren<MeshRenderer>(true))
        {
            var mf = mr.GetComponent<MeshFilter>(); var mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null) continue;
            var v = mesh.vertices; var nv = mesh.normals;
            if (v == null || v.Length == 0) { log.Add("WARNING " + mesh.name + ": no vertices readable"); continue; }
            var mats = mr.sharedMaterials;
            for (int sm = 0; sm < mesh.subMeshCount && sm < mats.Length; sm++)
            {
                // r33: the slate material only ("..._board"; "standing_chalkboard_01_frame" has "board" in it too)
                if (mats[sm] == null || !mats[sm].name.ToLowerInvariant().Replace(" (instance)", "").EndsWith("_board")) continue;
                var tris = mesh.GetTriangles(sm);
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    var a = mr.transform.TransformPoint(v[tris[t]]); var b = mr.transform.TransformPoint(v[tris[t + 1]]); var c = mr.transform.TransformPoint(v[tris[t + 2]]);
                    var cr = Vector3.Cross(b - a, c - a); float area = cr.magnitude * 0.5f;
                    if (area < 1e-8f) continue;
                    Vector3 n = cr.normalized;
                    if (nv != null && nv.Length == v.Length)
                    {   // the mesh's own normals say which way is out
                        var sn = mr.transform.TransformDirection(nv[tris[t]] + nv[tris[t + 1]] + nv[tris[t + 2]]);
                        if (sn.sqrMagnitude > 1e-8f) n = sn.normalized;
                    }
                    A.Add(a); N.Add(n); Ar.Add(area); C.Add((a + b + c) / 3f); verts.Add(new[] { a, b, c });
                }
            }
        }
        if (Ar.Count == 0) return faces;
        // the main horizontal axis the slate faces along
        Vector3 refH = Vector3.zero, acc = Vector3.zero, c0 = Vector3.zero; float total = 0;
        for (int i = 0; i < Ar.Count; i++)
        {
            c0 += C[i] * Ar[i]; total += Ar[i];
            var h = new Vector3(N[i].x, 0, N[i].z);
            if (h.sqrMagnitude < 0.25f) continue;
            if (refH == Vector3.zero) refH = h;
            if (Vector3.Dot(h, refH) < 0) h = -h;
            acc += h * Ar[i];
        }
        c0 /= total;
        if (acc.sqrMagnitude < 1e-8f) return faces;
        var F = acc.normalized;
        foreach (float sign in new[] { 1f, -1f })
        {
            var D = F * sign;
            float area = 0; Vector3 nsum = Vector3.zero, csum = Vector3.zero; var pts = new List<Vector3>();
            for (int i = 0; i < Ar.Count; i++)
            {
                // the outside of the leaf on this side only (r33: the inner side of the other leaf faces this way too)
                if (Vector3.Dot(N[i], D) < 0.5f || Vector3.Dot(C[i] - c0, D) < 0.03f) continue;
                area += Ar[i]; nsum += N[i] * Ar[i]; csum += C[i] * Ar[i]; pts.AddRange(verts[i]);
            }
            if (area < 0.05f) { log.Add($"side {(sign > 0 ? "front" : "back")}: only {area:F3} m2 of slate, no face"); continue; }
            var n = nsum.normalized; var ctr = csum / area;
            var up = (Vector3.up - n * Vector3.Dot(Vector3.up, n)).normalized;
            var right = Quaternion.LookRotation(-n, up) * Vector3.right;
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
            foreach (var p in pts)
            {
                var d = p - ctr;
                float x = Vector3.Dot(d, right), y = Vector3.Dot(d, up);
                x0 = Mathf.Min(x0, x); x1 = Mathf.Max(x1, x); y0 = Mathf.Min(y0, y); y1 = Mathf.Max(y1, y);
            }
            // the canvas sits on the slate's plane through its frontmost point, so the frame's lip can't cover it
            float front = float.MinValue; foreach (var p in pts) front = Mathf.Max(front, Vector3.Dot(p - ctr, n));
            var mid = ctr + right * (0.5f * (x0 + x1)) + up * (0.5f * (y0 + y1)) + n * front;
            faces.Add(new Face { c = mid, n = n, up = up, w = (x1 - x0) * 0.96f, h = (y1 - y0) * 0.96f });
        }
        return faces;
    }

    // r33 #14: the model becomes a counselor-only pickup, grabbed by a bar along the top of its frame
    static Collider Grab(Transform model, List<Face> faces, CampCounselor cc)
    {
        const string GrabAsset = "Assets/Counselor/Scripts/ChalkboardGrab.asset";
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(GrabAsset) == null)
        { log.Add("grab: WARNING no " + GrabAsset + " (make it and compile first): the board can't be moved yet"); return null; }
        var g = model.gameObject;
        // the mesh's bounds in the model's own space
        Bounds lb = default; bool any = false;
        foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            var mm = model.worldToLocalMatrix * mf.transform.localToWorldMatrix; var b = mf.sharedMesh.bounds;
            for (int k = 0; k < 8; k++)
            {
                var c = mm.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)));
                if (!any) { lb = new Bounds(c, Vector3.zero); any = true; } else lb.Encapsulate(c);
            }
        }
        if (!any) { log.Add("grab: WARNING the model has no mesh: no grab"); return null; }
        int Axis(Vector3 v) { v = new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z)); return v.x >= v.y && v.x >= v.z ? 0 : (v.y >= v.z ? 1 : 2); }
        int up = Axis(model.InverseTransformDirection(Vector3.up));
        var fn = faces.Count > 0 ? faces[0].n : model.parent.forward; fn.y = 0;
        int across = Axis(model.InverseTransformDirection(fn));
        if (across == up) across = (up + 1) % 3;
        int along = 3 - up - across;
        float s = Mathf.Max(model.lossyScale.x, 1e-4f);
        var size = Vector3.zero; var ctr = lb.center;
        float upSign = Mathf.Sign(model.InverseTransformDirection(Vector3.up)[up]);
        float top = upSign > 0 ? lb.max[up] : lb.min[up];
        size[up] = 0.15f / s; ctr[up] = top - upSign * 0.075f / s;       // the top 15 cm of the frame
        size[across] = 0.2f / s;                                           // the crossbar and the leaves' tops
        size[along] = lb.size[along];                                      // its whole width
        var old = g.GetComponents<BoxCollider>(); foreach (var o in old) Object.DestroyImmediate(o);
        var bc = g.AddComponent<BoxCollider>(); bc.center = ctr; bc.size = size; bc.isTrigger = false;
        g.layer = 13;   // Pickup: players don't bump it, the laser and hands do
        var rb = R6Ens.Get<Rigidbody>(g); rb.isKinematic = true; rb.useGravity = false; rb.interpolation = RigidbodyInterpolation.Interpolate;
        bool fresh = g.GetComponent<VRC.SDK3.Components.VRCPickup>() == null;
        var pk = R6Ens.Get<VRC.SDK3.Components.VRCPickup>(g);
        pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = "Move the chalkboard"; pk.UseText = ""; pk.proximity = 2f;
        pk.orientation = VRC.SDKBase.VRC_Pickup.PickupOrientation.Any;
        R6Ens.Get<VRC.SDK3.Components.VRCObjectSync>(g);
        var grab = g.GetComponent<ChalkboardGrab>(); if (grab == null) grab = g.AddUdonSharpComponent<ChalkboardGrab>();
        grab.counselor = cc;
        UdonSharpEditorUtility.CopyProxyToUdon(grab); EditorUtility.SetDirty(grab); EditorUtility.SetDirty(g);
        log.Add($"grab: {(fresh ? "made" : "kept")} a counselor-only pickup on the model (kinematic, auto hold, object sync); grab bar {size.x * s:F2} x {size.y * s:F2} x {size.z * s:F2} m along the top");
        return bc;
    }

    static Face BoundsFace(Transform model, Transform root)
    {
        var b = BoundsOf(model);
        var n = root.forward;
        return new Face { c = b.center + n * (Vector3.Dot(b.extents, new Vector3(Mathf.Abs(n.x), Mathf.Abs(n.y), Mathf.Abs(n.z))) * 0.5f), n = n, up = Vector3.up, w = b.size.x * 0.6f, h = b.size.y * 0.4f };
    }
}
