// Upload "Camping With Hoshi!" from a GUI editor started with -executeMethod CampUpload.Run (no MCP needed): opens the
// scene, checks the world id, waits for the SDK panel's builder and the world record, BuildAndUpload with the short
// description, logs to Campsite/mech/upload_log.txt, quits when done. A copyright / ownership modal is NOT answered here:
// the log says so and the editor stays open for Cor.
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class CampUpload
{
    const string World = "wrld_ff680b9d-847e-4258-ae54-9c503034ec46";
    const string Scene = "Assets/Campsite/TestForestVRC.unity";
    const string Log = @"D:\VRChat Worlds\Campsite\mech\upload_log.txt";
    const string Desc = "A rainy Pacific Northwest campsite: build a campfire, pitch a tent, chop wood, cook, and pick up litter. Credits are on the board by the bus.";
    static Task<VRC.SDKBase.Editor.Api.VRCWorld> fetch; static Task up; static double t0;

    static CampUpload() { if (SessionState.GetInt("cu.step", 0) > 0) EditorApplication.update += Tick; }

    static void L(string s) { File.AppendAllText(Log, DateTime.Now.ToString("s") + " " + s + "\n"); }

    public static void Run()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Log));
        File.WriteAllText(Log, DateTime.Now.ToString("s") + " start\n");
        EditorSceneManager.OpenScene(Scene, OpenSceneMode.Single);
        var pm = UnityEngine.Object.FindObjectOfType<VRC.Core.PipelineManager>();
        if (pm == null || pm.blueprintId != World) { L("STOP blueprintId is '" + (pm != null ? pm.blueprintId : "no PipelineManager") + "'"); return; }
        SessionState.SetInt("cu.step", 1);
        t0 = EditorApplication.timeSinceStartup;
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
        int step = SessionState.GetInt("cu.step", 0);
        if (step == 0) { EditorApplication.update -= Tick; return; }
        if (t0 == 0) t0 = EditorApplication.timeSinceStartup;
        double el = EditorApplication.timeSinceStartup - t0;
        try
        {
            if (step == 1)
            {
                if (el < 20) return;   // let the SDK log in from its cached session
                EditorApplication.ExecuteMenuItem("VRChat SDK/Show Control Panel");
                fetch = VRC.SDKBase.Editor.Api.VRCApi.GetWorld(World, true);
                SessionState.SetInt("cu.step", 2); L("fetching world");
            }
            else if (step == 2)
            {
                if (fetch == null) { SessionState.SetInt("cu.step", 1); return; }
                if (!fetch.IsCompleted) return;
                if (fetch.IsFaulted) { L("FAULT fetch: " + fetch.Exception?.InnerException?.Message); Stop(false); return; }
                VRC.SDK3.Editor.IVRCSdkWorldBuilderApi b;
                if (!global::VRCSdkControlPanel.TryGetBuilder<VRC.SDK3.Editor.IVRCSdkWorldBuilderApi>(out b)) { if (el > 240) { L("FAULT no builder"); Stop(false); } return; }
                var w = fetch.Result; w.Description = Desc;
                string thumb = @"D:\VRChat Worlds\Campsite\road\out\thumbnail_ai.png";   // 12-08: the laptop has no copy: keep the current image
                up = b.BuildAndUpload(w, File.Exists(thumb) ? thumb : null, default(System.Threading.CancellationToken));
                SessionState.SetInt("cu.step", 3); L("upload started for " + w.ID);
            }
            else if (step == 3)
            {
                if (up == null) { L("FAULT lost the upload task (domain reload?)"); Stop(false); return; }
                Modal();
                if (!up.IsCompleted) return;
                if (up.IsFaulted) { L("FAULT upload: " + up.Exception?.InnerException?.Message); Stop(false); return; }
                L(up.IsCanceled ? "CANCELED" : "DONE");
                Stop(!up.IsCanceled);
            }
        }
        catch (Exception e) { L("EXCEPTION " + e.Message); Stop(false); }
    }

    // a copyright / ownership modal in the SDK panel: logged (and, only when the file agree.txt exists next to the log,
    // which Cor creates by saying so, its agree button pressed)
    static double modalAt;
    static void Modal()
    {
        if (EditorApplication.timeSinceStartup - modalAt < 5) return;
        modalAt = EditorApplication.timeSinceStartup;
        var mt = System.AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("VRC.SDKBase.Editor.Elements.Modal")).FirstOrDefault(x => x != null);
        var panel = Resources.FindObjectsOfTypeAll<EditorWindow>().FirstOrDefault(x => x.GetType().Name == "VRCSdkControlPanel");
        if (panel == null || mt == null) return;
        foreach (var e in UnityEngine.UIElements.UQueryExtensions.Query<UnityEngine.UIElements.VisualElement>(panel.rootVisualElement).ToList())
        {
            if (!mt.IsInstanceOfType(e) || e.resolvedStyle.display == UnityEngine.UIElements.DisplayStyle.None) continue;
            var btns = UnityEngine.UIElements.UQueryExtensions.Query<UnityEngine.UIElements.Button>(e).ToList();
            var labels = string.Join(" / ", UnityEngine.UIElements.UQueryExtensions.Query<UnityEngine.UIElements.Label>(e).ToList().Select(l => l.text).Take(3));
            L("MODAL " + labels + " | buttons: " + string.Join(",", btns.Select(b => b.text)));
            if (!File.Exists(Path.Combine(Path.GetDirectoryName(Log), "agree.txt"))) continue;
            var ok = btns.FirstOrDefault(b => { var t = b.text.Trim().ToUpper(); return t == "OK" || t.StartsWith("I AGREE") || t == "AGREE" || t == "CONTINUE"; });
            if (ok != null) { using (var ev = UnityEngine.UIElements.NavigationSubmitEvent.GetPooled()) { ev.target = ok; ok.SendEvent(ev); } L("pressed " + ok.text); }
        }
    }

    static void Stop(bool quit)
    {
        SessionState.SetInt("cu.step", 0);
        EditorApplication.update -= Tick;
        if (quit && Application.isBatchMode) EditorApplication.Exit(0);   // 12-12: a GUI editor stays open (one editor, driven over MCP)
    }
}
