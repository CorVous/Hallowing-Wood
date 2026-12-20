// 12-19: gives every pool noodle its "rig_still" child (a plain MeshFilter + MeshRenderer beside the rigs) that NoodleRig
// shows while the noodle lies still. Edits the two scene prefabs the noodles live in. Idempotent.
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

public static class CampPerfNoodles
{
    [MenuItem("Campsite/Perf/Noodles: add still mesh")]
    public static string Apply()
    {
        var log = new System.Text.StringBuilder();
        foreach (var path in new[] { "Assets/Campsite/ScenePrefabs/Placeholders.prefab", "Assets/Campsite/ScenePrefabs/BuildingsKit__Woodshed__Supply__CampKit__PoolNoodles.prefab" })
        {
            var root = PrefabUtility.LoadPrefabContents(path); int n = 0;
            foreach (var rig in root.GetComponentsInChildren<NoodleRig>(true))
            {
                if (rig.rigRest == null) continue;
                var smr = rig.rigRest.GetComponent<SkinnedMeshRenderer>(); if (smr == null) continue;
                var parent = rig.rigRest.transform.parent; var t = parent.Find("rig_still");
                if (t == null) { t = new GameObject("rig_still").transform; t.SetParent(parent, false); }
                t.localPosition = rig.rigRest.transform.localPosition; t.localRotation = rig.rigRest.transform.localRotation; t.localScale = rig.rigRest.transform.localScale;
                t.gameObject.layer = rig.rigRest.layer; t.gameObject.tag = rig.rigRest.tag;
                var mf = t.GetComponent<MeshFilter>(); if (mf == null) mf = t.gameObject.AddComponent<MeshFilter>();
                var mr = t.GetComponent<MeshRenderer>(); if (mr == null) mr = t.gameObject.AddComponent<MeshRenderer>();
                mr.sharedMaterials = smr.sharedMaterials; mr.shadowCastingMode = smr.shadowCastingMode; mr.receiveShadows = smr.receiveShadows;
                mr.lightProbeUsage = smr.lightProbeUsage; mr.reflectionProbeUsage = smr.reflectionProbeUsage; mr.probeAnchor = smr.probeAnchor;
                mr.motionVectorGenerationMode = smr.motionVectorGenerationMode; mr.allowOcclusionWhenDynamic = smr.allowOcclusionWhenDynamic;
                t.gameObject.SetActive(false);
                rig.stillGo = t.gameObject; rig.stillFilter = mf;
                UdonSharpEditorUtility.CopyProxyToUdon(rig); EditorUtility.SetDirty(rig); n++;
            }
            PrefabUtility.SaveAsPrefabAsset(root, path); PrefabUtility.UnloadPrefabContents(root);
            log.Append(path + ": " + n + " noodles\n");
        }
        return log.ToString();
    }
}
