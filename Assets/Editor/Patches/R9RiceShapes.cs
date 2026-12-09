using System.Collections.Generic;
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// r33 (Cor's 12-04 VOD 7:19-9:17, frames 29-36, and 24:21). Edits the open scene in place; idempotent; does not save.
//  Rice mound  every dish's "Rice" holder (CookVessel.riceMound) had its rice_mound mesh lying on its side: the FBX keeps
//              the dome's height on the mesh's Z, and the build scaled it as if Y were up (scale 1, 0.25, 4), so the
//              rice showed as a thin standing half-disc (the "flat odd wedge" in a bowl). The mesh child is turned so its
//              dome points up and sized to exactly 0.1 m across and 0.025 m high, base centre on the holder's origin:
//              CookVessel scales the holder per scoop into a rounded ball (CookVessel.RiceRadius / RiceHeight).
//  Floors      every bowl / plate / tray (kind 1, 2) gets `floorProfile`: the height of its inside over surfaceY at 8
//              distances from the middle (0..innerRadius), measured by casting down onto its own meshes (temporary mesh
//              colliders, removed again). Food and the rice ball are laid on that curve (CookVessel.SurfaceAt).
//  Spoons      every CookSpoon's clump (the rice on the spoon) is turned upright like the mound and fitted to its spoon's
//              bowl: 92% of the bowl's length and width, its lower part filling the bowl up to the rim, heaped over it
//              (Cor: "the whole spoon is taken up by rice"). Bowl measured from the spoon's own mesh around `head`.
// Run after R9Utensils and R9PoolCounts (so every copy is covered; running it again changes nothing).
public static class R9RiceShapes
{
    static List<string> log;

