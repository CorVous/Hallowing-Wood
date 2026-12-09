using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRCLightVolumes;
using Object = UnityEngine.Object;

// Round 6 cabins and supply shack (Cor's VR test 12-02 21:32, notes #6 and #12), edited in place on the open scene
// (Assets/Campsite/TestForestVRC.unity). Idempotent: a second run changes nothing that is already done (door surgery,
// pools, clones are found and kept; the furnishings, the decks and the board are rebuilt the same way). Does not save.
//  #6 every cabin, shed and hut of BuildingsKit (not the outhouse or the info kiosk) can be entered and is furnished:
//     - a working door (CabinDoor, Interact, synced) on the ranger cabin, the maintenance shed and the woodshed (their
//       modelled leaves on a hinge), the old hut and the caretaker shack (the door panel cut out of the wall mesh onto a
//       hinge), the moss hut (its 0.56 x 1.04 m opening raised to a 1.8 m doorway, a plank leaf); the pier cabin and the
//       outhouse already had theirs;
//     - a plank deck over the ground in the two ground-floored ones (woodshed, caretaker shack), a step at the moss hut;
//     - Poly Haven CC0 furniture (day bed, table, chairs, bookshelf, barrel stove) laid out per room, each checked against
//       the walls and the other pieces (OverlapBox) and nudged toward the room's middle when it touches, dropped when it
//       cannot fit; 3 split logs stacked in each (static copies of the firewood meshes: WoodPiece is the fire kit's);
//     - the woodshed is 1.15x (its 1.66 m door opening becomes 1.9 m).
//  #12 the woodshed by camp becomes the supply shack: its door opens; inside, a counter and a flat uGUI board (the camp
//     options board's style, laser-clicked) whose rows take items out of VRCObjectPools (ShackSpawner/ShackButton):
//     hurricane and wooden lanterns (the old crate pools, topped up to 8 each), flashlights (Poly Haven "Small Plastic
//     Torch", a Light Volumes spot light toggled by Use, synced: ShackFlashlight), camp mugs (The Base Mesh mug, blue
//     enamel) 8 each, and sleeping bags in six colours (the old pool's 12 bags split into one pool per colour, 4 each).
//     The lantern crates and the bag pile at camp are removed.
// Building geometry is given in each model's own Blender coordinates (Z up, from mech/r10shack/tools: measure, rooms,
// openings, islands); Frame maps them into the scene by matching a known part of each model (see Calibrate).
public static class R6Shack
{
    const int PickupLayer = 13;
    const string FurnDir = "Assets/Buildings/Furniture/", GenDir = "Assets/Buildings/Generated/", ShackDir = "Assets/Shack/";
    const string FadeShader = "Campsite/Prop Fade";
    const float Proximity = 4f;
    static readonly List<string> log = new List<string>();

    // spawn caps (Cor: "e.g. 8 lanterns, 8 flashlights, 8 cups, 6 bags per colour"; bags kept at 4: 24 two-metre bags)
    const int HurricaneN = 8, WoodenN = 8, TorchN = 8, MugN = 8, BagsPerColour = 4;
    static readonly string[] BagColours = { "green", "navy", "red", "mustard", "brown", "grey" };
    static readonly Color[] BagDots = { CampUI.Hex(0x5B7A2A), CampUI.Hex(0x3A5A9A), CampUI.Hex(0xB8392C), CampUI.Hex(0xC89A2E), CampUI.Hex(0x8A5A32), CampUI.Hex(0x8A9096) };

    // the flashlight beam: far strength F = I x size^2 (as CampLightsSetup gives every light), narrow cone
    const float TorchF = 40f, TorchSize = 0.5f, TorchAngle = 32f, TorchFalloff = 0.6f;
    static readonly Color TorchColor = new Color(1f, 0.93f, 0.8f);

    public static string Apply()
    {
        log.Clear(); shackFrame = null; shackFloor = 0; mats.Clear(); lensOn = null;
        var scene = EditorSceneManager.GetActiveScene();
        var kit = Root("BuildingsKit");
        if (kit == null) { Debug.LogWarning("[R6Shack] no BuildingsKit"); return "[R6Shack] no BuildingsKit in the open scene: nothing done"; }
        ProgramAssetsCheck();
        Physics.SyncTransforms();

        foreach (var spec in Specs())
        {
            var g = kit.transform.Find(spec.name);
            if (g == null) { log.Add(spec.name + ": not in the scene, skipped"); continue; }
            try { Building(g, spec); }
            catch (System.Exception e) { log.Add(spec.name + ": FAILED " + e.Message); Debug.LogException(e); }
        }
        bool shackOk = false;
        try { shackOk = Shack(kit.transform); }
        catch (System.Exception e) { log.Add("shack: FAILED " + e.Message); Debug.LogException(e); }
        if (shackOk) RemoveOldSpawners();
        else log.Add("the lantern crates and the bag pile at camp are KEPT (the shack is not working)");

        EditorSceneManager.MarkSceneDirty(scene);
        string s = "[R6Shack] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    [MenuItem("Campsite/Patches/R6Shack (cabins + supply shack)")]
    static void Menu() { Apply(); }

    // ================================================================================================================
    // building specs (Blender coordinates of each model: x, y on the ground, z up; see the tools' measure/rooms output)
    // ================================================================================================================
    enum DoorKind { None, MoveParts, Extract, MossHut }
    class Item
    {
        public string key; public float x, y, fx, fy; public Vector3 scale = Vector3.one;
        public Item(string k, float x, float y, float fx, float fy, float sx = 1, float sy = 1, float sz = 1) { key = k; this.x = x; this.y = y; this.fx = fx; this.fy = fy; scale = new Vector3(sx, sy, sz); }
    }
    class Spec
    {
        public string name;
        public string featurePart;                  // calibration: a part name prefix (null: all meshes of the building)
        public Vector3 featMin, featMax;            // ... whose vertices lie in this box (model coordinates)
        public float modelScale = 1f;               // set the model's scale (the woodshed)
        public float floorZ;                        // the floor's height in the model (ignored with a deck)
        public bool deck; public Vector2 deckMin, deckMax;
        public Vector2 centre;                      // the room's middle (nudges go toward it)
        public DoorKind door; public string[] doorParts; public string doorMesh; public Vector3 cutMin, cutMax;
        public Vector2 hinge, latch, outDir;
        public float swing = 85f;
        public Item[] items = new Item[0];
        public bool shack;
    }

    static Spec[] Specs()
    {
        // the pier cabin's room is a square turned 30 degrees in its model: u along 30 deg, v along 120 deg, door on -v
        Vector2 UV(float u, float v) => new Vector2(u * 0.866f + v * -0.5f, u * 0.5f + v * 0.866f);
        Item PI(string k, float u, float v, float fu, float fv, float sx = 1, float sy = 1, float sz = 1)
        { var p = UV(u, v); var f = UV(fu, fv); return new Item(k, p.x, p.y, f.x, f.y, sx, sy, sz); }
        const float T = 0.75f, TH = 1.36f;   // the table: 1.8 x 0.66 x 0.55 m as modelled -> 1.35 long, 0.75 high
        return new[] {
            new Spec { name = "Woodshed", featurePart = "Door_Tex2_0", featMin = new Vector3(0.30f, -1.32f, 0.16f), featMax = new Vector3(1.06f, -1.25f, 1.86f),
                modelScale = 1.15f, deck = true, deckMin = new Vector2(-1.33f, -1.17f), deckMax = new Vector2(1.33f, 1.16f), centre = new Vector2(0, 0),
                door = DoorKind.MoveParts, doorParts = new[] { "Door_Tex2_0", "DoorBolt_Tex2_0", "DoorBoltP1_", "DoorBoltP2_", "DoorHingeP1_", "DoorHingeP2_" },
                hinge = new Vector2(1.07f, -1.285f), latch = new Vector2(0.32f, -1.285f), outDir = new Vector2(0, -1), shack = true,
                items = new[] { new Item("table", -1.03f, 0.25f, 1, 0, T, TH, 1), new Item("logs", -1.0f, -0.85f, 1, 0) } },
            new Spec { name = "MaintenanceShed", featurePart = "Door_Exterior4_0", featMin = new Vector3(-2.73f, -0.28f, 0.41f), featMax = new Vector3(-1.75f, -0.19f, 2.40f),
                floorZ = 0.397f, centre = new Vector2(1.3f, 0.2f),
                door = DoorKind.MoveParts, doorParts = new[] { "Door_Exterior4_0", "DoorHandle_Exterior4_0" },
                hinge = new Vector2(-2.71f, -0.235f), latch = new Vector2(-1.77f, -0.235f), outDir = new Vector2(0, -1),
                items = new[] {
                    new Item("bed", 1.45f, 1.43f, 0, -1), new Item("table", 1.35f, -0.95f, 0, 1, T, TH, 1),
                    new Item("chair", 1.0f, -0.22f, 0, -1), new Item("chair", 1.72f, -0.22f, 0, -1), new Item("stove", 2.5f, 0.3f, -1, 0),
                    new Item("bookshelf", -1.6f, 1.61f, 0, -1, 0.9f, 0.9f, 0.9f), new Item("logs", -0.75f, 0.15f, 0, 1) } },   // the left room's side window (y 0.25-1.04) stays clear
            new Spec { name = "RangerCabin", featurePart = "Object_12", featMin = new Vector3(-1.59f, -2.02f, 1.23f), featMax = new Vector3(-0.55f, -1.85f, 3.28f),
                floorZ = 1.177f, centre = new Vector2(-0.2f, 0.9f),
                door = DoorKind.MoveParts, doorParts = new[] { "Object_12", "Object_14", "Object_16", "Object_18" },
                hinge = new Vector2(-0.57f, -1.935f), latch = new Vector2(-1.57f, -1.935f), outDir = new Vector2(0, -1),
                items = new[] {
                    new Item("bed", 0.8f, 3.0f, 0, -1), new Item("table", -2.35f, 2.0f, 1, 0, T, TH, 1),
                    new Item("chair", -1.62f, 1.6f, -1, 0), new Item("chair", -1.62f, 2.4f, -1, 0), new Item("stove", 1.95f, -0.9f, -1, 0),
                    new Item("bookshelf", 2.07f, 1.98f, -1, 0, 0.9f, 0.9f, 0.9f), new Item("logs", 0.3f, -1.35f, 1, 0) } },   // windows: sides y 0.44-1.31, back x -1.83..-0.96, front x 0.57-1.44
            new Spec { name = "PierCabin", featurePart = "Object095", featMin = new Vector3(0.59f, -1.41f, 0.16f), featMax = new Vector3(0.84f, -1.11f, 1.76f),
                floorZ = 0.181f, centre = Vector2.zero, door = DoorKind.None,
                items = new[] {
                    PI("bed", 0.2f, 0.89f, 0, -1), PI("table", 0.98f, -0.35f, -1, 0, T, TH, 1), PI("chair", 0.45f, -0.35f, 1, 0),
                    PI("stove", -0.95f, 0.25f, 1, 0), PI("logs", -0.95f, -0.45f, 0, 1) } },
            new Spec { name = "OldHut", featMin = new Vector3(-0.93f, -1.165f, 0.06f), featMax = new Vector3(-0.07f, -1.12f, 1.88f),
                floorZ = 0.05f, centre = new Vector2(0, 0.5f),
                door = DoorKind.Extract, doorMesh = "22_abandoned_hut", cutMin = new Vector3(-0.935f, -1.165f, 0.055f), cutMax = new Vector3(-0.065f, -1.115f, 1.885f),
                hinge = new Vector2(-0.92f, -1.14f), latch = new Vector2(-0.08f, -1.14f), outDir = new Vector2(0, -1),
                items = new[] {
                    new Item("bed", -1.53f, 0.8f, 1, 0), new Item("table", 0.9f, 1.55f, 0, -1, T, TH, 1),
                    new Item("chair", 0.55f, 0.85f, 0, 1), new Item("chair", 1.25f, 0.85f, 0, 1), new Item("bookshelf", 1.71f, -0.25f, -1, 0, 0.9f, 0.9f, 0.9f),
                    new Item("stove", 0.75f, -0.62f, 0, 1), new Item("logs", -1.45f, -0.75f, 0, 1) } },
            new Spec { name = "TrailCaretaker_1", featurePart = "Box932", featMin = new Vector3(-0.39f, -3.58f, 1.74f), featMax = new Vector3(1.58f, -2.83f, 2.81f),
                deck = true, deckMin = new Vector2(-1.77f, -2.83f), deckMax = new Vector2(1.77f, 3.16f), centre = new Vector2(0, 0.2f),
                door = DoorKind.Extract, doorMesh = "Box927_Down", cutMin = new Vector3(-0.02f, -2.80f, 0.14f), cutMax = new Vector3(1.21f, -2.70f, 2.23f),
                hinge = new Vector2(1.19f, -2.75f), latch = new Vector2(0.0f, -2.75f), outDir = new Vector2(0, -1),
                items = new[] {
                    new Item("bed", 1.33f, 2.15f, -1, 0), new Item("table", -1.45f, 0.9f, 1, 0, T, TH, 1),
                    new Item("chair", -0.75f, 0.55f, -1, 0), new Item("chair", -0.75f, 1.25f, -1, 0), new Item("stove", -1.4f, 2.75f, 1, 0),
                    new Item("bookshelf", 0.0f, 2.85f, 0, -1), new Item("logs", -1.4f, 2.0f, 0, 1) } },
            new Spec { name = "TrailMossHut_1", featMin = new Vector3(-0.79f, -1.49f, 0.48f), featMax = new Vector3(-0.61f, -1.31f, 1.15f),
                floorZ = 0.521f, centre = new Vector2(0, 0),
                door = DoorKind.MossHut, doorMesh = "21_old_forest_hut",
                hinge = new Vector2(-0.075f, -1.40f), latch = new Vector2(-0.625f, -1.40f), outDir = new Vector2(0, -1),
                items = new[] {
                    new Item("bed", 0.1f, 0.89f, 0, -1), new Item("table", -1.0f, -0.4f, 1, 0, 0.6f, TH, 1), new Item("chair", -0.33f, -0.4f, -1, 0),
                    new Item("bookshelf", 1.08f, -0.15f, -1, 0, 0.8f, 0.8f, 0.8f), new Item("logs", 1.0f, -1.0f, 1, 0) } },
        };
    }

    // ================================================================================================================
    // Frame: model (Blender) coordinates -> the scene. Unity's FBX import turns Blender's axes; which way is found per
    // building by matching a part of the model (Calibrate). inst = the model's root under the building.
    // ================================================================================================================
    class Frame
    {
        public Transform g, inst; public int ax; public float sx, sz;
        public Vector3 L(Vector3 b) { float a = ax == 0 ? b.x : b.y, c = ax == 0 ? b.y : b.x; return new Vector3(sx * a, b.z, sz * c); }
        public Vector3 B(Vector3 u) { float a = u.x * sx, c = u.z * sz; return ax == 0 ? new Vector3(a, c, u.y) : new Vector3(c, a, u.y); }
        public Vector3 W(float x, float y, float z) => inst.TransformPoint(L(new Vector3(x, y, z)));
        public Vector3 W(Vector2 p, float z) => W(p.x, p.y, z);
        public Vector3 Dir(float x, float y) { var d = inst.TransformDirection(L(new Vector3(x, y, 0))); d.y = 0; return d.normalized; }
        public Vector3 Dir(Vector2 d) => Dir(d.x, d.y);
        public string Name => $"{(sx > 0 ? "+" : "-")}{(ax == 0 ? "x" : "y")},z,{(sz > 0 ? "+" : "-")}{(ax == 0 ? "y" : "x")}";
    }

    static bool Skip(Transform t, Transform g)
    {
        for (var p = t; p != null && p != g; p = p.parent)
            if (p.name == "R6Furnishings" || p.name == "R6Deck" || p.name == "R6Step" || p.name == "Supply") return true;
        return false;
    }

    static Frame Calibrate(Transform g, Spec s)
    {
        var inst = g.childCount > 0 ? g.GetChild(0) : null;
        if (inst == null) return null;
        var pts = new List<Vector3>();
        var toInst = inst.worldToLocalMatrix;
        foreach (var mf in g.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null || Skip(mf.transform, g)) continue;
            if (s.featurePart != null && !mf.name.StartsWith(s.featurePart)) continue;
            var m = toInst * mf.transform.localToWorldMatrix;
            var vs = mf.sharedMesh.vertices; int step = Mathf.Max(1, vs.Length / 20000);
            for (int i = 0; i < vs.Length; i += step) pts.Add(m.MultiplyPoint3x4(vs[i]));
        }
        if (pts.Count == 0) { log.Add($"{g.name}: calibration part {s.featurePart ?? "(all)"} not found"); return null; }
        Frame best = null; float bestScore = -1;
        foreach (int ax in new[] { 0, 1 })
        foreach (float sx in new[] { 1f, -1f })
        foreach (float sz in new[] { 1f, -1f })
        {
            var f = new Frame { g = g, inst = inst, ax = ax, sx = sx, sz = sz };
            int n = 0;
            foreach (var p in pts)
            {
                var b = f.B(p);
                if (b.x >= s.featMin.x && b.x <= s.featMax.x && b.y >= s.featMin.y && b.y <= s.featMax.y && b.z >= s.featMin.z && b.z <= s.featMax.z) n++;
            }
            float score = s.featurePart != null ? n / (float)pts.Count : n;
            if (score > bestScore) { bestScore = score; best = f; }
        }
        bool ok = s.featurePart != null ? bestScore >= 0.6f : bestScore >= 12;
        log.Add($"{g.name}: frame {best.Name} (match {(s.featurePart != null ? (bestScore * 100).ToString("F0") + " %" : bestScore + " vertices")}{(ok ? "" : ", TOO WEAK: building skipped")})");
        return ok ? best : null;
    }

