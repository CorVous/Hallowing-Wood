using System.Linq;
using UnityEditor;
using UnityEngine;

// 12-21 (Cor: "you can also improve the mechanics"): what the twenty kits need for the kinder pitching in TentManager:
// four pole markers each and the bigger catch zones. In place in the TentKits prefab; running it again changes nothing.
public static class TentMechanics
{
    const string Pre = "Assets/Campsite/ScenePrefabs/TentKits.prefab", Parts = "Assets/CampfireTent/Models/tent_parts.fbx";

    [MenuItem("Tools/Campsite/Fit the tent kits with pole markers")]
    public static void Menu() => Debug.Log("[Tent] " + Run());
    public static string Run()
    {
        var mesh = AssetDatabase.LoadAllAssetsAtPath(Parts).OfType<Mesh>().First(m => m.name == "tent_mark__ghost");
        int kits = 0, made = 0;
        var root = PrefabUtility.LoadPrefabContents(Pre);
        try
        {
            foreach (var tm in root.GetComponentsInChildren<TentManager>(true))
            {
                kits++;
                var faint = tm.stakeGhosts[0].GetComponentInChildren<Renderer>(true); var bright = tm.stakeGhosts[4].GetComponentInChildren<Renderer>(true);
                var parent = tm.stakeGhosts[0].transform.parent;
                tm.poleMarks = new Transform[4]; tm.poleMarkLooks = new Renderer[4];
                for (int c = 0; c < 4; c++)
                {
                    var t = parent.Find("pole_mark_" + c);
                    if (t == null)
                    {
                        var g = new GameObject("pole_mark_" + c, typeof(MeshFilter), typeof(MeshRenderer)); made++;
                        t = g.transform; t.SetParent(parent, false); g.layer = faint.gameObject.layer; g.SetActive(false);
                        EditorUtility.CopySerialized(faint, g.GetComponent<MeshRenderer>());
                    }
                    t.GetComponent<MeshFilter>().sharedMesh = mesh;
                    t.GetComponent<MeshRenderer>().sharedMaterials = new[] { faint.sharedMaterial };
                    tm.poleMarks[c] = t; tm.poleMarkLooks[c] = t.GetComponent<Renderer>();
                }
                tm.markFaint = faint.sharedMaterial; tm.markBright = bright.sharedMaterial;
                tm.sleeveReach = 0.3f; tm.stakeReach = 0.35f; tm.unrollKeep = 0.3f; tm.stakeBump = 0.12f;
                EditorUtility.SetDirty(tm);
            }
            PrefabUtility.SaveAsPrefabAsset(root, Pre);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        AssetDatabase.SaveAssets();
        return kits + " kits, " + made + " markers made";
    }
}
