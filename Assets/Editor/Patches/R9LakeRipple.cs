using UnityEditor;
using UnityEngine;

// Cor 12-04 VR test: "Can you give the lake a little bit of movement? It's a bit uncanny how it barely moves... maybe from
// the center it ripples toward the coast". Turns on the lake ripples that Tools/mochie_water_ripple.py adds to Mochie's
// Water shader (rings out from the main basin's centre in sets, plus a small gusty wind ripple, normals only, no texture
// fetch), on water_lake.mat only: the river keeps the shader's default (off). Also scrolls the two detail normal maps
// 1.5x faster (only while they still hold the values the lake was built with, so a hand-tuned value is left alone).
// Touches the material asset only (saved here), not the scene. Idempotent: every value is absolute.
// Run Tools/mochie_water_ripple.py first: without it the values are stored but nothing draws them (logged).
public static class R9LakeRipple
{
    const string LakeMat = "Assets/Campsite/Generated/water_lake.mat";
    // the main basin's centre (CampsiteLayout.LakeBlobs[0], 160,-14): the rings reach every arm from here
    static readonly Vector4 Ripple = new Vector4(160f, -14f, 0.06f, 1f);        // centre x, z, ring slope, on
    static readonly Vector4 Ripple2 = new Vector4(3f, 0.7f, 0.025f, 0.8f);      // ring wavelength m, ring speed m/s, wind slope, wind wavelength m
    static readonly Vector4 Scroll0Was = new Vector4(0.008f, 0.005f, 0f, 0f), Scroll1Was = new Vector4(-0.007f, -0.006f, 0f, 0f);
    const float ScrollMult = 1.5f;

    public static string Apply()
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(LakeMat);
        if (m == null) return "[R9LakeRipple] no " + LakeMat;
        string log = "[R9LakeRipple] shader " + (m.shader != null ? m.shader.name : "none");
        if (!m.HasProperty("_CampRipple")) log += " | WARNING: shader has no _CampRipple (run Tools/mochie_water_ripple.py, then this again)";
        m.SetVector("_CampRipple", Ripple);
        m.SetVector("_CampRipple2", Ripple2);
        log += $" | _CampRipple {Ripple} _CampRipple2 {Ripple2}";
        log += Scroll(m, "_NormalMapScroll0", Scroll0Was);
        log += Scroll(m, "_NormalMapScroll1", Scroll1Was);
        EditorUtility.SetDirty(m);
        AssetDatabase.SaveAssetIfDirty(m);
        return log;
    }

    static string Scroll(Material m, string prop, Vector4 was)
    {
        if (!m.HasProperty(prop)) return $" | no {prop}";
        Vector4 v = m.GetVector(prop), want = was * ScrollMult;
        if ((v - want).sqrMagnitude < 1e-10f) return $" | {prop} already {v}";
        if ((v - was).sqrMagnitude > 1e-10f) return $" | {prop} left at {v} (not the built value)";
        m.SetVector(prop, want);
        return $" | {prop} {v} -> {want}";
    }
}
