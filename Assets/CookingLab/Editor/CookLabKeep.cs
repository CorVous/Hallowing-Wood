// The camp's shader stripper (Assets/Editor/CampsiteShaderStrip) drops every variant that receives a shadow, because the
// camp's sun casts none. This scene's sun does. While this scene, and only this one, is being built, the shadow
// receiving variants of the shaders it draws are taken aside before that stripper runs and put back after it.
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDKBase.Editor.BuildPipeline;

public class CookLabKeepAsk : IVRCSDKBuildRequestedCallback
{
    public int callbackOrder => 0;
    public bool OnBuildRequested(VRCSDKRequestedBuildType type)
    {
        CookLabKeepTake.on = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path == "Assets/CookingLab/CookingLab.unity"; CookLabKeepTake.back = 0; CookLabKeepTake.names.Clear();
        return true;
    }
}

public class CookLabKeepTake : IPreprocessShaders
{
    public static bool on; public static int back; public static readonly HashSet<string> names = new HashSet<string>();
    public static readonly List<ShaderCompilerData> aside = new List<ShaderCompilerData>();
    static readonly ShaderKeyword[] Shadow = { new ShaderKeyword("SHADOWS_SCREEN"), new ShaderKeyword("SHADOWS_DEPTH"), new ShaderKeyword("SHADOWS_CUBE"), new ShaderKeyword("SHADOWS_SOFT") };
    static readonly ShaderKeyword[] Baked = { new ShaderKeyword("LIGHTMAP_ON"), new ShaderKeyword("DIRLIGHTMAP_COMBINED"), new ShaderKeyword("DYNAMICLIGHTMAP_ON"), new ShaderKeyword("LIGHTMAP_SHADOW_MIXING"), new ShaderKeyword("SHADOWS_SHADOWMASK") };
    public int callbackOrder => 9;
    public void OnProcessShader(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
    {
        aside.Clear(); if (!on || (snippet.passType != PassType.ForwardBase && snippet.passType != PassType.ForwardAdd)) return;
        foreach (var d in data) if (Shadow.Any(k => d.shaderKeywordSet.IsEnabled(k)) && !Baked.Any(k => d.shaderKeywordSet.IsEnabled(k))) aside.Add(d);
    }
}

public class CookLabKeepReturn : IPreprocessShaders
{
    public int callbackOrder => 11;
    public void OnProcessShader(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
    {
        if (!CookLabKeepTake.on || CookLabKeepTake.aside.Count == 0) return;
        foreach (var d in CookLabKeepTake.aside) data.Add(d);
        CookLabKeepTake.back += CookLabKeepTake.aside.Count; if (CookLabKeepTake.names.Add(shader.name)) Debug.Log("[CookLabKeep] shadows kept for " + shader.name); CookLabKeepTake.aside.Clear();
    }
}
