using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// r36 (Cor 12-04: "marshmallow bags that dispense marshmallows that you stick onto any stick, and even the fire ones, and
// be able to roast them on the fire"). Edits the open scene in place; idempotent; does not save. Run it twice: once
// before the board / pool patches (makes everything), once after R9PoolCounts (wires the copies). See
// mech/r36mallow/A/NOTES.md for the run order.
//  Meshes  made here, no imported models: Assets/Cooking/Models/mallow/Marshmallow.asset (a rounded cylinder 3.2 cm
//          across, 3 cm tall, its axis Y) and RoastStick.asset (an 80 cm branch, bark on the handle, peeled toward a
//          two-prong fork tip at +X; two submeshes). Materials beside them (Standard, colour only: no textures, so no
//          normal maps to set). The bag is two of Unity's built-in cubes (bag and label band).
//  Kit     Supply/MallowKit: MallowKit (no sync) with Park (y -50), Follow (MallowFollow, off), EatSound (AudioSource,
//          the cooking chop_1 clip pitched up as a soft bite) and Marshmallows: 40 Marshmallow pickups (manual sync,
//          own pose sync, layer Pickup, hidden and parked until a bag gives one out). Their flame is a copy of a
//          FireMatch's flame, if the scene has one (else none: the colour still goes black).
//  Pools   Supply/CampKit/MallowBags ("Marshmallows", VRCObjectSync pickup with MallowBag) and CampKit/RoastSticks
//          ("Roasting stick", VRCObjectSync pickup), one item each (R9PoolCounts makes 20), on the ground watch
//          (HeldGhost) as the fork is; spots spot_MallowBags / spot_RoastSticks; spawner rows; board rows Item_MallowBags /
//          Item_RoastSticks (copies of the Fork / Axe rows) put at the bottom of the list: R9TentPicker sorts them into
//          "Food" / "Fire" (its staged copy knows the names).
//  Wiring  MallowKit.sticks = every FireManager fuel piece of kind 3 that is a WoodPiece (forest sticks, split kindling)
//          + every roasting stick in its pool (copies too), with both tips from the mesh bounds (the long axis' ends;
//          a roasting stick: its fork end twice); stickMask = their collider layers; kitchen = the CookKitchen with
//          campfires; fire = the FireManager; every bag's kit and mouth.
public static class R9Mallow
{
    const string Dir = "Assets/Cooking/Models/mallow";
    const string BiteClip = "Assets/Cooking/Audio/chop_1.ogg";
    const int PickupLayer = 13, MallowCount = 40;
    const float StickLen = 0.80f;
    static List<string> log;