    // ================================================================================================================
    static void Building(Transform g, Spec s)
    {
        var inst = g.childCount > 0 ? g.GetChild(0) : null;
        if (inst == null) { log.Add(g.name + ": no model under it"); return; }
        if (s.modelScale != 1f && Mathf.Abs(inst.localScale.x - s.modelScale) > 1e-4f)
        {
            if (g.Find("R6Door") != null) log.Add(g.name + ": WARNING the door is already hinged at another scale; scale left");
            else { inst.localScale = Vector3.one * s.modelScale; log.Add($"{g.name}: model x{s.modelScale}"); }
            Physics.SyncTransforms();
        }
        var f = Calibrate(g, s);
        if (f == null) return;

        // the door
        switch (s.door)
        {
            case DoorKind.MoveParts: DoorMoveParts(f, s); break;
            case DoorKind.Extract: DoorExtract(f, s); break;
            case DoorKind.MossHut: MossHutDoor(f, s); break;
        }
        Physics.SyncTransforms();

        // the floor: a plank deck over the ground where the model has none
        float floorY;
        var oldDeck = g.Find("R6Deck"); if (oldDeck != null) Object.DestroyImmediate(oldDeck.gameObject);
        if (s.deck) floorY = Deck(f, s);
        else floorY = f.W(s.centre, s.floorZ).y;
        Physics.SyncTransforms();

        // furniture
        var old = g.Find("R6Furnishings"); if (old != null) Object.DestroyImmediate(old.gameObject);
        Physics.SyncTransforms();
        var root = new GameObject("R6Furnishings").transform; root.SetParent(g, false);
        int placed = 0, nudged = 0; var dropped = new List<string>(); var notes = new List<string>();
        foreach (var it in s.items)
        {
            var res = Place(f, s, root, it, floorY, notes);
            if (res == 0) dropped.Add(it.key); else { placed++; if (res == 2) nudged++; }
            Physics.SyncTransforms();
        }
        log.Add($"{g.name}: {placed}/{s.items.Length} pieces placed ({nudged} nudged off a wall{(dropped.Count > 0 ? ", DROPPED (no room): " + string.Join(", ", dropped) : "")}){(notes.Count > 0 ? "; " + string.Join("; ", notes) : "")}");
        Checks(f, s, floorY);
        if (s.shack) { shackFrame = f; shackFloor = floorY; }
    }

    static Frame shackFrame; static float shackFloor;

    // ---- doors --------------------------------------------------------------------------------------------------------
    static void Unpack(Transform inst)
    {
        if (PrefabUtility.IsPartOfPrefabInstance(inst.gameObject))
            PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(inst.gameObject), PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
    }

    static GameObject NewPivot(Frame f, Spec s)
    {
        var pivot = new GameObject("R6Door");
        pivot.transform.SetParent(f.g, false);
        pivot.transform.position = f.W(s.hinge, 0);
        pivot.transform.localRotation = Quaternion.identity;
        pivot.layer = f.g.gameObject.layer;
        return pivot;
    }

    static void FinishDoor(Frame f, Spec s, GameObject pivot, string what)
    {
        // a box round the leaf, from its vertices in the pivot's space
        var lb = new Bounds(); bool first = true;
        foreach (var mf in pivot.GetComponentsInChildren<MeshFilter>())
        {
            if (mf.sharedMesh == null) continue;
            var m = pivot.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            foreach (var v in mf.sharedMesh.vertices) { var p = m.MultiplyPoint3x4(v); if (first) { lb = new Bounds(p, Vector3.zero); first = false; } else lb.Encapsulate(p); }
        }
        var box = pivot.AddComponent<BoxCollider>(); box.center = lb.center; box.size = Vector3.Max(lb.size, new Vector3(0.05f, 0.05f, 0.05f));
        foreach (var t in pivot.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);   // it moves: no static batching
        // open = the leaf turned from its latch side toward the outside, by `swing`
        var lat = f.g.InverseTransformDirection(f.W(s.latch, 0) - f.W(s.hinge, 0)); lat.y = 0;
        var outw = f.g.InverseTransformDirection(f.Dir(s.outDir)); outw.y = 0;
        float a = Vector3.SignedAngle(lat, outw, Vector3.up);
        var door = pivot.AddUdonSharpComponent<CabinDoor>();
        door.closedYaw = 0f; door.openYaw = Mathf.Sign(a) * s.swing; door.swingTime = 0.9f;
        UdonSharpEditorUtility.CopyProxyToUdon(door);
        var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(door);
        if (ub != null) { ub.interactText = "Door"; ub.proximity = 2.5f; }
        log.Add($"{f.g.name}: door {what}, {lb.size.x:F2} x {lb.size.y:F2} m leaf, opens {door.openYaw:F0} deg outward");
    }

