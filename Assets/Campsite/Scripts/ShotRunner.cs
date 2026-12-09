using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;

// Test-player driver: for each shot, place the camera, let LODs settle, measure frame time and render
// counters over 120 frames, save a screenshot, then quit. Output folder: -shots <dir> (default: next to exe).
public class ShotRunner : MonoBehaviour
{
    [System.Serializable] public struct Shot { public string name; public Vector3 pos, target; public float fov; }
    public Shot[] shots;

    IEnumerator Start()
    {
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        string outDir = Path.Combine(Path.GetDirectoryName(Application.dataPath), "shots");
        var args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-shots") outDir = args[i + 1];
        Directory.CreateDirectory(outDir);
        bool Has(string a) => System.Array.IndexOf(args, a) >= 0;
        if (Has("-noshadows")) foreach (var l in FindObjectsOfType<Light>()) l.shadows = LightShadows.None;
        if (Has("-nofade")) foreach (var g in FindObjectsOfType<LODGroup>()) g.fadeMode = LODFadeMode.None;
        if (Has("-noprobes")) foreach (var r in FindObjectsOfType<Renderer>()) r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        if (Has("-onlyclearing")) shots = new[] { shots[0] };
        var names = new[] { "Batches Count", "Draw Calls Count", "SetPass Calls Count", "Triangles Count", "Vertices Count", "Shadow Casters Count" };
        var recs = new List<ProfilerRecorder>();
        foreach (var n in names) recs.Add(ProfilerRecorder.StartNew(ProfilerCategory.Render, n, 1));
        var cam = Camera.main;
        var sb = new StringBuilder("{\n");
        sb.Append($"  \"gpu\": \"{SystemInfo.graphicsDeviceName}\", \"screen\": \"{Screen.width}x{Screen.height}\",\n");
        // warm-up: let shaders compile and the first LOD fades finish before measuring anything
        float warm = Time.realtimeSinceStartup + 4f;
        while (Time.realtimeSinceStartup < warm) yield return null;
        for (int si = 0; si < shots.Length; si++)
        {
            var s = shots[si];
            cam.depthTextureMode |= DepthTextureMode.Depth;
            cam.transform.position = s.pos;
            // straight-down shots need an explicit up vector
            var fwd = s.target - s.pos;
            cam.transform.rotation = Quaternion.LookRotation(fwd, Mathf.Abs(fwd.normalized.y) > 0.99f ? Vector3.forward : Vector3.up);
            cam.orthographic = s.fov < 0;
            if (s.fov < 0) cam.orthographicSize = -s.fov; else cam.fieldOfView = s.fov;
            float settle = Time.realtimeSinceStartup + 1.2f;
            while (Time.realtimeSinceStartup < settle) yield return null;
            var acc = new double[names.Length]; double ms = 0; int frames = 120;
            for (int f = 0; f < frames; f++)
            {
                float t0 = Time.realtimeSinceStartup;
                yield return null;
                ms += Time.unscaledDeltaTime * 1000.0;
                for (int k = 0; k < recs.Count; k++) acc[k] += recs[k].LastValue;
            }
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(outDir, s.name + ".png"), tex.EncodeToPNG());
            Destroy(tex);
            sb.Append($"  \"{s.name}\": {{ \"frame_ms\": {ms / frames:F2}");
            for (int k = 0; k < names.Length; k++) sb.Append($", \"{names[k]}\": {acc[k] / frames:F0}");
            sb.Append(si < shots.Length - 1 ? " },\n" : " }\n");
        }
        sb.Append("}\n");
        File.WriteAllText(Path.Combine(outDir, "stats.json"), sb.ToString());
        foreach (var r in recs) r.Dispose();
        Application.Quit();
    }
}
