using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;
using VRCLightVolumes;
using Object = UnityEngine.Object;

// Round 31 (Cor's 12-03 VR playtest video): lights and sounds. Edits the open scene (Assets/Campsite/TestForestVRC.unity)
// in place; idempotent (every value is set, nothing is added twice); does not save. Needs the r31 Campfire.cs and
// FootstepPlayer.cs compiled first (new Campfire fields fireLight, fireLightFull, glowScale).
//  Flashlights  (#10, "should go much further", "not aligned properly ... more embedded in the flashlight") every
//               ShackFlashlight (the 20 in Supply/Flashlights and any other copy): the beam sat 1 cm in front of the
//               torch and 2.2 cm off to one side of the lens (R6Shack put it on the middle of the whole mesh's bounds,
//               and the lens is off-centre: the torch has a clip down one side). It now sits on the lens's own centre,
//               TorchInset behind the glass, aimed down the barrel. Its far strength F = I x size^2 goes 40 -> 300
//               (x7.5, i.e. the same brightness about 2.7x further away), source size 0.5 -> 0.8 m so the first metre is
//               not blown out as much (at 1 m it is ~4x brighter than before, at 10 m ~7x).
//  Campfires    (#30, "do the campfires put out light?") each Campfire gets a dynamic Light Volumes point light
//               "fireLight" under its vis (on only while it burns), warm, size FireSize, full Intensity FireI (F = 50,
//               3.5x a lantern) scaled by heat with a flicker (Campfire.cs), registered with the Light Volume Manager.
//               The old Unity point light ("glow") lit nothing the world draws with Light Volumes and never the fog; it
//               stays for avatars only: culling mask Player / PlayerLocal / MirrorReflection, Important, x1.5.
//  Footsteps    (#13) FootstepPlayer: own steps 0.22 -> 0.44 (x2), others' 0.5 -> 0.8, reach 22 -> 24 m; the 3D step
//               sources: full volume within 2.5 m (was 1.5), silent at 24 m (was 20).
//  Boomboxes    (#27, "double the volume of the cassettes") every Boombox source: volume 0.85 -> 1.0 (+1.4 dB) and its
//               VRC Spatial Audio Source Gain 0 -> +2.7 dB. The songs were also loudness-normalised (-16 LUFS, staged
//               files; on average +1.9 dB over what the importer's peak normalise gave): +6 dB in all, i.e. x2. The
//               tapes' importer "normalize" is switched off here too (the staged .meta files already have it off).
// Fog (#11) is a shader patch, not this file: Tools/redsim_fog_nearlights.py.
public static class R9LightSound
{
    // flashlight beam
    const float TorchF = 300f, TorchSize = 0.8f, TorchI = TorchF / (TorchSize * TorchSize), TorchInset = 0.012f;
    // campfire light
    const float FireF = 50f, FireSize = 1.0f, FireI = FireF / (FireSize * FireSize), FireHeight = 0.5f, FireWeight = 2f;
    static readonly Color FireColor = new Color(1f, 0.58f, 0.26f);
    const float GlowScale = 1.5f;
    const int AvatarLayers = (1 << 9) | (1 << 10) | (1 << 18);   // Player, PlayerLocal, MirrorReflection
    // footsteps
    const float StepLocal = 0.44f, StepRemote = 0.8f, StepReach = 24f, StepNear = 2.5f, StepFar = 24f;
    // boombox
    const float BoomVolume = 1f, BoomGain = 2.7f;
    const string TapeDir = "Assets/Cassettes/Audio";