    [MenuItem("Campsite/Patches/R9Mallow (marshmallow bags, roasting sticks, marshmallows on any stick)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        log = new List<string>();
        var supply = GameObject.Find("BuildingsKit/Woodshed/Supply")?.transform;
        var spawner = supply != null ? supply.Find("Spawner")?.GetComponent<ShackSpawner>() : null;
        var campKit = supply != null ? supply.Find("CampKit") : null;
        if (spawner == null || campKit == null) return "[R9Mallow] no Supply/Spawner or Supply/CampKit: nothing done";
        UdonSharpEditorUtility.CopyUdonToProxy(spawner);
        var pools = spawner.pools.ToList();
        int forkI = pools.FindIndex(p => p != null && p.name == "Forks");
        int knifeI = pools.FindIndex(p => p != null && p.name == "Knife");
        int likeI = forkI >= 0 ? forkI : knifeI;
        if (likeI < 0) return "[R9Mallow] no Forks or Knife pool (run R9Utensils first): nothing done";
        var template = pools[likeI].Pool.FirstOrDefault(g => g != null && g.GetComponent<VRCPickup>() != null);
        if (template == null) return "[R9Mallow] no fork / knife item to copy the pickup settings from: nothing done";
        var fire = Object.FindObjectsOfType<FireManager>(true).FirstOrDefault();
        var kitchen = Object.FindObjectsOfType<CookKitchen>(true).OrderByDescending(k => k.campfires != null ? k.campfires.Length : 0).FirstOrDefault();
        if (fire == null || kitchen == null) return $"[R9Mallow] FireManager {fire != null}, CookKitchen {kitchen != null}: nothing done";

        if (!AssetDatabase.IsValidFolder(Dir)) { AssetDatabase.CreateFolder("Assets/Cooking/Models", "mallow"); log.Add("made " + Dir); }
        var mallowMesh = SaveMesh(MallowMesh(), Dir + "/Marshmallow.asset");
        var stickMesh = SaveMesh(StickMesh(), Dir + "/RoastStick.asset");
        var mMallow = Mat(Dir + "/Marshmallow.mat", new Color(0.97f, 0.95f, 0.91f), 0.12f);
        var mBark = Mat(Dir + "/RoastStickBark.mat", new Color(0.33f, 0.24f, 0.17f), 0.08f);
        var mWood = Mat(Dir + "/RoastStickWood.mat", new Color(0.80f, 0.68f, 0.50f), 0.12f);
        var mBag = Mat(Dir + "/MallowBag.mat", new Color(0.80f, 0.88f, 0.96f), 0.55f);
        var mBand = Mat(Dir + "/MallowBagBand.mat", new Color(0.93f, 0.50f, 0.58f), 0.4f);
        var tPk = template.GetComponent<VRCPickup>();

        // ---- the kit and its 40 marshmallows
        var kit = Kit(supply, kitchen, fire, mallowMesh, mMallow, tPk);

        // ---- pools, spots, spawner, board
        var bagPool = Pool(campKit, "MallowBags", () => MakeBag(tPk, mBag, mBand, kit), 0.6f);
        var stickPool = Pool(campKit, "RoastSticks", () => MakeStick(tPk, stickMesh, mBark, mWood), 1.4f);
        if (bagPool == null || stickPool == null) { EditorSceneManager.MarkSceneDirty(supply.gameObject.scene); return "[R9Mallow] " + string.Join("\n  ", log); }
        Ghosts(new[] { bagPool, stickPool });
        var anySpot = spawner.spots[likeI];
        var bSpot = Spot(anySpot.parent, "spot_MallowBags", "spot_EatSpoons", "spot_Skillet", anySpot, new Vector3(0, 0.02f, 0.45f));
        var sSpot = Spot(anySpot.parent, "spot_RoastSticks", "spot_Axe", "spot_Bucket", anySpot, new Vector3(0.3f, 0.04f, 0.9f));
        int bi = Add(spawner, bagPool, bSpot, new Vector3(0.17f, 0f, 0f));
        int si = Add(spawner, stickPool, sSpot, new Vector3(0f, 0f, 0.07f));
        UdonSharpEditorUtility.CopyProxyToUdon(spawner); EditorUtility.SetDirty(spawner);
        Rows(supply, spawner, bi, si);
        UdonSharpEditorUtility.CopyProxyToUdon(spawner); EditorUtility.SetDirty(spawner);

        // ---- wiring (again after R9PoolCounts: the copies)
        Wire(kit, fire, kitchen, bagPool, stickPool);
        EditorSceneManager.MarkSceneDirty(supply.gameObject.scene);
        return "[R9Mallow] " + string.Join("\n  ", log);
    }

    // ================================================================================================================ kit
    static MallowKit Kit(Transform supply, CookKitchen kitchen, FireManager fire, Mesh mesh, Material mat, VRCPickup tPk)
    {
        var kt = supply.Find("MallowKit");
        if (kt == null) { kt = new GameObject("MallowKit").transform; kt.SetParent(supply, false); log.Add("made Supply/MallowKit"); }
        var kit = kt.GetComponent<MallowKit>();
        if (kit == null) kit = kt.gameObject.AddUdonSharpComponent<MallowKit>(); else UdonSharpEditorUtility.CopyUdonToProxy(kit);

        var park = kt.Find("Park");
        if (park == null) { park = new GameObject("Park").transform; park.SetParent(kt, false); }
        park.position = new Vector3(supply.position.x + 44f, -50f, supply.position.z);

        var fol = kt.Find("Follow");
        if (fol == null) { fol = new GameObject("Follow").transform; fol.SetParent(kt, false); }
        var mf = fol.GetComponent<MallowFollow>();
        if (mf == null) mf = fol.gameObject.AddUdonSharpComponent<MallowFollow>(); else UdonSharpEditorUtility.CopyUdonToProxy(mf);
        mf.kit = kit; UdonSharpEditorUtility.CopyProxyToUdon(mf); EditorUtility.SetDirty(mf);
        fol.gameObject.SetActive(false);

        var es = kt.Find("EatSound");
        if (es == null) { es = new GameObject("EatSound").transform; es.SetParent(kt, false); }
        var src = es.GetComponent<AudioSource>(); if (src == null) src = es.gameObject.AddComponent<AudioSource>();
        src.clip = AssetDatabase.LoadAssetAtPath<AudioClip>(BiteClip);
        src.playOnAwake = false; src.loop = false; src.spatialBlend = 1f; src.pitch = 1.7f; src.volume = 1f;
        src.rolloffMode = AudioRolloffMode.Logarithmic; src.minDistance = 0.4f; src.maxDistance = 8f; src.dopplerLevel = 0f;
        if (src.clip == null) log.Add("WARNING no " + BiteClip + ": no bite sound");
        EditorUtility.SetDirty(src);

        var holder = kt.Find("Marshmallows");
        if (holder == null) { holder = new GameObject("Marshmallows").transform; holder.SetParent(kt, false); }
        var flameSrc = Object.FindObjectsOfType<FireMatch>(true).Select(f => { UdonSharpEditorUtility.CopyUdonToProxy(f); return f.flame; }).FirstOrDefault(f => f != null);
        if (flameSrc == null) log.Add("WARNING no FireMatch flame to copy: marshmallows burn without a flame");
        var list = holder.GetComponentsInChildren<Marshmallow>(true).ToList();
        int made = 0;
        while (list.Count < MallowCount) { list.Add(MakeMallow(holder, list.Count, mesh, mat, tPk, flameSrc, park)); made++; }
        foreach (var m in list)
        {
            UdonSharpEditorUtility.CopyUdonToProxy(m);
            m.kit = kit; m.alive = false; m.tip = -1; m.roast = 0f; m.flaming = false; m.hover = false;
            UdonSharpEditorUtility.CopyProxyToUdon(m); EditorUtility.SetDirty(m);
            m.transform.SetPositionAndRotation(park.position, Quaternion.identity);
            var pk = m.GetComponent<VRCPickup>(); if (pk != null) { pk.pickupable = false; EditorUtility.SetDirty(pk); }
            var r = m.body; if (r != null) { r.enabled = false; EditorUtility.SetDirty(r); }
            var c = m.col; if (c != null) { c.enabled = false; EditorUtility.SetDirty(c); }
        }
        log.Add($"marshmallows: {list.Count} ({made} made), parked at {park.position:F0}");

        kit.mallows = list.ToArray(); kit.park = park; kit.follow = fol.gameObject; kit.eatSource = src;
        kit.kitchen = kitchen; kit.fire = fire;
        UdonSharpEditorUtility.CopyProxyToUdon(kit); EditorUtility.SetDirty(kit);
        return kit;
    }

    static Marshmallow MakeMallow(Transform holder, int n, Mesh mesh, Material mat, VRCPickup tPk, GameObject flameSrc, Transform park)
    {
        var g = new GameObject(n == 0 ? "Marshmallow" : $"Marshmallow ({n})"); g.layer = PickupLayer;
        g.transform.SetParent(holder, false);
        var body = new GameObject("body"); body.transform.SetParent(g.transform, false); body.layer = PickupLayer;
        body.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = body.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
        var bc = g.AddComponent<BoxCollider>(); bc.size = new Vector3(0.032f, 0.03f, 0.032f); bc.center = Vector3.zero;
        var rb = g.AddComponent<Rigidbody>();
        rb.mass = 0.01f; rb.drag = 0.2f; rb.angularDrag = 0.8f; rb.isKinematic = true; rb.useGravity = true;
        rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        var pk = g.AddComponent<VRCPickup>();
        EditorUtility.CopySerialized(tPk, pk);
        pk.InteractionText = "Marshmallow"; pk.UseText = "Eat"; pk.pickupable = false; pk.ExactGrip = null; pk.ExactGun = null;
        GameObject fl = null;
        if (flameSrc != null)
        {
            fl = Object.Instantiate(flameSrc);
            fl.name = "flame";
            var ws = flameSrc.transform.lossyScale;
            fl.transform.SetParent(g.transform, false);
            fl.transform.localPosition = new Vector3(0f, 0.012f, 0f); fl.transform.localRotation = Quaternion.identity;
            fl.transform.localScale = ws * 1.3f;
            fl.SetActive(false);
        }
        var m = g.AddUdonSharpComponent<Marshmallow>();
        m.body = mr; m.puff = body.transform; m.flame = fl; m.col = bc;
        UdonSharpEditorUtility.CopyProxyToUdon(m);
        g.transform.SetPositionAndRotation(park.position, Quaternion.identity);
        return m;
    }

    // ================================================================================================================ wiring
    static void Wire(MallowKit kit, FireManager fire, CookKitchen kitchen, VRCObjectPool bagPool, VRCObjectPool stickPool)
    {
        UdonSharpEditorUtility.CopyUdonToProxy(fire);
        var sticks = new List<Transform>(); var wood = new List<WoodPiece>(); var tips = new List<Vector3>(); var dirs = new List<Vector3>();
        int mask = 0, forest = 0, odd = 0;
        for (int i = 0; i < fire.fuel.Length; i++)
        {
            if (fire.fuel[i] == null || fire.fuelKind == null || i >= fire.fuelKind.Length || fire.fuelKind[i] != 3) continue;
            var w = fire.fuelWood != null && i < fire.fuelWood.Length ? fire.fuelWood[i] : null;
            if (w == null) continue;
            if (!Ends(w.transform, out var a, out var b, out var da, out var db)) { odd++; continue; }
            sticks.Add(w.transform); wood.Add(w); tips.Add(a); dirs.Add(da); tips.Add(b); dirs.Add(db);
            foreach (var c in w.GetComponents<Collider>()) mask |= 1 << c.gameObject.layer;
            forest++;
        }
        int roast = 0;
        foreach (var g in stickPool.Pool ?? new GameObject[0])
        {
            if (g == null) continue;
            sticks.Add(g.transform); wood.Add(null);
            var tip = new Vector3(StickLen, 0f, 0f);
            tips.Add(tip); dirs.Add(Vector3.right); tips.Add(tip); dirs.Add(Vector3.right);
            mask |= 1 << g.layer; roast++;
        }
        UdonSharpEditorUtility.CopyUdonToProxy(kit);
        kit.sticks = sticks.ToArray(); kit.stickWood = wood.ToArray(); kit.tips = tips.ToArray(); kit.tipDirs = dirs.ToArray();
        kit.stickMask = mask == 0 ? -1 : mask;
        kit.kitchen = kitchen; kit.fire = fire;
        UdonSharpEditorUtility.CopyProxyToUdon(kit); EditorUtility.SetDirty(kit);
        log.Add($"sticks: {forest} fire-kind-3 wood pieces + {roast} roasting sticks ({odd} skipped: no mesh); mask {kit.stickMask.value}");

        int bags = 0;
        foreach (var g in bagPool.Pool ?? new GameObject[0])
        {
            if (g == null) continue;
            var mb = g.GetComponent<MallowBag>(); if (mb == null) continue;
            UdonSharpEditorUtility.CopyUdonToProxy(mb);
            mb.kit = kit; if (mb.mouth == null) mb.mouth = g.transform.Find("mouth");
            UdonSharpEditorUtility.CopyProxyToUdon(mb); EditorUtility.SetDirty(mb); bags++;
        }
        log.Add($"bags wired: {bags}");
    }

    // a stick's two ends in its own space: the long axis of its meshes' bounds (the corners of each mesh's bounds)
    static bool Ends(Transform t, out Vector3 a, out Vector3 b, out Vector3 da, out Vector3 db)
    {
        a = b = da = db = Vector3.zero;
        var mfs = t.GetComponentsInChildren<MeshFilter>(true).Where(m => m.sharedMesh != null).ToList();
        if (mfs.Count == 0) return false;
        bool any = false; var bb = new Bounds();
        foreach (var mf in mfs)
        {
            var mb = mf.sharedMesh.bounds; var M = t.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            for (int k = 0; k < 8; k++)
            {
                var c = mb.center + Vector3.Scale(mb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                var p = M.MultiplyPoint3x4(c);
                if (!any) { bb = new Bounds(p, Vector3.zero); any = true; } else bb.Encapsulate(p);
            }
        }
        var s = Vector3.Scale(bb.size, t.lossyScale);   // the long axis in metres
        int ax = s.x >= s.y && s.x >= s.z ? 0 : (s.y >= s.z ? 1 : 2);
        var dir = ax == 0 ? Vector3.right : (ax == 1 ? Vector3.up : Vector3.forward);
        a = bb.center + dir * bb.extents[ax]; b = bb.center - dir * bb.extents[ax];
        da = dir; db = -dir;
        return true;
    }

    // ================================================================================================================ items
    static GameObject MakeBag(VRCPickup tPk, Material bag, Material band, MallowKit kit)
    {
        var g = new GameObject("MarshmallowBag"); g.layer = PickupLayer;
        var cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        void Part(string name, Vector3 pos, Vector3 scale, Material m)
        {
            var p = new GameObject(name); p.transform.SetParent(g.transform, false);
            p.transform.localPosition = pos; p.transform.localScale = scale;
            p.AddComponent<MeshFilter>().sharedMesh = cube;
            var r = p.AddComponent<MeshRenderer>(); r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
        }
        Part("bag", new Vector3(0, 0.10f, 0), new Vector3(0.15f, 0.20f, 0.07f), bag);
        Part("band", new Vector3(0, 0.09f, 0), new Vector3(0.152f, 0.065f, 0.072f), band);
        Part("crimp", new Vector3(0, 0.203f, 0), new Vector3(0.155f, 0.012f, 0.03f), bag);
        var mouth = new GameObject("mouth").transform; mouth.SetParent(g.transform, false); mouth.localPosition = new Vector3(0, 0.235f, 0);
        var bc = g.AddComponent<BoxCollider>(); bc.center = new Vector3(0, 0.10f, 0); bc.size = new Vector3(0.15f, 0.20f, 0.07f);
        var rb = g.AddComponent<Rigidbody>();
        rb.mass = 0.3f; rb.drag = 0.2f; rb.angularDrag = 0.6f; rb.isKinematic = false; rb.useGravity = true;
        rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        var pk = g.AddComponent<VRCPickup>(); EditorUtility.CopySerialized(tPk, pk);
        pk.InteractionText = "Marshmallows"; pk.UseText = "Take one"; pk.pickupable = true; pk.ExactGrip = null; pk.ExactGun = null;
        g.AddComponent<VRCObjectSync>();
        var mb = g.AddUdonSharpComponent<MallowBag>(); mb.kit = kit; mb.mouth = mouth;
        UdonSharpEditorUtility.CopyProxyToUdon(mb);
        return g;
    }

    static GameObject MakeStick(VRCPickup tPk, Mesh mesh, Material bark, Material wood)
    {
        var g = new GameObject("RoastingStick"); g.layer = PickupLayer;
        var m = new GameObject("model"); m.transform.SetParent(g.transform, false);
        m.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = m.AddComponent<MeshRenderer>(); r.sharedMaterials = new[] { bark, wood };
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
        var bc = g.AddComponent<BoxCollider>(); bc.center = new Vector3(StickLen * 0.5f, 0.004f, 0f); bc.size = new Vector3(StickLen, 0.022f, 0.026f);
        var rb = g.AddComponent<Rigidbody>();
        rb.mass = 0.12f; rb.drag = 0.1f; rb.angularDrag = 0.6f; rb.isKinematic = false; rb.useGravity = true;
        rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        var pk = g.AddComponent<VRCPickup>(); EditorUtility.CopySerialized(tPk, pk);
        pk.InteractionText = "Roasting stick"; pk.UseText = ""; pk.pickupable = true; pk.ExactGrip = null; pk.ExactGun = null;
        g.AddComponent<VRCObjectSync>();
        return g;
    }

    // ================================================================================================================ meshes
    // a marshmallow: rounded cylinder, axis Y, middle at the origin
    static Mesh MallowMesh()
    {
        const float R = 0.016f, H = 0.03f, c = 0.005f; const int seg = 20;
        var prof = new List<Vector4>();   // r, y, normal r, normal y
        prof.Add(new Vector4(0, 0, 0, -1)); prof.Add(new Vector4(R - c, 0, 0, -1));
        for (int k = 0; k <= 4; k++) { float a = (-90f + 90f * k / 4f) * Mathf.Deg2Rad; prof.Add(new Vector4(R - c + c * Mathf.Cos(a), c + c * Mathf.Sin(a), Mathf.Cos(a), Mathf.Sin(a))); }
        for (int k = 0; k <= 4; k++) { float a = (90f * k / 4f) * Mathf.Deg2Rad; prof.Add(new Vector4(R - c + c * Mathf.Cos(a), H - c + c * Mathf.Sin(a), Mathf.Cos(a), Mathf.Sin(a))); }
        prof.Add(new Vector4(0, H, 0, 1));
        var V = new List<Vector3>(); var N = new List<Vector3>(); var T = new List<int>();
        foreach (var p in prof)
            for (int s = 0; s <= seg; s++)
            {
                float a = 2f * Mathf.PI * s / seg, cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                V.Add(new Vector3(p.x * cs, p.y - H * 0.5f, p.x * sn));
                N.Add(new Vector3(p.z * cs, p.w, p.z * sn).normalized);
            }
        for (int j = 0; j < prof.Count - 1; j++)
            for (int s = 0; s < seg; s++)
            {
                int a = j * (seg + 1) + s, b = a + 1, c2 = a + seg + 1, d = c2 + 1;
                T.Add(a); T.Add(c2); T.Add(b); T.Add(b); T.Add(c2); T.Add(d);
            }
        var m = new Mesh { name = "Marshmallow" };
        m.SetVertices(V); m.SetNormals(N); m.SetTriangles(T, 0); m.RecalculateBounds();
        return m;
    }

    // a roasting stick along +X from 0 to StickLen: a slightly bent handle (bark, submesh 0), peeled toward the tip
    // (submesh 1), two prongs at the end
    static Mesh StickMesh()
    {
        var V = new List<Vector3>(); var N = new List<Vector3>(); var bark = new List<int>(); var peel = new List<int>();
        const int seg = 8;
        void Tube(Vector3[] P, float[] R, List<int> T, bool cap)
        {
            int start = V.Count;
            for (int j = 0; j < P.Length; j++)
            {
                var d = (j < P.Length - 1 ? P[j + 1] - P[j] : P[j] - P[j - 1]).normalized;
                var u = Vector3.Cross(d, Mathf.Abs(d.y) > 0.9f ? Vector3.forward : Vector3.up).normalized;
                var v = Vector3.Cross(u, d);
                for (int s = 0; s <= seg; s++)
                {
                    float a = 2f * Mathf.PI * s / seg;
                    var n = u * Mathf.Cos(a) + v * Mathf.Sin(a);
                    V.Add(P[j] + n * R[j]); N.Add(n);
                }
            }
            for (int j = 0; j < P.Length - 1; j++)
                for (int s = 0; s < seg; s++)
                {
                    int a = start + j * (seg + 1) + s, b = a + 1, c = a + seg + 1, e = c + 1;
                    T.Add(a); T.Add(c); T.Add(b); T.Add(b); T.Add(c); T.Add(e);
                }
            if (cap)
            {
                var d0 = (P[1] - P[0]).normalized; int ci = V.Count;
                V.Add(P[0]); N.Add(-d0);
                for (int s = 0; s <= seg; s++) { V.Add(V[start + s]); N.Add(-d0); }
                for (int s = 0; s < seg; s++) { T.Add(ci); T.Add(ci + 1 + s); T.Add(ci + 2 + s); }
            }
        }
        Tube(new[] { new Vector3(0, 0, 0), new Vector3(0.2f, 0.006f, 0.001f), new Vector3(0.42f, 0.008f, -0.002f) },
             new[] { 0.0075f, 0.0070f, 0.0062f }, bark, true);
        Tube(new[] { new Vector3(0.42f, 0.008f, -0.002f), new Vector3(0.60f, 0.004f, 0f), new Vector3(0.70f, 0f, 0f) },
             new[] { 0.0060f, 0.0050f, 0.0044f }, peel, false);
        for (int side = -1; side <= 1; side += 2)
            Tube(new[] { new Vector3(0.695f, 0f, 0f), new Vector3(0.74f, 0f, 0.006f * side), new Vector3(StickLen, 0f, 0.0095f * side) },
                 new[] { 0.0034f, 0.0026f, 0.0008f }, peel, false);
        var m = new Mesh { name = "RoastStick" };
        m.SetVertices(V); m.SetNormals(N); m.subMeshCount = 2; m.SetTriangles(bark, 0); m.SetTriangles(peel, 1); m.RecalculateBounds();
        return m;
    }

    static Mesh SaveMesh(Mesh m, string path)
    {
        var have = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (have == null) { AssetDatabase.CreateAsset(m, path); log.Add("made " + path); return m; }
        EditorUtility.CopySerialized(m, have); have.name = System.IO.Path.GetFileNameWithoutExtension(path);
        EditorUtility.SetDirty(have); AssetDatabase.SaveAssets();
        return have;
    }

    static Material Mat(string path, Color c, float gloss)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); log.Add("made " + path); }
        m.color = c; m.SetFloat("_Glossiness", gloss); m.SetFloat("_Metallic", 0f); m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    // ================================================================================================================ pools (as R9Utensils)
    static VRCObjectPool Pool(Transform kit, string name, System.Func<GameObject> make, float lane)
    {
        var pt = kit.Find(name);
        if (pt == null) { pt = new GameObject(name).transform; pt.SetParent(kit, false); }
        var pool = pt.GetComponent<VRCObjectPool>();
        if (pool == null) pool = pt.gameObject.AddComponent<VRCObjectPool>();
        var have = (pool.Pool ?? new GameObject[0]).Where(g => g != null).ToList();
        if (have.Count > 0) { log.Add($"pool {name}: {have.Count} already"); return pool; }
        var g0 = make();
        if (g0 == null) { log.Add($"WARNING pool {name}: item not made"); return null; }
        g0.transform.SetParent(pt, true);
        var at = new Vector3(pt.position.x + 40f, -50f, pt.position.z + lane);
        g0.transform.position = at;
        var rb = g0.GetComponent<Rigidbody>(); if (rb != null) rb.position = at;
        g0.SetActive(false);
        pool.Pool = new[] { g0 }; EditorUtility.SetDirty(pool);
        log.Add($"pool {name}: made with {g0.name} (R9PoolCounts makes it 20)");
        return pool;
    }

