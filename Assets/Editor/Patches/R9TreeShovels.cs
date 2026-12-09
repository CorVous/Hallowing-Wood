using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

// Cor 12-03: "Can you rest a shovel on the side of 3 of the trees that have the buckets?"
// Copies LoreKit/Shovel (FireShovel + HeldGhost + VRCPickup/ObjectSync, digs every DigSite) three times into
// LoreKit/TreeShovels, each leaning on its bucket tree's trunk round to the side (clear of the mound under the bucket):
// blade tip on the ground, handle top resting on the bark. Held still by DigLoot (kinematic) until first picked up and
// dropped. Added to the PickupGroundWatch list. Idempotent: LoreKit/TreeShovels is rebuilt. Does not save.
public static class R9TreeShovels
{
    static readonly int[] Buckets = { 3, 9, 14 };
    const float Tilt = 17f;      // from vertical

    // distance from the trunk axis to the bark along od at height y (rays from 4 m out); falls back to r
    static float Bark(List<MeshCollider> cols, Vector3 ctr, Vector3 od, float y, float r)
    {
        var o = new Vector3(ctr.x, y, ctr.z) + od * 4f; float best = r;
        bool hit = false; float far = 0f;
        foreach (var mc in cols)
            if (mc.Raycast(new Ray(o, -od), out var h, 4f)) { float d = 4f - h.distance; if (!hit || d > far) { far = d; hit = true; } }
        return hit ? far : best;
    }