    static readonly List<string> log = new List<string>();
    static void Pull(UdonSharpBehaviour b) { if (b != null) UdonSharpEditorUtility.CopyUdonToProxy(b); }
    static void Push(UdonSharpBehaviour b) { if (b == null) return; UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b); }

    // PointLightVolumeEditorUtility.Sync (internal): applies the authoring fields and copies the proxy to Udon
    static void SyncLight(PointLightVolumeInstance pl)
    {
        var util = typeof(LightVolumeTools).Assembly.GetType("VRCLightVolumes.PointLightVolumeEditorUtility");
        var m = util?.GetMethod("Sync", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (m != null) m.Invoke(null, new object[] { pl, false, false, false });
        else Push(pl);
        EditorUtility.SetDirty(pl);
    }

    [MenuItem("Campsite/Patches/R9LightSound")]
    public static string Apply()
    {
        log.Clear();
        var scene = EditorSceneManager.GetActiveScene();
        Flashlights(scene);
        Campfires(scene);
        Footsteps(scene);
        Boomboxes(scene);
        TapeImporters();
        EditorSceneManager.MarkSceneDirty(scene);
        string s = "[R9LightSound] " + string.Join("; ", log);
        Debug.Log(s);
        return s;
    }

    // ================================================================================================================ flashlights
    static void Flashlights(UnityEngine.SceneManagement.Scene scene)
    {
        int n = 0, moved = 0, noLens = 0; float shift = 0f;
        foreach (var fl in Object.FindObjectsOfType<ShackFlashlight>(true))
        {
            if (fl.gameObject.scene != scene) continue;
            Pull(fl);
            if (fl.beam == null || fl.beamLight == null || fl.body == null) { log.Add($"WARNING {fl.name}: beam / light / body missing, skipped"); continue; }
            var root = fl.transform; var model = fl.body.transform;
            var mf = fl.body.GetComponent<MeshFilter>(); var mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null) { log.Add($"WARNING {fl.name}: no mesh, skipped"); continue; }
            // the barrel: the mesh's longest axis; the lens end: where the lens submesh sits along it
            var mb = mesh.bounds;
            int ax = mb.size.x >= mb.size.y && mb.size.x >= mb.size.z ? 0 : (mb.size.y >= mb.size.z ? 1 : 2);
            Vector3 lensC;
            if (fl.lensSlot >= 0 && fl.lensSlot < mesh.subMeshCount) lensC = mesh.GetSubMesh(fl.lensSlot).bounds.center;
            else
            {   // no lens submesh: the middle of the end face (the old place, minus the 1 cm out in front)
                noLens++;
                lensC = mb.center; lensC[ax] = mb.max[ax];
            }
            var dirM = Vector3.zero; dirM[ax] = lensC[ax] >= mb.center[ax] ? 1f : -1f;
            Vector3 wDir = model.TransformDirection(dirM).normalized;
            Vector3 wPos = model.TransformPoint(lensC) - wDir * TorchInset;   // just behind the glass, where the bulb is
            Vector3 lPos = root.InverseTransformPoint(wPos), lDir = root.InverseTransformDirection(wDir).normalized;
            var bt = fl.beam.transform;
            if (bt.parent != root) { log.Add($"WARNING {fl.name}: beam is not a direct child, placed in world space"); }
            Vector3 before = bt.position;
            if (bt.parent == root)
            {
                bt.localPosition = lPos;
                bt.localRotation = Quaternion.LookRotation(lDir, Mathf.Abs(lDir.y) > 0.9f ? Vector3.forward : Vector3.up);
            }
            else bt.SetPositionAndRotation(wPos, Quaternion.LookRotation(wDir, Mathf.Abs(wDir.y) > 0.9f ? Vector3.forward : Vector3.up));
            float d = (bt.position - before).magnitude;
            if (d > 0.001f) { moved++; shift = Mathf.Max(shift, d); }
            EditorUtility.SetDirty(bt);

            var pl = fl.beamLight;
            Pull(pl);
            pl.Intensity = TorchI; pl.LightSourceSize = TorchSize;
            SyncLight(pl);
            fl.intensity = TorchI;
            Push(fl);
            n++;
        }
        log.Add($"flashlights: {n} set (beam on the lens centre {TorchInset * 100f:F1} cm inside, {moved} moved, up to {shift * 100f:F1} cm; " +
                $"Intensity {TorchI:F0} size {TorchSize} = far strength {TorchF}, was 160 / 0.5 / 40){(noLens > 0 ? $", {noLens} had no lens submesh (end face used)" : "")}");
    }

    // ================================================================================================================ campfires
    static void Campfires(UnityEngine.SceneManagement.Scene scene)
    {
        var mgr = Object.FindObjectsOfType<LightVolumeManager>(true).FirstOrDefault(m => m.gameObject.scene == scene);
        int n = 0, made = 0, glows = 0;
        var mine = new List<PointLightVolumeInstance>();
        foreach (var cf in Object.FindObjectsOfType<Campfire>(true))
        {
            if (cf.gameObject.scene != scene) continue;
            Pull(cf);
            if (cf.vis == null) { log.Add($"WARNING {cf.name}: no vis, skipped"); continue; }
            var t = cf.vis.transform.Find("fireLight");
            if (t == null)
            {
                var g = new GameObject("fireLight"); g.layer = cf.vis.layer;
                g.transform.SetParent(cf.vis.transform, false);
                t = g.transform; made++;
            }
            t.localPosition = new Vector3(0f, FireHeight, 0f); t.localRotation = Quaternion.identity; t.localScale = Vector3.one;
            var pl = t.GetComponent<PointLightVolumeInstance>();
            if (pl == null) pl = UdonSharpUndo.AddComponent<PointLightVolumeInstance>(t.gameObject);
            Pull(pl);
            pl.LightType = 0; pl.Color = FireColor; pl.Intensity = FireI; pl.LightSourceSize = FireSize; pl.IsDynamic = true;
            pl.ShadingStrength = 1f; pl.Shadows = false; pl.RegistryWeight = FireWeight;
            if (mgr != null) pl.LightVolumeManager = mgr;
            SyncLight(pl);
            mine.Add(pl);

            cf.fireLight = pl; cf.fireLightFull = FireI; cf.glowScale = GlowScale;
            Push(cf);
            if (cf.glow != null)
            {   // the Unity light: avatars only (the world and the fog take the Light Volumes light)
                if (cf.glow.cullingMask != AvatarLayers || cf.glow.renderMode != LightRenderMode.ForcePixel)
                { cf.glow.cullingMask = AvatarLayers; cf.glow.renderMode = LightRenderMode.ForcePixel; EditorUtility.SetDirty(cf.glow); glows++; }
            }
            n++;
        }
        // register the lights with the manager (as R9Tents does)
        string reg = "no LightVolumeManager: NOT registered";
        if (mgr != null)
        {
            Pull(mgr);
            var list = (mgr.PointLightVolumeInstances ?? new PointLightVolumeInstance[0]).Where(p => p != null).ToList();
            int before = mgr.PointLightVolumeInstances != null ? mgr.PointLightVolumeInstances.Length : 0, added = 0;
            foreach (var pl in mine) if (!list.Contains(pl)) { list.Add(pl); added++; }
            mgr.PointLightVolumeInstances = list.ToArray(); Push(mgr);
            var backend = System.AppDomain.CurrentDomain.GetAssemblies().SelectMany(a => { try { return a.GetTypes(); } catch { return new System.Type[0]; } })
                .FirstOrDefault(ty => ty.Name == "LightVolumeManagerEditorBackend");
            var sync = backend?.GetMethod("SynchronizeRegistryMetadata", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (sync != null) sync.Invoke(null, new object[] { mgr });
            else for (int i = 0; i < list.Count; i++) if (list[i].RegistryOrder != i) { Pull(list[i]); list[i].RegistryOrder = i; Push(list[i]); }
            foreach (var pl in mine) Push(pl);
            Push(mgr);
            reg = $"manager point lights {before} -> {list.Count} (+{added}), order {(sync != null ? "resynced" : "set by hand")}";
        }
        log.Add($"campfires: {n} fire lights ({made} made; Intensity {FireI:F0} size {FireSize} warm, under vis), {reg}; " +
                $"{glows} Unity glows set to the avatar layers, x{GlowScale}");
    }

    // ================================================================================================================ footsteps
    static void Footsteps(UnityEngine.SceneManagement.Scene scene)
    {
        int n = 0, srcs = 0;
        foreach (var fp in Object.FindObjectsOfType<FootstepPlayer>(true))
        {
            if (fp.gameObject.scene != scene) continue;
            Pull(fp);
            fp.localVolume = StepLocal; fp.remoteVolume = StepRemote; fp.reach = StepReach;
            Push(fp);
            if (fp.pool != null)
                foreach (var a in fp.pool)
                {
                    if (a == null) continue;
                    a.minDistance = StepNear; a.maxDistance = StepFar; EditorUtility.SetDirty(a);
                    var sp = a.GetComponent<VRCSpatialAudioSource>();
                    if (sp != null) { sp.Near = StepNear; sp.Far = StepFar; EditorUtility.SetDirty(sp); }
                    srcs++;
                }
            n++;
        }
        log.Add($"footsteps: {n} players (own {StepLocal}, others {StepRemote}, reach {StepReach} m), {srcs} sources near {StepNear} / far {StepFar} m");
    }

    // ================================================================================================================ boomboxes
    static void Boomboxes(UnityEngine.SceneManagement.Scene scene)
    {
        int n = 0, noSp = 0;
        foreach (var b in Object.FindObjectsOfType<Boombox>(true))
        {
            if (b.gameObject.scene != scene) continue;
            Pull(b);
            if (b.source == null) { log.Add($"WARNING {b.name}: no source"); continue; }
            b.source.volume = BoomVolume; EditorUtility.SetDirty(b.source);
            var sp = b.source.GetComponent<VRCSpatialAudioSource>();
            if (sp != null) { sp.Gain = BoomGain; EditorUtility.SetDirty(sp); } else noSp++;
            n++;
        }
        log.Add($"boomboxes: {n} sources volume {BoomVolume}, gain +{BoomGain} dB{(noSp > 0 ? $" ({noSp} without a VRC Spatial Audio Source: volume only)" : "")}");
    }

    // the loudness-normalised songs must not be peak-normalised again on import
    static void TapeImporters()
    {
        int n = 0, off = 0, missing = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:AudioClip tape_", new[] { TapeDir }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var ai = AssetImporter.GetAtPath(path) as AudioImporter; if (ai == null) continue;
            n++;
            var so = new SerializedObject(ai); var p = so.FindProperty("normalize");
            if (p == null) { missing++; continue; }
            if (p.boolValue) { p.boolValue = false; so.ApplyModifiedPropertiesWithoutUndo(); ai.SaveAndReimport(); off++; }
        }
        log.Add($"tapes: {n} clips, importer normalize switched off on {off} (the rest already off){(missing > 0 ? $"; WARNING {missing} had no 'normalize' property: untick Normalize by hand" : "")}");
    }
}
