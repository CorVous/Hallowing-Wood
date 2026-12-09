using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-03 14:15 on the lore stills: mushrooms upside down, green thing on the door, more buckets in the cabin, ghost bed.
// In place, idempotent (markers in names), does not save.
public static class R7LoreFix2
{
    [MenuItem("Campsite/Patches/R7LoreFix2")]
    public static string Apply()
    {
        var log = new List<string>();
        var terr = Terrain.activeTerrain;
        // 1 mushrooms: the mesh is cap-down; flip each about its bounds centre and sit its base on the ground
        var ring = GameObject.Find("LoreKit/FairyRing");
        if (ring != null)
        {
            int flipped = 0;
            foreach (var r in ring.transform.Find("mushrooms").GetComponentsInChildren<MeshRenderer>(true))
            {
                var t = r.transform; if (t.name.EndsWith("_up")) continue;
                var c = r.bounds.center;
                t.RotateAround(c, t.right, 180f);
                float gy = terr.SampleHeight(t.position) + terr.transform.position.y;
                t.position += Vector3.up * (gy - 0.01f - r.bounds.min.y);
                t.name += "_up"; flipped++;
            }
            // the dig hole + pile are not mushrooms: undo the x1.8 from R7LoreFix
            int undone = 0;
            foreach (var n in new[] { "hole_big", "pile_big" }) { var t = ring.transform.Find(n); if (t == null) continue; t.localScale /= 1.8f; t.name = n.Replace("_big", ""); undone++; }
            log.Add($"mushrooms flipped cap-up: {flipped}; dig hole/pile scale restored: {undone}");
        }
        // 2 the green thing: the door's polished stainless latch plate mirrors the dock's green light -> dark forged iron
        var door = GameObject.Find("BuildingsKit/PierCabin/CabinDoor");
        if (door != null)
        {
            var iron = AssetDatabase.LoadAssetAtPath<Material>("Assets/Lore/Generated/lore_iron_dark.mat");
            if (iron == null)
            {
                var src = AssetDatabase.LoadAssetAtPath<Material>("Assets/CampfireTent/Generated/cf_k_steel_dark.mat");
                iron = src != null ? new Material(src) : new Material(Shader.Find("Campsite/Prop Fade"));
                iron.name = "lore_iron_dark";
                if (iron.HasProperty("_Color")) iron.color = new Color(0.16f, 0.15f, 0.14f);
                if (iron.HasProperty("_Glossiness")) iron.SetFloat("_Glossiness", 0.25f);
                if (iron.HasProperty("_Metallic")) iron.SetFloat("_Metallic", 0.6f);
                System.IO.Directory.CreateDirectory("Assets/Lore/Generated");
                AssetDatabase.CreateAsset(iron, "Assets/Lore/Generated/lore_iron_dark.mat");
            }
            int swapped = 0;
            foreach (var r in door.GetComponentsInChildren<Renderer>(true))
            {
                var ms = r.sharedMaterials; bool ch = false;
                for (int i = 0; i < ms.Length; i++) if (ms[i] != null && ms[i].name.Contains("Stainless_Steel_Polished")) { ms[i] = iron; ch = true; }
                if (ch) { r.sharedMaterials = ms; swapped++; }
            }
            log.Add($"door latch plate: {swapped} renderer(s) from polished stainless to dark iron");
        }
        // 3 ghost bed: the furniture LOD groups cross-faded (dithered see-through mid-fade); small props don't need it
        int lods = 0;
        foreach (var f in Object.FindObjectsOfType<Transform>(true).Where(t => string.Equals(t.name, "r6furnishings", System.StringComparison.OrdinalIgnoreCase)))
            foreach (var lg in f.GetComponentsInChildren<LODGroup>(true)) { if (lg.fadeMode != LODFadeMode.None) { lg.fadeMode = LODFadeMode.None; lg.animateCrossFading = false; lods++; } }
        log.Add($"furniture LOD groups set to no cross-fade: {lods}");
        // 4 more buckets: every stack becomes 3 high (new empty buckets slide in at the bottom, contents stay on top),
        //   plus a row of empty buckets on the bed
        var bk = GameObject.Find("BuildingsKit/PierCabin/R7Buckets");
        if (bk != null)
        {
            int added = 0; const float H = 0.35f;
            foreach (Transform s in bk.transform)
            {
                var b0 = s.Find("bucket_0"); if (b0 == null) continue;
                int n = s.childCount;
                for (int k = n; k < 3; k++)
                {
                    foreach (Transform c in s) c.localPosition += Vector3.up * H;
                    var g = Object.Instantiate(b0.gameObject, s); g.name = "bucket_x" + k;
                    g.transform.localRotation = b0.localRotation;
                    // the copy of bucket_0 may carry bucket_0's contents: keep only the shell
                    foreach (Transform cc in g.transform.Cast<Transform>().ToList()) if (!(cc.name.StartsWith("body") || cc.name.StartsWith("bail"))) Object.DestroyImmediate(cc.gameObject);
                    g.transform.localPosition = new Vector3(b0.localPosition.x, 0, b0.localPosition.z);
                    added++;
                }
                // re-stack by height: bottom 0, then +H
                var kids = s.Cast<Transform>().OrderBy(c => c.localPosition.y).ToList();
                for (int i = 0; i < kids.Count; i++) kids[i].localPosition = new Vector3(kids[i].localPosition.x, i * H, kids[i].localPosition.z);
                var bc = s.GetComponent<BoxCollider>(); if (bc != null) { bc.size = new Vector3(bc.size.x, kids.Count * H, bc.size.z); bc.center = new Vector3(bc.center.x, kids.Count * H * 0.5f, bc.center.z); }
            }
            // a row on the bed
            var bed = Object.FindObjectsOfType<Transform>(true).FirstOrDefault(t => t.name == "bed" && t.parent != null && string.Equals(t.parent.name, "r6furnishings", System.StringComparison.OrdinalIgnoreCase) && t.GetComponentInParent<Transform>() != null && t.parent.parent != null && t.parent.parent.name == "PierCabin");
            var proto = bk.transform.Cast<Transform>().Select(s => s.Find("bucket_0")).FirstOrDefault(b => b != null);
            if (bed != null && proto != null && bk.transform.Find("BedRow") == null)
            {
                var row = new GameObject("BedRow").transform; row.SetParent(bk.transform, true);
                var rs = bed.GetComponentsInChildren<Renderer>(); var bb = rs[0].bounds; foreach (var r in rs) bb.Encapsulate(r.bounds);
                var axis = bb.size.x > bb.size.z ? Vector3.right : Vector3.forward; float len = Mathf.Max(bb.size.x, bb.size.z);
                int cnt = Mathf.Clamp(Mathf.FloorToInt(len / 0.36f), 2, 6);
                for (int i = 0; i < cnt; i++)
                {
                    var g = Object.Instantiate(proto.gameObject, row); g.name = "bed_bucket_" + i;
                    foreach (Transform cc in g.transform.Cast<Transform>().ToList()) if (!(cc.name.StartsWith("body") || cc.name.StartsWith("bail"))) Object.DestroyImmediate(cc.gameObject);
                    var p = bb.center + axis * ((i + 0.5f) / cnt - 0.5f) * len * 0.85f; p.y = bb.max.y - 0.04f;
                    g.transform.position = p; g.transform.rotation = Quaternion.Euler(0, i * 47f, 0);
                    added++;
                }
            }
            log.Add($"more cabin buckets: {added} added (every stack 3 high, a row on the bed)");
        }
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        return "[R7LoreFix2] " + string.Join("; ", log);
    }
}
