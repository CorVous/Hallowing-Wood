// Frame-time probe builds (12-05 perf plan, step 1). Never touches TestForestVRC.unity: copies it to
// Assets/LoadTest/PerfProbe.unity (gitignored), changes the copy for one measurement, builds that with BuildOpenScene.
// Batch only, with no editor open on the project:
//   Unity.exe -batchmode -projectPath ... -logFile <log> -executeMethod PerfProbe.Run -perfMode day|night|noupd|avatars
//   day     CampTour (the 12-01 walkthrough spots), world in day
//   night   same, world starts at night (all lanterns/lamps, fog light reach at its night value)
//   noupd   day, with every UdonBehaviour of the per-frame item scripts switched off (upper bound of their cost)
//   avatars the 20 stand-in avatar LoadTour (CampsiteAvatarLoad.Setup), day
//   profile / profile_night  the PerfProfiler switch-off walkthrough (PerfProfileSetup) with the stand-in avatars; run with tools/prof_run.sh
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

public static class PerfProbe
{
    const string Src = "Assets/Campsite/TestForestVRC.unity", Copy = "Assets/LoadTest/PerfProbe.unity";
    const string Log = @"D:\VRChat Worlds\Campsite\_perfprobe.txt";
    // U# scripts with Update / LateUpdate / PostLateUpdate that sit on many pooled items
    static readonly string[] PerFrame = { "CookFood", "CookVessel", "FireMatch", "CampFloat", "SardineTin", "CookSpoon", "CondimentBottle",
        "Axe", "FireTowelRoll", "CookKnife", "FireSteel", "FireLighter", "FireBucket", "FireShovel" };

    public static void Run()
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "-perfMode");
        string mode = i >= 0 && i + 1 < args.Length ? args[i + 1] : "day";
        string result;
        try { result = Build(mode); }
        catch (Exception e) { result = "FAILED " + e; }
        File.AppendAllText(Log, DateTime.Now.ToString("s") + " " + mode + ": " + result + "\n");
        EditorApplication.Exit(result.StartsWith("built") ? 0 : 1);
    }

    public static string Build(string mode)
    {
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
        if (EditorUtility.scriptCompilationFailed) return "compile failed";
        AssetDatabase.DeleteAsset(Copy);
        if (!AssetDatabase.CopyAsset(Src, Copy)) return "copy failed";
        var scene = EditorSceneManager.OpenScene(Copy, OpenSceneMode.Single);
        var world = UnityEngine.Object.FindObjectOfType<VRC_SceneDescriptor>()?.gameObject;
        if (world == null) return "no scene descriptor";
        foreach (var n in new[] { "CampTour", "LoadTour", "AvatarLoad" }) { var old = GameObject.Find(n); if (old) UnityEngine.Object.DestroyImmediate(old); }
        string note = "";

        if (mode == "avatars")
        {
            CampsiteAvatarLoad.Setup(world);
        }
        else if (mode == "itemtest")
        {
            note += ItemSyncTestSetup.Add(world);
        }
        else if (mode.StartsWith("profile"))
        {
            note += PerfProfileSetup.Add(world, true);
        }
        else
        {
            var shots = CampsiteBuild.TourShots();
            var go = new GameObject("CampTour");
            var tour = UdonSharpEditor.UdonSharpUndo.AddComponent<CampTour>(go);
            tour.spots = shots.Select(s => s.pos - new Vector3(0, 1.6f, 0)).ToArray();
            tour.facing = shots.Select(s => { var f = s.target - s.pos; f.y = 0; return Quaternion.LookRotation(f.sqrMagnitude > 1e-4f ? f : Vector3.forward); }).ToArray();
            UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(tour);
            File.WriteAllText(@"D:\VRChat Worlds\Campsite\_vrc_build.txt.tour", string.Join("\n", shots.Select((s, k) => k + "\t" + s.name)));
            note += shots.Length + " spots";
        }

        bool night = mode == "night" || mode == "profile_night";
        var lights = UnityEngine.Object.FindObjectOfType<CampLights>();
        if (lights != null) { lights.night = night; lights.fromLevel = night ? 1 : 0; lights.level = lights.fromLevel; UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(lights); }
        else note += ", no CampLights";

        if (mode == "noupd")
        {
            int off = 0;
            foreach (var ub in UnityEngine.Object.FindObjectsOfType<UdonBehaviour>(true))
            {
                var src = ub.programSource;
                if (src != null && PerFrame.Contains(src.name)) { ub.enabled = false; off++; }
            }
            note += ", per-frame item scripts off: " + off;
        }

        EditorSceneManager.MarkSceneDirty(scene);
        return CampsiteVRC.BuildOpenScene() + " (" + note + ")";
    }
}
