using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

// 12-07: the trees' meshes (every renderer under the Forest root without a collider of its own) go to layer 24 "Trees",
// so CampGraphics can stop drawing far trees in Balanced / Performance (VRCCameraSettings.LayerCullDistances).
// Layer 24 is a fresh user layer: the reference camera draws every layer and it collides like Default (the renderers
// carry no colliders anyway). Prefab sources are changed in the prefab asset; plain scene objects in place. Idempotent.
public static class R10TreeLayer
{
    const int Trees = 24;

    public static string Apply()
    {
        var forest = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == "Forest");
        if (forest == null) return "no Forest";
        var prefabs = new HashSet<string>(); int scene = 0, inPrefabs = 0;
        foreach (var r in forest.GetComponentsInChildren<Renderer>(true))
        {
            if (r.GetComponent<Collider>() != null) continue;
            var src = PrefabUtility.GetCorrespondingObjectFromOriginalSource(r.gameObject);
            if (src != null && src != r.gameObject) { prefabs.Add(AssetDatabase.GetAssetPath(src)); continue; }
            if (r.gameObject.layer != Trees) { r.gameObject.layer = Trees; EditorUtility.SetDirty(r.gameObject); }
            scene++;
        }
        foreach (var path in prefabs)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                if (r.GetComponent<Collider>() == null && r.gameObject.layer != Trees) { r.gameObject.layer = Trees; inPrefabs++; }
            PrefabUtility.SaveAsPrefabAsset(root, path);
            PrefabUtility.UnloadPrefabContents(root);
        }
        // scene overrides of the layer on prefab instances would win over the prefab: drop them
        int cleared = 0;
        foreach (var r in forest.GetComponentsInChildren<Renderer>(true))
        {
            if (r.GetComponent<Collider>() != null || r.gameObject.layer == Trees) continue;
            if (PrefabUtility.IsPartOfPrefabInstance(r.gameObject)) { r.gameObject.layer = Trees; EditorUtility.SetDirty(r.gameObject); cleared++; }
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(forest.scene);
        return $"trees layer: {prefabs.Count} prefabs ({inPrefabs} renderers moved), {scene} scene renderers, {cleared} instance overrides set; prefabs: {string.Join(", ", prefabs.Select(System.IO.Path.GetFileNameWithoutExtension))}";
    }
}
