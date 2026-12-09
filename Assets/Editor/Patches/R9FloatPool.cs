using System.Collections.Generic;
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Cor 12-04 (20:12 video 1:52): "The inner tube should also be spawnable." The inner tube and the pool noodle
// (Placeholders/PH_innertube, PH_pool_noodle: CampFloat pickups, the world's own pair stays where it is) each get a pool on
// the shack's spawner: Supply/CampKit/InnerTubes and /PoolNoodles, one copy each parked at y -50 (R9PoolCounts makes
// it 20), coming out on the ground outside the shack door (Supply/CampKit/FloatSpots, found by a raycast to the ground
// 4 m out from the door), 1.2 m apart. The copies join the ground watch list. Run R9PoolCounts, R9OneBoard and
// R9TentPicker after it. Idempotent. Does not save.
public static class R9FloatPool
{
    public static string Apply()
    {
        var log = new List<string>();
        var shed = GameObject.Find("BuildingsKit/Woodshed"); if (shed == null) return "[R9FloatPool] no Woodshed";
        var kit = shed.transform.Find("Supply/CampKit"); var sp = shed.transform.Find("Supply/Spawner")?.GetComponent<ShackSpawner>();
        var door = shed.transform.Find("R6Door");
        if (kit == null || sp == null || door == null) return "[R9FloatPool] missing CampKit / Spawner / R6Door";
        var spotsRoot = kit.Find("FloatSpots"); if (spotsRoot == null) { spotsRoot = new GameObject("FloatSpots").transform; spotsRoot.SetParent(kit, false); }
        var outDir = door.position - shed.transform.position; outDir.y = 0; outDir.Normalize();
        var side = Vector3.Cross(Vector3.up, outDir);
        var watch = GameObject.Find(CampsiteInteract.WatchName)?.GetComponent<HeldGhost>();
        var P = sp.pools.ToList(); var S = sp.spots.ToList(); var D = (sp.spread ?? new Vector3[0]).ToList(); var C = (sp.counts ?? new Text[0]).ToList();
        while (D.Count < P.Count) D.Add(Vector3.zero); while (C.Count < P.Count) C.Add(null);
        int k = 0;
        foreach (var (src, poolName) in new[] { ("Placeholders/PH_innertube", "InnerTubes"), ("Placeholders/PH_pool_noodle", "PoolNoodles") })
        {
            var orig = GameObject.Find(src); if (orig == null) { log.Add("WARNING no " + src); continue; }
            var pt = kit.Find(poolName); if (pt == null) { pt = new GameObject(poolName).transform; pt.SetParent(kit, false); }
            var pool = pt.GetComponent<VRCObjectPool>();
            if (pool == null) pool = pt.gameObject.AddComponent<VRCObjectPool>();
            if (pool.Pool == null || pool.Pool.Length == 0 || pool.Pool[0] == null)
            {
                var g = Object.Instantiate(orig, pt); g.name = orig.name.Replace("PH_", "");
                var at = new Vector3(pt.position.x + 46f + k * 2f, -50f, pt.position.z);
                g.transform.position = at; var rb = g.GetComponent<Rigidbody>(); if (rb != null) rb.position = at;
                foreach (var u in g.GetComponentsInChildren<UdonSharp.UdonSharpBehaviour>(true)) { UdonSharpEditorUtility.CopyProxyToUdon(u); EditorUtility.SetDirty(u); }
                pool.Pool = new[] { g }; EditorUtility.SetDirty(pool);
                var hg = g.GetComponent<HeldGhost>();
                if (watch != null && hg != null) { var l = (watch.all ?? new HeldGhost[0]).ToList(); if (!l.Contains(hg)) { l.Add(hg); watch.all = l.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch); EditorUtility.SetDirty(watch); } }
                log.Add($"{poolName}: pooled a copy of {orig.name}");
            }
            // its spot: 4 m out from the door, 1.2 m apart sideways, on the ground
            var spotName = "spot_" + poolName; var spot = spotsRoot.Find(spotName); if (spot == null) { spot = new GameObject(spotName).transform; spot.SetParent(spotsRoot, false); }
            var p = door.position + outDir * 4f + side * (k == 0 ? -0.8f : 0.8f) + Vector3.up * 10f;
            if (Physics.Raycast(p, Vector3.down, out var hit, 30f, ~0, QueryTriggerInteraction.Ignore)) p = hit.point; else p.y = Terrain.activeTerrain.SampleHeight(p) + Terrain.activeTerrain.transform.position.y;
            spot.SetPositionAndRotation(p + Vector3.up * 0.35f, Quaternion.LookRotation(outDir));
            int i = P.IndexOf(pool);
            if (i < 0) { P.Add(pool); S.Add(spot); D.Add(Vector3.zero); C.Add(null); }
            else { S[i] = spot; D[i] = Vector3.zero; }
            log.Add($"{poolName}: spot {spot.position:F1}");
            k++;
        }
        sp.pools = P.ToArray(); sp.spots = S.ToArray(); sp.spread = D.ToArray(); sp.counts = C.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(sp); EditorUtility.SetDirty(sp);
        EditorSceneManager.MarkSceneDirty(shed.scene);
        return "[R9FloatPool] " + string.Join("; ", log);
    }
}