    static Transform Spot(Transform parent, string name, string between1, string between2, Transform like, Vector3 fallback)
    {
        var s = parent.Find(name);
        if (s != null) return s;
        s = new GameObject(name).transform; s.SetParent(parent, false);
        var a = parent.Find(between1); var b = parent.Find(between2);
        var p = a != null && b != null ? (a.position + b.position) * 0.5f + Vector3.up * fallback.y : like.position + like.rotation * fallback;
        var r = a != null ? a.rotation : like.rotation;
        s.SetPositionAndRotation(p, r);
        log.Add($"{name} at {p:F2} ({(a != null && b != null ? "between " + between1 + " and " + between2 : "beside " + like.name)}): CHECK it in the shack");
        return s;
    }

    static int Add(ShackSpawner sp, VRCObjectPool pool, Transform spot, Vector3 spread)
    {
        int i = System.Array.IndexOf(sp.pools, pool);
        if (i >= 0) return i;
        var P = sp.pools.ToList(); var S = sp.spots.ToList(); var D = (sp.spread ?? new Vector3[0]).ToList(); var C = (sp.counts ?? new Text[0]).ToList();
        while (D.Count < P.Count) D.Add(Vector3.zero); while (C.Count < P.Count) C.Add(null);
        while (S.Count < P.Count) S.Add(null);
        P.Add(pool); S.Add(spot); D.Add(spread); C.Add(null);
        sp.pools = P.ToArray(); sp.spots = S.ToArray(); sp.spread = D.ToArray(); sp.counts = C.ToArray();
        log.Add($"spawner: pool {pool.name} is row {P.Count - 1}");
        return P.Count - 1;
    }

