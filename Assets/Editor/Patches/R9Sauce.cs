using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;

// Round 23 sauce drizzles (Cor 12-03: "do the condiments put condiments on food?" -> "yes to sauce drizzling, and make it
// like, squiggly pattern"), applied IN PLACE to the open scene (Assets/Campsite/TestForestVRC.unity). Idempotent: run it
// twice and nothing doubles. It does not save the scene. Run it after R9Condiments (the bottles) and the cooking patches.
//   Assets   Assets/Cooking/Models/sauce/sauce_squiggles.asset: the squiggle ribbons (a glossy half-round bead wiggling
//            along +X on y = 0, `Lens` x `Amps` x 2 phases) and a small drop mesh for the stream; Campsite/Prop Fade
//            materials Sauce.mat (white: the colour per drizzle comes from SauceBook) and Sauce_drops_<kind>.mat.
//   Book     one SauceBook ("R23SauceBook", under the kitchen): the meshes, their sizes, a colour per kind.
//   Food     every CookFood in the scene (table, huts' R15Stock, pools, hidden pieces): a "Sauce" child with three drizzle
//            renderers (off until sauced), and per form where its top is (sauceTop / sauceSpan, from its mesh vertices:
//            the part of the top within a few mm of its highest point, so a drizzle on a round potato or egg stays on
//            its crown).
//   Dishes   every bowl and plate (CookVessel kind 1, 2): a "Sauce" child the same way.
//   Bottles  every condiment bottle pickup (PH_<name>, "R15 bottle <n> <name>", copies "... (1)", anything already
//            carrying a CondimentBottle): a CondimentBottle with its sauce kind, a "SauceNozzle" at the top of the
//            bottle with the stream particles, a "SauceAudio" source with the squirt clips; the pickup's Use is
//            "Squeeze" (auto hold, so the trigger is Use in VR).
// WireAll() is the reusable setup: call it again after copying bottles, food or dishes and the new ones get wired.
public static class R9Sauce
{
    const string FadeShader = "Campsite/Prop Fade";
    const string MeshDir = "Assets/Cooking/Models/sauce", MeshPath = MeshDir + "/sauce_squiggles.asset";
    const string MatDir = "Assets/Cooking/Materials/", AudioDir = "Assets/Cooking/Audio/";
    static readonly float[] Lens = { 0.03f, 0.045f, 0.065f, 0.09f, 0.13f, 0.18f };
    static readonly float[] Amps = { 0.0025f, 0.004f, 0.006f, 0.009f, 0.013f };
    const float BeadR = 0.0026f;
    // kind 1 ketchup, 2 mustard, 3 BBQ, 4 mayo, 5 hot sauce ("Hot Like Mocha"), 6 Tobasko (sRGB)
    static readonly string[] KindNames = { "", "ketchup", "mustard", "BBQ sauce", "mayo", "hot sauce", "Tobasko" };
    static readonly Color[] KindColors = {
        Color.white, new Color(0.60f, 0.04f, 0.03f), new Color(0.92f, 0.68f, 0.07f), new Color(0.30f, 0.10f, 0.04f),
        new Color(0.94f, 0.91f, 0.78f), new Color(0.82f, 0.16f, 0.05f), new Color(0.76f, 0.26f, 0.07f) };
    // what a bottle's name says it holds (the name with "PH_", "R15 bottle <n> " and " (n)" taken off)
    static readonly Dictionary<string, int> BottleKinds = new Dictionary<string, int> {
        { "squeeze_ketchup", 1 }, { "heinous_ketchup", 1 }, { "ketchup", 1 },
        { "flinchs_mustard", 2 }, { "squeeze_mustard", 2 }, { "mustard", 2 },
        { "bbq_sauce", 3 }, { "bbq", 3 }, { "mayo", 4 }, { "sriracha", 5 }, { "hot_sauce", 5 }, { "tobasko", 6 } };
    static List<string> log;

