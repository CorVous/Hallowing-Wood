using System.Collections.Generic;
using System.IO;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Components;

// Round 6 cart + bucket notes (Cor 12-03), edited in place on the open scene (Assets/Campsite/TestForestVRC.unity).
// Runs AFTER R6World (its #7 turns Placeholders/PH_wagon into Quaternius' Prop_Wagon, "wagon_model").
// Idempotent: a second run finds everything done and only re-wires. Does not save the scene.
//  A "use the wooden hand cart and add a seat to it, make it so that someone can grab the handle to roll it around"
//    - the wagon's one mesh is split into body + two wheels (Assets/Campsite/Props/Wagon/cart_parts.asset), wheels pivot
//      on their hubs so they can turn;
//    - PH_wagon becomes the cart's root: origin on the axle's middle, +Z toward the handle; rescaled to rideable size
//      (Scale: 2.5 m long, wheels 0.68 m across, seat 0.55 m up) and set on the ground at CartAt, handle toward the camp;
//    - a kinematic Rigidbody and a low box collider (under the seat) on it; a cushion seat with a VRCStation
//      (CampCartSeat: Interact to sit, the station rides with the cart);
//    - the handle: Placeholders/PH_wagon_handle, a pickup with only a trigger collider on the crossbar, carrying CampCart
//      (it tows the cart, see CampCart.cs).
//  B "make the bucket water and dirt look better" (every FireBucket):
//    - water: the flat disc (cf_disc) with Campsite/Bucket Water (cf_bucket_water.mat), wider than the bucket and clipped
//      to its inside by the shader, kept level and sloshing by FireBucket;
//    - dirt: a lumpy soil mound (cf_soil_mound.asset) with Poly Haven farm_soil (cf_bucket_dirt.mat, Prop Fade + normal);
//    - pouring: the water stream (pour: stretched drops, cf_p_water.mat) and a new soil-crumb stream (pour_dirt:
//      cf_p_soil.mat, soil_crumbs.png 2x2 sheet); the shovel's clump (cf_dirt) and the dig puff (cf_p_dirt) get the
//      same soil.
public static class R6Cart
{
    const string WagonDir = "Assets/Campsite/Props/Wagon/";
    const string PartsPath = WagonDir + "cart_parts.asset";
    const string Gen = "Assets/CampfireTent/Generated/";
    const string Tex = "Assets/CampfireTent/Textures/";
    const int PickupLayer = 13;

    // the model, in its own units (Prop_Wagon.fbx at scale 1): the wheels' radius, and points relative to the axle's
    // middle as (0, up, forward toward the handle)
    const float ModelWheelR = 0.552f;
    static readonly Vector3 GripM = new Vector3(0f, -0.295f, 2.19f);   // the crossbar between the shafts
    static readonly Vector3 TipM = new Vector3(0f, -0.534f, 3.22f);    // the shafts' ends (on the ground at rest)
    const float BodyHalfW = 0.79f, BodyBack = -0.80f, BodyFront = 1.85f, BodyLow = -0.40f, BodyTop = 0.20f;   // the box under the seat
    static readonly Vector3 SeatM = new Vector3(0f, 0.20f, -0.15f);    // the cushion's middle
    static readonly Vector3 CushionM = new Vector3(1.2f, 0.26f, 0.62f);
    const float CrossbarHalf = 0.62f;

    public static float Scale = 0.62f;                               // metres per model unit
    public static Vector3 CartAt = new Vector3(-88.9f, 0f, 0.4f);   // the axle's middle (x, z); first run only
    public static float CartYaw = 180f;                              // handle toward -Z, the camp

    static readonly LayerMask GroundMask = 1 | (1 << 11) | (1 << 23);
    static readonly List<string> log = new List<string>();

    public static string Apply()
    {
        log.Clear();
        var scene = EditorSceneManager.GetActiveScene();
        Cart();
        Bucket();
        EditorSceneManager.MarkSceneDirty(scene);
        string s = "[R6Cart] " + string.Join("; ", log);
        Debug.Log(s);
        return s;
    }

    [MenuItem("Campsite/Patches/R6Cart (hand cart, bucket looks)")]
    static void Menu() { Apply(); }

    // ---- helpers ------------------------------------------------------------------------------------------------------
    static GameObject FindPath(string path)
    {
        var parts = path.Split('/');
        var scene = EditorSceneManager.GetActiveScene();
        foreach (var r in scene.GetRootGameObjects())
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
        if (t == null) { t = new GameObject(name).transform; t.SetParent(parent, false); t.gameObject.layer = parent.gameObject.layer; }
        return t;
    }

    static T Need<T>(GameObject g) where T : Component { var c = g.GetComponent<T>(); return c != null ? c : g.AddComponent<T>(); }

