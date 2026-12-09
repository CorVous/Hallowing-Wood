using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRCLightVolumes;

// One VRC Light Volume over the whole map, filled by our own "custom lightmapper": no GI bake. Each voxel gets the
// scene's overcast ambient (cool from above, dark from below, the same trilight the rest of the world uses), dimmed by
// how much canopy is overhead and by how close it is to the ground under the trees. Avatars, pickups and the tree
// shaders that read Light Volumes then darken as they walk in under the canopy. Runtime cost: one small 3D texture.
public static class CampsiteLightVolume
{
    const float VoxelH = 5f, VoxelV = 4f;   // metres per voxel, across and up

    public static bool Bake(UnityEngine.SceneManagement.Scene scene)
    {
        var forest = GameObject.Find("Forest");
        var terrain = Object.FindObjectOfType<Terrain>();
        if (forest == null || terrain == null) { Debug.LogError("[Campsite] light volume: no forest or terrain"); return false; }
        CampsiteGround.Ecology.Build(forest.transform, CampsiteBuild.GroundY);

        // volume box: whole terrain, from below the lowest ground to above the treetops
        var td = terrain.terrainData; var tp = terrain.transform.position;
        float lo = tp.y, hi = tp.y + td.size.y + 35f;
        var go = new GameObject("Light Volume");
        go.transform.position = new Vector3(tp.x + td.size.x / 2, (lo + hi) / 2, tp.z + td.size.z / 2);
        go.transform.localScale = new Vector3(td.size.x, hi - lo, td.size.z);
#if UDONSHARP
        var vol = UdonSharpEditor.UdonSharpUndo.AddComponent<LightVolumeInstance>(go);
#else
        var vol = go.AddComponent<LightVolumeInstance>();
#endif
        vol.AdaptiveResolution = false;
        vol.Resolution = new Vector3Int(Mathf.CeilToInt(td.size.x / VoxelH), Mathf.CeilToInt((hi - lo) / VoxelV), Mathf.CeilToInt(td.size.z / VoxelH));
        vol.Bake = true;
        LightVolumeTools.ApplyRuntimeState(vol, false);

        // register with (or create) the scene's manager: internal API, so by reflection
        var setup = typeof(LightVolumeTools).Assembly.GetType("VRCLightVolumes.LightVolumeSceneSetup");
        var onboard = setup?.GetMethod("OnboardHierarchy", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (onboard == null) { Debug.LogError("[Campsite] light volume: OnboardHierarchy not found"); return false; }
        var args = new object[] { go, null, false };
        onboard.Invoke(null, args);
        var manager = args[1] as LightVolumeManager ?? Object.FindObjectOfType<LightVolumeManager>();
        if (manager == null) { Debug.LogError("[Campsite] light volume: no manager"); return false; }
        manager.BakingMode = 2;   // custom lightmapper
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);   // custom probe textures are stored next to the scene

        var pos = manager.GetCustomProbes(0);
        if (pos == null || pos.Length == 0) { Debug.LogError("[Campsite] light volume: no probe positions"); return false; }
        var sky = RenderSettings.ambientSkyColor; var eq = RenderSettings.ambientEquatorColor; var gr = RenderSettings.ambientGroundColor;
        var l0 = new Vector3[pos.Length]; var l1r = new Vector3[pos.Length]; var l1g = new Vector3[pos.Length]; var l1b = new Vector3[pos.Length];
        for (int i = 0; i < pos.Length; i++)
        {
            var p = pos[i];
            float ground = CampsiteBuild.GroundY(p.x, p.z), hAbove = p.y - ground;
            float shade = CampsiteGround.Ecology.Shade(p.x, p.z);
            // canopy overhead: full shade near the ground under the crowns, opening up toward the treetops
            float under = 1 - Mathf.Clamp01((hAbove - 2f) / 26f);
            float vis = Mathf.Lerp(1f, 0.42f, shade * under);
            float floor = Mathf.Lerp(1f, 0.75f, Mathf.Clamp01(1 - hAbove / 1.5f) * shade);   // a little darker right at the ground
            var sh = new SphericalHarmonicsL2();
            // trilight as SH: sky from above, equator all round, ground from below (same colours as the scene ambient)
            sh.AddAmbientLight(eq * (vis * floor));
            sh.AddDirectionalLight(Vector3.up, (sky - eq) * (vis * floor), 1.6f);
            sh.AddDirectionalLight(Vector3.down, (gr - eq) * 0f + gr * 0.15f * vis, 1f);
            l0[i] = new Vector3(sh[0, 0], sh[1, 0], sh[2, 0]);
            l1r[i] = new Vector3(sh[0, 3], sh[0, 1], sh[0, 2]);
            l1g[i] = new Vector3(sh[1, 3], sh[1, 1], sh[1, 2]);
            l1b[i] = new Vector3(sh[2, 3], sh[2, 1], sh[2, 2]);
        }
        manager.SetCustomProbesBaked(0, l0, l1r, l1g, l1b, false);
        manager.GenerateAtlas();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"[Campsite] light volume: {vol.Resolution} = {pos.Length} probes");
        return true;
    }
}