    [MenuItem("Campsite/Patches/R9Sauce (condiment drizzles)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply() { return WireAll(); }

    public static string WireAll()
    {
        log = new List<string>();
        if (Shader.Find(FadeShader) == null) return "[R9Sauce] shader " + FadeShader + " missing: nothing done";
        foreach (var t in new[] { typeof(SauceBook), typeof(CondimentBottle), typeof(CookFood), typeof(CookVessel) })
            if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(t) == null)
                return "[R9Sauce] no U# program asset for " + t.Name + " (make it and compile first): nothing done";
        var kitchen = Object.FindObjectsOfType<CookKitchen>(true).OrderBy(k => k.transform.root.name == "CookingKit" ? 0 : 1).FirstOrDefault();
        if (kitchen == null) return "[R9Sauce] no CookKitchen in the open scene: nothing done";
        UdonSharpEditorUtility.CopyUdonToProxy(kitchen);
        int syncBefore = SyncedBehaviours();

        var meshes = Meshes(out var drop);
        var mat = Mat("Sauce", Color.white, 0.82f);
        var book = Book(kitchen, meshes);
        int nf = 0, nfNew = 0, nv = 0, nb = 0, nbNew = 0;
        foreach (var f in Object.FindObjectsOfType<CookFood>(true))
        {
            if (f.forms == null || f.forms.Length == 0) continue;
            if (Food(f, book, mat)) nfNew++;
            nf++;
        }
        foreach (var v in Object.FindObjectsOfType<CookVessel>(true))
        {
            UdonSharpEditorUtility.CopyUdonToProxy(v);
            if (v.kind != 1 && v.kind != 2) continue;
            v.sauceBook = book; v.sauceRoot = Holder(v.transform, mat);
            UdonSharpEditorUtility.CopyProxyToUdon(v); EditorUtility.SetDirty(v); nv++;
        }
        var clips = Clips();
        var seen = new HashSet<GameObject>();
        foreach (var pk in Object.FindObjectsOfType<VRCPickup>(true))
        {
            var g = pk.gameObject;
            int kind = KindOf(g);
            if (kind == 0 || !seen.Add(g)) continue;
            if (Bottle(g, kind, kitchen, clips, drop)) nbNew++;
            nb++;
        }
        log.Insert(0, "book " + book.name + ": " + meshes.Length + " squiggle meshes");
        log.Add("food: " + nf + " wired (" + nfNew + " new sauce holders)");
        log.Add("dishes (bowls, plates): " + nv);
        log.Add("bottles: " + nb + " wired (" + nbNew + " new)");
        log.Add("synced UdonBehaviours " + syncBefore + " -> " + SyncedBehaviours() + " (the bottles have no synced variables)");
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        var s = "[R9Sauce] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static int SyncedBehaviours() =>
        Object.FindObjectsOfType<VRC.Udon.UdonBehaviour>(true).Count(u => u.SyncMethod == VRC.SDKBase.Networking.SyncType.Continuous || u.SyncMethod == VRC.SDKBase.Networking.SyncType.Manual);

    // ================================================================================================================= bottles
    static int KindOf(GameObject g)
    {
        var cb = g.GetComponent<CondimentBottle>();
        string n = g.name.ToLowerInvariant().Trim();
        n = Regex.Replace(n, @"\s*\(\d+\)$", "");
        n = Regex.Replace(n, @"^r15 bottle \d+ ", "");
        if (n.StartsWith("ph_")) n = n.Substring(3);
        if (BottleKinds.TryGetValue(n, out int k)) return k;
        if (cb != null) { UdonSharpEditorUtility.CopyUdonToProxy(cb); return Mathf.Clamp(cb.kind, 1, 6); }
        return 0;
    }

    static bool Bottle(GameObject g, int kind, CookKitchen kitchen, AudioClip[] clips, Mesh drop)
    {
        var b = g.GetComponent<CondimentBottle>();
        bool fresh = b == null;
        if (fresh) b = g.AddUdonSharpComponent<CondimentBottle>(); else UdonSharpEditorUtility.CopyUdonToProxy(b);
        // the top of the bottle (its own up points out of the nozzle)
        var rs = g.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer) && r.transform.parent?.name != "Sauce").ToList();
        var bb = LocalBounds(g.transform, rs);
        if (bb.size.y < Mathf.Max(bb.size.x, bb.size.z)) log.Add("WARNING " + g.name + ": wider than tall (" + (bb.size * 1000f).ToString("F0") + " mm): is its up the nozzle?");
        var nz = Child(g.transform, "SauceNozzle");
        nz.localPosition = new Vector3(bb.center.x, bb.max.y, bb.center.z);
        nz.localRotation = Quaternion.Euler(-90f, 0f, 0f);   // its +Z (the stream) along the bottle's up
        nz.localScale = Vector3.one;
        var ps = Stream(nz, kind, drop);
        var au = Child(g.transform, "SauceAudio");
        au.localPosition = nz.localPosition; au.localRotation = Quaternion.identity;
        var src = R6Ens.Get<AudioSource>(au.gameObject);
        src.playOnAwake = false; src.loop = false; src.spatialBlend = 1f; src.volume = 0.8f;
        src.rolloffMode = AudioRolloffMode.Logarithmic; src.minDistance = 0.35f; src.maxDistance = 8f; src.dopplerLevel = 0f;
        b.kitchen = kitchen; b.kind = kind; b.nozzle = nz; b.squirtSource = src; b.squirtClips = clips; b.stream = ps;
        UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b);
        var pk = g.GetComponent<VRCPickup>();
        if (pk != null)
        {
            pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.UseText = "Squeeze";
            EditorUtility.SetDirty(pk);
        }
        if (fresh) log.Add(g.name + ": " + KindNames[kind] + " bottle, nozzle " + (nz.localPosition * 1000f).ToString("F0") + " mm");
        return fresh;
    }

    static ParticleSystem Stream(Transform nz, int kind, Mesh drop)
    {
        var go = Child(nz, "SauceStream").gameObject;
        go.transform.localPosition = Vector3.zero; go.transform.localRotation = Quaternion.identity;
        var ps = R6Ens.Get<ParticleSystem>(go);
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 1f; main.loop = true; main.playOnAwake = false;
        main.startLifetime = 0.45f; main.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 0.4f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.0045f, 0.0065f);
        main.gravityModifier = 1f; main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy; main.maxParticles = 48;
        main.startColor = Color.white;
        var em = ps.emission; em.enabled = true; em.rateOverTime = 75f;
        var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 3f; sh.radius = 0.0012f;
        var col = ps.collision; col.enabled = false;
        var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.6f));
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Mesh; r.mesh = drop;
        r.sharedMaterial = Mat("Sauce_drops_" + kind, KindColors[kind], 0.8f);
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        EditorUtility.SetDirty(ps); EditorUtility.SetDirty(r);
        return ps;
    }

    static AudioClip[] Clips()
    {
        var list = new List<AudioClip>();
        for (int i = 0; i < 3; i++)
        {
            string p = AudioDir + "sauce_squirt_" + i + ".ogg";
            var ai = AssetImporter.GetAtPath(p) as AudioImporter;
            if (ai == null) { log.Add("WARNING no audio " + p); continue; }
            var s = ai.defaultSampleSettings;
            if (!ai.forceToMono || ai.loadInBackground || s.loadType != AudioClipLoadType.DecompressOnLoad || s.compressionFormat != AudioCompressionFormat.Vorbis)
            {
                ai.forceToMono = true; ai.loadInBackground = false;
                s.loadType = AudioClipLoadType.DecompressOnLoad; s.compressionFormat = AudioCompressionFormat.Vorbis; s.quality = 0.6f;
                ai.defaultSampleSettings = s; ai.SaveAndReimport();
            }
            var c = AssetDatabase.LoadAssetAtPath<AudioClip>(p);
            if (c != null) list.Add(c);
        }
        return list.ToArray();
    }

    // ================================================================================================================= food
    // returns true when its sauce holder is new
    static bool Food(CookFood f, SauceBook book, Material mat)
    {
        UdonSharpEditorUtility.CopyUdonToProxy(f);
        bool fresh = f.transform.Find("Sauce") == null;
        f.sauceBook = book;
        f.sauceRoot = Holder(f.transform, mat);
        int n = f.forms.Length;
        var top = new Vector4[n]; var span = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            float fh = f.formHeight != null && i < f.formHeight.Length ? f.formHeight[i] : 0.02f;
            top[i] = new Vector4(0f, fh, 0f, 0.01f); span[i] = new Vector3(0.025f, 0.018f, 0f);
            if (f.forms[i] != null) Top(f.forms[i].transform, ref top[i], ref span[i]);
        }
        f.sauceTop = top; f.sauceSpan = span;
        UdonSharpEditorUtility.CopyProxyToUdon(f); EditorUtility.SetDirty(f);
        return fresh;
    }

    // the top of a form, in the form root's space, from its mesh vertices: the part within a few mm of the highest point
    // (one piece), or the upper third of the pile (several pieces)
    static void Top(Transform fr, ref Vector4 top, ref Vector3 span)
    {
        var pts = new List<Vector3>(); float w = 0f; int pieces = 0;
        // its pieces (the children the food lays out), or the form root itself when it has none
        var units = fr.childCount > 0 ? Enumerable.Range(0, fr.childCount).Select(c => fr.GetChild(c)).ToList() : new List<Transform> { fr };
        foreach (var piece in units)
        {
            float pieceTop = float.NegativeInfinity;
            foreach (var mf in piece.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || mf.GetComponent<MeshRenderer>() == null) continue;
                var vs = mf.sharedMesh.vertices;
                if (vs == null || vs.Length == 0)
                {
                    var mb = mf.sharedMesh.bounds;
                    vs = Enumerable.Range(0, 8).Select(k => mb.center + Vector3.Scale(mb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1))).ToArray();
                }
                foreach (var v in vs)
                {
                    var p = fr.InverseTransformPoint(mf.transform.TransformPoint(v));
                    pts.Add(p); pieceTop = Mathf.Max(pieceTop, p.y);
                }
            }
            if (float.IsNegativeInfinity(pieceTop)) continue;
            pieces++; w = Mathf.Max(w, pieceTop - (piece == fr ? 0f : piece.localPosition.y));
        }
        if (pts.Count == 0) return;
        float yMax = pts.Max(p => p.y), yMin = pts.Min(p => p.y);
        float sy = Mathf.Max(1e-4f, Mathf.Abs(fr.lossyScale.y));
        float band = pieces > 1 ? Mathf.Max(0.004f / sy, (yMax - yMin) * 0.35f) : 0.004f / sy;
        var hi = pts.Where(p => p.y >= yMax - band).ToList();
        float x0 = pts.Min(p => p.x), x1 = pts.Max(p => p.x), z0 = pts.Min(p => p.z), z1 = pts.Max(p => p.z);
        float px0 = hi.Min(p => p.x), px1 = hi.Max(p => p.x), pz0 = hi.Min(p => p.z), pz1 = hi.Max(p => p.z);
        float hx = Mathf.Max((px1 - px0) * 0.5f, (x1 - x0) * 0.5f * 0.35f), hz = Mathf.Max((pz1 - pz0) * 0.5f, (z1 - z0) * 0.5f * 0.35f);
        float y = pieces > 1 ? hi.Average(p => p.y) : yMax;
        top = new Vector4((px0 + px1) * 0.5f, y, (pz0 + pz1) * 0.5f, Mathf.Max(0.002f, w));
        span = hx >= hz ? new Vector3(hx, hz, 0f) : new Vector3(hz, hx, 90f);
    }

    // "Sauce" with d0..d2: MeshFilter + MeshRenderer each, off until sauced
    static Transform Holder(Transform owner, Material mat)
    {
        var root = Child(owner, "Sauce");
        bool fresh = root.childCount == 0;
        root.localPosition = Vector3.zero; root.localRotation = Quaternion.identity; root.localScale = Vector3.one;
        for (int i = 0; i < 3; i++)
        {
            var d = Child(root, "d" + i);
            R6Ens.Get<MeshFilter>(d.gameObject);
            var r = R6Ens.Get<MeshRenderer>(d.gameObject);
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = true;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.BlendProbes;
            GameObjectUtility.SetStaticEditorFlags(d.gameObject, 0);
            if (fresh) d.gameObject.SetActive(false);
        }
        GameObjectUtility.SetStaticEditorFlags(root.gameObject, 0);
        if (fresh) root.gameObject.SetActive(false);
        return root;
    }

    static Transform Child(Transform parent, string name)
    {
        var t = parent.Find(name);
        if (t == null) { t = new GameObject(name).transform; t.SetParent(parent, false); }
        t.gameObject.layer = parent.gameObject.layer;
        return t;
    }

    static Bounds LocalBounds(Transform frame, IEnumerable<Renderer> rs)
    {
        bool any = false; Bounds b = new Bounds(Vector3.up * 0.1f, Vector3.one * 0.04f);
        foreach (var r in rs)
        {
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            var mb = mf.sharedMesh.bounds;
            for (int k = 0; k < 8; k++)
            {
                var c = mb.center + Vector3.Scale(mb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                var p = frame.InverseTransformPoint(r.transform.TransformPoint(c));
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
            }
        }
        return b;
    }

    // ================================================================================================================= book
    static SauceBook Book(CookKitchen kitchen, Mesh[] meshes)
    {
        var t = kitchen.transform.Find("R23SauceBook");
        var existing = Object.FindObjectsOfType<SauceBook>(true).FirstOrDefault();
        if (t == null && existing != null) t = existing.transform;
        if (t == null) { t = new GameObject("R23SauceBook").transform; t.SetParent(kitchen.transform, false); }
        var b = t.GetComponent<SauceBook>();
        if (b == null) b = t.gameObject.AddUdonSharpComponent<SauceBook>(); else UdonSharpEditorUtility.CopyUdonToProxy(b);
        b.meshes = meshes; b.lens = Lens.ToArray(); b.amps = Amps.ToArray(); b.colors = KindColors.ToArray(); b.names = KindNames.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(b); EditorUtility.SetDirty(b);
        return b;
    }

    static Material Mat(string name, Color c, float gloss)
    {
        string path = MatDir + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        var sh = Shader.Find(FadeShader);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh; m.enableInstancing = true; m.color = c; m.mainTexture = null;
        m.SetFloat("_Glossiness", gloss); m.SetFloat("_Metallic", 0f);
        m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP");
        m.SetTexture("_MetallicGlossMap", null); m.DisableKeyword("_METALLICGLOSSMAP");
        m.SetTexture("_OcclusionMap", null); m.DisableKeyword("_PROPFADE_OCCLUSION"); m.DisableKeyword("_DETAIL_MULX2");
        EditorUtility.SetDirty(m);
        return m;
    }

    // ================================================================================================================= meshes
    static void Folder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int s = path.LastIndexOf('/');
        Folder(path.Substring(0, s));
        AssetDatabase.CreateFolder(path.Substring(0, s), path.Substring(s + 1));
    }

    // the squiggles, in SauceBook order ((lengthIdx * Amps.Length + ampIdx) * 2 + phase), and the stream's drop
    static Mesh[] Meshes(out Mesh drop)
    {
        Folder(MeshDir);
        if (AssetDatabase.LoadMainAssetAtPath(MeshPath) == null)
            AssetDatabase.CreateAsset(new Mesh { name = "sauce_squiggles" }, MeshPath);   // an empty main asset: Unity names it after the file
        bool created = true;
        var have = AssetDatabase.LoadAllAssetsAtPath(MeshPath).OfType<Mesh>().Where(m => m.name != "sauce_squiggles").GroupBy(m => m.name).ToDictionary(g => g.Key, g => g.First());
        Mesh Get(string n)
        {
            if (have.TryGetValue(n, out var m)) { m.Clear(); return m; }
            m = new Mesh { name = n };
            if (!created) { AssetDatabase.CreateAsset(m, MeshPath); created = true; } else AssetDatabase.AddObjectToAsset(m, MeshPath);
            have[n] = m;
            return m;
        }
        drop = Get("SauceDrop"); Drop(drop);
        var list = new List<Mesh>();
        for (int li = 0; li < Lens.Length; li++)
            for (int ai = 0; ai < Amps.Length; ai++)
                for (int ph = 0; ph < 2; ph++)
                {
                    var m = Get("Squiggle_" + (int)(Lens[li] * 1000) + "_" + (Amps[ai] * 1000).ToString("F1") + "_" + ph);
                    Squiggle(m, Lens[li], Amps[ai], ph);
                    EditorUtility.SetDirty(m);
                    list.Add(m);
                }
        EditorUtility.SetDirty(drop);
        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(MeshPath);
        return list.ToArray();
    }

    // a glossy bead of sauce: a flattened half tube along a hand-drizzled wiggle (a curtate cycloid: the turns bunch up,
    // the runs between them stretch), tapered at both ends, its base a little under y = 0 so it hugs the food
    static void Squiggle(Mesh m, float L, float A, int phase)
    {
        float lambda = Mathf.Max(0.011f, 2.7f * A) * (phase == 1 ? 1.13f : 1f);
        float w = 2f * Mathf.PI / lambda, phi = phase == 1 ? Mathf.PI * 0.6f : 0f;
        float bunch = 0.55f / w;   // < 1 / w: no loops (a crossing bead would flicker)
        // the centre line, densely, then resampled every ~1.3 mm
        var dense = new List<Vector3>();
        int nd = 1500;
        for (int i = 0; i <= nd; i++)
        {
            float t = -L * 0.5f + L * i / nd, th = w * t + phi;
            dense.Add(new Vector3(t - bunch * Mathf.Sin(th), 0f, A * Mathf.Cos(th)));
        }
        // centre it along X and fit its length to L
        float minX = dense.Min(p => p.x), maxX = dense.Max(p => p.x), k = L / Mathf.Max(1e-5f, maxX - minX), mid = (minX + maxX) * 0.5f;
        for (int i = 0; i < dense.Count; i++) dense[i] = new Vector3((dense[i].x - mid) * k, 0f, dense[i].z);
        var path = new List<Vector3> { dense[0] }; float acc = 0f;
        for (int i = 1; i < dense.Count; i++)
        {
            acc += (dense[i] - dense[i - 1]).magnitude;
            if (acc >= 0.0013f || i == dense.Count - 1) { path.Add(dense[i]); acc = 0f; }
        }
        float total = 0f; var along = new float[path.Count];
        for (int i = 1; i < path.Count; i++) { total += (path[i] - path[i - 1]).magnitude; along[i] = total; }
        const int Seg = 6;
        var verts = new List<Vector3>(); var norms = new List<Vector3>(); var uvs = new List<Vector2>(); var tris = new List<int>();
        for (int i = 0; i < path.Count; i++)
        {
            Vector3 tan = (path[Mathf.Min(i + 1, path.Count - 1)] - path[Mathf.Max(i - 1, 0)]); tan.y = 0f; tan.Normalize();
            Vector3 side = new Vector3(-tan.z, 0f, tan.x);
            float e = Mathf.Min(along[i], total - along[i]) / 0.006f;   // taper over the last 6 mm
            float taper = Mathf.Clamp01(e); taper = 0.2f + 0.8f * Mathf.Sqrt(taper);
            float wob = 1f + 0.12f * Mathf.Sin(along[i] * 210f + phase * 2f);
            float r = BeadR * taper * wob;
            for (int s = 0; s <= Seg; s++)
            {
                float a = Mathf.PI * s / Seg;
                float cx = Mathf.Cos(a), sy = Mathf.Sin(a);
                verts.Add(path[i] + side * (cx * r) + Vector3.up * (sy * r * 0.72f - r * 0.22f));
                norms.Add((side * (cx * 0.72f) + Vector3.up * sy).normalized);
                uvs.Add(new Vector2(along[i] / Mathf.Max(total, 1e-4f), s / (float)Seg));
            }
            if (i == 0) continue;
            int b0 = (i - 1) * (Seg + 1), b1 = i * (Seg + 1);
            for (int s = 0; s < Seg; s++)
            {
                tris.Add(b0 + s); tris.Add(b1 + s); tris.Add(b0 + s + 1);
                tris.Add(b0 + s + 1); tris.Add(b1 + s); tris.Add(b1 + s + 1);
            }
        }
        // end caps: a fan to a point just past each end
        foreach (int end in new[] { 0, path.Count - 1 })
        {
            Vector3 dir = end == 0 ? (path[0] - path[1]).normalized : (path[end] - path[end - 1]).normalized;
            int c = verts.Count, b = end * (Seg + 1);
            verts.Add(path[end] + dir * BeadR * 0.4f + Vector3.up * (BeadR * 0.05f)); norms.Add((dir + Vector3.up).normalized); uvs.Add(new Vector2(end == 0 ? 0f : 1f, 0.5f));
            for (int s = 0; s < Seg; s++)
            {
                if (end == 0) { tris.Add(c); tris.Add(b + s); tris.Add(b + s + 1); }
                else { tris.Add(c); tris.Add(b + s + 1); tris.Add(b + s); }
            }
        }
        m.SetVertices(verts); m.SetNormals(norms); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
        m.RecalculateBounds();
        FixWinding(m);
    }

    // triangles face their normals (outward, up): flip any that face the other way
    static void FixWinding(Mesh m)
    {
        var v = m.vertices; var n = m.normals; var t = m.triangles;
        for (int i = 0; i < t.Length; i += 3)
        {
            var f = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
            if (f.sqrMagnitude < 1e-16f) continue;
            if (Vector3.Dot(f, n[t[i]] + n[t[i + 1]] + n[t[i + 2]]) < 0f) { int s = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = s; }
        }
        m.triangles = t;
    }

    // a unit-diameter low sphere (an octahedron split twice), the stream's drops
    static void Drop(Mesh m)
    {
        var v = new List<Vector3> { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        var t = new List<int> { 0, 2, 4, 4, 2, 1, 1, 2, 5, 5, 2, 0, 4, 3, 0, 1, 3, 4, 5, 3, 1, 0, 3, 5 };
        for (int it = 0; it < 2; it++)
        {
            var nt = new List<int>(); var cache = new Dictionary<long, int>();
            int Mid(int a, int b)
            {
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (cache.TryGetValue(key, out int i)) return i;
                v.Add(((v[a] + v[b]) * 0.5f).normalized); cache[key] = v.Count - 1; return v.Count - 1;
            }
            for (int i = 0; i < t.Count; i += 3)
            {
                int a = t[i], b = t[i + 1], c = t[i + 2], ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                nt.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
            }
            t = nt;
        }
        m.SetVertices(v.Select(p => p * 0.5f).ToList()); m.SetNormals(v.Select(p => p.normalized).ToList()); m.SetTriangles(t, 0);
        m.RecalculateBounds();
        FixWinding(m);
    }
}
