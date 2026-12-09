using System;
using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Puts the cooking spot into the campsite world's VRChat export (TestForestVRC.unity): the same picnic table, bowls
// and knife as the cooking test (CookingTestBuild.BuildSpot), on a clear spot beside the camp's fire pit, and the
// skillet on the pit's rim. The food is the camp picnic table's (Cor 12-02 #10: one food system): CookTableFood turns
// the FOOD_* spots CampsitePlaceholders leaves there into CookFoods of this kitchen. Heat comes from the campfire kit's fire pool (CookKitchen.campfires), so the
// skillet only cooks once someone has lit a fire there; there is no second fire.
// The table goes where it does not stand between the spawn and the fire (so the fire stays in view from spawn), on
// level ground clear of the camp's props and the trail.
// Runs from a sceneSaving hook like the campfire and litter kits. Flags: -cookDemo (scripted two-client demo, test
// only), -noCook (leave it out).
public static class CookingInstall
{
    const int Foliage = 23;
    // where dropped food and dishes come to rest: the ground (terrain is on Default) and tables. Not the plants
    // (Foliage), not other pickups (13), not the tent's walk-through fly roof (17).
    const int GroundMask = (1 << 0) | (1 << 11);

    static float TerrainY(Terrain t, float x, float z) => t != null ? t.SampleHeight(new Vector3(x, 0, z)) + t.transform.position.y : CampsiteBuild.GroundY(x, z);

