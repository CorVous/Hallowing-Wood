using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Components;

// Round 31 wood and grip notes (Cor's VR playtest 12-03), applied in place to the open scene TestForestVRC.unity.
// Idempotent: run it again and it finds what it made and only fixes up fields and sizes. It does not save the scene.
//   Two-way splits, kindling only at a sixteenth: a quarter used to take three 30 degree kindling wedges from the
//       shared pool at once. Now a quarter splits into two eighths (45 degree wedges, a new pool of EighthPool pieces
//       under Woodcutting/Eighths, burn as quarter logs: fuel kind 4) and an eighth into two sixteenths (22.5 degree
//       wedges: the old kindling pool Woodcutting/Kindling, re-meshed and grown to SixteenthPool pieces, fuel kind 3,
//       catch from a match or the lighter). Meshes made here: Assets/Campsite/Wood/wedges.asset (eighth_0..2, sixteenth_0..2).
//   Upright: every pre-placed firewood piece (round, halves, quarters) gets its grain axis (WoodPiece.lengthAxis, in its
//       own space) from the round's mesh; pooled wedges keep local z (their meshes run along z). Axe checks the tilt.
//   Axe: on every Axe in the scene (the CampKit pool copies, the loose ones), the loose box (an old world-space bounding
//       box) becomes a capsule along the handle plus a box round the head, both measured from the axe's own mesh; the
//       pickup holds it in Grip orientation at a child "Grip" on the handle near its end (VRChat Grip rule: the grip's
//       +X faces forward, +Z up, then pitched forward 30 degrees: so +Z runs up the handle to the head, +X toward the edge).
//   Lighter: on every FireLighter, the box becomes one or two boxes fitted to its mesh (the open lid sticks out to one
//       side of the body, so one box round both was mostly air).
// HeldGhost.solid on each axe and lighter is set to its new colliders (they turn into triggers while held).
public static class R9Chop
{
    const string WedgePath = "Assets/Campsite/Wood/wedges.asset";
    const int EighthPool = 40;        // eighths shared by all quarters (2 per quarter: 20 quarters split at once)
    const int SixteenthPool = 80;     // sixteenths (kindling) shared by all eighths (2 per eighth); was 60 kindling
    const float EighthHalf = 22.5f;   // half the wedge angle, degrees
    const float SixteenthHalf = 11.25f;
    const float GripFromEnd = 0.09f;  // m from the butt of the axe handle to the middle of the hand
    const float MinBox = 0.012f;      // m: no collider thinner than this (thin boxes jitter)

    static List<string> log;
    static List<Transform> fuel; static List<int> kind, litterId; static List<WoodPiece> fw; static List<FireTinder> ft;
    static List<VRCPickup> fp; static List<Renderer> fr; static List<Color> fb; static List<float> wet;

    [MenuItem("Campsite/Patches/R9 Chop (two-way splits, upright, axe and lighter fit)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        Wood();
        Axes();
        Lighters();
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        return "[R9Chop] " + string.Join("; ", log);
    }

    static void Proxy(UdonSharpBehaviour b) { UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b); }
    static T Get<T>(GameObject g) where T : Component { var c = g.GetComponent<T>(); return c != null ? c : g.AddComponent<T>(); }
    static Vector3 Mean(IEnumerable<Vector3> vs) { var a = vs.ToArray(); return a.Length == 0 ? Vector3.zero : a.Aggregate(Vector3.zero, (s, v) => s + v) / a.Length; }

    // the vertices of a piece's (largest) mesh in the piece's own space
    static Vector3[] RootVerts(Transform root, System.Func<MeshFilter, bool> keep = null)
    {
        var mfs = root.GetComponentsInChildren<MeshFilter>(true).Where(m => m.sharedMesh != null && (keep == null || keep(m))).ToArray();
        if (mfs.Length == 0) return new Vector3[0];
        var mf = mfs.OrderByDescending(m => m.sharedMesh.vertexCount).First();
        var toRoot = root.worldToLocalMatrix * mf.transform.localToWorldMatrix;
        return mf.sharedMesh.vertices.Select(p => toRoot.MultiplyPoint3x4(p)).ToArray();
    }