    static void DoorMoveParts(Frame f, Spec s)
    {
        if (f.g.Find("R6Door") != null) { log.Add(f.g.name + ": door already hinged"); return; }
        Unpack(f.inst);
        var parts = f.inst.GetComponentsInChildren<Transform>(true).Where(t => t.GetComponent<Renderer>() != null && s.doorParts.Any(p => t.name.StartsWith(p))).ToList();
        if (parts.Count == 0) { log.Add(f.g.name + ": WARNING door parts not found"); return; }
        var pivot = NewPivot(f, s);
        foreach (var t in parts)
        {
            t.SetParent(pivot.transform, true);
            foreach (var mc in t.GetComponents<MeshCollider>()) Object.DestroyImmediate(mc);
        }
        FinishDoor(f, s, pivot, $"hinged ({parts.Count} parts)");
    }

    // the door panel's triangles (all corners inside cutMin..cutMax) leave the wall mesh for a leaf on a hinge; the leaf
    // is made two-sided (the panel was modelled from the outside only)
    static void DoorExtract(Frame f, Spec s)
    {
        if (f.g.Find("R6Door") != null) { log.Add(f.g.name + ": door already cut out"); return; }
        Unpack(f.inst);
        var mf = f.g.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(m => m.name.StartsWith(s.doorMesh) && !Skip(m.transform, f.g));
        if (mf == null || mf.sharedMesh == null) { log.Add(f.g.name + ": WARNING wall mesh " + s.doorMesh + " not found"); return; }
        var src = mf.sharedMesh; var mr = mf.GetComponent<MeshRenderer>(); var mc = mf.GetComponent<MeshCollider>();
        var toInst = f.inst.worldToLocalMatrix * mf.transform.localToWorldMatrix;
        var vs = src.vertices;
        bool In(int i) { var b = f.B(toInst.MultiplyPoint3x4(vs[i])); return b.x >= s.cutMin.x && b.x <= s.cutMax.x && b.y >= s.cutMin.y && b.y <= s.cutMax.y && b.z >= s.cutMin.z && b.z <= s.cutMax.z; }
        var keep = new List<int>[src.subMeshCount]; var leafTris = new List<int>[src.subMeshCount]; int cut = 0;
        for (int sm = 0; sm < src.subMeshCount; sm++)
        {
            keep[sm] = new List<int>(); leafTris[sm] = new List<int>();
            var tris = src.GetTriangles(sm);
            for (int i = 0; i < tris.Length; i += 3)
            {
                bool isLeaf = In(tris[i]) && In(tris[i + 1]) && In(tris[i + 2]);
                (isLeaf ? leafTris[sm] : keep[sm]).AddRange(new[] { tris[i], tris[i + 1], tris[i + 2] });
                if (isLeaf) cut++;
            }
        }
        if (cut == 0) { log.Add(f.g.name + ": WARNING no door panel triangles in the cut box: door left as modelled"); return; }
        var body = Object.Instantiate(src); body.name = src.name + "_r6";
        for (int sm = 0; sm < src.subMeshCount; sm++) body.SetTriangles(keep[sm], sm);
        body = SaveMesh(body, GenDir + "r6_" + f.g.name + "_body.asset");
        mf.sharedMesh = body; if (mc != null) mc.sharedMesh = body;

        var pivot = NewPivot(f, s);
        var toPivot = pivot.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
        var nrm = src.normals; var uv = src.uv; bool hasN = nrm != null && nrm.Length == vs.Length, hasUV = uv != null && uv.Length == vs.Length;
        var lv = new List<Vector3>(); var ln = new List<Vector3>(); var luv = new List<Vector2>(); var subs = new List<List<int>>(); var mats = new List<Material>();
        for (int sm = 0; sm < src.subMeshCount; sm++)
        {
            if (leafTris[sm].Count == 0) continue;
            var t = new List<int>();
            foreach (bool back in new[] { false, true })
                for (int i = 0; i < leafTris[sm].Count; i += 3)
                {
                    int b0 = lv.Count;
                    for (int k = 0; k < 3; k++)
                    {
                        int vi = leafTris[sm][i + k];
                        lv.Add(toPivot.MultiplyPoint3x4(vs[vi]));
                        var n = hasN ? toPivot.MultiplyVector(nrm[vi]).normalized : Vector3.up;
                        ln.Add(back ? -n : n); luv.Add(hasUV ? uv[vi] : Vector2.zero);
                    }
                    if (back) t.AddRange(new[] { b0, b0 + 2, b0 + 1 }); else t.AddRange(new[] { b0, b0 + 1, b0 + 2 });
                }
            subs.Add(t); mats.Add(mr != null && sm < mr.sharedMaterials.Length ? mr.sharedMaterials[sm] : null);
        }
        var leafMesh = new Mesh { name = "r6_" + f.g.name + "_door" };
        leafMesh.SetVertices(lv); leafMesh.SetNormals(ln); leafMesh.SetUVs(0, luv);
        leafMesh.subMeshCount = subs.Count; for (int i = 0; i < subs.Count; i++) leafMesh.SetTriangles(subs[i], i);
        leafMesh.RecalculateBounds(); leafMesh.RecalculateTangents();
        leafMesh = SaveMesh(leafMesh, GenDir + "r6_" + f.g.name + "_door.asset");
        var leaf = new GameObject("leaf"); leaf.transform.SetParent(pivot.transform, false); leaf.layer = pivot.layer;
        leaf.AddComponent<MeshFilter>().sharedMesh = leafMesh;
        var lr = leaf.AddComponent<MeshRenderer>(); lr.sharedMaterials = mats.ToArray(); lr.shadowCastingMode = ShadowCastingMode.On;
        FinishDoor(f, s, pivot, $"cut out of {mf.name} ({cut} triangles)");
    }

