using System.IO;
using UnityEditor;
using UnityEngine;

// Test only: stills of each placed building in the open scene (front along its +Z, a three-quarter view, above)
// into Campsite/renders/buildings.
public static class CampBuildingsShots
{
    [MenuItem("Campsite/Buildings/Shots (open scene)")]
    public static string Run()
    {
        var kit = GameObject.Find("BuildingsKit"); if (!kit) return "no BuildingsKit";
        string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../renders/buildings")); Directory.CreateDirectory(dir);
        var cam = new GameObject("BldCam").AddComponent<Camera>(); cam.farClipPlane = 600; cam.nearClipPlane = 0.05f;
        var rt = new RenderTexture(1200, 800, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt; int n = 0;
        foreach (Transform b in kit.transform)
        {
            var bounds = new Bounds(b.position, Vector3.zero); foreach (var r in b.GetComponentsInChildren<Renderer>()) bounds.Encapsulate(r.bounds);
            float s = Mathf.Max(bounds.size.x, bounds.size.z, bounds.size.y);
            var c = bounds.center;
            // trunks in the way: pick, for each wanted direction, the clearest of its neighbours
            var forest = GameObject.Find("Forest");
            var trunks = new System.Collections.Generic.List<Vector2>();
            if (forest) foreach (Transform t in forest.transform) if ((new Vector2(t.position.x - b.position.x, t.position.z - b.position.z)).sqrMagnitude < 60 * 60) trunks.Add(new Vector2(t.position.x, t.position.z));
            Vector3 Best(Vector3 dir, float dist, float up)
            {
                Vector3 best = b.position + dir * dist; float bs = -1;
                for (int k = -6; k <= 6; k++)
                {
                    var d2 = Quaternion.Euler(0, k * 12, 0) * dir; var p = b.position + d2 * dist;
                    var a = new Vector2(p.x, p.z); var e = new Vector2(c.x, c.z); float clear = 99;
                    foreach (var t in trunks)
                    {
                        var ab = e - a; float u = Mathf.Clamp01(Vector2.Dot(t - a, ab) / ab.sqrMagnitude); var q = a + ab * u;
                        if (u > 0.85f) continue;   // trunks right by the building are its neighbours, not blockers
                        clear = Mathf.Min(clear, (t - q).magnitude);
                    }
                    float sc = Mathf.Min(clear, 3f) - Mathf.Abs(k) * 0.05f;
                    if (sc > bs) { bs = sc; best = p; }
                }
                return best + Vector3.up * up;
            }
            var views = new (string, Vector3)[] {
                ("front", Best(b.forward, s * 1.5f + 3f, 1.0f)),
                ("quarter", Best((b.forward + b.right).normalized, s * 1.6f + 3, 2.0f)),
                ("back", Best(-b.forward, s * 1.5f + 3f, 1.0f)),
                ("side", Best(-b.right, s * 1.5f + 3f, 1.0f)) };
            foreach (var (vn, p0) in views)
            {
                var p = p0; p.y = Mathf.Max(p.y, CampsiteBuild.GroundY(p.x, p.z) + 1.6f);
                cam.fieldOfView = 55; cam.transform.position = p; cam.transform.LookAt(c);
                cam.Render(); cam.Render();
                RenderTexture.active = rt; var tex = new Texture2D(1200, 800, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 1200, 800), 0, 0); tex.Apply(); RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(dir, b.name + "_" + vn + ".png"), tex.EncodeToPNG()); Object.DestroyImmediate(tex); n++;
            }
        }
        Object.DestroyImmediate(cam.gameObject); rt.Release();
        return "shots " + n + " -> " + dir;
    }
}
