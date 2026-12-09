using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Round 31 cabins (Cor's VR test 12-03, 5:41-7:20). The two cabins by the west trail: "the trail cabin" is
// BuildingsKit/TrailCaretaker_1 (its teleport spot is called "Trail cabin"), and "the other cabin", 34 m from it, is
// BuildingsKit/OldHut (the abandoned hut: in the video, its open gables show the sky). Edits the open scene
// (Assets/Campsite/TestForestVRC.unity) in place; idempotent (everything it adds lives in its own R31* objects, rebuilt
// each run; the lift is measured each run and is 0 the second time); does not save the scene.
//   Floor     "strange hitbox, I cannot even walk into it, the wood floor is sticking out of the door": both models sit
//             sunk into the slope. The trail cabin's plank deck (R6Deck) had to go 0.7 m over the model's base to clear
//             the ground, so it crossed its doorway 0.7 m over the sill, with only 1.35 m of headroom, and ran 8 cm out
//             through the door. The old hut's floor lies under the ground (up to 0.19 m) and its doorway has 1.65 m
//             over the ground. Now the shell (the model and the door) is lifted so the door sill sits on the floor and
//             the floor clears the ground everywhere inside: the trail cabin's deck stays where it is and the shell
//             comes up to it; the old hut's shell comes up until its floor clears the ground, and the furniture, the
//             supplies on it and the things on the floor come up with the floor. The deck is cut back to the inside of
//             the walls (no more wood out of the door). A plank skirt hides the gap under the lifted walls on the low
//             side (no collider), and a step goes in front of a door that now stands over the ground.
//             The walls' colliders are the walls' own meshes (concave MeshColliders, no box over the room): they stay.
//   Roof      "the roof is just kind of missing some textures": the old hut's gables were open (only the trusses), so
//             the sky showed through over both end walls, and its back wall (R9OldHutWall) left a 0.9 m gap at the
//             back left corner. Plank infill (R31Infill under the model): both gables boarded up under the roof, the
//             gap closed (with a collider).
//   Boards    "both cabins boarded up with wood ... you have to use an axe on the door": three planks nailed across
//             each door (R31Boards: CabinBoards, synced; CabinDoor.boardedBy). The planks are boxes with the Poly Haven
//             modular wooden pier's plank texture (CC0, already in the project), one plank of the texture each.
//   Axe       "put an axe on the boarded up door": a copy of one of the supply shack's axes (Axe, VRCPickup,
//             VRCObjectSync, HeldGhost), leaning on the wall on the latch side of each door, held still (DigLoot) until
//             it is first picked up and dropped. On the PickupGroundWatch list.
//   Firewood  "I didn't see any wood in the cabins": two copies of a forest FirewoodSet (a round, its halves and its
//             quarters, splitting into the shared eighths pool) stand on end by each cabin's stove and log stack, on the
//             FireManager's fuel list and the watch list (Woodcutting/Firewood/FirewoodSet_R31_<hut>_<k>).
//   Trash     "something in here that I can deposit items with": a copy of a supply shack trash can (LitterBag) stands
//             in a far corner of each cabin, held still (DigLoot) until first carried, appended to LitterManager.bags
//             (existing cans keep their index), on the watch list (<hut>/R31TrashCan).
// Every step and number goes to the log file Apply(logPath) writes.
// r34: four boarded cabins (R9SpreadCabins moved the two and made TrailCaretaker_2 / OldHut_2 as full copies); Rebase()
// rebuilds one hut's skirt, footing and steps after a move; the old hut infill mesh is named per hut.
public static class R9BoardedCabins
{
    const string Gen = "Assets/Buildings/Generated/";
    const string PlankMatPath = "Assets/Campsite/Generated/prop_modular_wooden_pier_planks.mat";
    const string FloorMatPath = "Assets/Buildings/Furniture/floor/floor.mat";
    const string ProgramAsset = "Assets/Buildings/Scripts/CabinBoards.asset";
    public const string DefaultLog = "D:/VRChat Worlds/Campsite/mech/r31cabin/R9BoardedCabins_log.txt";
    const int PickupLayer = 13;
    const float PlankW = 0.15f, PlankT = 0.025f;

    // the hut and its model (the shell that is lifted, with R6Door)
    // r34: R9SpreadCabins' two copies too (a re-run rebuilds their boards, base and infill under their own mesh names)
    static readonly string[,] Huts = { { "TrailCaretaker_1", "36_caretaker_shack" }, { "OldHut", "22_abandoned_hut" },
                                       { "TrailCaretaker_2", "36_caretaker_shack" }, { "OldHut_2", "22_abandoned_hut" } };

    // single planks of modular_wooden_pier_planks_diff (u along the plank): the left column of the texture, from the top
    static readonly Rect[] Islands = {
        new Rect(0.015f, 0.750f, 0.41f, 0.037f), new Rect(0.015f, 0.703f, 0.41f, 0.037f), new Rect(0.015f, 0.657f, 0.41f, 0.037f),
        new Rect(0.015f, 0.566f, 0.41f, 0.035f), new Rect(0.015f, 0.469f, 0.41f, 0.038f), new Rect(0.015f, 0.328f, 0.41f, 0.037f) };
    const float IslandMetres = 1.65f;   // a whole island stands for a plank this long at PlankW wide

    static List<string> log;
    static Terrain terrain;
    static Material plankMat, floorMat;
    static AudioClip[] hitClips;
    static AudioClip offClip;

    [MenuItem("Campsite/Patches/R9BoardedCabins (trail cabin + old hut: floors, gables, boarded doors, axes, firewood, trash cans)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply() { return Apply(DefaultLog); }

    public static string Apply(string logPath)
    {
        log = new List<string>();
        R9Place.Begin();   // the shared copy and registration helpers (R9Place.cs, r31)
        var kit = R9Place.Root("BuildingsKit");
        if (kit == null) return Finish("[R9BoardedCabins] no BuildingsKit in the open scene: nothing done", logPath);
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(ProgramAsset) == null)
            return Finish("[R9BoardedCabins] no program asset " + ProgramAsset + ": make it, let U# compile, run again. Nothing done", logPath);
        plankMat = AssetDatabase.LoadAssetAtPath<Material>(PlankMatPath);
        floorMat = AssetDatabase.LoadAssetAtPath<Material>(FloorMatPath);
        if (plankMat == null) return Finish("[R9BoardedCabins] no " + PlankMatPath + ": nothing done", logPath);
        hitClips = new[] { "stake_hit_0", "stake_hit_1", "stake_hit_2" }.Select(n => AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/CampfireTent/Audio/" + n + ".ogg")).Where(c => c != null).ToArray();
        offClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Cooking/Audio/chop_1.ogg");
        if (hitClips.Length == 0) log.Add("WARNING no stake_hit clips: the planks are silent");
        terrain = R9Place.Terr();

        bool backfaces = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;   // the trail cabin's walls are one-sided sheets: rays from inside must hit them
        try
        {
            Step("clean", () => Clean(kit.transform));
            for (int h = 0; h < Huts.GetLength(0); h++)
            {
                string hn = Huts[h, 0], mn = Huts[h, 1];
                var hut = kit.transform.Find(hn);
                if (hut == null) { log.Add(hn + ": not in the scene, skipped"); continue; }
                Step(hn, () => Hut(hut, mn));
            }
            // every list that holds an original gets the copies: FireManager's fuel arrays, LitterManager.bags, the watch
            Step("registration", R9Place.Register);
            foreach (var l in R9Place.log) log.Add("R9Place: " + l);
        }
        finally { Physics.queriesHitBackfaces = backfaces; }

        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(kit.scene);
        return Finish("[R9BoardedCabins] " + string.Join("\n  ", log), logPath);
    }

    // r34 (R9SpreadCabins): after a hut was moved, only its base is rebuilt for the new ground: the floor check (Floor:
    // the lift is 0 when the hut was seated with its floor over the ground; the deck cut again under this hut's own
    // mesh name), then the plank skirt, the doorstep's footing and the steps (Base). The boards, infill, axe, firewood
    // and can are left as they are. Returns its log lines; does not save.
    public static string Rebase(string hutName)
    {
        log = new List<string>();
        var kit = R9Place.Root("BuildingsKit");
        if (kit == null) return "[R9BoardedCabins.Rebase] no BuildingsKit";
        string mn = null;
        for (int h = 0; h < Huts.GetLength(0); h++) if (Huts[h, 0] == hutName) mn = Huts[h, 1];
        if (mn == null) return $"[R9BoardedCabins.Rebase] {hutName} is not one of the boarded cabins";
        var hut = kit.transform.Find(hutName);
        if (hut == null) return $"[R9BoardedCabins.Rebase] {hutName}: not in the scene";
        plankMat = AssetDatabase.LoadAssetAtPath<Material>(PlankMatPath);
        floorMat = AssetDatabase.LoadAssetAtPath<Material>(FloorMatPath);
        if (plankMat == null) return "[R9BoardedCabins.Rebase] no " + PlankMatPath;
        terrain = R9Place.Terr();
        bool backfaces = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        try
        {
            var old = hut.Find("R31Base"); if (old != null) Object.DestroyImmediate(old.gameObject);
            Physics.SyncTransforms();
            var r = new Room { hut = hut, model = hut.Find(mn), door = hut.Find("R6Door"), deck = hut.Find("R6Deck") };
            if (r.model == null || r.door == null) return $"[R9BoardedCabins.Rebase] {hutName}: no {mn} or no R6Door";
            r.shell = r.model.GetComponentsInChildren<Collider>(true).Where(c => c.enabled && !c.isTrigger).ToList();
            Floor(r);
            Physics.SyncTransforms();
            DoorInfo(r);
            Base(r);
        }
        catch (System.Exception e) { log.Add("FAILED " + e.Message); Debug.LogException(e); }
        finally { Physics.queriesHitBackfaces = backfaces; }
        EditorSceneManager.MarkSceneDirty(kit.scene);
        return "[R9BoardedCabins.Rebase] " + string.Join("\n    ", log);
    }

    static string Finish(string s, string logPath)
    {
        Debug.Log(s);
        if (!string.IsNullOrEmpty(logPath))
        {
            try
            {
                var dir = System.IO.Path.GetDirectoryName(logPath);
                if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllText(logPath, s.Replace("\n", System.Environment.NewLine));
            }
            catch (System.Exception e) { Debug.LogWarning("[R9BoardedCabins] log file: " + e.Message); }
        }
        return s;
    }

    static void Step(string what, System.Action a)
    {
        try { a(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); }
    }

    static void Push(UdonSharpBehaviour b) => R9Place.Push(b);

    static float GroundAt(Vector3 w) => terrain != null ? terrain.SampleHeight(w) + terrain.transform.position.y : w.y;

    static Bounds? RendBounds(Transform t, bool activeOnly)
    {
        Bounds? b = null;
        foreach (var r in t.GetComponentsInChildren<Renderer>(true))
        {
            if (r is ParticleSystemRenderer || (activeOnly && !r.gameObject.activeInHierarchy)) continue;
            if (b == null) b = r.bounds; else { var x = b.Value; x.Encapsulate(r.bounds); b = x; }
        }
        return b;
    }

    // ================================================================================================== clean (re-runs)
    // what this patch builds (not the pickups: those are made once, R9Place's way) is rebuilt on every run
    static void Clean(Transform kit)
    {
        int n = 0;
        for (int h = 0; h < Huts.GetLength(0); h++)
        {
            var hut = kit.Find(Huts[h, 0]); if (hut == null) continue;
            foreach (var nm in new[] { "R31Boards", "R31Base" }) { var o = hut.Find(nm); if (o != null) { Object.DestroyImmediate(o.gameObject); n++; } }
            var model = hut.Find(Huts[h, 1]);
            var inf = model != null ? model.Find("R31Infill") : null; if (inf != null) { Object.DestroyImmediate(inf.gameObject); n++; }
        }
        Physics.SyncTransforms();
        log.Add($"clean: {n} objects of an earlier run removed");
    }

    // ================================================================================================== one hut
    class Room
    {
        public Transform hut, model, door, deck;
        public List<Collider> shell;              // the model's own colliders (walls, floor, roof)
        public float minX, maxX, minZ, maxZ;     // the inside faces of the walls, hut space
        public float floor;                      // world y of the floor after the fix
        public Vector3 doorMid;                  // world: the middle of the door leaf
        public float sill, doorW, doorH;         // world y of the leaf's bottom; leaf width and height
        public Vector3 outW, alongW;             // world: out of the door wall, along it (toward the latch)
        public int outAxis; public float outSign;    // hut-space axis (0 x, 2 z) and its sign
    }

    static void Hut(Transform hut, string modelName)
    {
        string hn = hut.name;
        var r = new Room { hut = hut, model = hut.Find(modelName), door = hut.Find("R6Door"), deck = hut.Find("R6Deck") };
        if (r.model == null || r.door == null) { log.Add($"{hn}: no {modelName} or no R6Door: skipped"); return; }
        Physics.SyncTransforms();
        r.shell = r.model.GetComponentsInChildren<Collider>(true).Where(c => c.enabled && !c.isTrigger).ToList();
        if (r.shell.Count == 0) { log.Add($"{hn}: the model has no colliders: skipped"); return; }

        Floor(r);   // the rest stands on it: a failure here skips the hut (the caller logs it)
        Physics.SyncTransforms();
        DoorInfo(r);
        Step(hn + " base", () => Base(r));
        if (modelName == "22_abandoned_hut") Step(hn + " infill", () => OldHutInfill(r));
        Physics.SyncTransforms();
        Step(hn + " boards", () => Boards(r));
        Physics.SyncTransforms();
        Step(hn + " axe", () => LeanAxe(r));
        Physics.SyncTransforms();
        Step(hn + " firewood", () => Firewood(r));
        Physics.SyncTransforms();
        Step(hn + " trash can", () => TrashCan(r));
    }

    // the room's middle (hut space): the furniture's middle, else the model's
    static Vector3 Centre(Room r)
    {
        var furn = r.hut.Find("R6Furnishings");
        var b = furn != null ? RendBounds(furn, false) : null;
        if (b == null) b = RendBounds(r.model, false);
        return r.hut.InverseTransformPoint(b.Value.center);
    }

    // distance from c along d to the first shell face, median of parallel rays spread across (hut space in, metres out)
    static float WallDist(Room r, Vector3 c, Vector3 d, Vector3 across, out int hits)
    {
        var ds = new List<float>();
        for (float o = -1.2f; o <= 1.2001f; o += 0.3f)
        {
            var ray = new Ray(r.hut.TransformPoint(c + across * o), r.hut.TransformDirection(d));
            float best = float.MaxValue;
            foreach (var col in r.shell) if (col.Raycast(ray, out var h, 8f) && h.distance < best) best = h.distance;
            if (best < float.MaxValue) ds.Add(best);
        }
        hits = ds.Count;
        if (ds.Count == 0) return 1.5f;
        ds.Sort();
        return ds[ds.Count / 2];
    }

    static void MeasureRoom(Room r, float worldY)
    {
        var c = Centre(r); c.y = worldY - r.hut.position.y;   // the hut is turned about y only, at scale 1
        r.maxX = c.x + WallDist(r, c, Vector3.right, Vector3.forward, out int h1);
        r.minX = c.x - WallDist(r, c, Vector3.left, Vector3.forward, out int h2);
        r.maxZ = c.z + WallDist(r, c, Vector3.forward, Vector3.right, out int h3);
        r.minZ = c.z - WallDist(r, c, Vector3.back, Vector3.right, out int h4);
        if (h1 * h2 * h3 * h4 == 0) log.Add($"{r.hut.name}: WARNING a wall not found by rays ({h1}/{h2}/{h3}/{h4} hits): 1.5 m assumed there");
    }

    // highest surface of the model under a world point (rays down from `from` above it); NaN if none
    static float ShellDown(Room r, Vector3 xz, float fromY, float range)
    {
        var ray = new Ray(new Vector3(xz.x, fromY, xz.z), Vector3.down);
        float best = float.MaxValue;
        foreach (var col in r.shell) if (col.Raycast(ray, out var h, range) && h.distance < best) best = h.distance;
        return best < float.MaxValue ? fromY - best : float.NaN;
    }

    // ---- the floor: lift the shell to the floor, the floor over the ground, the contents with it, the deck cut back
    static void Floor(Room r)
    {
        string hn = r.hut.name;
        var leaf = LeafBounds(r);
        float sill = r.door.TransformPoint(leaf.min).y;
        var mb = RendBounds(r.model, false).Value;
        var cw = r.hut.TransformPoint(Centre(r));
        float deckTop = r.deck != null ? r.deck.GetComponent<Collider>().bounds.max.y : float.NaN;
        float modelFloor = ShellDown(r, cw, mb.min.y + 1.2f, 1.25f);
        if (r.deck == null && float.IsNaN(modelFloor)) modelFloor = mb.min.y;
        float floorNow = r.deck != null ? deckTop : modelFloor;

        MeasureRoom(r, floorNow + 0.6f);
        float gMax = float.MinValue, gMin = float.MaxValue;
        for (float x = r.minX + 0.05f; x <= r.maxX - 0.05f + 1e-3f; x += 0.2f)
            for (float z = r.minZ + 0.05f; z <= r.maxZ - 0.05f + 1e-3f; z += 0.2f)
            {
                float g = GroundAt(r.hut.TransformPoint(new Vector3(x, 0, z)));
                gMax = Mathf.Max(gMax, g); gMin = Mathf.Min(gMin, g);
            }
        float target = Mathf.Max(floorNow, gMax + 0.03f);
        float lift = r.deck != null ? target - sill : target - modelFloor;
        float deckMove = r.deck != null ? target - deckTop : 0f;
        if (lift < 0f)
        {   // the sill stands over the floor already: bring a deck up to it instead of lowering the shell
            if (r.deck != null) { deckMove += -lift; target = sill; }
            log.Add($"{hn}: the sill is {-lift:F2} m over the floor already, shell not lowered");
            lift = 0f;
        }
        log.Add($"{hn}: inside {r.maxX - r.minX:F2} x {r.maxZ - r.minZ:F2} m; ground under it {gMin - mb.min.y:F2}..{gMax - mb.min.y:F2} m over the model's base; "
              + $"floor was {floorNow - mb.min.y:F2} ({(r.deck != null ? "deck" : "model floor")}), door sill {sill - mb.min.y:F2}, headroom over the floor {sill + leaf.size.y - floorNow:F2} m");

        if (lift > 0.005f)
        {
            r.model.position += Vector3.up * lift;
            r.door.position += Vector3.up * lift;
            log.Add($"{hn}: shell (model + door) lifted {lift:F2} m");
        }
        else log.Add($"{hn}: shell already right (lift {lift:F3} m)");
        if (r.deck != null && Mathf.Abs(deckMove) > 0.005f) { r.deck.position += Vector3.up * deckMove; log.Add($"{hn}: deck moved {deckMove:F2} m"); }
        r.floor = target;
        Physics.SyncTransforms();
        Reseat(r);

        // the deck: cut to the inside faces of the walls (it ran out through the doorway)
        if (r.deck != null)
        {
            MeasureRoom(r, target + 0.6f);
            var bc = r.deck.GetComponent<BoxCollider>();
            var oldB = bc != null ? bc.bounds : new Bounds();
            float x0 = r.minX + 0.01f, x1 = r.maxX - 0.01f, z0 = r.minZ + 0.01f, z1 = r.maxZ - 0.01f;
            var size = new Vector3(x1 - x0, 0.1f, z1 - z0);
            r.deck.localPosition = new Vector3((x0 + x1) / 2f, target - r.hut.position.y - 0.05f, (z0 + z1) / 2f);
            r.deck.localRotation = Quaternion.identity;
            var mesh = SaveMesh(BoxMesh(size, 0.6f), Gen + "r31_" + hn + "_deck.asset");
            var mf = r.deck.GetComponent<MeshFilter>(); if (mf != null) mf.sharedMesh = mesh;
            if (bc != null) { bc.center = Vector3.zero; bc.size = size; }
            var oldL = new Vector3(oldB.size.x, 0, oldB.size.z);
            log.Add($"{hn}: deck cut to the walls: {size.x:F2} x {size.z:F2} m (was about {oldL.x:F2} x {oldL.z:F2} m world box), top at the sill");
        }
        MeasureRoom(r, r.floor + 0.6f);
    }

    // the door leaf's box in the door pivot's space (the pivot is turned like the hut)
    static Bounds LeafBounds(Room r)
    {
        var b = new Bounds(); bool first = true;
        foreach (var mf in r.door.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            var m = r.door.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            foreach (var v in mf.sharedMesh.vertices) { var p = m.MultiplyPoint3x4(v); if (first) { b = new Bounds(p, Vector3.zero); first = false; } else b.Encapsulate(p); }
        }
        if (first)
        {
            var bc = r.door.GetComponent<BoxCollider>();
            if (bc != null) b = new Bounds(bc.center, bc.size);
        }
        return b;
    }

    // the floor's contents follow the floor: furniture whose bottom is under it comes up to it; what lies on, in or under a
    // piece moves with that piece; anything else under the floor comes up onto it
    static void Reseat(Room r)
    {
        var furnRoot = r.hut.Find("R6Furnishings");
        var furn = new List<(Transform t, Bounds b, float d)>();
        if (furnRoot != null)
            foreach (Transform f in furnRoot)
            {
                var b = RendBounds(f, true); if (b == null) continue;
                float d = b.Value.min.y < r.floor - 0.01f ? r.floor - b.Value.min.y : 0f;
                furn.Add((f, b.Value, d));
            }
        var skip = new HashSet<string> { "R6Door", "R6Deck", "R6Step", "R6Furnishings", "R31Boards", "R31Base", "R31TrashCan", "R31Axe", r.model.name };
        var items = new List<Transform>();
        foreach (Transform c in r.hut)
        {
            if (skip.Contains(c.name)) continue;
            if (c.GetComponent<Rigidbody>() != null || c.GetComponent<VRCPickup>() != null || c.GetComponent<Renderer>() != null) items.Add(c);
            else foreach (Transform g in c) items.Add(g);
        }
        int fm = 0, im = 0; float most = 0f;
        var moves = new List<(Transform t, float d)>();
        foreach (var it in items)
        {
            var p = it.position; float d = 0f; float vol = float.MaxValue; bool carried = false;
            foreach (var f in furn)
            {
                var b = f.b;
                if (p.x < b.min.x - 0.03f || p.x > b.max.x + 0.03f || p.z < b.min.z - 0.03f || p.z > b.max.z + 0.03f) continue;
                if (p.y < b.min.y - 0.05f || p.y > b.max.y + 0.25f) continue;
                float v = b.size.x * b.size.y * b.size.z;
                if (v < vol) { vol = v; d = f.d; carried = true; }
            }
            if (!carried)
            {
                var ib = RendBounds(it, true);
                float bottom = ib != null ? ib.Value.min.y : p.y;
                d = bottom < r.floor - 0.01f ? r.floor - bottom : 0f;
            }
            if (d > 0.001f) moves.Add((it, d));
        }
        foreach (var f in furn) if (f.d > 0.001f) { f.t.position += Vector3.up * f.d; fm++; most = Mathf.Max(most, f.d); }
        foreach (var m in moves) { m.t.position += Vector3.up * m.d; im++; most = Mathf.Max(most, m.d); }
        log.Add($"{r.hut.name}: contents onto the floor: {fm} of {furn.Count} furniture pieces and {im} of {items.Count} loose things moved up (most {most:F2} m)");
    }

    static void DoorInfo(Room r)
    {
        var lb = LeafBounds(r);
        r.doorMid = r.door.TransformPoint(lb.center);
        r.sill = r.door.TransformPoint(lb.min).y;
        r.doorH = lb.size.y;
        bool alongX = lb.size.x >= lb.size.z;
        r.doorW = alongX ? lb.size.x : lb.size.z;
        var dl = r.hut.InverseTransformPoint(r.doorMid);
        float ex1 = Mathf.Abs(dl.x - r.maxX), ex0 = Mathf.Abs(dl.x - r.minX), ez1 = Mathf.Abs(dl.z - r.maxZ), ez0 = Mathf.Abs(dl.z - r.minZ);
        float m = Mathf.Min(Mathf.Min(ex1, ex0), Mathf.Min(ez1, ez0));
        if (m == ez1 || m == ez0) { r.outAxis = 2; r.outSign = m == ez1 ? 1f : -1f; }
        else { r.outAxis = 0; r.outSign = m == ex1 ? 1f : -1f; }
        var outL = r.outAxis == 0 ? new Vector3(r.outSign, 0, 0) : new Vector3(0, 0, r.outSign);
        r.outW = r.hut.TransformDirection(outL);
        var alongL = r.outAxis == 0 ? Vector3.forward : Vector3.right;
        r.alongW = r.hut.TransformDirection(alongL);
        // toward the latch: away from the hinge (the pivot)
        if (Vector3.Dot(r.doorMid - r.door.position, r.alongW) < 0f) r.alongW = -r.alongW;
        log.Add($"{r.hut.name}: door {r.doorW:F2} x {r.doorH:F2} m, sill {r.sill - r.floor:+0.00;-0.00} m from the floor, opens out of the hut's {(r.outSign > 0 ? "+" : "-")}{(r.outAxis == 0 ? "x" : "z")} wall");
    }

    // ---- under the walls: a plank skirt where the lifted walls stand over the ground; a step at a door over the ground
    static void Base(Room r)
    {
        string hn = r.hut.name;
        var root = new GameObject("R31Base").transform; root.SetParent(r.hut, false);
        float wallBottom = RendBounds(r.model, false).Value.min.y;
        float hy = r.hut.position.y;
        var mb = new MeshB();
        int sides = 0, rows = 0;
        // the four sides of the room in hut space: a line along the wall, a hair outside it
        for (int s = 0; s < 4; s++)
        {
            bool xSide = s < 2; float sign = (s % 2 == 0) ? 1f : -1f;
            float w = xSide ? (sign > 0 ? r.maxX : r.minX) : (sign > 0 ? r.maxZ : r.minZ);
            float a0 = xSide ? r.minZ : r.minX, a1 = xSide ? r.maxZ : r.maxX;
            a0 -= 0.06f; a1 += 0.06f;
            Vector3 P(float a, float y) => xSide ? new Vector3(w + sign * 0.035f, y, a) : new Vector3(a, y, w + sign * 0.035f);
            // split into planks no longer than 1.8 m, staggered from row to row
            float len = a1 - a0; int segs = Mathf.Max(1, Mathf.CeilToInt(len / 1.8f));
            float lowAll = float.MaxValue;
            for (float a = a0; a <= a1 + 1e-3f; a += 0.2f) lowAll = Mathf.Min(lowAll, GroundAt(r.hut.TransformPoint(P(a, 0))));
            if (wallBottom - lowAll < 0.03f) continue;
            sides++;
            var along = xSide ? Vector3.forward : Vector3.right; var outL = xSide ? new Vector3(sign, 0, 0) : new Vector3(0, 0, sign);
            float top = wallBottom + 0.04f - hy;
            for (int row = 0; row < 12; row++)
            {
                float yTop = top - row * (PlankW - 0.01f), yMid = yTop - PlankW / 2f;
                if (yTop + hy < lowAll - 0.02f) break;
                float shift = (row % 2) * 0.5f * len / segs;
                for (int k = 0; k <= segs; k++)
                {
                    float s0 = Mathf.Max(a0, a0 + k * len / segs - shift), s1 = Mathf.Min(a1, a0 + (k + 1) * len / segs - shift + 0.02f);
                    if (s1 - s0 < 0.1f) continue;
                    // only the planks that show somewhere over the ground
                    float lo = float.MaxValue;
                    for (float a = s0; a <= s1 + 1e-3f; a += 0.2f) lo = Mathf.Min(lo, GroundAt(r.hut.TransformPoint(P(a, 0))));
                    if (yTop + hy < lo - 0.02f) continue;
                    AddPlank(mb, P((s0 + s1) / 2f, yMid), along, Vector3.up, outL, s1 - s0, PlankW, PlankT, s * 5 + row * 3 + k);
                    rows++;
                }
            }
        }
        if (rows > 0)
        {
            var skirt = new GameObject("Skirt"); skirt.transform.SetParent(root, false);
            skirt.AddComponent<MeshFilter>().sharedMesh = SaveMesh(mb.Build(), Gen + "r31_" + hn + "_skirt.asset");
            var mr = skirt.AddComponent<MeshRenderer>(); mr.sharedMaterial = plankMat; mr.shadowCastingMode = ShadowCastingMode.On;
            GameObjectUtility.SetStaticEditorFlags(skirt, StaticEditorFlags.BatchingStatic | StaticEditorFlags.ContributeGI);
        }
        log.Add($"{hn}: walls' bottom {wallBottom - r.floor:+0.00;-0.00} m from the floor; plank skirt on {sides} sides ({rows} planks, no collider)");

        // the model's own doorstep: a surface of the shell at about sill height out in front of the door (the trail
        // cabin's gravel pad under its canopy). Lifted with the shell it floats: a footing goes under it, and the steps
        // start past its edge.
        var rot = Quaternion.LookRotation(r.outW, Vector3.up);
        float padOut = 0f, padA0 = float.MaxValue, padA1 = float.MinValue, padTop = float.MaxValue;
        for (float o = 0.1f; o <= 1.6f; o += 0.1f)
            for (float a = -(r.doorW / 2f + 0.8f); a <= r.doorW / 2f + 0.8f + 1e-3f; a += 0.1f)
            {
                var q = r.doorMid + r.outW * o + r.alongW * a;
                float y = ShellDown(r, q, r.sill + 0.3f, 0.55f);
                if (float.IsNaN(y) || y < r.sill - 0.25f) continue;
                padOut = Mathf.Max(padOut, o); padA0 = Mathf.Min(padA0, a); padA1 = Mathf.Max(padA1, a); padTop = Mathf.Min(padTop, y);
            }
        if (padOut > 0.15f)
        {
            float o0 = 0.02f, o1 = padOut + 0.04f, a0 = padA0 - 0.04f, a1 = padA1 + 0.04f;
            float gLow = float.MaxValue;
            for (float o = o0; o <= o1 + 1e-3f; o += 0.1f) for (float a = a0; a <= a1 + 1e-3f; a += 0.1f) gLow = Mathf.Min(gLow, GroundAt(r.doorMid + r.outW * o + r.alongW * a));
            float top = padTop - 0.02f, bottom = gLow - 0.25f;
            if (top - gLow > 0.03f)
            {
                var size = new Vector3(a1 - a0, top - bottom, o1 - o0);
                var c = r.doorMid + r.outW * ((o0 + o1) / 2f) + r.alongW * ((a0 + a1) / 2f);
                var foot = new GameObject("Footing"); foot.transform.SetParent(root, false);
                foot.transform.SetPositionAndRotation(new Vector3(c.x, (top + bottom) / 2f, c.z), rot);   // x along the wall, z out
                foot.AddComponent<MeshFilter>().sharedMesh = SaveMesh(BoxMesh(size, 0.6f), Gen + "r31_" + hn + "_footing.asset");
                var fmr = foot.AddComponent<MeshRenderer>(); fmr.sharedMaterial = floorMat != null ? floorMat : plankMat; fmr.shadowCastingMode = ShadowCastingMode.On;
                foot.AddComponent<BoxCollider>().size = size;
                GameObjectUtility.SetStaticEditorFlags(foot, StaticEditorFlags.BatchingStatic | StaticEditorFlags.ContributeGI);
                log.Add($"{hn}: the model's doorstep reaches {padOut:F2} m out, {r.sill - padTop:F2} m under the sill: footing under it ({top - gLow:F2} m over the ground)");
            }
        }
        // steps in front of the door (or of its doorstep) when that stands over the ground
        float startOut = padOut > 0.15f ? padOut + 0.06f : 0f;
        float from = padOut > 0.15f ? padTop : r.sill;
        var front = r.doorMid + r.outW * (startOut + 0.45f);
        float g = GroundAt(front), rise = from - g;
        if (rise < 0.15f) { log.Add($"{hn}: {(padOut > 0.15f ? "doorstep" : "sill")} {rise:F2} m over the ground outside, no step"); return; }
        int n = rise > 0.3f ? 2 : 1;
        var steps = new GameObject("Step").transform; steps.SetParent(root, false);
        float width = padOut > 0.15f ? Mathf.Max(r.doorW + 0.3f, padA1 - padA0) : r.doorW + 0.3f;
        var mid = r.doorMid + r.alongW * (padOut > 0.15f ? (padA0 + padA1) / 2f : 0f);
        for (int k = 0; k < n; k++)
        {
            var c = mid + r.outW * (startOut + 0.17f + 0.32f * k);
            float gk = GroundAt(c), stepTop = g + rise * (n - k) / (n + 1f), bottom = Mathf.Min(gk, g) - 0.25f;
            var size = new Vector3(width, stepTop - bottom, 0.34f);
            var go = new GameObject("step" + k); go.transform.SetParent(steps, false);
            go.transform.SetPositionAndRotation(new Vector3(c.x, (stepTop + bottom) / 2f, c.z), rot);
            go.AddComponent<MeshFilter>().sharedMesh = SaveMesh(BoxMesh(size, 0.6f), Gen + "r31_" + hn + "_step" + k + ".asset");
            var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = floorMat != null ? floorMat : plankMat; mr.shadowCastingMode = ShadowCastingMode.On;
            go.AddComponent<BoxCollider>().size = size;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.ContributeGI);
        }
        log.Add($"{hn}: {n} step(s) in front of the {(padOut > 0.15f ? "doorstep" : "door")} ({rise:F2} m over the ground outside)");
    }

    // ---- the old hut: its gables (open trusses under the roof) boarded, and the 0.9 m gap at the back left closed.
    // Model space, measured from r6_OldHut_body (22_abandoned_hut): walls x -2.03..2.03, front wall z 1.13 (its gable
    // trusses in that plane), back wall (R9OldHutWall) z -2.05 from x -1.13 to 2.2, wall tops y 1.92, the roof's underside
    // y = 3.25 - 0.5 |x| (eaves 2.15 at x 2.2, ridge 3.25), roof sheets 5 cm thick.
    static void OldHutInfill(Room r)
    {
        var mf0 = r.model.GetComponent<MeshFilter>();
        var mesh0 = mf0 != null ? mf0.sharedMesh : null;
        if (mesh0 == null || Mathf.Abs(mesh0.bounds.max.y - 3.3f) > 0.05f || Mathf.Abs(mesh0.bounds.max.x - 2.2f) > 0.05f)
        { log.Add($"{r.hut.name}: WARNING the hut mesh is not the one measured (bounds {(mesh0 != null ? mesh0.bounds.ToString() : "none")}): no infill"); return; }
        var mb = new MeshB(); int planks = 0;
        const float Ridge = 3.25f - 0.012f, Slope = 0.5f, WallTop = 1.90f, HalfW = 2.03f;
        foreach (float z in new[] { 1.10f, -2.02f })
        {
            float y = WallTop; int row = 0;
            while (y < Ridge - 0.03f && row < 20)
            {
                float at = Mathf.Min(y + PlankW - 0.025f, Ridge - 0.01f);          // 2.5 cm under the row's top edge
                float half = Mathf.Min(HalfW, (Ridge - at) / Slope);
                if (half < 0.06f) break;
                AddPlank(mb, new Vector3(0f, y + PlankW / 2f, z), Vector3.right, Vector3.up, Vector3.forward, 2f * half, PlankW, 0.02f, row + (z > 0 ? 0 : 3));
                y += PlankW - 0.01f; row++; planks++;
            }
        }
        // the back left gap: horizontal planks from the floor to the wall top, in the back wall's plane
        const float GX0 = -2.04f, GX1 = -1.09f, GZ = -2.05f, GY0 = 0.03f;
        int grow = 0;
        for (float y = GY0; y < WallTop; y += PlankW - 0.01f)
        {
            float h = Mathf.Min(PlankW, WallTop + 0.02f - y);
            AddPlank(mb, new Vector3((GX0 + GX1) / 2f, y + h / 2f, GZ), Vector3.right, Vector3.up, Vector3.forward, GX1 - GX0, h, 0.03f, grow * 2 + 1);
            grow++; planks++;
        }
        var go = new GameObject("R31Infill"); go.transform.SetParent(r.model, false); go.layer = r.model.gameObject.layer;
        go.AddComponent<MeshFilter>().sharedMesh = SaveMesh(mb.Build(), Gen + "r31_" + r.hut.name + "_infill.asset");   // r34: per hut (OldHut's name unchanged)
        var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = plankMat; mr.shadowCastingMode = ShadowCastingMode.On;
        var bc = go.AddComponent<BoxCollider>();
        bc.center = new Vector3((GX0 + GX1) / 2f, (GY0 + WallTop) / 2f, GZ); bc.size = new Vector3(GX1 - GX0, WallTop - GY0, 0.05f);
        // not in the baked occlusion data, like R9OldHutWall's back wall (as an occludee it would be culled everywhere)
        GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(r.model.gameObject) & ~(StaticEditorFlags.OccludeeStatic | StaticEditorFlags.OccluderStatic));
        log.Add($"{r.hut.name}: gables boarded front and back, back-left gap closed: {planks} planks ({grow} in the gap, with a collider)");
    }

    // ---- the planks across the door
    static void Boards(Room r)
    {
        string hn = r.hut.name;
        var root = new GameObject("R31Boards").transform; root.SetParent(r.hut, false);
        root.SetPositionAndRotation(new Vector3(r.doorMid.x, r.sill, r.doorMid.z), Quaternion.LookRotation(r.outW, Vector3.up));
        // the planks lie on whatever stands out furthest round the doorway (the frame, the wall, the leaf's box)
        float face = 0.03f;
        foreach (float side in new[] { -1f, 1f })
            foreach (float hf in new[] { 0.25f, 0.5f, 0.8f })
            {
                var o = root.position + root.right * side * (r.doorW / 2f + 0.07f) + Vector3.up * r.doorH * hf + r.outW * 0.6f;
                float best = float.MaxValue;
                foreach (var col in r.shell) if (col.Raycast(new Ray(o, -r.outW), out var h, 0.8f) && h.distance < best) best = h.distance;
                if (best < float.MaxValue) face = Mathf.Max(face, 0.6f - best);
            }
        face = Mathf.Min(face, 0.12f);
        var specs = new[] { (0.24f, 4f, 0), (0.52f, -7f, 2), (0.80f, 3f, 4) };
        var planks = new List<Transform>(); var cols = new List<Collider>();
        for (int i = 0; i < specs.Length; i++)
        {
            var (hf, tilt, isl) = specs[i];
            float len = r.doorW + 0.28f;
            var mb = new MeshB();
            AddPlank(mb, Vector3.zero, Vector3.right, Vector3.up, Vector3.forward, len, PlankW + 0.01f, PlankT, isl);
            var go = new GameObject("Plank" + i); go.transform.SetParent(root, false); go.layer = 0;
            go.transform.localPosition = new Vector3((i - 1) * 0.015f, r.doorH * hf, face + PlankT / 2f + 0.004f * (i % 2));
            go.transform.localRotation = Quaternion.Euler(0f, 0f, tilt);
            go.AddComponent<MeshFilter>().sharedMesh = SaveMesh(mb.Build(), Gen + "r31_" + hn + "_plank" + i + ".asset");
            var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = plankMat; mr.shadowCastingMode = ShadowCastingMode.On;
            var bc = go.AddComponent<BoxCollider>();
            bc.size = new Vector3(len, PlankW + 0.01f, 0.06f); bc.center = new Vector3(0f, 0f, 0.015f);   // a little proud, for the blade
            planks.Add(go.transform); cols.Add(bc);
        }
        var snd = root.gameObject.AddComponent<AudioSource>();
        snd.playOnAwake = false; snd.loop = false; snd.spatialBlend = 1f; snd.rolloffMode = AudioRolloffMode.Linear;
        snd.minDistance = 1f; snd.maxDistance = 18f; snd.dopplerLevel = 0f; snd.volume = 1f;
        var cb = root.gameObject.AddUdonSharpComponent<CabinBoards>();
        var cd = r.door.GetComponent<CabinDoor>();
        cb.door = cd; cb.planks = planks.ToArray(); cb.plankColliders = cols.ToArray();
        cb.plankThick = PlankT; cb.sound = snd; cb.hitClips = hitClips; cb.offClip = offClip;
        Push(cb);
        if (cd != null)
        {
            cd.boardedBy = cb; cd.doorText = "Door"; Push(cd);
            var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(cd);
            if (ub != null) { ub.interactText = "Boarded up"; EditorUtility.SetDirty(ub); }
        }
        else log.Add($"{hn}: WARNING R6Door has no CabinDoor: the boards hold nothing shut");
        log.Add($"{hn}: {planks.Count} planks across the door ({r.doorW + 0.28f:F2} m long), {face:F3} m out from the door's plane; CabinDoor.boardedBy wired");
    }

    // ---- an axe leaning on the wall beside the door, on the latch side (clear of the leaf when it opens out). A full
    // copy of an axe (R9Place.CloneOne), leaned as R9ToolsOut leans its axes (R9Place.Lean: head up, the handle on the
    // wall, the edge along it) and held still by Axe.stuck until first grabbed (R9Place.PinAxe). Made once.
    const float AxeTilt = 16f;
    static void LeanAxe(Room r)
    {
        string hn = r.hut.name;
        var holder = R9Place.HolderUnder(r.hut, "R31Axe", out bool fresh);
        if (!fresh && holder.GetComponentInChildren<Axe>(true) != null) { log.Add($"{hn}: the door's axe is there already: left as it is"); return; }
        var axes = Object.FindObjectsOfType<Axe>(true).Where(a => a.transform.Find("Grip") != null && a.GetComponent<VRCPickup>() != null
                                                               && a.transform.root.name != R9Place.HolderRoot && a.transform.parent != holder).ToList();
        if (axes.Count == 0) { log.Add($"{hn}: WARNING no Axe with a Grip (R9Chop) to copy: no axe"); return; }
        var loose = axes.FirstOrDefault(a => !R9Place.Pooled(a.gameObject));
        var src = (loose != null ? loose : axes[0]).gameObject;
        // the handle (butt -> head) and the edge in the axe's own space, from R9Chop's Grip (+Z up the handle, +X the edge)
        var grip = src.transform.Find("Grip");
        Vector3 ga = grip.localRotation * Vector3.forward, ge = grip.localRotation * Vector3.right;
        float s = Mathf.Sin(AxeTilt * Mathf.Deg2Rad), c = Mathf.Cos(AxeTilt * Mathf.Deg2Rad);
        System.Func<Vector3, Quaternion> rotFor = N => Quaternion.LookRotation(Vector3.up * c - N * s, Vector3.Cross(Vector3.up, N)) * Quaternion.Inverse(Quaternion.LookRotation(ga, ge));
        var g = R9Place.CloneOne(src, holder, "Axe_" + hn); g.SetActive(true);
        var wall = r.shell.ToList();
        string why = "";
        bool ok = false;
        foreach (float d in new[] { 0.45f, 0.6f, 0.75f, 0.35f })
        {
            var spot = r.doorMid + r.alongW * (r.doorW / 2f + d);
            // the wall's face there: a ray in from outside, a metre up
            var o = new Vector3(spot.x, r.sill + 1.0f, spot.z) + r.outW * 1.5f;
            float best = float.MaxValue; Vector3 wp = spot;
            foreach (var col in r.shell) if (col.Raycast(new Ray(o, -r.outW), out var h, 2.5f) && h.distance < best) { best = h.distance; wp = h.point; }
            if (best == float.MaxValue) { why += $" {d:F2}: no wall;"; continue; }
            if (R9Place.Lean(g.transform, rotFor, wp, r.outW, 0.45f, wall, out string w)) { ok = true; why = w; log.Add($"{hn}: axe {d:F2} m past the latch edge, {w}"); break; }
            why += $" {d:F2}: {w};";
        }
        if (!ok)
        {
            // r31 fallback (the old hut's wall flares out low, so a leaning axe would tip): it lies flat on the ground
            // outside, beside the door on the latch side, handle along the wall, the head's flat side down
            var p0 = r.doorMid + r.outW * 0.9f + r.alongW * (r.doorW / 2f + 0.45f);
            float gy = R9Place.TY(p0);
            if (Physics.Raycast(new Vector3(p0.x, r.sill + 1.5f, p0.z), Vector3.down, out var gh, 4f, ~0, QueryTriggerInteraction.Ignore)) gy = Mathf.Max(gy, gh.point.y);
            g.transform.rotation = Quaternion.LookRotation(r.alongW, r.outW) * Quaternion.Inverse(Quaternion.LookRotation(ga, ge));
            g.transform.position = new Vector3(p0.x, gy + 0.05f, p0.z);
            log.Add($"{hn}: no place to lean ({why}): the axe lies on the ground by the door instead");
        }
        var rb = g.GetComponent<Rigidbody>(); if (rb != null) { rb.position = g.transform.position; rb.rotation = g.transform.rotation; }
        R9Place.PinAxe(g);
        log.Add($"{hn}: axe (copy of {src.name}) leaning on the wall by the door at {g.transform.position:F2}, held still until first grabbed");
    }

    // ---- free spots on the floor for a box (half sizes he) standing on it: hut-space grid, nearest `near` first
    static List<Vector3> Spots(Room r, Vector3 he, Vector3 nearW, float minDoor, List<Vector3> avoid, float avoidDist)
    {
        var res = new List<(Vector3 p, float d)>();
        var doorL = r.hut.InverseTransformPoint(r.doorMid);
        var nearL = r.hut.InverseTransformPoint(nearW);
        float inset = Mathf.Max(he.x, he.z) + 0.03f;
        for (float x = r.minX + inset; x <= r.maxX - inset + 1e-3f; x += 0.1f)
            for (float z = r.minZ + inset; z <= r.maxZ - inset + 1e-3f; z += 0.1f)
            {
                if (new Vector2(x - doorL.x, z - doorL.z).magnitude < minDoor) continue;
                var w = r.hut.TransformPoint(new Vector3(x, 0, z));
                if (avoid.Any(a => new Vector2(a.x - w.x, a.z - w.z).magnitude < avoidDist)) continue;
                // the floor right here (the deck or the model's floor), not a table or a shelf
                if (!Physics.Raycast(new Vector3(w.x, r.floor + 0.5f, w.z), Vector3.down, out var h, 0.8f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (Mathf.Abs(h.point.y - r.floor) > 0.03f) continue;
                bool isFloor = (r.deck != null && h.collider.transform == r.deck) || r.shell.Contains(h.collider);
                if (!isFloor) continue;
                var ctr = new Vector3(w.x, h.point.y + 0.015f + he.y, w.z);
                if (Physics.OverlapBox(ctr, he, r.hut.rotation, ~0, QueryTriggerInteraction.Ignore).Length > 0) continue;
                res.Add((new Vector3(w.x, h.point.y, w.z), new Vector2(x - nearL.x, z - nearL.z).magnitude));
            }
        return res.OrderBy(t => t.d).Select(t => t.p).ToList();
    }

    // ---- two forest firewood sets standing on end by the stove and the log stack: full working copies (R9Place.Clone, as
    // R9ShackWood: the round and its hidden halves and quarters, R9Chop's grain axis and eighths pool kept), under
    // Woodcutting/Firewood/<hut>Wood. Made once.
    static void Firewood(Room r)
    {
        string hn = r.hut.name;
        var fwRoot = R9Place.Find("Woodcutting/Firewood");
        if (fwRoot == null) { log.Add($"{hn}: WARNING no Woodcutting/Firewood: no firewood"); return; }
        var holder = R9Place.HolderUnder(fwRoot, hn + "Wood", out bool fresh);
        if (!fresh) { log.Add($"{hn}: its firewood is there already ({holder.childCount} sets): left as it is"); return; }
        Transform tmpl = null; WoodPiece round = null;
        foreach (Transform t in fwRoot)
        {
            if (!t.name.StartsWith("FirewoodSet_")) continue;
            var rw = t.GetComponentsInChildren<WoodPiece>(true).FirstOrDefault(w => w.name.StartsWith("log_round"));
            if (rw == null || rw.GetComponent<BoxCollider>() == null) continue;
            R9Place.Pull(rw);
            if (rw.isLive && !rw.isSplit) { tmpl = t; round = rw; break; }
        }
        if (tmpl == null) { log.Add($"{hn}: WARNING no whole FirewoodSet_N (a live round with a BoxCollider) to copy: no firewood"); return; }
        // the round's box: the axis nearest the grain is its length
        var bx = round.GetComponent<BoxCollider>();
        var gax = round.lengthAxis.sqrMagnitude > 0.01f ? round.lengthAxis.normalized : Vector3.forward;
        int la = Mathf.Abs(gax.x) > Mathf.Abs(gax.y) && Mathf.Abs(gax.x) > Mathf.Abs(gax.z) ? 0 : (Mathf.Abs(gax.y) > Mathf.Abs(gax.z) ? 1 : 2);
        float len = bx.size[la], dia = Mathf.Max(bx.size[(la + 1) % 3], bx.size[(la + 2) % 3]);
        var up = Vector3.zero; up[la] = 1f;
        var anchorT = r.hut.Find("R6Furnishings/logs"); if (anchorT == null) anchorT = r.hut.Find("R6Furnishings/stove");
        var anchor = anchorT != null ? anchorT.position : r.hut.position;
        var spots = Spots(r, new Vector3(dia / 2f + 0.01f, len / 2f, dia / 2f + 0.01f), anchor, 1.0f, new List<Vector3>(), 0f);
        int made = 0; var placed = new List<Vector3>();
        for (int k = 0; k < 2; k++)
        {
            Vector3? spot = null;
            foreach (var p in spots) if (placed.All(q => new Vector2(p.x - q.x, p.z - q.z).magnitude > dia + 0.04f)) { spot = p; break; }
            if (spot == null) { log.Add($"{hn}: WARNING no free floor for firewood set {k}"); break; }
            var map = R9Place.Clone(new[] { tmpl.gameObject }, holder, new[] { $"FirewoodSet_{hn}_{k}" }, out var mades);
            var cr = (WoodPiece)map[round];
            // standing on end, turned about the vertical a little differently each, its box's middle over the spot
            var rotRound = Quaternion.Euler(0f, 35f + 70f * k, 0f) * Quaternion.FromToRotation(up, Vector3.up);
            var target = spot.Value + Vector3.up * (len / 2f + 0.004f);
            var oldRot = cr.transform.rotation; var oldBox = cr.transform.TransformPoint(bx.center);
            var delta = rotRound * Quaternion.Inverse(oldRot);
            foreach (var w in mades[0].GetComponentsInChildren<WoodPiece>(true))
            {
                var t = w.transform;
                t.SetPositionAndRotation(target + delta * (t.position - oldBox), delta * t.rotation);
                var rb = t.GetComponent<Rigidbody>(); if (rb != null) { rb.position = t.position; rb.rotation = t.rotation; }
                EditorUtility.SetDirty(t);
            }
            placed.Add(spot.Value); made++;
            Physics.SyncTransforms();
        }
        log.Add($"{hn}: {made} firewood sets (copies of {tmpl.name}: a round standing on end, its halves and quarters) by the {(anchorT != null ? anchorT.name : "room's middle")}, in {R9Place.PathOf(holder)}");
    }


    // ---- a trash can in a far corner of the room: a full copy of a supply shack can (R9Place.CloneOne), held still where
    // it stands (DigLoot, R9Place.Pin) until first carried; registration adds it to LitterManager.bags. Made once.
    static void TrashCan(Room r)
    {
        string hn = r.hut.name;
        var holder = R9Place.HolderUnder(r.hut, "R31TrashCan", out bool fresh);
        if (!fresh) { log.Add($"{hn}: its trash can is there already: left as it is"); return; }
        var mgr = Object.FindObjectsOfType<LitterManager>(true).FirstOrDefault();
        if (mgr == null) { log.Add($"{hn}: WARNING no LitterManager: no trash can"); return; }
        R9Place.Pull(mgr);
        var src = (mgr.bags ?? new LitterBag[0]).Where(b => b != null && b.name.StartsWith("TrashCan_")).OrderBy(b => b.name).FirstOrDefault();
        if (src == null) { log.Add($"{hn}: WARNING no supply shack trash can (LitterManager.bags TrashCan_*) to copy: no can"); return; }
        // the can's lowest point and its radius, in its own space (origin at the rim's top)
        float low = 0f, rad = 0.17f;
        var bc = src.GetComponent<BoxCollider>();
        if (bc != null) { low = bc.center.y - bc.size.y / 2f; rad = Mathf.Max(bc.size.x, bc.size.z) / 2f; }
        foreach (var mf in src.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null || !mf.gameObject.activeSelf) continue;
            var m = src.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            foreach (var v in mf.sharedMesh.vertices) { var p = m.MultiplyPoint3x4(v); low = Mathf.Min(low, p.y); rad = Mathf.Max(rad, new Vector2(p.x, p.z).magnitude); }
        }
        var woodT = R9Place.Find("Woodcutting/Firewood/" + hn + "Wood");
        var wood = woodT != null ? woodT.GetComponentsInChildren<WoodPiece>(true).Select(w => w.transform.position).ToList() : new List<Vector3>();
        var he = new Vector3(rad + 0.02f, -low / 2f, rad + 0.02f);
        var spots = Spots(r, he, r.doorMid, 1.3f, wood, 0.55f);
        // a corner: the spot closest to two walls, of those well away from the door
        Vector3? best = null; float bestScore = float.MaxValue;
        foreach (var p in spots)
        {
            var l = r.hut.InverseTransformPoint(p);
            float dx = Mathf.Min(l.x - r.minX, r.maxX - l.x), dz = Mathf.Min(l.z - r.minZ, r.maxZ - l.z);
            float score = dx + dz - 0.2f * Vector3.Distance(p, r.doorMid);
            if (score < bestScore) { bestScore = score; best = p; }
        }
        if (best == null) { log.Add($"{hn}: WARNING no free floor for the trash can"); return; }
        var g = R9Place.CloneOne(src.gameObject, holder, "TrashCan_" + hn); g.SetActive(true);
        var packed = g.transform.Find("Packed");
        if (packed != null) foreach (Transform t in packed.Cast<Transform>().ToList()) Object.DestroyImmediate(t.gameObject);
        var pos = best.Value + Vector3.up * (-low + 0.004f);
        g.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, (hn.Length * 47) % 360, 0f));
        var rb = g.GetComponent<Rigidbody>(); if (rb != null) { rb.position = pos; rb.rotation = g.transform.rotation; rb.velocity = Vector3.zero; }
        R9Place.Pin(g);
        var l2 = r.hut.InverseTransformPoint(best.Value);
        log.Add($"{hn}: trash can (copy of {src.name}) {Mathf.Min(l2.x - r.minX, r.maxX - l2.x):F2} / {Mathf.Min(l2.z - r.minZ, r.maxZ - l2.z):F2} m off the walls, "
              + $"{Vector3.Distance(best.Value, r.doorMid):F2} m from the door, held still until first carried");
    }


    // ================================================================================================== meshes
    internal class MeshB
    {
        public List<Vector3> v = new List<Vector3>(); public List<Vector2> uv = new List<Vector2>(); public List<int> t = new List<int>();
        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, Vector3 outward)
        {
            int k = v.Count; v.AddRange(new[] { a, b, c, d }); uv.AddRange(new[] { ua, ub, uc, ud });
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) >= 0) t.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
            else t.AddRange(new[] { k, k + 2, k + 1, k, k + 3, k + 2 });
        }
        public Mesh Build()
        {
            var m = new Mesh();
            if (v.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateNormals(); m.RecalculateBounds(); m.RecalculateTangents();
            return m;
        }
    }

    // a plank box: centre c, unit axes ax (length), ay (width), az (thickness); its faces show one plank of the pier texture
    internal static void AddPlank(MeshB m, Vector3 c, Vector3 ax, Vector3 ay, Vector3 az, float len, float wid, float th, int island)
    {
        var r = Islands[((island % Islands.Length) + Islands.Length) % Islands.Length];
        float uLen = r.width * Mathf.Clamp(len / (IslandMetres * wid / PlankW), 0.08f, 1f);
        float u0 = r.x + (r.width - uLen) * (((island * 7) % 5) / 4f), u1 = u0 + uLen;
        float v0 = r.y, v1 = r.y + r.height, vE = r.y + r.height * 0.25f;
        Vector3 X = ax * len / 2f, Y = ay * wid / 2f, Z = az * th / 2f;
        Vector2 A(float u, float v) => new Vector2(u, v);
        // the two faces
        m.Quad(c - X - Y + Z, c + X - Y + Z, c + X + Y + Z, c - X + Y + Z, A(u0, v0), A(u1, v0), A(u1, v1), A(u0, v1), az);
        m.Quad(c + X - Y - Z, c - X - Y - Z, c - X + Y - Z, c + X + Y - Z, A(u0, v0), A(u1, v0), A(u1, v1), A(u0, v1), -az);
        // the long edges
        m.Quad(c - X + Y + Z, c + X + Y + Z, c + X + Y - Z, c - X + Y - Z, A(u0, v1), A(u1, v1), A(u1, vE), A(u0, vE), ay);
        m.Quad(c - X - Y - Z, c + X - Y - Z, c + X - Y + Z, c - X - Y + Z, A(u0, v0), A(u1, v0), A(u1, vE), A(u0, vE), -ay);
        // the ends
        float ue = u0 + uLen * 0.03f;
        m.Quad(c + X - Y + Z, c + X - Y - Z, c + X + Y - Z, c + X + Y + Z, A(u0, v0), A(ue, v0), A(ue, v1), A(u0, v1), ax);
        m.Quad(c - X - Y - Z, c - X - Y + Z, c - X + Y + Z, c - X + Y - Z, A(u0, v0), A(ue, v0), A(ue, v1), A(u0, v1), -ax);
    }

    // a box with world-scaled plank UVs (R6Shack.BoxMesh: one tile per 1/uvPerM m), for the deck and the steps
    static Mesh BoxMesh(Vector3 size, float uvPerM)
    {
        var h = size / 2; var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
        void F(Vector3 c, Vector3 a, Vector3 b, float la, float lb)
        {
            int k = v.Count;
            v.AddRange(new[] { c - a - b, c + a - b, c + a + b, c - a + b });
            uv.AddRange(new[] { new Vector2(0, 0), new Vector2(la * uvPerM, 0), new Vector2(la * uvPerM, lb * uvPerM), new Vector2(0, lb * uvPerM) });
            if (Vector3.Dot(Vector3.Cross(a, b), c) >= 0) t.AddRange(new[] { k, k + 2, k + 1, k, k + 3, k + 2 });
            else t.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
        }
        F(new Vector3(0, h.y, 0), new Vector3(h.x, 0, 0), new Vector3(0, 0, h.z), size.x, size.z);
        F(new Vector3(0, -h.y, 0), new Vector3(h.x, 0, 0), new Vector3(0, 0, h.z), size.x, size.z);
        F(new Vector3(h.x, 0, 0), new Vector3(0, 0, h.z), new Vector3(0, h.y, 0), size.z, size.y);
        F(new Vector3(-h.x, 0, 0), new Vector3(0, 0, h.z), new Vector3(0, h.y, 0), size.z, size.y);
        F(new Vector3(0, 0, h.z), new Vector3(h.x, 0, 0), new Vector3(0, h.y, 0), size.x, size.y);
        F(new Vector3(0, 0, -h.z), new Vector3(h.x, 0, 0), new Vector3(0, h.y, 0), size.x, size.y);
        var m = new Mesh(); m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(t, 0);
        m.RecalculateNormals(); m.RecalculateBounds(); m.RecalculateTangents();
        return m;
    }

    // a fresh asset each time (R9OldHutWall: CopySerialized onto the old asset left the GPU copy stale)
    internal static Mesh SaveMesh(Mesh m, string path)
    {
        if (AssetDatabase.LoadAssetAtPath<Mesh>(path) != null) AssetDatabase.DeleteAsset(path);
        m.name = System.IO.Path.GetFileNameWithoutExtension(path);
        AssetDatabase.CreateAsset(m, path);
        return m;
    }
}
