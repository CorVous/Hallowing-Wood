using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 12-21 (Cor: redesign the placeholder items): puts the models of Props/CampBuilt (made by Tools~/make_camp_built.py) in
// place of the plain cubes the campground's built things were blocked out with. In place, in the scene and its
// prefabs: every object keeps its position, scale, box collider and settings. A thing made of many cubes gets one mesh
// at its root and the cubes' renderers go (a cube with nothing else on it goes too). Running it again changes nothing.
public class CampBuiltSwap : AssetPostprocessor
{
    const string Dir = "Assets/Campsite/Props/CampBuilt/", Fbx = Dir + "camp_built.fbx", Pre = "Assets/Campsite/ScenePrefabs/";

    void OnPreprocessModel()
    {
        if (assetPath != Fbx) return;
        var m = (ModelImporter)assetImporter;
        m.bakeAxisConversion = true;
        m.materialImportMode = ModelImporterMaterialImportMode.None;
        m.importAnimation = false; m.importCameras = false; m.importLights = false; m.importBlendShapes = false;
        m.isReadable = false; m.addCollider = false;
        m.meshCompression = ModelImporterMeshCompression.Off;
        m.importNormals = ModelImporterNormals.Import;
        m.importTangents = ModelImporterTangents.CalculateMikk;
    }

    static Dictionary<string, Mesh> meshes;
    static Dictionary<string, Material[]> mats;
    static List<string> log;
    static int swapped, gone;

    static void Load()
    {
        var lines = File.ReadAllLines(Dir + "Tools~/camp_built.txt").Where(l => l.Contains("|")).Select(l => l.Split('|')).ToList();
        meshes = AssetDatabase.LoadAllAssetsAtPath(Fbx).OfType<Mesh>().ToDictionary(m => m.name);
        mats = lines.ToDictionary(l => l[0], l => l[1].Split(',').Select(p => AssetDatabase.LoadAssetAtPath<Material>(p)).ToArray());
        foreach (var kv in mats)
        {
            if (kv.Value.Any(m => m == null)) throw new System.Exception("missing material for " + kv.Key);
            if (!meshes.TryGetValue(kv.Key, out var me) || me.subMeshCount != kv.Value.Length) throw new System.Exception("mesh/material mismatch: " + kv.Key);
        }
        foreach (var l in lines)
        {
            var want = l[2].Split(',').Select(int.Parse).ToArray(); var me = meshes[l[0]];
            for (int k = 0; k < want.Length; k++) if (me.GetIndexCount(k) != want[k] * 3) throw new System.Exception("submesh order of " + l[0] + ": " + me.GetIndexCount(k) / 3 + " triangles in " + k + ", expected " + want[k]);
        }
        log = new List<string>(); swapped = gone = 0;
    }

    // one cube -> one mesh of the same outer size, same object
    static void Part(Transform t, string mesh)
    {
        var mf = t.GetComponent<MeshFilter>(); if (mf == null) return;
        if (!meshes.TryGetValue(mesh, out var me)) { log.Add("NO MESH " + mesh + " for " + t.name); return; }
        if (mf.sharedMesh == me) return;
        if (mf.sharedMesh == null || mf.sharedMesh.name != "Cube") { log.Add("not a cube: " + t.name + " " + (mf.sharedMesh ? mf.sharedMesh.name : "none")); return; }
        mf.sharedMesh = me; swapped++;
    }

    // many cubes under `root` -> one mesh on root
    static void Group(Transform root, string mesh, params string[] cubes)
    {
        if (root.GetComponent<MeshFilter>() != null) return;
        var old = Enumerable.Range(0, root.childCount).Select(i => root.GetChild(i)).Where(c => cubes.Contains(c.name) && c.GetComponent<MeshRenderer>() != null).ToList();
        if (old.Count == 0) { log.Add("nothing to replace on " + root.name); return; }
        var src = old[0].GetComponent<MeshRenderer>();
        var mf = root.gameObject.AddComponent<MeshFilter>(); mf.sharedMesh = meshes[mesh];
        var mr = root.gameObject.AddComponent<MeshRenderer>(); EditorUtility.CopySerialized(src, mr); mr.sharedMaterials = mats[mesh];
        root.gameObject.layer = src.gameObject.layer;
        GameObjectUtility.SetStaticEditorFlags(root.gameObject, GameObjectUtility.GetStaticEditorFlags(src.gameObject));
        foreach (var c in old)
        {
            Object.DestroyImmediate(c.GetComponent<MeshRenderer>()); Object.DestroyImmediate(c.GetComponent<MeshFilter>());
            if (c.childCount == 0 && c.GetComponents<Component>().Length == 1) Object.DestroyImmediate(c.gameObject);
            gone++;
        }
        swapped++;
    }

