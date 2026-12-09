using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Test only: close-up renders of ground cover on slopes, to compare before/after CampsiteSeat.
// -executeMethod CampsiteSeatShots.Run -> Campsite/renders/seat/old_<n>.png (clumps put back where they sat without
// seating: centre height, upright) and new_<n>.png, side-on to the slope at the 6 worst spots near the trails.
public static class CampsiteSeatShots
{
    // where the clump would sit without CampsiteSeat: centre height, upright (carpets tilted to the 2 m normal)
    static void OldPose(Transform c, System.Func<float, float, float> G)
    {
        var p = c.position; float yaw = c.eulerAngles.y;
        if (c.name.StartsWith("carpet"))
        {
            var nrm = new Vector3(G(p.x - 1, p.z) - G(p.x + 1, p.z), 2f, G(p.x, p.z - 1) - G(p.x, p.z + 1)).normalized;
            c.SetPositionAndRotation(new Vector3(p.x, G(p.x, p.z), p.z), Quaternion.FromToRotation(Vector3.up, nrm) * Quaternion.Euler(0, yaw, 0));
        }
        else c.SetPositionAndRotation(new Vector3(p.x, G(p.x, p.z) - 0.04f, p.z), Quaternion.Euler(0, yaw, 0));
    }

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../renders/seat"));
        Directory.CreateDirectory(dir);
        var t = Terrain.activeTerrain ?? Object.FindObjectOfType<Terrain>();
        float G(float x, float z) => t.SampleHeight(new Vector3(x, 0, z)) + t.transform.position.y;
        var items = new List<Transform>();
        foreach (var rn in new[] { "ForestFloor", "GroundCoverTall", "CarpetPatches" })
        {
            var r = GameObject.Find(rn); if (r == null) continue;
            foreach (Transform c in r.transform) if (c.position.x < 1000 && (c.name.Contains("clump") || c.name.StartsWith("carpet"))) items.Add(c);
        }
        var now = items.ToDictionary(c => c, c => (c.position, c.rotation));
        // worst under the old placement, near the trails, 25 m apart
        var scored = new List<(float f, Transform c)>();
        foreach (var c in items)
        {
            if (CampsiteLayout.TrailDist(c.position.x, c.position.z) > 20) continue;
            var keep = (c.position, c.rotation); OldPose(c, G); scored.Add((CampsiteSeat.Float(c, G), c)); c.SetPositionAndRotation(keep.Item1, keep.Item2);
        }
        var picks = new List<Transform>();
        foreach (var sc in scored.OrderByDescending(x => x.f))
        {
            if (picks.Any(q => (q.position - sc.c.position).magnitude < 25)) continue;
            picks.Add(sc.c); Debug.Log($"[SeatShots] {sc.c.name} at {sc.c.position} old float {sc.f:F2} now {CampsiteSeat.Float(sc.c, G):F2}");
            if (picks.Count == 6) break;
        }
        var cam = new GameObject("SeatCam").AddComponent<Camera>(); cam.farClipPlane = 300; cam.fieldOfView = 50; cam.nearClipPlane = 0.05f;
        var rt = new RenderTexture(1200, 800, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt;
        for (int i = 0; i < picks.Count; i++)
        {
            var c = picks[i]; var p = new Vector2(c.position.x, c.position.z);
            // side-on to the slope, low: a floating downhill edge shows as a gap
            var grad = new Vector2(G(p.x + 1, p.y) - G(p.x - 1, p.y), G(p.x, p.y + 1) - G(p.x, p.y - 1));
            var down = grad.sqrMagnitude > 1e-6f ? -grad.normalized : Vector2.right;
            var side = new Vector2(-down.y, down.x);
            var at = p + side * 7f + down * 1.5f;
            cam.transform.position = new Vector3(at.x, G(at.x, at.y) + 0.8f, at.y);
            var look = p + down * 1.5f;
            cam.transform.LookAt(new Vector3(look.x, G(look.x, look.y) + 0.3f, look.y));
            foreach (var tag in new[] { "old", "new" })
            {
                foreach (var c2 in items) { if (tag == "old") { if ((c2.position - c.position).magnitude < 20) OldPose(c2, G); } else c2.SetPositionAndRotation(now[c2].Item1, now[c2].Item2); }
                cam.Render(); cam.Render();
                RenderTexture.active = rt; var tex = new Texture2D(1200, 800, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 1200, 800), 0, 0); tex.Apply(); RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(dir, tag + "_" + i + ".png"), tex.EncodeToPNG());
            }
        }
        Debug.Log("[SeatShots] " + picks.Count + " shots");
    }
}
