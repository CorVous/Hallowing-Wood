// Rigorous CPU breakdown (Cor 12-05: "identify the exact mechanism costing us frame time"). Windows CPU sampling of
// VRChat needs admin, so this profiles the same world in the editor's Play mode (ClientSim) with Unity's profiler and
// writes, per walkthrough spot, the average self time of every profiler marker (Physics.Simulate, Culling, LOD,
// UdonBehaviour.Update, Canvas, Transform, ...) and the top of the call tree. Udon runs in the same VM as in VRChat;
// what ClientSim stands in for (networking, avatars, VRChat's own pickup/sync systems) is not representative.
// Never touches TestForestVRC.unity: plays a copy (Assets/LoadTest/PerfEditor.unity, gitignored).
// Run: Unity.exe -projectPath ... -executeMethod EditorPerfCapture.Run  (GUI editor, not batchmode: cameras must draw)
// Output: D:\VRChat Worlds\Campsite\renders\editor_prof\markers.csv, tree.txt, log.txt
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Profiling;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;

[InitializeOnLoad]
public static class EditorPerfCapture
{
    const string Src = "Assets/Campsite/TestForestVRC.unity", Copy = "Assets/LoadTest/PerfEditor.unity";
    const string Out = @"D:\VRChat Worlds\Campsite\renders\editor_prof";
    const int FramesPerSpot = 240;
    const float StartWait = 30f, SpotSettle = 4f;

    static EditorPerfCapture() { EditorApplication.update += Tick; }

    public static void Run()
    {
        Directory.CreateDirectory(Out);
        File.WriteAllText(Path.Combine(Out, "log.txt"), DateTime.Now.ToString("s") + " start\n");
        AssetDatabase.DeleteAsset(Copy);
        AssetDatabase.CopyAsset(Src, Copy);
        EditorSceneManager.OpenScene(Copy, OpenSceneMode.Single);
        SessionState.SetInt("epc.step", 1);
        SessionState.SetInt("epc.spot", -1);
        SessionState.SetFloat("epc.t", 0f);
        File.WriteAllText(Path.Combine(Out, "markers.csv"), "spot,marker,self_ms,calls\n");
        File.WriteAllText(Path.Combine(Out, "tree.txt"), "");
        EditorApplication.EnterPlaymode();
    }

    static void Log(string s) { File.AppendAllText(Path.Combine(Out, "log.txt"), DateTime.Now.ToString("s") + " " + s + "\n"); }

    static int recStart = -1;
    static void Tick()
    {
        // after the run: once Play mode has really stopped, quit (a delayCall queued before ExitPlaymode never ran: 12-06)
        if (SessionState.GetInt("epc.exit", 0) == 1 && !EditorApplication.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode)
        { SessionState.SetInt("epc.exit", 0); EditorApplication.Exit(0); return; }
        int step = SessionState.GetInt("epc.step", 0);
        if (step == 0 || !EditorApplication.isPlaying) return;
        float now = Time.realtimeSinceStartup;
        float t0 = SessionState.GetFloat("epc.t", 0f);
        if (t0 == 0f) { SessionState.SetFloat("epc.t", now); Log("playing"); return; }
        var shots = CampsiteBuild.TourShots();
        int spot = SessionState.GetInt("epc.spot", -1);
        if (step == 1)
        {
            if (now - t0 < StartWait) return;
            spot++; SessionState.SetInt("epc.spot", spot);
            if (spot >= shots.Length) { Finish(); return; }
            var me = VRC.SDKBase.Networking.LocalPlayer;
            var s = shots[spot];
            var f = s.target - s.pos; f.y = 0;
            if (me != null) me.TeleportTo(s.pos - new Vector3(0, 1.6f, 0), Quaternion.LookRotation(f.sqrMagnitude > 1e-4f ? f : Vector3.forward));
            Log("spot " + spot + " " + s.name + (me == null ? " (no local player)" : ""));
            SessionState.SetFloat("epc.t", now - StartWait + SpotSettle);   // wait SpotSettle, then record
            SessionState.SetInt("epc.step", 2);
            return;
        }
        if (step == 2)
        {
            if (now - t0 < StartWait) return;
            ProfilerDriver.ClearAllFrames();
            ProfilerDriver.enabled = true;
            recStart = Time.frameCount;
            SessionState.SetInt("epc.step", 3);
            return;
        }
        if (step == 3)
        {
            if (Time.frameCount - recStart < FramesPerSpot + 5) return;
            ProfilerDriver.enabled = false;
            Analyze(spot, shots[spot].name);
            SessionState.SetInt("epc.step", 1);
            SessionState.SetFloat("epc.t", now - StartWait);   // next spot right away
        }
    }

    static void Analyze(int spot, string name)
    {
        int first = ProfilerDriver.firstFrameIndex, last = ProfilerDriver.lastFrameIndex;
        var self = new Dictionary<string, double>(); var calls = new Dictionary<string, double>();
        var tree = new Dictionary<string, double>();
        int n = 0;
        for (int fi = Math.Max(first, last - FramesPerSpot + 1); fi <= last; fi++)
        {
            using (var v = ProfilerDriver.GetHierarchyFrameDataView(fi, 0, HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName, HierarchyFrameDataView.columnSelfTime, false))
            {
                if (v == null || !v.valid) continue;
                n++;
                var kids = new List<int>();
                void Walk(int id, string path, int depth)
                {
                    kids.Clear(); v.GetItemChildren(id, kids);
                    foreach (var c in kids.ToArray())
                    {
                        string nm = v.GetItemName(c);
                        double st = v.GetItemColumnDataAsSingle(c, HierarchyFrameDataView.columnSelfTime);
                        double tt = v.GetItemColumnDataAsSingle(c, HierarchyFrameDataView.columnTotalTime);
                        double cl = v.GetItemColumnDataAsSingle(c, HierarchyFrameDataView.columnCalls);
                        self[nm] = (self.TryGetValue(nm, out var a) ? a : 0) + st;
                        calls[nm] = (calls.TryGetValue(nm, out var b) ? b : 0) + cl;
                        string p = path + "/" + nm;
                        if (depth < 6) tree[p] = (tree.TryGetValue(p, out var d) ? d : 0) + tt;
                        Walk(c, p, depth + 1);
                    }
                }
                Walk(v.GetRootItemID(), "", 0);
            }
        }
        if (n == 0) { Log("spot " + spot + ": no frames"); return; }
        var lines = self.OrderByDescending(kv => kv.Value).Take(80).Select(kv => $"{spot},\"{kv.Key}\",{kv.Value / n:F4},{calls[kv.Key] / n:F1}");
        File.AppendAllLines(Path.Combine(Out, "markers.csv"), lines);
        var tl = new List<string> { $"== spot {spot} {name}: {n} frames" };
        tl.AddRange(tree.Where(kv => kv.Value / n >= 0.05).OrderBy(kv => kv.Key).Select(kv => $"{kv.Value / n,8:F3} ms  {kv.Key}"));
        File.AppendAllLines(Path.Combine(Out, "tree.txt"), tl);
        Log($"spot {spot} {name}: {n} frames analysed");
    }

    static void Finish()
    {
        SessionState.SetInt("epc.step", 0);
        Log("done");
        SessionState.SetInt("epc.exit", 1);
        EditorApplication.ExitPlaymode();
    }
}
