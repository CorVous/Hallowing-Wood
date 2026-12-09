using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Components;

// Interaction pass over the finished VRChat scene (after every kit is in), from Cor's 12-01 VR test:
//  - the packaged food on the picnic table becomes synced pickups (they were static props); the cookable food there is
//    CookFood since Cor 12-02 #10 (built by the cooking kit, CookTableFood), not in this list;
//  - every pickup gets HeldGhost: its solid colliders turn into triggers while held, so held things don't drag on
//    the ground or fight other colliders; dropped, it is first lifted out of whatever it sank into, and the
//    PickupGroundWatch object's HeldGhost puts back anything that fell through the terrain (Cor 12-02 #19). The tent
//    kit is left alone (Cor's own work); its scripts can call SettleOnGround on the watch object.
// Idempotent: run again on a scene that has it and nothing doubles up. Called from CampsiteVRC.ExportLocalTest.
public static class CampsiteInteract
{
    const int PickupLayer = 13;
    static readonly string[] Food = { "PH_sriracha", "PH_bbq_sauce", "PH_mayo", "SCAN_pantry_broth", "PH_top_ramen", "PH_egg_carton",
        "PH_chicken_tray", "SCAN_buns" };

    public static void ProgramAsset()
    {
        const string asset = "Assets/Campsite/Scripts/HeldGhost.asset";
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(asset) != null) return;
        var pa = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
        pa.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Campsite/Scripts/HeldGhost.cs");
        AssetDatabase.CreateAsset(pa, asset);
        AssetDatabase.SaveAssets();
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync(new UdonSharp.Compiler.UdonSharpCompileOptions { IsEditorBuild = true });
    }

    public static void Apply()
    {
        ProgramAsset();
        int food = FoodPickups();
        int ghosts = 0, skipped = 0, boxed = 0;
        // the ground HeldGhost lifts dropped things onto, and checks fallen ones against (Cor 12-02 #19); CampsiteVRC adds
        // the terrain's collider before this pass
        var terrainGo = Terrain.activeTerrain != null ? Terrain.activeTerrain : Object.FindObjectOfType<Terrain>();
        var terrainCol = terrainGo != null ? terrainGo.GetComponent<TerrainCollider>() : null;
        if (terrainCol == null) Debug.LogWarning("[Campsite] interact: no terrain collider, HeldGhost can't find the ground under fallen pickups");
        var allGhosts = new List<HeldGhost>();
        foreach (var pk in Object.FindObjectsOfType<VRCPickup>(true))
        {
            var g = pk.gameObject;
            // grab from further away (Cor 12-02 round 2: "I would like the grab distance to be further away for all items")
            pk.proximity = Proximity;
            // VRChat grabs a pickup by a collider on its own GameObject: one that only has colliders on children gets a box
            if (g.GetComponent<Collider>() == null) { BoxAround(g); boxed++; }
            if (g.GetComponents<UdonSharpBehaviour>().Any(b => b != null && b.GetType().Name.StartsWith("Tent"))) { skipped++; continue; }
            if (g.GetComponent<LitterPiece>() != null) continue;   // trash: the litter manager handles held pieces
            var solid = g.GetComponentsInChildren<Collider>(true)
                .Where(c => !c.isTrigger && !(c is MeshCollider mc && !mc.convex) && !(c is TerrainCollider))
                .Where(c => c.GetComponentInParent<VRCPickup>(true) == pk)   // not a nested pickup's own
                .ToArray();
            if (solid.Length == 0) continue;
            var hg = g.GetComponent<HeldGhost>();
            if (hg == null) hg = g.AddUdonSharpComponent<HeldGhost>();
            hg.solid = solid;
            Ground(hg, terrainCol);
            UdonSharpEditorUtility.CopyProxyToUdon(hg);
            allGhosts.Add(hg);
            ghosts++;
        }
        // the watchdog: one HeldGhost with no pickup, walking all of them a few a frame (fell through the ground?)
        var watchGo = GameObject.Find(WatchName) ?? new GameObject(WatchName);
        var watch = watchGo.GetComponent<HeldGhost>(); if (watch == null) watch = watchGo.AddUdonSharpComponent<HeldGhost>();
        watch.solid = new Collider[0]; Ground(watch, terrainCol);
        watch.all = allGhosts.ToArray(); watch.perFrame = 3;
        UdonSharpEditorUtility.CopyProxyToUdon(watch);
        // the tent kit (its own scripts) can settle its dropped parts with the same code: wired when TentManager has a
        // public HeldGhost groundWatch field (reflection, so this compiles before and after the tent side adds it)
        foreach (var tm in Object.FindObjectsOfType<TentManager>(true))
        {
            var f = typeof(TentManager).GetField("groundWatch");
            if (f == null || f.FieldType != typeof(HeldGhost)) break;
            f.SetValue(tm, watch); UdonSharpEditorUtility.CopyProxyToUdon(tm);
        }
        // the lake's surface level, for the fog patch (Tools/redsim_fog_waterclamp.py ends fog rays at the water)
        System.IO.File.WriteAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../../_lake_level.txt")),
            CampsiteBuild.LakeLevel.ToString("F3", System.Globalization.CultureInfo.InvariantCulture));
        int tables = WalkThroughTables();
        // Light Volumes in the fog at half strength (Cor 12-03); also set in CampsiteBuild, repeated here so an export
        // from an older base scene still gets it
        foreach (var m in Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b != null && b.GetType().Name == "VolumetricFogManager"))
        {
            var so = new SerializedObject(m); var pr = so.FindProperty("PointLightsBrightness");
            if (pr != null) { pr.floatValue = 0.5f; so.ApplyModifiedPropertiesWithoutUndo(); }
            CampsiteBuild.SetUdon(m, "PointLightsBrightness", 0.5f);
        }
        PanSizzle();
        Debug.Log($"[Campsite] interact: {food} food pickups on the picnic table, HeldGhost on {ghosts} pickups ({skipped} tent parts left alone; drop lift + fell-through watch on {watch.all.Length}, terrain {(terrainCol != null ? "found" : "MISSING")}), {boxed} pickups given a box collider, proximity {Proximity}, {tables} table colliders walk-through");
    }

    // the camp board's "phantom pusher" row drives the tent (the two kits are placed by separate save hooks)
    static void WireTentPhantom()
    {
        var lights = Object.FindObjectOfType<CampLights>(true); var tent = Object.FindObjectOfType<TentManager>(true);
        var btn = Object.FindObjectsOfType<CampButton>(true).FirstOrDefault(b => b.eventName == "_TentPhantom");
        if (lights == null || tent == null || btn == null) { Debug.LogWarning($"[Campsite] interact: tent phantom switch not wired (lights {lights != null}, tent {tent != null}, button {btn != null})"); return; }
        lights.tent = tent; UdonSharpEditorUtility.CopyProxyToUdon(lights);
        tent.phantomButton = btn; UdonSharpEditorUtility.CopyProxyToUdon(tent);
    }

    // the skillet's sizzle loop (CC0, Cooking/Audio/sizzle.ogg); CookVessel sets its volume from the heat
    static void PanSizzle()
    {
        const string clipPath = "Assets/Cooking/Audio/sizzle.ogg";
        var imp = AssetImporter.GetAtPath(clipPath) as AudioImporter;
        if (imp != null)
        {
            var st = imp.defaultSampleSettings;
            if (!imp.forceToMono || st.loadType != AudioClipLoadType.CompressedInMemory || st.compressionFormat != AudioCompressionFormat.Vorbis)
            { imp.forceToMono = true; st.loadType = AudioClipLoadType.CompressedInMemory; st.compressionFormat = AudioCompressionFormat.Vorbis; st.quality = 0.5f; imp.defaultSampleSettings = st; imp.SaveAndReimport(); }
        }
        var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(clipPath);
        if (clip == null) { Debug.LogWarning("[Campsite] interact: no sizzle clip"); return; }
        foreach (var v in Object.FindObjectsOfType<CookVessel>(true))
        {
            if (v.kind != 0) continue;
            var t = v.transform.Find("sizzle"); var g = t != null ? t.gameObject : new GameObject("sizzle");
            g.transform.SetParent(v.transform, false);
            var a = g.GetComponent<AudioSource>(); if (a == null) a = g.AddComponent<AudioSource>();
            a.clip = clip; a.loop = true; a.playOnAwake = false; a.volume = 0f; a.spatialBlend = 1f;
            a.rolloffMode = AudioRolloffMode.Linear; a.minDistance = 0.6f; a.maxDistance = 9f; a.priority = 120;
            v.sizzle = a; UdonSharpEditorUtility.CopyProxyToUdon(v);
        }
    }

    // the object whose HeldGhost runs the fell-through watchdog; tent scripts can reach it by this name in the editor and
    // call its SettleOnGround(root, colliders)
    public const string WatchName = "PickupGroundWatch";

    static void Ground(HeldGhost hg, TerrainCollider terrainCol)
    {
        hg.terrain = terrainCol;
        hg.terrainMask = terrainCol != null ? 1 << terrainCol.gameObject.layer : 1;
        // what a dropped thing may rest on: Default (terrain, roads, bridges), Environment (trunks), Walkthrough (tables),
        // Foliage (the floor cells' rocks, stumps and logs)
        hg.groundMask = 1 | (1 << 11) | (1 << WalkthroughLayer) | (1 << 23);
    }

    const float Proximity = 4f;      // m, VRChat pickup reach (was the default 2)
    const int WalkthroughLayer = 17;  // VRChat "Walkthrough": collides with everything but players

    static void BoxAround(GameObject g)
    {
        var rs = g.GetComponentsInChildren<Renderer>(); if (rs.Length == 0) return;
        var tr = g.transform; var lb = new Bounds(tr.InverseTransformPoint(rs[0].bounds.center), Vector3.zero);
        foreach (var r in rs) { var b = r.bounds; for (int k = 0; k < 8; k++) lb.Encapsulate(tr.InverseTransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)))); }
        var bc = g.AddComponent<BoxCollider>(); bc.center = lb.center; bc.size = Vector3.Max(lb.size, Vector3.one * 0.02f);
        foreach (var c in g.GetComponentsInChildren<Collider>(true)) if (c != bc && !c.isTrigger && c.GetComponentInParent<VRCPickup>(true) == g.GetComponent<VRCPickup>()) c.enabled = false;
    }

    // tables: players walk through them, things still rest on them (Cor 12-02 round 2: "tables should not have player
    // collision"). The cooking kit's ground mask learns the layer so food and dishes still land on its table.
    static int WalkThroughTables()
    {
        int n = 0;
        foreach (var c in Object.FindObjectsOfType<Collider>(true))
        {
            if (c.isTrigger || c is TerrainCollider || c.GetComponentInParent<VRCPickup>(true) != null) continue;
            bool table = false;
            for (var t = c.transform; t != null && !table; t = t.parent) { var nm = t.name.ToLowerInvariant(); table = nm.Contains("table") && !nm.Contains("tablet"); }
            if (!table) continue;
            c.gameObject.layer = WalkthroughLayer; n++;
        }
        foreach (var k in Object.FindObjectsOfType<CookKitchen>(true))
        {
            k.groundMask = k.groundMask | (1 << WalkthroughLayer);
            UdonSharpEditorUtility.CopyProxyToUdon(k);
        }
        return n;
    }

    // the picnic-table food: a box collider round each item, a rigidbody, a pickup and object sync
    static int FoodPickups()
    {
        int n = 0;
        // the scanned picnic table has no collider: give its top one (centre camp + (5.5, 4.5), yaw 25, long side along
        // its local z, top where the food stands), so dropped food rests on it
        var tableTop = GameObject.Find("PicnicTableTop")?.GetComponent<BoxCollider>();
        if (tableTop == null)
        {
            var items = Food.Select(GameObject.Find).Where(g => g != null).ToArray();
            if (items.Length > 0)
            {
                float topY = items.Min(g => g.transform.position.y);
                var c = CampsiteLayout.Camp;
                var tt = new GameObject("PicnicTableTop");
                tt.layer = WalkthroughLayer;   // players walk through, things rest on it
                tt.transform.SetPositionAndRotation(new Vector3(c.x + 5.5f, topY - 0.025f, c.y + 4.5f), Quaternion.Euler(0, 25, 0));
                tableTop = tt.AddComponent<BoxCollider>(); tableTop.size = new Vector3(0.8f, 0.05f, 3.0f);
            }
        }
        var names = Food.ToList();
        // (the one-pickup-per-vegetable split of 12-02 round 3 is gone: potatoes, tomatoes, mushrooms, corn and patties are
        // one CookFood each now, made by CookTableFood)
        foreach (var name in names)
        {
            var g = GameObject.Find(name);
            if (g == null) { Debug.LogWarning("[Campsite] interact: no " + name); continue; }
            if (g.GetComponent<VRCPickup>() != null) { n++; continue; }
            foreach (var t in g.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
            foreach (var c in g.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            var rs = g.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) continue;
            var tr = g.transform;
            var lb = new Bounds(tr.InverseTransformPoint(rs[0].bounds.center), Vector3.zero);
            foreach (var r in rs)
            {
                var b = r.bounds;
                for (int k = 0; k < 8; k++)
                    lb.Encapsulate(tr.InverseTransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1))));
            }
            g.layer = PickupLayer;
            // the egg carton and the chicken tray hold CookFoods (eggs, breasts): their box stops below them, or the
            // falling carton would start inside the eggs' boxes and be shoved off the table
            if (name == "PH_egg_carton" || name == "PH_chicken_tray") lb = new Bounds(new Vector3(lb.center.x, lb.min.y + 0.0025f, lb.center.z), new Vector3(lb.size.x, 0.005f, lb.size.z));
            var bc = g.AddComponent<BoxCollider>(); bc.center = lb.center; bc.size = Vector3.Max(lb.size, new Vector3(0.03f, 0.005f, 0.03f));
            var rb = g.AddComponent<Rigidbody>();
            rb.mass = Mathf.Clamp(lb.size.x * lb.size.y * lb.size.z * 400f, 0.1f, 2f); rb.drag = 0.1f; rb.angularDrag = 0.5f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            // something solid under it (the table top)? Otherwise keep it put until someone picks it up
            Physics.SyncTransforms();
            var foot = tr.TransformPoint(new Vector3(lb.center.x, lb.min.y, lb.center.z));
            bool supported = (tableTop != null && (tableTop.ClosestPoint(foot) - foot).sqrMagnitude < 0.06f * 0.06f)
                || Physics.Raycast(foot + Vector3.up * 0.05f, Vector3.down, 0.3f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore);
            if (!supported) { rb.isKinematic = true; Debug.LogWarning("[Campsite] interact: nothing under " + name + " (foot " + foot + ", table top " + (tableTop != null ? tableTop.bounds.ToString() : "none") + "), kept kinematic"); }
            var pk = g.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes;
            pk.InteractionText = name.Substring(name.IndexOf('_') + 1).Replace('_', ' ');
            g.AddComponent<VRCObjectSync>();
            n++;
        }
        return n;
    }
}
