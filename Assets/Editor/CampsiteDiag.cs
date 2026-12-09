using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class CampsiteDiag
{
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity", OpenSceneMode.Single);
        foreach (var ub in Object.FindObjectsOfType<VRC.Udon.UdonBehaviour>(true))
        {
            var names = ub.publicVariables.VariableSymbols.ToArray();
            Debug.Log($"[Diag] UB {ub.name} program={(ub.programSource ? ub.programSource.name : "null")} vars={names.Length}");
            foreach (var n in new[] { "Atmosphere", "BottomColor", "BottomDensity", "TopHeight", "Density" })
                if (ub.publicVariables.TryGetVariableValue(n, out object v)) Debug.Log($"[Diag]   {n} = {v}");
        }
        foreach (var b in Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b && (b.GetType().Name == "VolumetricFogManager")))
        {
            var so = new SerializedObject(b);
            Debug.Log($"[Diag] proxy {b.GetType().Name} BottomColor={so.FindProperty("BottomColor")?.colorValue} BottomDensity={so.FindProperty("BottomDensity")?.floatValue} Atmosphere={so.FindProperty("Atmosphere")?.boolValue}");
        }
        var bark = Object.FindObjectsOfType<MeshRenderer>().FirstOrDefault(r => r.name.Contains("_bark"));
        if (bark)
        {
            var m = bark.sharedMaterial; var mesh = bark.GetComponent<MeshFilter>().sharedMesh;
            Debug.Log($"[Diag] bark {bark.name} shader={m.shader.name} supported={m.shader.isSupported} tex={m.mainTexture} uv0={mesh.uv.Length} verts={mesh.vertexCount} errors={ShaderUtil.ShaderHasError(m.shader)}");
        }
    }
}
