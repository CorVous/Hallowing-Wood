// Per-object cost test world (12-05, Cor: "identify the exact mechanism"): one small scene with groups of N identical
// objects that differ by one component each, switched on one group at a time by PerfProfiler (load-type systems) in a
// real VRChat client. The frame-time rise per group / N = what one such object costs per frame in VRChat.
// Batch: -executeMethod ObjCostTest.Build ; then Campsite/tools/prof_run.sh <out>.
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ObjCostTest
{
    const string ScenePath = "Assets/LoadTest/ObjCost/ObjCost.unity";
    const int N = 1000;

    public static void Build()
    {
        string result;
        try { result = Make(); } catch (System.Exception e) { result = "FAILED " + e; }
        File.AppendAllText(@"D:\VRChat Worlds\Campsite\_perfprobe.txt", System.DateTime.Now.ToString("s") + " objcost: " + result + "\n");
        EditorApplication.Exit(result.StartsWith("built") ? 0 : 1);
    }

    static string Make()
    {
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
        foreach (var n in new[] { "CostNone", "CostManual", "CostContinuous" })
        {
            string cs = "Assets/LoadTest/ObjCost/" + n + ".cs", asset = "Assets/LoadTest/ObjCost/" + n + ".asset";
            if (AssetDatabase.LoadAssetAtPath<UdonSharp.UdonSharpProgramAsset>(asset) == null)
            {
                var pa = ScriptableObject.CreateInstance<UdonSharp.UdonSharpProgramAsset>();
                pa.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(cs);
                AssetDatabase.CreateAsset(pa, asset);
            }
        }
        AssetDatabase.SaveAssets();
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
        if (EditorUtility.scriptCompilationFailed) return "compile failed";

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var world = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.vrchat.worlds/Samples/UdonExampleScene/Prefabs/VRCWorld.prefab"));
        world.transform.position = new Vector3(0, 0.1f, -6);
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane); floor.transform.localScale = new Vector3(20, 1, 20);
        var cubeMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        var mat = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Material.mat");
        var groups = new List<(string, GameObject)>();
        GameObject Group(string name, System.Action<GameObject> add)
        {
            var root = new GameObject(name);
            for (int i = 0; i < N; i++)
            {
                var g = new GameObject(name + "_" + i);
                g.transform.SetParent(root.transform, false);
                g.transform.localPosition = new Vector3((i % 40) * 0.25f - 5f, 0.1f + (i / 40) * 0.25f, 6f);   // a wall in view
                g.transform.localScale = Vector3.one * 0.2f;
                add(g);
            }
            root.SetActive(true);
            groups.Add((name, root));
            return root;
        }
        void Cube(GameObject g) { g.AddComponent<MeshFilter>().sharedMesh = cubeMesh; g.AddComponent<MeshRenderer>().sharedMaterial = mat; }
        void Col(GameObject g) { g.AddComponent<BoxCollider>(); }
        void RbK(GameObject g) { var rb = g.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false; }
        void RbS(GameObject g) { var rb = g.AddComponent<Rigidbody>(); rb.isKinematic = false; rb.useGravity = false; rb.Sleep(); }
        void Pick(GameObject g) { g.AddComponent<VRC.SDK3.Components.VRCPickup>(); }
        void OSync(GameObject g) { g.AddComponent<VRC.SDK3.Components.VRCObjectSync>(); }

        Group("empty", g => { });
        Group("cube", g => Cube(g));
        Group("cube+collider", g => { Cube(g); Col(g); });
        Group("cube+collider+rb kinematic", g => { Cube(g); Col(g); RbK(g); });
        Group("cube+collider+rb dynamic", g => { Cube(g); Col(g); RbS(g); });
        Group("pickup (cube+col+rb kin)", g => { Cube(g); Col(g); RbK(g); Pick(g); });
        Group("pickup+objectsync", g => { Cube(g); Col(g); RbK(g); Pick(g); OSync(g); });
        Group("cube+udon none", g => { Cube(g); g.AddUdonSharpComponent<CostNone>(); });
        Group("cube+udon manual", g => { Cube(g); g.AddUdonSharpComponent<CostManual>(); });
        Group("cube+udon continuous", g => { Cube(g); g.AddUdonSharpComponent<CostContinuous>(); });
        Group("pickup+objectsync+udon manual", g => { Cube(g); Col(g); RbK(g); Pick(g); OSync(g); g.AddUdonSharpComponent<CostNone>(); });

        // the profiler: one spot facing the wall; every group is a load-type system (switched on to measure)
        var go = new GameObject("PerfProfiler");
        var p = UdonSharpEditor.UdonSharpUndo.AddComponent<PerfProfiler>(go);
        p.spots = new[] { new Vector3(0, 0.1f, -2), new Vector3(0, 0.1f, -2.01f), new Vector3(0, 0.1f, -2.02f) };
        p.facing = new[] { Quaternion.identity, Quaternion.identity, Quaternion.identity };
        p.spotNames = new[] { "wall_a", "wall_b", "wall_c" };
        var names = new List<string> { "null" }; var kinds = new List<int> { 0 };
        var objs = new List<GameObject>();
        var os = new List<int> { 0, 0 };   // the null control: no objects
        foreach (var (n, r) in groups) { names.Add(n); kinds.Add(1); objs.Add(r); os.Add(objs.Count); }
        p.sysNames = names.ToArray(); p.sysKind = kinds.ToArray();
        p.objStart = os.ToArray(); p.objs = objs.ToArray();
        p.ubStart = new int[names.Count + 1]; p.ubs = new VRC.Udon.UdonBehaviour[0];
        p.behStart = new int[names.Count + 1]; p.behs = new Behaviour[0];
        p.rendStart = new int[names.Count + 1]; p.rends = new Renderer[0];
        p.colStart = new int[names.Count + 1]; p.cols = new Collider[0];
        p.rbStart = new int[names.Count + 1]; p.rbs = new Rigidbody[0];
        p.startDelay = 15f; p.measure = 4f; p.switchSettle = 2f;
        UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(p);

        EditorSceneManager.SaveScene(scene, ScenePath);
        return CampsiteVRC.BuildOpenScene() + $" ({groups.Count} groups of {N})";
    }
}
