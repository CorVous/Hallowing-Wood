using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;

// Ramen round 2 (Cor 12-03: "make it so that the ramen needs boiling water poured in it to cook it, or else it doesn't
// pour out or anything or look cooked"), applied IN PLACE to the open scene. Idempotent; does not save the scene.
// Run after R9Pantry and R9Cook (R9Cook.Cups now calls Cups here, so re-running R9Cook keeps this).
//   cups   the three cup noodles re-made from the new model: a dry noodle brick (`dryShow`), the poured water
//          (`waterShow`), the ready noodles + broth (`ramenShow`), a steam puff while soaking; they start dry (ramen 2)
//   pot    R9Pantry's "Cooking pot" (kind 0) holds water: a water disc, boiling bubbles, the lake (FireManager) and the
//          fire buckets wired in, its rim height. Its placement is not touched.
public static class R9Ramen
{
    const string Dir = "Assets/Cooking/Models/food/", MatDir = "Assets/Cooking/Materials/";

    public static string Apply()
    {
        var log = new List<string>();
        var scene = EditorSceneManager.GetActiveScene();
        var kitchen = Object.FindObjectsOfType<CookKitchen>(true).OrderBy(k => k.transform.root.name == "CookingKit" ? 0 : 1).FirstOrDefault();
        if (kitchen == null) return "[R9Ramen] no CookKitchen in the open scene: nothing done";
        UdonSharpEditorUtility.CopyUdonToProxy(kitchen);
        Cups(kitchen, log);
        Pot(kitchen, log);
        UdonSharpEditorUtility.CopyProxyToUdon(kitchen);
        EditorUtility.SetDirty(kitchen);
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(scene);
        return "[R9Ramen] " + string.Join("; ", log);
    }

    // ------------------------------------------------------------------------------------------------- helpers
    static Material FadeMat(string name, string tex, Color col, float gloss)
    {
        string path = MatDir + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Campsite/Prop Fade")); AssetDatabase.CreateAsset(m, path); }
        m.shader = Shader.Find("Campsite/Prop Fade");
        m.SetTexture("_MainTex", tex != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(tex) : null);
        m.SetColor("_Color", col); m.SetFloat("_Glossiness", gloss); m.SetFloat("_Metallic", 0f);
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    static Bounds LocalBounds(Transform frame, IEnumerable<Renderer> rs)
    {
        bool any = false; Bounds b = default;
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

    static void Plain(Renderer r, Material m)
    {
        r.sharedMaterials = Enumerable.Repeat(m, r.sharedMaterials.Length).ToArray();
        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        GameObjectUtility.SetStaticEditorFlags(r.gameObject, 0);
    }

    static Material ParticleMat()
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "Cook_steam.mat");   // made by R6Cook
        if (m != null) return m;
        m = new Material(Shader.Find("Legacy Shaders/Particles/Alpha Blended") ?? Shader.Find("Particles/Standard Unlit"));
        m.mainTexture = AssetDatabase.GetBuiltinExtraResource<Texture2D>("Default-Particle.psd");
        AssetDatabase.CreateAsset(m, MatDir + "Cook_steam.mat");
        return m;
    }

