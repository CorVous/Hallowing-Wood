using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 12-08 (Cor: "let's do that then yeah"): GitHub refuses files over 100 MB and TestForestVRC.unity was 290 MB, so the
// big scene roots move into prefab assets under Assets/Campsite/ScenePrefabs (the scene keeps prefab instances and
// the cross-prefab references as instance overrides). A subtree over MaxTransforms is split one level down instead,
// so no single prefab file grows past GitHub's limit (BuildingsKit/Woodshed alone was ~110 MB).
// Check: "Dump references" before and after, then compare the two files (every serialized object reference of every
// component in the scene, written as paths: identical means nothing got disconnected).
public static class SceneSplit
{
    const string Dir = "Assets/Campsite/ScenePrefabs/";
    const int MinTransforms = 100;
    static readonly string Out = @"C:\Users\qsjjt\AppData\Local\Temp\claude\s\394773448839\scratchpad\";

    [MenuItem("Tools/Campsite/Scene split/Dump references (before)")] static void DumpA() { Reopen(); Dump(Out + "refs_before.txt"); }
    [MenuItem("Tools/Campsite/Scene split/Dump references (after)")] static void DumpB() { Dump(Out + "refs_after.txt"); }   // run after reopening + "Rewire (in memory)"
    // from disk, so the dump sees what is saved
    static void Reopen() => EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity", OpenSceneMode.Single);

    static string P(Transform t) { var s = t.name; while ((t = t.parent) != null) s = t.name + "/" + s; return s; }

    static string Name(Object o)
    {
        if (o == null) return "null";
        var ap = AssetDatabase.GetAssetPath(o);
        if (!string.IsNullOrEmpty(ap) && !(o is GameObject go0 && go0.scene.IsValid()) && !(o is Component c0 && c0.gameObject.scene.IsValid()))
            return "asset:" + ap + ":" + o.name + ":" + o.GetType().Name;
        if (o is GameObject g) return "go:" + P(g.transform);
        if (o is Component c) return "comp:" + P(c.transform) + ":" + c.GetType().Name + "#" + System.Array.IndexOf(c.GetComponents(c.GetType()), c);
        return "other:" + o.name + ":" + o.GetType().Name;
    }

    public static void Dump(string file)
    {
        var lines = new List<string>();
        var scene = EditorSceneManager.GetActiveScene();
        foreach (var root in scene.GetRootGameObjects())
            foreach (var c in root.GetComponentsInChildren<Component>(true))
            {
                if (c == null) { continue; }
                string me = Name(c);
                var so = new SerializedObject(c);
                var it = so.GetIterator();
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                    if (it.propertyPath == "m_GameObject" || it.propertyPath == "m_PrefabInstance" || it.propertyPath == "m_PrefabAsset" || it.propertyPath == "m_CorrespondingSourceObject") continue;
                    if (it.propertyPath.StartsWith("m_Children") || it.propertyPath == "m_Father") continue;
                    lines.Add(me + "|" + it.propertyPath + " -> " + Name(it.objectReferenceValue));
                }
            }
        lines.Sort(System.StringComparer.Ordinal);
        File.WriteAllLines(file, lines);
        Debug.Log("[SPLIT] " + lines.Count + " references written to " + file);
    }

    [MenuItem("Tools/Campsite/Scene split/Split into prefabs")]
    public static void Split()
    {
        var scene = EditorSceneManager.GetActiveScene();
        Directory.CreateDirectory(Dir);
        SceneRewire.StripMenu();   // links to shared objects are filled back in at build / Play (SceneRewire)
        var made = new List<string>();
        foreach (var root in scene.GetRootGameObjects()) Visit(root.transform, made);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        var sb = new StringBuilder();
        foreach (var p in made) sb.AppendLine(new FileInfo(p).Length / 1048576.0 + " MB\t" + p);
        sb.AppendLine(new FileInfo(scene.path).Length / 1048576.0 + " MB\t" + scene.path);
        File.WriteAllText(Out + "split_result.txt", sb.ToString());
        Debug.Log("[SPLIT] " + made.Count + " prefabs made");
    }

    // try the subtree as one prefab; a file over MaxMB is undone and its children tried one by one
    const double MaxMB = 80;
    static readonly HashSet<string> KeepInScene = new HashSet<string> { "ItemChunks" };   // lists items everywhere: cheaper as plain scene objects
    static void Visit(Transform t, List<string> made)
    {
        if (PrefabUtility.IsPartOfPrefabInstance(t.gameObject)) return;   // already a prefab (or inside one): leave it
        if (t.parent == null && KeepInScene.Contains(t.name)) return;
        int n = t.GetComponentsInChildren<Transform>(true).Length;
        if (n < MinTransforms) return;
        string path = Dir + P(t).Replace("/", "__") + ".prefab";
        foreach (char ch in Path.GetInvalidFileNameChars()) if (ch != '/' && ch != (char)92 && ch != ':') path = path.Replace(ch, '_');
        path = AssetDatabase.GenerateUniqueAssetPath(path);
        bool ok;
        PrefabUtility.SaveAsPrefabAssetAndConnect(t.gameObject, path, InteractionMode.AutomatedAction, out ok);
        if (!ok) { Debug.LogError("[SPLIT] failed " + path); return; }
        double mb = new FileInfo(path).Length / 1048576.0;
        if (mb <= MaxMB || t.childCount == 0) { made.Add(path); return; }
        Debug.Log($"[SPLIT] {path} is {mb:F0} MB: splitting its children");
        PrefabUtility.UnpackPrefabInstance(t.gameObject, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
        AssetDatabase.DeleteAsset(path);
        foreach (var ch in t.Cast<Transform>().ToList()) Visit(ch, made);
    }
}

public static class SceneSplitPark
{
    // leave the big scene so git can swap its file underneath
    [MenuItem("Tools/Campsite/Scene split/Park on an empty scene")]
    static void Park() => EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
}
