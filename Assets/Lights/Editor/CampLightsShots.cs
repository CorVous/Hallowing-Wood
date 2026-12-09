using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRCLightVolumes;

// Test only: night renders of the lights in the open export scene (TestForestVRC with LightsKit) into
// Campsite/renders/lights. Fakes night for the render (sun off, dark ambient, black sky), pushes the Light Volumes
// globals (manager.UpdateVolumes), puts one hurricane and one wooden lantern from the pools beside each crate, then
// puts everything back. Also a day pair for the street lamp. Menu: Campsite/Lights/Night shots (open scene).
public static class CampLightsShots
{
    [MenuItem("Campsite/Lights/Night shots (open scene)")]
    public static void Run()
    {
        var kit = GameObject.Find("LightsKit");
        if (kit == null) { Debug.LogError("[Lights] shots: no LightsKit in the open scene"); return; }
        string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../renders/lights"));
        Directory.CreateDirectory(dir);
        var cam = new GameObject("LightsCam").AddComponent<Camera>(); cam.farClipPlane = 600; cam.nearClipPlane = 0.05f;
        var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt;

        var views = new List<(string name, Vector3 eye, Vector3 at, float fov)>();
        Vector3 Eye(Vector3 p, Vector3 from, float back, float h) { var d = p - from; d.y = 0; d.Normalize(); var e = p - d * back; e.y = Ground(e) + h; return e; }
        foreach (Transform lamp in kit.transform.Find("StreetLamps"))
        {
            var p = lamp.position; var side = lamp.right;
            views.Add(("lamp_" + lamp.name.Substring(5), Eye(p, p - side * 3 - lamp.forward * 9, 11, 1.6f), p + Vector3.up * 1.2f, 60));
        }
        // lanterns: take one of each pool out next to each crate spot
        var moved = new List<(Transform t, Vector3 pos, Quaternion rot, bool active)>();
        foreach (Transform spot in kit.transform.Cast<Transform>().Where(t => t.name.StartsWith("Crates_")))
        {
            var p = spot.position;
            views.Add(("crates_" + spot.name.Substring(7), p - spot.forward * 2.6f + Vector3.up * 1.5f, p + Vector3.up * 0.5f, 55));
            views.Add(("crates_" + spot.name.Substring(7) + "_wide", p - spot.forward * 7f + spot.right * 2 + Vector3.up * 1.7f, p + Vector3.up * 0.4f, 60));
            int k = 0;
            foreach (var poolName in new[] { "HurricaneLanterns", "WoodenLanterns" })
            {
                var pool = kit.transform.Find(poolName); if (pool == null) continue;
                var l = pool.Cast<Transform>().FirstOrDefault(t => moved.All(m => m.t != t)); if (l == null) continue;
                moved.Add((l, l.position, l.rotation, l.gameObject.activeSelf));
                var at = p - spot.forward * 0.9f + spot.right * (k == 0 ? -0.5f : 0.5f);
                var bottom = l.GetComponentInChildren<MeshFilter>().sharedMesh.bounds.min.y;
                l.position = new Vector3(at.x, Ground(at) - bottom, at.z); l.gameObject.SetActive(true);
                k++;
            }
        }
        foreach (var t in kit.transform.Cast<Transform>().Where(t => t.name.StartsWith("TableLantern")))
            views.Add(("table_" + t.name.Substring(12), t.position + new Vector3(2.2f, 0.9f, -2.2f), t.position, 55));
        var tent = GameObject.Find("tent_lantern");
        if (tent != null) views.Add(("tent_lantern", tent.transform.position + new Vector3(-2.5f, 0.6f, -2.5f), tent.transform.position, 60));

        // fake night
        var suns = Object.FindObjectsOfType<Light>().Where(l => l.enabled && l.type == LightType.Directional).ToArray();
        var amb = (RenderSettings.ambientMode, RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor, RenderSettings.ambientGroundColor, RenderSettings.ambientIntensity, RenderSettings.skybox, RenderSettings.fog);
        var manager = Object.FindObjectOfType<LightVolumeManager>();
        void Night(bool night)
        {
            foreach (var s in suns) s.enabled = !night;
            if (night)
            {
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = new Color(0.035f, 0.045f, 0.07f); RenderSettings.ambientEquatorColor = new Color(0.02f, 0.025f, 0.035f); RenderSettings.ambientGroundColor = new Color(0.01f, 0.01f, 0.012f);
                RenderSettings.skybox = null; RenderSettings.fog = false;
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.015f, 0.02f, 0.03f);
            }
            else
            {
                (RenderSettings.ambientMode, RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor, RenderSettings.ambientGroundColor, RenderSettings.ambientIntensity, RenderSettings.skybox, RenderSettings.fog) = amb;
                cam.clearFlags = CameraClearFlags.Skybox;
            }
            DynamicGI.UpdateEnvironment();
            if (manager != null) manager.UpdateVolumes();
        }
        try
        {
            foreach (var night in new[] { true, false })
            {
                Night(night);
                foreach (var (n, eye, at, fov) in views)
                {
                    if (!night && !(n.StartsWith("lamp_Shuttle") || n.StartsWith("crates_Trailhead") || n == "lamp_Registration")) continue;
                    cam.transform.position = eye; cam.transform.LookAt(at); cam.fieldOfView = fov;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply();
                    RenderTexture.active = null;
                    File.WriteAllBytes(Path.Combine(dir, (night ? "night_" : "day_") + n + ".jpg"), tex.EncodeToJPG(88));
                    Object.DestroyImmediate(tex);
                }
            }
        }
        finally
        {
            Night(false);
            foreach (var (t, pos, rot, active) in moved) { t.SetPositionAndRotation(pos, rot); t.gameObject.SetActive(active); }
            Object.DestroyImmediate(cam.gameObject); rt.Release();
        }
        Debug.Log($"[Lights] shots: {views.Count} views -> {dir} (manager {(manager != null ? "found" : "MISSING")})");
    }

    static float Ground(Vector3 p)
    {
        var t = Terrain.activeTerrain;
        return t != null ? t.SampleHeight(p) + t.transform.position.y : CampsiteBuild.GroundY(p.x, p.z);
    }
}
