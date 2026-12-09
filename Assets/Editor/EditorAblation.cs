// Mechanism breakdown (Cor 12-06: "identify the mechanisms"). In the editor's Play mode (ClientSim), at a few walkthrough
// spots, each world part is switched off in turn and Unity's profiler markers are recorded with it on and off: the drop
// in each marker's time says which engine mechanism that part costs (culling, LOD picking, draw submission, the depth
// pass, script updates, physics, UI, audio...). Editor timings run higher than VRChat's; the split between mechanisms
// is what this is for. Network sync bookkeeping does not exist in ClientSim: it comes from the VRChat cost-test world.
// Run (GUI editor): Unity.exe -projectPath ... -executeMethod EditorAblation.Run
// Output: D:\VRChat Worlds\Campsite\renders\editor_ablation\deltas.csv (spot, part, marker, on_ms, off_ms) + log.txt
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
public static class EditorAblation
{
    const string Src = "Assets/Campsite/TestForestVRC.unity", Copy = "Assets/LoadTest/PerfEditor.unity";
    const string Out = @"D:\VRChat Worlds\Campsite\renders\editor_ablation";
    const int Frames = 150;
    static readonly string[] Spots = { "camp_close", "big_tree", "lake_shore" };
    // part name -> scene roots (or "children:<root>/<path>" for subsets), switched off as a whole
    static readonly string[][] Parts = Environment.GetCommandLineArgs().Contains("-kits") ? new[] {
        new[] { "cooking", "CookingKit" }, new[] { "campfire", "CampfireKit" }, new[] { "wood", "Woodcutting" }, new[] { "bags", "BagsKit" },
        new[] { "litter", "LitterKit" }, new[] { "tapes", "CassettesKit" }, new[] { "tents", "TentKits" }, new[] { "laketoys", "LakeToys" },
        new[] { "lore", "LoreKit" }, new[] { "mushrooms", "ForestMushrooms" }, new[] { "placed", "R31Placed" }, new[] { "tablefood", "TableFood" },
    } : new[] {
        new[] { "trees", "Forest" },
        new[] { "groundcover", "CarpetPatches", "GroundCoverTall", "ForestFloor" },
        new[] { "buildings", "BuildingsKit", "Boulders" },
        new[] { "items", "CookingKit", "CampfireKit", "Woodcutting", "BagsKit", "LitterKit", "CassettesKit", "TentKits", "LakeToys", "LoreKit", "ForestMushrooms", "R31Placed" },
        new[] { "fog", "Volumetric Fog" },
        new[] { "rain", "Rain" },
        new[] { "water", "Water" },
        new[] { "lights", "LightsKit" },
        new[] { "audio", "Ambience", "Footsteps" },
        new[] { "terrain-roads", "Terrain", "Roads", "Bridges" },
    };

    static EditorAblation() { EditorApplication.update += Tick; }

    public static void Run()
    {
        Directory.CreateDirectory(Out);
        File.WriteAllText(Path.Combine(Out, "log.txt"), DateTime.Now.ToString("s") + " start\n");
        File.WriteAllText(Path.Combine(Out, "deltas.csv"), "spot,part,marker,on_ms,off_ms\n");
        AssetDatabase.DeleteAsset(Copy); AssetDatabase.CopyAsset(Src, Copy);
        EditorSceneManager.OpenScene(Copy, OpenSceneMode.Single);
        SessionState.SetInt("eab.step", 1); SessionState.SetInt("eab.i", -1); SessionState.SetFloat("eab.t", 0f);
        EditorApplication.EnterPlaymode();
    }

    static void Log(string s) { File.AppendAllText(Path.Combine(Out, "log.txt"), DateTime.Now.ToString("s") + " " + s + "\n"); }

    // the job list: for every spot, "base", then each part off, then "base" again
    static List<(int spot, int part)> Jobs()
    {
        var j = new List<(int, int)>();
        for (int s = 0; s < Spots.Length; s++) { j.Add((s, -1)); for (int p = 0; p < Parts.Length; p++) j.Add((s, p)); j.Add((s, -1)); }
        return j;
    }

    static int recStart = -1;
    static Dictionary<string, double> baseSelf;
    static List<GameObject> offNow = new List<GameObject>();

