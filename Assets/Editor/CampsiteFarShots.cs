// A/B screenshots for far-LOD changes (12-07 laptop perf): renders the profiler's spots (bus seat, bus stop, tour
// spots) from TestForestVRC.unity at 1920x1080, vertical FOV 60, a chosen LOD bias, into Campsite/renders/far_<tag>/.
// Read-only (opens the scene, changes nothing). Run:
//   Unity -batchmode -quit -projectPath ... -executeMethod CampsiteFarShots.Run -fsTag before [-fsBias 2]
using System.IO;
using System.Linq;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class CampsiteFarShots
{
    public static void Run()
    {
        var args = System.Environment.GetCommandLineArgs();
        string Arg(string n, string d) { int i = System.Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length ? args[i + 1] : d; }
        string tag = Arg("-fsTag", "shot");
        float oldBias = QualitySettings.lodBias;   // restored at the end: setting it writes QualitySettings.asset
        QualitySettings.lodBias = float.Parse(Arg("-fsBias", "2"), System.Globalization.CultureInfo.InvariantCulture);
        QualitySettings.maximumLODLevel = 0;
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        var shots = CampsiteBuild.TourShots().ToList();
        var desc = Object.FindObjectOfType<VRC.SDKBase.VRC_SceneDescriptor>();
        if (desc != null && desc.spawns != null && desc.spawns.Length > 0 && desc.spawns[0] != null)
        {
            var sp = desc.spawns[0];
            shots.Insert(0, new CampsiteBuild.TourShot { name = "bus_seat", pos = sp.position + Vector3.up * 1.2f, target = sp.position + Vector3.up * 1.2f + sp.forward * 10f });
            var vb = Object.FindObjectsOfType<Transform>(true).FirstOrDefault(t => t.name == "VolumeBoard");
            if (vb != null)
            {
                var stand = vb.position - vb.forward * 3f; stand.y = vb.position.y + 1.6f;
                shots.Insert(1, new CampsiteBuild.TourShot { name = "bus_stop", pos = stand, target = new Vector3(sp.position.x, stand.y, sp.position.z) });
            }
        }
        foreach (var c in Object.FindObjectsOfType<Camera>(true)) c.enabled = false;
        string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../renders/far_" + tag));
        Directory.CreateDirectory(dir);
        var go = new GameObject("FarShotCam"); var cam = go.AddComponent<Camera>();
        cam.nearClipPlane = 0.1f; cam.farClipPlane = 1500; cam.fieldOfView = 60; cam.allowMSAA = true;
        var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt;
        foreach (var s in shots)
        {
            cam.transform.position = s.pos; cam.transform.LookAt(s.target);
            for (int k = 0; k < 3; k++) cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0); tex.Apply();
            File.WriteAllBytes(Path.Combine(dir, s.name + ".png"), tex.EncodeToPNG());
            RenderTexture.active = null; Object.DestroyImmediate(tex);
        }
        Object.DestroyImmediate(go);
        QualitySettings.lodBias = oldBias;
        Debug.Log("[CampsiteFarShots] " + shots.Count + " shots in " + dir);
    }
}
