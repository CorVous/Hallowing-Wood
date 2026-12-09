using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-04 (20:12 video 9:25): "these teleport screens should not be collidable". Each LightsKit/TeleportSpots/*/
// TeleportBoard canvas has a BoxCollider (the VRChat pointer needs it) on the Default layer, which players bump into.
// The collider's object goes to layer 17 Walkthrough (players pass through, the pointer still hits it, as pickups on
// that layer show). Idempotent. Does not save.
public static class R9TeleportWalk
{
    const int Walkthrough = 17;
    public static string Apply()
    {
        var root = GameObject.Find("LightsKit/TeleportSpots"); if (root == null) return "[R9TeleportWalk] no LightsKit/TeleportSpots";
        int n = 0;
        foreach (var c in root.GetComponentsInChildren<BoxCollider>(true).Where(c => c.GetComponentInParent<Canvas>(true) != null))
            if (c.gameObject.layer != Walkthrough) { c.gameObject.layer = Walkthrough; EditorUtility.SetDirty(c.gameObject); n++; }
        EditorSceneManager.MarkSceneDirty(root.scene);
        return $"[R9TeleportWalk] {n} teleport board colliders moved to layer {Walkthrough} (walk-through)";
    }
}
