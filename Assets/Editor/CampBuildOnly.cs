using System.IO;
using UnityEditor;
using UnityEngine;

// 12-08: a world build without upload, run inside the open editor (Tools/Campsite/Build world (no upload)).
// Writes the result to mech/build_log.txt; the bundle is the SDK's usual last-build file.
public static class CampBuildOnly
{
    const string Log = @"D:\VRChat Worlds\Campsite\mech\build_log.txt";
    static System.Threading.Tasks.Task<string> task;
    static double t0;

    [MenuItem("Tools/Campsite/Build world (no upload)")]
    static void Run()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Log));
        File.WriteAllText(Log, System.DateTime.Now.ToString("s") + " start\n");
        EditorApplication.ExecuteMenuItem("VRChat SDK/Show Control Panel");
        t0 = EditorApplication.timeSinceStartup;
        EditorApplication.update += Tick;
    }

    static void L(string s) => File.AppendAllText(Log, System.DateTime.Now.ToString("s") + " " + s + "\n");

    static void Tick()
    {
        try
        {
            if (task == null)
            {
                if (EditorApplication.timeSinceStartup - t0 < 5) return;
                if (!global::VRCSdkControlPanel.TryGetBuilder<VRC.SDK3.Editor.IVRCSdkWorldBuilderApi>(out var b))
                { if (EditorApplication.timeSinceStartup - t0 > 120) { L("FAULT no builder"); EditorApplication.update -= Tick; } return; }
                task = b.Build(); L("build started");
                return;
            }
            if (!task.IsCompleted) return;
            EditorApplication.update -= Tick;
            if (task.IsFaulted) L("FAULT " + task.Exception?.InnerException?.Message);
            else { var p = task.Result; L("DONE " + p + " " + (File.Exists(p) ? new FileInfo(p).Length / 1048576 + " MB" : "")); }
            task = null;
        }
        catch (System.Exception e) { L("EXCEPTION " + e.Message); EditorApplication.update -= Tick; task = null; }
    }
}
