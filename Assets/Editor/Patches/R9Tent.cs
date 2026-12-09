using System.Collections.Generic;
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;

// Round 13 tent notes (Cor's 12-03 09:29 VR run), applied in place to the open scene after the tent scripts compile
// and the re-exported Models/tent_pitch.fbx + tent_parts.fbx have imported (same mesh names, so the scene keeps its
// references; this patch re-points any tent mesh by name anyway and refreshes the blend-shape renderers' bounds):
//  (all) the models now arrive the right way round: before, the whole tent arrived turned 180 degrees (door at -Z), so
//      the door tab sat on the back wall, the doorway collider opened the back wall and the corner loops pointed under
//      the tent. make_tent.py exports Blender (X, Z, Y) now.
//  #9  bigger, brighter pole grommets: corner tab rings get Generated/cf_tent2_grommet.mat (TentSetup.DressCorner).
//  #10 no pull tabs or stake loops: each corner tab has a stake hole 0.075 m out (stake_loop_k moved there,
//      TentManager.stakeOut); stakes stand hook-out and go all the way in (stakeFull 0.245, stakeSet 0.12).
//  #11 door tab on the flap's free edge while shut, at the rolled flap while open (doorTabShut / doorTabOpen).
//  #12 the D door cut exactly (no stray triangle at the bottom, no gap at the top): in the model.
//  #13 the solid colliders rebuilt with the player fence (TentSetup.SolidMeshes); the roof cap's layer is switched per
//      client by TentManager.RoofForMe.
//  #36 TentManager._CounselorReset: homeParts / homePos / homeRot / homeKinematic recorded from the scene (kept when
//      already set, so a second run never records a moved part).
// Idempotent; does not save the scene.
public static class R9Tent
{
    const string Models = "Assets/CampfireTent/Models/";

    public static string Apply()
    {
        var tms = Object.FindObjectsOfType<TentManager>(true);
        if (tms.Length == 0) return "[R9Tent] no TentManager in the open scene: nothing done";
        var tm = tms[0];
        Transform tent = tm.transform, kit = tent.parent;
        var log = new List<string>();

        // ---- tent meshes by name (the FBX sub-assets keep their names; a missing reference is put back) ----------
        var meshes = new Dictionary<string, Mesh>();
        foreach (var f in new[] { "tent_pitch", "tent_parts" })
            foreach (var m in AssetDatabase.LoadAllAssetsAtPath(Models + f + ".fbx").OfType<Mesh>()) meshes[m.name] = m;
        int repointed = 0, bounds = 0;
        Transform root = kit != null ? kit : tent;
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (!mf.name.Contains("__") || !meshes.TryGetValue(mf.name, out var m)) continue;
            if (mf.sharedMesh != m) { mf.sharedMesh = m; EditorUtility.SetDirty(mf); repointed++; }
        }
        foreach (var sr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (sr.name.Contains("__") && meshes.TryGetValue(sr.name, out var m) && sr.sharedMesh != m) { sr.sharedMesh = m; repointed++; }
            if (sr.sharedMesh != null && sr.localBounds != sr.sharedMesh.bounds) { sr.localBounds = sr.sharedMesh.bounds; bounds++; }
            EditorUtility.SetDirty(sr);
        }
        log.Add(meshes.Count + " tent meshes loaded, " + repointed + " renderers re-pointed, " + bounds + " blend-shape bounds refreshed");

        // ---- #9 / #10: corners -----------------------------------------------------------------------------------
        int dressed = 0, loops = 0;
        if (tm.sleeves != null)
            foreach (var c in tm.sleeves)
            {
                if (c == null) continue;
                dressed += TentSetup.DressCorner(c);
            }
        if (tm.stakeLoops != null)
            foreach (var l in tm.stakeLoops)
            {
                if (l == null) continue;
                var want = new Vector3(0f, 0.007f, 0.075f);
                if (l.localPosition != want) { l.localPosition = want; loops++; }
            }
        AssetDatabase.SaveAssets();
        log.Add(dressed + " grommet renderers dressed, " + loops + " stake holes moved in to 0.075 m");

        // ---- #13: colliders with the player fence --------------------------------------------------------------------
        var solid = TentSetup.SolidColliders(tent, out var walls, out var door, out var roof);
        AssetDatabase.SaveAssets();
        if (tm.placed) solid.SetPositionAndRotation(tm.pos, Quaternion.Euler(0f, tm.yaw, 0f));
        else solid.SetPositionAndRotation(tent.position, tent.rotation);
        int tris = 0;
        foreach (var g in new[] { walls, door, roof }) tris += g.GetComponent<MeshCollider>().sharedMesh.triangles.Length / 3;
        tm.solid = solid; tm.wallCollider = walls; tm.doorCollider = door; tm.roofCollider = roof;
        log.Add("solid colliders rebuilt with the player fence (" + tris + " triangles), roof layer switched per client at runtime");

        // ---- tunables ------------------------------------------------------------------------------------------
        tm.doorTabShut = new Vector3(0.27f, 0.554f, 1.235f);
        tm.doorTabOpen = new Vector3(-0.42f, 0.52f, 1.3f);
        tm.stakeFull = 0.245f; tm.stakeSet = 0.12f; tm.stakeOut = 0.075f;

        // ---- #36: where each synced part starts ----------------------------------------------------------------
        var parts = new List<TentPart> { tm.bag };
        if (tm.poles != null) parts.AddRange(tm.poles);
        if (tm.stakes != null) parts.AddRange(tm.stakes);
        parts.Add(tm.mallet); parts.Add(tm.lantern);
        parts.RemoveAll(p => p == null);
        bool have = tm.homeParts != null && tm.homeParts.Length == parts.Count && tm.homePos != null && tm.homePos.Length == parts.Count
                    && tm.homeRot != null && tm.homeRot.Length == parts.Count && tm.homeKinematic != null && tm.homeKinematic.Length == parts.Count;
        if (!have)
        {
            tm.homeParts = parts.ToArray();
            tm.homePos = parts.Select(p => p.transform.position).ToArray();
            tm.homeRot = parts.Select(p => p.transform.rotation).ToArray();
            tm.homeKinematic = parts.Select(p => { var rb = p.GetComponent<Rigidbody>(); return rb != null && rb.isKinematic; }).ToArray();
            log.Add(parts.Count + " home poses recorded for _CounselorReset");
        }
        else log.Add(parts.Count + " home poses already set (kept)");

        UdonSharpEditorUtility.CopyProxyToUdon(tm);
        EditorUtility.SetDirty(tm);
        EditorSceneManager.MarkSceneDirty(tent.gameObject.scene);
        return "[R9Tent] " + string.Join("; ", log);
    }
}