    // the moss hut: its door frame (two round posts and a lintel log round a 0.56 x 1.04 m opening) is raised 0.8 m, the
    // wall over the old opening is cut back to the lintel and closed above it again, and a plank leaf (the wall's own
    // texture) hangs between the posts. A step outside, the floor stands 0.52 m over the stones.
    const float MossRaise = 0.8f;
    static void MossHutDoor(Frame f, Spec s)
    {
        if (f.g.Find("R6Door") != null) { log.Add(f.g.name + ": doorway already raised"); return; }
        Unpack(f.inst);
        var mf = f.g.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(m => m.name.StartsWith(s.doorMesh) && !Skip(m.transform, f.g));
        if (mf == null || mf.sharedMesh == null) { log.Add(f.g.name + ": WARNING hut mesh not found"); return; }
        var src = mf.sharedMesh; var mr = mf.GetComponent<MeshRenderer>(); var mc = mf.GetComponent<MeshCollider>();
        var toInst = f.inst.worldToLocalMatrix * mf.transform.localToWorldMatrix; var fromInst = toInst.inverse;
        var vs = src.vertices.ToList(); var ns = src.normals.ToList(); var ts = src.tangents.ToList();
        var uv0 = new List<Vector2>(); src.GetUVs(0, uv0); var uv1 = new List<Vector2>(); src.GetUVs(1, uv1); var cs = src.colors.ToList();
        bool hasN = ns.Count == vs.Count, hasT = ts.Count == vs.Count, hasUV0 = uv0.Count == vs.Count, hasUV1 = uv1.Count == vs.Count, hasC = cs.Count == vs.Count;
        var B = vs.Select(v => f.B(toInst.MultiplyPoint3x4(v))).ToList();
        bool InBox(Vector3 b, float x0, float x1, float y0, float y1, float z0, float z1) => b.x >= x0 && b.x <= x1 && b.y >= y0 && b.y <= y1 && b.z >= z0 && b.z <= z1;
        bool Trim(Vector3 b) => InBox(b, -0.79f, -0.61f, -1.49f, -1.31f, 0.48f, 1.63f) || InBox(b, -0.09f, 0.09f, -1.49f, -1.31f, 0.48f, 1.63f) || InBox(b, -0.81f, 0.11f, -1.49f, -1.31f, 1.52f, 1.70f);
        bool Plane(Vector3 b, float y) => Mathf.Abs(b.y - y) < 0.006f;
        bool OverDoor(Vector3 b) => b.x >= -0.71f && b.x <= 0.01f && b.z >= 1.55f && (Plane(b, -1.44f) || Plane(b, -1.36f));

        int sub = 0; var subs = new List<List<int>>();
        for (int sm = 0; sm < src.subMeshCount; sm++) subs.Add(src.GetTriangles(sm).ToList());
        // trim triangles: their vertices (not shared with anything else) above 1.2 m go up
        var trimV = new HashSet<int>(); var otherV = new HashSet<int>();
        var removed = new List<int>(); int removedTris = 0;
        for (int sm = 0; sm < subs.Count; sm++)
        {
            var keep = new List<int>();
            var tr = subs[sm];
            for (int i = 0; i < tr.Count; i += 3)
            {
                int a = tr[i], b = tr[i + 1], c = tr[i + 2];
                if (OverDoor(B[a]) && OverDoor(B[b]) && OverDoor(B[c])) { removed.AddRange(new[] { a, b, c }); removedTris++; sub = sm; continue; }
                if (Trim(B[a]) && Trim(B[b]) && Trim(B[c])) { trimV.Add(a); trimV.Add(b); trimV.Add(c); }
                else { otherV.Add(a); otherV.Add(b); otherV.Add(c); }
                keep.AddRange(new[] { a, b, c });
            }
            subs[sm] = keep;
        }
        if (removedTris == 0 || trimV.Count == 0) { log.Add($"{f.g.name}: WARNING doorway pieces not found ({removedTris} wall triangles, {trimV.Count} frame vertices): left as is"); return; }
        int raised = 0;
        foreach (int i in trimV)
        {
            if (otherV.Contains(i) || B[i].z <= 1.2f) continue;
            var nb = B[i] + new Vector3(0, 0, MossRaise);
            vs[i] = fromInst.MultiplyPoint3x4(f.L(nb)); raised++;
        }
        // close the wall over the raised lintel again: one quad per face of the wall (outside y -1.44, inside y -1.36),
        // its UVs from an affine fit of the removed triangles' UVs over (x, z)
        int added = 0;
        foreach (float py in new[] { -1.44f, -1.36f })
        {
            var on = removed.Distinct().Where(i => Plane(B[i], py)).ToList();
            if (on.Count < 3) continue;
            var fitU = Fit(on.Select(i => new Vector3(B[i].x, B[i].z, hasUV0 ? uv0[i].x : 0)).ToList());
            var fitV = Fit(on.Select(i => new Vector3(B[i].x, B[i].z, hasUV0 ? uv0[i].y : 0)).ToList());
            float topL = on.Where(i => Mathf.Abs(B[i].x + 0.70f) < 0.012f).Select(i => B[i].z).DefaultIfEmpty(2.41f).Max();
            float topR = on.Where(i => Mathf.Abs(B[i].x) < 0.012f).Select(i => B[i].z).DefaultIfEmpty(2.61f).Max();
            float z0 = 1.53f + MossRaise;
            var corners = new[] { new Vector3(-0.70f, py, z0), new Vector3(0f, py, z0), new Vector3(0f, py, topR), new Vector3(-0.70f, py, topL) };
            int like = on[0];
            int b0 = vs.Count;
            foreach (var c in corners)
            {
                vs.Add(fromInst.MultiplyPoint3x4(f.L(c)));
                if (hasN) ns.Add(ns[like]); if (hasT) ts.Add(ts[like]); if (hasUV1) uv1.Add(uv1[like]); if (hasC) cs.Add(cs[like]);
                if (hasUV0) uv0.Add(new Vector2(fitU.x * c.x + fitU.y * c.z + fitU.z, fitV.x * c.x + fitV.y * c.z + fitV.z));
            }
            var n0 = hasN ? ns[like] : Vector3.Cross(vs[b0 + 1] - vs[b0], vs[b0 + 2] - vs[b0]);
            var tn = Vector3.Cross(vs[b0 + 1] - vs[b0], vs[b0 + 2] - vs[b0]);
            if (Vector3.Dot(tn, n0) >= 0) subs[sub].AddRange(new[] { b0, b0 + 1, b0 + 2, b0, b0 + 2, b0 + 3 });
            else subs[sub].AddRange(new[] { b0, b0 + 2, b0 + 1, b0, b0 + 3, b0 + 2 });
            added++;
        }
        var body = Object.Instantiate(src); body.name = src.name + "_r6";
        body.subMeshCount = subs.Count;
        body.SetVertices(vs); if (hasN) body.SetNormals(ns); if (hasT) body.SetTangents(ts);
        if (hasUV0) body.SetUVs(0, uv0); if (hasUV1) body.SetUVs(1, uv1); if (hasC) body.SetColors(cs);
        for (int sm = 0; sm < subs.Count; sm++) body.SetTriangles(subs[sm], sm);
        body.RecalculateBounds();
        body = SaveMesh(body, GenDir + "r6_" + f.g.name + "_body.asset");
        mf.sharedMesh = body; if (mc != null) mc.sharedMesh = body;

        // the leaf: planks between the posts (their inner faces at x -0.63 and -0.07), the wall's texture on it
        var pivot = NewPivot(f, s);
        var outsideOn = removed.Distinct().Where(i => Plane(B[i], -1.44f)).ToList();
        var srcUV = src.uv; bool leafUV = outsideOn.Count >= 3 && srcUV.Length == src.vertexCount;
        var fu = leafUV ? Fit(outsideOn.Select(i => new Vector3(B[i].x, B[i].z, srcUV[i].x)).ToList()) : Vector3.zero;
        var fv = leafUV ? Fit(outsideOn.Select(i => new Vector3(B[i].x, B[i].z, srcUV[i].y)).ToList()) : Vector3.zero;
        float x0 = -0.62f, x1 = -0.08f, zb = s.floorZ + 0.015f, zt = 1.53f + MossRaise - 0.01f, y0 = -1.42f, y1 = -1.38f;
        var toPivot = pivot.transform.worldToLocalMatrix;
        Vector3 P(float x, float y, float z) => toPivot.MultiplyPoint3x4(f.W(x, y, z));
        Vector2 U(float x, float z) => new Vector2(fu.x * x + fu.y * z + fu.z, fv.x * x + fv.y * z + fv.z);
        var lv = new List<Vector3>(); var luv = new List<Vector2>(); var lt = new List<int>();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, Vector3 outward)
        {
            int k = lv.Count; lv.AddRange(new[] { a, b, c, d }); luv.AddRange(new[] { ua, ub, uc, ud });
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) >= 0) lt.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
            else lt.AddRange(new[] { k, k + 2, k + 1, k, k + 3, k + 2 });
        }
        var c000 = P(x0, y0, zb); var c100 = P(x1, y0, zb); var c110 = P(x1, y1, zb); var c010 = P(x0, y1, zb);
        var c001 = P(x0, y0, zt); var c101 = P(x1, y0, zt); var c111 = P(x1, y1, zt); var c011 = P(x0, y1, zt);
        var ctr = (c000 + c111) / 2;
        Vector3 O(params Vector3[] q) => (q.Aggregate(Vector3.zero, (acc, v) => acc + v) / q.Length) - ctr;
        Quad(c000, c100, c101, c001, U(x0, zb), U(x1, zb), U(x1, zt), U(x0, zt), O(c000, c100, c101, c001));     // outside
        Quad(c010, c110, c111, c011, U(x0, zb), U(x1, zb), U(x1, zt), U(x0, zt), O(c010, c110, c111, c011));     // inside
        Quad(c000, c010, c011, c001, U(x0, zb), U(x0 + 0.04f, zb), U(x0 + 0.04f, zt), U(x0, zt), O(c000, c010, c011, c001));
        Quad(c100, c110, c111, c101, U(x1, zb), U(x1 - 0.04f, zb), U(x1 - 0.04f, zt), U(x1, zt), O(c100, c110, c111, c101));
        Quad(c001, c101, c111, c011, U(x0, zt), U(x1, zt), U(x1, zt - 0.04f), U(x0, zt - 0.04f), O(c001, c101, c111, c011));
        Quad(c000, c100, c110, c010, U(x0, zb), U(x1, zb), U(x1, zb + 0.04f), U(x0, zb + 0.04f), O(c000, c100, c110, c010));
        var leafMesh = new Mesh { name = "r6_" + f.g.name + "_door" };
        leafMesh.SetVertices(lv); leafMesh.SetUVs(0, luv); leafMesh.SetTriangles(lt, 0);
        leafMesh.RecalculateNormals(); leafMesh.RecalculateBounds(); leafMesh.RecalculateTangents();
        leafMesh = SaveMesh(leafMesh, GenDir + "r6_" + f.g.name + "_door.asset");
        var leaf = new GameObject("leaf"); leaf.transform.SetParent(pivot.transform, false); leaf.layer = pivot.layer;
        leaf.AddComponent<MeshFilter>().sharedMesh = leafMesh;
        var lr = leaf.AddComponent<MeshRenderer>(); lr.sharedMaterial = mr != null ? mr.sharedMaterials[Mathf.Min(sub, mr.sharedMaterials.Length - 1)] : null;
        FinishDoor(f, s, pivot, $"opening raised {MossRaise} m ({raised} frame vertices up, {removedTris} wall triangles out, {added} wall pieces in), plank leaf");
        Step(f, s, new Vector2(-0.35f, -1.68f), 0.9f);
    }

    // least squares w = a x + b y + c over (x, y, w) samples
    static Vector3 Fit(List<Vector3> p)
    {
        double sxx = 0, sxy = 0, sx = 0, syy = 0, sy = 0, n = p.Count, sxw = 0, syw = 0, sw = 0;
        foreach (var q in p) { sxx += q.x * q.x; sxy += q.x * q.y; sx += q.x; syy += q.y * q.y; sy += q.y; sxw += q.x * q.z; syw += q.y * q.z; sw += q.z; }
        var m = new double[3, 4] { { sxx, sxy, sx, sxw }, { sxy, syy, sy, syw }, { sx, sy, n, sw } };
        for (int c = 0; c < 3; c++)
        {
            int piv = c; for (int r = c + 1; r < 3; r++) if (System.Math.Abs(m[r, c]) > System.Math.Abs(m[piv, c])) piv = r;
            if (System.Math.Abs(m[piv, c]) < 1e-12) return new Vector3(0, 0, (float)(sw / System.Math.Max(1, n)));
            for (int k = 0; k < 4; k++) { var t = m[c, k]; m[c, k] = m[piv, k]; m[piv, k] = t; }
            for (int r = 0; r < 3; r++) if (r != c) { var fct = m[r, c] / m[c, c]; for (int k = 0; k < 4; k++) m[r, k] -= fct * m[c, k]; }
        }
        return new Vector3((float)(m[0, 3] / m[0, 0]), (float)(m[1, 3] / m[1, 1]), (float)(m[2, 3] / m[2, 2]));
    }

    static Mesh SaveMesh(Mesh m, string path)
    {
        EnsureFolder(System.IO.Path.GetDirectoryName(path).Replace('\\', '/'));
        var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (old != null) { EditorUtility.CopySerialized(m, old); old.name = System.IO.Path.GetFileNameWithoutExtension(path); EditorUtility.SetDirty(old); Object.DestroyImmediate(m); return old; }
        m.name = System.IO.Path.GetFileNameWithoutExtension(path);
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        var parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }

    // ---- floors -------------------------------------------------------------------------------------------------------
    static float GroundAt(Vector3 w)
    {
        var t = Terrain.activeTerrain; if (t == null) t = Object.FindObjectOfType<Terrain>();
        return t != null ? t.SampleHeight(w) + t.transform.position.y : w.y;
    }

    // a plank deck over the model's whole inside, its top 3 cm over the highest ground under it (never under the model's base)
    static float Deck(Frame f, Spec s)
    {
        float hi = f.W(0, 0, 0).y + 0.01f;
        for (float x = s.deckMin.x; x <= s.deckMax.x + 1e-3f; x += 0.2f)
            for (float y = s.deckMin.y; y <= s.deckMax.y + 1e-3f; y += 0.2f)
                hi = Mathf.Max(hi, GroundAt(f.W(x, y, 0)));
        float top = hi + 0.03f, rise = top - f.W(0, 0, 0).y;
        var corners = new[] { f.W(s.deckMin.x, s.deckMin.y, 0), f.W(s.deckMax.x, s.deckMin.y, 0), f.W(s.deckMax.x, s.deckMax.y, 0), f.W(s.deckMin.x, s.deckMax.y, 0) }
            .Select(c => f.g.InverseTransformPoint(c)).ToArray();
        float lx0 = corners.Min(c => c.x), lx1 = corners.Max(c => c.x), lz0 = corners.Min(c => c.z), lz1 = corners.Max(c => c.z);
        float ly1 = top - f.g.position.y;   // the building root is turned about y only, at scale 1
        var go = BoxObject("R6Deck", f.g, new Vector3((lx0 + lx1) / 2, ly1 - 0.05f, (lz0 + lz1) / 2), new Vector3(lx1 - lx0, 0.1f, lz1 - lz0), "r6_" + f.g.name + "_deck");
        log.Add($"{f.g.name}: plank deck {lx1 - lx0:F2} x {lz1 - lz0:F2} m, top {rise:F2} m over the model's base");
        return top;
    }

    // a step outside a door whose floor stands well over the ground there
    static void Step(Frame f, Spec s, Vector2 at, float width)
    {
        var old = f.g.Find("R6Step"); if (old != null) Object.DestroyImmediate(old.gameObject);
        var w = f.W(at, 0); float gy = GroundAt(w), floor = f.W(at, s.floorZ).y, rise = floor - gy;
        if (rise < 0.15f) { log.Add($"{f.g.name}: floor {rise:F2} m over the ground at the door, no step"); return; }
        // one step for a rise up to 0.3 m, two above: each riser rise / (n + 1), treads 0.32 m, the upper one by the door
        int n = rise > 0.3f ? 2 : 1;
        var steps = new GameObject("R6Step").transform; steps.SetParent(f.g, false); steps.position = w;
        var outw = f.Dir(s.outDir); float bottom = gy - 0.25f;
        for (int k = 0; k < n; k++)
        {
            float top = gy + rise * (n - k) / (n + 1f);
            var c = w + outw * (0.32f * k) ; c.y = (top + bottom) / 2;
            var box = BoxObject("step" + k, steps, Vector3.zero, new Vector3(width, top - bottom, 0.34f), "r6_" + f.g.name + "_step" + k);
            box.transform.position = c; box.transform.rotation = Quaternion.LookRotation(outw, Vector3.up);
        }
        log.Add($"{f.g.name}: {n} step(s) at the door (floor {rise:F2} m over the ground)");
    }

    // a box in g's local axes with world-scaled plank UVs (one tile per 1.67 m), plank material, solid
    static GameObject BoxObject(string name, Transform parent, Vector3 localCentre, Vector3 size, string meshName)
    {
        var go = new GameObject(name); go.transform.SetParent(parent, false); go.transform.localPosition = localCentre; go.layer = 0;
        var mesh = SaveMesh(BoxMesh(size, 0.6f), GenDir + meshName + ".asset");
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = FurnMat("floor"); r.shadowCastingMode = ShadowCastingMode.On;
        var bc = go.AddComponent<BoxCollider>(); bc.size = size;
        GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ContributeGI);
        return go;
    }

    static Mesh BoxMesh(Vector3 size, float uvPerM)
    {
        var h = size / 2; var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
        void F(Vector3 c, Vector3 a, Vector3 b, float la, float lb)   // centre, half axes; la, lb lengths for UVs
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

    // ---- furniture ----------------------------------------------------------------------------------------------------
    // expected size (w x h x d as modelled) to catch an import at the wrong unit scale
    static readonly Dictionary<string, Vector3> Sizes = new Dictionary<string, Vector3> {
        { "bed", new Vector3(1.973f, 1.127f, 0.855f) }, { "table", new Vector3(1.8f, 0.549f, 0.657f) }, { "chair", new Vector3(0.639f, 1.264f, 0.662f) },
        { "bookshelf", new Vector3(1.374f, 2.063f, 0.581f) }, { "stove", new Vector3(0.593f, 0.856f, 0.593f) },
        { "flashlight", new Vector3(0.0997f, 0.0548f, 0.2275f) }, { "mug", new Vector3(0.13f, 0.105f, 0.091f) } };

    static string ModelPath(string key) => (key == "flashlight" || key == "mug" ? ShackDir + "Models/" : FurnDir) + key + "/" + key + ".fbx";

    static Mesh ModelMesh(string key, out float unit)
    {
        unit = 1f;
        string path = ModelPath(key);
        var mi = AssetImporter.GetAtPath(path) as ModelImporter;
        if (mi != null && (mi.materialImportMode != ModelImporterMaterialImportMode.None || mi.importAnimation || mi.animationType != ModelImporterAnimationType.None))
        { mi.materialImportMode = ModelImporterMaterialImportMode.None; mi.importAnimation = false; mi.animationType = ModelImporterAnimationType.None; mi.SaveAndReimport(); }
        var mesh = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().FirstOrDefault();
        if (mesh == null) { log.Add("WARNING model missing: " + path); return null; }
        if (Sizes.TryGetValue(key, out var want))
        {
            float got = Mathf.Max(mesh.bounds.size.x, mesh.bounds.size.y, mesh.bounds.size.z), exp = Mathf.Max(want.x, want.y, want.z);
            if (got > 0 && Mathf.Abs(got / exp - 1f) > 0.2f) { unit = exp / got; log.Add($"{key}: imported {got:F3} m, expected {exp:F3}: scaled x{unit:G3}"); }
        }
        return mesh;
    }

    static readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();
    static void Tex(string path, bool normal, bool linear, int max)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter; if (ti == null) return;
        bool ch = false;
        if (normal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ch = true; }
        if (linear && ti.sRGBTexture) { ti.sRGBTexture = false; ch = true; }
        if (!ti.streamingMipmaps) { ti.streamingMipmaps = true; ch = true; }
        if (ti.maxTextureSize != max || !ti.crunchedCompression) { ti.maxTextureSize = max; ti.crunchedCompression = true; ti.compressionQuality = 50; ti.textureCompression = TextureImporterCompression.Compressed; ch = true; }
        if (ch) ti.SaveAndReimport();
    }

    // a Prop Fade (Light Volumes aware Standard) material from the prop's albedo / normal / ms (R metal, G occlusion, A smoothness)
    static Material FurnMat(string key)
    {
        if (mats.TryGetValue(key, out var have) && have != null) return have;
        string dir = (key == "flashlight" || key == "mug" ? ShackDir + "Models/" : FurnDir) + key + "/";
        string path = dir + key + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        var sh = Shader.Find(FadeShader); if (sh == null) { sh = Shader.Find("Standard"); log.Add("WARNING shader " + FadeShader + " not found"); }
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh; m.enableInstancing = true; m.color = Color.white;
        int max = key == "flashlight" || key == "mug" ? 512 : 1024;
        string a = dir + key + "_albedo.jpg", n = dir + key + "_normal.jpg", ms = dir + key + "_ms.png";
        if (AssetDatabase.LoadAssetAtPath<Texture2D>(a) != null)
        {
            Tex(a, false, false, max); Tex(n, true, true, max); Tex(ms, false, true, max);
            m.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(a);
            m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(n)); m.EnableKeyword("_NORMALMAP");
            var mst = AssetDatabase.LoadAssetAtPath<Texture2D>(ms);
            m.SetTexture("_MetallicGlossMap", mst); m.EnableKeyword("_METALLICGLOSSMAP"); m.SetFloat("_GlossMapScale", 1f);
            m.SetTexture("_OcclusionMap", mst); m.SetFloat("_OcclusionStrength", 1f); m.EnableKeyword("_PROPFADE_OCCLUSION");
        }
        else if (key == "mug")
        {   // blue enamel camp mug: no texture
            m.mainTexture = null; m.color = new Color(0.12f, 0.25f, 0.43f); m.SetFloat("_Glossiness", 0.78f); m.SetFloat("_Metallic", 0f);
            m.DisableKeyword("_NORMALMAP"); m.DisableKeyword("_METALLICGLOSSMAP"); m.DisableKeyword("_PROPFADE_OCCLUSION");
        }
        if (key == "floor") m.mainTextureScale = Vector2.one;
        EditorUtility.SetDirty(m);
        mats[key] = m;
        return m;
    }

    // places one piece: 0 = dropped (no room), 1 = as specced, 2 = nudged off something
    static int Place(Frame f, Spec s, Transform root, Item it, float floorGuess, List<string> notes)
    {
        if (it.key == "logs") return Logs(f, s, root, it, floorGuess, notes) ? 1 : 0;
        var mesh = ModelMesh(it.key, out float unit); if (mesh == null) return 0;
        var go = new GameObject(it.key); go.transform.SetParent(root, false); go.layer = 0;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>(); var mat = FurnMat(it.key);
        r.sharedMaterials = Enumerable.Repeat(mat, Mathf.Max(1, mesh.subMeshCount)).ToArray(); r.shadowCastingMode = ShadowCastingMode.On;
        go.transform.localScale = it.scale * unit;
        var fwd = f.Dir(it.fx, it.fy);
        go.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
        var at = f.W(it.x, it.y, 0);
        float y = FloorAt(at, floorGuess, f.g);
        go.transform.position = new Vector3(at.x, y - mesh.bounds.min.y * go.transform.localScale.y + 0.003f, at.z);
        var bc = go.AddComponent<BoxCollider>(); bc.center = mesh.bounds.center; bc.size = mesh.bounds.size;
        bc.enabled = false;   // not while it checks itself against the room
        var toCentre = f.W(s.centre, 0) - at; toCentre.y = 0; toCentre = toCentre.sqrMagnitude > 1e-4f ? toCentre.normalized : -fwd;
        int res = FitIn(go, mesh, toCentre, f.g, out string clip);
        if (res == 0) { notes.Add($"{it.key} at ({it.x:F2},{it.y:F2}) clips {clip}"); Object.DestroyImmediate(go); return 0; }
        bc.enabled = true;
        GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);
        var lod = go.AddComponent<LODGroup>(); lod.SetLODs(new[] { new LOD(0.012f, new Renderer[] { r }) }); lod.fadeMode = LODFadeMode.CrossFade; lod.animateCrossFading = true;
        return res;
    }

    // the floor under a point: the highest surface within 15 cm over / 40 cm under the expected floor (not the furniture)
    static float FloorAt(Vector3 at, float guess, Transform g)
    {
        var hits = Physics.RaycastAll(new Vector3(at.x, guess + 0.6f, at.z), Vector3.down, 1.6f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore);
        float best = float.NegativeInfinity;
        foreach (var h in hits)
        {
            if (UnderFurnishings(h.collider.transform)) continue;
            if (h.point.y > guess + 0.15f || h.point.y < guess - 0.4f) continue;
            best = Mathf.Max(best, h.point.y);
        }
        return float.IsNegativeInfinity(best) ? guess : best;
    }

    static bool UnderFurnishings(Transform t)
    {
        for (var p = t; p != null; p = p.parent) if (p.name == "R6Furnishings") return true;
        return false;
    }

    // nothing of the room (walls, the door, other pieces) inside the piece's box, bottom 5 cm and a 1.5 cm skin left out;
    // when something is, it slides toward the room's middle (4 cm steps up to 36 cm), then sideways; 0 if it can't
    static int FitIn(GameObject go, Mesh mesh, Vector3 toCentre, Transform g, out string clip)
    {
        var t = go.transform; var start = t.position;
        Vector3 side = Vector3.Cross(Vector3.up, toCentre);
        var tries = new List<Vector3> { Vector3.zero };
        for (int k = 1; k <= 9; k++) tries.Add(toCentre * 0.04f * k);
        for (int k = 1; k <= 5; k++) { tries.Add(side * 0.05f * k); tries.Add(-side * 0.05f * k); tries.Add((toCentre + side) * 0.04f * k); tries.Add((toCentre - side) * 0.04f * k); }
        clip = "";
        for (int i = 0; i < tries.Count; i++)
        {
            t.position = start + tries[i];
            Physics.SyncTransforms();
            var hits = Overlaps(go, mesh, g);
            if (hits.Count == 0) return i == 0 ? 1 : 2;
            if (i == 0) clip = string.Join(", ", hits.Select(h => h.name).Distinct().Take(4));
        }
        t.position = start;
        return 0;
    }

    static List<Collider> Overlaps(GameObject go, Mesh mesh, Transform g)
    {
        var t = go.transform; var sc = t.lossyScale;
        var b = mesh.bounds;
        var half = Vector3.Scale(b.extents, sc) - new Vector3(0.015f, 0.025f, 0.015f);
        var centreLocal = b.center + new Vector3(0, 0.025f / Mathf.Max(sc.y, 1e-3f), 0);
        var c = t.TransformPoint(centreLocal);
        half = Vector3.Max(half, Vector3.one * 0.01f);
        var res = new List<Collider>();
        foreach (var col in Physics.OverlapBox(c, half, t.rotation, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore))
        {
            if (col is TerrainCollider) continue;
            if (col.transform.IsChildOf(t)) continue;
            if (col.gameObject.layer == 23) continue;        // foliage (rocks, stumps) left in the floor cells: not the room
            if (col.name == "R6Deck") continue;
            res.Add(col);
        }
        return res;
    }

    // 2-3 split logs on their sides: two halves side by side, a quarter on top (static copies of the camp's firewood meshes)
    static bool Logs(Frame f, Spec s, Transform root, Item it, float floorGuess, List<string> notes)
    {
        var fw = Root("Woodcutting");
        Transform Piece(string n) => fw == null ? null : fw.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == n);
        var src = new[] { Piece("log_half_a"), Piece("log_half_b"), Piece("log_quarter_0") }.Where(x => x != null).ToArray();
        if (src.Length < 2) { notes.Add("no firewood meshes found (Woodcutting/Firewood): no logs"); return false; }
        var stack = new GameObject("logs"); stack.transform.SetParent(root, false); stack.layer = 0;
        var along = f.Dir(it.fx, it.fy); var across = Vector3.Cross(Vector3.up, along);
        var at = f.W(it.x, it.y, 0); float y = FloorAt(at, floorGuess, f.g);
        stack.transform.SetPositionAndRotation(new Vector3(at.x, y, at.z), Quaternion.LookRotation(along, Vector3.up));
        float xCursor = 0; var placed = new List<(Transform t, Bounds b)>();
        for (int i = 0; i < src.Length && i < 3; i++)
        {
            var smf = src[i].GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(); var smr = smf != null ? smf.GetComponent<MeshRenderer>() : null;
            if (smf == null || smf.sharedMesh == null) continue;
            var mb = smf.sharedMesh.bounds; var sc = smf.transform.lossyScale;
            var size = Vector3.Scale(mb.size, sc);
            // lie it down: its long axis along the stack (local z), split face down (the thin axis up)
            int longAx = size.x >= size.y && size.x >= size.z ? 0 : (size.y >= size.z ? 1 : 2);
            Quaternion lie = longAx == 0 ? Quaternion.Euler(0, 90, 0) : longAx == 1 ? Quaternion.Euler(90, 0, 0) : Quaternion.identity;
            var p = new GameObject("log" + i); p.transform.SetParent(stack.transform, false); p.layer = 0;
            p.AddComponent<MeshFilter>().sharedMesh = smf.sharedMesh;
            var pr = p.AddComponent<MeshRenderer>(); pr.sharedMaterials = smr != null ? smr.sharedMaterials : new Material[0];
            p.transform.localRotation = lie; p.transform.localScale = sc;
            // its local box after the turn
            var corners = Enumerable.Range(0, 8).Select(k => p.transform.localRotation * Vector3.Scale(new Vector3((k & 1) == 0 ? mb.min.x : mb.max.x, (k & 2) == 0 ? mb.min.y : mb.max.y, (k & 4) == 0 ? mb.min.z : mb.max.z), sc)).ToList();
            var lb = new Bounds(corners[0], Vector3.zero); foreach (var c in corners) lb.Encapsulate(c);
            Vector3 pos;
            if (i < 2) { pos = new Vector3(xCursor - lb.min.x, -lb.min.y + 0.002f, -lb.center.z); xCursor += lb.size.x + 0.01f; }
            else
            {
                float topY = placed.Max(q => q.b.max.y), midX = (placed.Min(q => q.b.min.x) + placed.Max(q => q.b.max.x)) / 2;
                pos = new Vector3(midX - lb.center.x, topY - lb.min.y + 0.002f, -lb.center.z);
            }
            p.transform.localPosition = pos;
            placed.Add((p.transform, new Bounds(lb.center + pos, lb.size)));
        }
        if (placed.Count == 0) { Object.DestroyImmediate(stack); return false; }
        // centre the stack on its spot, one box collider round it
        var all = placed[0].b; foreach (var q in placed) all.Encapsulate(q.b);
        foreach (var q in placed) q.t.localPosition -= new Vector3(all.center.x, 0, all.center.z);
        all.center -= new Vector3(all.center.x, 0, all.center.z);
        var bc = stack.AddComponent<BoxCollider>(); bc.center = all.center; bc.size = all.size;
        bc.enabled = false;
        var fake = new Mesh(); fake.bounds = all;
        var toCentre = f.W(s.centre, 0) - at; toCentre.y = 0; toCentre = toCentre.sqrMagnitude > 1e-4f ? toCentre.normalized : -along;
        int res = FitIn(stack, fake, toCentre, f.g, out string clip);
        Object.DestroyImmediate(fake);
        if (res == 0) { notes.Add($"logs clip {clip}"); Object.DestroyImmediate(stack); return false; }
        bc.enabled = true;
        foreach (var tr in stack.GetComponentsInChildren<Transform>()) GameObjectUtility.SetStaticEditorFlags(tr.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);
        return true;
    }

    // walkable inside: capsule probes on a 0.3 m grid over the room (what blocks besides the furniture); head room
    static void Checks(Frame f, Spec s, float floorY)
    {
        Physics.SyncTransforms();
        var c = f.W(s.centre, 0); c.y = floorY + 0.05f;
        string head = Physics.Raycast(c, Vector3.up, out var hit, 8f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore) ? $"{hit.distance:F2} m to {hit.collider.name}" : "no ceiling hit (single-sided roof)";
        // doorway: a 0.25 m capsule from 0.3 m outside the door to 0.6 m inside, at its middle
        var mid = (s.hinge + s.latch) / 2; string door = "";
        if (s.door != DoorKind.None)
        {
            var o = f.Dir(s.outDir);
            float fy = s.deck ? floorY : f.W(mid, s.floorZ).y;
            var pIn = f.W(mid, 0) - o * 0.6f; var pOut = f.W(mid, 0) + o * 0.5f;
            pIn.y = pOut.y = fy;
            var piv = f.g.Find("R6Door");
            var blockers = new List<string>();
            foreach (var p in new[] { pIn, Vector3.Lerp(pIn, pOut, 0.5f), pOut })
                foreach (var col in Physics.OverlapCapsule(p + Vector3.up * 0.45f, p + Vector3.up * 1.45f, 0.22f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore))
                {
                    if (col is TerrainCollider || col.gameObject.layer == 23) continue;
                    if (piv != null && col.transform.IsChildOf(piv)) continue;   // the leaf itself (shut in the editor)
                    if (col.name == "R6Deck" || col.name == "R6Step") continue;
                    blockers.Add(col.name);
                }
            door = blockers.Count == 0 ? "; doorway clear (0.22 m capsule, 0.45-1.67 m)" : "; doorway TOUCHES " + string.Join(", ", blockers.Distinct().Take(4));
        }
        // standing room: a 0.22 m capsule at the middle and 0.6 m round it, what it touches besides the furniture
        var inside = new List<string>(); int free = 0;
        foreach (var d in new[] { Vector2.zero, new Vector2(0.6f, 0), new Vector2(-0.6f, 0), new Vector2(0, 0.6f), new Vector2(0, -0.6f) })
        {
            var p = f.W(s.centre + d, 0); p.y = floorY;
            var hits = Physics.OverlapCapsule(p + Vector3.up * 0.45f, p + Vector3.up * 1.45f, 0.22f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore)
                .Where(col => !(col is TerrainCollider) && col.gameObject.layer != 23 && !UnderFurnishings(col.transform) && col.name != "R6Deck").Select(col => col.name).ToList();
            if (hits.Count == 0) free++; else inside.AddRange(hits);
        }
        log.Add($"{f.g.name}: head room {head}{door}; {free}/5 standing spots free{(inside.Count > 0 ? " (blocked by " + string.Join(", ", inside.Distinct().Take(4)) + ")" : "")}");
    }

    // ================================================================================================================
    // the supply shack (the woodshed by camp)
    // ================================================================================================================
    static bool Shack(Transform kit)
    {
        var shed = kit.Find("Woodshed");
        if (shed == null || shackFrame == null) { log.Add("shack: the woodshed was not set up, no shack"); return false; }
        var f = shackFrame;
        var supply = shed.Find("Supply"); if (supply == null) { supply = new GameObject("Supply").transform; supply.SetParent(shed, false); }
        var lights = Root("LightsKit"); var bagsKit = Root("BagsKit");
        var master = Object.FindObjectOfType<CampLights>(true);

        // ---- pools --------------------------------------------------------------------------------------------------
        var pools = new List<VRCObjectPool>(); var labels = new List<string>();
        var hPool = lights != null ? lights.transform.Find("HurricaneLanterns")?.GetComponent<VRCObjectPool>() : null;
        var wPool = lights != null ? lights.transform.Find("WoodenLanterns")?.GetComponent<VRCObjectPool>() : null;
        int hNew = TopUp(hPool, "HurricaneLantern", HurricaneN, 0.3f, master);
        int wNew = TopUp(wPool, "WoodenLantern", WoodenN, 0.3f, master);
        var tPool = ItemPool(supply, "Flashlights", "Flashlight", TorchN, MakeFlashlight, out int tNew);
        var mPool = ItemPool(supply, "Mugs", "Mug", MugN, MakeMug, out int mNew);
        pools.Add(hPool); labels.Add("Hurricane lantern");
        pools.Add(wPool); labels.Add("Wooden lantern");
        pools.Add(tPool); labels.Add("Flashlight");
        pools.Add(mPool); labels.Add("Camp mug");
        int bagNew = 0, bagMoved = 0;
        for (int i = 0; i < BagColours.Length; i++)
        {
            var bp = BagPool(bagsKit, BagColours[i], ref bagNew, ref bagMoved);
            pools.Add(bp); labels.Add(char.ToUpper(BagColours[i][0]) + BagColours[i].Substring(1) + " sleeping bag");
        }
        log.Add($"shack pools: hurricane {Count(hPool)} (+{hNew}), wooden {Count(wPool)} (+{wNew}), flashlights {Count(tPool)} (+{tNew}), mugs {Count(mPool)} (+{mNew}), bags {BagColours.Length} x {BagsPerColour} ({bagMoved} moved from the old pool, +{bagNew})");

        // ---- spots: on the counter (the shed's table) and on the floor for the bags ----------------------------------
        var oldSpots = supply.Find("Spots"); if (oldSpots != null) Object.DestroyImmediate(oldSpots.gameObject);
        var spotsRoot = new GameObject("Spots").transform; spotsRoot.SetParent(supply, false);
        var counter = shed.Find("R6Furnishings/table");
        var spots = new Transform[pools.Count]; var spread = new Vector3[pools.Count];
        float topY = shackFloor + 0.75f;
        Vector3 cPos = f.W(-1.03f, 0.25f, 0); Quaternion cRot = Quaternion.LookRotation(f.Dir(1, 0));
        if (counter != null)
        {
            var cm = counter.GetComponent<MeshFilter>().sharedMesh;
            topY = counter.TransformPoint(new Vector3(0, cm.bounds.max.y, 0)).y; cPos = counter.position; cRot = counter.rotation;
        }
        else log.Add("shack: WARNING no counter (the table did not fit): items appear on the floor by the left wall");
        float[] along = { 0.47f, 0.17f, -0.13f, -0.43f };
        for (int i = 0; i < 4; i++)
        {
            var sp = new GameObject("spot_" + i).transform; sp.SetParent(spotsRoot, false);
            float lift = pools[i] != null ? Lift(pools[i]) : 0.1f;
            sp.SetPositionAndRotation(cPos + cRot * new Vector3(along[i], 0, 0) + Vector3.up * (topY - cPos.y + lift + 0.015f), cRot);
            spots[i] = sp; spread[i] = new Vector3(0, 0, 0.11f);
        }
        // bags: on the floor along the right-hand wall, long side along it; dropped from a little height onto each other
        var bagRef = pools.Skip(4).FirstOrDefault(p => p != null && p.Pool != null && p.Pool.Length > 0);
        Quaternion bagRot = Quaternion.LookRotation(f.Dir(0, 1));
        if (bagRef != null)
        {
            var bm = bagRef.Pool[0].GetComponentInChildren<MeshFilter>(true);
            if (bm != null && bm.sharedMesh != null && bm.sharedMesh.bounds.size.x > bm.sharedMesh.bounds.size.z) bagRot = Quaternion.LookRotation(f.Dir(1, 0));   // long along its local x: turn that along the wall
        }
        var bagAt = f.W(0.85f, 0.25f, 0); float bagLift = bagRef != null ? Lift(bagRef) : 0.05f;
        for (int i = 4; i < pools.Count; i++)
        {
            var sp = new GameObject("spot_" + i).transform; sp.SetParent(spotsRoot, false);
            sp.SetPositionAndRotation(new Vector3(bagAt.x, shackFloor + bagLift + 0.22f, bagAt.z), bagRot);
            spots[i] = sp; spread[i] = new Vector3(0, 0.08f, 0);
        }

        // ---- the board on the back wall ----------------------------------------------------------------------------
        var spawnerGo = supply.Find("Spawner")?.gameObject;
        if (spawnerGo == null) { spawnerGo = new GameObject("Spawner"); spawnerGo.transform.SetParent(supply, false); }
        spawnerGo.transform.position = f.W(0, 0, 0) + Vector3.up * 1.2f;
        var spawner = spawnerGo.GetComponent<ShackSpawner>(); if (spawner == null) spawner = spawnerGo.AddUdonSharpComponent<ShackSpawner>();
        var counts = Board(f, supply, spawner, labels);
        spawner.pools = pools.ToArray(); spawner.spots = spots; spawner.spread = spread; spawner.counts = counts.ToArray();
        spawner.centre = spawnerGo.transform; spawner.nearDistance = 16f;
        UdonSharpEditorUtility.CopyProxyToUdon(spawner);
        int missing = pools.Count(p => p == null);
        log.Add($"shack: board with {pools.Count} item rows + put everything back, spawner wired{(missing > 0 ? $", WARNING {missing} pools missing" : "")}");

        // ---- registration: Light Volumes (new lights), the ground watch (new pickups) ------------------------------
        Onboard(supply.gameObject); if (lights != null) { if (hPool != null) Onboard(hPool.gameObject); if (wPool != null) Onboard(wPool.gameObject); }
        Ghosts(pools);
        return missing == 0;
    }

    static int Count(VRCObjectPool p) => p != null && p.Pool != null ? p.Pool.Count(x => x != null) : 0;

    // how far the item's lowest point is under its origin (so it lands on the counter rather than in it)
    static float Lift(VRCObjectPool p)
    {
        var g = p.Pool != null ? p.Pool.FirstOrDefault(x => x != null) : null; if (g == null) return 0.05f;
        float lo = 0; bool any = false;
        foreach (var r in g.GetComponentsInChildren<MeshFilter>(true))
        {
            if (r.sharedMesh == null) continue;
            var m = g.transform.worldToLocalMatrix * r.transform.localToWorldMatrix; var b = r.sharedMesh.bounds;
            for (int k = 0; k < 8; k++)
            {
                var c = m.MultiplyPoint3x4(new Vector3((k & 1) == 0 ? b.min.x : b.max.x, (k & 2) == 0 ? b.min.y : b.max.y, (k & 4) == 0 ? b.min.z : b.max.z));
                var y = Vector3.Scale(c, g.transform.lossyScale).y;
                if (!any || y < lo) { lo = y; any = true; }
            }
        }
        return any ? -lo : 0.05f;
    }

    // tops up an existing lantern pool with copies of its first lantern (to `n`), adds them to CampLights' lantern list
    static int TopUp(VRCObjectPool pool, string prefix, int n, float gap, CampLights master)
    {
        if (pool == null) { log.Add("WARNING no pool for " + prefix); return 0; }
        var list = (pool.Pool ?? new GameObject[0]).Where(x => x != null).ToList();
        if (list.Count == 0) { log.Add("WARNING pool " + pool.name + " is empty"); return 0; }
        int added = 0;
        for (int i = 0; list.Count < n && i < 64; i++)
        {
            string nm = prefix + i;
            var have = pool.transform.Find(nm);
            if (have != null) { if (!list.Contains(have.gameObject)) list.Add(have.gameObject); continue; }
            var c = Object.Instantiate(list[0], pool.transform); c.name = nm;
            c.transform.localPosition = new Vector3(i * gap, -50f, 0); c.transform.localRotation = list[0].transform.localRotation;
            // its light gets its own place in the Light Volumes manager's list (Onboard, below): forget the copied one
            foreach (var pl in c.GetComponentsInChildren<PointLightVolumeInstance>(true)) pl.RegistryOrder = int.MaxValue;
            foreach (var b in c.GetComponentsInChildren<UdonSharpBehaviour>(true)) UdonSharpEditorUtility.CopyProxyToUdon(b);
            list.Add(c); added++;
        }
        pool.Pool = list.ToArray(); EditorUtility.SetDirty(pool);
        if (master != null)
        {
            var ls = (master.lanterns ?? new CampLantern[0]).ToList(); int before = ls.Count;
            foreach (var g in list) { var l = g.GetComponent<CampLantern>(); if (l != null && !ls.Contains(l)) ls.Add(l); }
            if (ls.Count != before) { master.lanterns = ls.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(master); EditorUtility.SetDirty(master); }
        }
        return added;
    }

    delegate GameObject Maker(string name, Transform parent);
    static VRCObjectPool ItemPool(Transform supply, string poolName, string prefix, int n, Maker make, out int made)
    {
        made = 0;
        var pt = supply.Find(poolName); if (pt == null) { pt = new GameObject(poolName).transform; pt.SetParent(supply, false); }
        pt.localPosition = Vector3.zero;
        var pool = pt.GetComponent<VRCObjectPool>(); if (pool == null) pool = pt.gameObject.AddComponent<VRCObjectPool>();
        var list = new List<GameObject>();
        for (int i = 0; i < n; i++)
        {
            var t = pt.Find(prefix + i);
            GameObject g = t != null ? t.gameObject : null;
            if (g == null) { g = make(prefix + i, pt); if (g == null) break; made++; }
            g.transform.position = new Vector3(pt.position.x + i * 0.3f, -50f, pt.position.z);   // parked out of sight until spawned
            list.Add(g);
        }
        pool.Pool = list.ToArray(); EditorUtility.SetDirty(pool);
        return pool;
    }

    static GameObject PickupRoot(string name, Transform parent, Mesh mesh, Material[] ms, float mass, string label, out GameObject model, float unit)
    {
        var g = new GameObject(name); g.transform.SetParent(parent, false); g.layer = PickupLayer;
        model = new GameObject("model"); model.transform.SetParent(g.transform, false); model.layer = PickupLayer;
        model.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = model.AddComponent<MeshRenderer>(); r.sharedMaterials = ms; r.shadowCastingMode = ShadowCastingMode.On;
        model.transform.localScale = Vector3.one * unit;
        model.transform.localPosition = -mesh.bounds.center * unit;          // the pickup's origin at the model's middle
        var bc = g.AddComponent<BoxCollider>(); bc.size = mesh.bounds.size * unit; bc.center = Vector3.zero;
        var rb = g.AddComponent<Rigidbody>(); rb.mass = mass; rb.drag = 0.1f; rb.angularDrag = 0.6f; rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        var pk = g.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = label; pk.proximity = Proximity;
        g.AddComponent<VRCObjectSync>();
        return g;
    }

    static GameObject MakeMug(string name, Transform parent)
    {
        var mesh = ModelMesh("mug", out float unit); if (mesh == null) return null;
        var g = PickupRoot(name, parent, mesh, Enumerable.Repeat(FurnMat("mug"), Mathf.Max(1, mesh.subMeshCount)).ToArray(), 0.25f, "Camp mug", out _, unit);
        return g;
    }

    static Material lensOn;
    static GameObject MakeFlashlight(string name, Transform parent)
    {
        var mesh = ModelMesh("flashlight", out float unit); if (mesh == null) return null;
        var body = FurnMat("flashlight");
        // the lens: the smaller submesh; lit = the body material with a warm glow
        int lens = -1;
        if (mesh.subMeshCount > 1) { lens = 0; for (int i = 1; i < mesh.subMeshCount; i++) if (mesh.GetSubMesh(i).indexCount < mesh.GetSubMesh(lens).indexCount) lens = i; }
        if (lensOn == null)
        {
            string p = ShackDir + "Models/flashlight/flashlight_lens_on.mat";
            lensOn = AssetDatabase.LoadAssetAtPath<Material>(p);
            if (lensOn == null) { lensOn = new Material(body); AssetDatabase.CreateAsset(lensOn, p); }
            lensOn.CopyPropertiesFromMaterial(body);
            lensOn.SetColor("_EmissionColor", new Color(1f, 0.93f, 0.8f) * 2.5f); lensOn.EnableKeyword("_EMISSION");
            lensOn.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            EditorUtility.SetDirty(lensOn);
        }
        var ms = Enumerable.Repeat(body, Mathf.Max(1, mesh.subMeshCount)).ToArray();
        var g = PickupRoot(name, parent, mesh, ms, 0.3f, "Flashlight", out var model, unit);
        g.GetComponent<VRCPickup>().UseText = "Switch on / off";
        // which end the lens is: the lens submesh's middle along the torch's long axis
        var mb = mesh.bounds; int ax = mb.size.x >= mb.size.y && mb.size.x >= mb.size.z ? 0 : (mb.size.y >= mb.size.z ? 1 : 2);
        float lensC = mb.center[ax];
        if (lens >= 0) { var sb = mesh.GetSubMesh(lens).bounds; lensC = sb.center[ax]; }
        float sign = lensC >= mb.center[ax] ? 1f : -1f;
        var dir = Vector3.zero; dir[ax] = sign;
        var tip = Vector3.zero; tip[ax] = (sign > 0 ? mb.max[ax] : mb.min[ax]) - mb.center[ax];
        var beam = new GameObject("beam"); beam.transform.SetParent(g.transform, false); beam.layer = PickupLayer;
        beam.transform.localPosition = (tip + dir * 0.01f) * unit; beam.transform.localRotation = Quaternion.LookRotation(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.forward : Vector3.up);
        var pl = UdonSharpUndo.AddComponent<PointLightVolumeInstance>(beam);
        float I = TorchF / (TorchSize * TorchSize);
        pl.LightType = 1; pl.Angle = TorchAngle * 0.5f * Mathf.Deg2Rad; pl.Falloff = TorchFalloff;
        pl.Color = TorchColor; pl.Intensity = I; pl.LightSourceSize = TorchSize; pl.IsDynamic = true;
        pl.ShadingStrength = 1f; pl.Shadows = false; pl.RegistryWeight = 2f;
        var util = typeof(LightVolumeTools).Assembly.GetType("VRCLightVolumes.PointLightVolumeEditorUtility");
        util?.GetMethod("Sync", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?.Invoke(null, new object[] { pl, false, false, false });
        beam.SetActive(false);
        var fl = g.AddUdonSharpComponent<ShackFlashlight>();
        fl.beam = beam; fl.beamLight = pl; fl.intensity = I; fl.body = model.GetComponent<MeshRenderer>();
        fl.lensSlot = lens; fl.lensOn = lensOn; fl.lensOff = body; fl.on = false;
        UdonSharpEditorUtility.CopyProxyToUdon(fl);
        return g;
    }

    // one pool per bag colour under BagsKit: the old pool's bags of that colour move in, copies of the first fill it up
    static VRCObjectPool BagPool(GameObject bagsKit, string colour, ref int made, ref int moved)
    {
        if (bagsKit == null) { log.Add("WARNING no BagsKit"); return null; }
        var pt = bagsKit.transform.Find("Bags_" + colour);
        if (pt == null) { pt = new GameObject("Bags_" + colour).transform; pt.SetParent(bagsKit.transform, false); }
        var pool = pt.GetComponent<VRCObjectPool>(); if (pool == null) pool = pt.gameObject.AddComponent<VRCObjectPool>();
        var list = new List<GameObject>();
        // bags of this colour anywhere under BagsKit (the old SleepingBags pool), by name Bag_<colour>_<k>
        var found = bagsKit.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("Bag_" + colour + "_") && t.GetComponent<VRCPickup>() != null)
            .OrderBy(t => t.name.Length).ThenBy(t => t.name).ToList();
        foreach (var t in found)
        {
            if (list.Count >= BagsPerColour) break;
            if (t.parent != pt) { t.SetParent(pt, true); moved++; }
            list.Add(t.gameObject);
        }
        for (int k = 0; list.Count < BagsPerColour && k < 32; k++)
        {
            string nm = "Bag_" + colour + "_" + k;
            if (list.Any(x => x.name == nm)) continue;
            if (list.Count == 0) { log.Add("WARNING no " + colour + " bag to copy"); break; }
            var c = Object.Instantiate(list[0], pt); c.name = nm;
            foreach (var b in c.GetComponents<UdonSharpBehaviour>()) UdonSharpEditorUtility.CopyProxyToUdon(b);
            list.Add(c); made++;
        }
        for (int i = 0; i < list.Count; i++) { list[i].transform.localPosition = new Vector3(i * 2.5f, -50f, 0); }
        pool.Pool = list.ToArray(); EditorUtility.SetDirty(pool);
        return pool;
    }

    // ---- the board: a flat Unity UI canvas on the back wall (CampUI, the options board's style) --------------------------
    const float BoardW = 1.3f, BoardH = 0.8f, BoardCY = 1.5f;
    static List<Text> Board(Frame f, Transform supply, ShackSpawner spawner, List<string> labels)
    {
        var old = supply.Find("Board"); if (old != null) Object.DestroyImmediate(old.gameObject);
        var board = new GameObject("Board").transform; board.SetParent(supply, false);
        // the back wall's inside face: the nearest of three rays from the room's middle, at board height
        var back = f.Dir(0, 1); float cy = shackFloor + BoardCY; const float bx = -0.25f;
        float best = float.MaxValue;
        foreach (float dx in new[] { -0.4f, 0f, 0.4f })
        {
            var o = f.W(bx + dx, 0, 0); o.y = cy;
            foreach (var h in Physics.RaycastAll(o, back, 3f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore))
                if (h.collider.transform.IsChildOf(f.g) && !Skip(h.collider.transform, f.g)) best = Mathf.Min(best, h.distance);
        }
        var o0 = f.W(bx, 0, 0); o0.y = cy;
        Vector3 face = best < 3f ? o0 + back * (best - 0.035f) : new Vector3(f.W(bx, 1.17f, 0).x, cy, f.W(bx, 1.17f, 0).z) - back * 0.035f;
        board.SetPositionAndRotation(face, Quaternion.LookRotation(back, Vector3.up));   // the canvas is read from its -Z side
        log.Add($"shack: board on the back wall ({(best < 3f ? "wall found by ray" : "wall from the model")}), centre {BoardCY} m over the floor");

        var ui = CampUI.Canvas(board, "UI", BoardW * 1000, BoardH * 1000, true);
        var cv = ui.transform;
        CampUI.Rounded(cv, "bg", 0, 0, 1300, 800, CampUI.Bg, 40);
        var left = CampUI.Rounded(cv, "card_items", 24, 24, 620, 752, CampUI.Card, 28).transform;
        var right = CampUI.Rounded(cv, "card_bags", 668, 24, 608, 752, CampUI.Card, 28).transform;
        var counts = new List<Text>();
        void Bind(Button b, int index)
        {
            var sb = b.gameObject.AddUdonSharpComponent<ShackButton>();
            sb.spawner = spawner; sb.index = index;
            UdonSharpEditorUtility.CopyProxyToUdon(sb);
            var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(sb);
            UnityEventTools.AddStringPersistentListener(b.onClick, ub.SendCustomEvent, "_Click");
        }
        for (int i = 0; i < 4 && i < labels.Count; i++)
        {
            var b = CampUI.RowButton(left, "Item_" + i, 12, 12 + i * 142, 596, 132, CampUI.Row, CampUI.RowHover, CampUI.RowPress, 20);
            CampUI.Label(b.transform, "label", 28, 16, 390, 60, labels[i], 38, CampUI.Ink, true);
            counts.Add(CampUI.Label(b.transform, "count", 28, 76, 390, 40, "", 26, CampUI.Muted, false));
            var go = CampUI.Rounded(b.transform, "go", 432, 34, 140, 64, CampUI.Go, 32).transform;
            CampUI.Label(go, "text", 0, 0, 140, 64, "Take", 28, Color.white, true, TextAnchor.MiddleCenter);
            Bind(b, i);
        }
        CampUI.Rect(left, "divider", 28, 594, 564, 2, CampUI.Divider);
        {
            var b = CampUI.RowButton(left, "ReturnAll", 12, 608, 596, 132, CampUI.Card, CampUI.RowHover, CampUI.RowPress, 20);
            CampUI.Label(b.transform, "label", 28, 16, 390, 60, "Put everything back", 36, CampUI.Ink, true);
            CampUI.Label(b.transform, "sub", 28, 76, 390, 40, "Whatever nobody is holding", 26, CampUI.Muted, false);
            var go = CampUI.Rounded(b.transform, "go", 432, 34, 140, 64, CampUI.Accent, 32).transform;
            CampUI.Label(go, "text", 0, 0, 140, 64, "Return", 28, CampUI.Bg, true, TextAnchor.MiddleCenter);
            Bind(b, -1);
        }
        for (int k = 0; k + 4 < labels.Count && k < 6; k++)
        {
            var b = CampUI.RowButton(right, "Bag_" + k, 12, 12 + k * 122, 584, 114, CampUI.Row, CampUI.RowHover, CampUI.RowPress, 20);
            CampUI.Rounded(b.transform, "swatch", 24, 29, 56, 56, BagDots[k % BagDots.Length], 28);
            CampUI.Label(b.transform, "label", 100, 12, 322, 52, labels[k + 4], 29, CampUI.Ink, true);
            counts.Add(CampUI.Label(b.transform, "count", 100, 64, 322, 38, "", 24, CampUI.Muted, false));
            var go = CampUI.Rounded(b.transform, "go", 432, 25, 136, 64, CampUI.Go, 32).transform;
            CampUI.Label(go, "text", 0, 0, 136, 64, "Take", 28, Color.white, true, TextAnchor.MiddleCenter);
            Bind(b, k + 4);
        }
        return counts;
    }

    // ---- registration ---------------------------------------------------------------------------------------------------
    static void Onboard(GameObject root)
    {
        var setup = typeof(LightVolumeTools).Assembly.GetType("VRCLightVolumes.LightVolumeSceneSetup");
        var onboard = setup?.GetMethod("OnboardHierarchy", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (onboard == null) { log.Add("WARNING Light Volumes onboarding not found: register the new lights with the manager by hand"); return; }
        var args = new object[] { root, null, false };
        onboard.Invoke(null, args);
    }

    // HeldGhost on the new pickups (solid while not held, lifted out of the ground on drop) and on the watch list
    static void Ghosts(List<VRCObjectPool> pools)
    {
        var watchGo = GameObject.Find("PickupGroundWatch");
        var watch = watchGo != null ? watchGo.GetComponent<HeldGhost>() : null;
        if (watch == null) { log.Add("WARNING no PickupGroundWatch: new pickups have no HeldGhost"); return; }
        var all = (watch.all ?? new HeldGhost[0]).Where(x => x != null).ToList(); int before = all.Count, added = 0;
        foreach (var p in pools)
        {
            if (p == null || p.Pool == null) continue;
            foreach (var g in p.Pool)
            {
                if (g == null) continue;
                var solid = g.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger && !(c is MeshCollider mc && !mc.convex)).ToArray();
                var hg = g.GetComponent<HeldGhost>();
                if (hg == null) { hg = g.AddUdonSharpComponent<HeldGhost>(); added++; }
                hg.solid = solid; hg.terrain = watch.terrain; hg.terrainMask = watch.terrainMask; hg.groundMask = watch.groundMask;
                UdonSharpEditorUtility.CopyProxyToUdon(hg);
                if (!all.Contains(hg)) all.Add(hg);
            }
        }
        if (all.Count != before) { watch.all = all.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch); EditorUtility.SetDirty(watch); }
        log.Add($"HeldGhost: {added} added to new pickups, ground watch list {before} -> {all.Count}");
    }

    // ---- the old spawners at camp ---------------------------------------------------------------------------------------
    static void RemoveOldSpawners()
    {
        var n = new List<string>();
        var lights = Root("LightsKit"); var bags = Root("BagsKit");
        var crates = lights != null ? lights.transform.Find("Crates_Camp") : null;
        foreach (var c in Object.FindObjectsOfType<CampLanternCrate>(true)) { n.Add(c.name); Object.DestroyImmediate(c.gameObject); }
        if (crates != null) Object.DestroyImmediate(crates.gameObject);
        foreach (var c in Object.FindObjectsOfType<BagCrate>(true)) { n.Add(c.name); Object.DestroyImmediate(c.gameObject); }
        var oldPool = bags != null ? bags.transform.Find("SleepingBags") : null;
        if (oldPool != null)
        {
            if (oldPool.GetComponentsInChildren<VRCPickup>(true).Length == 0) { Object.DestroyImmediate(oldPool.gameObject); n.Add("SleepingBags (old pool, empty)"); }
            else log.Add("WARNING BagsKit/SleepingBags still holds bags: kept");
        }
        log.Add(n.Count > 0 ? "removed the camp spawners: " + string.Join(", ", n) : "camp spawners already gone");
    }

    // ---- misc ------------------------------------------------------------------------------------------------------------
    static GameObject Root(string name) => EditorSceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(r => r.name == name);

    static void ProgramAssetsCheck()
    {
        foreach (var n in new[] { "ShackSpawner", "ShackButton", "ShackFlashlight" })
            if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(ShackDir + "Scripts/" + n + ".asset") == null)
                log.Add("WARNING no program asset " + ShackDir + "Scripts/" + n + ".asset (make it and compile before this patch)");
    }
}
