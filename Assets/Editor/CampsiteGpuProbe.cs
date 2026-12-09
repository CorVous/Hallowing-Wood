using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;

// Test only: GPU time per render stage in editor Play mode (ClientSim), at the tour viewpoints, for shader A/B.
// Over MCP: CampsiteGpuProbe.Start("label", "camp,crossing,lake_shore", 240) in Play mode; it teleports the local player
// to each spot, waits for things to settle, records `frames` frames, then appends rows to renders/gpu_probe.tsv
// (label, spot, marker, mean GPU ms, mean CPU ms) and logs "[GpuProbe] done label".
public static class CampsiteGpuProbe
{
    static string[] Markers = { "Camera.Render", "UpdateDepthTexture", "Render.OpaqueGeometry", "Render.TransparentGeometry", "Camera.ImageEffects", "Drawing", "RenderForward.RenderLoopJob" };
    static string label; static List<CampsiteBuild.TourShot> spots; static int frames, spotIdx, frame;
    static Dictionary<string, Recorder> rec; static Dictionary<string, double> gpu, cpu; static int counted;
    public static bool Busy => spots != null;

    public static string Start(string lbl, string spotNames, int nFrames, string markers = null)
    {
        if (!string.IsNullOrEmpty(markers)) Markers = markers.Split(',');
        if (!EditorApplication.isPlaying) return "not playing";
        var names = spotNames.Split(',');
        label = lbl; frames = nFrames; spotIdx = -1;
        spots = CampsiteBuild.TourShots().Where(s => names.Contains(s.name)).ToList();
        rec = Markers.ToDictionary(m => m, m => { var r = Recorder.Get(m); r.enabled = true; return r; });
        NextSpot();
        EditorApplication.update -= Tick; EditorApplication.update += Tick;
        return "started " + spots.Count + " spots, gpu recorder valid=" + rec.Values.Count(r => r.isValid);
    }

    static void NextSpot()
    {
        spotIdx++; frame = -90; counted = 0;   // 90 frames to settle (LOD fades, rain capture, fog grid)
        gpu = Markers.ToDictionary(m => m, m => 0.0); cpu = Markers.ToDictionary(m => m, m => 0.0);
        if (spotIdx >= spots.Count) { Finish(); return; }
        var s = spots[spotIdx];
        var f = s.target - s.pos; f.y = 0;
        var lp = VRC.SDKBase.Networking.LocalPlayer;
        if (lp != null) lp.TeleportTo(s.pos - new Vector3(0, 1.6f, 0), Quaternion.LookRotation(f));
    }

    static void Tick()
    {
        if (!EditorApplication.isPlaying || spots == null) { EditorApplication.update -= Tick; spots = null; return; }
        frame++;
        if (frame <= 0) return;
        foreach (var m in Markers) { var r = rec[m]; if (!r.isValid) continue; gpu[m] += r.gpuElapsedNanoseconds / 1e6; cpu[m] += r.elapsedNanoseconds / 1e6; }
        counted++;
        if (frame < frames) return;
        string path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../renders/gpu_probe.tsv"));
        if (!File.Exists(path)) File.WriteAllText(path, "label\tspot\tmarker\tgpu_ms\tcpu_ms\n");
        File.AppendAllText(path, string.Concat(Markers.Select(m => $"{label}\t{spots[spotIdx].name}\t{m}\t{gpu[m] / counted:F3}\t{cpu[m] / counted:F3}\n")));
        NextSpot();
    }

    static void Finish()
    {
        EditorApplication.update -= Tick; spots = null;
        Debug.Log("[GpuProbe] done " + label);
    }
}
