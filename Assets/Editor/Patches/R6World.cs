using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Components;

// Round 6 world notes (Cor's VR test 12-02 21:32), edited in place on the open scene (Assets/Campsite/TestForestVRC.unity).
// Idempotent: a second run finds everything done and changes nothing. Does not save the scene.
//  #1 every pickup (but the litter and the tent parts, which have their own) has a HeldGhost with its current solid
//     colliders and the ground settings; the PickupGroundWatch list is rebuilt from them (the code fix is in HeldGhost.cs)
//  #2 the duplicate log pile: the old placeholder stack Placeholders/PH_firewood (the real one is Woodcutting/CampWoodpile)
//  #3 the mound (the camp's chopping stump, alone in floor cell -4,-1) and the fire kit's shovel lying beside it
//  #4 the fog drifts again, slowly (CampLights.fogNoiseScroll, which CampLights writes into the fog at Start)
//  #5 the lake lapping: wide volumetric radius, glide settings on AmbiencePlayer (the code fix is in AmbiencePlayer.cs)
//  #7 the red placeholder wagon becomes Quaternius' CC0 wooden wagon (Prop_Wagon), fitted to the old one's footprint
//  #8 the inner tube and the pool noodle become synced pickups; the noodle is skinned along its length and floppy (VRCPhysBone)
public static class R6World
{
    const int PickupLayer = 13;
    const float Proximity = 4f;
    const string PropDir = "Assets/Campsite/Props/";
    static readonly List<string> log = new List<string>();

    public static string Apply()
    {
        log.Clear();
        var scene = EditorSceneManager.GetActiveScene();
        RemoveDuplicateLogs();
        RemoveMoundAndShovel();
        FogDrift();
        LakeAudio();
        Wagon();
        InnerTube();
        PoolNoodle();
        CoverPickups();   // last: picks up the new tube and noodle, drops the deleted shovel from the watch list
        EditorSceneManager.MarkSceneDirty(scene);
        string s = "[R6World] " + string.Join("; ", log);
        Debug.Log(s);
        return s;
    }

    [MenuItem("Campsite/Patches/R6World (round 6 world notes)")]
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

