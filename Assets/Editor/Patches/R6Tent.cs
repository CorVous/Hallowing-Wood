using System.Collections.Generic;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Round 6 tent notes (Cor 12-02 VR run), applied in place to the open scene (run after the tent scripts compile):
//  #9  no pole takedown: the pole-end sleeves "Pull out to take the pole down" (TentKit/pole_end_0, _1) go; TentManager
//      no longer unseats a seated pole, so once the tent stands it stays up.
//  #10 the standing tent is solid: Tent/solid with mesh colliders of the standing dome (TentSetup.SolidMeshes): walls
//      (Default), the doorway (Default, on only while the door is shut) and the roof cap (Walkthrough). TentManager
//      places and shows it only while the tent stands.
//  #11 no rain fly: the fly pickup (TentParts/tent_fly), its four tabs (fly_tab_0..3), the draped fly mesh (vis/fly),
//      its corner straps (vis/fly_strap_0..3) and the fly roof collider (vis/fly_roof_collider) go.
// Also drops scene-descriptor Network ID entries left pointing at nothing. Idempotent; does not save the scene.
public static class R6Tent
{
    public static string Apply()
    {
        var tms = Object.FindObjectsOfType<TentManager>(true);
        if (tms.Length == 0) return "[R6Tent] no TentManager in the open scene: nothing done";
        var tm = tms[0];
        Transform tent = tm.transform, kit = tent.parent;
        var log = new List<string>();
        int removed = 0;

        void Kill(Transform parent, string name)
        {
            if (parent == null) return;
            var t = parent.Find(name);
            if (t == null) return;
            Object.DestroyImmediate(t.gameObject);
            removed++;
        }

        // #9 and #11: the pole-end sleeves, the fly and everything that belonged to it
        for (int p = 0; p < 2; p++) Kill(kit, "pole_end_" + p);
        for (int c = 0; c < 4; c++) Kill(kit, "fly_tab_" + c);
        Kill(kit != null ? kit.Find("TentParts") : null, "tent_fly");
        var vis = tm.vis != null ? tm.vis : tent.Find("vis");
        Kill(vis, "fly");
        Kill(vis, "fly_roof_collider");
        for (int c = 0; c < 4; c++) Kill(vis, "fly_strap_" + c);
        log.Add(removed + " fly / pole-end objects removed");

        // #10: the standing tent's colliders
        var solid = TentSetup.SolidColliders(tent, out var walls, out var door, out var roof);
        AssetDatabase.SaveAssets();   // Generated/tent_solid_*.asset (overwritten in place on a second run)
        if (tm.placed) solid.SetPositionAndRotation(tm.pos, Quaternion.Euler(0f, tm.yaw, 0f));
        else solid.SetPositionAndRotation(tent.position, tent.rotation);
        int tris = 0;
        foreach (var g in new[] { walls, door, roof }) tris += g.GetComponent<MeshCollider>().sharedMesh.triangles.Length / 3;
        log.Add("solid: walls, door, roof mesh colliders (" + tris + " triangles), inactive until the tent stands");

        tm.solid = solid; tm.wallCollider = walls; tm.doorCollider = door; tm.roofCollider = roof;
        UdonSharpEditorUtility.CopyProxyToUdon(tm);
        EditorUtility.SetDirty(tm);

        // network IDs of the deleted pickups (and any other entry whose object is gone)
        int ids = 0;
        var desc = Object.FindObjectOfType<VRC.SDK3.Components.VRCSceneDescriptor>(true);
        if (desc != null)
        {
            var so = new SerializedObject(desc);
            var arr = so.FindProperty("NetworkIDs");
            if (arr != null && arr.isArray)
            {
                for (int i = arr.arraySize - 1; i >= 0; i--)
                {
                    var go = arr.GetArrayElementAtIndex(i).FindPropertyRelative("gameObject");
                    if (go != null && go.objectReferenceValue == null) { arr.DeleteArrayElementAtIndex(i); ids++; }
                }
                so.ApplyModifiedProperties();
            }
        }
        log.Add(ids + " empty network ID entries dropped");

        EditorSceneManager.MarkSceneDirty(tent.gameObject.scene);
        return "[R6Tent] " + string.Join("; ", log);
    }
}
