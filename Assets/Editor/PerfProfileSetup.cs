// Adds the PerfProfiler walkthrough to the PerfProbe copy of the world (called by PerfProbe -perfMode profile|profile_night).
// Systems and what switching them shows: see PerfProfiler.cs. Never runs on TestForestVRC.unity itself.
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.Udon;

public static class PerfProfileSetup
{
    public static readonly string[] PerFrame = { "CookFood", "CookVessel", "FireMatch", "CampFloat", "SardineTin", "CookSpoon", "CondimentBottle",
        "Axe", "FireTowelRoll", "CookKnife", "FireSteel", "FireLighter", "FireBucket", "FireShovel", "CampCart", "Campfire", "TentManager" };

    struct Sys { public string name; public int kind; public List<GameObject> objs; public List<UdonBehaviour> ubs; public List<Behaviour> behs; public List<Renderer> rends; public List<Collider> cols; public List<LODGroup> lods; public List<Rigidbody> rbs; }

    static GameObject Root(string n) => UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == n);

    // Set by PerfProbeMenu so a profile build can run inside the open editor (keys: "-perfDrill", "-perfSpots")
    public static readonly Dictionary<string, string> Overrides = new Dictionary<string, string>();

    public static string Add(GameObject world, bool withAvatars)
    {
        var systems = new List<Sys>();
        void S(string name, int kind, IEnumerable<GameObject> objs, IEnumerable<UdonBehaviour> ubs = null) =>
            systems.Add(new Sys { name = name, kind = kind, objs = objs.Where(o => o != null).Distinct().ToList(), ubs = (ubs ?? Enumerable.Empty<UdonBehaviour>()).ToList(), behs = new List<Behaviour>(), rends = new List<Renderer>(), cols = new List<Collider>(), lods = new List<LODGroup>(), rbs = new List<Rigidbody>() });
        var allUbs = Object.FindObjectsOfType<UdonBehaviour>(true);
        GameObject[] ByProgram(params string[] names) => allUbs.Where(u => u.programSource != null && names.Contains(u.programSource.name)).Select(u => u.gameObject).ToArray();

        var args = System.Environment.GetCommandLineArgs();
        string Arg(string n) { if (Overrides.TryGetValue(n, out var o)) return o; int i = System.Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        bool drillAvatars = false;
        string drill = Arg("-perfDrill");   // "Root/Child/...;Root/..." : each direct child of each path is a system
        if (drill != null)
        {
            foreach (var path in drill.Split(';'))
            {
                if (path == "noitems") continue;
                if (path == "withavatars") { drillAvatars = true; continue; }   // 12-07: the 20 stand-in avatars stay on through the run
                if (path == "roots")
                {
                    // every scene root except what the player stands on and the world descriptor
                    var skip = new[] { "Terrain", "Roads", "Bridges", "WrapRoadStubs", "PerfProfiler", "ReferenceCamera", "Main Camera", "AvatarLoad", "LoadTour" };
                    foreach (var r in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
                        if (!skip.Contains(r.name) && r.GetComponent<VRC.SDKBase.VRC_SceneDescriptor>() == null && r != world) S("root:" + r.name, 0, new[] { r });
                    continue;
                }
                if (path.StartsWith("root:")) { var rg = Root(path.Substring(5)); if (rg != null) S(path, 0, new[] { rg }); continue; }   // one whole scene root
                if (path == "null") { S("null" + systems.Count, 0, new GameObject[0]); continue; }   // control: switches nothing
                if (path == "everything")
                {
                    var skip2 = new[] { "Terrain", "Roads", "Bridges", "WrapRoadStubs", "PerfProfiler", "ReferenceCamera", "Main Camera", "AvatarLoad", "LoadTour" };
                    S("everything", 0, UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().Where(r => !skip2.Contains(r.name) && r.GetComponent<VRC.SDKBase.VRC_SceneDescriptor>() == null && r != world));
                    continue;
                }
                if (path.StartsWith("bparts:"))
                {
                    // bparts:Root/Path : everything under it split by component kind
                    var ps2 = path.Substring(7).Split('/'); var tr2 = Root(ps2[0])?.transform;
                    for (int i = 1; tr2 != null && i < ps2.Length; i++) tr2 = tr2.Find(ps2[i]);
                    if (tr2 == null) continue;
                    string tag = "b(" + tr2.name + "):";
                    S(tag + "renderers", 0, new GameObject[0]); systems[systems.Count - 1].rends.AddRange(tr2.GetComponentsInChildren<Renderer>(true));
                    S(tag + "colliders", 0, new GameObject[0]); systems[systems.Count - 1].cols.AddRange(tr2.GetComponentsInChildren<Collider>(true));
                    S(tag + "lodgroups", 0, new GameObject[0]); systems[systems.Count - 1].lods.AddRange(tr2.GetComponentsInChildren<LODGroup>(true));
                    S(tag + "canvases", 0, new GameObject[0]); systems[systems.Count - 1].behs.AddRange(tr2.GetComponentsInChildren<Canvas>(true));
                    S(tag + "audio", 0, new GameObject[0]); systems[systems.Count - 1].behs.AddRange(tr2.GetComponentsInChildren<AudioSource>(true));
                    S(tag + "lights", 0, new GameObject[0]); systems[systems.Count - 1].behs.AddRange(tr2.GetComponentsInChildren<Light>(true));
                    S(tag + "animators", 0, new GameObject[0]); systems[systems.Count - 1].behs.AddRange(tr2.GetComponentsInChildren<Animator>(true));
                    S(tag + "objectsync", 0, new GameObject[0]); systems[systems.Count - 1].behs.AddRange(tr2.GetComponentsInChildren<VRC.SDK3.Components.VRCObjectSync>(true));
                    S(tag + "udon", 0, new GameObject[0], tr2.GetComponentsInChildren<UdonBehaviour>(true));
                    S(tag + "particles", 0, tr2.GetComponentsInChildren<ParticleSystem>(true).Select(x => x.gameObject).Where(g => g.activeSelf));
                    S(tag + "pickups", 0, new GameObject[0]); systems[systems.Count - 1].behs.AddRange(tr2.GetComponentsInChildren<VRC.SDK3.Components.VRCPickup>(true));
                    S(tag + "all", 0, new[] { tr2.gameObject });
                    continue;
                }
                if (path.StartsWith("rparts:"))
                {
                    // rparts:Root,Root : scenery under those roots, its renderers and its LOD groups switched separately
                    var rootsR = path.Substring(7).Split(',').Select(Root).Where(r => r != null).ToList();
                    string tag = "scenery(" + string.Join("+", rootsR.Select(r => r.name)) + "):";
                    S(tag + "renderers", 0, new GameObject[0]); systems[systems.Count - 1].rends.AddRange(rootsR.SelectMany(r => r.GetComponentsInChildren<Renderer>(true)));
                    S(tag + "lodgroups", 0, new GameObject[0]); systems[systems.Count - 1].lods.AddRange(rootsR.SelectMany(r => r.GetComponentsInChildren<LODGroup>(true)));
                    S(tag + "colliders", 0, new GameObject[0]); systems[systems.Count - 1].cols.AddRange(rootsR.SelectMany(r => r.GetComponentsInChildren<Collider>(true)));
                    S(tag + "all", 0, rootsR);
                    continue;
                }
                if (path.StartsWith("parts:"))
                {
                    // parts:Root/Path,Root/Path : the components of everything under those roots that is a pickup,
                    // switched off by kind (the objects stay): renderers, colliders, LOD groups, object sync, pickups, Udon
                    var under = new List<GameObject>();
                    foreach (var rp in path.Substring(6).Split(','))
                    {
                        var ps = rp.Split('/'); var tr = Root(ps[0])?.transform;
                        for (int i = 1; tr != null && i < ps.Length; i++) tr = tr.Find(ps[i]);
                        if (tr != null) under.AddRange(tr.GetComponentsInChildren<VRC.SDK3.Components.VRCPickup>(true).Select(k => k.gameObject));
                    }
                    var items = under.Distinct().ToList();
                    string tag = "parts(" + items.Count + "):";
                    S(tag + "renderers", 0, new GameObject[0]); systems[systems.Count - 1].rends.AddRange(items.SelectMany(g => g.GetComponentsInChildren<Renderer>(true)));
                    S(tag + "colliders", 0, new GameObject[0]); systems[systems.Count - 1].cols.AddRange(items.SelectMany(g => g.GetComponentsInChildren<Collider>(true)));
                    S(tag + "lodgroups", 0, new GameObject[0]); systems[systems.Count - 1].lods.AddRange(items.SelectMany(g => g.GetComponentsInChildren<LODGroup>(true)));
                    S(tag + "objectsync", 0, new GameObject[0]); systems[systems.Count - 1].behs.AddRange(items.SelectMany(g => g.GetComponents<VRC.SDK3.Components.VRCObjectSync>()));
                    S(tag + "pickups", 0, new GameObject[0]); systems[systems.Count - 1].behs.AddRange(items.SelectMany(g => g.GetComponents<VRC.SDK3.Components.VRCPickup>()));
                    S(tag + "udon", 0, new GameObject[0], items.SelectMany(g => g.GetComponents<UdonBehaviour>()));
                    S(tag + "rigidbodies", 0, new GameObject[0]); systems[systems.Count - 1].rbs.AddRange(items.SelectMany(g => g.GetComponentsInChildren<Rigidbody>(true)));
                    S(tag + "objects", 0, items);
                    continue;
                }
                if (path.StartsWith("half:"))
                {
                    // half:Root/Path : every other direct child switched off (the 7.5 ms cut candidates: half the
                    // ground cover, sticks, mushrooms); pools and regrouped cell holders are left alone
                    var ps3 = path.Substring(5).Split('/'); var tr3 = Root(ps3[0])?.transform;
                    for (int i = 1; tr3 != null && i < ps3.Length; i++) tr3 = tr3.Find(ps3[i]);
                    if (tr3 == null) continue;
                    var kids = tr3.Cast<Transform>().Where(c => c.gameObject.activeSelf && c.name != "KitchenPool" && !c.name.EndsWith("_Cells") && c.name != "FloorCells").ToList();
                    S("half:" + tr3.name, 0, kids.Where((c, i) => i % 2 == 1).Select(c => c.gameObject));
                    continue;
                }
                if (path.StartsWith("sys:"))
                {
                    // sys:<name> : one of the standard systems in a drill run (fog, rain, forest)
                    string nm = path.Substring(4);
                    if (nm == "fog") S("fog", 0, ByProgram("VolumetricFogManager"));
                    else if (nm == "rain") S("rain", 0, ByProgram("RainParticleManager", "WeatherController").Concat(Object.FindObjectsOfType<Transform>(true).Where(t => t.name == "Rain").Select(t => t.gameObject)));
                    else if (nm == "forest") S("forest", 0, new[] { Root("Forest") });
                    else if (nm == "depth") S("depth", 2, new GameObject[0]);   // 12-07: the fog's depth pass alone
                    else if (nm.StartsWith("gfx"))
                    {
                        // sys:gfx1 / gfx2 / gfx3: the graphics board's Balanced, Performance, post-processing off (GfxProbe)
                        var gfx = Object.FindObjectOfType<CampGraphics>(true);
                        if (gfx != null)
                        {
                            int m = int.Parse(nm.Substring(3));
                            var pg = new GameObject("GfxProbe" + m);
                            var probe = UdonSharpEditor.UdonSharpUndo.AddComponent<GfxProbe>(pg);
                            probe.gfx = gfx; probe.mode = m; UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(probe);
                            S(m == 1 ? "balanced" : m == 2 ? "performance" : m == 3 ? "post off" : "sun shadows off", 0, new[] { pg });
                        }
                    }
                    else if (nm == "ao")
                    {
                        // the live ambient occlusion (post-processing) as a switchable object: the scene's profile loses its
                        // AO, a second global volume one step higher carries only the AO; switching that volume off = AO off
                        var vol = Object.FindObjectsOfType<UnityEngine.Rendering.PostProcessing.PostProcessVolume>(true).FirstOrDefault(v => v.isGlobal && v.sharedProfile != null && v.sharedProfile.HasSettings<UnityEngine.Rendering.PostProcessing.AmbientOcclusion>());
                        if (vol != null)
                        {
                            System.IO.Directory.CreateDirectory("Assets/LoadTest/Generated");
                            // deep copies (Instantiate of a profile shares its setting objects with the original asset)
                            var baseP = ScriptableObject.CreateInstance<UnityEngine.Rendering.PostProcessing.PostProcessProfile>();
                            var aoP = ScriptableObject.CreateInstance<UnityEngine.Rendering.PostProcessing.PostProcessProfile>();
                            AssetDatabase.DeleteAsset("Assets/LoadTest/Generated/post_noao.asset"); AssetDatabase.DeleteAsset("Assets/LoadTest/Generated/post_aoonly.asset");
                            AssetDatabase.CreateAsset(baseP, "Assets/LoadTest/Generated/post_noao.asset");
                            AssetDatabase.CreateAsset(aoP, "Assets/LoadTest/Generated/post_aoonly.asset");
                            foreach (var st in vol.sharedProfile.settings)
                            {
                                if (st == null) continue;
                                var c1 = Object.Instantiate(st); c1.name = st.name; baseP.settings.Add(c1); AssetDatabase.AddObjectToAsset(c1, baseP);
                                if (st is UnityEngine.Rendering.PostProcessing.AmbientOcclusion)
                                {
                                    ((UnityEngine.Rendering.PostProcessing.AmbientOcclusion)c1).enabled.Override(false);
                                    var c2 = Object.Instantiate(st); c2.name = st.name; aoP.settings.Add(c2); AssetDatabase.AddObjectToAsset(c2, aoP);
                                }
                            }
                            EditorUtility.SetDirty(baseP); EditorUtility.SetDirty(aoP); AssetDatabase.SaveAssets();
                            vol.sharedProfile = baseP;
                            var aoGo = new GameObject("AOVolume"); aoGo.layer = vol.gameObject.layer;
                            var v2 = aoGo.AddComponent<UnityEngine.Rendering.PostProcessing.PostProcessVolume>();
                            v2.isGlobal = true; v2.priority = vol.priority + 1; v2.weight = 1f; v2.sharedProfile = aoP;
                            S("ao", 0, new[] { aoGo });
                        }
                    }
                    continue;
                }
                if (path.StartsWith("basegfx:"))
                {
                    // 12-09: basegfx:N every measurement on graphics mode N (1 Balanced, 2 Performance): a GfxProbe that sets it
                    // at start and after the saved settings load; it is not a system (never switched)
                    var gfx = Object.FindObjectOfType<CampGraphics>(true);
                    var pg = new GameObject("GfxProbe_base");
                    var probe = UdonSharpEditor.UdonSharpUndo.AddComponent<GfxProbe>(pg);
                    probe.gfx = gfx; probe.baseMode = int.Parse(path.Substring(8));
                    UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(probe);
                    continue;
                }
                if (path.StartsWith("rainmat:"))
                {
                    // 12-09: rainmat:_Prop=value the rain material's float while the system is "off" (e.g. _UseLightVolumes=0, _LiteMode)
                    var spec = path.Substring(8).Split('=');
                    var rm = Object.FindObjectsOfType<UdonSharp.UdonSharpBehaviour>(true).FirstOrDefault(b => b.GetType().Name == "RainParticleManager");
                    var m = rm != null ? new SerializedObject(rm).FindProperty("RainMaterial")?.objectReferenceValue as Material : null;
                    var pg = new GameObject("GfxProbe_" + spec[0]);
                    var probe = UdonSharpEditor.UdonSharpUndo.AddComponent<GfxProbe>(pg);
                    probe.mode = 7; probe.varName = spec[0]; probe.mat = m;
                    probe.value = float.Parse(spec[1], System.Globalization.CultureInfo.InvariantCulture);
                    UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(probe);
                    Debug.Log("[PerfProfileSetup] " + path + ": material " + (m != null ? m.name : "none"));
                    S(path, 0, new[] { pg });
                    continue;
                }
                if (path == "rainoff")
                {
                    // 12-08: CampGraphics' rain objects (managers, their cameras and sound), as Performance hides them
                    var gfx = Object.FindObjectOfType<CampGraphics>(true);
                    S(path, 0, gfx != null && gfx.rain != null ? gfx.rain : new GameObject[0]);
                    continue;
                }
                if (path.StartsWith("rainset:"))
                {
                    // 12-08: rainset:Name=value[:kind] on every RED_SIM rain manager while the system is "off" (kind as fogset)
                    var spec = path.Substring(8).Split('='); var vk = spec[1].Split(':');
                    var pgs = new List<GameObject>();
                    foreach (var rm in Object.FindObjectsOfType<UdonSharp.UdonSharpBehaviour>(true).Where(b => b.GetType().Name == "RainParticleManager"))
                    {
                        var pg = new GameObject("GfxProbe_" + spec[0] + "_" + rm.name);
                        var probe = UdonSharpEditor.UdonSharpUndo.AddComponent<GfxProbe>(pg);
                        probe.mode = 5; probe.varName = spec[0]; probe.dirtyEvent = "MarkExcludersDirty";
                        probe.value = float.Parse(vk[0], System.Globalization.CultureInfo.InvariantCulture);
                        probe.varKind = vk.Length > 1 ? int.Parse(vk[1]) : 0;
                        probe.fogManager = rm;
                        UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(probe);
                        pgs.Add(pg);
                    }
                    Debug.Log("[PerfProfileSetup] " + path + ": " + pgs.Count + " rain managers");
                    S(path, 0, pgs);
                    continue;
                }
                if (path.StartsWith("lvset:"))
                {
                    // 12-08: lvset:Name=value[:kind] (a Light Volume manager setting while the system is "off"; kind as fogset)
                    var gfx = Object.FindObjectOfType<CampGraphics>(true);
                    var spec = path.Substring(6).Split('='); var vk = spec[1].Split(':');
                    var pg = new GameObject("GfxProbe_" + spec[0]);
                    var probe = UdonSharpEditor.UdonSharpUndo.AddComponent<GfxProbe>(pg);
                    probe.gfx = gfx; probe.mode = 5; probe.varName = spec[0]; probe.dirtyEvent = "RequestUpdateVolumes";
                    probe.value = float.Parse(vk[0], System.Globalization.CultureInfo.InvariantCulture);
                    probe.varKind = vk.Length > 1 ? int.Parse(vk[1]) : 0;
                    probe.fogManager = (gfx != null && gfx.lvManager != null) ? gfx.lvManager : Object.FindObjectOfType<VRCLightVolumes.LightVolumeManager>(true);
                    UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(probe);
                    S(path, 0, new[] { pg });
                    continue;
                }
                if (path.StartsWith("fogtex:"))
                {
                    // 12-08: fogtex:Name=Assets/path (a fog manager texture setting while the system is "off")
                    var gfx = Object.FindObjectOfType<CampGraphics>(true);
                    var spec = path.Substring(7).Split('=');
                    var pg = new GameObject("GfxProbe_" + spec[0]);
                    var probe = UdonSharpEditor.UdonSharpUndo.AddComponent<GfxProbe>(pg);
                    probe.gfx = gfx; probe.mode = 5; probe.varName = spec[0]; probe.varKind = 3;
                    probe.tex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture>(spec[1]);
                    if (probe.tex == null) Debug.LogError("[PerfProbe] fogtex: no texture at " + spec[1]);
                    probe.fogManager = gfx != null ? gfx.fogManager : null;
                    UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(probe);
                    S(path, 0, new[] { pg });
                    continue;
                }
                if (path.StartsWith("fogset:") || path.StartsWith("glob:"))
                {
                    // 12-07: fogset:Name=value[:kind] (fog manager setting while the system is "off"; kind 0 float, 1 int, 2 bool),
                    // glob:_UdonName=value (a global shader float while off, 0 while on)
                    var gfx = Object.FindObjectOfType<CampGraphics>(true);
                    bool fogDrill = path.StartsWith("fogset:");
                    var spec = path.Substring(fogDrill ? 7 : 5).Split('=');
                    var vk = spec[1].Split(':');
                    var pg = new GameObject("GfxProbe_" + spec[0]);
                    var probe = UdonSharpEditor.UdonSharpUndo.AddComponent<GfxProbe>(pg);
                    probe.gfx = gfx; probe.mode = fogDrill ? 5 : 6; probe.varName = spec[0];
                    probe.value = float.Parse(vk[0], System.Globalization.CultureInfo.InvariantCulture);
                    probe.varKind = vk.Length > 1 ? int.Parse(vk[1]) : 0;
                    probe.fogManager = gfx != null ? gfx.fogManager : null;
                    UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(probe);
                    S(path, 0, new[] { pg });
                    continue;
                }
                if (path == "synced")
                {
                    // every network-synced thing (VRCObjectSync, Manual/Continuous Udon): the census then counts the live
                    // ones per scene root (12-06 cost test: ~0.7-0.9 us per live synced object per frame, idle or not)
                    bool Synced(UdonBehaviour u)
                    {
                        var ps = u.programSource as UdonSharp.UdonSharpProgramAsset; var t = ps != null ? ps.GetClass() : null;
                        var a = t != null ? (UdonSharp.UdonBehaviourSyncModeAttribute)System.Attribute.GetCustomAttribute(t, typeof(UdonSharp.UdonBehaviourSyncModeAttribute)) : null;
                        return a != null && (a.behaviourSyncMode == UdonSharp.BehaviourSyncMode.Manual || a.behaviourSyncMode == UdonSharp.BehaviourSyncMode.Continuous);
                    }
                    S("synced:udon", 0, new GameObject[0], allUbs.Where(Synced));
                    S("synced:objectsync-hosts", 0, new GameObject[0], Object.FindObjectsOfType<VRC.SDK3.Components.VRCObjectSync>(true).SelectMany(o => o.GetComponents<UdonBehaviour>()).Distinct());
                    continue;
                }
                if (path == "plvtop" || path == "plvrest" || path == "lvvolumes")
                {
                    // 12-07 VR GPU drill: the strongest LV point light alone (the green light), every other one, or the plain volumes
                    var pls = Object.FindObjectsOfType<VRCLightVolumes.PointLightVolumeInstance>(true).OrderByDescending(p => p.Intensity).ToList();
                    if (path == "plvtop") S(path, 0, pls.Take(1).Select(p => p.gameObject));
                    else if (path == "plvrest") S(path, 0, pls.Skip(1).Select(p => p.gameObject));
                    else S(path, 0, Object.FindObjectsOfType<VRCLightVolumes.LightVolumeInstance>(true).Select(v => v.gameObject));
                    Debug.Log("[PerfProfileSetup] " + path + ": " + pls.Count + " point lights, top " + (pls.Count > 0 ? pls[0].name + " " + pls[0].Intensity + " in " + pls[0].transform.parent?.name : "-"));
                    continue;
                }
                if (path.StartsWith("shader:"))
                {
                    // 12-07: shader:Part every renderer in the scene with a material whose shader name contains Part
                    // (shader:Part+plv also switches every LV point light, to see the lights' share on those surfaces)
                    string part = path.Substring(7); bool withPlv = part.EndsWith("+plv"); if (withPlv) part = part.Substring(0, part.Length - 4);
                    S(path, 0, withPlv ? Object.FindObjectsOfType<VRCLightVolumes.PointLightVolumeInstance>(true).Where(pl => pl.gameObject.activeSelf).Select(pl => pl.gameObject) : new GameObject[0]);
                    systems[systems.Count - 1].rends.AddRange(Object.FindObjectsOfType<Renderer>(true).Where(r => r.sharedMaterials.Any(m => m != null && m.shader != null && m.shader.name.Contains(part))));
                    continue;
                }
                if (path == "terrain") { S("terrain", 0, new GameObject[0]); systems[systems.Count - 1].behs.AddRange(Object.FindObjectsOfType<Terrain>(true)); continue; }
                if (path.StartsWith("alt:"))
                {
                    // 12-15: alt:Root:tag while "off" the root is swapped for a copy whose meshes come from Assets/_PerfAlt/<tag>
                    // (CampsiteMeshPack.MakeAlt), so both versions are measured in one build
                    var ap = path.Split(':'); var ar = Root(ap[1]); if (ar == null) continue;
                    var copy = Object.Instantiate(ar); copy.name = ap[1] + "_alt_" + ap[2]; int swapped = 0;
                    foreach (var mf in copy.GetComponentsInChildren<MeshFilter>(true))
                    {
                        if (mf.sharedMesh == null) continue;
                        var am = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/_PerfAlt/" + ap[2] + "/" + CampsiteMeshPack.AltName(mf.sharedMesh) + ".asset");
                        if (am != null) { mf.sharedMesh = am; swapped++; var mr2 = mf.GetComponent<MeshRenderer>(); if (mr2 != null && mr2.sharedMaterials.Length > am.subMeshCount) mr2.sharedMaterials = mr2.sharedMaterials.Take(am.subMeshCount).ToArray(); }
                    }
                    copy.SetActive(false);
                    var pg = new GameObject("GfxProbe_" + copy.name);
                    var probe = UdonSharpEditor.UdonSharpUndo.AddComponent<GfxProbe>(pg);
                    probe.mode = 8; probe.swapOff = ar; probe.swapOn = copy;
                    UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(probe);
                    Debug.Log("[PerfProfileSetup] " + path + ": " + swapped + " mesh filters swapped");
                    S(path, 0, new[] { pg });
                    continue;
                }
                if (path.StartsWith("altmat:"))
                {
                    // 12-16: altmat:Root:fromShader=toShader while "off" the root is swapped for a copy whose materials of one shader use another
                    var ap = path.Split(':'); var ar = Root(ap[1]); if (ar == null) continue;
                    var ft = ap[2].Split('='); var to = Shader.Find(ft[1]); var made = new Dictionary<Material, Material>();
                    var copy = Object.Instantiate(ar); copy.name = ap[1] + "_altmat";
                    foreach (var r in copy.GetComponentsInChildren<Renderer>(true))
                        r.sharedMaterials = r.sharedMaterials.Select(m => { if (m == null || m.shader.name != ft[0]) return m; if (!made.TryGetValue(m, out var n)) { n = new Material(m); n.shader = to; n.renderQueue = m.renderQueue; made[m] = n; } return n; }).ToArray();
                    copy.SetActive(false);
                    var pg = new GameObject("GfxProbe_" + copy.name);
                    var probe = UdonSharpEditor.UdonSharpUndo.AddComponent<GfxProbe>(pg);
                    probe.mode = 8; probe.swapOff = ar; probe.swapOn = copy;
                    UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(probe);
                    Debug.Log("[PerfProfileSetup] " + path + ": " + made.Count + " materials");
                    S(path, 0, new[] { pg });
                    continue;
                }
                if (path.StartsWith("matset:"))
                {
                    // 12-15: matset:materialName:_Prop=value that material's float while "off"
                    var ms = path.Split(':'); var spec = ms[2].Split('=');
                    var mt = Object.FindObjectsOfType<Renderer>(true).SelectMany(r => r.sharedMaterials).FirstOrDefault(x => x != null && x.name == ms[1]);
                    var pg = new GameObject("GfxProbe_" + ms[1] + spec[0]);
                    var probe = UdonSharpEditor.UdonSharpUndo.AddComponent<GfxProbe>(pg);
                    probe.mode = 7; probe.varName = spec[0]; probe.mat = mt; probe.value = float.Parse(spec[1], System.Globalization.CultureInfo.InvariantCulture);
                    UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(probe);
                    Debug.Log("[PerfProfileSetup] " + path + ": material " + (mt != null ? mt.name : "none"));
                    S(path, 0, new[] { pg });
                    continue;
                }
                if (path.StartsWith("matpass:"))
                {
                    // 12-15: matpass:Root:LightModeTag that pass of every material under the root is disabled while "off" (e.g. Water:GrabPass)
                    // 12-16: or every material of one shader in the scene, terrain included (shader=Campsite/Foliage:ShadowCaster, its depth pass)
                    var mp = path.Split(':'); string msh = mp[1].StartsWith("shader=") ? mp[1].Substring(7) : null;
                    var mr = msh == null ? Root(mp[1]) : null; if (msh == null && mr == null) continue;
                    var pgs = new List<GameObject>();
                    foreach (var mt in (msh != null ? Object.FindObjectsOfType<Renderer>(true) : mr.GetComponentsInChildren<Renderer>(true)).SelectMany(r => r.sharedMaterials)
                        .Concat(msh != null ? Object.FindObjectsOfType<Terrain>(true).Select(t2 => t2.materialTemplate) : Enumerable.Empty<Material>())
                        .Where(x => x != null && (msh != null ? x.shader.name == msh : x.shader.name.StartsWith("Mochie"))).Distinct().ToList())
                    {
                        var pg = new GameObject("GfxProbe_" + mt.name + "_" + mp[2]);
                        var probe = UdonSharpEditor.UdonSharpUndo.AddComponent<GfxProbe>(pg);
                        probe.mode = 9; probe.varName = mp[2]; probe.mat = mt;
                        UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(probe); pgs.Add(pg);
                    }
                    S(path, 0, pgs.ToArray());
                    continue;
                }
                if (path.StartsWith("lodlevel:"))
                {
                    // 12-07: lodlevel:Root:N the renderers at LOD index N of every LODGroup under that root (N = last: the last LOD)
                    var lp = path.Split(':'); var lr = Root(lp[1]);
                    if (lr == null) continue;
                    S(path, 0, new GameObject[0]);
                    foreach (var g in lr.GetComponentsInChildren<LODGroup>(true))
                    {
                        var lodArr = g.GetLODs(); int n = lp[2] == "last" ? lodArr.Length - 1 : int.Parse(lp[2]);
                        if (n < lodArr.Length) systems[systems.Count - 1].rends.AddRange(lodArr[n].renderers.Where(r => r != null));
                    }
                    continue;
                }
                if (path.StartsWith("combo:"))
                {
                    // 12-07: combo:A,B,... one system switching several at once (scene root names; "plv" = every LV point
                    // light) to see whether two costs overlap
                    var comboObjs = new List<GameObject>();
                    foreach (var part in path.Substring(6).Split(','))
                    {
                        if (part == "plv") comboObjs.AddRange(Object.FindObjectsOfType<VRCLightVolumes.PointLightVolumeInstance>(true).Where(p => p.gameObject.activeSelf).Select(p => p.gameObject));
                        else { var r = Root(part); if (r != null) comboObjs.Add(r); }
                    }
                    S(path, 0, comboObjs);
                    continue;
                }
                if (path == "particles")
                {
                    S("particles:all", 0, Object.FindObjectsOfType<ParticleSystem>(true).Select(x => x.gameObject).Where(g => g.activeSelf && g.GetComponentInParent<VRC.SDKBase.VRC_SceneDescriptor>() == null));
                    continue;
                }
                if (path == "physics")
                {
                    // every dynamic rigidbody in the scene made kinematic (resting items without physics), and
                    // separately the static scenery colliders' physics is left alone
                    S("physics:all-rigidbodies-off", 0, new GameObject[0]); systems[systems.Count - 1].rbs.AddRange(Object.FindObjectsOfType<Rigidbody>(true));
                    S("physics:all-pickup-colliders", 0, new GameObject[0]); systems[systems.Count - 1].cols.AddRange(Object.FindObjectsOfType<VRC.SDK3.Components.VRCPickup>(true).SelectMany(k => k.GetComponentsInChildren<Collider>(true)));
                    continue;
                }
                if (path == "components")
                {
                    // whole component types switched off everywhere (their objects stay)
                    S("comp:VRCObjectSync", 0, new GameObject[0]); systems[systems.Count - 1].behs.AddRange(Object.FindObjectsOfType<VRC.SDK3.Components.VRCObjectSync>(true));
                    S("comp:VRCPickup", 0, new GameObject[0]); systems[systems.Count - 1].behs.AddRange(Object.FindObjectsOfType<VRC.SDK3.Components.VRCPickup>(true));
                    S("comp:HeldGhost", 0, new GameObject[0], allUbs.Where(u => u.programSource != null && u.programSource.name == "HeldGhost"));
                    S("comp:AllUdonButFrame", 0, new GameObject[0], allUbs.Where(u => u.programSource != null && u.programSource.name != "PerfProfiler" && !PerFrame.Contains(u.programSource.name) && u.programSource.name != "VolumetricFogManager"));
                    continue;
                }
                if (path.StartsWith("terr:"))
                {
                    // 12-13: terr:detailDensity|detailDistance|pixelError|basemapDistance=value (the terrain setting while "off")
                    var spec = path.Substring(5).Split('=');
                    var pg = new GameObject("GfxProbe_terr_" + spec[0]);
                    var probe = UdonSharpEditor.UdonSharpUndo.AddComponent<GfxProbe>(pg);
                    // Udon can't set Terrain settings: a copy of the terrain object with the setting changed is swapped in
                    var orig = Terrain.activeTerrain != null ? Terrain.activeTerrain : Object.FindObjectOfType<Terrain>(true);
                    float val = float.Parse(spec[1], System.Globalization.CultureInfo.InvariantCulture);
                    var cp = Object.Instantiate(orig.gameObject, orig.transform.parent); cp.name = orig.name + "_" + spec[0]; cp.SetActive(false);
                    var ct = cp.GetComponent<Terrain>();
                    if (spec[0] == "detailDensity") ct.detailObjectDensity = val;
                    else if (spec[0] == "detailDistance") ct.detailObjectDistance = val;
                    else if (spec[0] == "pixelError") ct.heightmapPixelError = val;
                    else if (spec[0] == "basemapDistance") ct.basemapDistance = val;
                    probe.mode = 8; probe.varName = spec[0]; probe.swapOff = orig.gameObject; probe.swapOn = cp;
                    UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(probe);
                    S(path, 0, new[] { pg });
                    continue;
                }
                if (path.StartsWith("prog:")) { var pn = path.Substring(5); S(path, 0, new GameObject[0], allUbs.Where(u => u.programSource != null && u.programSource.name == pn)); continue; }   // 12-12: every UdonBehaviour of one program
                if (path == "itemscripts")
                {
                    foreach (var n in PerFrame) S("us:" + n, 0, new GameObject[0], allUbs.Where(u => u.programSource != null && u.programSource.name == n));
                    continue;
                }
                var parts = path.Split('/'); var t = Root(parts[0])?.transform;
                for (int i = 1; t != null && i < parts.Length; i++) t = t.Find(parts[i]);
                if (t == null) { Debug.LogWarning("[PerfProfileSetup] no " + path); continue; }
                foreach (Transform c in t) S(parts[parts.Length - 1] + "/" + c.name, 0, new[] { c.gameObject });
            }
            if (!drill.Contains("noitems")) S("itemscripts", 0, new GameObject[0], allUbs.Where(u => u.programSource != null && PerFrame.Contains(u.programSource.name)));
            withAvatars = false;
            goto place;
        }
        S("depth", 2, new GameObject[0]);
        S("fog", 0, ByProgram("VolumetricFogManager"));
        S("rain", 0, ByProgram("RainParticleManager", "WeatherController").Concat(Object.FindObjectsOfType<Transform>(true).Where(t => t.name == "Rain").Select(t => t.gameObject)));
        S("water", 0, new[] { Root("Water") });
        S("lights", 0, new[] { Root("LightsKit") });
        S("forest", 0, new[] { Root("Forest") });
        S("groundcover", 0, new[] { Root("CarpetPatches"), Root("GroundCoverTall"), Root("ForestFloor") });
        S("buildings", 0, new[] { Root("BuildingsKit"), Root("Boulders") });
        S("audio", 0, new[] { Root("Ambience"), Root("Footsteps") });
        S("itemscripts", 0, new GameObject[0], allUbs.Where(u => u.programSource != null && PerFrame.Contains(u.programSource.name)));
        S("physics", 0, new GameObject[0]); systems[systems.Count - 1].rbs.AddRange(Object.FindObjectsOfType<Rigidbody>(true).Where(r => !r.isKinematic));
        S("items", 0, new[] { "CookingKit", "CampfireKit", "Woodcutting", "BagsKit", "LitterKit", "CassettesKit", "TentKits", "LakeToys", "LoreKit", "ForestMushrooms" }.Select(Root));
        if (withAvatars)
        {
            CampsiteAvatarLoad.Setup(world);
            var lt = GameObject.Find("LoadTour"); if (lt) Object.DestroyImmediate(lt);   // the profiler switches them instead
            var av = GameObject.Find("AvatarLoad");
            if (av != null) { foreach (Transform g in av.transform) foreach (Transform a in g) a.gameObject.SetActive(true); }
            S("avatars", 1, new[] { av });
        }

        place: ;
        if (drillAvatars)
        {
            CampsiteAvatarLoad.Setup(world);
            var lt2 = GameObject.Find("LoadTour"); if (lt2) Object.DestroyImmediate(lt2);
            var av2 = GameObject.Find("AvatarLoad");
            if (av2 != null) { av2.SetActive(true); foreach (Transform g in av2.transform) { g.gameObject.SetActive(true); foreach (Transform a in g) a.gameObject.SetActive(true); } }
            // the same tests with 10 per group: every other stand-in switched off as one system (on = 20, off = 10)
            if (av2 != null) S("10 avatars", 0, av2.transform.Cast<Transform>().SelectMany(g => g.Cast<Transform>().Where((t, i) => i % 2 == 1)).Select(t => t.gameObject));
        }
        var shots = CampsiteBuild.TourShots();
        // 12-07 (Cor: "something around the bus costing more frame time"): the arrival spots, which the tour never had
        {
            var extra = new List<CampsiteBuild.TourShot>();
            var desc = world != null ? world.GetComponent<VRC.SDKBase.VRC_SceneDescriptor>() : null;
            if (desc != null && desc.spawns != null && desc.spawns.Length > 0 && desc.spawns[0] != null)
            {
                var sp = desc.spawns[0];
                extra.Add(new CampsiteBuild.TourShot { name = "bus_seat", pos = sp.position + Vector3.up * 1.2f, target = sp.position + Vector3.up * 1.2f + sp.forward * 10f });
                var vb = Object.FindObjectsOfType<Transform>(true).FirstOrDefault(t => t.name == "VolumeBoard");
                if (vb != null)
                {
                    var stand = vb.position - vb.forward * 3f; stand.y = vb.position.y + 1.6f;
                    extra.Add(new CampsiteBuild.TourShot { name = "bus_stop", pos = stand, target = new Vector3(sp.position.x, stand.y, sp.position.z) });
                }
            }
            shots = extra.Concat(shots).ToArray();
        }
        string only = Arg("-perfSpots");   // comma list of spot names to keep
        if (only != null) { var keep = only.Split(','); shots = shots.Where(x => keep.Contains(x.name)).ToArray(); }
        var go = new GameObject("PerfProfiler");
        var p = UdonSharpEditor.UdonSharpUndo.AddComponent<PerfProfiler>(go);
        p.spots = shots.Select(s => s.pos - new Vector3(0, 1.6f, 0)).ToArray();
        p.facing = shots.Select(s => { var f = s.target - s.pos; f.y = 0; return Quaternion.LookRotation(f.sqrMagnitude > 1e-4f ? f : Vector3.forward); }).ToArray();
        p.spotNames = shots.Select(s => s.name).ToArray();
        p.sysNames = systems.Select(s => s.name).ToArray();
        p.sysKind = systems.Select(s => s.kind).ToArray();
        var os = new List<int>(); var objs = new List<GameObject>(); var us = new List<int>(); var ubs = new List<UdonBehaviour>();
        var bs = new List<int>(); var behs = new List<Behaviour>();
        var rbsS = new List<int>(); var rbsL = new List<Rigidbody>();
        var rs = new List<int>(); var rends = new List<Renderer>(); var cs = new List<int>(); var cols = new List<Collider>(); var ls = new List<int>(); var lods = new List<LODGroup>();
        foreach (var s in systems)
        {
            os.Add(objs.Count); objs.AddRange(s.objs); us.Add(ubs.Count); ubs.AddRange(s.ubs); bs.Add(behs.Count); behs.AddRange(s.behs);
            rbsS.Add(rbsL.Count); rbsL.AddRange(s.rbs);
            rs.Add(rends.Count); rends.AddRange(s.rends); cs.Add(cols.Count); cols.AddRange(s.cols); ls.Add(lods.Count); lods.AddRange(s.lods);
        }
        rbsS.Add(rbsL.Count);
        os.Add(objs.Count); us.Add(ubs.Count); bs.Add(behs.Count); rs.Add(rends.Count); cs.Add(cols.Count); ls.Add(lods.Count);
        p.behStart = bs.ToArray(); p.behs = behs.ToArray();
        p.rbStart = rbsS.ToArray(); p.rbs = rbsL.ToArray();
        p.rendStart = rs.ToArray(); p.rends = rends.ToArray(); p.colStart = cs.ToArray(); p.cols = cols.ToArray();
        p.objStart = os.ToArray(); p.objs = objs.ToArray(); p.ubStart = us.ToArray(); p.ubs = ubs.ToArray();
        UdonSharpEditor.UdonSharpEditorUtility.CopyProxyToUdon(p);
        return shots.Length + " spots; systems " + string.Join(", ", systems.Select(s => s.name + "(" + s.objs.Count + " obj, " + s.ubs.Count + " ub, " + s.behs.Count + " comp, " + s.rends.Count + " rend, " + s.cols.Count + " col, " + s.lods.Count + " lod, " + s.rbs.Count + " rb)"));
    }
}
