using UnityEditor;
using UnityEngine;
#if UNITY_POST_PROCESSING_STACK_V2
using UnityEngine.Rendering.PostProcessing;
#endif

// Post-processing (Unity PPv2, which VRChat supports): ACES grading for the overcast rain look, soft ambient
// occlusion where things meet the ground, a little bloom on wet highlights, a faint vignette.
public static class CampsitePost
{
    const string ProfilePath = "Assets/Campsite/Generated/campsite_post.asset";

    static int PostLayer()
    {
        int l = LayerMask.NameToLayer("PostProcessing");
        return l >= 0 ? l : 0;
    }

    public static void Setup()
    {
#if UNITY_POST_PROCESSING_STACK_V2
        var profile = AssetDatabase.LoadAssetAtPath<PostProcessProfile>(ProfilePath);
        if (profile == null) { profile = ScriptableObject.CreateInstance<PostProcessProfile>(); AssetDatabase.CreateAsset(profile, ProfilePath); }
        T Get<T>() where T : PostProcessEffectSettings
        {
            var s = profile.GetSetting<T>();
            if (s == null) { s = profile.AddSettings<T>(); AssetDatabase.AddObjectToAsset(s, profile); }
            s.enabled.Override(true);
            return s;
        }
        var cg = Get<ColorGrading>();
        cg.gradingMode.Override(GradingMode.HighDefinitionRange);
        cg.tonemapper.Override(Tonemapper.ACES);
        cg.postExposure.Override(-0.15f);
        cg.saturation.Override(0f);
        cg.contrast.Override(16f);
        cg.temperature.Override(-4f);
        var ao = Get<AmbientOcclusion>();
        ao.mode.Override(AmbientOcclusionMode.MultiScaleVolumetricObscurance);
        ao.intensity.Override(0.65f);
        ao.thicknessModifier.Override(1.2f);
        var bloom = Get<Bloom>();
        bloom.intensity.Override(0.6f);
        bloom.threshold.Override(1.1f);
        bloom.softKnee.Override(0.5f);
        bloom.diffusion.Override(7f);
        var vig = Get<Vignette>();
        vig.intensity.Override(0.18f);
        vig.smoothness.Override(0.4f);
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();

        var go = new GameObject("PostProcessVolume") { layer = PostLayer() };
        var vol = go.AddComponent<PostProcessVolume>();
        vol.isGlobal = true; vol.priority = 0; vol.weight = 1; vol.sharedProfile = profile;
#else
        Debug.Log("[Campsite] PPv2 not installed; no post-processing");
#endif
    }

    // VRChat takes the post-processing layer from the world descriptor's reference camera
    public static void AddLayer(Camera cam)
    {
#if UNITY_POST_PROCESSING_STACK_V2
        var pl = cam.gameObject.GetComponent<PostProcessLayer>() ?? cam.gameObject.AddComponent<PostProcessLayer>();
        pl.volumeLayer = 1 << PostLayer();
        pl.volumeTrigger = cam.transform;
        pl.antialiasingMode = PostProcessLayer.Antialiasing.None;
        var res = AssetDatabase.LoadAssetAtPath<PostProcessResources>("Packages/com.unity.postprocessing/PostProcessing/PostProcessResources.asset");
        if (res != null) pl.Init(res);
#endif
    }
}
