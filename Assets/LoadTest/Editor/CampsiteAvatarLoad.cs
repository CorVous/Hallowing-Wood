using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

// Test only: 20 heavy dummy "avatars" for measuring what a full instance of Very Poor avatars costs in the Campsite.
// Used by CampsiteVRC.ExportLocalTest -avatarLoad (or CampsiteVRC.AvatarLoad = true from an open editor), which
// then saves to TestForestLoad.unity instead of the upload scene TestForestVRC.unity and refuses -forUpload.
//
// Each dummy is a CC0 Quaternius "Ultimate Modular Women" character (Assets/LoadTest/Models), densified and cut up
// to sit at the ceiling of VRChat's PC "Poor" rank (Cor 12-02: "the poor ranking"): ~70k triangles, 16 skinned
// meshes, 32 material slots (Standard shader, unique materials, albedo + normal map), 26 unique 2K DXT5 textures
// (~145 MB), an Animator with a looping clip and 10 extra "FX" layers animating material values, 32 PhysBones with
// 256 transforms and 8 colliders (2 per bone, 512 collision checks). 20 sit on the shuttle stop pad by the bus
// (spawn) and 20 more ring the campfire; LoadTour switches them per phase and logs frame times.
public static class CampsiteAvatarLoad
{
    public const string LoadScene = "Assets/LoadTest/TestForestLoad.unity";
    const string Dir = "Assets/LoadTest", Gen = Dir + "/Generated", Models = Dir + "/Models";
    const int Count = 20, TargetTris = 70000, Parts = 16, TexPerAvatar = 26, AlbedoPerAvatar = 15, TexSize = 2048;
    const int PhysBones = 32, ChainLen = 8, FxLayers = 10;
    // distinct texture sets: 4 keeps the build ~650 MB; 20 makes every avatar's textures its own (~3.2 GB of VRAM,
    // like 20 real players) at the cost of a ~3.3 GB local build
    public static int Looks = 4;
    static readonly string[] Names = { "Adventurer", "Casual", "Formal", "Medieval", "Punk", "SciFi", "Soldier", "Suit", "Witch", "Worker" };
    static readonly string[] ClipNames = { "Idle", "Idle_Neutral", "Wave", "Walk", "Interact", "Idle", "Run", "Idle_Neutral", "Wave", "Idle" };

    public struct Built { public GameObject root, physBones; public Renderer[] renderers; public Animator animator; }

    static Dictionary<string, List<(int src, Mesh mesh)>> meshCache;
    static Dictionary<int, Material[]> matCache;
    static Dictionary<int, AnimatorController> ctrlCache;

