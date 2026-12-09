using System.Linq;
using UnityEditor;
using UnityEngine;

// Cor 12-06: "why is there a cart on the bus?" R9CartSpread stood cart 2 on the nearest flat open spot by the bus stop,
// and the bus roof counted as flat ground. If cart 2 stands over the shuttle bus, it is moved to the nearest flat open
// spot around the bus stop that is clear of the bus by 2.5 m and has its wheels on the terrain or the road (within
// 0.6 m of the terrain height). Idempotent: a cart not over the bus stays.
public static class R10CartOffBus
{
    public static string Apply()
    {
        var bus = GameObject.Find("ShuttleBus");
        var spot = GameObject.Find("LightsKit/TeleportSpots/Bus stop");
        var cc = Object.FindObjectsOfType<CampCart>(true).FirstOrDefault(c => c.cart != null && c.cart.name == "PH_wagon_2");
        var terrain = Terrain.activeTerrain ?? Object.FindObjectOfType<Terrain>();
        if (bus == null || spot == null || cc == null || terrain == null) return "missing bus, bus stop, cart 2 or terrain";
        var b = new Bounds(bus.transform.position, Vector3.zero);
        foreach (var r in bus.GetComponentsInChildren<Renderer>()) b.Encapsulate(r.bounds);
        var root = cc.cart; var handle = cc.transform;
        bool Over(Vector3 p, float pad) => p.x > b.min.x - pad && p.x < b.max.x + pad && p.z > b.min.z - pad && p.z < b.max.z + pad;
        if (!Over(root.position, 0.5f)) return $"cart 2 is not over the bus (at {root.position}), left alone";
        var own = root.GetComponentsInChildren<Collider>(true).Concat(handle.GetComponentsInChildren<Collider>(true)).ToArray();
        Vector3 fwd = root.forward; fwd.y = 0; fwd.Normalize();
        Vector3 oldPos = root.position; Quaternion oldRot = root.rotation;
        Vector3 tgt = spot.transform.position;
        for (float r = 4f; r <= 30f; r += 1.5f)
            for (int a = 0; a < 24; a++)
            {
                float th = a * Mathf.PI * 2f / 24f; var p = tgt + new Vector3(Mathf.Cos(th), 0, Mathf.Sin(th)) * r;
                if (Over(p, 2.5f) || R9Place.InWater(p.x, p.z)) continue;
                if (!R9CartFleet.Stand(root, cc, p, fwd, own, out _)) continue;
                float ty = terrain.SampleHeight(root.position) + terrain.transform.position.y;
                if (root.position.y - cc.wheelRadius - ty > 0.6f) continue;   // standing on something built (the bus), not the ground
                if (Over(root.position, 2.5f)) continue;
                if (!R9CartFleet.Clear(root, own, out _)) continue;
                handle.SetPositionAndRotation(root.TransformPoint(cc.gripLocal), root.rotation);
                EditorUtility.SetDirty(root); EditorUtility.SetDirty(handle);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
                return $"cart 2 moved off the bus to ({root.position.x:F1}, {root.position.y:F2}, {root.position.z:F1}), {r:F1} m from the bus stop";
            }
        root.SetPositionAndRotation(oldPos, oldRot);
        return "WARNING cart 2: no clear ground spot near the bus stop, left where it was";
    }
}