    [MenuItem("Campsite/Patches/R9RiceShapes (rice ball, dish floors, full spoons)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        int mounds = 0, profiles = 0, spoons = 0, failed = 0;
        var profileLog = new Dictionary<string, string>();
        foreach (var v in Object.FindObjectsOfType<CookVessel>(true))
        {
            UdonSharpEditorUtility.CopyUdonToProxy(v);
            bool ch = false;
            if (v.riceMound != null)
            {
                if (UprightDome(v.riceMound, 0.05f, 0.025f)) mounds++; else failed++;
            }
            if (v.kind == 1 || v.kind == 2)
            {
                var p = MeasureFloor(v);
                if (p != null)
                {
                    if (v.floorProfile == null || v.floorProfile.Length != p.Length || Enumerable.Range(0, p.Length).Any(i => Mathf.Abs(v.floorProfile[i] - p[i]) > 0.0002f)) { v.floorProfile = p; ch = true; }
                    profiles++;
                    string key = System.Text.RegularExpressions.Regex.Replace(v.name, @" \(\d+\)$", "");
                    if (!profileLog.ContainsKey(key)) profileLog[key] = $"r {v.innerRadius:F3} surfaceY {v.surfaceY:F3}: " + string.Join(" ", p.Select(x => (x * 1000f).ToString("F0"))) + " mm";
                }
            }
            if (ch) { UdonSharpEditorUtility.CopyProxyToUdon(v); EditorUtility.SetDirty(v); }
        }
        foreach (var s in Object.FindObjectsOfType<CookSpoon>(true))
        {
            UdonSharpEditorUtility.CopyUdonToProxy(s);
            var r = FitClump(s);
            if (r != null) { spoons++; if (spoons <= 3 || s.eat) log.Add(s.name + ": " + r); } else failed++;
        }
        foreach (var kv in profileLog) log.Add($"floor {kv.Key}: {kv.Value}");
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        return $"[R9RiceShapes] {mounds} rice mounds upright, {profiles} dish floors measured, {spoons} spoon clumps fitted, {failed} failed\n  " + string.Join("\n  ", log);
    }

    // ---- the dome: the mesh's smallest axis (its height) turned to the holder's up, `radius` across, `height` high ------
    // returns the renderer's transform's new local setup applied to the first MeshFilter under holder
    public static bool UprightDome(Transform holder, float radius, float height)
    {
        var mf = holder.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(m => m.sharedMesh != null);
        if (mf == null || mf.transform == holder) { log?.Add("WARNING " + holder.name + " under " + (holder.parent ? holder.parent.name : "-") + ": no mesh child"); return false; }
        var b = mf.sharedMesh.bounds;
        int ax = Smallest(b.size);
        float sign = Mathf.Abs(b.max[ax]) >= Mathf.Abs(b.min[ax]) ? 1f : -1f;   // the dome is on the side that reaches further
        var t = mf.transform;
        if (t.parent != holder) { log?.Add("WARNING " + PathOf(t) + ": mesh not directly under its holder: left alone"); return false; }
        var rot = Quaternion.FromToRotation(Axis(ax) * sign, Vector3.up);
        var s = Vector3.one;
        for (int i = 0; i < 3; i++) s[i] = i == ax ? height / Mathf.Max(1e-6f, b.size[i]) : radius * 2f / Mathf.Max(1e-6f, b.size[i]);
        var baseC = b.center; baseC[ax] = sign > 0 ? b.min[ax] : b.max[ax];
        var pos = -(rot * Vector3.Scale(s, baseC));
        t.localRotation = rot; t.localScale = s; t.localPosition = pos;
        EditorUtility.SetDirty(t);
        return true;
    }

    // ---- a dish's floor, measured --------------------------------------------------------------------------------------
    const int N = 8;
    static float[] MeasureFloor(CookVessel v)
    {
        var skip = new List<Transform>();
        if (v.riceMound != null) skip.Add(v.riceMound);
        if (v.sauceRoot != null) skip.Add(v.sauceRoot);
        if (v.ramenShow != null) skip.Add(v.ramenShow.transform);
        if (v.waterShow != null) skip.Add(v.waterShow.transform);
        if (v.dryShow != null) skip.Add(v.dryShow.transform);
        if (v.lidClosed != null) skip.Add(v.lidClosed.transform);
        if (v.lidOpen != null) skip.Add(v.lidOpen.transform);
        var tmp = new List<MeshCollider>();
        try
        {
            foreach (var mf in v.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || skip.Any(k => mf.transform.IsChildOf(k))) continue;
                var mr = mf.GetComponent<MeshRenderer>(); if (mr == null) continue;
                var g = new GameObject("_r33_floor_probe"); g.hideFlags = HideFlags.HideAndDontSave;
                // at the scene root (a parked pool item may be switched off, and a collider under it would not be hit)
                g.transform.SetPositionAndRotation(mf.transform.position, mf.transform.rotation); g.transform.localScale = mf.transform.lossyScale;
                var mc = g.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh;
                tmp.Add(mc);
            }
            if (tmp.Count == 0 || v.innerRadius <= 0f) return null;
            Physics.SyncTransforms();
            var vt = v.transform;
            float top = 0.5f;
            var ys = new float[N];
            float y0 = float.NaN;
            for (int i = 0; i < N; i++)
            {
                float r = v.innerRadius * i / (N - 1);
                var hits = new List<float>();
                int angles = i == 0 ? 1 : 8;
                for (int a = 0; a < angles; a++)
                {
                    float ang = a * Mathf.PI * 2f / angles;
                    var from = vt.TransformPoint(new Vector3(Mathf.Cos(ang) * r, top, Mathf.Sin(ang) * r));
                    var ray = new Ray(from, -vt.up);
                    float best = float.MaxValue; Vector3 bp = Vector3.zero;
                    foreach (var mc in tmp) if (mc.Raycast(ray, out var hit, 2f) && hit.distance < best) { best = hit.distance; bp = hit.point; }
                    if (best < float.MaxValue) hits.Add(vt.InverseTransformPoint(bp).y);
                }
                if (hits.Count == 0) { ys[i] = float.NaN; continue; }
                hits.Sort();
                ys[i] = hits[hits.Count / 2];
                if (i == 0) y0 = ys[i];
            }
            if (float.IsNaN(y0)) y0 = v.surfaceY;
            var p = new float[N];
            float prev = 0f;
            for (int i = 0; i < N; i++)
            {
                float h = float.IsNaN(ys[i]) ? prev : Mathf.Max(0f, ys[i] - y0);
                h = Mathf.Max(h, prev);   // never lower further out
                h = Mathf.Min(h, 0.12f);
                p[i] = h; prev = h;
            }
            p[0] = 0f;
            return p;
        }
        finally { foreach (var mc in tmp) if (mc != null) Object.DestroyImmediate(mc.gameObject); }
    }

