using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Profiling;
using Unity.Profiling;

// Test only: what each layer of the scene costs. At the tour viewpoints, renders the VRChat scene with everything on,
// then with one layer switched off at a time, and logs the frame time (CPU submit + GPU, synced by a 1-pixel
// readback), batches, triangles and SetPass calls. Writes renders/profile/profile.tsv.
public static class CampsiteProfile
{
    static (float ms, long batches, long tris, long setpass) Measure(Camera cam, RenderTexture rt, int frames)
    {
        var px = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        using var rb = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
        using var rtris = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
        using var rsp = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
        for (int i = 0; i < 3; i++) cam.Render();                     // warm up
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < frames; i++)
        {
            cam.Render();
            RenderTexture.active = rt; px.ReadPixels(new Rect(0, 0, 1, 1), 0, 0); RenderTexture.active = null;   // wait for the GPU
        }
        sw.Stop();
        return ((float)sw.Elapsed.TotalMilliseconds / frames, rb.LastValue, rtris.LastValue, rsp.LastValue);
    }

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        QualitySettings.shadowDistance = 75; QualitySettings.shadowCascades = 4; QualitySettings.lodBias = 1;
        string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../renders/profile"));
        Directory.CreateDirectory(dir);
        var cam = new GameObject("ProfCam").AddComponent<Camera>(); cam.farClipPlane = 1200; cam.fieldOfView = 70; cam.nearClipPlane = 0.05f;
        var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        cam.targetTexture = rt;
        var terrain = Object.FindObjectOfType<Terrain>();
        // layers to switch off one at a time
        var layers = new List<(string name, System.Action off, System.Action on)>();
        void Root(string n)
        {
            var g = GameObject.Find(n); if (g == null) return;
            layers.Add((n, () => g.SetActive(false), () => g.SetActive(true)));
        }
        foreach (var n in new[] { "Forest", "GroundCoverTall", "CarpetPatches", "Woodcutting", "LitterKit", "CampfireKit", "Placeholders", "Campsite", "Water", "Bridges" }) Root(n);
        // inside Forest: trees vs floor props (ferns, logs, rocks) by name
        var forest = GameObject.Find("Forest");
        if (forest != null)
        {
            var trees = forest.GetComponentsInChildren<LODGroup>(true).Where(l => l.name.StartsWith("fir_") || l.name.StartsWith("Foreground") || l.name == "BigTree").Select(l => l.gameObject).ToArray();
            var ferns = forest.GetComponentsInChildren<LODGroup>(true).Where(l => l.name.StartsWith("fern_clump")).Select(l => l.gameObject).ToArray();
            var other = forest.GetComponentsInChildren<LODGroup>(true).Where(l => !l.name.StartsWith("fir_") && !l.name.StartsWith("Foreground") && l.name != "BigTree" && !l.name.StartsWith("fern_clump")).Select(l => l.gameObject).ToArray();
            layers.Add(("trees", () => { foreach (var g in trees) g.SetActive(false); }, () => { foreach (var g in trees) g.SetActive(true); }));
            layers.Add(("fern clumps", () => { foreach (var g in ferns) g.SetActive(false); }, () => { foreach (var g in ferns) g.SetActive(true); }));
            layers.Add(("logs/rocks/stumps/branches", () => { foreach (var g in other) g.SetActive(false); }, () => { foreach (var g in other) g.SetActive(true); }));
        }
        if (terrain != null)
        {
            float d = terrain.detailObjectDistance;
            layers.Add(("terrain details", () => terrain.drawTreesAndFoliage = false, () => terrain.drawTreesAndFoliage = true));
            layers.Add(("shadows", () => QualitySettings.shadowDistance = 0, () => QualitySettings.shadowDistance = 75));
        }
        var sb = new StringBuilder("spot\tlayer off\tms\tsaved ms\tbatches\ttris\tsetpass\n");
        foreach (var s in CampsiteBuild.TourShots())
        {
            if (s.name != "big_tree" && s.name != "crossing" && s.name != "camp" && s.name != "bridge_2" && s.name != "fog_trail") continue;
            var f = s.target - s.pos; f.y = 0;
            cam.transform.position = s.pos; cam.transform.rotation = Quaternion.LookRotation(f);
            var all = Measure(cam, rt, 20);
            sb.Append($"{s.name}\t(none)\t{all.ms:F2}\t0\t{all.batches}\t{all.tris}\t{all.setpass}\n");
            foreach (var (n, off, on) in layers)
            {
                off(); var m = Measure(cam, rt, 20); on();
                sb.Append($"{s.name}\t{n}\t{m.ms:F2}\t{all.ms - m.ms:F2}\t{m.batches}\t{m.tris}\t{m.setpass}\n");
            }
        }
        File.WriteAllText(Path.Combine(dir, "profile.tsv"), sb.ToString());
        UnityEngine.Debug.Log("[Campsite] profile done\n" + sb);
    }
}