    public static void Setup(GameObject world)
    {
        meshCache = new Dictionary<string, List<(int, Mesh)>>(); matCache = new Dictionary<int, Material[]>(); ctrlCache = new Dictionary<int, AnimatorController>();
        if (Environment.GetCommandLineArgs().Contains("-avatarLoadUnique")) Looks = Count;
        if (!AssetDatabase.IsValidFolder(Gen)) AssetDatabase.CreateFolder(Dir, "Generated");
        PrepareModels();
        ProgramAsset();

        var root = new GameObject("AvatarLoad").transform;
        var (spawnPos, spawnRot, spawnView, spawnFace) = SpawnLayout();
        var (campPos, campRot, campView, campFace) = CampLayout();
        var spawn = new Built[Count]; var camp = new Built[Count];
        var sg = new GameObject("AtSpawn").transform; sg.SetParent(root, false);
        var cg = new GameObject("AtCamp").transform; cg.SetParent(root, false);
        for (int i = 0; i < Count; i++)
        {
            spawn[i] = Build(i, spawnPos[i], spawnRot[i], sg);
            camp[i] = Build(i, campPos[i], campRot[i], cg);
        }
        foreach (var b in spawn.Concat(camp)) b.root.SetActive(false);

        var tourGo = new GameObject("LoadTour");
        var tour = tourGo.AddUdonSharpComponent<LoadTour>();
        tour.spots = new[] { spawnView, campView };
        tour.facing = new[] { spawnFace, campFace };
        tour.spawnAvatars = spawn.Select(b => b.root).ToArray(); tour.campAvatars = camp.Select(b => b.root).ToArray();
        tour.spawnRenderers = spawn.SelectMany(b => b.renderers).ToArray(); tour.campRenderers = camp.SelectMany(b => b.renderers).ToArray();
        tour.spawnAnimators = spawn.Select(b => b.animator).ToArray(); tour.campAnimators = camp.Select(b => b.animator).ToArray();
        tour.spawnPhysBones = spawn.Select(b => b.physBones).ToArray(); tour.campPhysBones = camp.Select(b => b.physBones).ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(tour);

        var r0 = spawn[0];
        int tris = r0.renderers.Sum(r => (int)((SkinnedMeshRenderer)r).sharedMesh.triangles.Length / 3);
        long texBytes = 0; foreach (var t in Enumerable.Range(0, TexPerAvatar).Select(t => AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath(0, t)))) texBytes += UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(t);
        Debug.Log($"[AvatarLoad] {Count} avatars x2 (spawn pad, camp). Avatar 0: {tris} tris, {r0.renderers.Length} skinned meshes, " +
                  $"{r0.renderers.Sum(r => r.sharedMaterials.Length)} material slots, textures {texBytes / 1048576f:F0} MB, " +
                  $"{r0.physBones.GetComponentsInChildren<Component>(true).Count(c => c.GetType().Name == "VRCPhysBone")} PhysBones; looks={Looks}");
    }

    // ---------- layout ----------

    static (Vector3[], Quaternion[], Vector3, Quaternion) SpawnLayout()
    {
        var pad = GameObject.Find("shuttle_pad"); var bus = GameObject.Find("ShuttleBus");
        Vector3 p, north;
        if (pad != null && bus != null)
        {
            p = pad.transform.position; north = p - bus.transform.position; north.y = 0; north.Normalize();
        }
        else
        {   // no bus: the scene's first spawn
            var d = Object.FindObjectOfType<VRC.SDK3.Components.VRCSceneDescriptor>();
            p = d != null && d.spawns != null && d.spawns.Length > 0 && d.spawns[0] != null ? d.spawns[0].position : d.transform.position;
            north = Vector3.forward;
            Debug.LogWarning("[AvatarLoad] no shuttle_pad/ShuttleBus, crowd at the first spawn");
        }
        var west = Vector3.Cross(north, Vector3.up).normalized;
        var pos = new Vector3[Count]; var rot = new Quaternion[Count];
        for (int i = 0; i < Count; i++)
        {
            int row = i / 5, col = i % 5;   // rows 0-1 are the first 10
            var q = p + north * (1.5f + row * 1.3f) + west * ((col - 2) * 1.1f + (row % 2) * 0.5f);
            pos[i] = Ground(q); rot[i] = Quaternion.LookRotation(north);
        }
        var view = Ground(p + north * 10f);
        return (pos, rot, view, Quaternion.LookRotation(-north));
    }

    static (Vector3[], Quaternion[], Vector3, Quaternion) CampLayout()
    {
        var c = CampsiteLayout.Camp; var centre = new Vector3(c.x, 0, c.y);
        var pos = new Vector3[Count]; var rot = new Quaternion[Count];
        for (int i = 0; i < Count; i++)
        {
            bool inner = i < 10; float a = (i % 10 + (inner ? 0f : 0.5f)) / 10f * Mathf.PI * 2f, r = inner ? 3.2f : 5.0f;
            var q = centre + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * r;
            pos[i] = Ground(q); var f = centre - q; f.y = 0; rot[i] = Quaternion.LookRotation(f.normalized);
        }
        var view = Ground(centre + new Vector3(6, 0, -11)); var look = centre + new Vector3(-4, 0, 6) - view; look.y = 0;
        return (pos, rot, view, Quaternion.LookRotation(look.normalized));
    }

    static Vector3 Ground(Vector3 p)
    {
        float gy = CampsiteBuild.GroundY(p.x, p.z);
        Physics.SyncTransforms();
        if (Physics.Raycast(new Vector3(p.x, gy + 2.5f, p.z), Vector3.down, out var hit, 10f, ~0, QueryTriggerInteraction.Ignore)) gy = Mathf.Max(gy, hit.point.y);
        return new Vector3(p.x, gy + 0.02f, p.z);
    }

    // ---------- one avatar ----------

    static Built Build(int i, Vector3 pos, Quaternion rot, Transform parent)
    {
        string name = Names[i % Names.Length];
        var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(Models + "/" + name + ".fbx");
        var go = (GameObject)Object.Instantiate(fbx, pos, rot, parent); go.name = $"Avatar{i:00}_{name}";
        var srcs = go.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        var slices = Slices(name, srcs);
        var mats = Materials(i);
        var renderers = new List<Renderer>();
        for (int k = 0; k < slices.Count; k++)
        {
            var src = srcs[slices[k].src];
            var g = new GameObject("Part" + k); g.transform.SetParent(src.transform.parent, false);
            g.transform.localPosition = src.transform.localPosition; g.transform.localRotation = src.transform.localRotation; g.transform.localScale = src.transform.localScale;
            var smr = g.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = slices[k].mesh; smr.bones = src.bones; smr.rootBone = src.rootBone;
            var b = src.localBounds; b.Expand(0.4f); smr.localBounds = b;
            smr.sharedMaterials = new[] { mats[2 * k], mats[2 * k + 1] };
            renderers.Add(smr);
        }
        foreach (var s in srcs) Object.DestroyImmediate(s);

        var anim = go.GetComponent<Animator>(); if (anim == null) anim = go.AddComponent<Animator>();
        anim.runtimeAnimatorController = Controller(i, name, go.transform, renderers);
        anim.applyRootMotion = false; anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;   // VRChat animates remote avatars in view either way

        var pbHolder = new GameObject("PhysBones"); pbHolder.transform.SetParent(go.transform, false);
        PhysBoneRig(go.transform, pbHolder.transform);
        return new Built { root = go, physBones = pbHolder, renderers = renderers.ToArray(), animator = anim };
    }

    // ---------- meshes: subdivide, trim to TargetTris, cut into Parts skinned meshes of 2 submeshes ----------

    class MD { public List<Vector3> v = new List<Vector3>(), n = new List<Vector3>(); public List<Vector2> uv = new List<Vector2>(); public List<BoneWeight> bw = new List<BoneWeight>(); public List<int> t = new List<int>(); public Matrix4x4[] bind; }

    static List<(int src, Mesh mesh)> Slices(string name, SkinnedMeshRenderer[] srcs)
    {
        if (meshCache.TryGetValue(name, out var cached)) return cached;
        var data = srcs.Select(s => Read(s.sharedMesh)).ToList();
        int baseTris = data.Sum(d => d.t.Count / 3), level = 0;
        while (baseTris * (1 << (2 * level)) < TargetTris && level < 4) level++;
        for (int l = 0; l < level; l++) data = data.Select(Subdivide).ToList();
        int total = data.Sum(d => d.t.Count / 3);
        float keep = Mathf.Min(1f, TargetTris / (float)total);
        var kept = data.Select(d => (int)(d.t.Count / 3 * keep)).ToArray();
        // parts per source, proportional, at least one each, summing to Parts
        var parts = kept.Select(k => Mathf.Max(1, Mathf.RoundToInt(Parts * k / (float)kept.Sum()))).ToArray();
        while (parts.Sum() > Parts) { int j = Array.IndexOf(parts, parts.Max()); parts[j]--; }
        while (parts.Sum() < Parts) { int j = Array.IndexOf(parts, parts.Max()); parts[j]++; }
        var result = new List<(int, Mesh)>();
        for (int s = 0; s < data.Count; s++)
            for (int k = 0; k < parts[s]; k++)
            {
                int a = kept[s] * k / parts[s], b = kept[s] * (k + 1) / parts[s];
                var mesh = Chunk(data[s], a, b); mesh.name = $"load_{name}_{result.Count}";
                string path = $"{Gen}/mesh_{name}_{result.Count}.asset";
                AssetDatabase.DeleteAsset(path); AssetDatabase.CreateAsset(mesh, path);
                result.Add((s, mesh));
            }
        Debug.Log($"[AvatarLoad] {name}: base {baseTris} tris, subdivided x{1 << (2 * level)} to {total}, kept {kept.Sum()} in {result.Count} parts");
        meshCache[name] = result;
        return result;
    }

    static MD Read(Mesh m)
    {
        var d = new MD(); m.GetVertices(d.v); m.GetNormals(d.n); m.GetUVs(0, d.uv); d.bw.AddRange(m.boneWeights); d.bind = m.bindposes;
        if (d.n.Count != d.v.Count) { d.n = Enumerable.Repeat(Vector3.up, d.v.Count).ToList(); }
        if (d.uv.Count != d.v.Count) { d.uv = Enumerable.Repeat(Vector2.zero, d.v.Count).ToList(); }
        for (int s = 0; s < m.subMeshCount; s++) d.t.AddRange(m.GetTriangles(s));
        return d;
    }

    static MD Subdivide(MD d)
    {
        var r = new MD { v = new List<Vector3>(d.v), n = new List<Vector3>(d.n), uv = new List<Vector2>(d.uv), bw = new List<BoneWeight>(d.bw), bind = d.bind };
        var mid = new Dictionary<long, int>();
        int Mid(int a, int b)
        {
            long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
            if (mid.TryGetValue(key, out int i)) return i;
            i = r.v.Count; r.v.Add((d.v[a] + d.v[b]) * 0.5f); r.n.Add((d.n[a] + d.n[b]).normalized); r.uv.Add((d.uv[a] + d.uv[b]) * 0.5f);
            r.bw.Add(Blend(d.bw[a], d.bw[b])); mid[key] = i; return i;
        }
        for (int i = 0; i < d.t.Count; i += 3)
        {
            int a = d.t[i], b = d.t[i + 1], c = d.t[i + 2], ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
            r.t.AddRange(new[] { a, ab, ca, ab, b, bc, ca, bc, c, ab, bc, ca });
        }
        return r;
    }

    static BoneWeight Blend(BoneWeight x, BoneWeight y)
    {
        var w = new Dictionary<int, float>();
        void Add(int i, float v) { if (v <= 0) return; w.TryGetValue(i, out float o); w[i] = o + v * 0.5f; }
        Add(x.boneIndex0, x.weight0); Add(x.boneIndex1, x.weight1); Add(x.boneIndex2, x.weight2); Add(x.boneIndex3, x.weight3);
        Add(y.boneIndex0, y.weight0); Add(y.boneIndex1, y.weight1); Add(y.boneIndex2, y.weight2); Add(y.boneIndex3, y.weight3);
        var top = w.OrderByDescending(p => p.Value).Take(4).ToList(); float sum = top.Sum(p => p.Value); if (sum <= 0) return x;
        var r = new BoneWeight();
        if (top.Count > 0) { r.boneIndex0 = top[0].Key; r.weight0 = top[0].Value / sum; }
        if (top.Count > 1) { r.boneIndex1 = top[1].Key; r.weight1 = top[1].Value / sum; }
        if (top.Count > 2) { r.boneIndex2 = top[2].Key; r.weight2 = top[2].Value / sum; }
        if (top.Count > 3) { r.boneIndex3 = top[3].Key; r.weight3 = top[3].Value / sum; }
        return r;
    }

    static Mesh Chunk(MD d, int triFrom, int triTo)
    {
        var map = new Dictionary<int, int>(); var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var bw = new List<BoneWeight>();
        var tris = new List<int>();
        for (int i = triFrom * 3; i < triTo * 3; i++)
        {
            int o = d.t[i];
            if (!map.TryGetValue(o, out int j)) { j = v.Count; map[o] = j; v.Add(d.v[o]); n.Add(d.n[o]); uv.Add(d.uv[o]); bw.Add(d.bw[o]); }
            tris.Add(j);
        }
        var m = new Mesh { indexFormat = v.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
        m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.boneWeights = bw.ToArray(); m.bindposes = d.bind;
        int half = tris.Count / 6 * 3;
        m.subMeshCount = 2; m.SetTriangles(tris.GetRange(0, half), 0); m.SetTriangles(tris.GetRange(half, tris.Count - half), 1);
        m.RecalculateTangents(); m.RecalculateBounds();
        return m;
    }

    // ---------- materials and textures ----------

    static string TexPath(int look, int t) => $"{Gen}/tex_l{look}_{t}.asset";

    static Material[] Materials(int i)
    {
        if (matCache.TryGetValue(i, out var cached)) return cached;
        int look = i % Looks; var mats = new Material[Parts * 2];
        var sh = Shader.Find("Standard");
        for (int j = 0; j < mats.Length; j++)
        {
            string path = $"{Gen}/mat_a{i:00}_{j:00}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
            m.shader = sh;
            m.SetTexture("_MainTex", Texture(look, j % AlbedoPerAvatar));
            m.SetTexture("_BumpMap", Texture(look, AlbedoPerAvatar + j % (TexPerAvatar - AlbedoPerAvatar)));
            m.EnableKeyword("_NORMALMAP");
            m.SetFloat("_Glossiness", 0.35f); m.SetFloat("_Metallic", 0f);
            m.color = Color.HSVToRGB((i * 0.137f + j * 0.05f) % 1f, 0.25f, 1f);
            m.enableInstancing = false;
            EditorUtility.SetDirty(m);
            mats[j] = m;
        }
        matCache[i] = mats;
        return mats;
    }

    static Texture2D Texture(int look, int t)
    {
        string path = TexPath(look, t);
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (tex != null) return tex;
        bool normal = t >= AlbedoPerAvatar;
        tex = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, true, normal) { name = $"load_l{look}_{t}", wrapMode = TextureWrapMode.Repeat, anisoLevel = 2 };
        var px = new Color32[TexSize * TexSize];
        var baseCol = (Color32)Color.HSVToRGB((look * 0.27f + t * 0.031f) % 1f, 0.55f, 0.75f);
        int seed = look * 7919 + t * 104729, cell = 16 << (t % 4);
        for (int y = 0; y < TexSize; y++)
            for (int x = 0; x < TexSize; x++)
            {
                uint h = (uint)(x * 73856093 ^ y * 19349663 ^ seed); h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                int noise = (int)(h & 31) - 16; bool stripe = ((x / cell + y / cell) & 1) == 0;
                if (normal)
                {
                    byte nx = (byte)(128 + (stripe ? 18 : -18) + noise / 2), ny = (byte)(128 + noise);
                    px[y * TexSize + x] = new Color32(nx, ny, 255, 255);
                }
                else
                {
                    int s = stripe ? 20 : -20;
                    px[y * TexSize + x] = new Color32((byte)Mathf.Clamp(baseCol.r + s + noise, 0, 255), (byte)Mathf.Clamp(baseCol.g + s + noise, 0, 255), (byte)Mathf.Clamp(baseCol.b + s + noise, 0, 255), 255);
                }
            }
        tex.SetPixels32(px); tex.Apply(true);
        EditorUtility.CompressTexture(tex, TextureFormat.DXT5, TextureCompressionQuality.Fast);
        AssetDatabase.CreateAsset(tex, path);
        return tex;
    }

    // ---------- animator: one looping clip + FxLayers layers flipping material values ----------

    static AnimatorController Controller(int i, string name, Transform root, List<Renderer> parts)
    {
        if (ctrlCache.TryGetValue(i, out var cached)) return cached;
        string path = $"{Gen}/ctrl_a{i:00}.controller";
        AssetDatabase.DeleteAsset(path);
        var c = AnimatorController.CreateAnimatorControllerAtPath(path);
        var clip = AssetDatabase.LoadAllAssetsAtPath(Models + "/" + name + ".fbx").OfType<AnimationClip>()
            .Where(a => !a.name.StartsWith("__preview")).OrderBy(a => a.name == ClipNames[i % ClipNames.Length] ? 0 : 1).FirstOrDefault();
        var sm0 = c.layers[0].stateMachine;
        var st0 = sm0.AddState("Loop"); st0.motion = clip; sm0.defaultState = st0;
        for (int l = 0; l < FxLayers; l++)
        {
            var part = parts[l % parts.Count];
            string rel = AnimationUtility.CalculateTransformPath(part.transform, root);
            var aClip = FxClip($"{Gen}/fx_{name}_{l}_a.anim", rel, 0.15f, 0.65f, 0.8f + l * 0.07f);
            var bClip = FxClip($"{Gen}/fx_{name}_{l}_b.anim", rel, 0.4f, 0.4f, 0.5f);
            c.AddLayer("FX" + l);
            var layers = c.layers; layers[l + 1].defaultWeight = 1f; c.layers = layers;
            var sm = c.layers[l + 1].stateMachine;
            var a = sm.AddState("A"); a.motion = aClip; var b = sm.AddState("B"); b.motion = bClip; sm.defaultState = a;
            var ta = a.AddTransition(b); ta.hasExitTime = true; ta.exitTime = 1f; ta.duration = 0.1f;
            var tb = b.AddTransition(a); tb.hasExitTime = true; tb.exitTime = 1f; tb.duration = 0.1f;
        }
        ctrlCache[i] = c;
        return c;
    }

    static AnimationClip FxClip(string path, string rel, float from, float to, float len)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (clip == null) { clip = new AnimationClip(); AssetDatabase.CreateAsset(clip, path); }
        clip.ClearCurves();
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(rel, typeof(SkinnedMeshRenderer), "material._Glossiness"), AnimationCurve.EaseInOut(0, from, len, to));
        var s = AnimationUtility.GetAnimationClipSettings(clip); s.loopTime = true; AnimationUtility.SetAnimationClipSettings(clip, s);
        EditorUtility.SetDirty(clip);
        return clip;
    }

    // ---------- PhysBones: 34 chains of 8 (hair from the head, skirt from the hips, bits from the chest), 8 colliders ----------

    static void PhysBoneRig(Transform root, Transform holder)
    {
        var all = root.GetComponentsInChildren<Transform>(true);
        Transform Find(params string[] keys) => all.FirstOrDefault(t => keys.Any(k => t.name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0));
        var hips = Find("hips", "pelvis") ?? root; var head = Find("head") ?? hips; var chest = Find("chest", "spine2", "spine") ?? hips;
        var spine = Find("spine", "abdomen") ?? hips; var armL = Find("upperarm.l", "upperarm_l", "arm.l", "leftarm", "shoulder.l") ?? chest;
        var armR = Find("upperarm.r", "upperarm_r", "arm.r", "rightarm", "shoulder.r") ?? chest; var handL = Find("hand.l", "hand_l", "lefthand") ?? armL; var handR = Find("hand.r", "hand_r", "righthand") ?? armR;

        var pbType = FindType("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone");
        var colType = FindType("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBoneCollider");
        var colliders = new List<Component>();
        foreach (var (bone, rad, h) in new[] { (head, 0.11f, 0f), (chest, 0.14f, 0.35f), (hips, 0.16f, 0.3f), (spine, 0.13f, 0.3f), (armL, 0.05f, 0.28f), (armR, 0.05f, 0.28f), (handL, 0.05f, 0f), (handR, 0.05f, 0f) })
        {
            var g = new GameObject("Collider_" + bone.name); g.transform.SetParent(holder, false);
            if (colType == null) continue;
            var col = g.AddComponent(colType); colliders.Add(col);
            Set(col, "rootTransform", bone); Set(col, "radius", rad); Set(col, "height", h);
            if (h > 0) SetEnum(col, "shapeType", "Capsule");
        }
        for (int c = 0; c < PhysBones; c++)
        {
            Transform anchor; float ring; int ci0, ci1;
            if (c < 16) { anchor = head; ring = 0.09f; ci0 = 0; ci1 = 1; }
            else if (c < 26) { anchor = hips; ring = 0.17f; ci0 = 2; ci1 = 3; }
            else { anchor = chest; ring = 0.13f; ci0 = 1; ci1 = 2; }
            float a = c * 2.39996f;
            var start = anchor.position + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * ring;
            Transform prev = null, first = null;
            for (int k = 0; k < ChainLen; k++)
            {
                var t = new GameObject($"pb{c}_{k}").transform;
                t.SetParent(prev ?? anchor, true); t.position = start + Vector3.down * (0.06f * k); t.rotation = anchor.rotation;
                if (first == null) first = t; prev = t;
            }
            var g = new GameObject("PhysBone" + c); g.transform.SetParent(holder, false);
            if (pbType == null) continue;
            var pb = g.AddComponent(pbType);
            Set(pb, "rootTransform", first); Set(pb, "pull", 0.2f); Set(pb, "spring", 0.3f); Set(pb, "gravity", 0.3f); Set(pb, "radius", 0.02f);
            if (colliders.Count > ci1 && pbType.GetField("colliders")?.GetValue(pb) is IList list) { list.Add(colliders[ci0]); list.Add(colliders[ci1]); }
        }
        if (pbType == null) Debug.LogWarning("[AvatarLoad] VRCPhysBone type not found: no PhysBones");
    }

    static Type FindType(string full) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(full)).FirstOrDefault(t => t != null);

    static void Set(Component c, string field, object value)
    {
        var f = c.GetType().GetField(field, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (f == null) { Debug.LogWarning($"[AvatarLoad] {c.GetType().Name}.{field} not found"); return; }
        f.SetValue(c, value);
    }

    static void SetEnum(Component c, string field, string name)
    {
        var f = c.GetType().GetField(field, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (f == null || !f.FieldType.IsEnum) { Debug.LogWarning($"[AvatarLoad] {c.GetType().Name}.{field} not an enum"); return; }
        f.SetValue(c, Enum.Parse(f.FieldType, name));
    }

    // ---------- import settings and the U# program asset ----------

    static void PrepareModels()
    {
        foreach (var n in Names)
        {
            var imp = AssetImporter.GetAtPath(Models + "/" + n + ".fbx") as ModelImporter;
            if (imp == null) throw new Exception("[AvatarLoad] missing " + Models + "/" + n + ".fbx (fetch with Campsite/tools/avatar_load_fetch.sh)");
            if (imp.clipAnimations.Length > 0 && imp.clipAnimations.All(c => c.loopTime)) continue;
            imp.animationType = ModelImporterAnimationType.Generic;
            imp.clipAnimations = imp.defaultClipAnimations.Select(c => { c.loopTime = true; return c; }).ToArray();
            imp.SaveAndReimport();
        }
    }

    static void ProgramAsset()
    {
        const string asset = Dir + "/Scripts/LoadTour.asset";
        if (AssetDatabase.LoadAssetAtPath<UdonSharp.UdonSharpProgramAsset>(asset) == null)
        {
            var pa = ScriptableObject.CreateInstance<UdonSharp.UdonSharpProgramAsset>();
            pa.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(Dir + "/Scripts/LoadTour.cs");
            AssetDatabase.CreateAsset(pa, asset); AssetDatabase.SaveAssets();
            UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync(new UdonSharp.Compiler.UdonSharpCompileOptions { IsEditorBuild = true });
        }
    }
}
