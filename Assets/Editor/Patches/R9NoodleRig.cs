using System.Collections.Generic;
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Dynamics.PhysBone.Components;
using Object = UnityEngine.Object;

// r34 #1 (Cor 12-04 VR test: "The pool noodle does not act like I would expect it to. Can you give it a bunch of bones
// so that the phys bones work on it, and weight paint it so that it's floppy?").
// Why it was stiff: R6World skinned the noodle to 9 bones, but the mesh (CampsitePlaceholders.NoodleMesh) has vertices
// only at its two cut ends; the 1.5 m wall is one long quad strip. The middle bones had no vertices to move, so however
// the PhysBone bent, the noodle drew as a straight rod between its two ends. Its PhysBone also had gravityFalloff 0.7,
// so held level (its rest orientation) it hardly drooped.
// Now, on every pool noodle (the 20 in Woodshed/Supply/CampKit/PoolNoodles and Placeholders/PH_pool_noodle; found as
// every CampFloat with keep 1 that has a "noodle" child):
//  - one mesh, Assets/Campsite/Props/Noodle/noodle_rig.asset: the same fluted profile, hole, UVs and caps as ph_noodle,
//    cut into 24 rings along its 1.5 m, skinned to 11 bone places (every 15 cm) with smooth quadratic B-spline weights
//    (up to 3 bones a vertex, Bone4 skinning). Same material as before.
//  - four rigs under "noodle", each a SkinnedMeshRenderer on that mesh with its own 11-bone chain and VRCPhysBone:
//    rig_rest (not held: rooted in the middle, barely sags lying on the ground or the water), rig_mid (held near the
//    middle: rooted in the middle, both ends droop and swing), rig_left / rig_right (held near an end: rooted at that
//    end so the rest hangs from the hand). NoodleRig (U#, on the root) switches them; only rig_rest starts active.
//  - grabbing is unchanged: the root's one capsule (rest pose), the VRCPickup, VRCObjectSync, HeldGhost and CampFloat
//    stay as they are, so floating works as before. The old renderer and "noodle_bones" go.
// Idempotent: the rigs are rebuilt each run (FloatTint's renderer list then needs R9FloatColours again). Does not save.
public static class R9NoodleRig
{
    const string MeshPath = "Assets/Campsite/Props/Noodle/noodle_rig.asset";
    const string NoodleMatPath = "Assets/Campsite/Generated/ph_noodle.mat";
    // the profile, as CampsitePlaceholders.NoodleMesh
    const float Len = 1.5f, R = 0.0325f, Flute = 0.0028f, Hole = 0.011f;
    const int Flutes = 10, Seg = 120, HoleSeg = 24;
    public const int Rings = 24;     // segments along the length
    public const int Bones = 11;     // bone places, every Len / (Bones - 1)
    static float Rad(float a) => R - Flute * 0.5f * (1 - Mathf.Cos(Flutes * a));
    static float BoneX(int i) => -Len / 2 + Len * i / (Bones - 1);

    // PhysBone settings per rig: pull, spring, stiffness, gravity, gravityFalloff
    public static readonly (string name, float pull, float spring, float stiff, float grav, float fall)[] Rigs = {
        ("rig_rest",  0.30f, 0.35f, 0.20f, 0.15f, 0.80f),
        ("rig_mid",   0.20f, 0.45f, 0.10f, 0.40f, 0.20f),
        ("rig_left",  0.18f, 0.45f, 0.10f, 0.35f, 0.10f),
        ("rig_right", 0.18f, 0.45f, 0.10f, 0.35f, 0.10f) };

    [MenuItem("Campsite/Patches/R9NoodleRig (floppy pool noodles)")]
    static void Menu() => Debug.Log(Apply());

