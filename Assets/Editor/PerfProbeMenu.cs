// Profile builds inside the open editor (12-12), instead of a batchmode Unity per build.
// Reads D:\VRChat Worlds\Campsite\_perfdrill.txt:
//   line 1: mode (profile | profile_night | day | night | noupd | avatars)
//   line 2: -perfDrill value (optional)      line 3: -perfSpots value (optional)
// Builds the PerfProbe copy, appends the result to _perfprobe.txt like PerfProbe.Run, then reopens TestForestVRC
// from disk (the copy's changes never touch the real scene).
using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;

public static class PerfProbeMenu
{
    const string Req = @"D:\VRChat Worlds\Campsite\_perfdrill.txt", Log = @"D:\VRChat Worlds\Campsite\_perfprobe.txt";

    [MenuItem("Tools/Campsite/Perf/Profile build from _perfdrill.txt")]
    static void Run()
    {
        var lines = File.Exists(Req) ? File.ReadAllLines(Req) : new string[0];
        string mode = lines.Length > 0 && lines[0].Trim() != "" ? lines[0].Trim() : "profile";
        PerfProfileSetup.Overrides.Clear();
        if (lines.Length > 1 && lines[1].Trim() != "") PerfProfileSetup.Overrides["-perfDrill"] = lines[1].Trim();
        if (lines.Length > 2 && lines[2].Trim() != "") PerfProfileSetup.Overrides["-perfSpots"] = lines[2].Trim();
        string result;
        try { result = PerfProbe.Build(mode); }
        catch (Exception e) { result = "FAILED " + e; }
        finally
        {
            PerfProfileSetup.Overrides.Clear();
            EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity", OpenSceneMode.Single);
        }
        File.AppendAllText(Log, DateTime.Now.ToString("s") + " " + mode + " [" + (lines.Length > 1 ? lines[1].Trim() : "") + "]: " + result + "\n");
    }
}