    // a soft puff system (unlit, world space): `playing` plays on awake; the vessel starts / stops it
    static ParticleSystem Puffs(Transform parent, string name, Vector3 localPos, Color col, float life, float speed, float size0, float size1, int max, float rate, float radius, bool playing)
    {
        var t = parent.Find(name);
        if (t == null) { t = new GameObject(name).transform; t.SetParent(parent, false); }
        t.localPosition = localPos; t.localRotation = Quaternion.identity;
        var ps = R6Ens.Get<ParticleSystem>(t.gameObject);
        var main = ps.main;
        main.loop = true; main.playOnAwake = playing; main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.7f, life);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.6f, speed); main.startSize = new ParticleSystem.MinMaxCurve(size0, size1);
        main.startColor = col; main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = max;
        main.gravityModifier = -0.02f; main.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.28f);
        var em = ps.emission; em.enabled = true; em.rateOverTime = rate;
        var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Circle; sh.radius = radius; sh.rotation = new Vector3(-90f, 0f, 0f);
        var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.5f, 1f, 1.6f));
        var cl = ps.colorOverLifetime; cl.enabled = true;
        var gr = new Gradient();
        gr.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                   new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0.6f, 0.6f), new GradientAlphaKey(0f, 1f) });
        cl.color = new ParticleSystem.MinMaxGradient(gr);
        var pr = t.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = ParticleMat(); pr.renderMode = ParticleSystemRenderMode.Billboard; pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; pr.receiveShadows = false;
        pr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; pr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        if (!playing) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        return ps;
    }

    // a flat disc, radius 1, facing up (saved once as an asset)
    static Mesh Disc()
    {
        const string path = Dir + "ramen/water_disc.asset";
        var m = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (m != null) return m;
        const int N = 32;
        var v = new Vector3[N + 1]; var n = new Vector3[N + 1]; var uv = new Vector2[N + 1]; var tri = new int[N * 3];
        v[0] = Vector3.zero; uv[0] = new Vector2(0.5f, 0.5f);
        for (int i = 0; i < N; i++) { float a = i * Mathf.PI * 2f / N; v[i + 1] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)); uv[i + 1] = new Vector2(0.5f + 0.5f * Mathf.Cos(a), 0.5f + 0.5f * Mathf.Sin(a)); }
        for (int i = 0; i <= N; i++) n[i] = Vector3.up;
        for (int i = 0; i < N; i++) { tri[i * 3] = 0; tri[i * 3 + 1] = 1 + (i + 1) % N; tri[i * 3 + 2] = 1 + i; }   // clockwise seen from above: faces up in Unity
        m = new Mesh { name = "water_disc", vertices = v, normals = n, uv = uv, triangles = tri };
        m.RecalculateBounds();
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    // ------------------------------------------------------------------------------------------------- cups
    public static void Cups(CookKitchen kitchen, List<string> log)
    {
        var ramenMat = FadeMat("Cook_ramen", Dir + "ramen/ramen_albedo.png", Color.white, 0.55f);
        var waterMat = FadeMat("Cook_water", null, new Color(0.58f, 0.66f, 0.68f), 0.9f);
        var pantryMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Campsite/Generated/ph_pantry.mat");
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(Dir + "pantry/pantry_cupnoodles.fbx");
        if (src == null) { log.Add("no cup noodles model"); return; }
        var made = new List<string>(); var vessels = new List<CookVessel>();
        foreach (var name in new[] { "PH_top_ramen", "PH_cup_noodles_2", "PH_cup_noodles_3" })
        {
            var g = GameObject.Find(name);
            if (g == null) { log.Add("no " + name); continue; }
            foreach (var os in g.GetComponents<VRCObjectSync>()) Object.DestroyImmediate(os);
            foreach (var t in Enumerable.Range(0, g.transform.childCount).Select(k => g.transform.GetChild(k)).ToList()) Object.DestroyImmediate(t.gameObject);
            var cup = (GameObject)Object.Instantiate(src); cup.name = "cup_noodles";
            foreach (var c in cup.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            cup.transform.SetParent(g.transform, false);
            cup.transform.localPosition = Vector3.zero; cup.transform.localRotation = src.transform.localRotation; cup.transform.localScale = src.transform.localScale;
            Renderer P(string n) => cup.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name == n);
            var rCup = P("cup"); var rLid = P("lid_closed"); var rOpen = P("lid_open"); var rNood = P("noodles"); var rBroth = P("broth"); var rDry = P("noodles_dry"); var rWater = P("water");
            if (rCup == null || rLid == null || rOpen == null || rNood == null || rBroth == null || rDry == null || rWater == null) { log.Add(name + ": cup model parts missing (reimport pantry_cupnoodles.fbx)"); continue; }
            var lb = LocalBounds(g.transform, new[] { rCup, rLid });
            cup.transform.localScale *= 0.095f / Mathf.Max(lb.size.y, 1e-4f);
            lb = LocalBounds(g.transform, new[] { rCup, rLid });
            cup.transform.localPosition -= new Vector3(lb.center.x, lb.min.y, lb.center.z);
            lb = LocalBounds(g.transform, new[] { rCup, rLid });
            foreach (var r in new[] { rCup, rLid, rOpen }) { if (pantryMat != null) Plain(r, pantryMat); r.gameObject.layer = g.layer; }
            foreach (var r in new[] { rNood, rBroth, rDry }) { Plain(r, ramenMat); r.gameObject.layer = g.layer; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; }
            Plain(rWater, waterMat); rWater.gameObject.layer = g.layer; rWater.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var ramen = new GameObject("Ramen").transform; ramen.SetParent(cup.transform, false); ramen.gameObject.layer = g.layer;
            rNood.transform.SetParent(ramen, true); rBroth.transform.SetParent(ramen, true);
            // the dry brick shrinks downward while it soaks: its pivot at its bottom
            var dryHold = new GameObject("Dry").transform; dryHold.SetParent(cup.transform, false); dryHold.gameObject.layer = g.layer;
            dryHold.position = rDry.bounds.center - Vector3.up * rDry.bounds.extents.y;
            rDry.transform.SetParent(dryHold, true);
            var brothB = LocalBounds(g.transform, new[] { rBroth }); var cupB = LocalBounds(g.transform, new[] { rCup });
            var bc = g.GetComponent<BoxCollider>(); if (bc != null) { bc.center = lb.center; bc.size = lb.size; }
            var rb = g.GetComponent<Rigidbody>(); if (rb != null) rb.isKinematic = true;
            var pk = g.GetComponent<VRCPickup>(); if (pk != null) { pk.InteractionText = "Cup noodles"; pk.UseText = "Lid"; }
            var v = g.GetComponent<CookVessel>();
            if (v == null) v = g.AddUdonSharpComponent<CookVessel>(); else UdonSharpEditorUtility.CopyUdonToProxy(v);
            float floorY = cupB.min.y + lb.size.y * (0.004f / 0.0955f);
            var steam = Puffs(g.transform, "CupSteam", new Vector3(0f, brothB.max.y + 0.01f, 0f), new Color(1f, 1f, 1f, 0.22f), 1.6f, 0.1f, 0.03f, 0.07f, 16, 6f, Mathf.Min(brothB.extents.x, brothB.extents.z) * 0.6f, false);
            v.kitchen = kitchen; v.kind = 5; v.only = ""; v.slots = new Vector3[0];
            v.surfaceY = floorY;
            v.innerRadius = Mathf.Min(brothB.extents.x, brothB.extents.z) * 0.85f;
            v.ramenShow = ramen.gameObject; v.ramenLift = Mathf.Max(0f, brothB.max.y - floorY - 0.004f);
            v.lidClosed = rLid.gameObject; v.lidOpen = rOpen.gameObject; v.mouthY = cupB.max.y;
            v.dryShow = dryHold.gameObject; v.waterShow = rWater.gameObject; v.cupSteam = steam; v.soakSeconds = 40f;
            v.ramen = 2; v.lidOff = false; v.water = 0; v.holdsWater = false; v.rice = 0; v.riceMound = null; v.sizzle = null; v.steam = null; v.smoke = null; v.vrProximity = 0f;
            rOpen.gameObject.SetActive(false); rLid.gameObject.SetActive(true);
            ramen.gameObject.SetActive(false); rWater.gameObject.SetActive(false); dryHold.gameObject.SetActive(true);
            UdonSharpEditorUtility.GetBackingUdonBehaviour(v).SyncMethod = VRC.SDKBase.Networking.SyncType.Continuous;
            UdonSharpEditorUtility.CopyProxyToUdon(v);
            EditorUtility.SetDirty(g);
            vessels.Add(v);
            made.Add(name);
        }
        var arr = (kitchen.vessels ?? new CookVessel[0]).ToList();
        foreach (var v in vessels) if (!arr.Contains(v)) arr.Add(v);
        kitchen.vessels = arr.ToArray();
        log.Add("cup noodles (start dry): " + string.Join(", ", made) + (pantryMat != null ? "" : " (no pantry material!)") + ", kitchen vessels " + kitchen.vessels.Length);
    }

    // ------------------------------------------------------------------------------------------------- pot
    static void Pot(CookKitchen kitchen, List<string> log)
    {
        var waterMat = FadeMat("Cook_water", null, new Color(0.58f, 0.66f, 0.68f), 0.9f);
        var fm = Object.FindObjectsOfType<FireManager>(true).FirstOrDefault();
        var buckets = Object.FindObjectsOfType<FireBucket>(true);
        int n = 0;
        foreach (var v in (kitchen.vessels ?? new CookVessel[0]).Where(v => v != null && v.kind == 0 && v.name.IndexOf("pot", System.StringComparison.OrdinalIgnoreCase) >= 0))
        {
            UdonSharpEditorUtility.CopyUdonToProxy(v);
            var rs = v.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.transform.parent == v.transform || r.transform == v.transform).Where(r => r.name != "PotWater").ToArray();
            var lb = LocalBounds(v.transform, rs);
            float rim = lb.max.y, wy = v.surfaceY + 0.6f * (rim - v.surfaceY);
            float rad = Mathf.Min(v.innerRadius * 1.1f, Mathf.Min(lb.extents.x, lb.extents.z) * 0.9f);
            var w = v.transform.Find("PotWater");
            if (w == null) { w = new GameObject("PotWater").transform; w.SetParent(v.transform, false); }
            w.gameObject.layer = v.gameObject.layer;
            w.localPosition = new Vector3(lb.center.x, wy, lb.center.z); w.localRotation = Quaternion.identity; w.localScale = new Vector3(rad, 1f, rad);
            R6Ens.Get<MeshFilter>(w.gameObject).sharedMesh = Disc();
            var mr = R6Ens.Get<MeshRenderer>(w.gameObject); Plain(mr, waterMat); mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            w.gameObject.SetActive(false);
            var bub = Puffs(v.transform, "Bubbles", new Vector3(lb.center.x, wy + 0.003f, lb.center.z), new Color(1f, 1f, 1f, 0.55f), 0.35f, 0.05f, 0.008f, 0.018f, 40, 45f, rad * 0.8f, false);
            v.holdsWater = true; v.waterShow = w.gameObject; v.bubbles = bub; v.mouthY = rim; v.boilSeconds = 25f; v.water = 0;
            v.fireManager = fm; v.buckets = buckets;
            UdonSharpEditorUtility.CopyProxyToUdon(v);
            EditorUtility.SetDirty(v);
            n++;
            log.Add("pot " + v.name + ": water at " + (wy * 100f).ToString("F1") + " cm (rim " + (rim * 100f).ToString("F1") + "), r " + (rad * 100f).ToString("F1") + " cm, lake " + (fm != null ? "wired" : "MISSING") + ", buckets " + buckets.Length);
        }
        if (n == 0) log.Add("no cooking pot (kind 0 named *pot*) in the kitchen");
    }
}
