using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// Read-only scene facts for the round 33 fixes (run through R33Batch: "R33Query.Info"). Writes nothing.
public static class R33Query
{
    static string P(Transform t) { var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }

    public static string Info()
    {
        var sb = new StringBuilder();
        var kit = GameObject.Find("BuildingsKit");
        if (kit != null)
            foreach (Transform hut in kit.transform)
            {
                sb.AppendLine("HUT " + hut.name + " at " + hut.position.ToString("F1"));
                foreach (Transform c in hut) sb.AppendLine("  " + c.name + (c.gameObject.activeSelf ? "" : " (off)") + " kids " + c.childCount);
                foreach (var t in hut.GetComponentsInChildren<Transform>(true))
                {
                    var n = t.name.ToLowerInvariant();
                    if (t.parent != null && (t.parent.name.ToLowerInvariant().Contains("furnish") || n.Contains("chair") || n.Contains("logs") || n.StartsWith("axe") || n.StartsWith("firewoodset") || n.Contains("bucket") || n.Contains("post")))
                    {
                        var cols = t.GetComponents<Collider>();
                        sb.AppendLine("    - " + P(t) + " layer " + t.gameObject.layer + " cols " + string.Join(",", cols.Select(c => c.GetType().Name + (c.isTrigger ? "(trig)" : ""))) + " kidsCols " + t.GetComponentsInChildren<Collider>(true).Length + (t.gameObject.activeInHierarchy ? "" : " OFF"));
                    }
                }
            }
        // buckets / posts in the lore kit near huts
        foreach (var t in Object.FindObjectsOfType<Transform>(true))
        {
            var n = t.name.ToLowerInvariant();
            if ((n.Contains("post") && t.root.name == "LoreKit") || (t.name.StartsWith("Dig_") && t.root.name == "LoreKit"))
                sb.AppendLine("LORE " + P(t) + " at " + t.position.ToString("F2") + " kids " + t.childCount);
        }
        // bridges
        foreach (var t in Object.FindObjectsOfType<Transform>(true).Where(t => t.name.ToLowerInvariant().Contains("bridge") && t.parent != null && !t.parent.name.ToLowerInvariant().Contains("bridge")))
        {
            sb.AppendLine("BRIDGE " + P(t) + " at " + t.position.ToString("F1") + " cols: " + string.Join(", ", t.GetComponentsInChildren<Collider>(true).Take(12).Select(c => c.name + ":" + c.GetType().Name + (c is MeshCollider mc && mc.sharedMesh != null ? "(" + mc.sharedMesh.name + " v" + mc.sharedMesh.vertexCount + (mc.convex ? " convex" : "") + ")" : "") + " L" + c.gameObject.layer)));
        }
        // counselor
        foreach (var b in Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b != null && b.GetType().Name == "CampCounselor")) sb.AppendLine("COUNSELOR " + P(b.transform));
        return sb.ToString();
    }

    // re-type network ID pairs whose object's synced types changed (mech/r10/fix_nid.cs), then run the SDK's own
    // AssignSceneNetworkIDs preprocess (what a build does first) and report what it said
    public static string Nid()
    {
        var sb = new StringBuilder();
        var d = VRC.SDKBase.VRC_SceneDescriptor.Instance;
        var t = typeof(VRC.SDKBase.Network.NetworkIDAssignment);
        var getTypes = t.GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).First(m => m.Name == "GetSerializedTypes" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(GameObject));
        int fixedN = 0, before = d.NetworkIDCollection.Count;
        for (int i = 0; i < d.NetworkIDCollection.Count; i++)
        {
            var p = d.NetworkIDCollection[i]; if (p.gameObject == null) continue;
            var now = (System.Collections.Generic.List<string>)getTypes.Invoke(null, new object[] { p.gameObject });
            if (p.SerializedTypeNames != null && now.SequenceEqual(p.SerializedTypeNames)) continue;
            d.NetworkIDCollection[i] = new VRC.SDKBase.Network.NetworkIDPair { gameObject = p.gameObject, ID = p.ID, SerializedTypeNames = now };
            fixedN++; if (fixedN <= 20) sb.AppendLine("  retyped " + P(p.gameObject.transform));
        }
        EditorUtility.SetDirty(d);
        sb.AppendLine($"{fixedN} ids re-typed of {before}");
        System.Type cb = null;
        foreach (var a in System.AppDomain.CurrentDomain.GetAssemblies()) { try { cb = a.GetTypes().FirstOrDefault(x => x.Name == "AssignSceneNetworkIDs"); } catch { } if (cb != null) break; }
        if (cb == null) { sb.AppendLine("no AssignSceneNetworkIDs type"); return sb.ToString(); }
        var inst = System.Activator.CreateInstance(cb);
        var m = cb.GetMethods().FirstOrDefault(x => x.Name == "OnBuildRequested" || x.Name == "OnPreprocessScene");
        sb.AppendLine("callback " + cb.FullName + " methods: " + string.Join(",", cb.GetMethods().Select(x => x.Name).Distinct()));
        if (m != null)
        {
            var ps = m.GetParameters();
            object[] args = ps.Length == 1 && ps[0].ParameterType == typeof(UnityEngine.SceneManagement.Scene) ? new object[] { d.gameObject.scene }
                          : ps.Length == 1 ? new object[] { System.Enum.ToObject(ps[0].ParameterType, 1) } : new object[0];
            var r = m.Invoke(inst, args);
            sb.AppendLine(m.Name + " -> " + r + "; ids now " + d.NetworkIDCollection.Count);
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(d.gameObject.scene);
        return sb.ToString();
    }

    // stills for Cor: each (object path, eye offset in the object's own frame scaled to metres, look offset)
    static string R33P(Transform t) => P(t);
    public static string Shots()
    {
        var jobs = new (string path, Vector3 eye, string file)[] {
            ("LightsKit/TeleportSpots/Bus stop/TeleportBoard", new Vector3(0, 0.1f, -1.1f), "map_bus"),
            ("StageCamp/Chalkboard/standing_chalkboard_01/Face_0", new Vector3(0, 0.3f, -1.6f), "chalkboard"), ("StageCamp/Chalkboard/standing_chalkboard_01/Face_0", new Vector3(0, 0.3f, 1.6f), "chalkboard_b"),
            ("PH_wagon_3", new Vector3(2.6f, 2.0f, 2.8f), "cart_wood"),
            ("BuildingsKit/Woodshed/Supply/Board", new Vector3(0, 0.1f, -1.5f), "shack_board"),
            ("VolumeKit/VolumeBoard", new Vector3(0, 1.3f, -1.6f), "volume"),
        };
        var outs = new List<string>();
        foreach (var tx in Object.FindObjectsOfType<UnityEngine.UI.Text>(true).Where(t => t.transform.root.name == "StageCamp" && R33P(t.transform).Contains("Chalkboard"))) { tx.text = "Welcome, campers! Dinner at the fire 7 pm"; outs.Add("chalk text " + tx.name + " font " + (tx.font ? tx.font.name : "-")); }
        if (System.Environment.GetCommandLineArgs().Contains("-r33nomat")) foreach (var tx in Object.FindObjectsOfType<UnityEngine.UI.Text>(true).Where(t => R33P(t.transform).Contains("Chalkboard"))) tx.material = null;
        if (System.Environment.GetCommandLineArgs().Contains("-r33arial")) foreach (var tx in Object.FindObjectsOfType<UnityEngine.UI.Text>(true).Where(t => R33P(t.transform).Contains("Chalkboard"))) tx.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        foreach (var tx in Object.FindObjectsOfType<UnityEngine.UI.Text>(true).Where(t => R33P(t.transform).Contains("Chalkboard"))) { tx.text = "Welcome, campers! Dinner at the fire 7 pm"; EditorUtility.SetDirty(tx); tx.SetAllDirty(); var gen = tx.cachedTextGenerator; tx.font.RequestCharactersInTexture(tx.text, tx.fontSize); outs.Add("verts " + tx.cachedTextGeneratorForLayout.GetPreferredWidth(tx.text, tx.GetGenerationSettings(((RectTransform)tx.transform).rect.size)) + " sz " + tx.fontSize + " best " + tx.resizeTextForBestFit + " ovf " + tx.horizontalOverflow + "/" + tx.verticalOverflow + " text='" + tx.text + "'"); }
        Canvas.ForceUpdateCanvases();
        if (System.Environment.GetCommandLineArgs().Contains("-r33noboard")) foreach (var r in Object.FindObjectsOfType<MeshRenderer>(true).Where(r => r.name == "standing_chalkboard_01")) r.enabled = false;
        foreach (var tx in Object.FindObjectsOfType<UnityEngine.UI.Text>(true).Where(t => R33P(t.transform).Contains("Chalkboard"))) {
            var cam0 = tx.transform.position - tx.transform.forward * 1.5f; var dir = (tx.transform.TransformPoint(((RectTransform)tx.transform).rect.center) - cam0);
            var hits = Physics.RaycastAll(cam0, dir.normalized, dir.magnitude + 0.5f); outs.Add("ray to text centre " + dir.magnitude.ToString("F3") + " hits " + string.Join(",", hits.Select(h => h.collider.name + "@" + h.distance.ToString("F3"))));
            var mm = tx.GetComponentsInParent<UnityEngine.UI.Mask>(true).Length + tx.GetComponentsInParent<UnityEngine.UI.RectMask2D>(true).Length; outs.Add("masks " + mm + " canvasGroup alpha " + string.Join(",", tx.GetComponentsInParent<CanvasGroup>(true).Select(g => g.alpha)));
        }
        foreach (var j in jobs)
        {
            var g = GameObject.Find(j.path);
            if (g == null) { var all = Object.FindObjectsOfType<Transform>(true).FirstOrDefault(t => t.name == j.path.Split('/').Last()); g = all != null ? all.gameObject : null; }
            if (g == null) { outs.Add("missing " + j.path); continue; }
            var rs = g.GetComponentsInChildren<Renderer>(true).Where(r => r.enabled).ToArray();
            Bounds b = rs.Length > 0 ? rs[0].bounds : new Bounds(g.transform.position, Vector3.one); foreach (var r in rs) b.Encapsulate(r.bounds);
            var go = new GameObject("ShotCam"); var cam = go.AddComponent<Camera>(); cam.nearClipPlane = 0.02f; cam.fieldOfView = 55;
            var rt = new RenderTexture(1200, 900, 24); cam.targetTexture = rt;
            Vector3 eye = g.transform.position + g.transform.right * j.eye.x + Vector3.up * j.eye.y + g.transform.forward * j.eye.z;
            // boards face -forward or +forward: look from the side that sees the canvas
            cam.transform.position = eye; cam.transform.LookAt(b.center);
            cam.Render(); cam.Render();
            RenderTexture.active = rt; var tex = new Texture2D(1200, 900, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1200, 900), 0, 0); tex.Apply();
            System.IO.File.WriteAllBytes("D:/VRChat Worlds/Campsite/mech/r33/shot_" + j.file + ".png", tex.EncodeToPNG());
            RenderTexture.active = null; cam.targetTexture = null; Object.DestroyImmediate(rt); Object.DestroyImmediate(go); Object.DestroyImmediate(tex);
            outs.Add(j.file + " ok");
        }
        return string.Join(" | ", outs);
    }

    public static string Chalk()
    {
        var sb = new StringBuilder();
        foreach (var tx in Object.FindObjectsOfType<UnityEngine.UI.Text>(true).Where(t => P(t.transform).Contains("Chalkboard")))
        {
            var c = tx.canvas; var rt = (RectTransform)tx.transform;
            sb.AppendLine(P(tx.transform) + " active " + tx.gameObject.activeInHierarchy + " enabled " + tx.enabled + " col " + tx.color + " size " + tx.fontSize + " rect " + rt.rect + " lossy " + rt.lossyScale.ToString("F5")
                + " pos " + rt.position.ToString("F3") + " fwd " + rt.forward.ToString("F2") + " mat " + (tx.material ? tx.material.name + " q" + tx.material.renderQueue + " sh " + tx.material.shader.name : "-")
                + " canvas " + (c ? c.name + " mode " + c.renderMode + " en " + c.enabled + " sort " + c.sortingOrder : "none"));
        }
        foreach (var r in Object.FindObjectsOfType<Renderer>(true).Where(r => P(r.transform).Contains("Chalkboard")))
            sb.AppendLine("R " + P(r.transform) + " b " + r.bounds.center.ToString("F3") + " " + r.bounds.size.ToString("F3") + " mats " + string.Join(",", r.sharedMaterials.Where(m => m).Select(m => m.name + " q" + m.renderQueue)));
        return sb.ToString();
    }
}
