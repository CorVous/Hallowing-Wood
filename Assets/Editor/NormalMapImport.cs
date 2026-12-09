using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;

// Cor's rule (2026-12-02): normal maps are always imported as Normal Map, so Unity never stops on its
// "NormalMap settings / Fix now" window. Any texture whose file name marks it as a normal map (..._normal, NormalGL,
// _nor_gl, _nrm, "Normal 1") is set to TextureImporterType.NormalMap when it is imported, whichever kit brought it in.
// Only textures still at Default are changed, so a deliberate other type (e.g. a raw data map) is left alone.
public class NormalMapImport : AssetPostprocessor
{
    static readonly Regex Name = new Regex(@"(normal|(^|[_\-\s])(nrm|nor|nor_gl|nor_dx)([_\-\s.]|\d|$))", RegexOptions.IgnoreCase);

    public static bool LooksNormal(string path) => Name.IsMatch(Path.GetFileNameWithoutExtension(path));

    void OnPreprocessTexture()
    {
        var ti = (TextureImporter)assetImporter;
        if (ti.textureType == TextureImporterType.Default && LooksNormal(assetPath)) ti.textureType = TextureImporterType.NormalMap;
    }
}
