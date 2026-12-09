using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Components;

// Campfire prototype for the VRChat test scene. Call ProgramAssets() before the U# compile and Place() right after
// CampsiteWood.Setup(): every WoodPiece in the scene (logs, sticks, cones) becomes fuel, and a fire kit is laid out
// by the camp: lighter, matches, flint and steel, fire starters, paper towels, bucket, shovel, loose rocks, a water
// barrel and a tarp shelter over the kit (the camp woodpile stands beside the pit). Each fire site also carries an
// ash bed with charred bits (grows with burn time, stays after the fire) and a steam emitter for rain. The pieces are CC0 models (Poly Haven scans, and low-poly shapes from
// Quaternius, KayKit and The Base Mesh retextured with Poly Haven / ambientCG materials, see CREDITS.md) from
// Assets/CampfireTent/Models; a missing model falls back to the old flat-colour primitive. Sounds: a crackle loop
// pair per fire that follows heat, and one-shots (strike, light, hiss, dig, stake, paper) from FireManager.
public static class CampfireSetup
{
    const string Dir = "Assets/CampfireTent/", Gen = Dir + "Generated/", ModelDir = Dir + "Models/", TexDir = Dir + "Textures/", AudioDir = Dir + "Audio/";
    static readonly string[] Programs = { "FireManager", "Campfire", "FireTinder", "FireLighter", "FireMatch", "FireMatchbox", "FireSteel", "FireBucket", "FireShovel", "FireTowelRoll", "FireTowelEnd", "TentManager", "TentPart", "TentBed" };
    internal const int PickupLayer = 13;

