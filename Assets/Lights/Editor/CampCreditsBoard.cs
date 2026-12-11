using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

// The credits sign beside the parked shuttle bus (Cor 12-03 #5: "have a sign board near the bus instead with credits"):
// a flat world-space Unity UI canvas (CampUI, the options board's style, no interaction) on two wooden posts, on the
// bus's door (curb) side a few metres behind the service door, turned to face where players step out. Every credit
// of the world: the CC BY 4.0 works (the bus; the buildings and boulder scans from CampBuildings.CREDITS and
// CampBoulders.CREDITS, the same lists their kits use; the sleeping bag), the CC0 sources, the Freesound recordists,
// the footsteps pack, the shaders and the font. Sources: every Assets/**/CREDITS.md (12-03).
// Placed by CampLightsSetup.Place / its save hook when missing, and by CampsiteVRC.ExportLocalTest once every kit is
// in (idempotent: replaces any CreditsBoard). Layout in canvas mm from the top-left, mirrored by Tools~/board_mockup.py.
// The registration kiosk's painted board (Buildings/Tools~/kiosk_board.py) still carries an older credits list.
public static class CampCreditsBoard
{
    public const string Name = "CreditsBoard";
    const float W = 1.8f, H = 1.25f, CY = 1.45f;   // face size and centre height (m)
    const int Foliage = 23, Pickup = 13;

    // ---- the text ---------------------------------------------------------------------------------------------------
    public static readonly string[] Bus = { "\"Transit Bus | One Service Door\" by KurtisC (Blend Swap)" };
    public static readonly string[] Extra = { "\"Sleeping bag\" by Tactical_Gamer", "\"National cooker\" by biwochan (Blend Swap)", "\"Tabasco Sauce\" by Efra_lo (Blend Swap)", "\"Ketchup Bottle\" by genx473 (Blend Swap)", "\"Display Tent\" by Dimension Dazzle (Sketchfab)", "\"Esky Cooler\" by rileylane (Sketchfab)", "\"Dumpster\" by jacobsiepker (Blend Swap)" };   // SleepingBags/CREDITS.md; Display Tent: R9DisplayTent; Cooler/CREDITS.md; Dumpster/CREDITS.md
    public const string CC0 = "Poly Haven, ambientCG, KIRI Engine, Quaternius, KayKit, Kenney, The Base Mesh";
    public const string Recordists = "TRP, Sotiris_Laskaris, Bini_trns, robotjay, CVLTIV8R, AlanCat, nfrae, Raveler1, adharca, zachrau, selsel, foranjeff, "
                                   + "hoshisato, Andy_Gardner, danielmcadams, Bansemer, applauseav, Nox_Sound, kyles, craigsmith";
    public const string Footsteps = "Forest Floor Foley Vol. 1 by Benjamin Kirk";
    public const string Shaders = "Mochie shaders (MIT), RED_SIM GPU Rain and VRCLV Fog, VRC Light Volumes";
    public const string Font = "National Park, Lato and Caveat (SIL Open Font License)";   // National Park: the boards; Lato: the chalkboard; Caveat: the cassette labels (R8Cassettes)
    public const string ByNote = "CC BY 4.0: creativecommons.org/licenses/by/4.0. Changed for this world: cut down, decimated, retextured or recoloured.";

    static readonly Regex Entry = new Regex("^\"(?<t>.+)\" by (?<a>.+?)(, CC-BY.*)?$");
    static string Ink(string s) => "<color=" + CampUI.HexOf(CampUI.Ink) + ">" + s + "</color>";

    // one entry per paragraph: the title bright and bold, "by" and the author muted; "\n\n" between entries
    static string Entries(IEnumerable<string> lines, string where)
    {
        var sb = new StringBuilder();
        foreach (var l in lines)
        {
            if (sb.Length > 0) sb.Append("\n\n");
            var m = Entry.Match(l.Trim());
            if (!m.Success) { sb.Append(l); continue; }
            string a = m.Groups["a"].Value;
            if (where != null && !a.Contains("(")) a += " (" + where + ")";
            sb.Append("<b>" + Ink("“" + m.Groups["t"].Value + "”") + "</b> by " + a);
        }
        return sb.ToString();
    }

    public static string ModelsText() => Entries(Bus.Concat(CampBuildings.CREDITS).Concat(Extra), null);
    public static string BouldersText() => Entries(CampBoulders.CREDITS, null);
    public static string FreeText()
    {
        string Para(string head, string body) => "<b>" + Ink(head) + "</b>\n" + body;
        return string.Join("\n\n", new[] {
            Para("CC0 models, textures and scans", CC0),
            Para("CC0 sounds from Freesound", Recordists),
            Para("Footsteps", Footsteps),
            Para("Shaders and effects", Shaders),
            Para(R8Cassettes.CreditsHead, R8Cassettes.CreditsBody()),
            Para("Font", Font) });
    }

