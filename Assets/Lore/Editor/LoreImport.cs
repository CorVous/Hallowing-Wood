using UnityEditor;

// Import rules for the lore props (Assets/Lore/Models, Assets/Lore/Audio), the same as the campfire kit's
// (CampfireImport): Blender FBX with the axis conversion baked into the meshes, no FBX materials (R7Lore makes Prop Fade
// ones), and mono 3D one-shot sounds.
public class LoreImport : AssetPostprocessor
{
    public static void Apply(ModelImporter m)
    {
        m.bakeAxisConversion = true;
        m.materialImportMode = ModelImporterMaterialImportMode.None;
        m.importAnimation = false; m.importCameras = false; m.importLights = false;
        m.isReadable = false;
        m.meshCompression = ModelImporterMeshCompression.Off;
        m.importNormals = ModelImporterNormals.Import;
        m.importTangents = ModelImporterTangents.CalculateMikk;
        m.addCollider = false;
    }

    public static void Apply(AudioImporter a)
    {
        a.forceToMono = true;
        var s = a.defaultSampleSettings;
        s.loadType = UnityEngine.AudioClipLoadType.DecompressOnLoad;
        s.compressionFormat = UnityEngine.AudioCompressionFormat.Vorbis; s.quality = 0.6f;
        a.defaultSampleSettings = s;
        a.loadInBackground = false;
    }

    void OnPreprocessModel() { if (assetPath.Contains("/Lore/Models/")) Apply((ModelImporter)assetImporter); }
    void OnPreprocessAudio() { if (assetPath.Contains("/Lore/Audio/")) Apply((AudioImporter)assetImporter); }
}
