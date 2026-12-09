using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Runs patch steps in a batch-mode editor when no editor window can be used (12-04: the GUI editor stopped at the
// input-backends dialog and nobody was at the desk). Unity.exe -batchmode -projectPath ... -executeMethod R33Batch.Run
//   -r33steps "compile;R9PierWindows;save" [-r33log path]
// Steps: compile (UdonSharp CompileSync), save (the scene), refresh, <Class> (Class.Apply()), <Class.Method> (a static
// method with no arguments). Each result goes to the log; a failed step stops the run (nothing after it, no save).
public static class R33Batch
{
    const string Scene = "Assets/Campsite/TestForestVRC.unity";

    public static void Run()
    {
        string steps = Arg("-r33steps") ?? "";
        string logPath = Arg("-r33log") ?? "D:/VRChat Worlds/Campsite/mech/r33/batch_log.txt";
        var log = new List<string>();
        int code = 0;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(logPath));
            var scene = EditorSceneManager.OpenScene(Scene, OpenSceneMode.Single);
            log.Add("opened " + scene.path);
            foreach (var raw in steps.Split(';'))
            {
                var s = raw.Trim(); if (s.Length == 0) continue;
                log.Add("== " + s);
                File.WriteAllText(logPath, string.Join("\n", log) + "\n(running)");
                try
                {
                    if (s == "compile") { UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync(); log.Add(EditorUtility.scriptCompilationFailed ? "COMPILE FAILED" : "compiled"); }
                    else if (s == "save") { log.Add(EditorSceneManager.SaveScene(scene) ? "saved" : "SAVE FAILED"); AssetDatabase.SaveAssets(); }
                    else if (s == "refresh") { AssetDatabase.Refresh(); log.Add("refreshed"); }
                    else if (s.StartsWith("mkprog:"))
                    {
                        // mkprog:Assets/.../Name.cs -> Name.asset (UdonSharpProgramAsset) beside it
                        string cs = s.Substring(7), asset = cs.Substring(0, cs.Length - 3) + ".asset";
                        if (AssetDatabase.LoadAssetAtPath<UdonSharp.UdonSharpProgramAsset>(asset) != null) log.Add("exists " + asset);
                        else
                        {
                            var pa = ScriptableObject.CreateInstance<UdonSharp.UdonSharpProgramAsset>();
                            pa.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(cs);
                            if (pa.sourceCsScript == null) throw new Exception("no script " + cs);
                            AssetDatabase.CreateAsset(pa, asset); AssetDatabase.SaveAssets();
                            log.Add("made " + asset);
                        }
                    }
                    else
                    {
                        string cls = s, meth = "Apply";
                        int dot = s.LastIndexOf('.');
                        if (dot > 0) { cls = s.Substring(0, dot); meth = s.Substring(dot + 1); }
                        var t = Type.GetType(cls + ", Assembly-CSharp-Editor") ?? Type.GetType(cls + ", Assembly-CSharp");
                        if (t == null) throw new Exception("no class " + cls);
                        var m = t.GetMethod(meth, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                        if (m == null) throw new Exception("no static " + cls + "." + meth + "()");
                        var r = m.Invoke(null, null);
                        log.Add(r != null ? r.ToString() : "done");
                    }
                }
                catch (Exception e)
                {
                    log.Add("FAILED " + (e.InnerException ?? e));
                    code = 1;
                    break;
                }
            }
        }
        catch (Exception e) { log.Add("FAILED " + e); code = 1; }
        File.WriteAllText(logPath, string.Join("\n", log) + "\n(exit " + code + ")\n");
        EditorApplication.Exit(code);
    }

    static string Arg(string name)
    {
        var a = Environment.GetCommandLineArgs();
        for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
        return null;
    }
}
