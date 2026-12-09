using System.Linq;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;

// 12-08 (Cor's queue: "fork picks up food"). Every fork (Supply/CampKit/Forks pool: the R9Utensils fork and its copies)
// gets CookFork and a "Tip" child between the tines, 1 cm in from their points (from the model's own vertices: the
// fork lies along +X with its tines at +X). The fork's pickup Use text becomes "Spear / eat". Kitchen: the one the eating
// spoons use. Idempotent. Saves the scene.
// Run: Unity -batchmode -quit -projectPath ... -executeMethod R14Fork.Run
public static class R14Fork
{
    const string Asset = "Assets/Cooking/Scripts/CookFork.asset";

    public static void Run()
    {
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(Asset) == null)
        {
            var pa = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
            pa.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Cooking/Scripts/CookFork.cs");
            AssetDatabase.CreateAsset(pa, Asset); AssetDatabase.SaveAssets();
        }
        UdonSharpCompilerV1.CompileSync();
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        Debug.Log("[R14Fork] " + Apply());
        Debug.Log("[R14Fork] network ids: " + R33Query.Nid());   // the forks now carry an UdonBehaviour: they need ids
        EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
    }

    // network ids only (the first run left them out)
    public static void RunNid()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        Debug.Log("[R14Fork] network ids: " + R33Query.Nid());
        EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
    }

    public static string Apply()
    {
        var spoon = Object.FindObjectsOfType<CookSpoon>(true).FirstOrDefault(s => s.eat && s.kitchen != null) ?? Object.FindObjectsOfType<CookSpoon>(true).FirstOrDefault(s => s.kitchen != null);
        var kitchen = spoon != null ? spoon.kitchen : Object.FindObjectOfType<CookKitchen>(true);
        if (kitchen == null) return "no CookKitchen: nothing done";
        var forks = Object.FindObjectsOfType<VRCPickup>(true).Where(p => p.InteractionText == "Fork" && p.name.StartsWith("Fork")).Select(p => p.gameObject).ToArray();
        int n = 0; Vector3 tipAt = Vector3.zero;
        foreach (var g in forks)
        {
            // tines: the vertices in the last 6 % of the fork's length (+X), in the fork's own space
            var mfs = g.GetComponentsInChildren<MeshFilter>(true).Where(m => m.sharedMesh != null).ToArray();
            if (mfs.Length == 0) continue;
            var pts = mfs.SelectMany(m => m.sharedMesh.vertices.Select(v => g.transform.InverseTransformPoint(m.transform.TransformPoint(v)))).ToArray();
            float hi = pts.Max(p => p.x), lo = pts.Min(p => p.x), L = hi - lo;
            var tines = pts.Where(p => p.x >= hi - 0.06f * L).ToArray();
            var c = new Vector3(hi - 0.01f, tines.Average(p => p.y), tines.Average(p => p.z));
            var tip = g.transform.Find("Tip") ?? new GameObject("Tip").transform;
            tip.SetParent(g.transform, false); tip.localPosition = c; tip.localRotation = Quaternion.identity; tip.localScale = Vector3.one;
            tip.gameObject.layer = g.layer;
            var cf = g.GetComponent<CookFork>() ?? g.AddUdonSharpComponent<CookFork>();
            cf.kitchen = kitchen; cf.tip = tip;
            UdonSharpEditorUtility.CopyProxyToUdon(cf); EditorUtility.SetDirty(cf);
            var pk = g.GetComponent<VRCPickup>(); pk.UseText = "Spear / eat"; EditorUtility.SetDirty(pk);
            tipAt = c; n++;
        }
        EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        return $"{n} forks got CookFork (tip at {tipAt.x:F3},{tipAt.y:F3},{tipAt.z:F3} in the fork), kitchen {kitchen.name}";
    }
}