    // ---- a spoon's clump of rice, fitted to its bowl ---------------------------------------------------------------------
    // returns a log line, or null
    public static string FitClump(CookSpoon s)
    {
        if (s.head == null || s.clump == null) return null;
        var head = s.head; var holder = s.clump.transform;
        var cmf = holder.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(m => m.sharedMesh != null);
        if (cmf == null || cmf.transform.parent != holder) return null;
        // the spoon's own mesh, in head space
        var verts = new List<Vector3>(); var centre = Vector3.zero; int nc = 0;
        foreach (var mf in s.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null || mf.transform.IsChildOf(holder)) continue;
            var m = head.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            foreach (var p in mf.sharedMesh.vertices) { var q = m.MultiplyPoint3x4(p); verts.Add(q); centre += q; nc++; }
        }
        if (nc == 0) return null;
        centre /= nc;
        var a = new Vector3(centre.x, 0f, centre.z);              // toward the handle
        if (a.sqrMagnitude < 1e-8f) a = Vector3.left;
        a.Normalize();
        var perp = Vector3.Cross(Vector3.up, a);
        // width along the spoon in 4 mm bins
        const float bin = 0.004f; int nb = 40; var w = new float[nb]; // s from -0.08 to +0.08
        foreach (var q in verts)
        {
            float sa = Vector3.Dot(q, a), t = Mathf.Abs(Vector3.Dot(q, perp));
            int k = Mathf.FloorToInt((sa + 0.08f) / bin); if (k < 0 || k >= nb) continue;
            w[k] = Mathf.Max(w[k], t);
        }
        // the bowl: the widest bin near the head (away from the handle, up to 3 cm toward it), and its neighbours while wide
        int kb = -1; float wm = 0f;
        for (int k = 0; k < nb; k++) { float sa = -0.08f + (k + 0.5f) * bin; if (sa > 0.03f) break; if (w[k] > wm) { wm = w[k]; kb = k; } }
        if (kb < 0 || wm < 0.005f) return null;
        int k0 = kb, k1 = kb;
        while (k0 > 0 && w[k0 - 1] > 0.55f * wm) k0--;
        while (k1 < nb - 1 && w[k1 + 1] > 0.55f * wm) k1++;
        float sMin = -0.08f + k0 * bin, sMax = -0.08f + (k1 + 1) * bin;
        float L = sMax - sMin, W = 2f * wm, cS = (sMin + sMax) * 0.5f;
        float floorY = float.MaxValue, rimY = float.MinValue;
        foreach (var q in verts)
        {
            float sa = Vector3.Dot(q, a), t = Mathf.Abs(Vector3.Dot(q, perp));
            if (sa < sMin || sa > sMax) continue;
            if (Mathf.Abs(sa - cS) < L * 0.2f && t < wm * 0.3f) floorY = Mathf.Min(floorY, q.y);
            if (t > wm * 0.7f) rimY = Mathf.Max(rimY, q.y);
        }
        if (floorY == float.MaxValue) floorY = 0f;
        if (rimY == float.MinValue || rimY < floorY + 0.004f) rimY = floorY + 0.008f;
        float inner = floorY + 0.0015f;

        // the clump mesh upright (flat side down), unit scale, centred in x/z on the holder
        var ct = cmf.transform; var cb = cmf.sharedMesh.bounds;
        int ax = Smallest(cb.size);
        float sign = Mathf.Abs(cb.max[ax]) >= Mathf.Abs(cb.min[ax]) ? 1f : -1f;
        ct.localRotation = Quaternion.FromToRotation(Axis(ax) * sign, Vector3.up); ct.localScale = Vector3.one; ct.localPosition = Vector3.zero;
        var hb = BoundsIn(holder, ct, cb);
        ct.localPosition = new Vector3(-hb.center.x, 0f, -hb.center.z);
        bool longX = hb.size.x >= hb.size.z;
        float sLong = longX ? hb.size.x : hb.size.z, sAcross = longX ? hb.size.z : hb.size.x;
        // holder: its long axis along the spoon, scaled to the bowl, the lower part filling the bowl up to the rim
        holder.localRotation = Quaternion.FromToRotation(longX ? Vector3.right : Vector3.forward, a);
        float below = Mathf.Max(0.001f, -hb.min.y);
        float ky = Mathf.Clamp(Mathf.Max(0.004f, rimY - inner) / below, 0.6f, 2.5f);
        float kL = 0.92f * L / Mathf.Max(1e-5f, sLong), kW = 0.92f * W / Mathf.Max(1e-5f, sAcross);
        holder.localScale = longX ? new Vector3(kL, ky, kW) : new Vector3(kW, ky, kL);
        holder.localPosition = a * cS + Vector3.up * (inner + ky * below);
        EditorUtility.SetDirty(ct); EditorUtility.SetDirty(holder);
        return $"bowl {L * 1000:F0} x {W * 1000:F0} mm, {(rimY - inner) * 1000:F0} mm deep; clump {0.92f * L * 1000:F0} x {0.92f * W * 1000:F0} mm, {ky * (hb.size.y) * 1000:F0} mm high";
    }

    // the mesh's bounds in `space` with the transform t as it is now
    static Bounds BoundsIn(Transform space, Transform t, Bounds mb)
    {
        var m = space.worldToLocalMatrix * t.localToWorldMatrix;
        var b = new Bounds(m.MultiplyPoint3x4(mb.min), Vector3.zero);
        for (int k = 0; k < 8; k++) b.Encapsulate(m.MultiplyPoint3x4(new Vector3((k & 1) == 0 ? mb.min.x : mb.max.x, (k & 2) == 0 ? mb.min.y : mb.max.y, (k & 4) == 0 ? mb.min.z : mb.max.z)));
        return b;
    }

    static int Smallest(Vector3 s) => s.x <= s.y && s.x <= s.z ? 0 : (s.y <= s.z ? 1 : 2);
    static Vector3 Axis(int i) => i == 0 ? Vector3.right : (i == 1 ? Vector3.up : Vector3.forward);
    static string PathOf(Transform t) { var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }
}
