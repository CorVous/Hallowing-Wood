using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// r33 #2 (Cor 12-04 VOD 6:41: "I cannot pick up the rice cooker ... everything in the little supply shack menu should be
// grabbable"). VRChat only grabs a pickup by a collider on the pickup's own GameObject; the rice cooker's only collider
// was its child RiceCookerBox, so a hand or the laser found nothing to take. Every item of every pool on the shack's
// spawner (Supply/Spawner) is checked: a VRCPickup that is on and pickupable, a Rigidbody, and an enabled collider on
// the item itself. An item with none gets a BoxCollider on itself: a copy of its child's solid box where it has one (the
// cooker: RiceCookerBox, up to the rice, so a spoon still dips in), else its renderers' bounds; the item's HeldGhost
// lists it as solid. A missing pickup or rigidbody, or a pickup switched off, is fixed too (logged). The inner tubes
// (InnerTubes) are left alone: their grab colliders are another round's (#4). Idempotent. Does not save.
// Run it after R9Utensils / R9PoolCounts too if those add items (it is quick).
public static class R9Grabbable
{
    static readonly string[] Leave = { "InnerTubes" };

    [MenuItem("Campsite/Patches/R9Grabbable (every shack item grabbable)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        var log = new List<string>();
        var spawner = GameObject.Find("BuildingsKit/Woodshed/Supply/Spawner")?.GetComponent<ShackSpawner>();
        if (spawner == null) return "[R9Grabbable] no Supply/Spawner";
        UdonSharpEditorUtility.CopyUdonToProxy(spawner);
        int items = 0, ok = 0, boxed = 0, other = 0;
        var fixedNames = new Dictionary<string, int>();
        foreach (var pool in spawner.pools ?? new VRCObjectPool[0])
        {
            if (pool == null) continue;
            if (Leave.Contains(pool.name)) { log.Add($"{pool.name}: left alone (#4 is another round's)"); continue; }
            foreach (var g in pool.Pool ?? new GameObject[0])
            {
                if (g == null) continue;
                items++;
                bool changed = false;
                var pk = g.GetComponent<VRCPickup>();
                if (pk == null) { log.Add($"WARNING {pool.name}/{g.name}: no VRCPickup: added one"); pk = g.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = Words(pool.name); other++; changed = true; }
                if (!pk.enabled || !pk.pickupable) { pk.enabled = true; pk.pickupable = true; log.Add($"{pool.name}/{g.name}: pickup was off: on"); other++; changed = true; EditorUtility.SetDirty(pk); }
                var rb = g.GetComponent<Rigidbody>();
                if (rb == null) { rb = g.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false; rb.interpolation = RigidbodyInterpolation.Interpolate; log.Add($"WARNING {pool.name}/{g.name}: no Rigidbody: a kinematic one added"); other++; changed = true; }
                bool rootCol = g.GetComponents<Collider>().Any(c => c.enabled);
                if (!rootCol)
                {
                    var bc = g.AddComponent<BoxCollider>();
                    var child = g.GetComponentsInChildren<BoxCollider>(true).Where(c => c != bc && c.transform != g.transform && !c.isTrigger && c.enabled).OrderByDescending(c => Vector3.Scale(c.size, c.transform.lossyScale).sqrMagnitude).FirstOrDefault();
                    string from;
                    if (child != null) { CopyBox(g.transform, child, bc); from = "its " + child.name; }
                    else { var b = RendBounds(g.transform); bc.center = b.center; bc.size = b.size; from = "its renderers"; }
                    bc.isTrigger = false;
                    var hg = g.GetComponent<HeldGhost>();
                    if (hg != null)
                    {
                        UdonSharpEditorUtility.CopyUdonToProxy(hg);
                        var solid = (hg.solid ?? new Collider[0]).Where(c => c != null).ToList();
                        if (!solid.Contains(bc)) { solid.Add(bc); hg.solid = solid.ToArray(); UdonSharpEditorUtility.CopyProxyToUdon(hg); EditorUtility.SetDirty(hg); }
                    }
                    boxed++; changed = true;
                    string key = pool.name + " (box from " + from + ")"; fixedNames[key] = fixedNames.TryGetValue(key, out int n) ? n + 1 : 1;
                }
                if (changed) EditorUtility.SetDirty(g); else ok++;
            }
        }
        foreach (var kv in fixedNames) log.Add($"{kv.Key}: {kv.Value} given a BoxCollider on the item itself");
        EditorSceneManager.MarkSceneDirty(spawner.gameObject.scene);
        return $"[R9Grabbable] {items} pooled items checked: {ok} fine, {boxed} given a collider on themselves, {other} other fixes\n  " + string.Join("\n  ", log);
    }

    // the child box in the item's own space (a box turned only about up keeps its size when it is square in x/z,
    // as the cooker's is; otherwise the box around its corners)
    static void CopyBox(Transform root, BoxCollider src, BoxCollider dst)
    {
        var m = root.worldToLocalMatrix * src.transform.localToWorldMatrix;
        var c = m.MultiplyPoint3x4(src.center);
        var rel = Quaternion.Inverse(root.rotation) * src.transform.rotation;
        var ls = src.transform.lossyScale; var rs = root.lossyScale;
        var size = new Vector3(src.size.x * ls.x / rs.x, src.size.y * ls.y / rs.y, src.size.z * ls.z / rs.z);
        bool yawOnly = Mathf.Abs((rel * Vector3.up).y) > 0.999f;
        if (yawOnly && Mathf.Abs(size.x - size.z) < 0.002f) { dst.center = c; dst.size = size; return; }
        var e = src.size * 0.5f; var b = new Bounds(c, Vector3.zero);
        for (int k = 0; k < 8; k++) b.Encapsulate(m.MultiplyPoint3x4(src.center + new Vector3((k & 1) == 0 ? -e.x : e.x, (k & 2) == 0 ? -e.y : e.y, (k & 4) == 0 ? -e.z : e.z)));
        dst.center = b.center; dst.size = b.size;
    }

    static Bounds RendBounds(Transform root)
    {
        var b = new Bounds(); bool any = false;
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            var r = mf.GetComponent<MeshRenderer>(); if (r == null || mf.sharedMesh == null) continue;
            var m = root.worldToLocalMatrix * mf.transform.localToWorldMatrix; var mb = mf.sharedMesh.bounds;
            for (int k = 0; k < 8; k++)
            {
                var p = m.MultiplyPoint3x4(new Vector3((k & 1) == 0 ? mb.min.x : mb.max.x, (k & 2) == 0 ? mb.min.y : mb.max.y, (k & 4) == 0 ? mb.min.z : mb.max.z));
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
            }
        }
        if (!any) b = new Bounds(new Vector3(0, 0.05f, 0), Vector3.one * 0.1f);
        return b;
    }

    static string Words(string n) => System.Text.RegularExpressions.Regex.Replace(n, "(?<=[a-z])(?=[A-Z])", " ");
}
