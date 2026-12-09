using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Test only: renders the big tree and a forest view with the baked AO, then with it switched off (vertex colours
// white, ground AO map white), to see what the bake adds.
public static class CampsiteAOCheck
{
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForest.unity");
        QualitySettings.shadowDistance = 90; QualitySettings.shadowCascades = 4;
        string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../renders/aocheck"));
        Directory.CreateDirectory(dir);
        var big = GameObject.Find("BigTree").transform.position;
        var cam = new GameObject("AOCam").AddComponent<Camera>(); cam.farClipPlane = 1200; cam.fieldOfView = 55;
        var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt;
        var views = new (string, Vector3, Vector3)[] {
            ("big_tree", big + new Vector3(-14, 1.25f, -22) * CampsiteBigTree.Scale, big + new Vector3(0, 5, 0) * CampsiteBigTree.Scale),
            ("forest", new Vector3(30, 0, 40), new Vector3(60, 0, 80)) };
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1)
            {
                foreach (var mf in Object.FindObjectsOfType<MeshFilter>())
                {
                    var m = mf.sharedMesh; if (m == null || m.colors.Length == 0) continue;
                    var c = Object.Instantiate(m); var w = new Color[c.vertexCount]; for (int i = 0; i < w.Length; i++) w[i] = Color.white; c.colors = w; mf.sharedMesh = c;
                }
                var t = Object.FindObjectOfType<Terrain>(); t.materialTemplate.SetTexture("_GroundAO", Texture2D.whiteTexture);
            }
            foreach (var (n, p, look) in views)
            {
                var pos = p; pos.y = CampsiteBuild.GroundY(p.x, p.z) + (n == "forest" ? 1.7f : p.y - CampsiteBuild.GroundY(p.x, p.z));
                if (n == "forest") { pos.y = CampsiteBuild.GroundY(p.x, p.z) + 1.7f; }
                cam.transform.position = pos; var tl = look; if (n == "forest") tl.y = CampsiteBuild.GroundY(look.x, look.z) + 1; cam.transform.LookAt(tl);
                cam.Render(); cam.Render();
                RenderTexture.active = rt; var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply(); RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(dir, n + (pass == 0 ? "_ao" : "_noao") + ".png"), tex.EncodeToPNG());
            }
        }
        Debug.Log("[Campsite] aocheck done");
    }

    // Test only: close views of the woodcutting corner and the forest floor in the exported VRChat scene
    public static void RunWood()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        QualitySettings.shadowDistance = 60; QualitySettings.shadowCascades = 4;
        string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../renders/woodcheck"));
        Directory.CreateDirectory(dir);
        var cam = new GameObject("WoodCam").AddComponent<Camera>(); cam.farClipPlane = 800; cam.fieldOfView = 50; cam.nearClipPlane = 0.02f;
        var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt;
        var c = CampsiteLayout.Camp; var axe = GameObject.Find("Axe");
        var pile = GameObject.Find("FirewoodSet_0");
        var stick = GameObject.Find("Sticks and cones").transform;
        Transform cone = null, st = null;
        foreach (Transform t in stick) { if (cone == null && t.name == "pinecone") cone = t; if (st == null && t.name.StartsWith("stick")) st = t; }
        var views = new System.Collections.Generic.List<(string, Vector3, Vector3)>();
        if (pile != null) { var p = pile.transform.GetChild(0).position; views.Add(("woodpile", p + new Vector3(1.6f, 1.2f, -1.8f), p + new Vector3(0.5f, 0, 0.3f))); }
        if (axe != null) { var p = axe.transform.position; views.Add(("axe_stump", p + new Vector3(-1.2f, 1.0f, -1.4f), p)); }
        if (cone != null) { var p = cone.position; views.Add(("cone", p + new Vector3(0.25f, 0.2f, -0.3f), p)); }
        if (st != null) { var p = st.position; views.Add(("stick", p + new Vector3(0.9f, 0.8f, -1.0f), p)); }
        foreach (var (n, pos, look) in views)
        {
            cam.transform.position = pos; cam.transform.LookAt(look);
            cam.Render(); cam.Render();
            RenderTexture.active = rt; var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply(); RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(dir, n + ".png"), tex.EncodeToPNG());
        }
        Debug.Log("[Campsite] woodcheck done " + views.Count);
    }

    // Test only: eye-level and close views of the forest floor ground cover
    public static void RunCover()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForest.unity");
        QualitySettings.shadowDistance = 60; QualitySettings.shadowCascades = 4;
        string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../renders/covercheck"));
        Directory.CreateDirectory(dir);
        var cam = new GameObject("CoverCam").AddComponent<Camera>(); cam.farClipPlane = 900; cam.fieldOfView = 55; cam.nearClipPlane = 0.02f;
        var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt;
        var t = Object.FindObjectOfType<Terrain>();
        Debug.Log($"[Campsite] cover: protos {t.terrainData.detailPrototypes.Length} dist {t.detailObjectDistance} drawInstanced {t.drawInstanced}");
        var spots = new (string, float, float, float, float)[] { ("forest_eye", 30, 40, 1.7f, 0), ("forest_low", 30, 40, 0.6f, 0), ("forest_b", -60, 60, 1.7f, 200), ("riverside", 100, 60, 1.7f, 90) };
        foreach (var (n, x, z, h, yaw) in spots)
        {
            cam.transform.position = new Vector3(x, CampsiteBuild.GroundY(x, z) + h, z);
            cam.transform.rotation = Quaternion.Euler(h < 1 ? 20 : 12, yaw + 35, 0);
            cam.Render(); cam.Render();
            RenderTexture.active = rt; var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply(); RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(dir, n + ".png"), tex.EncodeToPNG());
        }
        Debug.Log("[Campsite] covercheck done");
    }

    // Test only: the picnic table and the Points Board items by the tent
    public static void RunCamp()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForest.unity");
        QualitySettings.shadowDistance = 40; QualitySettings.shadowCascades = 4;
        string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../renders/campcheck"));
        Directory.CreateDirectory(dir);
        var cam = new GameObject("CampCam").AddComponent<Camera>(); cam.farClipPlane = 600; cam.fieldOfView = 60; cam.nearClipPlane = 0.02f;
        var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt;
        var c = CampsiteLayout.Camp; float gy(float dx, float dz) => CampsiteBuild.GroundY(c.x + dx, c.y + dz);
        var views = new (string, Vector3, Vector3)[] {
            ("table", new Vector3(c.x + 5.5f - 1.4f, gy(5.5f, 4.5f) + 1.7f, c.y + 4.5f - 1.6f), new Vector3(c.x + 5.5f, gy(5.5f, 4.5f) + 0.8f, c.y + 4.5f)),
            ("points", new Vector3(c.x - 3.5f, gy(-3.5f, 2.5f) + 1.9f, c.y + 2.5f), new Vector3(c.x - 3f, gy(-3f, 7f) + 0.4f, c.y + 7f)) };
        foreach (var (n, pos, look) in views)
        {
            cam.transform.position = pos; cam.transform.LookAt(look);
            cam.Render(); cam.Render();
            RenderTexture.active = rt; var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply(); RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(dir, n + ".png"), tex.EncodeToPNG());
        }
        Debug.Log("[Campsite] campcheck done");
    }

    // Test only: the VRChat tour viewpoints rendered in the editor, to compare with the client
    public static void RunTour()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForest.unity");
        QualitySettings.shadowDistance = 60; QualitySettings.shadowCascades = 4;
        string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../renders/tourcheck"));
        Directory.CreateDirectory(dir);
        var cam = new GameObject("TourCam").AddComponent<Camera>(); cam.farClipPlane = 1200; cam.fieldOfView = 60; cam.nearClipPlane = 0.05f;
        var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt;
        foreach (var s in CampsiteBuild.TourShots())
        {
            if (s.name != "big_tree" && s.name != "crossing" && s.name != "bridge_2" && s.name != "fog_edge") continue;
            var f = s.target - s.pos; f.y = 0;
            cam.transform.position = s.pos; cam.transform.rotation = Quaternion.LookRotation(f);
            cam.Render(); cam.Render();
            RenderTexture.active = rt; var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply(); RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(dir, s.name + ".png"), tex.EncodeToPNG());
        }
        Debug.Log("[Campsite] tourcheck done");
    }
}
