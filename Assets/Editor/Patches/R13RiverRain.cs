using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// 12-08 (Cor's queue: "river rain: drops fall through the river"). Under every river water renderer (the river ribbon and
// the wrap's river ends: material water_river*) a child "RainSurface" draws the same mesh 2 cm lower with
// Campsite/Rain Surface Only, on Default (in the rain's Surface Layers). Only the rain capture sees it, so drops, ripples
// and splashes now stop at the river's water. Idempotent (replaces earlier copies). Saves the scene.
// Run: Unity -batchmode -quit -projectPath ... -executeMethod R13RiverRain.Run
public static class R13RiverRain
{
    const string MatPath = "Assets/Campsite/Generated/rain_surface_only.mat";

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        Debug.Log("[R13RiverRain] " + Apply());
        EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
    }

    public static string Apply()
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        if (mat == null) { mat = new Material(Shader.Find("Campsite/Rain Surface Only")) { name = "rain_surface_only" }; AssetDatabase.CreateAsset(mat, MatPath); }
        int n = 0; long verts = 0;
        var waters = Object.FindObjectsOfType<MeshRenderer>(true)
            .Where(r => r.sharedMaterial != null && r.sharedMaterial.name.StartsWith("water_river") && r.name != "RainSurface").ToArray();
        foreach (var r in waters)
        {
            var mf = r.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
            foreach (Transform c in r.transform.Cast<Transform>().ToArray()) if (c.name == "RainSurface") Object.DestroyImmediate(c.gameObject);
            var go = new GameObject("RainSurface") { layer = 0 };
            go.transform.SetParent(r.transform, false);
            go.transform.position = r.transform.position + Vector3.down * 0.02f;
            go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            var rr = go.AddComponent<MeshRenderer>(); rr.sharedMaterial = mat;
            rr.shadowCastingMode = ShadowCastingMode.Off; rr.receiveShadows = false;
            rr.lightProbeUsage = LightProbeUsage.Off; rr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            rr.allowOcclusionWhenDynamic = false;
            GameObjectUtility.SetStaticEditorFlags(go, 0);
            n++; verts += mf.sharedMesh.vertexCount;
        }
        EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        return n + " river water renderers got a rain surface (" + verts + " vertices): " + string.Join(", ", waters.Select(w => w.name).Distinct());
    }
}