    static Bounds WorldBounds(GameObject g)
    {
        var rs = g.GetComponentsInChildren<Renderer>();
        var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    public static void Place()
    {
        if (new[] { "CookKitchen", "CookFood", "CookVessel", "CookKnife", "CookSpoon" }.Any(n => AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>("Assets/Cooking/Scripts/" + n + ".asset") == null))
            CookingTestBuild.ProgramAssets();
        // the fire pool comes from the campfire kit; place it first if its own hook has not run yet
        if (GameObject.Find("CampfireKit") == null) CampfireSetup.Place();
        var campfires = Object.FindObjectsOfType<Campfire>(true).OrderBy(c => c.index).ToArray();
        var terrain = Terrain.activeTerrain;
        var camp = CampsiteLayout.Camp;
        var pit = new Vector3(camp.x, TerrainY(terrain, camp.x, camp.y), camp.y);
        var desc = Object.FindObjectOfType<VRCSceneDescriptor>();
        var spawn = desc != null ? desc.transform.position : new Vector3(camp.x + 6, pit.y, camp.y - 11);
        var spawnFwd = desc != null ? desc.transform.forward : Vector3.forward;
        var f2 = new Vector2(spawnFwd.x, spawnFwd.z).normalized;

        // the pit's stone ring: the fire pit scan's renderer at the camp centre
        float pitR = 0.6f;
        var pitR_ = Object.FindObjectsOfType<Renderer>().Where(r => r.name.Contains("stone_fire_pit") && Vector2.Distance(new Vector2(r.bounds.center.x, r.bounds.center.z), camp) < 1.5f).ToArray();
        if (pitR_.Length > 0) { var pb = pitR_[0].bounds; foreach (var r in pitR_) pb.Encapsulate(r.bounds); pitR = Mathf.Max(pb.extents.x, pb.extents.z); Debug.Log("[Cook] campsite: fire pit bounds " + pb + " (" + pitR_.Length + " renderers, colliders " + pitR_.Sum(r => r.GetComponentsInChildren<Collider>().Length) + ")"); }
        else Debug.LogWarning("[Cook] campsite: no stone_fire_pit renderer near camp, assuming a 0.6 m ring");

        // ---- build the spot at the origin, then move it ---------------------------------------------------------
        var root = new GameObject("CookingKit").transform;
        var fireMark = new GameObject("CookFire").transform; fireMark.SetParent(root, false);   // fallback heat point only
        var kitchen = CookingTestBuild.BuildSpot(root, fireMark, new Vector3(0, 0, 3f), GroundMask, campfires, System.Environment.GetCommandLineArgs().Contains("-cookDemo"));
        var table = root.Find("Table").gameObject;
        var skillet = kitchen.vessels[0].transform;
        var tb = WorldBounds(table);
        float halfX = tb.extents.x + 0.3f, halfZ = tb.extents.z + 0.3f;   // walking room around the benches
        var tableLocal = new Vector3(tb.center.x, 0, tb.center.z);

        // ---- where: a ring of candidates around the pit ---------------------------------------------------------
        // obstacles: anything near camp that is drawn or collides, except plants, the ground and our own kit
        var near = new List<Bounds>();
        foreach (var r in Object.FindObjectsOfType<Renderer>())
        {
            // the camp's furniture scans (stools, crate, bucket, barrels, picnic table) sit under ForestFloor on the Foliage
            // layer too: they are obstacles, or the table lands over a stool (Cor 12-02 round 3 #23: "a little seat inside of a table")
            bool furniture = r.name.StartsWith("folding_wooden_stool") || r.name.StartsWith("wooden_crate") || r.name.StartsWith("wooden_bucket") || r.name.StartsWith("wooden_barrels") || r.name.StartsWith("wooden_picnic_table");
            if (!r.enabled || (r.gameObject.layer == Foliage && !furniture) || r.transform.IsChildOf(root) || r is ParticleSystemRenderer) continue;
            var b = r.bounds;
            if (b.size.x > 8 || b.size.z > 8 || Vector2.Distance(new Vector2(b.center.x, b.center.z), camp) > 12) continue;
            near.Add(b);
        }
        foreach (var c in Object.FindObjectsOfType<Collider>())
        {
            if (c is TerrainCollider || c.isTrigger || c.gameObject.layer == Foliage || c.transform.IsChildOf(root)) continue;
            var b = c.bounds;
            if (b.size.x > 8 || b.size.z > 8 || Vector2.Distance(new Vector2(b.center.x, b.center.z), camp) > 12) continue;
            near.Add(b);
        }
        var s2 = new Vector2(spawn.x, spawn.z); var p2 = new Vector2(pit.x, pit.z);
        var view = p2 - s2; float viewLen = view.magnitude; view /= viewLen;
        float halfDiag = Mathf.Sqrt(halfX * halfX + halfZ * halfZ);
        Vector3 bestC = Vector3.zero; float bestYaw = 0, bestScore = float.MaxValue; string bestWhy = "";
        int tried = 0, blocked = 0, hides = 0, onTrail = 0, steep = 0;
        foreach (var d in new[] { 2.6f, 2.9f, 3.2f, 3.6f, 4.0f, 4.5f, 5.0f })
            for (int a = 0; a < 360; a += 10)
            {
                tried++;
                var dir = new Vector2(Mathf.Cos(a * Mathf.Deg2Rad), Mathf.Sin(a * Mathf.Deg2Rad));
                var c2 = p2 + dir * d;
                // the table's +Z (a bench side) faces the fire
                float yaw = Mathf.Atan2(-dir.x, -dir.y) * Mathf.Rad2Deg;
                var rot = Quaternion.Euler(0, yaw, 0);
                if (CampsiteLayout.TrailDist(c2.x, c2.y) < halfDiag + 0.6f) { onTrail++; continue; }
                // between the spawn and the fire? (along the view line, before the fire, close to the line)
                float t = Vector2.Dot(c2 - s2, view), perp = Mathf.Abs(view.x * (c2.y - s2.y) - view.y * (c2.x - s2.x));
                if (t > 0 && t < viewLen + 0.5f && perp < halfDiag + 0.7f) { hides++; continue; }
                // level enough, and the ground height to stand it on
                float lo = float.MaxValue, hi = float.MinValue;
                foreach (var (sx, sz) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1), (0, 0) })
                {
                    var q = new Vector3(c2.x, 0, c2.y) + rot * new Vector3(sx * tb.extents.x, 0, sz * tb.extents.z);
                    float y = TerrainY(terrain, q.x, q.z); lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
                }
                if (hi - lo > 0.3f) { steep++; continue; }
                // clear of props: points every 15 cm over the padded footprint against obstacle boxes
                bool hit = false;
                int nx = Mathf.CeilToInt(2 * halfX / 0.15f), nz = Mathf.CeilToInt(2 * halfZ / 0.15f);
                for (int i = 0; i <= nx && !hit; i++)
                    for (int j = 0; j <= nz && !hit; j++)
                    {
                        var q = new Vector3(c2.x, lo + 0.5f, c2.y) + rot * new Vector3((2f * i / nx - 1) * halfX, 0, (2f * j / nz - 1) * halfZ);
                        foreach (var b in near)
                            if (q.x > b.min.x && q.x < b.max.x && q.z > b.min.z && q.z < b.max.z && b.max.y > lo + 0.15f && b.min.y < lo + 2f) { hit = true; break; }
                    }
                if (hit) { blocked++; continue; }
                // prefer close to the fire, beside it as seen from spawn (not far behind it), not far from spawn and
                // toward the middle of the view a player has on arrival (the camp is off to the left of it)
                float behind = Mathf.Max(0, t - viewLen);
                float off = Vector2.Angle(f2, c2 - s2);
                float score = d + 0.8f * behind + 0.05f * (c2 - s2).magnitude + 0.05f * off;
                if (score < bestScore) { bestScore = score; bestC = new Vector3(c2.x, lo - 0.01f, c2.y); bestYaw = yaw; bestWhy = $"d={d} angle={a} t={t:F1}/{viewLen:F1} perp={perp:F1} slope={hi - lo:F2}"; }
            }
        bool found = bestScore < float.MaxValue;
        if (!found)
        {
            Debug.LogWarning($"[Cook] campsite: no clear spot ({tried} tried: {blocked} blocked, {hides} hide the fire, {onTrail} on the trail, {steep} steep); using the east side");
            bestC = new Vector3(camp.x + 3.2f, TerrainY(terrain, camp.x + 3.2f, camp.y) - 0.01f, camp.y); bestYaw = -90;
        }