    // `root`-space bounds of its renderers (all, or only enabled ones)
    static Bounds LocalBounds(Transform root, IEnumerable<Renderer> rs)
    {
        bool any = false; var lb = new Bounds();
        foreach (var r in rs)
        {
            var b = r.bounds;
            for (int k = 0; k < 8; k++)
            {
                var p = root.InverseTransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)));
                if (!any) { lb = new Bounds(p, Vector3.zero); any = true; } else lb.Encapsulate(p);
            }
        }
        return lb;
    }

    static void Mat(Material m, Texture2D alb, Texture2D nrm, float smooth)
    {
        m.shader = Shader.Find("Campsite/Prop Fade");
        m.SetTexture("_MainTex", alb); m.color = Color.white;
        if (nrm != null) { m.SetTexture("_BumpMap", nrm); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP"); }
        m.SetFloat("_Glossiness", smooth); m.SetFloat("_Metallic", 0f);
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
    }

    static void NormalMap(string path)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti != null && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); }
    }

    // ---- #2 duplicate logs ----------------------------------------------------------------------------------------------
    static void RemoveDuplicateLogs()
    {
        var ph = FindPath("Placeholders/PH_firewood");
        var pile = FindPath("Woodcutting/CampWoodpile");
        if (ph == null) { log.Add("#2 placeholder log stack already gone"); return; }
        if (pile == null) { log.Add("#2 WARNING: no Woodcutting/CampWoodpile, kept PH_firewood"); return; }
        int n = ph.transform.childCount;
        Object.DestroyImmediate(ph);
        log.Add($"#2 removed Placeholders/PH_firewood ({n} log cylinders; the camp woodpile stays)");
    }

    // ---- #3 the mound and the shovel -------------------------------------------------------------------------------------
    public static bool RemoveShovel = true;   // Cor 12-03 06:46: "Remove the shovel and dirt mound"
    static void RemoveMoundAndShovel()
    {
        // the mossy "mound" is Poly Haven's tree_stump_01, the camp's chopping stump (CampsiteGround.DressCamp at camp
        // -3.2, -4.2 = world -87.2, -11.2). Since the floor-cell merge it sits alone in floor_cell_-4_-1 (its LOD0
        // renderers, collider and ChopBlock under tree_stump_01, its LOD1 merged into floor_cell_-4_-1_LOD1): the whole
        // cell goes when it holds nothing else.
        var stumpAt = new Vector3(-87.2f, 0f, -11.2f);
        Transform stump = null;
        foreach (var t in Object.FindObjectsOfType<Transform>(true))
        {
            if (t.name != "tree_stump_01") continue;
            var p = t.position; if (new Vector2(p.x - stumpAt.x, p.z - stumpAt.z).magnitude > 1.5f) continue;
            stump = t; break;
        }
        if (stump == null) log.Add("#3 mound already gone");
        else
        {
            var cell = stump.parent;
            bool alone = cell != null && cell.name.StartsWith("floor_cell_") &&
                cell.Cast<Transform>().All(c => c == stump || c.name == cell.name + "_LOD1");
            if (alone) { string nm = cell.name; Object.DestroyImmediate(cell.gameObject); log.Add($"#3 removed the mound: {nm} (the camp stump and its LOD1)"); }
            else
            {
                Object.DestroyImmediate(stump.gameObject);
                log.Add($"#3 removed the mound's tree_stump_01 from {(cell != null ? cell.name : "?")} (WARNING: the cell holds other props, so its merged LOD1 still draws the stump past ~40 m)");
            }
        }

        // the shovel beside it is the fire kit's (CampfireKit/Kit/shovel, FireShovel: dig dirt onto a fire or into the
        // bucket). Nothing points at it but PickupGroundWatch's list (rebuilt below); FireManager and FireBucket don't.
        if (!RemoveShovel) { log.Add("#3 shovel kept (awaiting Cor: shovel or paper towel?)"); return; }
        var shovel = FindPath("CampfireKit/Kit/shovel");
        if (shovel == null) { log.Add("shovel already gone"); return; }
        int scrubbed = Scrub(shovel);
        Object.DestroyImmediate(shovel);
        log.Add($"#3 removed CampfireKit/Kit/shovel ({scrubbed} references nulled)");
    }

    // null every U# field (or array slot) that points into `dying`; arrays of HeldGhost lose the slot instead (the
    // watch list), other arrays keep their length so parallel arrays stay aligned
    static int Scrub(GameObject dying)
    {
        var set = new HashSet<Object>();
        foreach (var t in dying.GetComponentsInChildren<Transform>(true)) { set.Add(t.gameObject); foreach (var c in t.GetComponents<Component>()) if (c != null) set.Add(c); }
        int n = 0;
        var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        foreach (var b in Object.FindObjectsOfType<UdonSharpBehaviour>(true))
        {
            if (b == null || set.Contains(b)) continue;
            bool changed = false;
            foreach (var f in b.GetType().GetFields(flags))
            {
                if (typeof(Object).IsAssignableFrom(f.FieldType))
                {
                    var v = f.GetValue(b) as Object;
                    if (v != null && set.Contains(v)) { f.SetValue(b, null); changed = true; n++; }
                }
                else if (f.FieldType.IsArray && typeof(Object).IsAssignableFrom(f.FieldType.GetElementType()))
                {
                    var arr = f.GetValue(b) as System.Array; if (arr == null) continue;
                    var et = f.FieldType.GetElementType();
                    bool hit = false; var keep = new List<object>();
                    for (int i = 0; i < arr.Length; i++)
                    {
                        var o = arr.GetValue(i) as Object;
                        if (o != null && set.Contains(o)) { hit = true; n++; if (et != typeof(HeldGhost)) keep.Add(null); }
                        else keep.Add(arr.GetValue(i));
                    }
                    if (!hit) continue;
                    var na = System.Array.CreateInstance(et, keep.Count);
                    for (int i = 0; i < keep.Count; i++) na.SetValue(keep[i], i);
                    f.SetValue(b, na); changed = true;
                }
            }
            if (changed) { UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b); log.Add($"  {b.name}.{b.GetType().Name} referenced it"); }
        }
        return n;
    }

    // ---- #4 fog drift -------------------------------------------------------------------------------------------------
    // RED_SIM NoiseScrolling is in noise-texture repeats a second (tiling 0.25/m, so 0.04 = 0.16 m/s); its prefab
    // default (0, 0.2, 0) slid the noise down at 0.8 m/s, round 5's (0.012, 0, 0.006) barely moved. Now a slow fall with
    // a sideways drift, about a quarter of the old speed.
    static readonly Vector3 FogScroll = new Vector3(0.02f, 0.035f, 0.012f);
    static void FogDrift()
    {
        int n = 0;
        foreach (var cl in Object.FindObjectsOfType<CampLights>(true))
        {
            if (cl.fogNoiseScroll == FogScroll) continue;
            cl.fogNoiseScroll = FogScroll; UdonSharpEditorUtility.CopyProxyToUdon(cl); EditorUtility.SetDirty(cl); n++;
        }
        // the fog itself too, so the editor and a scene without CampLights look the same
        foreach (var m in Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b != null && b.GetType().Name == "VolumetricFogManager"))
        {
            var so = new SerializedObject(m); var pr = so.FindProperty("NoiseScrolling");
            if (pr != null && pr.vector3Value != FogScroll) { pr.vector3Value = FogScroll; so.ApplyModifiedPropertiesWithoutUndo(); n++; }
            CampsiteBuild.SetUdon(m, "NoiseScrolling", FogScroll);
        }
        log.Add($"#4 fog noise scroll {FogScroll} ({n} set)");
    }

    // ---- #5 lake audio ------------------------------------------------------------------------------------------------
    static void LakeAudio()
    {
        var amb = Object.FindObjectOfType<AmbiencePlayer>(true);
        if (amb == null) { log.Add("#5 WARNING: no AmbiencePlayer"); return; }
        amb.lakeSwitch = 3f; amb.lakeMinDist = 5f; amb.lakeGlide = 1.5f;
        UdonSharpEditorUtility.CopyProxyToUdon(amb); EditorUtility.SetDirty(amb);
        int n = 0;
        // a wide source: inside its volumetric radius VRChat spreads it around the head instead of pinning it to one ear
        foreach (var (src, radius) in new[] { (amb.lakeSource, 8f), (amb.frogSource, 10f) })
        {
            if (src == null) continue;
            var sp = src.GetComponent<VRCSpatialAudioSource>();
            if (sp != null && Mathf.Abs(sp.VolumetricRadius - radius) > 0.01f) { sp.VolumetricRadius = radius; EditorUtility.SetDirty(sp); n++; }
            if (Mathf.Abs(src.spread - 120f) > 0.01f) { src.spread = 120f; EditorUtility.SetDirty(src); }
        }
        log.Add($"#5 lake: glide/hysteresis set, {n} volumetric radii widened");
    }

    // ---- #7 the wagon -------------------------------------------------------------------------------------------------
    const string WagonDir = PropDir + "Wagon/";
    static void Wagon()
    {
        var ph = FindPath("Placeholders/PH_wagon");
        if (ph == null) { log.Add("#7 WARNING: no Placeholders/PH_wagon"); return; }
        if (ph.transform.Find("wagon_model") != null) { log.Add("#7 wagon already swapped"); return; }
        var mi = AssetImporter.GetAtPath(WagonDir + "Prop_Wagon.fbx") as ModelImporter;
        if (mi == null) { log.Add("#7 WARNING: Prop_Wagon.fbx not imported"); return; }
        if (mi.materialImportMode != ModelImporterMaterialImportMode.None || mi.importAnimation || mi.importCameras || mi.importLights)
        { mi.materialImportMode = ModelImporterMaterialImportMode.None; mi.importAnimation = false; mi.importCameras = false; mi.importLights = false; mi.SaveAndReimport(); }
        NormalMap(WagonDir + "T_WoodTrim_Normal.png");
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(WagonDir + "Prop_Wagon.fbx");
        var matPath = WagonDir + "wagon_wood.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (mat == null) { mat = new Material(Shader.Find("Campsite/Prop Fade")); AssetDatabase.CreateAsset(mat, matPath); }
        Mat(mat, AssetDatabase.LoadAssetAtPath<Texture2D>(WagonDir + "T_WoodTrim_BaseColor.png"), AssetDatabase.LoadAssetAtPath<Texture2D>(WagonDir + "T_WoodTrim_Normal.png"), 0.18f);

        // the old one's footprint, in its own space
        var tr = ph.transform;
        var oldRs = ph.GetComponentsInChildren<Renderer>(true).ToArray();
        var ob = LocalBounds(tr, oldRs);
        var g = (GameObject)PrefabUtility.InstantiatePrefab(model, tr);
        g.name = "wagon_model";
        g.transform.localPosition = Vector3.zero; g.transform.localRotation = Quaternion.identity; g.transform.localScale = Vector3.one;
        var rs = g.GetComponentsInChildren<Renderer>(true);
        foreach (var r in rs) { r.sharedMaterials = Enumerable.Repeat(mat, r.sharedMaterials.Length).ToArray(); r.shadowCastingMode = ShadowCastingMode.On; }
        var nb = LocalBounds(tr, rs);
        // long side along the old one's long side
        bool oldX = ob.size.x >= ob.size.z, newX = nb.size.x >= nb.size.z;
        if (oldX != newX) { g.transform.localRotation = Quaternion.Euler(0, 90, 0); nb = LocalBounds(tr, rs); }
        float oldLong = Mathf.Max(ob.size.x, ob.size.z), newLong = Mathf.Max(nb.size.x, nb.size.z);
        float s = newLong > 1e-4f ? oldLong * 1.15f / newLong : 1f;   // a little longer than the box (the handle)
        g.transform.localScale = Vector3.one * s;
        nb = LocalBounds(tr, rs);
        g.transform.localPosition += new Vector3(ob.center.x - nb.center.x, ob.min.y - nb.min.y, ob.center.z - nb.center.z);
        nb = LocalBounds(tr, rs);
        // one box to bump into and set things on (the old wagon had none)
        var bc = ph.GetComponent<BoxCollider>(); if (bc == null) bc = ph.AddComponent<BoxCollider>();
        bc.center = nb.center; bc.size = new Vector3(nb.size.x, nb.size.y * 0.8f, nb.size.z);
        int old = 0;
        foreach (var r in oldRs) { if (r != null) { Object.DestroyImmediate(r.gameObject); old++; } }
        log.Add($"#7 wagon: Quaternius Prop_Wagon at scale {s:F3} ({nb.size.x:F2} x {nb.size.y:F2} x {nb.size.z:F2} m), {old} placeholder parts removed");
    }

    // ---- #8 inner tube and pool noodle ----------------------------------------------------------------------------------
    static void MakePickup(GameObject g, string label, float mass)
    {
        g.layer = PickupLayer;
        var rb = g.GetComponent<Rigidbody>(); if (rb == null) rb = g.AddComponent<Rigidbody>();
        rb.mass = mass; rb.drag = 0.2f; rb.angularDrag = 0.6f; rb.isKinematic = false; rb.useGravity = true;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        var pk = g.GetComponent<VRCPickup>(); if (pk == null) pk = g.AddComponent<VRCPickup>();
        pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = label; pk.UseText = ""; pk.proximity = Proximity;
        if (g.GetComponent<VRCObjectSync>() == null) g.AddComponent<VRCObjectSync>();
        foreach (var t in g.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = PickupLayer;
    }

    static void InnerTube()
    {
        var g = FindPath("Placeholders/PH_innertube");
        if (g == null) { log.Add("#8 WARNING: no PH_innertube"); return; }
        bool had = g.GetComponent<VRCPickup>() != null;
        if (g.GetComponent<Collider>() == null)
        {
            // a flat box around the ring: rests flat, rolls a little on its edge
            var lb = LocalBounds(g.transform, g.GetComponentsInChildren<Renderer>(true));
            var bc = g.AddComponent<BoxCollider>(); bc.center = lb.center; bc.size = Vector3.Max(lb.size, Vector3.one * 0.02f);
        }
        MakePickup(g, "Inner tube", 1.2f);
        log.Add(had ? "#8 inner tube already a pickup" : "#8 inner tube: pickup + object sync");
    }

    // the noodle mesh (CampsitePlaceholders.NoodleMesh) lies along its local x, 1.5 m long, centred. Skinned to 9 bones
    // along x (a centre bone and two chains of four out to the ends), so held anywhere both ends flop.
    const int Seg = 4;
    static void PoolNoodle()
    {
        var root = FindPath("Placeholders/PH_pool_noodle");
        if (root == null) { log.Add("#8 WARNING: no PH_pool_noodle"); return; }
        var ng = root.transform.Find("noodle");
        if (ng == null) { log.Add("#8 WARNING: no PH_pool_noodle/noodle"); return; }
        bool had = root.GetComponent<VRCPickup>() != null;

        var smr = ng.GetComponent<SkinnedMeshRenderer>();
        if (smr == null)
        {
            var mf = ng.GetComponent<MeshFilter>(); var mr = ng.GetComponent<MeshRenderer>();
            if (mf == null || mf.sharedMesh == null || mr == null) { log.Add("#8 WARNING: noodle has no mesh"); return; }
            var src = mf.sharedMesh; var mats = mr.sharedMaterials;
            var b = src.bounds; float x0 = b.min.x, x1 = b.max.x, len = x1 - x0, cx = b.center.x;

            // bones: centre, then left chain and right chain, each a child of the one before
            var boneRoot = new GameObject("noodle_bones").transform; boneRoot.SetParent(ng, false);
            var bones = new Transform[1 + 2 * Seg]; var bx = new float[bones.Length];
            var c = new GameObject("bone_c").transform; c.SetParent(boneRoot, false); c.localPosition = new Vector3(cx, 0, 0);
            bones[0] = c; bx[0] = cx;
            for (int side = 0; side < 2; side++)
            {
                Transform parent = c; float dir = side == 0 ? -1f : 1f;
                for (int k = 1; k <= Seg; k++)
                {
                    var t = new GameObject((side == 0 ? "bone_l" : "bone_r") + k).transform;
                    t.SetParent(parent, false); t.localPosition = new Vector3(dir * len * 0.5f / Seg, 0, 0);
                    int idx = side == 0 ? k : Seg + k;
                    bones[idx] = t; bx[idx] = cx + dir * len * 0.5f * k / Seg; parent = t;
                }
            }
            // weights: each vertex between the two bones on either side of it, by x
            var mesh = Object.Instantiate(src); mesh.name = "noodle_skinned";
            var vs = mesh.vertices; var bw = new BoneWeight[vs.Length];
            for (int i = 0; i < vs.Length; i++)
            {
                float x = vs[i].x; float f = (x - cx) / (len * 0.5f) * Seg;   // -Seg..Seg
                float af = Mathf.Clamp(Mathf.Abs(f), 0f, Seg);
                int lo = Mathf.Min(Mathf.FloorToInt(af), Seg - 1); float w = af - lo;
                int a = lo == 0 ? 0 : (f < 0 ? lo : Seg + lo);
                int bIdx = f < 0 ? lo + 1 : Seg + lo + 1;
                bw[i] = new BoneWeight { boneIndex0 = a, weight0 = 1f - w, boneIndex1 = bIdx, weight1 = w };
            }
            mesh.boneWeights = bw;
            mesh.bindposes = bones.Select(t => t.worldToLocalMatrix * ng.localToWorldMatrix).ToArray();
            System.IO.Directory.CreateDirectory(PropDir + "Noodle");
            var path = PropDir + "Noodle/noodle_skinned.asset";
            var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (old != null) { EditorUtility.CopySerialized(mesh, old); Object.DestroyImmediate(mesh); mesh = old; EditorUtility.SetDirty(old); }
            else AssetDatabase.CreateAsset(mesh, path);

            Object.DestroyImmediate(mr); Object.DestroyImmediate(mf);
            smr = ng.gameObject.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh; smr.sharedMaterials = mats; smr.bones = bones; smr.rootBone = c;
            smr.quality = SkinQuality.Bone2; smr.updateWhenOffscreen = false;
            smr.localBounds = new Bounds(Vector3.zero, new Vector3(len * 1.1f, len, len));   // room to flop, in root-bone space
            smr.lightProbeUsage = LightProbeUsage.BlendProbes; smr.reflectionProbeUsage = ReflectionProbeUsage.Off;

            var pb = boneRoot.gameObject.AddComponent<VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone>();
            var so = new SerializedObject(pb);
            void F(string n, float v) { var p = so.FindProperty(n); if (p != null) p.floatValue = v; else Debug.LogWarning("[R6World] VRCPhysBone has no " + n); }
            void E(string n, int v)
            {
                var p = so.FindProperty(n); if (p == null) { Debug.LogWarning("[R6World] VRCPhysBone has no " + n); return; }
                if (p.propertyType == SerializedPropertyType.Enum) p.enumValueIndex = v;
                else if (p.propertyType == SerializedPropertyType.Boolean) p.boolValue = v != 0;
                else p.intValue = v;
            }
            so.FindProperty("rootTransform").objectReferenceValue = c;
            E("multiChildType", 0);        // Ignore: the centre bone stays with the pickup, both chains swing
            F("pull", 0.12f);              // soft foam: slow to straighten
            F("spring", 0.35f);            // keeps swinging a little (Simplified integration's "spring" = momentum)
            F("stiffness", 0.1f);
            F("gravity", 0.25f);           // droops when held level
            F("gravityFalloff", 0.7f);     // ... but lying as made (flat on the ground) it barely sinks
            F("immobile", 0f);
            F("radius", 0.035f);
            E("allowCollision", 0); E("allowGrabbing", 0); E("allowPosing", 0);   // a pickup, not a bone to grab
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        if (root.GetComponent<Collider>() == null)
        {
            var b = smr.sharedMesh.bounds;   // noodle-local (the child has no scale); the root's capsule along its x
            var cc = root.AddComponent<CapsuleCollider>(); cc.direction = 0;
            cc.center = root.transform.InverseTransformPoint(ng.TransformPoint(b.center));
            cc.radius = Mathf.Max(b.extents.y, b.extents.z); cc.height = b.size.x;
        }
        MakePickup(root, "Pool noodle", 0.15f);
        log.Add(had ? "#8 pool noodle already done" : "#8 pool noodle: skinned to 9 bones, VRCPhysBone, pickup + object sync");
    }

    // ---- #1 every pickup has a HeldGhost; the watch list is rebuilt ---------------------------------------------------------
    static void CoverPickups()
    {
        var watchGo = GameObject.Find(CampsiteInteract.WatchName);
        var watch = watchGo != null ? watchGo.GetComponent<HeldGhost>() : null;
        if (watch == null) { log.Add("#1 WARNING: no PickupGroundWatch HeldGhost"); return; }
        var terrain = watch.terrain;
        if (terrain == null) { var tt = Terrain.activeTerrain; if (tt == null) tt = Object.FindObjectOfType<Terrain>(); if (tt != null) terrain = tt.GetComponent<TerrainCollider>(); }
        int added = 0, fixedSolid = 0, ground = 0;
        var all = new List<HeldGhost>();
        foreach (var pk in Object.FindObjectsOfType<VRCPickup>(true))
        {
            var g = pk.gameObject;
            if (g.GetComponents<UdonSharpBehaviour>().Any(b => b != null && b.GetType().Name.StartsWith("Tent"))) continue;   // TentPart lifts its own
            if (g.GetComponent<LitterPiece>() != null) continue;                                                             // the litter manager's
            var solid = g.GetComponentsInChildren<Collider>(true)
                .Where(c => !c.isTrigger && !(c is MeshCollider mc && !mc.convex) && !(c is TerrainCollider))
                .Where(c => c.GetComponentInParent<VRCPickup>(true) == pk)
                .ToArray();
            if (solid.Length == 0) continue;
            var hg = g.GetComponent<HeldGhost>();
            bool dirty = false;
            if (hg == null) { hg = g.AddUdonSharpComponent<HeldGhost>(); added++; dirty = true; }
            if (hg.solid == null || !hg.solid.SequenceEqual(solid)) { hg.solid = solid; fixedSolid++; dirty = true; }
            if (hg.terrain != terrain || hg.terrainMask != watch.terrainMask || hg.groundMask != watch.groundMask)
            { hg.terrain = terrain; hg.terrainMask = watch.terrainMask; hg.groundMask = watch.groundMask; ground++; dirty = true; }
            if (dirty) { UdonSharpEditorUtility.CopyProxyToUdon(hg); EditorUtility.SetDirty(hg); }
            all.Add(hg);
        }
        bool listChanged = watch.all == null || !watch.all.SequenceEqual(all);
        if (listChanged) { watch.all = all.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch); EditorUtility.SetDirty(watch); }
        log.Add($"#1 HeldGhost on {all.Count} pickups ({added} added, {fixedSolid} collider lists refreshed, {ground} ground settings fixed), watch list {(listChanged ? "rebuilt" : "unchanged")}");
    }
}