    public static string Apply()
    {
        var log = new List<string>();
        var lore = GameObject.Find("LoreKit"); if (lore == null) return "no LoreKit";
        var src = lore.transform.Find("Shovel"); if (src == null) return "no LoreKit/Shovel to copy";
        var old = lore.transform.Find("TreeShovels"); if (old != null) Object.DestroyImmediate(old.gameObject);
        var box = new GameObject("TreeShovels").transform; box.SetParent(lore.transform, false);
        var terrain = Terrain.activeTerrain != null ? Terrain.activeTerrain : Object.FindObjectOfType<Terrain>();
        var forest = GameObject.Find("Forest");
        var made = new List<HeldGhost>();

        // shovel extent along its local Z (blade +Z), from the model's vertices
        var mf = src.GetComponentsInChildren<MeshFilter>(true).First(m => m.name == "kit_shovel");
        var toG = src.worldToLocalMatrix * mf.transform.localToWorldMatrix;
        float zMin = float.MaxValue, zMax = float.MinValue, yMin = float.MaxValue;
        foreach (var v in mf.sharedMesh.vertices) { var p = toG.MultiplyPoint3x4(v); zMin = Mathf.Min(zMin, p.z); zMax = Mathf.Max(zMax, p.z); yMin = Mathf.Min(yMin, p.y); }
        float L = zMax - zMin, s = Mathf.Sin(Tilt * Mathf.Deg2Rad), c = Mathf.Cos(Tilt * Mathf.Deg2Rad);

        foreach (int k in Buckets)
        {
            var hb = lore.transform.Find($"TreeBuckets/HungBucket_{k:00}");
            if (hb == null) { log.Add($"bucket {k:00} missing"); continue; }
            // its tree: the nearest Forest tree collider capsule
            CapsuleCollider best = null; float bd = 9f;
            foreach (Transform t in forest.transform)
            {
                var tcT = t.Find(CampsiteTreeColliders.ChildName); var tc = tcT != null ? tcT.GetComponent<CapsuleCollider>() : null;
                if (tc == null) continue;
                var cc = tc.transform.TransformPoint(tc.center);
                float d = Vector2.Distance(new Vector2(cc.x, cc.z), new Vector2(hb.position.x, hb.position.z));
                if (d < bd) { bd = d; best = tc; }
            }
            if (best == null) { log.Add($"bucket {k:00}: no tree"); continue; }
            var ctr = best.transform.TransformPoint(best.center);
            float r = best.radius * Mathf.Max(Mathf.Abs(best.transform.lossyScale.x), Mathf.Abs(best.transform.lossyScale.z));
            var bdir = hb.position - ctr; bdir.y = 0; bdir.Normalize();
            // the bark (LOD0, root flare included): temporary MeshColliders, rays in toward the trunk's axis
            var tree = best.transform.parent; var temp = new List<MeshCollider>();
            var lods = tree.GetComponent<LODGroup>().GetLODs();
            foreach (var rr in lods[0].renderers) { var tmf = rr != null ? rr.GetComponent<MeshFilter>() : null; if (tmf == null || tmf.sharedMesh == null) continue; var mc = tmf.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = tmf.sharedMesh; temp.Add(mc); }
            Physics.SyncTransforms();
            float groundC = terrain.SampleHeight(ctr) + terrain.transform.position.y;
            float bestGap = float.MaxValue, bestA = 0, bestXTop = 0; Vector3 bestOut = Vector3.zero;
            float Ht = L * c;                                   // handle top height over the foot
            foreach (float a in new[] { 75f, 95f, 115f, 135f, 155f, -75f, -95f, -115f, -135f, -155f })
            {
                var od = Quaternion.Euler(0, a, 0) * bdir;
                float need = 0f, rTop = 0f;
                for (int i = 0; i <= 12; i++)
                {
                    float y = Ht * i / 12f;
                    float R = Bark(temp, ctr, od, groundC + 0.02f + y, r);
                    need = Mathf.Max(need, R + 0.035f - (Ht - y) * s / c);   // the line from foot to top stays 3.5 cm off the bark
                    if (i == 12) rTop = R;
                }
                float gap = need - rTop;                        // how far the top stands off the bark (0.035 = touching)
                if (gap < bestGap) { bestGap = gap; bestA = a; bestXTop = need; bestOut = od; }
            }
            foreach (var mc in temp) Object.DestroyImmediate(mc);
            var outDir = bestOut;
            float df = bestXTop + L * s;
            var foot = ctr + outDir * df; foot.y = terrain.SampleHeight(foot) + terrain.transform.position.y + 0.01f;
            var zAxis = (-Vector3.up * c + outDir * s).normalized;
            var rot = Quaternion.LookRotation(zAxis, outDir);   // blade face looks outward
            var pos = foot - zAxis * zMax;
            log.Add($"  {tree.name}: side {bestA:F0} deg from the bucket, top {bestGap - 0.035f:F3} m off the bark at the handle (rests lower on the flare if > 0)");

            var g = Object.Instantiate(src.gameObject, box); g.name = $"Shovel_{k:00}";
            g.transform.SetPositionAndRotation(pos, rot);
            var rb = g.GetComponent<Rigidbody>(); if (rb != null) rb.isKinematic = true;
            var loot = g.GetComponent<DigLoot>(); if (loot == null) loot = g.AddUdonSharpComponent<DigLoot>();
            loot.home = pos; loot.homeReach = 0.08f;
            UdonSharpEditorUtility.CopyProxyToUdon(loot); EditorUtility.SetDirty(loot);
            foreach (var fs in g.GetComponents<FireShovel>()) { UdonSharpEditorUtility.CopyProxyToUdon(fs); EditorUtility.SetDirty(fs); }
            var hg = g.GetComponent<HeldGhost>(); if (hg != null) made.Add(hg);
            var top = pos + zAxis * zMin; var tf = top - ctr; tf.y = 0;
            log.Add($"Shovel_{k:00} on {best.transform.parent.name} r {r:F2}: foot {foot}, handle top {top.y - foot.y:F2} m up at {tf.magnitude - r:F3} m off the trunk surface");
        }

        // the ground watch list
        var watchGo = GameObject.Find(CampsiteInteract.WatchName);
        var watch = watchGo != null ? watchGo.GetComponent<HeldGhost>() : null;
        if (watch != null)
        {
            var list = (watch.all ?? new HeldGhost[0]).Where(h => h != null).ToList();
            foreach (var hg in made) { hg.terrain = watch.terrain; hg.terrainMask = watch.terrainMask; hg.groundMask = watch.groundMask; UdonSharpEditorUtility.CopyProxyToUdon(hg); EditorUtility.SetDirty(hg); if (!list.Contains(hg)) list.Add(hg); }
            watch.all = list.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(watch); EditorUtility.SetDirty(watch);
            log.Add($"watch list now {watch.all.Length}");
        }
        else log.Add("WARNING no PickupGroundWatch");
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(lore.scene);
        return string.Join("\n", log);
    }
}