    // ================================================================================================ wood
    static void Wood()
    {
        var mgr = Object.FindObjectOfType<FireManager>(true);
        if (mgr == null) { log.Add("WARNING wood: no FireManager, wood skipped"); return; }
        var all = Object.FindObjectsOfType<WoodPiece>(true);
        var quarters = all.Where(w => w.name.StartsWith("log_quarter_")).ToArray();
        var rounds = all.Where(w => w.name.StartsWith("log_round")).ToArray();
        var kind0 = all.FirstOrDefault(w => w.name == "kindling_0");
        if (quarters.Length == 0 || kind0 == null) { log.Add("WARNING wood: no quarters or no kindling_0 (R6Fire's pool), wood skipped"); return; }
        Transform poolT = kind0.transform.parent;
        if (poolT == null) { log.Add("WARNING wood: kindling_0 has no parent, wood skipped"); return; }

        int n0 = mgr.fuel.Length;
        fuel = mgr.fuel.ToList(); kind = mgr.fuelKind.ToList(); fw = mgr.fuelWood.ToList(); ft = mgr.fuelTinder.ToList();
        fp = mgr.fuelPickup.ToList(); fr = mgr.fuelRend.ToList(); fb = mgr.fuelBase.ToList(); wet = mgr.wetStart.ToList();
        litterId = Enumerable.Repeat(-1, n0).ToList();
        if (mgr.fuelLitter != null) for (int i = 0; i < mgr.fuelLitter.Length && i < n0; i++) litterId[i] = mgr.fuelLitter[i];

        // ---- geometry of one set's quarters, in a quarter's own space (as R6Fire: the pieces of a set share the round's
        // frame, origin at one end on the axis)
        var set = quarters[0].transform.parent;
        var q = new Vector3[4][];
        for (int k = 0; k < 4; k++)
        {
            var w = set != null ? set.GetComponentsInChildren<WoodPiece>(true).FirstOrDefault(x => x.name == "log_quarter_" + k) : null;
            q[k] = w != null ? RootVerts(w.transform) : new Vector3[0];
            if (q[k].Length == 0) { log.Add("WARNING wood: can't read log_quarter_" + k + "'s mesh, wood skipped"); return; }
        }
        var round = q.SelectMany(x => x).ToArray();
        Vector3 A = Mean(round).normalized;
        float L = round.Max(p => Vector3.Dot(p, A));
        Vector3 Flat(Vector3 p) => p - A * Vector3.Dot(p, A);
        var radial = round.Select(p => Flat(p).magnitude).OrderBy(x => x).ToArray();
        float R = radial[(int)(radial.Length * 0.9f)];
        Vector3 U = Flat(Mean(q[0])).normalized, V = Vector3.Cross(A, U);
        var frame = Quaternion.LookRotation(A, V);   // local z along the axis, local x toward quarter 0's middle
        var mid = new float[4];
        for (int k = 0; k < 4; k++)
        {
            Vector3 ck = Flat(Mean(q[k]));
            mid[k] = Mathf.Atan2(Vector3.Dot(ck, V), Vector3.Dot(ck, U)) * Mathf.Rad2Deg;
        }

        // ---- wedge meshes
        var eM = new Mesh[3]; var sM = new Mesh[3];
        for (int vi = 0; vi < 3; vi++)
        {
            eM[vi] = MeshAsset(WedgePath, "eighth_" + vi); WedgeMesh(vi, R, L, EighthHalf, 0.04f + 0.02f * vi, 6, 310).To(eM[vi]);
            sM[vi] = MeshAsset(WedgePath, "sixteenth_" + vi); WedgeMesh(vi, R, L, SixteenthHalf, 0.10f + 0.03f * vi, 3, 316).To(sM[vi]);
        }

        // ---- pools: sixteenths (the old kindling pool, grown) first, then eighths that split into them
        var mats = kind0.GetComponentInChildren<MeshRenderer>(true).sharedMaterials;   // R6Fire's Fuel Char bark / end / split
        var qRb = quarters[0].GetComponent<Rigidbody>();
        float qMass = qRb != null ? qRb.mass : 1.4f;
        var ghosts = new List<HeldGhost>();
        Vector3 park = kind0.transform.position;
        int madeS, madeE;
        var six = Pool(poolT, "kindling_", SixteenthPool, sM, mats, kind0, Mathf.Max(0.2f, qMass / 4f), "Kindling", park, mgr, ghosts, out madeS);
        foreach (var p in six)
        {
            p.choppable = false; p.pooled = true; p.lengthAxis = Vector3.forward;
            p.splitInto = new WoodPiece[0]; p.kindling = new WoodPiece[0]; p.restOffset = new Vector3[0]; p.restRotation = new Quaternion[0];
            Proxy(p);
            AddFuel(p.transform, 3, p, p.GetComponentInChildren<MeshRenderer>(true), 0.1f);   // split from inside a log: dry
        }
        Transform eT = poolT.parent != null ? poolT.parent.Find("Eighths") : null;
        if (eT == null) { eT = new GameObject("Eighths").transform; eT.SetParent(poolT.parent, false); }
        var eighths = Pool(eT, "eighth_", EighthPool, eM, mats, quarters[0], Mathf.Max(0.3f, qMass / 2f), null, park + Vector3.forward * 0.4f, mgr, ghosts, out madeE);
        var sixArr = six.ToArray();
        foreach (var p in eighths)
        {
            p.choppable = true; p.pooled = true; p.lengthAxis = Vector3.forward;
            p.splitInto = new WoodPiece[0]; p.kindling = sixArr;
            p.restOffset = new[] { Vector3.zero, Vector3.zero };
            p.restRotation = new[] { Quaternion.Euler(0, 0, -SixteenthHalf), Quaternion.Euler(0, 0, SixteenthHalf) };
            p.splitNormal = Vector3.up;
            Proxy(p);
            AddFuel(p.transform, 4, p, p.GetComponentInChildren<MeshRenderer>(true), 0.1f);   // burns like a quarter log
        }

        // ---- quarters: two eighth poses each, from the eighths' pool
        var eArr = eighths.ToArray();
        int nq = 0;
        foreach (var w in quarters)
        {
            int k = w.name[w.name.Length - 1] - '0';
            if (k < 0 || k > 3) continue;
            w.kindling = eArr;
            w.restOffset = new[] { Vector3.zero, Vector3.zero };
            w.restRotation = new[] { frame * Quaternion.Euler(0, 0, mid[k] - EighthHalf), frame * Quaternion.Euler(0, 0, mid[k] + EighthHalf) };
            Proxy(w); nq++;
        }

        // ---- grain axis of every pre-placed piece: from each round's mesh, carried down through its split poses
        int na = 0; float worst = 0f;
        foreach (var r in rounds)
        {
            Vector3 ax = Mean(RootVerts(r.transform));
            if (ax.magnitude < 0.03f) { log.Add("WARNING " + r.name + ": mesh middle is on its origin, grain axis left as it was"); continue; }
            na += Grain(r, ax.normalized, 0);
        }
        foreach (var w in quarters) worst = Mathf.Max(worst, Vector3.Angle(w.lengthAxis, A));

        // ---- FireManager and the fell-through watchdog
        mgr.fuel = fuel.ToArray(); mgr.fuelKind = kind.ToArray(); mgr.fuelWood = fw.ToArray(); mgr.fuelTinder = ft.ToArray();
        mgr.fuelPickup = fp.ToArray(); mgr.fuelRend = fr.ToArray(); mgr.fuelBase = fb.ToArray(); mgr.wetStart = wet.ToArray();
        mgr.fuelLitter = litterId.ToArray();
        Proxy(mgr);
        var watch = Object.FindObjectsOfType<HeldGhost>(true).FirstOrDefault(h => h.name == "PickupGroundWatch");
        int added = 0;
        if (watch != null)
        {
            var list = (watch.all ?? new HeldGhost[0]).ToList();
            foreach (var hg in ghosts) if (!list.Contains(hg)) { list.Add(hg); added++; }
            watch.all = list.ToArray(); Proxy(watch);
        }
        else log.Add("WARNING no PickupGroundWatch: new pieces not on the watchdog");
        log.Add($"wood: wedge R {R:F3} L {L:F3}; sixteenths {six.Count} ({madeS} new) under {poolT.name}, eighths {eighths.Count} ({madeE} new) under {eT.name}; "
              + $"{nq} quarters split into 2 eighths; grain axis on {na} pre-placed pieces (quarters within {worst:F1} deg of the quarter-mesh axis); "
              + $"fuel {n0} -> {fuel.Count}; watchdog +{added}");
    }