    static void NormalMap(string path)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti != null && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); }
    }

    static Material MatAsset(string path, string shader)
    {
        var sh = Shader.Find(shader);
        if (sh == null) { log.Add($"WARNING: shader {shader} not found, {path} uses Prop Fade"); sh = Shader.Find("Campsite/Prop Fade"); }
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        if (sh != null && m.shader != sh) m.shader = sh;
        return m;
    }

    static void PropFade(Material m, Texture2D alb, Texture2D nrm, Color tint, float smooth, float bump)
    {
        m.shader = Shader.Find("Campsite/Prop Fade");
        m.SetTexture("_MainTex", alb); m.color = tint;
        if (nrm != null) { m.SetTexture("_BumpMap", nrm); m.SetFloat("_BumpScale", bump); m.EnableKeyword("_NORMALMAP"); }
        m.SetFloat("_Glossiness", smooth); m.SetFloat("_Metallic", 0f);
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
    }

    // a mesh asset by name inside a multi-mesh asset file (made on first use), cleared for refilling
    static Mesh MeshIn(string path, string name)
    {
        var m = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().FirstOrDefault(x => x.name == name);
        if (m != null) { m.Clear(); return m; }
        m = new Mesh { name = name };
        if (AssetDatabase.LoadMainAssetAtPath(path) == null) AssetDatabase.CreateAsset(m, path);
        else AssetDatabase.AddObjectToAsset(m, path);
        return m;
    }

    // the highest upward-facing surface under (x, z), not one of `own`; NaN when none
    static float Ground(Vector3 p, Collider[] own)
    {
        var hs = Physics.RaycastAll(new Vector3(p.x, p.y + 30f, p.z), Vector3.down, 80f, GroundMask, QueryTriggerInteraction.Ignore);
        float best = float.NaN;
        foreach (var h in hs)
        {
            if (own.Contains(h.collider) || h.normal.y < 0.3f) continue;
            if (float.IsNaN(best) || h.point.y > best) best = h.point.y;
        }
        return best;
    }

    // ---- A: the cart ----------------------------------------------------------------------------------------------------
    static void Cart()
    {
        var ph = FindPath("Placeholders/PH_wagon");
        if (ph == null) { log.Add("A WARNING: no Placeholders/PH_wagon"); return; }
        var wm = ph.transform.Find("wagon_model");
        if (wm == null) { log.Add("A WARNING: no PH_wagon/wagon_model (run R6World first)"); return; }
        if (UdonSharpProgramAsset.GetProgramAssetForClass(typeof(CampCart)) == null || UdonSharpProgramAsset.GetProgramAssetForClass(typeof(CampCartSeat)) == null)
        { log.Add("A WARNING: CampCart / CampCartSeat program assets missing (make them and compile first)"); return; }

        if (wm.Find("wheel_L") == null) { wm = Split(ph.transform, wm); if (wm == null) return; }
        var wl = wm.Find("wheel_L"); var wr = wm.Find("wheel_R");
        var bodyR = wm.GetComponent<MeshRenderer>();

        // ---- first run (no handle yet): the root on the axle, level, +Z toward the handle; the model at Scale ------------
        var root = ph.transform;
        var handleGo = FindPath("Placeholders/PH_wagon_handle");
        bool first = handleGo == null;
        Vector3 axle = (wl.position + wr.position) * 0.5f;
        if (first)
        {
            Vector3 lat = wr.position - wl.position; lat.y = 0f; lat.Normalize();
            Vector3 f = Vector3.Cross(lat, Vector3.up);
            Vector3 c = bodyR.bounds.center - axle; c.y = 0f;
            if (Vector3.Dot(c, f) < 0f) f = -f;
            var kids = root.Cast<Transform>().ToList();
            var pos = kids.Select(k => k.position).ToList(); var rot = kids.Select(k => k.rotation).ToList(); var sc = kids.Select(k => k.lossyScale).ToList();
            root.SetPositionAndRotation(axle, Quaternion.LookRotation(f, Vector3.up));
            root.localScale = Vector3.one;
            for (int i = 0; i < kids.Count; i++)
            {
                kids[i].SetPositionAndRotation(pos[i], rot[i]);
                var ps = root.lossyScale;
                kids[i].localScale = new Vector3(sc[i].x / ps.x, sc[i].y / ps.y, sc[i].z / ps.z);
            }
            log.Add("A cart root moved onto the axle");
        }
        // model units -> metres now: the wheel mesh's radius (mesh units) x the wheels' scale, over the model's radius
        var wMesh = wl.GetComponent<MeshFilter>().sharedMesh;
        var we = wMesh.bounds.extents; float rMesh = Mathf.Max(we.x, we.y, we.z);   // the two in-plane extents are the radius; the axle one is smaller
        float perModel = wl.lossyScale.x * rMesh / ModelWheelR;
        float sf = Scale / perModel;
        if (first && Mathf.Abs(sf - 1f) > 0.005f)
        {
            wm.localPosition *= sf; wm.localScale *= sf;
            log.Add($"A cart rescaled x{sf:F2} to {Scale:F2} m per model unit (wheels {2f * ModelWheelR * Scale:F2} m across)");
        }
        float S = Scale;

        // ---- body collider, kinematic body ---------------------------------------------------------------------------
        var bc = Need<BoxCollider>(ph);
        bc.isTrigger = false;
        bc.center = new Vector3(0f, (BodyLow + BodyTop) * 0.5f * S, (BodyBack + BodyFront) * 0.5f * S);
        bc.size = new Vector3(2f * BodyHalfW * S, (BodyTop - BodyLow) * S, (BodyFront - BodyBack) * S);
        var rb = Need<Rigidbody>(ph);
        rb.isKinematic = true; rb.useGravity = false; rb.interpolation = RigidbodyInterpolation.None;

        // ---- the seat ----------------------------------------------------------------------------------------------------
        var seat = Child(root, "seat");
        seat.localPosition = SeatM * S; seat.localRotation = Quaternion.identity; seat.localScale = Vector3.one;
        var cushion = seat.Find("cushion");
        if (cushion == null)
        {
            var cg = GameObject.CreatePrimitive(PrimitiveType.Cube); cg.name = "cushion";
            Object.DestroyImmediate(cg.GetComponent<Collider>());
            cushion = cg.transform; cushion.SetParent(seat, false); cg.layer = ph.layer;
        }
        cushion.localPosition = Vector3.zero; cushion.localRotation = Quaternion.identity; cushion.localScale = CushionM * S;
        NormalMap(Tex + "fabric023_normal.jpg");
        var cm = MatAsset(WagonDir + "cart_cushion.mat", "Campsite/Prop Fade");
        PropFade(cm, AssetDatabase.LoadAssetAtPath<Texture2D>(Tex + "fabric023_albedo.jpg"), AssetDatabase.LoadAssetAtPath<Texture2D>(Tex + "fabric023_normal.jpg"), new Color(0.78f, 0.42f, 0.28f), 0.12f, 1f);
        var cr = cushion.GetComponent<MeshRenderer>(); cr.sharedMaterial = cm; cr.shadowCastingMode = ShadowCastingMode.On;
        var seatCol = Need<BoxCollider>(seat.gameObject);
        seatCol.isTrigger = true;
        seatCol.center = new Vector3(0f, 0.32f * S, 0f); seatCol.size = new Vector3(1.25f * S, 0.9f * S, 0.7f * S);
        var enter = Child(seat, "enter"); enter.localPosition = new Vector3(0f, CushionM.y * 0.5f * S, -0.02f * S); enter.localRotation = Quaternion.identity;
        var exit = Child(seat, "exit");
        exit.localPosition = new Vector3(-(BodyHalfW + 0.2f) * S - 0.45f, -(SeatM.y + ModelWheelR) * S + 0.05f, 0f); exit.localRotation = Quaternion.identity;
        var st = Need<VRCStation>(seat.gameObject);
        st.PlayerMobility = VRC.SDKBase.VRCStation.Mobility.ImmobilizeForVehicle; st.seated = true; st.disableStationExit = false; st.canUseStationFromStation = false;
        st.stationEnterPlayerLocation = enter; st.stationExitPlayerLocation = exit;
        EditorUtility.SetDirty(st);

        // ---- the handle ----------------------------------------------------------------------------------------------
        if (first) { handleGo = new GameObject("PH_wagon_handle"); handleGo.transform.SetParent(root.parent, false); }
        handleGo.layer = PickupLayer;
        var hrb = Need<Rigidbody>(handleGo); hrb.isKinematic = true; hrb.useGravity = false;
        var hc = Need<BoxCollider>(handleGo); hc.isTrigger = true; hc.center = Vector3.zero; hc.size = new Vector3(2f * CrossbarHalf * S, 0.14f, 0.14f);
        var pk = Need<VRCPickup>(handleGo);
        pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = "Pull the cart"; pk.UseText = ""; pk.proximity = 2f;
        pk.DisallowTheft = true; pk.pickupable = true; pk.orientation = VRC.SDKBase.VRC_Pickup.PickupOrientation.Any; pk.allowManipulationWhenEquipped = false;
        EditorUtility.SetDirty(pk);

        // ---- first run: stand it on the ground at CartAt, handle toward the camp ---------------------------------------
        var own = new Collider[] { bc, seatCol, hc };
        if (first)
        {
            float r = ModelWheelR * S;
            Quaternion yaw = Quaternion.Euler(0f, CartYaw, 0f);
            Vector3 f = yaw * Vector3.forward, right = yaw * Vector3.right;
            float half = (wr.position - wl.position).magnitude * 0.5f;
            Vector3 at = new Vector3(CartAt.x, root.position.y, CartAt.z);
            Physics.SyncTransforms();
            float gl = Ground(at - right * half, own), gr = Ground(at + right * half, own);
            if (float.IsNaN(gl) || float.IsNaN(gr)) { gl = gr = root.position.y - r; log.Add("A WARNING: no ground under the cart spot, kept its height"); }
            at.y = (gl + gr) * 0.5f + r;
            Vector3 ax = (right * 2f * half + Vector3.up * (gr - gl)).normalized;
            Quaternion q = Quaternion.LookRotation(f, Vector3.Cross(f, ax));
            float tipG = Ground(at + f * TipM.z * S, own);
            float lift = 0f;
            if (!float.IsNaN(tipG))
            {
                float tr = TipM.magnitude * S, phiT = Mathf.Atan2(TipM.y, TipM.z);
                lift = Mathf.Clamp((Mathf.Asin(Mathf.Clamp((tipG - at.y) / tr, -1f, 1f)) - phiT) * Mathf.Rad2Deg, -25f, 25f);
            }
            root.SetPositionAndRotation(at, q * Quaternion.AngleAxis(-lift, Vector3.right));
            Physics.SyncTransforms();
            var blockers = Physics.OverlapBox(root.TransformPoint(bc.center), bc.size * 0.5f, root.rotation, ~0, QueryTriggerInteraction.Ignore)
                .Where(x => !own.Contains(x) && !(x is TerrainCollider)).Select(x => x.name).Distinct().ToArray();
            log.Add($"A cart stood at ({at.x:F1}, {at.y:F2}, {at.z:F1}), yaw {CartYaw:F0}, shafts {lift:F1} deg" + (blockers.Length > 0 ? ", WARNING overlaps " + string.Join(", ", blockers) : ""));
        }
        handleGo.transform.SetPositionAndRotation(root.TransformPoint(GripM * S), root.rotation);

        // ---- behaviours ------------------------------------------------------------------------------------------------
        var cart = handleGo.GetComponent<CampCart>(); bool addedCart = cart == null;
        if (cart == null) cart = handleGo.AddUdonSharpComponent<CampCart>();
        cart.cart = root; cart.body = bc; cart.wheelL = wl; cart.wheelR = wr; cart.rider = enter;
        cart.wheelAxis = wm.InverseTransformDirection(root.right).normalized;
        cart.wheelRadius = ModelWheelR * S;
        cart.halfTrack = root.InverseTransformPoint(wr.position).x;
        cart.halfTrack = Mathf.Abs(cart.halfTrack);
        cart.gripLocal = GripM * S; cart.tipLocal = TipM * S; cart.gripHalfWidth = CrossbarHalf * 0.9f * S;
        cart.frontReach = BodyFront * S; cart.backReach = -BodyBack * S;
        var swim = Object.FindObjectOfType<SwimPlayer>(true);
        cart.lakeLevel = swim != null ? swim.waterLevel : CampsiteBuild.LakeLevel;
        cart.groundMask = GroundMask;
        UdonSharpEditorUtility.CopyProxyToUdon(cart); EditorUtility.SetDirty(cart);

        var seatB = seat.GetComponent<CampCartSeat>(); bool addedSeat = seatB == null;
        if (seatB == null) seatB = seat.gameObject.AddUdonSharpComponent<CampCartSeat>();
        seatB.station = st; seatB.cart = cart;
        UdonSharpEditorUtility.CopyProxyToUdon(seatB); EditorUtility.SetDirty(seatB);
        var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(seatB);
        if (ub != null) { ub.interactText = "Sit in the cart"; ub.proximity = 2f; EditorUtility.SetDirty(ub); }

        log.Add($"A cart rigged: seat + station, handle pickup {(first ? "made" : "kept")}, CampCart {(addedCart ? "added" : "re-wired")}, CampCartSeat {(addedSeat ? "added" : "re-wired")}, lake {cart.lakeLevel:F2}, half track {cart.halfTrack:F2} m");
    }

    // the wagon's single mesh -> body + wheel_L + wheel_R (wheels pivot on their hubs); returns the new wagon_model
    static Transform Split(Transform ph, Transform wm)
    {
        var mf = wm.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault();
        if (mf == null || mf.sharedMesh == null) { log.Add("A WARNING: wagon_model has no mesh"); return null; }
        var src = mf.sharedMesh;
        var mats = mf.GetComponent<MeshRenderer>().sharedMaterials;
        // a non-readable import (Prop_Wagon.fbx is): make it readable for this read, then put the importer back
        Vector3[] v; Vector3[] n; Vector2[] uv; Vector4[] tg; int[] tris;
        if (!src.isReadable)
        {
            var mi = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(src)) as ModelImporter;
            if (mi == null) { log.Add("A WARNING: wagon mesh not readable and no model importer"); return null; }
            mi.isReadable = true; mi.SaveAndReimport();
            src = mf.sharedMesh;
            v = src.vertices; n = src.normals; uv = src.uv; tg = src.tangents; tris = src.triangles;
            mi.isReadable = false; mi.SaveAndReimport();
        }
        else { v = src.vertices; n = src.normals; uv = src.uv; tg = src.tangents; tris = src.triangles; }
        if (v.Length == 0 || tris.Length == 0) { log.Add("A WARNING: could not read the wagon mesh"); return null; }

        // the axle's axis: the one along which both wheels' triangles (all three corners far out from the mesh's middle)
        // form flat round discs. Unit-free: everything is relative to the mesh's own size (the FBX is in cm, axes baked).
        Vector3 mid = src.bounds.center;
        { var bb = new Bounds(v[0], Vector3.zero); foreach (var p in v) bb.Encapsulate(p); mid = bb.center; }
        int axis = -1; float thr = 0f;
        List<int>[] sides = null;
        var diag = new List<string>();
        for (int a = 0; a < 3 && axis < 0; a++)
        {
            float max = 0f; foreach (var p in v) max = Mathf.Max(max, Mathf.Abs(p[a] - mid[a]));
            if (max <= 0f) continue;
            // the wheels' inner face sits at 0.82 of the axle's reach, the bed's posts at 0.80: try a few cuts round that
            for (float f = 0.805f; f <= 0.835f && axis < 0; f += 0.005f)
            {
                float t = max * f;
                var neg = new List<int>(); var pos = new List<int>();
                for (int i = 0; i < tris.Length; i += 3)
                {
                    float d0 = v[tris[i]][a] - mid[a], d1 = v[tris[i + 1]][a] - mid[a], d2 = v[tris[i + 2]][a] - mid[a];
                    if (Mathf.Abs(d0) > t && Mathf.Abs(d1) > t && Mathf.Abs(d2) > t && Mathf.Sign(d0) == Mathf.Sign(d1) && Mathf.Sign(d1) == Mathf.Sign(d2)) (d0 < 0 ? neg : pos).Add(i);
                }
                bool Disc(List<int> l, out string why)
                {
                    why = $"{l.Count} tris";
                    if (l.Count < 40) return false;
                    var b = new Bounds(v[tris[l[0]]], Vector3.zero);
                    foreach (int i in l) { b.Encapsulate(v[tris[i]]); b.Encapsulate(v[tris[i + 1]]); b.Encapsulate(v[tris[i + 2]]); }
                    float e0 = b.size[a], e1 = b.size[(a + 1) % 3], e2 = b.size[(a + 2) % 3];
                    why += $" {e0 / max:F2}/{e1 / max:F2}/{e2 / max:F2}";
                    return e0 < 0.25f * max && e1 > 0.4f * max && e2 > 0.4f * max && e1 / e2 > 0.75f && e1 / e2 < 1.33f;
                }
                bool okN = Disc(neg, out string wn), okP = Disc(pos, out string wp);
                if (okN && okP) { axis = a; thr = t; sides = new[] { neg, pos }; }
                else if (Mathf.Abs(f - 0.815f) < 0.001f) diag.Add($"{"XYZ"[a]}: {wn} | {wp}");
            }
        }
        if (axis < 0) { log.Add("A WARNING: could not find the wagon's wheels in its mesh; left it whole (" + string.Join("; ", diag) + ")"); return null; }

        var wheelSet = new HashSet<int>(sides[0].Concat(sides[1]));
        Mesh Build(string name, IEnumerable<int> triStarts, Vector3 offset)
        {
            var m = MeshIn(PartsPath, name);
            var map = new Dictionary<int, int>();
            var nv = new List<Vector3>(); var nn = new List<Vector3>(); var nu = new List<Vector2>(); var nt = new List<Vector4>(); var ni = new List<int>();
            foreach (int s in triStarts)
                for (int k = 0; k < 3; k++)
                {
                    int o = tris[s + k];
                    if (!map.TryGetValue(o, out int idx))
                    {
                        idx = nv.Count; map[o] = idx;
                        nv.Add(v[o] - offset);
                        if (n.Length == v.Length) nn.Add(n[o]);
                        if (uv.Length == v.Length) nu.Add(uv[o]);
                        if (tg.Length == v.Length) nt.Add(tg[o]);
                    }
                    ni.Add(idx);
                }
            m.SetVertices(nv);
            if (nn.Count == nv.Count) m.SetNormals(nn);
            if (nu.Count == nv.Count) m.SetUVs(0, nu);
            if (nt.Count == nv.Count) m.SetTangents(nt);
            m.SetTriangles(ni, 0); m.RecalculateBounds();
            EditorUtility.SetDirty(m);
            return m;
        }
        Vector3 Hub(List<int> l)
        {
            var b = new Bounds(v[tris[l[0]]], Vector3.zero);
            foreach (int i in l) { b.Encapsulate(v[tris[i]]); b.Encapsulate(v[tris[i + 1]]); b.Encapsulate(v[tris[i + 2]]); }
            return b.center;
        }
        Vector3 hubL = Hub(sides[0]), hubR = Hub(sides[1]);
        var bodyIdx = new List<int>();
        for (int i = 0; i < tris.Length; i += 3) if (!wheelSet.Contains(i)) bodyIdx.Add(i);
        var body = Build("cart_body", bodyIdx, Vector3.zero);
        var meshL = Build("cart_wheel_L", sides[0], hubL);
        var meshR = Build("cart_wheel_R", sides[1], hubR);
        AssetDatabase.SaveAssets();

        // the new model: the old mesh's exact pose, then under PH_wagon
        wm.name = "wagon_model_old";
        var g = new GameObject("wagon_model"); g.layer = wm.gameObject.layer;
        g.transform.SetParent(mf.transform, false);
        g.transform.SetParent(ph, true);
        g.AddComponent<MeshFilter>().sharedMesh = body;
        var r = g.AddComponent<MeshRenderer>(); r.sharedMaterials = mats; r.shadowCastingMode = ShadowCastingMode.On;
        foreach (var (nm, mesh, hub) in new[] { ("wheel_L", meshL, hubL), ("wheel_R", meshR, hubR) })
        {
            var w = new GameObject(nm); w.layer = g.layer;
            w.transform.SetParent(g.transform, false); w.transform.localPosition = hub;
            w.AddComponent<MeshFilter>().sharedMesh = mesh;
            var wr = w.AddComponent<MeshRenderer>(); wr.sharedMaterials = mats; wr.shadowCastingMode = ShadowCastingMode.On;
        }
        Object.DestroyImmediate(wm.gameObject);
        log.Add($"A wagon split on mesh axis {"XYZ"[axis]}: body {bodyIdx.Count} tris, wheels {sides[0].Count} + {sides[1].Count} tris ({PartsPath})");
        return g.transform;
    }

    // ---- B: the bucket's looks -------------------------------------------------------------------------------------------
    static void Bucket()
    {
        var buckets = Object.FindObjectsOfType<FireBucket>(true);
        if (buckets.Length == 0) { log.Add("B WARNING: no FireBucket in the scene"); return; }

        // textures
        NormalMap(Tex + "farm_soil_normal.jpg");
        var crumbPath = Gen + "soil_crumbs.png";
        var ci = AssetImporter.GetAtPath(crumbPath) as TextureImporter;
        if (ci != null && (ci.alphaSource != TextureImporterAlphaSource.FromInput || !ci.alphaIsTransparency || ci.wrapMode != TextureWrapMode.Clamp || ci.maxTextureSize != 256))
        { ci.textureType = TextureImporterType.Default; ci.alphaSource = TextureImporterAlphaSource.FromInput; ci.alphaIsTransparency = true; ci.wrapMode = TextureWrapMode.Clamp; ci.maxTextureSize = 256; ci.mipmapEnabled = true; ci.SaveAndReimport(); }
        var soilA = AssetDatabase.LoadAssetAtPath<Texture2D>(Tex + "farm_soil_albedo.jpg");
        var soilN = AssetDatabase.LoadAssetAtPath<Texture2D>(Tex + "farm_soil_normal.jpg");
        var crumbs = AssetDatabase.LoadAssetAtPath<Texture2D>(crumbPath);
        if (soilA == null || crumbs == null) log.Add("B WARNING: farm_soil_albedo.jpg / soil_crumbs.png not imported");
        var dot = AssetDatabase.GetBuiltinExtraResource<Texture2D>("Default-Particle.psd");

        // materials
        var waterM = MatAsset(Gen + "cf_bucket_water.mat", "Campsite/Bucket Water");
        if (waterM.shader == null || waterM.shader.name != "Campsite/Bucket Water") log.Add("B WARNING: shader Campsite/Bucket Water not found");
        waterM.renderQueue = 3000; EditorUtility.SetDirty(waterM);
        var dirtM = MatAsset(Gen + "cf_bucket_dirt.mat", "Campsite/Prop Fade");
        PropFade(dirtM, soilA, soilN, new Color(0.82f, 0.76f, 0.72f), 0.06f, 1.3f);
        var clumpM = AssetDatabase.LoadAssetAtPath<Material>(Gen + "cf_dirt.mat");   // the shovel's clump: the same soil
        if (clumpM != null) PropFade(clumpM, soilA, soilN, new Color(0.82f, 0.76f, 0.72f), 0.06f, 1.3f);
        var pWater = MatAsset(Gen + "cf_p_water.mat", "Legacy Shaders/Particles/Alpha Blended");
        pWater.mainTexture = dot; pWater.SetColor("_TintColor", new Color(0.42f, 0.5f, 0.55f, 0.42f)); EditorUtility.SetDirty(pWater);
        var pSoil = MatAsset(Gen + "cf_p_soil.mat", "Legacy Shaders/Particles/Alpha Blended");
        pSoil.mainTexture = crumbs; pSoil.SetColor("_TintColor", new Color(0.42f, 0.42f, 0.42f, 0.5f)); EditorUtility.SetDirty(pSoil);
        var puffM = AssetDatabase.LoadAssetAtPath<Material>(Gen + "cf_p_dirt.mat");   // the dig puff: crumbs too (four to a particle)
        if (puffM != null && crumbs != null) { puffM.mainTexture = crumbs; puffM.SetColor("_TintColor", new Color(0.42f, 0.42f, 0.42f, 0.55f)); EditorUtility.SetDirty(puffM); }

        var disc = AssetDatabase.LoadAssetAtPath<Mesh>(Gen + "cf_disc.asset");
        var mound = SoilMound(Gen + "cf_soil_mound.asset");

        int made = 0;
        foreach (var fb in buckets)
        {
            var t = fb.transform;
            // water surface
            if (fb.contents != null)
            {
                var c = fb.contents;
                foreach (var col in c.GetComponents<Collider>()) Object.DestroyImmediate(col);
                var mf = Need<MeshFilter>(c.gameObject); if (disc != null) mf.sharedMesh = disc;
                float d = 2f * fb.innerTop * 1.8f;
                c.localScale = new Vector3(d, 1f, d);
                var rr = Need<MeshRenderer>(c.gameObject); rr.sharedMaterial = waterM;
                rr.shadowCastingMode = ShadowCastingMode.Off; rr.receiveShadows = false;
                rr.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            }
            // soil mound
            var dm = t.Find("dirt");
            if (dm == null) { dm = new GameObject("dirt").transform; dm.SetParent(t, false); dm.gameObject.layer = t.gameObject.layer; made++; }
            Need<MeshFilter>(dm.gameObject).sharedMesh = mound;
            var dr = Need<MeshRenderer>(dm.gameObject); dr.sharedMaterial = dirtM; dr.shadowCastingMode = ShadowCastingMode.Off; dr.receiveShadows = true;
            dm.localPosition = new Vector3(0f, fb.height * 0.5f, 0f); dm.localRotation = Quaternion.identity;
            dm.localScale = new Vector3(fb.innerTop * 1.96f, fb.moundHeight, fb.innerTop * 1.96f);
            dm.gameObject.SetActive(fb.amount > 0.01f && fb.content == 2);
            // the water stream: stretched drops from a narrow cone (FireBucket points it out over the low side of the rim)
            if (fb.pourFx != null) Stream(fb.pourFx, pWater, false);
            // the soil stream
            var pd = t.Find("pour_dirt");
            if (pd == null) { pd = new GameObject("pour_dirt").transform; pd.SetParent(t, false); pd.gameObject.layer = t.gameObject.layer; pd.gameObject.AddComponent<ParticleSystem>(); made++; }
            pd.localPosition = new Vector3(0f, fb.height, 0f); pd.localRotation = Quaternion.identity;
            var dps = pd.GetComponent<ParticleSystem>();
            Stream(dps, pSoil, true);
            fb.dirtMound = dm; fb.pourDirtFx = dps;
            UdonSharpEditorUtility.CopyProxyToUdon(fb); EditorUtility.SetDirty(fb);
        }
        log.Add($"B bucket looks on {buckets.Length} bucket(s): water shader, soil mound, drop and crumb streams ({made} objects made); shovel clump and dig puff to the same soil");
    }

    static void Stream(ParticleSystem ps, Material m, bool soil)
    {
        var main = ps.main;
        main.loop = true; main.playOnAwake = false; main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.startLifetime = soil ? 0.8f : 0.65f;
        main.startSpeed = soil ? new ParticleSystem.MinMaxCurve(0.35f, 0.7f) : new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
        main.startSize = soil ? new ParticleSystem.MinMaxCurve(0.014f, 0.032f) : new ParticleSystem.MinMaxCurve(0.012f, 0.026f);
        main.startRotation = soil ? new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f) : new ParticleSystem.MinMaxCurve(0f);
        main.gravityModifier = soil ? 1.3f : 1f;
        main.startColor = soil ? new ParticleSystem.MinMaxGradient(new Color(0.85f, 0.85f, 0.85f, 1f), Color.white) : new ParticleSystem.MinMaxGradient(new Color(0.8f, 0.9f, 1f, 0.55f), new Color(0.95f, 0.98f, 1f, 0.75f));
        main.maxParticles = soil ? 160 : 220;
        var em = ps.emission; em.enabled = true; em.rateOverTime = soil ? 90f : 150f;
        var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = soil ? 12f : 6f; sh.radius = soil ? 0.045f : 0.03f; sh.radiusThickness = 1f;
        var col = ps.colorOverLifetime; col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.75f), new GradientAlphaKey(0f, 1f) });
        col.color = new ParticleSystem.MinMaxGradient(g);
        var ts = ps.textureSheetAnimation;
        ts.enabled = soil;
        if (soil)
        {
            ts.mode = ParticleSystemAnimationMode.Grid; ts.numTilesX = 2; ts.numTilesY = 2;
            ts.animation = ParticleSystemAnimationType.WholeSheet;
            ts.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
            ts.startFrame = new ParticleSystem.MinMaxCurve(0f, 3.99f);
            ts.cycleCount = 1;
        }
        var rot = ps.rotationOverLifetime; rot.enabled = soil;
        if (soil) rot.z = new ParticleSystem.MinMaxCurve(-3f, 3f);
        var pr = ps.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = m;
        pr.renderMode = soil ? ParticleSystemRenderMode.Billboard : ParticleSystemRenderMode.Stretch;
        pr.velocityScale = soil ? 0f : 0.07f; pr.lengthScale = soil ? 1f : 1.6f;
        pr.shadowCastingMode = ShadowCastingMode.Off; pr.receiveShadows = false;
        EditorUtility.SetDirty(ps); EditorUtility.SetDirty(pr);
    }

    // a lumpy soil mound, unit wide (radius 0.5 in XZ), its rim at y 0, its top about y 1, with a skirt down to y -1 at
    // the rim (no gap against the bucket's wall); planar UVs at about a metre per tile once scaled to the bucket
    static Mesh SoilMound(string path)
    {
        var m = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (m == null) { m = new Mesh { name = "cf_soil_mound" }; AssetDatabase.CreateAsset(m, path); }
        m.Clear();
        const int rings = 9, seg = 40;
        var rnd = new System.Random(11);
        var lumps = new List<Vector4>();   // x, z, radius, height
        for (int i = 0; i < 9; i++)
        {
            float a = (float)rnd.NextDouble() * Mathf.PI * 2f, d = Mathf.Sqrt((float)rnd.NextDouble()) * 0.34f;
            lumps.Add(new Vector4(Mathf.Cos(a) * d, Mathf.Sin(a) * d, 0.06f + 0.08f * (float)rnd.NextDouble(), 0.12f + 0.25f * (float)rnd.NextDouble()));
        }
        float H(float x, float z)
        {
            float r = Mathf.Sqrt(x * x + z * z) / 0.5f;
            float y = 0.62f * (1f - r * r);
            foreach (var l in lumps) { float dx = x - l.x, dz = z - l.y; y += l.w * Mathf.Exp(-(dx * dx + dz * dz) / (l.z * l.z)); }
            y += 0.05f * Mathf.Sin(x * 41f + 1.3f) * Mathf.Sin(z * 37f + 0.7f);   // crumbly
            return Mathf.Max(0f, y * (1f - Mathf.Pow(r, 6f)));
        }
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
        v.Add(new Vector3(0f, H(0f, 0f), 0f)); uv.Add(new Vector2(0.5f, 0.5f));
        for (int ri = 1; ri <= rings; ri++)
            for (int k = 0; k < seg; k++)
            {
                float a = k * Mathf.PI * 2f / seg;
                float rr = 0.5f * ri / rings;
                if (ri < rings) rr *= 1f + 0.04f * Mathf.Sin(a * 5f + ri);   // not quite round inside
                float x = Mathf.Cos(a) * rr, z = Mathf.Sin(a) * rr;
                v.Add(new Vector3(x, ri < rings ? H(x, z) : 0f, z)); uv.Add(new Vector2(0.5f + x * 0.3f, 0.5f + z * 0.3f));
            }
        int skirt = v.Count;
        for (int k = 0; k < seg; k++)
        {
            float a = k * Mathf.PI * 2f / seg;
            v.Add(new Vector3(Mathf.Cos(a) * 0.5f, -1f, Mathf.Sin(a) * 0.5f)); uv.Add(new Vector2(0.5f + Mathf.Cos(a) * 0.15f, 0.5f + Mathf.Sin(a) * 0.15f + 0.02f));
        }
        for (int k = 0; k < seg; k++) { t.Add(0); t.Add(1 + (k + 1) % seg); t.Add(1 + k); }
        for (int ri = 1; ri < rings; ri++)
            for (int k = 0; k < seg; k++)
            {
                int a = 1 + (ri - 1) * seg + k, b = 1 + (ri - 1) * seg + (k + 1) % seg, c = a + seg, d = b + seg;
                t.Add(a); t.Add(b); t.Add(d); t.Add(a); t.Add(d); t.Add(c);
            }
        int rim = 1 + (rings - 1) * seg;
        for (int k = 0; k < seg; k++)
        {
            int a = rim + k, b = rim + (k + 1) % seg, c = skirt + k, d = skirt + (k + 1) % seg;
            t.Add(a); t.Add(b); t.Add(d); t.Add(a); t.Add(d); t.Add(c);
        }
        m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(t, 0);
        m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
        EditorUtility.SetDirty(m);
        return m;
    }
}