    static GameObject Root(string n) => UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == n);

    static void Tick()
    {
        // after the run: once Play mode has really stopped, quit (a delayCall queued before ExitPlaymode never ran: 12-06)
        if (SessionState.GetInt("eab.exit", 0) == 1 && !EditorApplication.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode)
        { SessionState.SetInt("eab.exit", 0); EditorApplication.Exit(0); return; }
        int step = SessionState.GetInt("eab.step", 0);
        if (step == 0 || !EditorApplication.isPlaying) return;
        float now = Time.realtimeSinceStartup, t0 = SessionState.GetFloat("eab.t", 0f);
        if (t0 == 0f) { SessionState.SetFloat("eab.t", now + 30f); Log("playing"); return; }   // 30 s for ClientSim and Udon to settle
        if (now < t0) return;
        var jobs = Jobs(); int i = SessionState.GetInt("eab.i", -1);
        if (step == 1)
        {
            // restore, then set up the next job
            foreach (var g in offNow) if (g != null) g.SetActive(true);
            offNow.Clear();
            i++; SessionState.SetInt("eab.i", i);
            if (i >= jobs.Count) { Finish(); return; }
            var (spot, part) = jobs[i];
            bool newSpot = i == 0 || jobs[i - 1].spot != spot;
            if (newSpot)
            {
                var shot = CampsiteBuild.TourShots().FirstOrDefault(s => s.name == Spots[spot]);
                var f = shot.target - shot.pos; f.y = 0;
                var me = VRC.SDKBase.Networking.LocalPlayer;
                if (me != null) me.TeleportTo(shot.pos - new Vector3(0, 1.6f, 0), Quaternion.LookRotation(f.sqrMagnitude > 1e-4f ? f : Vector3.forward));
            }
            if (part >= 0)
                foreach (var n in Parts[part].Skip(1))
                {
                    var g = Root(n);
                    if (g == null) foreach (var t in UnityEngine.Object.FindObjectsOfType<Transform>(true).Where(t => t.name == n && t.parent == null)) g = t.gameObject;
                    if (g != null && g.activeSelf) { g.SetActive(false); offNow.Add(g); }
                }
            SessionState.SetFloat("eab.t", now + (newSpot ? 4f : 1.5f));
            SessionState.SetInt("eab.step", 2);
            return;
        }
        if (step == 2)
        {
            ProfilerDriver.ClearAllFrames(); ProfilerDriver.enabled = true; recStart = Time.frameCount;
            SessionState.SetInt("eab.step", 3);
            return;
        }
        if (step == 3)
        {
            if (Time.frameCount - recStart < Frames + 5) return;
            ProfilerDriver.enabled = false;
            var (spot, part) = jobs[i];
            var self = Collect();
            if (part < 0) baseSelf = self;
            else if (baseSelf != null)
            {
                var keys = baseSelf.Keys.Union(self.Keys);
                var lines = keys.Select(k => (k, on: baseSelf.TryGetValue(k, out var a) ? a : 0, off: self.TryGetValue(k, out var b) ? b : 0))
                    .Where(x => Math.Abs(x.on - x.off) >= 0.01).OrderByDescending(x => x.on - x.off)
                    .Select(x => $"{Spots[spot]},{Parts[part][0]},\"{x.k}\",{x.on:F4},{x.off:F4}");
                File.AppendAllLines(Path.Combine(Out, "deltas.csv"), lines);
            }
            Log($"{Spots[spot]} {(part < 0 ? "base" : Parts[part][0])}: done");
            SessionState.SetInt("eab.step", 1);
            SessionState.SetFloat("eab.t", now);
        }
    }

    // average self time per marker over the recorded frames (main thread)
    static Dictionary<string, double> Collect()
    {
        int first = ProfilerDriver.firstFrameIndex, last = ProfilerDriver.lastFrameIndex;
        var self = new Dictionary<string, double>(); int n = 0;
        for (int fi = Math.Max(first, last - Frames + 1); fi <= last; fi++)
        {
            using (var v = ProfilerDriver.GetHierarchyFrameDataView(fi, 0, HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName, HierarchyFrameDataView.columnSelfTime, false))
            {
                if (v == null || !v.valid) continue;
                n++;
                var stack = new Stack<int>(); stack.Push(v.GetRootItemID()); var kids = new List<int>();
                while (stack.Count > 0)
                {
                    int id = stack.Pop(); kids.Clear(); v.GetItemChildren(id, kids);
                    foreach (var c in kids)
                    {
                        string nm = v.GetItemName(c);
                        self[nm] = (self.TryGetValue(nm, out var a) ? a : 0) + v.GetItemColumnDataAsSingle(c, HierarchyFrameDataView.columnSelfTime);
                        stack.Push(c);
                    }
                }
            }
        }
        if (n == 0) return self;
        return self.ToDictionary(kv => kv.Key, kv => kv.Value / n);
    }

    static void Finish()
    {
        SessionState.SetInt("eab.step", 0);
        Log("done");
        SessionState.SetInt("eab.exit", 1);
        EditorApplication.ExitPlaymode();
    }
}