    // a piece and the pieces it splits into (through its restRotation poses) get the grain axis; returns how many
    static int Grain(WoodPiece w, Vector3 axis, int depth)
    {
        if (w == null || depth > 4) return 0;
        w.lengthAxis = axis; Proxy(w);
        int n = 1;
        if (w.splitInto != null)
            for (int i = 0; i < w.splitInto.Length; i++)
            {
                Quaternion r = w.restRotation != null && i < w.restRotation.Length ? w.restRotation[i] : Quaternion.identity;
                n += Grain(w.splitInto[i], Quaternion.Inverse(r) * axis, depth + 1);
            }
        return n;
    }

    // a pool of wedge pickups under `parent`, named prefix + i: the ones already there are fixed up, missing ones made
    // (inactive, not live). Pickup, rigidbody and ground settings follow `tmpl`.
    static List<WoodPiece> Pool(Transform parent, string prefix, int count, Mesh[] meshes, Material[] mats, WoodPiece tmpl, float mass,
                                string label, Vector3 park, FireManager mgr, List<HeldGhost> ghosts, out int made)
    {
        made = 0;
        var pool = new List<WoodPiece>();
        var tPk = tmpl.GetComponent<VRCPickup>(); var tGhost = tmpl.GetComponent<HeldGhost>(); var tRb = tmpl.GetComponent<Rigidbody>();
        for (int i = 0; i < count; i++)
        {
            string nm = prefix + i;
            var t = parent.Find(nm);
            GameObject g;
            bool fresh = t == null;
            if (fresh)
            {
                g = new GameObject(nm); g.transform.SetParent(parent, false); made++;
                g.transform.SetPositionAndRotation(park + new Vector3(0.02f * (i % 10), 0.02f * (i / 10), 0f), Quaternion.Euler(0, 0, 90));
            }
            else g = t.gameObject;
            g.layer = tmpl.gameObject.layer;
            var meshT = g.transform.Find("mesh");
            if (meshT == null) { meshT = new GameObject("mesh").transform; meshT.SetParent(g.transform, false); }
            meshT.gameObject.layer = g.layer;
            meshT.localPosition = Vector3.zero; meshT.localRotation = Quaternion.identity; meshT.localScale = Vector3.one;
            var mf = Get<MeshFilter>(meshT.gameObject);
            mf.sharedMesh = meshes[i % meshes.Length];
            var mr = Get<MeshRenderer>(meshT.gameObject);
            mr.sharedMaterials = mats; mr.shadowCastingMode = ShadowCastingMode.On;
            var col = Get<MeshCollider>(g);
            col.sharedMesh = meshes[i % meshes.Length]; col.convex = true;
            var rb = Get<Rigidbody>(g);
            rb.mass = mass; rb.drag = tRb != null ? tRb.drag : 0.05f; rb.angularDrag = tRb != null ? tRb.angularDrag : 0.3f;
            rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            if (fresh) rb.isKinematic = true;
            var pk = g.GetComponent<VRCPickup>();
            if (pk == null) { pk = g.AddComponent<VRCPickup>(); if (tPk != null) EditorUtility.CopySerialized(tPk, pk); }
            if (label != null) pk.InteractionText = label;
            EditorUtility.SetDirty(pk);
            var wp = g.GetComponent<WoodPiece>();
            if (wp == null) wp = g.AddUdonSharpComponent<WoodPiece>();
            wp.fire = mgr;
            if (fresh) { wp.isLive = false; wp.isSplit = false; }
            Proxy(wp);
            var hg = g.GetComponent<HeldGhost>();
            if (hg == null) hg = g.AddUdonSharpComponent<HeldGhost>();
            hg.solid = new Collider[] { col };
            if (tGhost != null) { hg.terrain = tGhost.terrain; hg.terrainMask = tGhost.terrainMask; hg.groundMask = tGhost.groundMask; }
            Proxy(hg);
            if (fresh) g.SetActive(false);
            pool.Add(wp); ghosts.Add(hg);
        }
        return pool;
    }