        // move the whole spot: the table's centre onto the chosen point, turned so a bench faces the fire
        var turn = Quaternion.Euler(0, bestYaw, 0);
        root.SetPositionAndRotation(bestC - turn * tableLocal, turn);

        // the skillet on the pit's stone rim on the table side (seen over the stones, still inside the fire's full
        // heat radius), its handle pointing out of the fire toward the table. The pit scan has no collider: the rim
        // height comes from temporary mesh colliders on it. (Picked up and dropped there later, it rests on the
        // ground inside the ring.)
        var outward = new Vector3(bestC.x - pit.x, 0, bestC.z - pit.z).normalized;
        skillet.rotation = Quaternion.FromToRotation(Vector3.right, outward);
        var temp = pitR_.Select(r => r.GetComponent<MeshFilter>()).Where(mf => mf != null && mf.sharedMesh != null)
                        .Select(mf => { var mc = mf.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; return mc; }).ToList();
        Physics.SyncTransforms();
        float rimR = 0.5f, sy = TerrainY(terrain, pit.x + outward.x * 0.5f, pit.z + outward.z * 0.5f); string rest = "ground inside the ring";
        for (float r = 0.55f; r <= 0.85f; r += 0.05f)
        {
            var q = pit + outward * r;
            foreach (var h in Physics.RaycastAll(new Vector3(q.x, q.y + 2f, q.z), Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore))
                if (temp.Contains(h.collider as MeshCollider) && h.point.y > sy + 0.05f) { sy = h.point.y; rimR = r; rest = "the rim stones"; }
        }
        foreach (var mc in temp) Object.DestroyImmediate(mc);
        var sp = pit + outward * rimR;
        skillet.position = new Vector3(sp.x, sy, sp.z);
        fireMark.position = pit;
        Physics.SyncTransforms();

        // the picnic-table food: cookable, cuttable, synced CookFoods of this kitchen
        CookTableFood.PlaceTable(kitchen);

        // ---- check the ground mask against what is really under the spot ----------------------------------------
        var layersSeen = new SortedDictionary<int, int>();
        foreach (var f in kitchen.foods.Select(x => x.transform).Concat(kitchen.vessels.Select(v => v.transform)))
            foreach (var h in Physics.RaycastAll(f.position + Vector3.up * 0.05f, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore))
                if (!h.collider.transform.IsChildOf(f)) { int l = h.collider.gameObject.layer; layersSeen[l] = layersSeen.TryGetValue(l, out var n) ? n + 1 : 1; }
        int terrainLayer = terrain != null ? terrain.gameObject.layer : -1;
        if (terrainLayer >= 0 && (GroundMask & (1 << terrainLayer)) == 0) Debug.LogError("[Cook] campsite: terrain is on layer " + terrainLayer + ", which the cooking ground mask misses");
        foreach (var f in kitchen.foods)
        {
            if (!f.transform.IsChildOf(root)) continue;   // the picnic-table food: its table top collider comes with CampsiteInteract
            if (!Physics.Raycast(f.transform.position + Vector3.up * 0.05f, Vector3.down, out var fh, 3f, GroundMask, QueryTriggerInteraction.Ignore) || fh.collider.name != "Table")
                Debug.LogWarning("[Cook] campsite: " + f.name + " would not land on the table top (hit " + (fh.collider != null ? fh.collider.name : "nothing") + ")");
        }

        Debug.Log($"[Cook] campsite: table at {bestC - pit} from the pit, yaw {bestYaw:F0} ({(found ? bestWhy : "fallback")}; {tried} tried, {blocked} blocked, {hides} hide the fire, {onTrail} on the trail, {steep} steep), "
                  + $"skillet {rimR:F2} m from the pit centre on {rest}, pit radius {pitR:F2}, {campfires.Length} campfires, spawn {spawn - pit} from the pit, "
                  + $"ground mask {GroundMask} (terrain layer {terrainLayer}), layers under the food and dishes: {string.Join(", ", layersSeen.Select(kv => LayerMask.LayerToName(kv.Key) + "(" + kv.Key + ")x" + kv.Value))}, demo {kitchen.demo}");
    }
}

// Hooks the cooking spot into the forest thread's VRChat export without editing its scripts, like CampfireHook and
// LitterHook: when CampsiteVRC saves TestForestVRC.unity, the spot is placed first.
[InitializeOnLoad]
static class CookingHook
{
    static CookingHook()
    {
        EditorSceneManager.sceneSaving += (scene, path) =>
        {
            if (!CampsiteAuto.On) return;   // edit in place: saving never rebuilds (Cor 12-03)
            if (!path.Replace('\\', '/').EndsWith("Campsite/TestForestVRC.unity")) return;
            if (GameObject.Find("CookingKit") != null || GameObject.Find("Woodcutting") == null) return;
            if (System.Environment.GetCommandLineArgs().Contains("-noCook")) return;
            CookingInstall.Place();
        };
    }
}