    public static void ProgramAssets()
    {
        foreach (var n in Programs)
        {
            string asset = Dir + "Scripts/" + n + ".asset";
            if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(asset) != null) continue;
            var pa = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
            pa.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(Dir + "Scripts/" + n + ".cs");
            AssetDatabase.CreateAsset(pa, asset);
        }
        AssetDatabase.SaveAssets();
    }

    static bool HaveAllPrograms() => Programs.All(n => AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(Dir + "Scripts/" + n + ".asset") != null);

    // ---- materials ---------------------------------------------------------------------------------------
    internal static Material Col(string name, Color c, float smooth = 0.2f, bool emissive = false)
    {
        if (!AssetDatabase.IsValidFolder(Dir + "Generated")) AssetDatabase.CreateFolder("Assets/CampfireTent", "Generated");
        string path = Gen + "cf_" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
        m.color = c; m.SetFloat("_Glossiness", smooth); m.enableInstancing = true;
        if (emissive)
        {
            m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", c * 2f);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        EditorUtility.SetDirty(m);
        return m;
    }

    internal static Material Particle(string name, bool additive, Color tint)
    {
        if (!AssetDatabase.IsValidFolder(Dir + "Generated")) AssetDatabase.CreateFolder("Assets/CampfireTent", "Generated");
        string path = Gen + "cf_" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        var sh = Shader.Find(additive ? "Legacy Shaders/Particles/Additive" : "Legacy Shaders/Particles/Alpha Blended");
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh;
        m.mainTexture = AssetDatabase.GetBuiltinExtraResource<Texture2D>("Default-Particle.psd");
        m.SetColor("_TintColor", tint);
        EditorUtility.SetDirty(m);
        return m;
    }

    // ---- real models and their materials ------------------------------------------------------------------
    // one of our textures, or for a model the forest thread already imported into Assets/Campsite, its copy there
    internal static Texture2D Tex(string key, string kind)
    {
        foreach (var ext in new[] { ".jpg", ".png" })
        {
            var mine = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + key + "_" + kind + ext);
            if (mine != null) return mine;
        }
        string want = kind == "albedo" ? "_diff" : kind == "normal" ? "_nor_gl" : null;
        if (want == null) return null;
        foreach (var g in AssetDatabase.FindAssets(key + want, new[] { "Assets/Campsite" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(g);
            if (System.IO.Path.GetFileNameWithoutExtension(path).StartsWith(key + want)) { var t = AssetDatabase.LoadAssetAtPath<Texture2D>(path); if (t != null) return t; }
        }
        return null;
    }

    // Standard PBR material. ms = metal (R), occlusion (G), smoothness (A); without one, metal/smooth are constants.
    internal static Material Pbr(string name, string key, Color tint, float metal, float smooth, float tile = 1f, bool cutout = false, string emission = null)
    {
        if (!AssetDatabase.IsValidFolder(Dir + "Generated")) AssetDatabase.CreateFolder("Assets/CampfireTent", "Generated");
        string path = Gen + "cf_" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
        m.shader = Shader.Find("Standard");
        m.color = tint; m.enableInstancing = true;
        Texture2D alb = Tex(key, "albedo"), nor = Tex(key, "normal"), ms = Tex(key, "ms");
        if (alb == null) Debug.LogWarning("[Campsite] campfire kit: no albedo for " + key);
        m.mainTexture = alb; m.mainTextureScale = Vector2.one * tile;
        if (nor != null) { m.SetTexture("_BumpMap", nor); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP"); }
        else { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
        if (ms != null)
        {
            m.SetTexture("_MetallicGlossMap", ms); m.EnableKeyword("_METALLICGLOSSMAP"); m.SetFloat("_GlossMapScale", smooth);
            m.SetTexture("_OcclusionMap", ms); m.SetFloat("_OcclusionStrength", 1f);
        }
        else
        {
            m.SetTexture("_MetallicGlossMap", null); m.DisableKeyword("_METALLICGLOSSMAP"); m.SetTexture("_OcclusionMap", null);
            m.SetFloat("_Metallic", metal); m.SetFloat("_Glossiness", smooth);
        }
        if (cutout)
        {
            m.SetFloat("_Mode", 1); m.SetFloat("_Cutoff", 0.5f); m.EnableKeyword("_ALPHATEST_ON");
            m.SetOverrideTag("RenderType", "TransparentCutout"); m.renderQueue = (int)RenderQueue.AlphaTest;
        }
        if (emission != null)
        {
            m.EnableKeyword("_EMISSION"); m.SetTexture("_EmissionMap", Tex(emission, "emission")); m.SetColor("_EmissionColor", Color.black);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        EditorUtility.SetDirty(m);
        return m;
    }

    // see-through glowing glass (the lantern)
    internal static Material Glass(string name, Color c, Color glow)
    {
        var m = Col(name, c, 0.9f, false);
        m.SetFloat("_Mode", 3); m.SetOverrideTag("RenderType", "Transparent");
        m.SetInt("_SrcBlend", (int)BlendMode.One); m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha); m.SetInt("_ZWrite", 0);
        m.DisableKeyword("_ALPHATEST_ON"); m.DisableKeyword("_ALPHABLEND_ON"); m.EnableKeyword("_ALPHAPREMULTIPLY_ON");
        m.renderQueue = (int)RenderQueue.Transparent;
        m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", glow); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        EditorUtility.SetDirty(m);
        return m;
    }

    // note: the kit FBX meshes come in with Blender -Y as Unity -Z, so pieces authored "pointing" along Unity +Z are turned 180 degrees
    internal static Mesh KitMesh(string file, string mesh)
        => AssetDatabase.LoadAllAssetsAtPath(ModelDir + file + ".fbx").OfType<Mesh>().FirstOrDefault(x => x.name == mesh);

    internal static GameObject Model(Transform parent, Mesh mesh, Vector3 pos, params Material[] mats)
    {
        var g = new GameObject(mesh.name); g.transform.SetParent(parent, false); g.transform.localPosition = pos; g.layer = parent.gameObject.layer;
        g.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = g.AddComponent<MeshRenderer>();
        if (mats.Length != mesh.subMeshCount) Debug.LogWarning($"[Campsite] campfire kit: {mesh.name} has {mesh.subMeshCount} submeshes, given {mats.Length} materials");
        r.sharedMaterials = mats;
        return g;
    }

    // the pickup's box collider around a model child at offset (at least minThick each way, so small things stay grabbable)
    internal static void FitBox(GameObject pickup, Mesh mesh, Vector3 offset, float minThick)
    {
        var b = mesh.bounds; var bc = pickup.GetComponent<BoxCollider>();
        bc.center = b.center + offset;
        bc.size = new Vector3(Mathf.Max(b.size.x, minThick), Mathf.Max(b.size.y, minThick), Mathf.Max(b.size.z, minThick));
    }

    static AudioClip Clip(string n) => AssetDatabase.LoadAssetAtPath<AudioClip>(AudioDir + n + ".ogg");

    internal static AudioSource Sound3D(Transform parent, string name, AudioClip clip, bool loop, float range)
    {
        var g = new GameObject(name); g.transform.SetParent(parent, false);
        var a = g.AddComponent<AudioSource>();
        a.clip = clip; a.loop = loop; a.playOnAwake = loop; a.volume = loop ? 0f : 1f;
        a.spatialBlend = 1f; a.rolloffMode = AudioRolloffMode.Linear; a.minDistance = 1f; a.maxDistance = range; a.dopplerLevel = 0f;
        a.spread = 60f; a.priority = loop ? 100 : 128;
        return a;
    }

    // a disc of diameter 1 in XZ: flat (height 0) or a low lumpy mound (height at the centre), planar UVs; saved as an asset
    static Mesh DiscMesh(string name, float height)
    {
        string path = Gen + name + ".asset";
        var m = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (m == null) { m = new Mesh(); AssetDatabase.CreateAsset(m, path); }
        m.Clear();
        const int rings = 6, seg = 28;
        var v = new List<Vector3> { new Vector3(0, height, 0) }; var uv = new List<Vector2> { new Vector2(0.5f, 0.5f) }; var t = new List<int>();
        var rnd = new System.Random(5);
        for (int r = 1; r <= rings; r++)
            for (int k = 0; k < seg; k++)
            {
                float a = k * Mathf.PI * 2 / seg, rr = 0.5f * r / rings;
                float y = r < rings ? height * (1f - Mathf.Pow(rr / 0.5f, 1.6f)) * (0.75f + 0.5f * (float)rnd.NextDouble()) : 0f;
                v.Add(new Vector3(Mathf.Cos(a) * rr, y, Mathf.Sin(a) * rr)); uv.Add(new Vector2(0.5f + Mathf.Cos(a) * rr, 0.5f + Mathf.Sin(a) * rr));
            }
        for (int k = 0; k < seg; k++) { t.Add(0); t.Add(1 + (k + 1) % seg); t.Add(1 + k); }
        for (int r = 1; r < rings; r++)
            for (int k = 0; k < seg; k++)
            {
                int a = 1 + (r - 1) * seg + k, b = 1 + (r - 1) * seg + (k + 1) % seg, c = a + seg, d = b + seg;
                t.Add(a); t.Add(b); t.Add(d); t.Add(a); t.Add(d); t.Add(c);
            }
        m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(t, 0); m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
        EditorUtility.SetDirty(m);
        return m;
    }

    // ---- building blocks ---------------------------------------------------------------------------------
    internal static GameObject Part(Transform parent, PrimitiveType t, Vector3 pos, Vector3 scale, Material m, Vector3 euler = default, bool keepCollider = false)
    {
        var g = GameObject.CreatePrimitive(t);
        if (!keepCollider) Object.DestroyImmediate(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos; g.transform.localScale = scale; g.transform.localEulerAngles = euler;
        var r = g.GetComponent<MeshRenderer>(); r.sharedMaterial = m;
        r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return g;
    }

    // a synced pickup: root with a box collider, rigidbody, VRCPickup and VRCObjectSync
    internal static GameObject Pickup(string name, Transform parent, Vector3 pos, float yaw, Vector3 boxSize, Vector3 boxCentre, float mass, string label)
    {
        var g = new GameObject(name);
        g.transform.SetParent(parent, false);
        g.transform.SetPositionAndRotation(pos, Quaternion.Euler(0, yaw, 0));
        g.layer = PickupLayer;
        var bc = g.AddComponent<BoxCollider>(); bc.size = boxSize; bc.center = boxCentre;
        var rb = g.AddComponent<Rigidbody>(); rb.mass = mass; rb.drag = 0.1f; rb.angularDrag = 0.5f; rb.interpolation = RigidbodyInterpolation.Interpolate;
        var pk = g.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = label;
        g.AddComponent<VRCObjectSync>();
        return g;
    }

    static ParticleSystem Particles(string name, Transform parent, Material m, bool loop)
    {
        var g = new GameObject(name); g.transform.SetParent(parent, false);
        g.transform.localRotation = Quaternion.Euler(-90, 0, 0);   // cone points up
        var ps = g.AddComponent<ParticleSystem>();
        var main = ps.main; main.loop = loop; main.playOnAwake = loop; main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        var em = ps.emission; em.rateOverTime = loop ? 1f : 0f;
        var r = g.GetComponent<ParticleSystemRenderer>(); r.sharedMaterial = m;
        r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
        return ps;
    }

    static Gradient Fade(Color a, Color b)
    {
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(a, 0), new GradientColorKey(b, 1) },
                  new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.15f), new GradientAlphaKey(0, 1) });
        return g;
    }

    static GameObject SmallFlame(Transform parent, Vector3 pos, Material m)
    {
        var f = Part(parent, PrimitiveType.Sphere, pos, new Vector3(0.014f, 0.032f, 0.014f), m);
        f.name = "flame"; f.SetActive(false);
        return f;
    }

    internal static Vector3 Ground(float x, float z, float lift) => new Vector3(x, CampsiteBuild.GroundY(x, z) + lift, z);

    public static void Place()
    {
        if (!HaveAllPrograms())
        {
            ProgramAssets();
            UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync(new UdonSharp.Compiler.UdonSharpCompileOptions { IsEditorBuild = true });
        }
        // models first imported before CampfireImport compiled keep their Z-up node rotation: reimport them with its rules
        foreach (var g in AssetDatabase.FindAssets("t:Model", new[] { ModelDir.TrimEnd('/') }))
        {
            var mp = AssetDatabase.GUIDToAssetPath(g);
            if (AssetImporter.GetAtPath(mp) is ModelImporter mi && (!mi.bakeAxisConversion || mi.materialImportMode != ModelImporterMaterialImportMode.None))
            { Debug.Log("[Campsite] campfire kit: reimporting " + mp); AssetDatabase.ImportAsset(mp, ImportAssetOptions.ForceUpdate); }
        }
        foreach (var n in new[] { "kit_tarp", "kit_towel_roll", "kit_bucket", "kit_shovel" })
        { var km = AssetDatabase.LoadAllAssetsAtPath(ModelDir + n + ".fbx").OfType<Mesh>().FirstOrDefault(); if (km != null) Debug.Log($"[Campsite] campfire kit mesh {km.name} bounds {km.bounds.center:F3} size {km.bounds.size:F3}"); }
        var c = CampsiteLayout.Camp;
        Vector3 G(float dx, float dz, float lift = 0) => Ground(c.x + dx, c.y + dz, lift);
        var root = new GameObject("CampfireKit").transform;

        var red = Col("starter", new Color(0.75f, 0.1f, 0.08f), 0.3f);
        var paper = Col("paper", new Color(0.93f, 0.93f, 0.9f), 0.05f);
        var steelM = Col("steel", new Color(0.45f, 0.47f, 0.5f), 0.7f);
        var flintM = Col("flint", new Color(0.16f, 0.16f, 0.18f), 0.5f);
        var plastic = Col("lighter", new Color(0.1f, 0.45f, 0.75f), 0.6f);
        var boxM = Col("matchbox", new Color(0.8f, 0.65f, 0.2f), 0.2f);
        var matchWood = Col("match_wood", new Color(0.82f, 0.72f, 0.52f), 0.1f);
        var matchHead = Col("match_head", new Color(0.7f, 0.12f, 0.1f), 0.2f);
        var flameM = Col("flame", new Color(1f, 0.6f, 0.15f), 0.2f, true);
        var bucketM = Col("bucket", new Color(0.5f, 0.52f, 0.55f), 0.55f);
        var fill = Col("bucket_fill", new Color(0.25f, 0.4f, 0.55f), 0.6f);
        var wood = Col("handle", new Color(0.5f, 0.36f, 0.22f), 0.1f);
        var dirtM = Col("dirt", new Color(0.25f, 0.17f, 0.1f), 0.05f);
        var rockM = Col("rock", new Color(0.42f, 0.42f, 0.4f), 0.1f);
        var tarp = Col("tarp", new Color(0.2f, 0.35f, 0.25f), 0.3f);
        var barrel = Col("barrel", new Color(0.35f, 0.24f, 0.15f), 0.15f);
        var water = Col("water", new Color(0.2f, 0.35f, 0.5f), 0.9f);
        var coal = Col("coals", new Color(0.06f, 0.05f, 0.05f), 0.05f, true);
        var scorchM = Col("scorch", new Color(0.05f, 0.045f, 0.04f), 0f);
        var pFlame = Particle("p_flame", true, new Color(1f, 0.72f, 0.32f, 0.5f));
        var pSmoke = Particle("p_smoke", false, new Color(0.45f, 0.45f, 0.45f, 0.35f));
        var pDirt = Particle("p_dirt", false, new Color(0.3f, 0.2f, 0.12f, 0.6f));
        // real-model materials (Standard; textures from Assets/CampfireTent/Textures or the forest thread's copies)
        var mWood = Pbr("k_wood", "fine_grained_wood", Color.white, 0f, 0.35f);
        var mWoodLight = Pbr("k_wood_light", "wood_light", new Color(1f, 0.93f, 0.8f), 0f, 0.25f);
        var mSteel = Pbr("k_steel", "metal009", Color.white, 1f, 0.8f);
        var mSteelDark = Pbr("k_steel_dark", "metal046a", Color.white, 1f, 0.75f);
        var mCard = Pbr("k_cardboard", "cardboard004", Color.white, 0f, 0.5f);
        var mCardIn = Pbr("k_cardboard_inner", "cardboard004", new Color(0.8f, 0.75f, 0.7f), 0f, 0.4f);
        var mStrip = Pbr("k_strike_strip", "rock035", new Color(0.75f, 0.45f, 0.35f), 0f, 0.35f, 2f);
        var mFlint = Pbr("k_flint", "rock035", Color.white, 0f, 0.8f);
        var mStarter = Pbr("k_starter", "oriented_strand_board", new Color(0.95f, 0.85f, 0.75f), 0f, 0.25f);
        var mPaper = Pbr("k_paper", "paper001", Color.white, 0f, 0.1f);
        var mPaperRoll = Pbr("k_paper_roll", "paper_roll", Color.white, 0f, 0.1f);   // the roll's own atlas (Tools~/towel_textures.py): perforations, spiral ends
        var mTarp = Pbr("k_tarp", "fabric023", Color.white, 0f, 0.4f);
        var mBark = Pbr("k_bark", "pine_bark", Color.white, 0f, 0.2f);
        var mSpade = Pbr("k_spade", "rusted_spade_01", Color.white, 0f, 0.5f);
        var mBucket = Pbr("k_bucket", "wooden_bucket_01", Color.white, 0f, 0.3f);
        var mLighter = Pbr("k_lighter", "vintage_lighter", Color.white, 0.85f, 0.55f);
        var mBarrel = Pbr("k_barrel", "wine_barrel_01", Color.white, 0f, 0.3f);
        var mStone = Pbr("k_stone", "stone_fire_pit", Color.white, 0f, 0.2f);
        // ash bed (Cor 12-02 #4/#5: no scorch decal the moment a fire starter is lit; ash grows under a fire that has
        // really burned): Textures/ash_scorch_albedo.png, made by Tools~/make_ash_texture.py from the scorch texture
        // (its ragged round alpha; the "scorch_albedo" in the name keeps CampfireImport's alpha rule), scorch normal map
        var mAsh = Pbr("k_ash", "ash_scorch", Color.white, 0f, 0.05f, 1f, true);
        { var an = Tex("scorch", "normal"); if (an != null && mAsh.GetTexture("_BumpMap") == null) { mAsh.SetTexture("_BumpMap", an); mAsh.SetFloat("_BumpScale", 0.6f); mAsh.EnableKeyword("_NORMALMAP"); EditorUtility.SetDirty(mAsh); } }
        var mCharBits = Pbr("k_char_bits", "pine_bark", new Color(0.1f, 0.09f, 0.085f), 0f, 0.2f);   // charred chunks: bark gone black
        var pSteam = Particle("p_steam", false, new Color(0.85f, 0.85f, 0.85f, 0.3f));
        var mCoals = Pbr("k_coals", "lava002", new Color(0.35f, 0.33f, 0.32f), 0f, 0.15f, 0.7f, false, "lava002");
        var disc = DiscMesh("cf_disc", 0f); var mound = DiscMesh("cf_mound", 1.5f);

        // ---- manager and its shared effects ------------------------------------------------------------
        var mgrGo = new GameObject("FireManager"); mgrGo.transform.SetParent(root, false);
        var mgr = mgrGo.AddUdonSharpComponent<FireManager>();
        var pool = new List<AudioSource>();
        for (int i = 0; i < 6; i++) pool.Add(Sound3D(mgrGo.transform, "sfx_" + i, null, false, 15f));
        mgr.sfxPool = pool.ToArray();
        mgr.sfxClips = new[] { Clip("fire_ignite"), Clip("match_strike"), Clip("lighter_click"), Clip("flint_strike"), Clip("water_hiss"), Clip("shovel_dig"),
                               Clip("stake_hit_0"), Clip("stake_hit_1"), Clip("stake_hit_2"), Clip("paper_tear") };
        mgr.sfxVolume = new[] { 0.75f, 0.7f, 0.6f, 0.7f, 0.9f, 0.8f, 0.9f, 0.9f, 0.9f, 0.6f };
        var sparks = Particles("sparks", mgrGo.transform, pFlame, false);
        { var m = sparks.main; m.startLifetime = new ParticleSystem.MinMaxCurve(0.2f, 0.5f); m.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.2f); m.startSize = new ParticleSystem.MinMaxCurve(0.008f, 0.02f); m.startColor = new Color(1f, 0.85f, 0.5f); m.gravityModifier = 0.6f; m.maxParticles = 60;
          var sh = sparks.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.01f; }
        var fizzle = Particles("fizzle", mgrGo.transform, pSmoke, false);
        { var m = fizzle.main; m.startLifetime = 1.2f; m.startSpeed = 0.25f; m.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.1f); m.maxParticles = 20;
          var sh = fizzle.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 10; sh.radius = 0.02f;
          var col = fizzle.colorOverLifetime; col.enabled = true; col.color = Fade(Color.white, Color.white); }
        var dirtFx = Particles("dirt", mgrGo.transform, pDirt, false);
        { var m = dirtFx.main; m.startLifetime = new ParticleSystem.MinMaxCurve(0.4f, 0.8f); m.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.2f); m.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.1f); m.gravityModifier = 1f; m.maxParticles = 60;
          var sh = dirtFx.shape; sh.shapeType = ParticleSystemShapeType.Hemisphere; sh.radius = 0.1f; }

        // ---- fire sites (a pool: a fire appears wherever tinder is lit) -----------------------------------
        var fires = new List<Campfire>();
        for (int i = 0; i < 6; i++)
        {
            var go = new GameObject("Campfire_" + i); go.transform.SetParent(root, false); go.transform.position = new Vector3(0, -200, 0);
            var vis = new GameObject("vis"); vis.transform.SetParent(go.transform, false);
            // ash bed and charred bits: outside vis, so they stay once the fire is out (Campfire.ShowAsh)
            var bed = new GameObject("ash"); bed.transform.SetParent(go.transform, false);
            var ashGo = Model(bed.transform, mound, new Vector3(0, 0.004f, 0), mAsh); ashGo.name = "ash_bed";
            ashGo.transform.localScale = new Vector3(0.35f, 0.006f, 0.35f); ashGo.transform.localRotation = Quaternion.Euler(0, i * 67f, 0);
            ashGo.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off; ashGo.SetActive(false);
            var bits = new List<Transform>();
            var brnd = new System.Random(40 + i);
            for (int j = 0; j < 6; j++)
            {
                float ba = j * 137.5f * Mathf.Deg2Rad + i, br = 0.12f + 0.28f * (float)brnd.NextDouble();
                var bp = new Vector3(Mathf.Cos(ba) * br, 0.008f + 0.025f * (1f - br / 0.5f), Mathf.Sin(ba) * br);
                var bm = KitMesh("kit_rocks", "rock_" + j);
                var bit = bm != null ? Model(bed.transform, bm, bp, mCharBits) : Part(bed.transform, PrimitiveType.Cube, bp, Vector3.one * 0.045f, mCharBits);
                bit.name = "char_bit_" + j;
                if (bm != null) bit.transform.localScale = Vector3.one * (0.18f + 0.1f * (float)brnd.NextDouble());
                bit.transform.localRotation = Quaternion.Euler((float)brnd.NextDouble() * 40f - 20f, (float)brnd.NextDouble() * 360f, (float)brnd.NextDouble() * 40f - 20f);
                bit.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
                bit.SetActive(false);
                bits.Add(bit.transform);
            }
            var coals = Model(vis.transform, mound, new Vector3(0, 0.018f, 0), mCoals); coals.name = "coals"; coals.transform.localScale = new Vector3(0.6f, 0.02f, 0.6f);
            coals.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            var flameRoot = new GameObject("flameRoot"); flameRoot.transform.SetParent(vis.transform, false); flameRoot.transform.localPosition = new Vector3(0, 0.05f, 0);
            var flame = Particles("flame", flameRoot.transform, pFlame, true);
            { var m = flame.main; m.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.1f); m.startSpeed = new ParticleSystem.MinMaxCurve(0.7f, 1.4f); m.startSize = new ParticleSystem.MinMaxCurve(0.38f, 0.65f);
              m.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.72f, 0.3f), new Color(1f, 0.88f, 0.5f)); m.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.28f); m.maxParticles = 180;
              var sh = flame.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 3; sh.radius = 0.16f;
              var col = flame.colorOverLifetime; col.enabled = true; col.color = Fade(new Color(1f, 0.95f, 0.75f), new Color(1f, 0.5f, 0.12f));
              // tapering upward: wide at the base, a point at the top
              var sol = flame.sizeOverLifetime; sol.enabled = true; sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.8f), new Keyframe(0.25f, 1f), new Keyframe(1, 0.1f)));
              var vel = flame.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.Local; vel.radial = new ParticleSystem.MinMaxCurve(-0.25f); }
            var smoke = Particles("smoke", vis.transform, pSmoke, true);
            smoke.transform.localPosition = new Vector3(0, 0.3f, 0);
            { var m = smoke.main; m.startLifetime = new ParticleSystem.MinMaxCurve(3f, 5f); m.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 0.9f); m.startSize = new ParticleSystem.MinMaxCurve(0.3f, 0.6f); m.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.28f); m.maxParticles = 60;
              var sh = smoke.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 8; sh.radius = 0.15f;
              var col = smoke.colorOverLifetime; col.enabled = true; col.color = Fade(new Color(0.8f, 0.8f, 0.8f), new Color(0.6f, 0.6f, 0.6f));
              var sol = smoke.sizeOverLifetime; sol.enabled = true; sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 0.5f, 1, 2.2f)); }
            // steam: rain on a hot, uncovered fire (Campfire.Rain sets the rate and puffs it with each hiss)
            var steam = Particles("steam", vis.transform, pSteam, true);
            steam.transform.localPosition = new Vector3(0, 0.12f, 0);
            { var m = steam.main; m.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.2f); m.startSpeed = new ParticleSystem.MinMaxCurve(0.3f, 0.7f); m.startSize = new ParticleSystem.MinMaxCurve(0.15f, 0.35f); m.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.28f); m.maxParticles = 40;
              m.startColor = new Color(0.92f, 0.92f, 0.92f, 0.45f);
              var em = steam.emission; em.rateOverTime = 0f;
              var sh = steam.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 15; sh.radius = 0.35f;
              var col = steam.colorOverLifetime; col.enabled = true; col.color = Fade(Color.white, new Color(0.8f, 0.8f, 0.8f));
              var sol = steam.sizeOverLifetime; sol.enabled = true; sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 0.6f, 1, 1.8f)); }
            var lg = new GameObject("glow"); lg.transform.SetParent(vis.transform, false); lg.transform.localPosition = new Vector3(0, 0.45f, 0);
            var light = lg.AddComponent<Light>(); light.type = LightType.Point; light.color = new Color(1f, 0.6f, 0.25f); light.range = 7f; light.intensity = 0f; light.shadows = LightShadows.None;
            vis.SetActive(false);
            var cf = go.AddUdonSharpComponent<Campfire>();
            cf.manager = mgr; cf.index = i; cf.vis = vis; cf.flame = flame; cf.smoke = smoke; cf.flameRoot = flameRoot.transform;
            cf.coalDisc = coals.transform; cf.scorch = null; cf.coalRend = coals.GetComponent<Renderer>(); cf.glow = light;
            cf.ashBed = ashGo.transform; cf.ashRend = ashGo.GetComponent<Renderer>(); cf.debris = bits.ToArray(); cf.steam = steam;
            cf.crackleSmall = Sound3D(vis.transform, "crackle_small", Clip("fire_crackle_small"), true, 12f); cf.crackleSmall.transform.localPosition = new Vector3(0, 0.2f, 0);
            cf.crackleBig = Sound3D(vis.transform, "crackle_big", Clip("fire_crackle_big"), true, 14f); cf.crackleBig.transform.localPosition = new Vector3(0, 0.3f, 0);
            fires.Add(cf);
        }

        // ---- fuel: every forest WoodPiece, then the bought tinder ----------------------------------------
        var fuel = new List<Transform>(); var kind = new List<int>(); var fw = new List<WoodPiece>(); var ft = new List<FireTinder>();
        var fp = new List<VRCPickup>(); var fr = new List<Renderer>(); var fb = new List<Color>(); var wet = new List<float>();
        // the camp woodpile (CampsiteWood: a stack beside the pit, marker "CampWoodpile"; older scenes: under the tarp)
        var pileMark = GameObject.Find("CampWoodpile");
        var pile = pileMark != null ? pileMark.transform.position : G(-4.8f, -5.6f);
        float pileR = pileMark != null ? 1.2f : 3f;
        foreach (var w in Object.FindObjectsOfType<WoodPiece>(true).OrderBy(x => x.transform.parent != null ? x.transform.parent.name : "").ThenBy(x => x.name))
        {
            string n = w.name;
            int k = n.StartsWith("log_round") ? 6 : n.StartsWith("log_half") ? 5 : n.StartsWith("log_quarter") ? 4 : n.StartsWith("stick") ? 3 : n.StartsWith("pinecone") ? 1 : -1;
            if (k < 0) continue;
            bool inPile = (w.transform.position - pile).magnitude < pileR;
            fuel.Add(w.transform); kind.Add(k); fw.Add(w); ft.Add(null);
            fp.Add(w.GetComponent<VRCPickup>()); fr.Add(w.GetComponentInChildren<Renderer>(true)); fb.Add(Color.white);
            wet.Add(k >= 4 ? (inPile ? 0.1f : 0.45f) : 0.4f);   // the camp woodpile starts seasoned and dry; the forest floor is damp
        }
        int woodCount = fuel.Count;

        var kit = new GameObject("Kit").transform; kit.SetParent(root, false);
        var starterMesh = KitMesh("kit_starter", "kit_starter");
        FireTinder Tinder(string name, int k, Vector3 pos, float yaw, Vector3 size, Material m, string label, Mesh model = null, Vector3 look = default)
        {
            var g = Pickup(name, kit, pos, yaw, size, Vector3.zero, 0.1f, label);
            var mesh = model != null ? Model(g.transform, model, Vector3.zero, m) : Part(g.transform, PrimitiveType.Cube, Vector3.zero, look == default ? size : look, m);
            mesh.name = "mesh"; mesh.layer = PickupLayer;
            var t = g.AddUdonSharpComponent<FireTinder>(); t.mesh = mesh;
            UdonSharpEditorUtility.CopyProxyToUdon(t);
            fuel.Add(g.transform); kind.Add(k); fw.Add(null); ft.Add(t); fp.Add(g.GetComponent<VRCPickup>()); fr.Add(mesh.GetComponent<Renderer>()); fb.Add(m.color); wet.Add(0f);
            return t;
        }
        // the kit sits under the tarp next to the woodpile, in rows on the ground
        for (int i = 0; i < 6; i++) Tinder("fire_starter_" + i, 0, G(-3.9f + (i % 3) * 0.2f, -4.9f - (i / 3) * 0.16f, 0.05f), 10, new Vector3(0.14f, 0.04f, 0.09f),
                                           starterMesh != null ? mStarter : red, "Fire starter", starterMesh);

        // kitchen roll: a synced pickup; its sheets are a pool of stowed tinder pickups (registered as fuel from the start)
        var rollGo = Pickup("kitchen_roll", kit, G(-3.5f, -5.6f, 0.01f), 0, new Vector3(0.12f, 0.24f, 0.12f), new Vector3(0, 0.12f, 0), 0.25f, "Kitchen roll (pull the loose end to tear a sheet)");
        var rollPaper = KitMesh("kit_towel_roll", "paper"); var rollCore = KitMesh("kit_towel_roll", "core");
        Transform paperT;
        if (rollPaper != null && rollCore != null)
        {
            paperT = Model(rollGo.transform, rollPaper, Vector3.zero, mPaperRoll, mCardIn).transform;
            Model(rollGo.transform, rollCore, Vector3.zero, mCardIn);
        }
        else
        {
            paperT = new GameObject("paper").transform; paperT.SetParent(rollGo.transform, false);
            Part(paperT, PrimitiveType.Cylinder, new Vector3(0, 0.12f, 0), new Vector3(0.12f, 0.12f, 0.12f), paper);
            Part(rollGo.transform, PrimitiveType.Cylinder, new Vector3(0, 0.12f, 0), new Vector3(0.04f, 0.121f, 0.04f), boxM);
        }
        var endGo = new GameObject("towel_end"); endGo.transform.SetParent(kit, false); endGo.layer = PickupLayer;
        endGo.transform.position = rollGo.transform.position + new Vector3(0.07f, 0.12f, 0);
        { var bc = endGo.AddComponent<BoxCollider>(); bc.size = new Vector3(0.05f, 0.12f, 0.09f);
          var rb = endGo.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false; }
        var endPk = endGo.AddComponent<VRCPickup>(); endPk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.No; endPk.InteractionText = "Pull to tear off a sheet";
        var flap = Part(endGo.transform, PrimitiveType.Cube, new Vector3(0.002f, -0.02f, 0), new Vector3(0.002f, 0.2f, 0.09f), mPaper); flap.name = "flap";
        var heldSheet = Part(endGo.transform, PrimitiveType.Cube, Vector3.zero, new Vector3(0.16f, 0.003f, 0.16f), mPaper); heldSheet.name = "sheet"; heldSheet.SetActive(false);
        var sheets = new List<FireTinder>();
        for (int i = 0; i < 20; i++)
        {
            var t = Tinder("paper_towel_" + i, 2, rollGo.transform.position + Vector3.up * 0.12f, 0, new Vector3(0.16f, 0.012f, 0.16f), mPaper, "Paper towel", null, new Vector3(0.16f, 0.003f, 0.16f));
            t.stowed = true; t.mesh.SetActive(false);
            t.GetComponent<Rigidbody>().isKinematic = true; t.GetComponent<Collider>().enabled = false;
            UdonSharpEditorUtility.CopyProxyToUdon(t);
            sheets.Add(t);
        }
        var roll = rollGo.AddUdonSharpComponent<FireTowelRoll>();
        roll.manager = mgr; roll.sheets = sheets.ToArray(); roll.startSheets = 20; roll.left = 20; roll.paper = paperT;
        roll.outerRadius = 0.06f; roll.coreRadius = 0.019f; roll.height = 0.24f;
        roll.endGrab = endPk; roll.endFlap = flap; roll.endSheet = heldSheet;
        UdonSharpEditorUtility.CopyProxyToUdon(roll);
        var end = endGo.AddUdonSharpComponent<FireTowelEnd>(); end.roll = roll; UdonSharpEditorUtility.CopyProxyToUdon(end);
        mgr.towel = roll;

        // ---- igniters ----------------------------------------------------------------------------------
        var lighterGo = Pickup("lighter", kit, G(-3.9f, -6.1f, 0.06f), 0, new Vector3(0.05f, 0.09f, 0.04f), new Vector3(0, 0.035f, 0), 0.05f, "Lighter");
        var lighterMesh = KitMesh("kit_lighter", "kit_lighter");
        Vector3 lTipAt = new Vector3(0, 0.095f, 0), lFlameAt = new Vector3(0, 0.09f, 0);
        if (lighterMesh != null)
        {
            Model(lighterGo.transform, lighterMesh, Vector3.zero, mLighter, mLighter);
            FitBox(lighterGo, lighterMesh, Vector3.zero, 0.03f);
            lTipAt = new Vector3(0, 0.065f, 0); lFlameAt = new Vector3(0, 0.072f, 0);
        }
        else
        {
            Part(lighterGo.transform, PrimitiveType.Cube, new Vector3(0, 0.03f, 0), new Vector3(0.026f, 0.06f, 0.013f), plastic);
            Part(lighterGo.transform, PrimitiveType.Cube, new Vector3(0, 0.066f, 0), new Vector3(0.026f, 0.012f, 0.013f), steelM);
        }
        var lTip = new GameObject("tip").transform; lTip.SetParent(lighterGo.transform, false); lTip.localPosition = lTipAt;
        var lighter = lighterGo.AddUdonSharpComponent<FireLighter>(); lighter.manager = mgr; lighter.tip = lTip; lighter.flame = SmallFlame(lighterGo.transform, lFlameAt, flameM);
        UdonSharpEditorUtility.CopyProxyToUdon(lighter);

        var boxGo = Pickup("matchbox", kit, G(-3.6f, -6.1f, 0.05f), 0, new Vector3(0.1f, 0.03f, 0.06f), Vector3.zero, 0.05f, "Matchbox");
        var boxMesh = KitMesh("kit_matchbox", "kit_matchbox");
        if (boxMesh != null) { Model(boxGo.transform, boxMesh, Vector3.zero, mCard, mCardIn, mStrip, mWoodLight); FitBox(boxGo, boxMesh, Vector3.zero, 0.03f); }
        else
        {
            Part(boxGo.transform, PrimitiveType.Cube, Vector3.zero, new Vector3(0.1f, 0.03f, 0.06f), boxM);
            Part(boxGo.transform, PrimitiveType.Cube, new Vector3(0, 0, 0.0305f), new Vector3(0.09f, 0.022f, 0.001f), flintM);
            Part(boxGo.transform, PrimitiveType.Cube, new Vector3(0, 0, -0.0305f), new Vector3(0.09f, 0.022f, 0.001f), flintM);
        }
        Mesh stickMesh = KitMesh("kit_match", "stick"), headMesh = KitMesh("kit_match", "head");
        var boxCol = boxGo.GetComponent<BoxCollider>();
        // the matches start inside the box (stowed: hidden, not pickupable); Use on the box drops the next one out
        // (Cor 12-01). Heads wear the box's strike-strip material, like the heads drawn in the box.
        var headMat = boxMesh != null ? mStrip : matchHead;
        var boxMatches = new List<FireMatch>();
        for (int i = 0; i < 10; i++)
        {
            var mg = Pickup("match_" + i, kit, boxGo.transform.position + Vector3.up * 0.01f * i, 0, new Vector3(0.03f, 0.03f, 0.1f), Vector3.zero, 0.01f, "Match");
            var vis = new GameObject("vis"); vis.transform.SetParent(mg.transform, false);
            GameObject head;
            if (stickMesh != null && headMesh != null)
            {
                Model(vis.transform, stickMesh, Vector3.zero, mWoodLight).transform.localRotation = Quaternion.Euler(0, 180, 0);
                head = Model(vis.transform, headMesh, new Vector3(0, 0, 0.036f), headMat);
            }
            else
            {
                Part(vis.transform, PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.006f, 0.04f, 0.006f), matchWood, new Vector3(90, 0, 0));
                head = Part(vis.transform, PrimitiveType.Sphere, new Vector3(0, 0, 0.04f), Vector3.one * 0.012f, headMat);
            }
            head.name = "head";
            var mt = mg.AddUdonSharpComponent<FireMatch>(); mt.manager = mgr; mt.head = head.transform; mt.headRend = head.GetComponent<Renderer>(); mt.box = boxCol;
            mt.vis = vis; mt.stowed = true; vis.SetActive(false);
            mg.GetComponent<Collider>().enabled = false; mg.GetComponent<VRCPickup>().pickupable = false; mg.GetComponent<Rigidbody>().isKinematic = true;
            mt.flame = SmallFlame(mg.transform, new Vector3(0, 0.012f, head.transform.localPosition.z + 0.005f), flameM);
            UdonSharpEditorUtility.CopyProxyToUdon(mt);
            boxMatches.Add(mt);
        }
        var mbox = boxGo.AddUdonSharpComponent<FireMatchbox>(); mbox.manager = mgr; mbox.matches = boxMatches.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(mbox);

        var flintGo = Pickup("flint", kit, G(-3.9f, -6.4f, 0.05f), 20, new Vector3(0.07f, 0.035f, 0.045f), Vector3.zero, 0.15f, "Flint");
        var flintMesh = KitMesh("kit_flint", "kit_flint");
        if (flintMesh != null) { Model(flintGo.transform, flintMesh, Vector3.zero, mFlint); FitBox(flintGo, flintMesh, Vector3.zero, 0.035f); }
        else Part(flintGo.transform, PrimitiveType.Cube, Vector3.zero, new Vector3(0.07f, 0.03f, 0.04f), flintM, new Vector3(0, 0, 8));
        var steelGo = Pickup("steel", kit, G(-3.7f, -6.4f, 0.05f), -15, new Vector3(0.03f, 0.02f, 0.11f), Vector3.zero, 0.1f, "Steel striker");
        var strikerMesh = KitMesh("kit_striker", "kit_striker");
        Vector3 sTipAt = new Vector3(0, 0, 0.045f);
        if (strikerMesh != null) { Model(steelGo.transform, strikerMesh, Vector3.zero, mSteelDark, mWood).transform.localRotation = Quaternion.Euler(0, 180, 0); FitBox(steelGo, strikerMesh, Vector3.zero, 0.03f); sTipAt = new Vector3(0, 0, 0.063f); }
        else Part(steelGo.transform, PrimitiveType.Cube, Vector3.zero, new Vector3(0.02f, 0.008f, 0.1f), steelM);
        var sTip = new GameObject("tip").transform; sTip.SetParent(steelGo.transform, false); sTip.localPosition = sTipAt;
        var steel = steelGo.AddUdonSharpComponent<FireSteel>(); steel.manager = mgr; steel.tip = sTip; steel.flint = flintGo.GetComponent<BoxCollider>();
        UdonSharpEditorUtility.CopyProxyToUdon(steel);

        // ---- bucket, shovel, water, rocks ----------------------------------------------------------------
        var bucketGo = Pickup("bucket", kit, G(-3.2f, -4.9f, 0.05f), 0, new Vector3(0.27f, 0.26f, 0.27f), new Vector3(0, 0.13f, 0), 0.8f, "Bucket");
        var bucketMesh = KitMesh("kit_bucket", "kit_bucket");
        float rim = 0.26f, inner = 0.262f;
        if (bucketMesh != null)
        {
            Model(bucketGo.transform, bucketMesh, Vector3.zero, mBucket);
            var bbc = bucketGo.GetComponent<BoxCollider>(); bbc.size = new Vector3(0.35f, 0.36f, 0.35f); bbc.center = new Vector3(0, 0.18f, 0);
            rim = 0.33f; inner = 0.29f;
        }
        else Part(bucketGo.transform, PrimitiveType.Cylinder, new Vector3(0, 0.13f, 0), new Vector3(0.26f, 0.13f, 0.26f), bucketM);
        var contents = Part(bucketGo.transform, PrimitiveType.Cylinder, new Vector3(0, 0.2f, 0), new Vector3(inner, 0.004f, inner), fill); contents.name = "contents";
        var pour = Particles("pour", bucketGo.transform, pSmoke, true);
        pour.transform.localPosition = new Vector3(0, rim, 0); pour.transform.localRotation = Quaternion.identity;
        { var m = pour.main; m.playOnAwake = false; m.startLifetime = 0.7f; m.startSpeed = 0.3f; m.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.09f); m.gravityModifier = 1.2f; m.startColor = new Color(0.5f, 0.65f, 0.8f, 0.8f); m.maxParticles = 60;
          var em = pour.emission; em.rateOverTime = 40;
          var sh = pour.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.08f; }
        var bucket = bucketGo.AddUdonSharpComponent<FireBucket>(); bucket.manager = mgr; bucket.height = rim; bucket.contents = contents.transform; bucket.contentsRend = contents.GetComponent<Renderer>(); bucket.pourFx = pour;
        UdonSharpEditorUtility.CopyProxyToUdon(bucket);

        var shovelGo = Pickup("shovel", kit, G(-2.8f, -5.4f, 0.06f), 0, new Vector3(0.2f, 0.06f, 1.15f), new Vector3(0, 0, 0.1f), 1.2f, "Shovel");
        var spadeMesh = KitMesh("kit_shovel", "kit_shovel");
        GameObject blade;
        if (spadeMesh != null)
        {
            Model(shovelGo.transform, spadeMesh, Vector3.zero, mSpade).transform.localRotation = Quaternion.Euler(0, 180, 0); FitBox(shovelGo, spadeMesh, Vector3.zero, 0.06f); shovelGo.GetComponent<BoxCollider>().center = new Vector3(0, 0, 0.115f);
            blade = new GameObject("blade"); blade.transform.SetParent(shovelGo.transform, false); blade.transform.localPosition = new Vector3(0, 0, 0.54f);
        }
        else
        {
            Part(shovelGo.transform, PrimitiveType.Cylinder, new Vector3(0, 0, -0.05f), new Vector3(0.035f, 0.45f, 0.035f), wood, new Vector3(90, 0, 0));
            blade = Part(shovelGo.transform, PrimitiveType.Cube, new Vector3(0, 0, 0.54f), new Vector3(0.2f, 0.012f, 0.26f), steelM);
        }
        blade.name = "blade";
        var clump = Part(shovelGo.transform, PrimitiveType.Sphere, new Vector3(0, 0.035f, 0.54f), new Vector3(0.17f, 0.08f, 0.2f), dirtM); clump.name = "dirt"; clump.SetActive(false);
        var shovel = shovelGo.AddUdonSharpComponent<FireShovel>(); shovel.manager = mgr; shovel.bucket = bucket; shovel.blade = blade.transform; shovel.dirt = clump;
        UdonSharpEditorUtility.CopyProxyToUdon(shovel);

        // 1.5 m off the spawn (+6, -11) -> pit sight line, away from the spur trail, so the pit is in view from spawn
        var barrelGo = new GameObject("PH_water_barrel"); barrelGo.transform.SetParent(root, false); barrelGo.transform.position = G(1.2f, -6.7f);
        var barrelMesh = KitMesh("kit_barrel", "kit_barrel");
        if (barrelMesh != null)
        {
            Model(barrelGo.transform, barrelMesh, Vector3.zero, mBarrel);
            var cc = barrelGo.AddComponent<CapsuleCollider>(); cc.center = new Vector3(0, 0.435f, 0); cc.radius = 0.37f; cc.height = 0.87f;
            Part(barrelGo.transform, PrimitiveType.Cylinder, new Vector3(0, 0.79f, 0), new Vector3(0.57f, 0.004f, 0.57f), water);
        }
        else
        {
            Part(barrelGo.transform, PrimitiveType.Cylinder, new Vector3(0, 0.42f, 0), new Vector3(0.62f, 0.42f, 0.62f), barrel, default, true);
            Part(barrelGo.transform, PrimitiveType.Cylinder, new Vector3(0, 0.84f, 0), new Vector3(0.56f, 0.005f, 0.56f), water);
        }
        var src = new GameObject("WaterSource").transform; src.SetParent(barrelGo.transform, false); src.localPosition = new Vector3(0, 0.8f, 0);

        var rocks = new List<Transform>();
        var rnd = new System.Random(7);
        for (int i = 0; i < 8; i++)
        {
            float s = 0.2f + (float)rnd.NextDouble() * 0.06f;
            var rm = KitMesh("kit_rocks", "rock_" + i);
            var rg = Pickup("rock_" + i, kit, G(-2.4f + (i % 4) * 0.38f, -6.2f - (i / 4) * 0.38f, 0.1f), (float)rnd.NextDouble() * 360, new Vector3(s, s * 0.6f, s * 0.8f), Vector3.zero, 4f, "Rock");
            if (rm != null) { Model(rg.transform, rm, Vector3.zero, mStone); FitBox(rg, rm, Vector3.zero, 0.05f); }
            else Part(rg.transform, PrimitiveType.Sphere, Vector3.zero, new Vector3(s * 1.15f, s * 0.7f, s * 0.95f), rockM);
            rocks.Add(rg.transform);
        }

        // ---- tarp shelter over the kit (the woodpile now stands beside the pit, CampsiteWood) -------------------
        var shelter = new GameObject("PH_tarp_shelter").transform; shelter.SetParent(root, false); shelter.position = G(-3.9f, -5.6f);
        foreach (var (x, z) in new[] { (-2f, -1.3f), (2f, -1.3f), (-2f, 1.3f), (2f, 1.3f) })
            Part(shelter, PrimitiveType.Cylinder, new Vector3(x, 1.1f, z), new Vector3(0.06f, 1.1f, 0.06f), mBark, default, true);
        var tarpRoof = Part(shelter, PrimitiveType.Cube, new Vector3(0, 2.22f, 0), new Vector3(4.3f, 0.03f, 2.9f), tarp, new Vector3(0, 0, 4), true);   // keeps the rain off (cover raycasts)
        var tarpMesh = KitMesh("kit_tarp", "kit_tarp");
        if (tarpMesh != null) { tarpRoof.GetComponent<MeshRenderer>().enabled = false; Model(shelter, tarpMesh, new Vector3(0, 2.2f, 0), mTarp); }

        // ---- hand everything to the manager -------------------------------------------------------------
        mgr.fires = fires.ToArray();
        mgr.fuel = fuel.ToArray(); mgr.fuelKind = kind.ToArray(); mgr.fuelWood = fw.ToArray(); mgr.fuelTinder = ft.ToArray();
        mgr.fuelPickup = fp.ToArray(); mgr.fuelRend = fr.ToArray(); mgr.fuelBase = fb.ToArray(); mgr.wetStart = wet.ToArray();
        mgr.rocks = rocks.ToArray(); mgr.waterSources = new[] { src };
        mgr.pitPos = G(0, 0); mgr.rain = 1f; mgr.coverMask = (1 << 0) | (1 << 11) | (1 << 17);   // 17 Walkthrough: the tent's fly roof (players pass through it)
        mgr.sparkFx = sparks; mgr.fizzleFx = fizzle; mgr.dirtFx = dirtFx;
        mgr.demo = System.Environment.GetCommandLineArgs().Contains("-fireDemo");
        UdonSharpEditorUtility.CopyProxyToUdon(mgr);
        TentSetup.Place(mgr);
        foreach (var f in fires) UdonSharpEditorUtility.CopyProxyToUdon(f);
        Debug.Log($"[Campsite] campfire kit: {woodCount} forest pieces + {fuel.Count - woodCount} tinder as fuel, {fires.Count} fire sites, {rocks.Count} rocks, demo {mgr.demo}");
    }
}

// Hooks the kit into the forest thread's VRChat export without editing its scripts: when CampsiteVRC saves the
// export scene (after CampsiteWood.Setup has added the wood), the kit is placed first. A direct call to
// CampfireSetup.Place() right after CampsiteWood.Setup() does the same thing and makes this hook a no-op.
[InitializeOnLoad]
static class CampfireHook
{
    static CampfireHook()
    {
        EditorSceneManager.sceneSaving += (scene, path) =>
        {
            if (!CampsiteAuto.On) return;   // edit in place: saving never rebuilds (Cor 12-03)
            if (!path.Replace('\\', '/').EndsWith("Campsite/TestForestVRC.unity")) return;
            if (GameObject.Find("CampfireKit") != null || GameObject.Find("Woodcutting") == null) return;
            CampfireSetup.Place();
        };
    }
}
