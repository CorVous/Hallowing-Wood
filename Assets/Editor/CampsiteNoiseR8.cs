// 12-08 laptop fog: an 8-bit copy of the fog's 3D noise (RED_SIM Noise.asset is 128^3 half floats, one channel),
// every mip copied as it is (max difference 0.002). The froxel build fetches it for every light sample, and the 8-bit
// copy halves what each fetch pulls from memory (R12FogNoiseR8: laptop Full -0.15 to -0.3 ms GPU).
// It is made from the paid RED_SIM pack, so like Assets/RED_SIM it is never committed (.gitignore): the editor makes it
// on load when it is missing, with the fixed GUID the scene's fog manager points at.
// Run by hand: Unity -batchmode -quit -projectPath ... -executeMethod CampsiteNoiseR8.Run
using System.IO;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class CampsiteNoiseR8
{
    public const string Path = "Assets/Campsite/Generated/Noise_R8.asset";
    const string Source = "Assets/RED_SIM/VRCLV Fog/Textures/Noise.asset";
    const string Guid = "952e12b5d7c09b14b9d98b08ddb6068a";   // the scene's fog manager references this

    static CampsiteNoiseR8() { EditorApplication.delayCall += Ensure; }

    public static void Ensure()
    {
        if (File.Exists(Path) || !File.Exists(Source)) return;
        Make();
    }

    public static void Run() { Make(); }

    static void Make()
    {
        var src = AssetDatabase.LoadAssetAtPath<Texture3D>(Source);
        if (src == null) { Debug.LogWarning("[NoiseR8] no " + Source + " (RED_SIM VRCLV Fog not imported)"); return; }
        var dst = new Texture3D(src.width, src.height, src.depth, TextureFormat.R8, src.mipmapCount > 1)
        { wrapMode = src.wrapMode, filterMode = src.filterMode, anisoLevel = src.anisoLevel, name = "Noise_R8" };
        float err = 0f;
        for (int m = 0; m < src.mipmapCount; m++)
        {
            var px = src.GetPixels(m);
            dst.SetPixels(px, m);
            foreach (var c in px) err = Mathf.Max(err, Mathf.Abs(Mathf.Round(Mathf.Clamp01(c.r) * 255f) / 255f - c.r));
        }
        dst.Apply(false, false);
        if (File.Exists(Path)) AssetDatabase.DeleteAsset(Path);
        AssetDatabase.CreateAsset(dst, Path);
        AssetDatabase.SaveAssets();
        // give it the fixed GUID, so the scene's reference finds it on every machine
        string meta = Path + ".meta";
        string text = File.ReadAllText(meta);
        string now = System.Text.RegularExpressions.Regex.Match(text, @"guid: (\w+)").Groups[1].Value;
        if (now != Guid)
        {
            File.WriteAllText(meta, text.Replace("guid: " + now, "guid: " + Guid));
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
        }
        Debug.Log("[NoiseR8] " + src.graphicsFormat + " " + src.width + "^3, " + src.mipmapCount + " mips -> R8 at " + Path + "; max rounding error " + err);
    }
}
