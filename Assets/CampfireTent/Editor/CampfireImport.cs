using UnityEditor;
using UnityEngine;

// Import rules for the campfire/tent kit's CC0 models, textures and sounds (Assets/CampfireTent/Models, Textures,
// Audio): no axis rotation on the root, no FBX materials (CampfireSetup builds Standard materials), normal maps
// marked as such, packed metal/smoothness maps linear, small textures, mono sounds.
public class CampfireImport : AssetPostprocessor
{
    void OnPreprocessModel()
    {
        if (!assetPath.Contains("/CampfireTent/Models/")) return;
        var m = (ModelImporter)assetImporter;
        m.bakeAxisConversion = true;
        m.materialImportMode = ModelImporterMaterialImportMode.None;
        m.importAnimation = false; m.importCameras = false; m.importLights = false;
        m.isReadable = false;
        m.meshCompression = ModelImporterMeshCompression.Off;
        m.importNormals = ModelImporterNormals.Import;
        m.importTangents = ModelImporterTangents.CalculateMikk;
        m.addCollider = false;
    }

    void OnPreprocessTexture()
    {
        if (!assetPath.Contains("/CampfireTent/Textures/")) return;
        var t = (TextureImporter)assetImporter;
        bool normal = assetPath.Contains("_normal");
        bool linear = assetPath.Contains("_ms.");
        t.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        t.sRGBTexture = !normal && !linear;
        t.mipmapEnabled = true;
        t.maxTextureSize = 1024;
        t.textureCompression = TextureImporterCompression.CompressedHQ;
        t.alphaSource = assetPath.Contains("scorch_albedo") || linear ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
        if (assetPath.Contains("scorch_albedo")) { t.alphaIsTransparency = true; t.mipMapsPreserveCoverage = true; t.alphaTestReferenceValue = 0.5f; t.wrapMode = TextureWrapMode.Clamp; }
    }

    void OnPreprocessAudio()
    {
        if (!assetPath.Contains("/CampfireTent/Audio/")) return;
        var a = (AudioImporter)assetImporter;
        a.forceToMono = true;
        var s = a.defaultSampleSettings;
        bool loop = assetPath.Contains("crackle");
        s.loadType = loop ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
        s.compressionFormat = AudioCompressionFormat.Vorbis; s.quality = 0.6f;
        a.defaultSampleSettings = s;
        a.loadInBackground = false;
    }
}
