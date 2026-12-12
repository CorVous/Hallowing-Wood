using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Components;
using VRCLightVolumes;
using Object = UnityEngine.Object;

// Cor 12-12 (after the admin-free upload): "remove the lantern that comes with the tent ... make it so that any lantern
// can be hung in the tent". Applied IN PLACE to the open scene; does not save it. Idempotent.
//   Tent lanterns  each kit's own lantern (TentPart kind 9) leaves the kit's parallel part lists (homeParts, homePos,
//                  homeRot, homeKinematic, kitPos, kitRot), its point light leaves CampLights.lights (+ baseIntensity,
//                  alwaysOn) and the LightVolumeManager, its ItemSync leaves its chunk, then it is deleted. Any other
//                  scene reference to it is logged (none expected).
//   Hooks          CampLights.tents = every TentManager (CampLantern.OnDrop hangs a camp lantern on a standing tent's hook).
//   Mugs           Audit (): the mugs' pickup/body/sync setup, odd ones out logged, for "one mug that doesn't adhere to
//                  physics when all the rest do".
public static class R12Tent
{
    static List<string> log;

    public static string Apply()
    {
        log = new List<string>();
        var tents = Object.FindObjectsOfType<TentManager>(true);
        var cl = Object.FindObjectOfType<CampLights>(true);
        var lvm = Object.FindObjectOfType<LightVolumeManager>(true);
        int gone = 0;
        foreach (var tm in tents)
        {
            if (tm.homeParts == null) continue;
            int k = System.Array.FindIndex(tm.homeParts, p => p != null && p.kind == 9);
            if (k < 0) continue;
            var lamp = tm.homeParts[k];
            Undo.RecordObject(tm, "R12");
            tm.homeParts = Drop(tm.homeParts, k); tm.homePos = Drop(tm.homePos, k); tm.homeRot = Drop(tm.homeRot, k);
            tm.homeKinematic = Drop(tm.homeKinematic, k); tm.kitPos = Drop(tm.kitPos, k); tm.kitRot = Drop(tm.kitRot, k);
            EditorUtility.SetDirty(tm);
            var pls = lamp.GetComponentsInChildren<PointLightVolumeInstance>(true);
            if (cl != null && cl.lights != null)
            {
                Undo.RecordObject(cl, "R12");
                for (int i = cl.lights.Length - 1; i >= 0; i--)
                    if (cl.lights[i] != null && pls.Contains(cl.lights[i]))
                    {
                        cl.lights = Drop(cl.lights, i); cl.baseIntensity = Drop(cl.baseIntensity, i); cl.alwaysOn = Drop(cl.alwaysOn, i);
                    }
                EditorUtility.SetDirty(cl);
            }
            if (lvm != null && lvm.PointLightVolumeInstances != null)
            {
                Undo.RecordObject(lvm, "R12");
                lvm.PointLightVolumeInstances = lvm.PointLightVolumeInstances.Where(p => p != null && !pls.Contains(p)).ToArray();
                EditorUtility.SetDirty(lvm);
            }
            var isync = lamp.GetComponent<ItemSync>();
            if (isync != null && isync.chunk != null && isync.chunk.items != null)
            {
                Undo.RecordObject(isync.chunk, "R12");
                for (int i = 0; i < isync.chunk.items.Length; i++) if (isync.chunk.items[i] == isync) isync.chunk.items[i] = null;
                EditorUtility.SetDirty(isync.chunk);
            }
            Refs(lamp.gameObject);
            Undo.DestroyObjectImmediate(lamp.gameObject);
            gone++;
        }
        log.Add($"tent lanterns deleted: {gone} of {tents.Length} kits");
        if (cl != null)
        {
            Undo.RecordObject(cl, "R12");
            cl.tents = tents.OrderBy(t => t.transform.root.name).ThenBy(t => t.name).ToArray();
            EditorUtility.SetDirty(cl);
            log.Add($"CampLights.tents = {cl.tents.Length}");
        }
        var lanterns = Object.FindObjectsOfType<CampLantern>(true);
        log.Add($"camp lanterns: {lanterns.Length}, no master: {lanterns.Count(l => l.master == null)}, no body: {lanterns.Count(l => l.body == null)}, no ItemSync: {lanterns.Count(l => l.GetComponent<ItemSync>() == null)}");
        Audit();
        string path = "D:/VRChat Worlds/Campsite/mech/r12/R12Tent_log.txt";
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
        System.IO.File.WriteAllLines(path, log);
        return string.Join("\n", log);
    }