    public static string Apply()
    {
        var log = new List<string>();
        var mesh = BuildMesh();
        log.Add($"mesh {MeshPath}: {mesh.vertexCount} verts, {mesh.triangles.Length / 3} tris, {Rings} rings, {Bones} bones every {Len / (Bones - 1):F2} m");
        var defMat = AssetDatabase.LoadAssetAtPath<Material>(NoodleMatPath);

        int done = 0;
        foreach (var cf in Object.FindObjectsOfType<CampFloat>(true).OrderBy(f => Path(f.transform)))
        {
            if (cf.keep != 1) continue;
            var root = cf.gameObject;
            var ng = root.transform.Find("noodle");
            if (ng == null) { log.Add("WARNING " + Path(root.transform) + ": no noodle child, skipped"); continue; }
            if (Mathf.Abs(ng.localScale.x - 1f) > 0.01f || Mathf.Abs(ng.localScale.y - 1f) > 0.01f) log.Add("WARNING " + Path(ng) + " is scaled " + ng.localScale);

            // what it wore: the material and lighting of the old renderer (or of an earlier run's rig)
            Renderer old = ng.GetComponent<Renderer>();
            if (old == null) old = ng.GetComponentsInChildren<Renderer>(true).FirstOrDefault();
            var mat = old != null && old.sharedMaterial != null ? old.sharedMaterial : defMat;
            var probes = old != null ? old.lightProbeUsage : LightProbeUsage.BlendProbes;
            var shadows = old != null ? old.shadowCastingMode : ShadowCastingMode.On;
            var anchor = old != null ? old.probeAnchor : null;

            // out with the old: renderer, filter, the R6World bones (its PhysBone with them), earlier rigs
            foreach (var c in ng.GetComponents<Renderer>()) Object.DestroyImmediate(c);
            var mf = ng.GetComponent<MeshFilter>(); if (mf != null) Object.DestroyImmediate(mf);
            foreach (Transform ch in ng.Cast<Transform>().ToList())
                if (ch.name == "noodle_bones" || ch.name.StartsWith("rig_")) Object.DestroyImmediate(ch.gameObject);

            var rigs = new GameObject[Rigs.Length];
            for (int r = 0; r < Rigs.Length; r++)
            {
                var spec = Rigs[r];
                var rg = new GameObject(spec.name); rg.layer = root.layer;
                rg.transform.SetParent(ng, false);
                var bones = new Transform[Bones];
                Transform B(int i, Transform parent)
                {
                    var t = new GameObject("b" + i.ToString("00")).transform; t.gameObject.layer = root.layer;
                    t.SetParent(parent, false);
                    float px = parent == rg.transform ? 0f : BoneX(System.Array.IndexOf(bones, parent));
                    t.localPosition = new Vector3(BoneX(i) - px, 0f, 0f);
                    bones[i] = t; return t;
                }
                Transform boneRoot;
                if (r <= 1)
                {
                    // rooted in the middle: b05, with chains out to b00 and to b10
                    int mid = (Bones - 1) / 2;
                    boneRoot = B(mid, rg.transform);
                    var p = boneRoot; for (int i = mid - 1; i >= 0; i--) p = B(i, p);
                    p = boneRoot; for (int i = mid + 1; i < Bones; i++) p = B(i, p);
                }
                else if (r == 2) { boneRoot = B(0, rg.transform); var p = boneRoot; for (int i = 1; i < Bones; i++) p = B(i, p); }
                else { boneRoot = B(Bones - 1, rg.transform); var p = boneRoot; for (int i = Bones - 2; i >= 0; i--) p = B(i, p); }

                var smr = rg.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh; smr.sharedMaterials = new[] { mat }; smr.bones = bones; smr.rootBone = boneRoot;
                smr.quality = SkinQuality.Bone4; smr.updateWhenOffscreen = false; smr.skinnedMotionVectors = false;
                float reach = r <= 1 ? Len * 0.5f : Len;   // how far the noodle can swing from its root bone
                smr.localBounds = new Bounds(Vector3.zero, Vector3.one * (2f * reach + 0.2f));
                smr.lightProbeUsage = probes; smr.probeAnchor = anchor; smr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                smr.shadowCastingMode = shadows;

                var pb = rg.AddComponent<VRCPhysBone>();
                var so = new SerializedObject(pb);
                void F(string n, float v) { var sp = so.FindProperty(n); if (sp != null) sp.floatValue = v; else log.Add("note: VRCPhysBone has no " + n); }
                void E(string n, int v)
                {
                    var sp = so.FindProperty(n); if (sp == null) { log.Add("note: VRCPhysBone has no " + n); return; }
                    if (sp.propertyType == SerializedPropertyType.Enum) sp.enumValueIndex = v;
                    else if (sp.propertyType == SerializedPropertyType.Boolean) sp.boolValue = v != 0;
                    else sp.intValue = v;
                }
                so.FindProperty("rootTransform").objectReferenceValue = boneRoot;
                E("integrationType", 0);                     // Simplified
                E("multiChildType", 0);                      // Ignore: in the middle rigs, b05 stays with the pickup, both chains swing
                F("pull", spec.pull); F("spring", spec.spring); F("stiffness", spec.stiff);
                F("gravity", spec.grav); F("gravityFalloff", spec.fall);
                F("immobile", 0f);                           // carried, it lags and swings
                F("radius", 0.035f);
                E("allowCollision", 0); E("allowGrabbing", 0); E("allowPosing", 0);   // the pickup is the grab, not the bones
                so.ApplyModifiedPropertiesWithoutUndo();

                rg.SetActive(r == 0);
                rigs[r] = rg;
            }

            var nr = root.GetComponent<NoodleRig>();
            bool added = nr == null;
            if (added) nr = root.AddUdonSharpComponent<NoodleRig>();
            nr.rigRest = rigs[0]; nr.rigMid = rigs[1]; nr.rigLeft = rigs[2]; nr.rigRight = rigs[3];
            nr.body = ng; nr.halfLen = Len / 2; nr.endZone = 0.3f;
            UdonSharpEditorUtility.CopyProxyToUdon(nr); EditorUtility.SetDirty(nr);
            EditorUtility.SetDirty(root);
            done++;
            if (done <= 2 || !root.name.StartsWith("pool_noodle")) log.Add($"{Path(root.transform)}: 4 rigs, material {mat?.name}, NoodleRig {(added ? "added" : "re-wired")}");
        }
        log.Add($"{done} pool noodles rigged");
        if (done > 0) EditorSceneManager.MarkSceneDirty(SceneManagerActive());
        return "[R9NoodleRig] " + string.Join("\n  ", log);
    }

