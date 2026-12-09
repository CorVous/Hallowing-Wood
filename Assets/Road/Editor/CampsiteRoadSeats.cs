using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Components;

// Players arrive by shuttle: the world spawns them standing in the parked bus, one point in front of each passenger
// seat (Cor's 12-01 22:40 walk-through: "one spawn in front of one of these seats"). The seats come from the cushion list
// Campsite/road/tools/bus_reduce.py writes (bus_kurtisc_seats.json) or, without it, from the bus mesh. With -padSpawn
// on the command line (or PadSpawn set) they spawn on the shuttle stop's concrete pad beside the bus instead (the
// 12-01 21:10 layout). The bus's box collider is replaced by a shell (stepped floor from ray casts, roof, walls, a gap
// at the service door, a step outside it) so people can walk out.
// Called from CampsiteVRC.ExportLocalTest unless -campSpawn, or the menu item on the open scene.
public static class CampsiteRoadSeats
{
    const string Dir = "Assets/Road/";
    // spawn on the stop's pad beside the bus instead of in it (also -padSpawn on the command line)
    public static bool PadSpawn = false;
    static bool UsePad => PadSpawn || System.Environment.GetCommandLineArgs().Contains("-padSpawn");

    // the same, run by hand on the scene open in the editor (TestForestVRC.unity), then saved
    [MenuItem("Campsite/Spawn players in the bus (open scene)")]
    public static void SetupOpenScene()
    {
        var bus = GameObject.Find("ShuttleBus");
        if (bus != null)   // redo from scratch (older builds kept seats and spawns under the bus)
            foreach (var n in new[] { "BusSeats", "BusSpawn", "BusSpawns", "BusShell" }) { var o = bus.transform.Find(n); if (o != null) Object.DestroyImmediate(o.gameObject); }
        for (var o = GameObject.Find("BusSpawns"); o != null; o = GameObject.Find("BusSpawns")) Object.DestroyImmediate(o);
        var d = Object.FindObjectOfType<VRCSceneDescriptor>();
        Setup(d != null ? d.gameObject : null);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene());
        UnityEditor.SceneManagement.EditorSceneManager.SaveOpenScenes();
    }

    [System.Serializable] class SeatEntry { public float x, y, z; public string src; }
    [System.Serializable] class SeatList { public SeatEntry[] seats; public bool mirrored; }

    struct Tri { public Vector3 c, n; public float area; }

    // returns the first spawn point (in the bus by the door, or on the stop pad) or null when there is no bus
    public static Transform Setup(GameObject descriptor)
    {
        var bus = GameObject.Find("ShuttleBus");
        if (bus == null) { Debug.LogWarning("[Road] no ShuttleBus, spawn stays at camp"); return null; }
        var bt = bus.transform;
        // every triangle of the bus in bus-local space, by material group
        var seatTris = new List<Tri>(); var floorTris = new List<Tri>();
        var lo = new Vector3(1e9f, 1e9f, 1e9f); var hi = -lo;
        foreach (var r in bus.GetComponentsInChildren<MeshRenderer>())
        {
            var mf = r.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
            var m = mf.sharedMesh; var v = m.vertices; var mats = r.sharedMaterials;
            for (int s = 0; s < m.subMeshCount && s < mats.Length; s++)
            {
                string k = mats[s] != null ? mats[s].name : "";
                var t = m.GetTriangles(s);
                for (int i = 0; i < t.Length; i += 3)
                {
                    Vector3 a = bt.InverseTransformPoint(r.transform.TransformPoint(v[t[i]])), b = bt.InverseTransformPoint(r.transform.TransformPoint(v[t[i + 1]])), c = bt.InverseTransformPoint(r.transform.TransformPoint(v[t[i + 2]]));
                    lo = Vector3.Min(lo, Vector3.Min(a, Vector3.Min(b, c))); hi = Vector3.Max(hi, Vector3.Max(a, Vector3.Max(b, c)));
                    var cr = Vector3.Cross(b - a, c - a); float ar = cr.magnitude * 0.5f; if (ar < 1e-6f) continue;
                    var tri = new Tri { c = (a + b + c) / 3, n = cr.normalized, area = ar };
                    if (k == "road_bus_seat") seatTris.Add(tri);
                    else if (k == "road_bus_floor") floorTris.Add(tri);
                }
            }
        }
        // the floor height along the aisle, by ray casts against the bus mesh itself (low front, raised rear deck)
        var temp = new List<MeshCollider>();
        foreach (var r in bus.GetComponentsInChildren<MeshRenderer>()) { var mc = r.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = r.GetComponent<MeshFilter>().sharedMesh; temp.Add(mc); }
        Physics.SyncTransforms();
        float aisleX = (lo.x + hi.x) / 2;
        var floorAt = new SortedDictionary<int, float>();   // per 0.25 m of z
        for (float z = lo.z + 0.3f; z < hi.z - 0.3f; z += 0.25f)
        {
            float best = float.NaN;
            foreach (var h in Physics.RaycastAll(bt.TransformPoint(new Vector3(aisleX, hi.y - 0.4f, z)), -bt.up, hi.y))
            {
                if (!temp.Contains(h.collider as MeshCollider) || Vector3.Dot(h.normal, bt.up) < 0.7f) continue;
                float y = bt.InverseTransformPoint(h.point).y;
                if (y < hi.y - 0.6f && (float.IsNaN(best) || y > best)) best = y;   // the highest walkable surface under the roof lining
            }
            if (!float.IsNaN(best)) floorAt[Mathf.RoundToInt(z * 4)] = best;
        }
        foreach (var mc in temp) Object.DestroyImmediate(mc);
        float FloorAt(float z)
        {
            if (floorAt.Count == 0) return lo.y + 0.4f;
            int k = Mathf.RoundToInt(z * 4);
            return floorAt.OrderBy(kv => Mathf.Abs(kv.Key - k)).First().Value;
        }
        float floorY = FloorAt(hi.z - 3.2f);
        var tops = seatTris.Where(t => t.n.y > 0.75f && t.c.y > FloorAt(t.c.z) + 0.25f && t.c.y < FloorAt(t.c.z) + 0.75f).ToList();
        var clusters = new List<List<Tri>>();
        foreach (var t in tops.OrderBy(t => t.c.z).ThenBy(t => t.c.x))
        {
            var home = clusters.FirstOrDefault(cl => { var mc = Mean(cl); return new Vector2(mc.x - t.c.x, mc.z - t.c.z).magnitude < 0.28f && Mathf.Abs(mc.y - t.c.y) < 0.2f; });
            if (home == null) clusters.Add(home = new List<Tri>());
            home.Add(t);
        }
        float frontZ = hi.z;   // the bus faces local +Z
        var raw = clusters.Where(cl => cl.Sum(t => t.area) > 0.015f).Select(cl => (p: Mean(cl), a: cl.Sum(t => t.area))).Where(c => c.p.z < frontZ - 2.4f).ToList();
        // a decimated cushion falls apart into a few clusters: merge anything closer than 0.3 m (area-weighted)
        var merged = new List<(Vector3 p, float a)>();
        foreach (var c in raw.OrderByDescending(c => c.a))
        {
            int j = merged.FindIndex(m => new Vector2(m.p.x - c.p.x, m.p.z - c.p.z).magnitude < 0.3f && Mathf.Abs(m.p.y - c.p.y) < 0.2f);
            if (j < 0) merged.Add(c);
            else { var m = merged[j]; merged[j] = ((m.p * m.a + c.p * c.a) / (m.a + c.a), m.a + c.a); }
        }
        var seats = merged.Where(m => m.a > 0.012f).Select(m => m.p).OrderBy(p => p.z).ThenBy(p => p.x).ToList();
        // better: the cushion list bus_reduce.py writes from the .blend (each chair is its own part there)
        var listPath = Dir + "Models/bus_kurtisc_seats.json";
        if (System.IO.File.Exists(listPath))
        {
            var sl = JsonUtility.FromJson<SeatList>(System.IO.File.ReadAllText(listPath));
            seats = sl.seats.Select(q => new Vector3(q.x, q.y, q.z)).Where(p => p.z < frontZ - 2.4f).OrderBy(p => p.z).ThenBy(p => p.x).ToList();
        }
        Debug.Log($"[Road] bus: {clusters.Count} cushion clusters, {seats.Count} passenger seats, floor {floorAt.Values.DefaultIfEmpty(0).Min():F2}..{floorAt.Values.DefaultIfEmpty(0).Max():F2} m (spawn {floorY:F2}), bus {lo:F2}..{hi:F2}");

        Transform root; var spots = new List<Transform>();
        var pad = GameObject.Find("shuttle_pad");   // the in-bus spots fall back to the pad if no seats were found
        if (!UsePad && seats.Count > 0)
        {
            // a standing spawn point in front of every passenger seat (in its legroom, on the floor), facing the front; the
            // world spawns people at them in turn (Sequential), so nobody lands on anyone until every seat has someone.
            // Filled from the door end: the seats nearest the front first.
            root = new GameObject("BusSpawns").transform; root.SetParent(bt, false);
            for (int i = 0; i < seats.Count; i++)
            {
                var p = seats[i];
                var g = new GameObject("by_seat_" + (i + 1)).transform; g.SetParent(root, false);
                float z = p.z + 0.42f;
                g.localPosition = new Vector3(p.x, FloorAt(z) + 0.03f, z); g.localRotation = Quaternion.LookRotation(Vector3.forward);
                spots.Add(g);
            }
            spots = spots.OrderByDescending(t => t.localPosition.z).ToList();
            Debug.Log($"[Road] {spots.Count} spawn points in the bus, by the seats");
        }
        else if (pad != null)
        {
            var pt = pad.transform; var sz = pt.localScale;
            root = new GameObject("BusSpawns").transform; root.SetParent(pt.parent, false);
            var west = -new Vector3(pt.forward.x, 0, pt.forward.z).normalized; var northDir = pt.position - bt.position; northDir.y = 0; northDir.Normalize();   // the pad is on the north (curb) side
            var face = Quaternion.LookRotation((west * 0.9f + northDir * 0.42f).normalized);
            int n = 0;
            foreach (float lz in new[] { -1.2f, 1.2f, -2.4f, 2.4f })
                foreach (float lx in new[] { -0.42f, 0.42f })
                {
                    var g = new GameObject("stop_" + (++n)).transform; g.SetParent(root, false);
                    var top = pt.TransformPoint(new Vector3(lx / sz.x, 0.5f, lz / sz.z));
                    g.SetPositionAndRotation(top + Vector3.up * 0.03f, face);
                    spots.Add(g);
                }
        }
        else
        {   // neither seats nor a stop pad: one point on the curb side of the bus, beside its middle
            Debug.LogWarning("[Road] no bus seats / shuttle_pad, spawning beside the bus");
            root = new GameObject("BusSpawns").transform; root.SetParent(bt.parent, false);
            var g = new GameObject("stop_1").transform; g.SetParent(root, false);
            g.SetPositionAndRotation(bt.TransformPoint(new Vector3(hi.x + 1.6f, 0, (lo.z + hi.z) / 2)) + Vector3.up * 0.1f, bt.rotation);
            spots.Add(g);
        }
        var spawn = spots[0];
        float floorFront = FloorAt(frontZ - 1.2f);

        // shell colliders instead of one box: floor, roof, walls, a door gap at the front on the door side
        foreach (var c in bus.GetComponents<BoxCollider>()) Object.DestroyImmediate(c);
        var shell = new GameObject("BusShell").transform; shell.SetParent(bt, false);
        void Box(string n, Vector3 min, Vector3 max)
        {
            var g = new GameObject(n); g.transform.SetParent(shell, false);
            var b = g.AddComponent<BoxCollider>(); b.center = (min + max) / 2; b.size = max - min;
        }
        float w = 0.08f, roofY = hi.y;
        float doorFrom = frontZ - 2.0f, doorTo = frontZ - 0.35f;   // the service door, right behind the front: bus-local -X as modelled (UK), +X once bus_reduce.py -mirror made it a US bus
        bool doorRight = System.IO.File.Exists(listPath) && JsonUtility.FromJson<SeatList>(System.IO.File.ReadAllText(listPath)).mirrored;
        float doorX = doorRight ? hi.x - w : lo.x, solidX = doorRight ? lo.x : hi.x - w;
        // floor: one slab per stretch of equal height (low front, step, raised deck)
        int steps = Mathf.CeilToInt((hi.z - lo.z) / 0.25f);
        float z0 = lo.z, h0 = FloorAt(lo.z + 0.3f);
        for (int k = 1; k <= steps; k++)
        {
            float z = Mathf.Min(lo.z + k * 0.25f, hi.z);
            float h = FloorAt(Mathf.Clamp(z, lo.z + 0.3f, hi.z - 0.3f));
            if (Mathf.Abs(h - h0) > 0.05f || k == steps) { Box("floor_" + z0.ToString("F1"), new Vector3(lo.x, lo.y + 0.25f, z0), new Vector3(hi.x, h0, z)); z0 = z; h0 = h; }
        }
        Box("roof", new Vector3(lo.x, roofY - 0.1f, lo.z), new Vector3(hi.x, roofY, hi.z));
        Box("wall_solid", new Vector3(solidX, lo.y + 0.25f, lo.z), new Vector3(solidX + w, roofY, hi.z));
        Box("wall_door_rear", new Vector3(doorX, lo.y + 0.25f, lo.z), new Vector3(doorX + w, roofY, doorFrom));
        Box("wall_door_front", new Vector3(doorX, lo.y + 0.25f, doorTo), new Vector3(doorX + w, roofY, hi.z));
        Box("front", new Vector3(lo.x, lo.y + 0.25f, hi.z - w), new Vector3(hi.x, roofY, hi.z));
        Box("rear", new Vector3(lo.x, lo.y + 0.25f, lo.z), new Vector3(hi.x, roofY, lo.z + w));
        float stepX = doorRight ? hi.x : lo.x - 0.45f;
        Box("door_step", new Vector3(stepX, lo.y, doorFrom), new Vector3(stepX + 0.45f, Mathf.Max(0.05f, floorFront * 0.5f), doorTo));
        foreach (var t in shell.GetComponentsInChildren<Transform>()) t.gameObject.isStatic = true;

        if (descriptor != null)
        {
            descriptor.transform.SetPositionAndRotation(spawn.position, spawn.rotation);
            var d = descriptor.GetComponent<VRCSceneDescriptor>();
            if (d != null) { d.spawns = spots.Count > 0 ? spots.ToArray() : new[] { spawn }; d.spawnOrder = VRC.SDKBase.VRC_SceneDescriptor.SpawnOrder.Sequential; 
                if (d != null && PrefabUtility.IsPartOfPrefabInstance(d)) PrefabUtility.RecordPrefabInstancePropertyModifications(d);   // else lost on save
            }
        }
        return spawn;
    }

    static Vector3 Mean(List<Tri> l)
    {
        Vector3 s = Vector3.zero; float a = 0;
        foreach (var t in l) { s += t.c * t.area; a += t.area; }
        return a > 0 ? s / a : Vector3.zero;
    }
}