    static void InPrefab(string name, System.Action<Transform[]> edit)
    {
        var root = PrefabUtility.LoadPrefabContents(Pre + name + ".prefab");
        try { edit(root.GetComponentsInChildren<Transform>(true)); PrefabUtility.SaveAsPrefabAsset(root, Pre + name + ".prefab"); }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    [MenuItem("Tools/Campsite/Swap in the CampBuilt models")]
    public static void Menu() => Debug.Log("[CampBuilt] " + Run());
    public static string Run()
    {
        Load();
        InPrefab("Roads", all =>
        {
            int timber = 0, bollard = 0;
            foreach (var t in all)
            {
                if (t == null) continue;
                if (Regex.IsMatch(t.name, @"^A\d+_food_locker$")) Group(t, "food_locker", "body", "skid", "lid_edge", "door_seam", "door", "latch", "latch_hasp", "hinge");
                else if (t.name == "trash_bin") Group(t, "bear_bin", "body", "hood", "slot", "latch", "skid");
                else if (t.name == "VaultToilet") { Group(t, "vault_toilet", "walls", "roof", "door", "handle", "vent"); Part(t.Find("slab"), "toilet_slab"); }
                else if (t.name.EndsWith("_tentpad_timber")) Part(t, "timber_" + (t.localScale.x > t.localScale.z ? "x" : "z") + (timber++ / 2) % 2);
                else if (t.name == "bollard") Part(t, "bollard_" + bollard++ % 3);
                else if (t.name == "shuttle_pad") Part(t, "shuttle_pad");
                else if (t.name == "post" && t.parent.name.StartsWith("Sign_")) Part(t, "post_" + (t.localScale.x < .07f ? "metal_" : "wood_") + Mathf.RoundToInt(t.localScale.y * 100));
            }
        });
        InPrefab("LightsKit", all => { foreach (var t in all) if (t != null && t.parent != null && t.parent.name == "GreenLightPost" && new[] { "post", "arm", "brace", "hook", "strap", "strap_hi" }.Contains(t.name)) Part(t, "gl_" + t.name); });
        InPrefab("BuildingsKit__Woodshed__Supply__Tapes", all => { foreach (var t in all) if (t != null && t.name == "Shelf") Group(t, "tape_shelf", "plank", "lip", "bracket"); });
        InPrefab("BuildingsKit__Woodshed__Supply__CampKit__MallowBags", all => { foreach (var t in all) if (t != null && (t.name == "bag" || t.name == "band" || t.name == "crimp")) Part(t, "mallow_" + t.name); });
        InPrefab("Placeholders", all => { foreach (var t in all) if (t != null && t.name == "cushion" && t.parent.parent.name.StartsWith("PH_wagon")) Part(t, "wagon_cushion"); });
        InPrefab("LoreKit", all => { foreach (var t in all) if (t != null && t.name == "Post_OldHut") { Part(t, "bucket_post"); t.GetComponent<MeshRenderer>().sharedMaterials = mats["bucket_post"]; } });
        InPrefab("BuildingsKit__PierCabin", all => { foreach (var t in all) { if (t == null) continue; if (t.name == "strap" && t.parent.name == "R7Hasp") Part(t, "hasp_strap"); else if (t.parent != null && t.parent.name == "staple") Part(t, t.name == "bar" ? "staple_bar" : "staple_leg"); } });
        // the notice boards and the supply counter are in the scene itself
        foreach (var root in EditorSceneManager.GetActiveScene().GetRootGameObjects()) foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t == null) continue;
            string m = t.name == "CreditsBoard" ? "credits_board" : t.name == "GraphicsBoard" ? "graphics_board" : t.name == "VolumeBoard" ? "volume_board" : null;
            if (m != null && t.Find("post_l") != null) Group(t, m, "board", "post_l", "post_r", "roof");
            else if (t.name == "KitCounter") Group(t, "kit_counter", "top", "lip", "leg");
        }
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        return swapped + " models in, " + gone + " cubes merged away" + (log.Count > 0 ? "; " + string.Join("; ", log) : "");
    }
}