    static T[] Drop<T>(T[] a, int i)
    {
        if (a == null || i >= a.Length) return a;
        var l = a.ToList(); l.RemoveAt(i); return l.ToArray();
    }

    // every other scene component that still points at the lamp or anything under it
    static void Refs(GameObject lamp)
    {
        var mine = new HashSet<Object>(lamp.GetComponentsInChildren<Component>(true).Cast<Object>());
        foreach (Transform t in lamp.GetComponentsInChildren<Transform>(true)) mine.Add(t.gameObject);
        foreach (var c in Object.FindObjectsOfType<MonoBehaviour>(true))
        {
            if (c == null || c.transform.IsChildOf(lamp.transform)) continue;
            var so = new SerializedObject(c); var p = so.GetIterator();
            while (p.Next(true))
                if (p.propertyType == SerializedPropertyType.ObjectReference && p.objectReferenceValue != null && mine.Contains(p.objectReferenceValue))
                    log.Add($"  ref: {Path(c.transform)} {c.GetType().Name}.{p.propertyPath} -> {lamp.name}");
        }
    }

    public static string Audit()
    {
        if (log == null) log = new List<string>();
        var mugs = Object.FindObjectsOfType<VRCPickup>(true).Where(p => p.name.ToLower().Contains("mug")).ToList();
        string Sig(VRCPickup p)
        {
            var rb = p.GetComponent<Rigidbody>();
            var comps = string.Join(",", p.GetComponents<Component>().Select(c => c is UdonSharp.UdonSharpBehaviour u ? u.GetType().Name : c.GetType().Name).Where(n => n != "UdonBehaviour"));
            return $"{comps} | rb {(rb == null ? "none" : $"kin {rb.isKinematic} grav {rb.useGravity} mass {rb.mass:F2} cons {rb.constraints}")} | layer {p.gameObject.layer} | cols {string.Join(",", p.GetComponentsInChildren<Collider>(true).Select(c => c.GetType().Name + (c.isTrigger ? "(t)" : "") + (c.enabled ? "" : "(off)")))} | sync {(p.GetComponent<ItemSync>()?.chunk != null ? "chunk" : "nochunk")}";
        }
        var groups = mugs.GroupBy(Sig).OrderByDescending(g => g.Count()).ToList();
        log.Add($"mugs: {mugs.Count} pickups, {groups.Count} setups");
        foreach (var g in groups) log.Add($"  x{g.Count()}: {g.Key}\n     e.g. {string.Join("; ", g.Take(6).Select(p => Path(p.transform) + " @" + p.transform.position.ToString("F1") + (p.gameObject.activeInHierarchy ? "" : " (off)")))}");
        return string.Join("\n", log);
    }

    static string Path(Transform t) { var s = t.name; while (t.parent != null) { t = t.parent; s = t.name + "/" + s; } return s; }
}

public static class R12Mug
{
    public static string Find()
    {
        var log = new System.Collections.Generic.List<string>();
        string P(Transform t) { var s = t.name; while (t.parent != null) { t = t.parent; s = t.name + "/" + s; } return s; }
        foreach (var mf in Object.FindObjectsOfType<MeshFilter>(true))
        {
            var m = mf.sharedMesh; if (m == null) continue;
            string n = (m.name + " " + mf.name).ToLower();
            if (!n.Contains("mug") && !n.Contains("cup")) continue;
            var pk = mf.GetComponentInParent<VRC.SDK3.Components.VRCPickup>(true);
            var rb = mf.GetComponentInParent<Rigidbody>(true);
            var isync = mf.GetComponentInParent<ItemSync>(true);
            log.Add($"{P(mf.transform)} mesh {m.name} @{mf.transform.position:F1} active {mf.gameObject.activeInHierarchy} | pickup {(pk != null ? P(pk.transform) : "none")} | rb {(rb == null ? "none" : $"kin {rb.isKinematic} grav {rb.useGravity}")} | sync {(isync == null ? "none" : (isync.chunk != null ? isync.chunk.name + "#" + isync.slot : "nochunk"))}");
        }
        var chunked = Object.FindObjectsOfType<ItemSync>(true);
        log.Add($"ItemSync total {chunked.Length}, with chunk {chunked.Count(x => x.chunk != null)}");
        System.IO.File.WriteAllLines("D:/VRChat Worlds/Campsite/mech/r12/mugs.txt", log);
        return string.Join("\n", log);
    }
}

