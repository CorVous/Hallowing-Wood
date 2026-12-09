using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using VRC.Udon;

// 12-07 (Cor: "make post processing its own toggle, then have a Balanced, performance and ... mode"): the per-player
// graphics board (CampGraphics) beside the volume board. Idempotent: the board's face is rebuilt, its pose kept.
public static class R10Graphics
{
    const float BoardW = 1.0f, BoardH = 0.56f, CY = 1.3f;
    static readonly string[] Modes = { "Full", "Balanced", "Performance" };

    // 12-07: the ambient occlusion on its own global volume (one step higher), so Balanced can drop it and keep bloom and
    // the grading. The main profile becomes campsite_post_noao (its AO disabled), the AO-only profile campsite_post_ao.
    static GameObject SplitAO()
    {
        var vol = Object.FindObjectsOfType<UnityEngine.Rendering.PostProcessing.PostProcessVolume>(true).FirstOrDefault(v => v.isGlobal && v.gameObject.name != "AOVolume");
        if (vol == null || vol.sharedProfile == null) return null;
        var existing = Object.FindObjectsOfType<UnityEngine.Rendering.PostProcessing.PostProcessVolume>(true).FirstOrDefault(v => v.gameObject.name == "AOVolume");
        if (existing != null) return existing.gameObject;
        const string noaoPath = "Assets/Campsite/Generated/campsite_post_noao.asset", aoPath = "Assets/Campsite/Generated/campsite_post_ao.asset";
        var src = vol.sharedProfile;
        if (!src.HasSettings<UnityEngine.Rendering.PostProcessing.AmbientOcclusion>()) return null;
        AssetDatabase.DeleteAsset(noaoPath); AssetDatabase.DeleteAsset(aoPath);
        var baseP = ScriptableObject.CreateInstance<UnityEngine.Rendering.PostProcessing.PostProcessProfile>();
        var aoP = ScriptableObject.CreateInstance<UnityEngine.Rendering.PostProcessing.PostProcessProfile>();
        AssetDatabase.CreateAsset(baseP, noaoPath); AssetDatabase.CreateAsset(aoP, aoPath);
        foreach (var st in src.settings)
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
        vol.sharedProfile = baseP; EditorUtility.SetDirty(vol);
        var go = new GameObject("AOVolume"); go.layer = vol.gameObject.layer;
        go.transform.SetParent(vol.transform.parent, false);
        if (go.transform.parent == null) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, vol.gameObject.scene);
        var v2 = go.AddComponent<UnityEngine.Rendering.PostProcessing.PostProcessVolume>();
        v2.isGlobal = true; v2.priority = vol.priority + 1; v2.weight = 1f; v2.sharedProfile = aoP;
        return go;
    }

    public static string Apply()
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        var kit = scene.GetRootGameObjects().FirstOrDefault(r => r.name == "VolumeKit");
        if (kit == null) return "no VolumeKit";
        var vb = kit.transform.Find("VolumeBoard");
        if (vb == null) return "no VolumeKit/VolumeBoard";

        var gT = kit.transform.Find("CampGraphics");
        if (gT == null) { gT = new GameObject("CampGraphics").transform; gT.SetParent(kit.transform, false); }
        var g = gT.GetComponent<CampGraphics>() ?? gT.gameObject.AddUdonSharpComponent<CampGraphics>();

        var allUbs = Object.FindObjectsOfType<UdonBehaviour>(true);
        GameObject[] ByProgram(params string[] names) => allUbs.Where(u => u.programSource != null && names.Contains(u.programSource.name)).Select(u => u.gameObject).Distinct().ToArray();
        g.aoVolume = new[] { SplitAO() }.Where(x => x != null).ToArray();
        g.post = Object.FindObjectsOfType<UnityEngine.Rendering.PostProcessing.PostProcessVolume>(true).Where(v => v.isGlobal && v.gameObject.name != "AOVolume").Select(v => v.gameObject).Distinct().ToArray();
        g.sun = Object.FindObjectsOfType<Light>(true).FirstOrDefault(l => l.type == LightType.Directional && l.name == "Sun") ?? Object.FindObjectsOfType<Light>(true).FirstOrDefault(l => l.type == LightType.Directional);
        g.rain = ByProgram("RainParticleManager").Concat(Object.FindObjectsOfType<Transform>(true).Where(t => t.name == "Rain" && t.GetComponentInParent<VRC.SDK3.Components.VRCPickup>() == null).Select(t => t.gameObject)).Distinct().ToArray();
        g.fog = ByProgram("VolumetricFogManager");
        var fm = allUbs.FirstOrDefault(u => u.programSource != null && u.programSource.name == "VolumetricFogManager");
        g.fogManager = fm != null ? (UdonSharpBehaviour)UdonSharpEditorUtility.GetProxyBehaviour(fm) : null;
        g.lights = Object.FindObjectOfType<CampLights>(true);

        // the board: beside the volume board, on the side away from the credits board
        var root = kit.transform.Find("GraphicsBoard");
        if (root == null)
        {
            root = new GameObject("GraphicsBoard").transform; root.SetParent(kit.transform, false);
            var credits = Object.FindObjectsOfType<Transform>(true).FirstOrDefault(t => t.name == CampCreditsBoard.Name);
            float side = credits != null && Vector3.Dot(vb.position - credits.position, vb.right) < 0 ? -1f : 1f;
            var p = vb.position + vb.right * side * 1.25f;
            var terr = Terrain.activeTerrain;
            if (terr != null) p.y = terr.SampleHeight(p) + terr.transform.position.y;
            root.SetPositionAndRotation(p, vb.rotation);
        }
        else
        {
            foreach (Transform c in root.Cast<Transform>().ToList()) Object.DestroyImmediate(c.gameObject);
            foreach (var c in root.GetComponents<Component>()) if (!(c is Transform)) Object.DestroyImmediate(c);
        }
        var wood = AssetDatabase.LoadAssetAtPath<Material>("Assets/Road/Generated/road_wood.mat");
        void Part(string n, Vector3 pos, Vector3 size)
        {
            var c = GameObject.CreatePrimitive(PrimitiveType.Cube); c.name = n; Object.DestroyImmediate(c.GetComponent<Collider>());
            c.transform.SetParent(root, false); c.transform.localPosition = pos; c.transform.localScale = size;
            if (wood != null) c.GetComponent<Renderer>().sharedMaterial = wood;
        }
        float top = CY + BoardH / 2;
        Part("post_l", new Vector3(-BoardW / 2 - 0.07f, (top + 0.1f) / 2, 0.03f), new Vector3(0.09f, top + 0.1f, 0.09f));
        Part("post_r", new Vector3(BoardW / 2 + 0.07f, (top + 0.1f) / 2, 0.03f), new Vector3(0.09f, top + 0.1f, 0.09f));
        Part("board", new Vector3(0, CY, 0), new Vector3(BoardW + 0.1f, BoardH + 0.08f, 0.04f));
        Part("roof", new Vector3(0, top + 0.08f, -0.01f), new Vector3(BoardW + 0.3f, 0.04f, 0.18f));
        var col = root.gameObject.AddComponent<BoxCollider>(); col.center = new Vector3(0, (top + 0.1f) / 2, 0.025f); col.size = new Vector3(BoardW + 0.3f, top + 0.1f, 0.07f);

        float W = BoardW * 1000, H = BoardH * 1000;
        var ui = CampUI.Canvas(root, "UI", W, H, true);
        ui.localPosition = new Vector3(0, CY, -0.0225f);
        var cvs = ui.transform;
        CampUI.Rounded(cvs, "bg", 0, 0, W, H, CampUI.Bg, 40);
        CampUI.Label(cvs, "title", 40, 26, 600, 72, "Graphics", 52, CampUI.Ink, true);

        var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(g);
        (Image, Text) Pill(Transform parent, string name, float x, float y, float w, float h, string text, string ev)
        {
            var pill = CampUI.Rounded(parent, name, x, y, w, h, CampUI.PillOff, h / 2, true);
            var b = pill.gameObject.AddComponent<Button>();
            b.targetGraphic = pill; b.transition = Selectable.Transition.ColorTint;
            var mc = b.colors; mc.normalColor = Color.white; mc.highlightedColor = new Color(1.25f, 1.25f, 1.25f); mc.pressedColor = new Color(0.8f, 0.8f, 0.8f);
            mc.selectedColor = Color.white; mc.disabledColor = Color.white; mc.colorMultiplier = 1.3f; mc.fadeDuration = 0.08f; b.colors = mc;
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            var t = CampUI.Label(pill.transform, "text", 0, 0, w, h, text, 24, CampUI.Ink, true, TextAnchor.MiddleCenter);
            UnityEventTools.AddStringPersistentListener(b.onClick, ub.SendCustomEvent, ev);
            return (pill, t);
        }
        const float cardX = 24, rowH = 118;
        float cardW = W - cardX * 2;
        var r1 = CampUI.Rounded(cvs, "Row_Mode", cardX, 116, cardW, rowH, CampUI.Card, 20).transform;
        CampUI.Label(r1, "name", 28, 0, 170, rowH, "Mode", 30, CampUI.Ink, true);
        var pills = new Image[3]; var texts = new Text[3];
        const float pw = 220, ph = 60, px0 = 190, pgap = 14;
        for (int i = 0; i < 3; i++) { var (im, tx) = Pill(r1, "mode_" + Modes[i], px0 + i * (pw + pgap), (rowH - ph) / 2, pw, ph, Modes[i], "_" + Modes[i]); pills[i] = im; texts[i] = tx; }
        var r2 = CampUI.Rounded(cvs, "Row_Post", cardX, 116 + rowH + 12, cardW, rowH, CampUI.Card, 20).transform;
        CampUI.Label(r2, "name", 28, 0, 400, rowH, "Post-processing", 30, CampUI.Ink, true);
        var (pp, pt) = Pill(r2, "post", cardW - 24 - 160, (rowH - ph) / 2, 160, ph, "On", "_Post");
        foreach (var rr in root.GetComponentsInChildren<Renderer>(true)) rr.shadowCastingMode = ShadowCastingMode.Off;

        g.modePills = pills; g.modeTexts = texts; g.postPill = pp; g.postText = pt;
        g.onColor = CampUI.Go; g.offColor = CampUI.PillOff; g.onInk = CampUI.OnGo; g.offInk = CampUI.Ink;
        // 12-07: cut-offs inside the fog (about 3% shows through there): Balanced plants 80 m, trees 110 m (fog 1.5x);
        // Performance plants 60 m, trees 150 m under Unity fog 0.06
        g.balancedFoliage = 80f; g.performanceFoliage = 60f; g.balancedTrees = 110f; g.performanceTrees = 150f; g.performanceFogDensity = 0.06f; g.balancedFog = 1.5f;
        UdonSharpEditorUtility.CopyProxyToUdon(g); EditorUtility.SetDirty(g);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
        return $"graphics board at {root.position:F2}: post volumes {g.post.Length}, AO volume {g.aoVolume.Length}, sun {(g.sun != null ? g.sun.name : "none")}, rain objects {g.rain.Length}, fog {g.fog.Length}";
    }
}
