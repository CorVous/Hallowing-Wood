using UnityEditor;
using UnityEngine;

// 12-06 perf (editor ablation: Physics.Interpolation ~0.1 ms for the items): every pickup's rigidbody starts with
// interpolation off; HeldGhost turns it on while the item flies after a drop and off again once it rests. Idempotent.
public static class R10Interp
{
    public static string Apply()
    {
        int n = 0;
        foreach (var pk in Object.FindObjectsOfType<VRC.SDK3.Components.VRCPickup>(true))
        {
            var rb = pk.GetComponent<Rigidbody>();
            if (rb == null || rb.interpolation == RigidbodyInterpolation.None) continue;
            rb.interpolation = RigidbodyInterpolation.None; EditorUtility.SetDirty(rb); n++;
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        return $"interpolation off at rest on {n} pickup rigidbodies";
    }
}