    static void AddFuel(Transform t, int k, WoodPiece w, Renderer r, float wetStart)
    {
        int i = fuel.IndexOf(t);
        if (i < 0)
        {
            fuel.Add(t); kind.Add(k); fw.Add(w); ft.Add(null); fp.Add(t.GetComponent<VRCPickup>()); fr.Add(r); fb.Add(Color.white); wet.Add(wetStart); litterId.Add(-1);
            return;
        }
        kind[i] = k; fw[i] = w; fp[i] = t.GetComponent<VRCPickup>(); fr[i] = r;
    }

    // a mesh saved inside an asset: the named one if it is there (cleared), else a new one added
    static Mesh MeshAsset(string path, string name)
    {
        var m = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().FirstOrDefault(x => x.name == name);
        if (m != null) { m.Clear(); return m; }
        m = new Mesh { name = name };
        if (AssetDatabase.LoadMainAssetAtPath(path) == null) AssetDatabase.CreateAsset(m, path);
        else AssetDatabase.AddObjectToAsset(m, path);
        return m;
    }

    // A wedge of the round from near the pith out to the bark, `half` degrees either side of local +x, local z along the
    // length (0..L): R6Fire.KindlingMesh with the angle, the pith edge and the bark steps as parameters.
    // Materials as the firewood: 0 bark (outer arc), 1 end grain (both ends), 2 split wood (the two sides, the pith edge).
    // UVs follow tools/make_wood.py: bark u = angle / pi, v = z / 0.345; split (t, rho / 0.47); ends polar on wood_end.png.
    static MeshB WedgeMesh(int variant, float R, float L, float halfDeg, float f0, int NA, int seed)
    {
        float Half = halfDeg * Mathf.Deg2Rad;
        const float BarkTile = 0.345f, WoodUV = 0.40f, BarkUV = 0.47f, TBark = 0.012f;
        float FB = 1f - TBark / R;
        var rnd = new System.Random(seed + variant);
        float ph = (float)rnd.NextDouble() * 6.28f, tw = (0.015f + 0.01f * variant) * Mathf.Min(1f, halfDeg / 15f);
        const int NZ = 6;
        float[] F = { f0, 0.5f, FB, 1f };
        float RhoUV(float f) => f <= FB ? WoodUV * f / FB : WoodUV + (BarkUV - WoodUV) * (f - FB) / (1 - FB);
        float Side(int s, float t) => s * Half + tw * Mathf.Sin(t * 7.1f + ph + s);   // the split planes wander a little
        float Rad(float a, float t) => R * (1f + 0.03f * Mathf.Sin(3f * a * 12f + ph + t * 4f) + 0.012f * (0.5f - t));
        float Z(float x, float t) => Mathf.Lerp(0.004f + 0.012f * (x / R - 0.5f), L - 0.004f + 0.02f * (x / R - 0.5f), t);
        Vector3 P(float a, float f, float t) { float r = Rad(a, t) * f; float x = Mathf.Cos(a) * r, y = Mathf.Sin(a) * r; return new Vector3(x, y, Z(x, t)); }
        float Ang(int i, float t) => Mathf.Lerp(Side(-1, t), Side(1, t), i / (float)NA);
        var b = new MeshB(3);
        Vector3 centre(float t) => new Vector3(0.6f * R, 0f, Z(0.6f * R, t));
        float rot = variant * 1.9f;
        // bark
        for (int i = 0; i < NA; i++)
            for (int j = 0; j < NZ; j++)
            {
                float t0 = j / (float)NZ, t1 = (j + 1) / (float)NZ;
                float a00 = Ang(i, t0), a10 = Ang(i + 1, t0), a11 = Ang(i + 1, t1), a01 = Ang(i, t1);
                Vector3 p0 = P(a00, 1, t0), p1 = P(a10, 1, t0), p2 = P(a11, 1, t1), p3 = P(a01, 1, t1);
                Vector3 N(float a) => new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                b.Quad(0, p0, p1, p2, p3,
                    new Vector2((a00 + rot) / Mathf.PI, p0.z / BarkTile), new Vector2((a10 + rot) / Mathf.PI, p1.z / BarkTile),
                    new Vector2((a11 + rot) / Mathf.PI, p2.z / BarkTile), new Vector2((a01 + rot) / Mathf.PI, p3.z / BarkTile),
                    (p0 + p2) * 0.5f - centre(0.5f * (t0 + t1)), new[] { N(a00), N(a10), N(a11), N(a01) });
            }
        // the two split sides
        foreach (int s in new[] { -1, 1 })
            for (int k = 0; k < F.Length - 1; k++)
                for (int j = 0; j < NZ; j++)
                {
                    float t0 = j / (float)NZ, t1 = (j + 1) / (float)NZ;
                    Vector3 p0 = P(Side(s, t0), F[k], t0), p1 = P(Side(s, t0), F[k + 1], t0), p2 = P(Side(s, t1), F[k + 1], t1), p3 = P(Side(s, t1), F[k], t1);
                    b.Quad(2, p0, p1, p2, p3,
                        new Vector2(t0, RhoUV(F[k]) / BarkUV), new Vector2(t0, RhoUV(F[k + 1]) / BarkUV), new Vector2(t1, RhoUV(F[k + 1]) / BarkUV), new Vector2(t1, RhoUV(F[k]) / BarkUV),
                        (p0 + p2) * 0.5f - centre(0.5f * (t0 + t1)));
                }
        // the broken pith edge (split wood)
        for (int j = 0; j < NZ; j++)
        {
            float t0 = j / (float)NZ, t1 = (j + 1) / (float)NZ;
            Vector3 p0 = P(Side(-1, t0), f0, t0), p1 = P(Side(1, t0), f0, t0), p2 = P(Side(1, t1), f0, t1), p3 = P(Side(-1, t1), f0, t1);
            float v0 = RhoUV(f0) / BarkUV;
            b.Quad(2, p0, p1, p2, p3, new Vector2(t0, v0 - 0.02f), new Vector2(t0, v0 + 0.02f), new Vector2(t1, v0 + 0.02f), new Vector2(t1, v0 - 0.02f),
                (p0 + p2) * 0.5f - centre(0.5f * (t0 + t1)));
        }
        // the two ends: a fan round the cross-section's outline, end grain mapped polar
        foreach (float t in new[] { 0f, 1f })
        {
            var ring = new List<(float a, float f)>();
            ring.Add((Side(-1, t), f0));
            for (int k = 1; k < F.Length; k++) ring.Add((Side(-1, t), F[k]));
            for (int i = 1; i < NA; i++) ring.Add((Ang(i, t), 1f));
            for (int k = F.Length - 1; k >= 0; k--) ring.Add((Side(1, t), F[k]));
            float ac = 0.5f * (Side(-1, t) + Side(1, t)), fc = 0.5f * (f0 + 1f);
            Vector3 pc = P(ac, fc, t);
            Vector2 Euv(float a, float f) => new Vector2(0.5f + RhoUV(f) * Mathf.Cos(a + rot), 0.5f + RhoUV(f) * Mathf.Sin(a + rot) * (t == 0f ? -1f : 1f));
            Vector3 outward = new Vector3(0, 0, t == 0f ? -1f : 1f);
            for (int i = 0; i < ring.Count; i++)
            {
                var r0 = ring[i]; var r1 = ring[(i + 1) % ring.Count];
                b.Tri(1, pc, P(r0.a, r0.f, t), P(r1.a, r1.f, t), Euv(ac, fc), Euv(r0.a, r0.f), Euv(r1.a, r1.f), outward);
            }
        }
        return b;
    }

