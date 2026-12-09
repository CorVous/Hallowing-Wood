using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Test only: renders the tour viewpoints as color and as the camera depth texture, to see what is missing from the
// depth texture (the RED_SIM fog ends its rays there). -executeMethod CampsiteDepthCheck.Run -> renders/depthcheck
public static class CampsiteDepthCheck
{
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Campsite/TestForestVRC.unity");
        string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../renders/depthcheck"));
        Directory.CreateDirectory(dir);
        var cam = new GameObject("DepthCam").AddComponent<Camera>(); cam.farClipPlane = 260; cam.fieldOfView = 60; cam.nearClipPlane = 0.05f;
        cam.depthTextureMode = DepthTextureMode.Depth;
        var rt = new RenderTexture(960, 540, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        cam.targetTexture = rt;
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad); Object.DestroyImmediate(quad.GetComponent<Collider>());
        quad.GetComponent<MeshRenderer>().sharedMaterial = new Material(AssetDatabase.LoadAssetAtPath<Shader>("Assets/Editor/DepthCheck/DepthView.shader"));
        quad.transform.SetParent(cam.transform, false); quad.transform.localPosition = new Vector3(0, 0, 0.5f); quad.transform.localScale = new Vector3(2, 2, 1);
        foreach (var s in CampsiteBuild.TourShots().Where(s => s.name == "crossing" || s.name == "camp" || s.name == "lake_shore"))
        {
            var f = s.target - s.pos; f.y = 0;
            cam.transform.position = s.pos; cam.transform.rotation = Quaternion.LookRotation(f);
            foreach (var view in new[] { "color", "depth" })
            {
                quad.SetActive(view == "depth");
                cam.Render(); cam.Render();
                RenderTexture.active = rt; var tex = new Texture2D(960, 540, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0); tex.Apply(); RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(dir, s.name + "_" + view + ".png"), tex.EncodeToPNG());
            }
        }
        Debug.Log("[Campsite] depthcheck done");
    }
}