    static void Ghosts(IEnumerable<VRCObjectPool> pools)
    {
        var watch = GameObject.Find(CampsiteInteract.WatchName)?.GetComponent<HeldGhost>();
        if (watch == null) { log.Add("WARNING no PickupGroundWatch: no HeldGhost"); return; }
        UdonSharpEditorUtility.CopyUdonToProxy(watch);
        var all = (watch.all ?? new HeldGhost[0]).Where(x => x != null).ToList(); int before = all.Count;
        foreach (var p in pools)
            foreach (var g in p.Pool ?? new GameObject[0])
            {
                if (g == null) continue;
                var hg = g.GetComponent<HeldGhost>();
                if (hg == null) hg = g.AddUdonSharpComponent<HeldGhost>(); else UdonSharpEditorUtility.CopyUdonToProxy(hg);
                hg.solid = g.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger && !(c is MeshCollider mc && !mc.convex)).ToArray();
                hg.terrain = watch.terrain; hg.terrainMask = watch.terrainMask; hg.groundMask = watch.groundMask;
                UdonSharpEditorUtility.CopyProxyToUdon(hg); EditorUtility.SetDirty(hg);
                if (!all.Contains(hg)) all.Add(hg);
            }
        if (all.Count != before) { watch.all = all.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch); EditorUtility.SetDirty(watch); }
        log.Add($"HeldGhost: ground watch list {before} -> {all.Count}");
    }

    // ================================================================================================================ board
    // two rows (copies of the Fork and Axe rows, so they keep the board's look and their "where" line) at the bottom of
    // the list; R9TentPicker then moves them into Food / Fire
    static void Rows(Transform supply, ShackSpawner sp, int bi, int si)
    {
        var board = supply.Find("Board");
        var content = board != null ? board.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(t => t.name == "content") : null;
        if (content == null) { log.Add("WARNING no board list: rows not made"); return; }
        var bagLike = (content.Find("Item_Forks") ?? content.Find("Item_Knife")) as RectTransform;
        var stickLike = (content.Find("Item_Axe") ?? content.Find("Item_Knife")) as RectTransform;
        if (bagLike == null || stickLike == null) { log.Add("WARNING no Item_Forks / Item_Axe / Item_Knife row: rows not made"); return; }
        var have = new[] { content.Find("Item_MallowBags"), content.Find("Item_RoastSticks") };
        if (have[0] != null && have[1] != null)
        {
            Bind((RectTransform)have[0], sp, bi, "Marshmallows"); Bind((RectTransform)have[1], sp, si, "Roasting stick");
            log.Add("board: rows there already (rebound)"); return;
        }
        const float step = 86f;
        var rows = content.Cast<Transform>().Select(t => (RectTransform)t).ToList();
        float colX = rows.Where(t => t.name.StartsWith("Item_")).Max(t => t.anchoredPosition.x);
        float low = rows.Min(t => t.anchoredPosition.y) - step;
        var br = have[0] != null ? (RectTransform)have[0] : Clone(bagLike, "Item_MallowBags", new Vector2(0f, low));
        var sr = have[1] != null ? (RectTransform)have[1] : Clone(stickLike, "Item_RoastSticks", new Vector2(colX, low));
        content.sizeDelta += new Vector2(0f, step); EditorUtility.SetDirty(content);
        Bind(br, sp, bi, "Marshmallows"); Bind(sr, sp, si, "Roasting stick");
        log.Add($"board: Item_MallowBags and Item_RoastSticks at the bottom (y {low:F0}); run R9TentPicker to sort them into Food / Fire");
    }

    static RectTransform Clone(RectTransform src, string name, Vector2 pos)
    {
        var g = Object.Instantiate(src.gameObject, src.parent, false);
        g.name = name;
        var rt = (RectTransform)g.transform; rt.anchoredPosition = pos;
        return rt;
    }

    static void Bind(RectTransform row, ShackSpawner sp, int index, string label)
    {
        foreach (var t in row.GetComponentsInChildren<Text>(true))
        {
            if (t.name == "label") t.text = label;
            if (t.name == "count") { t.text = ""; if (index < sp.counts.Length) sp.counts[index] = t; }
            EditorUtility.SetDirty(t);
        }
        var sb = row.GetComponent<ShackButton>();
        if (sb == null) { log.Add("WARNING " + row.name + ": no ShackButton"); return; }
        UdonSharpEditorUtility.CopyUdonToProxy(sb);
        sb.spawner = sp; sb.index = index;
        UdonSharpEditorUtility.CopyProxyToUdon(sb); EditorUtility.SetDirty(sb);
        var btn = row.GetComponent<Button>();
        var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(sb);
        if (btn != null && ub != null)
        {
            bool ok = btn.onClick.GetPersistentEventCount() == 1 && btn.onClick.GetPersistentTarget(0) == ub;
            if (!ok)
            {
                while (btn.onClick.GetPersistentEventCount() > 0) UnityEventTools.RemovePersistentListener(btn.onClick, 0);
                UnityEventTools.AddStringPersistentListener(btn.onClick, ub.SendCustomEvent, "_Click");
                log.Add(row.name + ": click rebound to its own UdonBehaviour");
            }
            EditorUtility.SetDirty(btn);
        }
    }
}