    // ---- place --------------------------------------------------------------------------------------------------------
    [MenuItem("Campsite/Lights/Place credits board (open scene)")]
    public static void PlaceMenu() { Place(); UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene()); }

    public static void Place()
    {
        for (var o = GameObject.Find(Name); o != null; o = GameObject.Find(Name)) Object.DestroyImmediate(o);
        var bus = GameObject.Find("ShuttleBus");
        if (bus == null) { Debug.LogWarning("[Lights] credits board: no ShuttleBus in the scene, not placed"); return; }
        var bt = bus.transform;
        // the bus in its own space (front = +Z); the service door is just behind the front on +X (US, bus_reduce.py
        // -mirror) or -X as modelled, as CampsiteRoadSeats reads it
        var lo = new Vector3(1e9f, 1e9f, 1e9f); var hi = -lo;
        foreach (var mf in bus.GetComponentsInChildren<MeshFilter>())
        {
            if (mf.sharedMesh == null) continue; var b = mf.sharedMesh.bounds;
            for (int c = 0; c < 8; c++)
            {
                var p = bt.InverseTransformPoint(mf.transform.TransformPoint(new Vector3((c & 1) == 0 ? b.min.x : b.max.x, (c & 2) == 0 ? b.min.y : b.max.y, (c & 4) == 0 ? b.min.z : b.max.z)));
                lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
            }
        }
        if (lo.x > hi.x) { lo = new Vector3(-1.28f, 0, -6f); hi = new Vector3(1.28f, 3f, 6f); }
        bool doorRight = false;
        const string seats = "Assets/Road/Models/bus_kurtisc_seats.json";
        if (System.IO.File.Exists(seats)) doorRight = System.IO.File.ReadAllText(seats).Replace(" ", "").Contains("\"mirrored\":true");
        float sx = doorRight ? 1f : -1f, sideX = doorRight ? hi.x : lo.x, doorZ = hi.z - 1.2f;
        // where you stand on stepping out: 1.5 m off the door; the board faces that spot from behind the door, off the way out
        var stepOut = bt.TransformPoint(new Vector3(sideX + sx * 1.5f, 0, doorZ));
        Physics.SyncTransforms();
        int mask = ~(1 << Foliage | 1 << Pickup);
        Vector3 best = Vector3.zero; float bestScore = -1e9f;
        foreach (float d in new[] { 2.4f, 3.0f, 1.8f, 3.6f, 4.2f })
            foreach (float back in new[] { 3.2f, 4.0f, 2.6f, 4.8f, 5.6f, 6.4f })
            {
                var p = bt.TransformPoint(new Vector3(sideX + sx * d, 0, doorZ - back));
                float y = Ground(p.x, p.z);
                var pos = new Vector3(p.x, y, p.z);
                var fwd = pos - new Vector3(stepOut.x, y, stepOut.z); fwd.y = 0;
                if (fwd.sqrMagnitude < 1e-4f) continue;
                var rot = Quaternion.LookRotation(fwd.normalized);
                // clear of solid things (the bus, bollards, lamps, signs) and off the footpath to the trailhead
                if (Physics.OverlapBox(pos + Vector3.up * 1.2f, new Vector3(W / 2 + 0.25f, 0.95f, 0.35f), rot, mask, QueryTriggerInteraction.Ignore).Any(c => !(c is TerrainCollider))) continue;
                if (CampsiteLayout.Footpath.Dist(pos.x, pos.z) < 1.6f) continue;
                float slope = Mathf.Abs(Ground(p.x + 0.5f, p.z) - Ground(p.x - 0.5f, p.z)) + Mathf.Abs(Ground(p.x, p.z + 0.5f) - Ground(p.x, p.z - 0.5f));
                float score = -Mathf.Abs(d - 2.4f) - Mathf.Abs(back - 3.2f) * 0.6f - slope * 4f;
                if (score > bestScore) { bestScore = score; best = pos; }
            }
        if (bestScore < -1e8f) { best = bt.TransformPoint(new Vector3(sideX + sx * 2.4f, 0, doorZ - 3.2f)); best.y = Ground(best.x, best.z); Debug.LogWarning("[Lights] credits board: no clear spot, standing it at the default"); }
        var face = best - new Vector3(stepOut.x, best.y, stepOut.z); face.y = 0;

        var root = new GameObject(Name).transform;
        root.SetPositionAndRotation(best, Quaternion.LookRotation(face.sqrMagnitude > 1e-4f ? face.normalized : bt.right));
        var wood = AssetDatabase.LoadAssetAtPath<Material>("Assets/Road/Generated/road_wood.mat");
        void Part(string n, Vector3 pos, Vector3 size)
        {
            var c = GameObject.CreatePrimitive(PrimitiveType.Cube); c.name = n; Object.DestroyImmediate(c.GetComponent<Collider>());
            c.transform.SetParent(root, false); c.transform.localPosition = pos; c.transform.localScale = size;
            if (wood != null) c.GetComponent<Renderer>().sharedMaterial = wood;
            GameObjectUtility.SetStaticEditorFlags(c, StaticEditorFlags.BatchingStatic);
        }
        float top = CY + H / 2;
        Part("post_l", new Vector3(-W / 2 - 0.07f, (top + 0.1f) / 2, 0.03f), new Vector3(0.09f, top + 0.1f, 0.09f));
        Part("post_r", new Vector3(W / 2 + 0.07f, (top + 0.1f) / 2, 0.03f), new Vector3(0.09f, top + 0.1f, 0.09f));
        Part("board", new Vector3(0, CY, 0), new Vector3(W + 0.1f, H + 0.08f, 0.04f));
        Part("roof", new Vector3(0, top + 0.08f, -0.01f), new Vector3(W + 0.3f, 0.04f, 0.18f));
        var col = root.gameObject.AddComponent<BoxCollider>(); col.center = new Vector3(0, (top + 0.1f) / 2, 0.02f); col.size = new Vector3(W + 0.3f, top + 0.1f, 0.12f);

        var ui = CampUI.Canvas(root, "UI", W * 1000, H * 1000, false);
        ui.localPosition = new Vector3(0, CY, -0.0225f);
        var cv = ui.transform;
        CampUI.Rounded(cv, "bg", 0, 0, 1800, 1250, CampUI.Bg, 40);
        CampUI.Label(cv, "title", 48, 34, 900, 80, "Credits", 64, CampUI.Ink, true);
        CampUI.Label(cv, "thanks", 48, 108, 1700, 40, "Thank you to everyone who shared the work this campsite is built from.", 28, CampUI.Muted, false);
        Card(cv, "card_models", 24, "Models, CC BY 4.0 (Sketchfab)", ModelsText(), null);
        Card(cv, "card_boulders", 616, "Boulder scans, CC BY 4.0 (Sketchfab)", BouldersText(), ByNote);
        Card(cv, "card_free", 1208, "Free assets, sounds and tools", FreeText(), null);
        foreach (var r in root.GetComponentsInChildren<Renderer>()) { r.shadowCastingMode = ShadowCastingMode.Off; }
        Debug.Log($"[Lights] credits board at {best} facing {root.forward} ({(doorRight ? "door +X" : "door -X")} side of the bus, score {bestScore:F1}): "
                  + $"{1 + CampBuildings.CREDITS.Length + Extra.Length} models, {CampBoulders.CREDITS.Length} boulder scans");
    }

    static void Card(Transform cv, string name, float x, string head, string body, string foot)
    {
        var card = CampUI.Rounded(cv, name, x, 150, 568, 1076, CampUI.Card, 28).transform;
        CampUI.Label(card, "head", 32, 26, 504, 48, head, 30, CampUI.Ink, true);
        CampUI.Rect(card, "divider", 32, 86, 504, 2, CampUI.Divider);
        var t = CampUI.Label(card, "body", 32, 108, 504, foot != null ? 760 : 940, body, 25, CampUI.Muted, false, TextAnchor.UpperLeft, 1.05f, true);
        t.verticalOverflow = VerticalWrapMode.Truncate; t.resizeTextForBestFit = true; t.resizeTextMinSize = 16; t.resizeTextMaxSize = 25;   // shrinks if a kit adds credits
        if (foot != null) CampUI.Label(card, "foot", 32, 900, 504, 150, foot, 22, CampUI.Muted, false, TextAnchor.LowerLeft, 1.05f);
    }

    // terrain height, or whatever stands there (pavement, pad), as the lights kit does
    static float Ground(float x, float z)
    {
        var t = Terrain.activeTerrain;
        float y = t != null ? t.SampleHeight(new Vector3(x, 0, z)) + t.transform.position.y : CampsiteBuild.GroundY(x, z);
        if (Physics.Raycast(new Vector3(x, y + 3, z), Vector3.down, out var hit, 6f, ~(1 << Foliage | 1 << Pickup), QueryTriggerInteraction.Ignore)) y = Mathf.Max(y, hit.point.y);
        return y;
    }
}