    static UnityEngine.SceneManagement.Scene SceneManagerActive() => UnityEngine.SceneManagement.SceneManager.GetActiveScene();

    static string Path(Transform t) { var s = t.name; while (t.parent != null) { t = t.parent; s = t.name + "/" + s; } return s; }

    // ---- the mesh: ph_noodle's profile in Rings segments along x, skinned to the Bones places -----------------------------
    static Mesh BuildMesh()
    {
        var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
        float hx = Len / 2;
        Vector3 P(float a, float r, float x) => new Vector3(x, Mathf.Sin(a) * r, Mathf.Cos(a) * r);
        // a wall: count+1 points round the profile, Rings+1 rings along x
        void Wall(int count, System.Func<int, (Vector3 p0, Vector3 nrm, float u)> at, bool flip)
        {
            int b = v.Count;
            for (int i = 0; i <= count; i++)
            {
                var (p0, nrm, u) = at(i);
                for (int j = 0; j <= Rings; j++)
                {
                    float x = -hx + Len * j / Rings;
                    v.Add(new Vector3(x, p0.y, p0.z)); n.Add(nrm); uv.Add(new Vector2(u, Len * j / Rings));
                }
            }
            int stride = Rings + 1;
            for (int i = 0; i < count; i++)
                for (int j = 0; j < Rings; j++)
                {
                    int k = b + i * stride + j;            // (i, j); along x: k+1; round: k+stride
                    int a0 = k, a1 = k + 1, c0 = k + stride, c1 = k + stride + 1;
                    // as NoodleMesh with its (i,-hx)=k, (i,+hx)=k+1, (i+1,-hx)=k+2, (i+1,+hx)=k+3
                    if (flip) tri.AddRange(new[] { a0, c0, a1, a1, c0, c1 });
                    else tri.AddRange(new[] { a0, a1, c0, a1, c1, c0 });
                }
        }
        var arc = new float[Seg + 1];
        for (int i = 1; i <= Seg; i++) { float a0 = (i - 1) * Mathf.PI * 2 / Seg, a1 = i * Mathf.PI * 2 / Seg; arc[i] = arc[i - 1] + (P(a1, Rad(a1), 0) - P(a0, Rad(a0), 0)).magnitude; }
        Wall(Seg, i =>
        {
            float a = i * Mathf.PI * 2 / Seg, e = 0.001f;
            var p0 = P(a, Rad(a), 0); var tg = P(a + e, Rad(a + e), 0) - P(a - e, Rad(a - e), 0);
            var nrm = Vector3.Cross(Vector3.right, tg).normalized; if (Vector3.Dot(nrm, p0) < 0) nrm = -nrm;
            return (p0, nrm, arc[i]);
        }, false);
        Wall(HoleSeg, i => { float a = i * Mathf.PI * 2 / HoleSeg; var p0 = P(a, Hole, 0); return (p0, -p0.normalized, a * Hole); }, true);
        foreach (float sx in new[] { -1f, 1f })
        {
            int b = v.Count;
            for (int i = 0; i <= Seg; i++)
            {
                float a = i * Mathf.PI * 2 / Seg; var po = P(a, Rad(a), sx * hx); var pi = P(a, Hole, sx * hx);
                v.Add(po); n.Add(Vector3.right * sx); uv.Add(new Vector2(po.y, po.z));
                v.Add(pi); n.Add(Vector3.right * sx); uv.Add(new Vector2(pi.y, pi.z));
            }
            for (int i = 0; i < Seg; i++)
            {
                int k = b + i * 2;
                if (sx > 0) tri.AddRange(new[] { k, k + 1, k + 2, k + 1, k + 3, k + 2 });
                else tri.AddRange(new[] { k, k + 2, k + 1, k + 1, k + 2, k + 3 });
            }
        }

        // weights: a uniform quadratic B-spline over the bone places (smooth bends, no kink at a bone), clamped at the ends
        var bw = new BoneWeight[v.Count];
        for (int i = 0; i < v.Count; i++)
        {
            float f = Mathf.Clamp((v[i].x + hx) / Len * (Bones - 1), 0f, Bones - 1);
            float s = f + 0.5f; int c = Mathf.FloorToInt(s); float u = s - c;
            var w = new Dictionary<int, float>();
            void Add(int bi, float wt) { bi = Mathf.Clamp(bi, 0, Bones - 1); w[bi] = (w.TryGetValue(bi, out var o) ? o : 0f) + wt; }
            Add(c - 1, 0.5f * (1 - u) * (1 - u)); Add(c, 0.5f + u * (1 - u)); Add(c + 1, 0.5f * u * u);
            var top = w.Where(kv => kv.Value > 1e-4f).OrderByDescending(kv => kv.Value).Take(4).ToList();
            float sum = top.Sum(kv => kv.Value);
            var b = new BoneWeight();
            for (int k = 0; k < top.Count; k++)
            {
                int bi = top[k].Key; float wt = top[k].Value / sum;
                if (k == 0) { b.boneIndex0 = bi; b.weight0 = wt; }
                else if (k == 1) { b.boneIndex1 = bi; b.weight1 = wt; }
                else if (k == 2) { b.boneIndex2 = bi; b.weight2 = wt; }
                else { b.boneIndex3 = bi; b.weight3 = wt; }
            }
            bw[i] = b;
        }
        // every bone sits on the noodle's axis, unrotated: its bind pose is just the move back to the rig's origin
        var bind = new Matrix4x4[Bones];
        for (int i = 0; i < Bones; i++) bind[i] = Matrix4x4.Translate(new Vector3(-BoneX(i), 0f, 0f));

        var m = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        if (m == null)
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(MeshPath));
            m = new Mesh(); AssetDatabase.CreateAsset(m, MeshPath);
        }
        m.Clear(); m.name = "noodle_rig";
        m.indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(tri, 0);
        m.boneWeights = bw; m.bindposes = bind;
        m.RecalculateTangents(); m.RecalculateBounds();
        EditorUtility.SetDirty(m);
        AssetDatabase.SaveAssetIfDirty(m);
        return m;
    }
}
