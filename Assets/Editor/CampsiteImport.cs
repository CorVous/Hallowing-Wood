using UnityEditor;
using UnityEngine;

// Import rules for the generated trees: no axis rotation on the root, no FBX materials,
// coverage-preserving mips for alpha-tested foliage, normal maps marked as such.
public class CampsiteImport : AssetPostprocessor
{
    void OnPreprocessModel()
    {
        if (!assetPath.Contains("/Campsite/Trees/") && !assetPath.Contains("/Campsite/Props/")) return;
        var m = (ModelImporter)assetImporter;
        m.bakeAxisConversion = true;
        m.materialImportMode = ModelImporterMaterialImportMode.None;
        m.importAnimation = false;
        m.importCameras = false; m.importLights = false;
        m.isReadable = false;
        m.meshCompression = ModelImporterMeshCompression.Off;
        m.importNormals = ModelImporterNormals.Import;
        m.importTangents = ModelImporterTangents.CalculateMikk;
    }

    void OnPreprocessTexture()
    {
        if (!assetPath.Contains("/Campsite/Trees/") && !assetPath.Contains("/Campsite/Props/") && !assetPath.Contains("/Campsite/Ground/")) return;
        var t = (TextureImporter)assetImporter;
        bool normal = assetPath.Contains("_normal") || assetPath.Contains("_nor_");
        t.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        t.sRGBTexture = !normal;
        t.mipmapEnabled = true;
        t.maxTextureSize = 2048;
        t.textureCompression = TextureImporterCompression.CompressedHQ;
        if (!normal && (assetPath.Contains("fir_albedo") || assetPath.Contains("_imp_albedo")))
        {
            t.alphaIsTransparency = true;
            t.mipMapsPreserveCoverage = true;
            t.alphaTestReferenceValue = 0.4f;
        }
        if (assetPath.Contains("_imp_")) t.wrapMode = TextureWrapMode.Clamp;
    }
}
