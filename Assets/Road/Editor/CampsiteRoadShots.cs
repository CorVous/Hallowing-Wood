using System.Collections.Generic;
using System.Linq;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Test only: editor renders of the road network (eye-height views along the drive in, plus an aerial)
// into Campsite/renders/road. Run: Unity -batchmode -executeMethod CampsiteRoadShots.Run [-vrcScene]
public static class CampsiteRoadShots
{
    public static void Run()
    {
        bool vrc = System.Environment.GetCommandLineArgs().Contains("-vrcScene");
        EditorSceneManager.OpenScene(vrc ? "Assets/Campsite/TestForestVRC.unity" : "Assets/Campsite/TestForest.unity");
        string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../renders/road"));
        Directory.CreateDirectory(dir);
        var cam = new GameObject("RoadCam").AddComponent<Camera>(); cam.farClipPlane = 900; cam.fieldOfView = 60; cam.nearClipPlane = 0.05f;
        var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt;
        float G(Vector2 p) => CampsiteBuild.GroundY(p.x, p.y);
        Vector3 Eye(Vector2 p, float h = 1.6f) => new Vector3(p.x, G(p) + h, p.y);
        var camp = CampsiteRoads.Camp; var park = CampsiteRoads.Park;
        Vector2 CampAt(float s) => CampsiteRoads.At(camp, s);
        var views = new List<(string, Vector3, Vector3, float)>();
        // park road, looking at the campground turn-off
        var j = CampAt(0);
        views.Add(("01_park_road_turnoff", Eye(j + new Vector2(35, -4), 1.5f), Eye(j + new Vector2(0, 6), 1f), 60));
        views.Add(("02_entrance_from_junction", Eye(CampAt(6) + new Vector2(1.5f, 0), 1.5f), Eye(CampAt(40), 1f), 60));
        views.Add(("03_registration", Eye(CampAt(28) + new Vector2(1.5f, 0)), Eye(CampAt(55), 0.5f), 60));
        views.Add(("04_loop_stub", Eye(CampAt(80) + new Vector2(1, 0)), Eye(CampsiteRoads.LoopA.line.pts[0], 0.5f), 60));
        var loop = CampsiteRoads.LoopA;
        views.Add(("05_loop_a_drive", Eye(CampsiteRoads.At(loop, 20)), Eye(CampsiteRoads.At(loop, 45), 0.5f), 60));
        views.Add(("06_loop_a_far_side", Eye(CampsiteRoads.At(loop, 110)), Eye(CampsiteRoads.At(loop, 135), 0.5f), 60));
        float cross = 0; { float bd = 1e9f; for (int i = 0; i < camp.line.pts.Count; i++) { var p = camp.line.pts[i]; float d = CampsiteLayout.Trail.Dist(p.x, p.y); if (d < bd) { bd = d; cross = camp.s[i]; } } }
        views.Add(("07_trail_crossing", Eye(CampAt(cross - 22) + new Vector2(1, 0)), Eye(CampAt(cross + 5), 0.3f), 60));
        views.Add(("08_turnaround", Eye(CampAt(camp.Length - 30)), Eye(CampsiteRoads.Turnaround, 0.5f), 60));
        views.Add(("09_camp_to_parking", Eye(CampsiteLayout.Camp + new Vector2(-3, -9)), Eye(CampsiteRoads.Turnaround, 0.5f), 60));
        views.Add(("10_aerial_loop", new Vector3(-150, G(new Vector2(-150, -230)) + 90, -250), new Vector3(-170, G(new Vector2(-170, -150)), -150), 55));
        views.Add(("11_aerial_road", new Vector3(-60, G(new Vector2(-60, -170)) + 120, -200), new Vector3(-125, G(new Vector2(-125, -110)), -110), 60));
        // close views of the furniture
        Vector2 Rt(float a) => CampsiteRoads.Right(CampsiteRoads.Dir(camp, CampsiteRoads.IndexAt(camp, a)));
        float ka = CampsiteRoads.KioskAlong;
        var kiosk = CampAt(ka) + Rt(ka) * (camp.half + 4.6f);
        views.Add(("12_kiosk", Eye(CampAt(ka - 9) + Rt(ka - 9) * (camp.half + 1.2f)), Eye(kiosk, 1.2f), 55));
        var s3 = CampsiteRoads.Sites[2];
        views.Add(("13_site", Eye(s3.roadPt - s3.travel * 6), Eye(s3.centre, 0.3f), 60));
        views.Add(("14_site_close", Eye(s3.centre + (s3.centre - s3.roadPt).normalized * -1 + new Vector2(s3.travel.x, s3.travel.y) * 7), Eye(s3.centre, 0.4f), 60));
        views.Add(("15_toilet", Eye(CampsiteRoads.ToiletA + (CampsiteRoads.Stub.line.pts[1] - CampsiteRoads.ToiletA).normalized * 9), Eye(CampsiteRoads.ToiletA, 1.2f), 60));
        views.Add(("16_entrance_sign", Eye(j + new Vector2(-14, -9), 1.6f), Eye(CampAt(12) + Rt(12) * 7, 1.2f), 60));
        views.Add(("17_loop_sign_oneway", Eye(CampsiteRoads.Stub.line.pts[0] + new Vector2(2, -1)), Eye(CampsiteRoads.LoopA.line.pts[0], 1.2f), 60));
        foreach (var (n, obj, back) in new[] { ("18_entrance_sign_front", "Sign_entrance", 9f), ("19_site_post", "Sign_site_A3", 4f), ("20_trailx_sign", "Sign_trailx", 9f), ("21_host_sign", "Sign_host", 7f), ("22_stop_sign", "Sign_stop", 7f) })
        {
            var g = GameObject.Find(obj); if (g == null) continue;
            var t = g.transform; var standAt = t.position - t.forward * back + t.right * 1.5f;
            views.Add((n, new Vector3(standAt.x, CampsiteBuild.GroundY(standAt.x, standAt.z) + 1.6f, standAt.z), t.position + Vector3.up * 1.4f, 55));
        }
        var bus = GameObject.Find("ShuttleBus");
        if (bus != null)
        {
            var bt = bus.transform; var b0 = bt.position;
            foreach (var (n, off) in new[] { ("23_bus_front", bt.forward * 8 + bt.right * 3.2f), ("24_bus_side", bt.right * 9 + bt.forward * 3), ("25_bus_from_turnoff", bt.forward * 32 - bt.right * 6), ("26_bus_door_side", bt.forward * 9 + bt.right * 5.5f) })
            {
                var sp = b0 + off; views.Add((n, new Vector3(sp.x, CampsiteBuild.GroundY(sp.x, sp.z) + 1.6f, sp.z), b0 + Vector3.up * 1.4f, 60));
            }
        }
        foreach (var p in Object.FindObjectsOfType<ReflectionProbe>()) if (p.mode == UnityEngine.Rendering.ReflectionProbeMode.Realtime) p.RenderProbe();
        foreach (var (n, pos, look, fov) in views)
        {
            cam.fieldOfView = fov; cam.transform.position = pos; cam.transform.LookAt(look);
            cam.Render(); cam.Render();
            RenderTexture.active = rt; var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply(); RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(dir, n + ".png"), tex.EncodeToPNG());
        }
        // network numbers for the plan picture
        var sb = new System.Text.StringBuilder();
        foreach (var s in CampsiteRoads.Sites) sb.AppendLine($"site {s.name} {s.centre.x:F1} {s.centre.y:F1} {s.padA.x:F1} {s.padA.y:F1} {s.padB.x:F1} {s.padB.y:F1}");
        sb.AppendLine($"cross {cross:F1}");
        File.WriteAllText(Path.Combine(dir, "network.txt"), sb.ToString());
        Debug.Log("[Road] shots done " + views.Count);
    }
}
