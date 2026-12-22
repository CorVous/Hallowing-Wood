using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

// 12-21 (Cor: redesign the tents from scratch, keep how they work): the new models have the old mesh names, so the
// twenty kits pick them up by themselves. What the kits also need: the rolled-up tent in place of Unity's cylinder, the
// door tab on the new front wall, culling bounds of the new meshes, and colliders of the new shape. In place in the
// TentKits prefab; running it again changes nothing.
public static class TentRedesign
{
    const string Pre = "Assets/Campsite/ScenePrefabs/TentKits.prefab", Parts = "Assets/CampfireTent/Models/tent_parts.fbx";
    static readonly Vector3 TabShut = new Vector3(0.27f, 0.554f, 1.124f), TabOpen = new Vector3(-0.42f, 0.52f, 1.196f);   // Tools~/tent_report.json

    [MenuItem("Tools/Campsite/Fit the tent kits to the new models")]
    public static void Menu() => Debug.Log("[Tent] " + Run());
    public static string Run()
    {
        TentSetup.SolidMeshes();
        var roll = AssetDatabase.LoadAllAssetsAtPath(Parts).OfType<Mesh>().First(m => m.name == "tent_roll__roll");
        int kits = 0, rolls = 0, bounds = 0; var bad = new List<string>();
        var root = PrefabUtility.LoadPrefabContents(Pre);
        try
        {
            foreach (var tm in root.GetComponentsInChildren<TentManager>(true))
            {
                kits++;
                tm.doorTabShut = TabShut; tm.doorTabOpen = TabOpen; EditorUtility.SetDirty(tm);
                var mf = tm.rollMesh.GetComponent<MeshFilter>();
                if (mf.sharedMesh != roll) { mf.sharedMesh = roll; rolls++; }
            }
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                Mesh m = r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                if (m == null) { bad.Add(r.transform.parent.name + "/" + r.name); continue; }
                if (r is SkinnedMeshRenderer k)
                {
                    if (m.blendShapeCount != 2) bad.Add(m.name + " has " + m.blendShapeCount + " shapes");
                    if (k.localBounds != m.bounds) { k.localBounds = m.bounds; bounds++; }
                }
            }
            PrefabUtility.SaveAsPrefabAsset(root, Pre);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        AssetDatabase.SaveAssets();
        return kits + " kits, " + rolls + " rolls, " + bounds + " bounds; missing: " + (bad.Count == 0 ? "none" : string.Join(", ", bad.Distinct()));
    }
}
