using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-04 (20:12 video 1:52): "there's some weird colliders on this ... canopy". R9DisplayTent's hand-placed thin
// boxes (legs, roof band, covers) sat off the fabric: the covers floated ~0.3 m above the ground and the rotated boxes
// stuck out past the cloth. They go; the canopy's own mesh becomes its collider (a non-convex MeshCollider on each
// renderer: the frame and the fabric exactly, the open front stays open). Idempotent. Does not save.
public static class R9CanopyMesh
{
    public static string Apply()
    {
        var tent = GameObject.Find("StageCamp/StageTentSpot/DisplayTent"); if (tent == null) return "[R9CanopyMesh] no DisplayTent";
        int gone = 0, made = 0;
        foreach (var b in tent.GetComponentsInChildren<BoxCollider>(true).ToList())
        {
            var g = b.gameObject;
            Object.DestroyImmediate(b); gone++;
            if (g.name.StartsWith("col_") && g.GetComponents<Component>().Length == 1 && g.transform.childCount == 0) Object.DestroyImmediate(g);
        }
        foreach (var mf in tent.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            var mc = mf.GetComponent<MeshCollider>(); if (mc == null) mc = mf.gameObject.AddComponent<MeshCollider>();
            mc.sharedMesh = mf.sharedMesh; mc.convex = false; mc.isTrigger = false; made++;
            EditorUtility.SetDirty(mc);
        }
        EditorSceneManager.MarkSceneDirty(tent.scene);
        return $"[R9CanopyMesh] {gone} boxes removed, {made} mesh colliders on the canopy's own meshes";
    }
}
