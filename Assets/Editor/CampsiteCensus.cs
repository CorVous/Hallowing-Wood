using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Counts what the exported world holds, per top-level root: renderers, LOD groups, shadow casters, Udon behaviours,
// static-batching flags, materials and instancing. -executeMethod CampsiteCensus.Run -> Campsite/_census.txt
public static class CampsiteCensus
{
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        var sb = new StringBuilder();
        sb.AppendLine("root\tobjects\trenderers\tactiveR\tlodgroups\tshadowOnly\tcasting\tstaticBatch\tudon\tmaterials\tnoInstancing");
        foreach (var root in EditorSceneManager.GetActiveScene().GetRootGameObjects().OrderBy(g => g.name))
        {
            var rs = root.GetComponentsInChildren<Renderer>(true);
            int objs = root.GetComponentsInChildren<Transform>(true).Length;
            var mats = rs.SelectMany(r => r.sharedMaterials).Where(m => m).Distinct().ToArray();
            sb.AppendLine(string.Join("\t", root.name, objs, rs.Length, rs.Count(r => r.enabled && r.gameObject.activeInHierarchy),
                root.GetComponentsInChildren<LODGroup>(true).Length,
                rs.Count(r => r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly),
                rs.Count(r => r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off),
                rs.Count(r => GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.BatchingStatic)),
                root.GetComponentsInChildren<VRC.Udon.UdonBehaviour>(true).Length,
                mats.Length, mats.Count(m => !m.enableInstancing)));
        }
        sb.AppendLine();
        sb.AppendLine("udon program\tcount");
        foreach (var g in Object.FindObjectsOfType<VRC.Udon.UdonBehaviour>(true).GroupBy(u => u.programSource ? u.programSource.name : "?").OrderByDescending(g => g.Count()))
            sb.AppendLine(g.Key + "\t" + g.Count());
        sb.AppendLine();
        sb.AppendLine("lights");
        foreach (var l in Object.FindObjectsOfType<Light>(true))
            sb.AppendLine(l.name + "\t" + l.type + "\t" + l.shadows + "\tenabled=" + (l.enabled && l.gameObject.activeInHierarchy) + "\trange=" + l.range + "\tmode=" + l.lightmapBakeType);
        sb.AppendLine();
        sb.AppendLine("cameras/probes/particles");
        foreach (var c in Object.FindObjectsOfType<Camera>(true)) sb.AppendLine("camera " + c.name + " enabled=" + c.enabled + " tex=" + (c.targetTexture ? c.targetTexture.name : "-"));
        foreach (var p in Object.FindObjectsOfType<ReflectionProbe>(true)) sb.AppendLine("probe " + p.name + " mode=" + p.mode + " refresh=" + p.refreshMode + " res=" + p.resolution);
        foreach (var p in Object.FindObjectsOfType<ParticleSystem>(true)) sb.AppendLine("ps " + p.name + " max=" + p.main.maxParticles);
        var t = Object.FindObjectOfType<Terrain>();
        if (t) sb.AppendLine("terrain detailDist=" + t.detailObjectDistance + " density=" + t.detailObjectDensity + " pixelError=" + t.heightmapPixelError + " basemap=" + t.basemapDistance + " details=" + t.terrainData.detailPrototypes.Length + " draw=" + t.drawTreesAndFoliage + " instanced=" + t.drawInstanced);
        sb.AppendLine("QualitySettings lodBias=" + QualitySettings.lodBias + " pixelLights=" + QualitySettings.pixelLightCount);
        File.WriteAllText("../_census.txt", sb.ToString());
        Debug.Log("[Census] done");
    }
}