    // quads and fans with the winding picked from an outward hint (Unity: the front face is clockwise); as R6Fire's
    class MeshB
    {
        public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
        public readonly List<Vector2> uv = new List<Vector2>();
        public readonly List<int>[] sub;
        public MeshB(int subs) { sub = new List<int>[subs]; for (int i = 0; i < subs; i++) sub[i] = new List<int>(); }
        int V(Vector3 p, Vector3 nr, Vector2 t) { v.Add(p); n.Add(nr); uv.Add(t); return v.Count - 1; }
        public void Tri(int s, Vector3 a, Vector3 b, Vector3 c, Vector2 ta, Vector2 tb, Vector2 tc, Vector3 outward, Vector3[] nrm = null)
        {
            var f = Vector3.Cross(b - a, c - a);
            if (Vector3.Dot(f, outward) < 0) { var x = b; b = c; c = x; var y = tb; tb = tc; tc = y; if (nrm != null) { var z = nrm[1]; nrm[1] = nrm[2]; nrm[2] = z; } f = -f; }
            var fn = f.normalized;
            sub[s].Add(V(a, nrm != null ? nrm[0] : fn, ta)); sub[s].Add(V(b, nrm != null ? nrm[1] : fn, tb)); sub[s].Add(V(c, nrm != null ? nrm[2] : fn, tc));
        }
        public void Quad(int s, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ta, Vector2 tb, Vector2 tc, Vector2 td, Vector3 outward, Vector3[] nrm = null)
        {
            Tri(s, a, b, c, ta, tb, tc, outward, nrm != null ? new[] { nrm[0], nrm[1], nrm[2] } : null);
            Tri(s, a, c, d, ta, tc, td, outward, nrm != null ? new[] { nrm[0], nrm[2], nrm[3] } : null);
        }
        public void To(Mesh m)
        {
            m.Clear();
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv);
            m.subMeshCount = sub.Length;
            for (int i = 0; i < sub.Length; i++) m.SetTriangles(sub[i], i);
            m.RecalculateTangents(); m.RecalculateBounds();
            EditorUtility.SetDirty(m);
        }
    }

    // ================================================================================================ axe
    // Measured in the axe's own space from its largest mesh (LOD0): the long axis, the head end (the end whose vertices
    // spread widest across it), the handle's centre line and thickness (the butt-side 60%), and where the head starts
    // (the first vertex, from the butt, more than 2.5 handle radii off the centre line, past a third of the length).
    static void Axes()
    {
        var axes = Object.FindObjectsOfType<Axe>(true);
        int done = 0; string first = null;
        foreach (var axe in axes)
        {
            var root = axe.transform;
            var vs = RootVerts(root, m => (axe.blade == null || !m.transform.IsChildOf(axe.blade)));
            if (vs.Length < 8) { log.Add("WARNING axe " + root.name + ": no mesh, skipped"); continue; }
            var b = new Bounds(vs[0], Vector3.zero); foreach (var v in vs) b.Encapsulate(v);
            var ext = b.extents;
            int ax = ext.x >= ext.y && ext.x >= ext.z ? 0 : (ext.y >= ext.z ? 1 : 2);
            int o1 = (ax + 1) % 3, o2 = (ax + 2) % 3;
            float lo = b.min[ax], hi = b.max[ax], len = hi - lo;
            float Spread(IEnumerable<Vector3> e)
            {
                var a = e.ToArray(); if (a.Length == 0) return 0f;
                float m1 = a.Min(v => v[o1]), M1 = a.Max(v => v[o1]), m2 = a.Min(v => v[o2]), M2 = a.Max(v => v[o2]);
                return new Vector2(M1 - m1, M2 - m2).magnitude;
            }
            bool headHigh = Spread(vs.Where(v => v[ax] > hi - len * 0.2f)) >= Spread(vs.Where(v => v[ax] < lo + len * 0.2f));
            float T(Vector3 v) => headHigh ? v[ax] - lo : hi - v[ax];   // distance from the butt
            var handle = vs.Where(v => T(v) < len * 0.6f).ToArray();
            float Med(IEnumerable<float> xs) { var s = xs.OrderBy(x => x).ToArray(); return s[s.Length / 2]; }
            float c1 = Med(handle.Select(v => v[o1])), c2 = Med(handle.Select(v => v[o2]));
            float Off(Vector3 v) => new Vector2(v[o1] - c1, v[o2] - c2).magnitude;
            var offs = handle.Select(Off).OrderBy(x => x).ToArray();
            float rad = Mathf.Clamp(offs[(int)(offs.Length * 0.9f)], 0.012f, 0.035f);
            var far = vs.Where(v => T(v) > len * 0.33f && Off(v) > rad * 2.5f).ToArray();
            float headStart = far.Length > 0 ? far.Min(T) : len * 0.75f;
            var head = vs.Where(v => T(v) >= headStart - 0.005f).ToArray();
            var hb = new Bounds(head[0], Vector3.zero); foreach (var v in head) hb.Encapsulate(v);

            Vector3 OnLine(float t) { var p = Vector3.zero; p[ax] = headHigh ? lo + t : hi - t; p[o1] = c1; p[o2] = c2; return p; }
            Vector3 up = Vector3.zero; up[ax] = headHigh ? 1f : -1f;

            // colliders: the handle capsule and the head box, both on the axe's root (the pickup's own object)
            var boxes = root.GetComponents<BoxCollider>();
            var box = boxes.Length > 0 ? boxes[0] : root.gameObject.AddComponent<BoxCollider>();
            for (int i = 1; i < boxes.Length; i++) Object.DestroyImmediate(boxes[i]);
            box.isTrigger = false;
            box.center = hb.center;
            box.size = new Vector3(Mathf.Max(hb.size.x, MinBox), Mathf.Max(hb.size.y, MinBox), Mathf.Max(hb.size.z, MinBox));
            var cap = Get<CapsuleCollider>(root.gameObject);
            cap.isTrigger = false;
            cap.direction = ax;
            cap.radius = rad;
            float capEnd = Mathf.Min(headStart + rad, len);   // into the head a little, so there is no gap
            cap.height = Mathf.Max(capEnd, 2f * rad);
            cap.center = OnLine(capEnd * 0.5f);
            EditorUtility.SetDirty(box); EditorUtility.SetDirty(cap);

            // the grip: on the handle near the butt; +Z up the handle to the head, +X toward the cutting edge
            Vector3 edge = axe.blade != null ? root.InverseTransformPoint(axe.blade.position) : hb.center;
            Vector3 e = edge - OnLine(T(edge)); e[ax] = 0f;
            if (e.sqrMagnitude < 1e-6f) { e = Vector3.zero; e[o1] = 1f; }
            e.Normalize();
            var grip = root.Find("Grip");
            if (grip == null) { grip = new GameObject("Grip").transform; grip.SetParent(root, false); }
            grip.gameObject.layer = root.gameObject.layer;
            grip.localPosition = OnLine(Mathf.Min(GripFromEnd, len * 0.2f));
            grip.localRotation = Quaternion.LookRotation(up, Vector3.Cross(up, e));
            grip.localScale = Vector3.one;
            var pk = root.GetComponent<VRCPickup>();
            if (pk != null)
            {
                pk.orientation = VRC.SDKBase.VRC_Pickup.PickupOrientation.Grip;
                pk.ExactGrip = grip;
                EditorUtility.SetDirty(pk);
            }
            else log.Add("WARNING axe " + root.name + ": no VRCPickup");

            var hg = root.GetComponent<HeldGhost>();
            if (hg != null) { hg.solid = new Collider[] { cap, box }; Proxy(hg); }
            done++;
            if (first == null)
                first = $"length {len:F3} along {"xyz"[ax]}, head from {headStart:F3} (box {hb.size.x:F3}x{hb.size.y:F3}x{hb.size.z:F3}), handle radius {rad:F3}, grip {GripFromEnd:F2} from the butt";
        }
        log.Add($"axes: {done} of {axes.Length} fitted" + (first != null ? " (" + first + ")" : ""));
    }

    // ================================================================================================ lighter
    // One or two boxes from its mesh (not the flame): the best cut across the long axis, if two boxes hold it in under
    // 85% of one box's volume (the open lid beside the body), else one tight box.
    static void Lighters()
    {
        var ls = Object.FindObjectsOfType<FireLighter>(true);
        int done = 0, two = 0;
        foreach (var l in ls)
        {
            var root = l.transform;
            var vs = root.GetComponentsInChildren<MeshFilter>(true)
                .Where(m => m.sharedMesh != null && (l.flame == null || !m.transform.IsChildOf(l.flame.transform)) && !m.name.ToLower().Contains("flame"))
                .SelectMany(m => { var toRoot = root.worldToLocalMatrix * m.transform.localToWorldMatrix; return m.sharedMesh.vertices.Select(p => toRoot.MultiplyPoint3x4(p)); })
                .ToArray();
            if (vs.Length < 8) { log.Add("WARNING lighter " + root.name + ": no mesh, skipped"); continue; }
            var all = BoundsOf(vs);
            int ax = all.extents.x >= all.extents.y && all.extents.x >= all.extents.z ? 0 : (all.extents.y >= all.extents.z ? 1 : 2);
            float lo = all.min[ax], hi = all.max[ax];
            float bestV = Vol(all) * 0.85f; Bounds bA = all, bB = all; bool split = false;
            for (int s = 1; s < 40; s++)
            {
                float cut = Mathf.Lerp(lo, hi, 0.1f + 0.8f * s / 40f);
                var a = vs.Where(v => v[ax] < cut).ToArray(); var c = vs.Where(v => v[ax] >= cut).ToArray();
                if (a.Length < 4 || c.Length < 4) continue;
                var ba = BoundsOf(a); var bc = BoundsOf(c);
                // both boxes reach the cut, so nothing between them is left out
                var mx = ba.max; mx[ax] = cut; ba.max = mx;
                var mn = bc.min; mn[ax] = cut; bc.min = mn;
                float vol = Vol(ba) + Vol(bc);
                if (vol < bestV) { bestV = vol; bA = ba; bB = bc; split = true; }
            }
            var want = split ? new[] { bA, bB } : new[] { all };
            var boxes = root.GetComponents<BoxCollider>().ToList();
            while (boxes.Count < want.Length) boxes.Add(root.gameObject.AddComponent<BoxCollider>());
            while (boxes.Count > want.Length) { Object.DestroyImmediate(boxes[boxes.Count - 1]); boxes.RemoveAt(boxes.Count - 1); }
            for (int i = 0; i < want.Length; i++)
            {
                boxes[i].isTrigger = false;
                boxes[i].center = want[i].center;
                var sz = want[i].size;
                boxes[i].size = new Vector3(Mathf.Max(sz.x, MinBox), Mathf.Max(sz.y, MinBox), Mathf.Max(sz.z, MinBox));
                EditorUtility.SetDirty(boxes[i]);
            }
            var hg = root.GetComponent<HeldGhost>();
            if (hg != null) { hg.solid = boxes.Cast<Collider>().ToArray(); Proxy(hg); }
            done++; if (split) two++;
        }
        log.Add($"lighters: {done} of {ls.Length} fitted ({two} with two boxes: body and open lid)");
    }

    static Bounds BoundsOf(Vector3[] vs) { var b = new Bounds(vs[0], Vector3.zero); foreach (var v in vs) b.Encapsulate(v); return b; }
    static float Vol(Bounds b) { var s = b.size; return Mathf.Max(s.x, MinBox) * Mathf.Max(s.y, MinBox) * Mathf.Max(s.z, MinBox); }
}
