using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Test only (never in the upload scene): the lake fog flicker A/B (12-11). Walks the local player along the lake shore
// (teleported every frame along `path`, looking at `look`) three times and logs the fog densities at 10 Hz as
// "[FogProbe] ..." lines, so a window recording can be matched to them:
//   run 0 "old": the edge fog's old behaviour (wrapper.ease ~0: a new density every 0.2 s poll, CampLights not wired,
//                so its day / night fade and the edge fog overwrite each other); a night fade starts mid-walk
//   run 1 "new": ease 0.35 s, CampLights wired (_Refog); a day fade starts mid-walk
//   run 2 "perf": Performance mode (Unity exponential fog driven by the wrapper), then camp and the wrap edge
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class FogProbe : UdonSharpBehaviour
{
    public Vector3[] path;
    public Vector3 look;
    public float speed = 3f, startDelay = 25f;
    public CampsiteWrapper wrapper;
    public CampLights lights;
    public CampGraphics gfx;
    public VRC.Udon.UdonBehaviour fog;
    public Vector3 campSpot, edgeSpot;

    int run = -1, seg;
    float along, segLen, nextLog;
    bool walking, faded;

    void Start() { SendCustomEventDelayedSeconds(nameof(_Next), startDelay); }

    public void _Next()
    {
        run++;
        if (run == 0) { wrapper.ease = 0.0001f; lights.wrapper = null; }
        if (run == 1) { wrapper.ease = 0.35f; lights.wrapper = wrapper; }
        if (run == 2) gfx.SendCustomEvent("_Performance");
        if (run == 3) { Teleport(campSpot, Vector3.forward); Debug.Log("[FogProbe] spot camp t=" + Time.time.ToString("F2")); SendCustomEventDelayedSeconds(nameof(_Next), 6f); return; }
        if (run == 4) { Teleport(edgeSpot, Vector3.right); Debug.Log("[FogProbe] spot edge t=" + Time.time.ToString("F2")); SendCustomEventDelayedSeconds(nameof(_Next), 6f); return; }
        if (run == 5) { Debug.Log("[FogProbe] done t=" + Time.time.ToString("F2")); return; }
        seg = 0; along = 0f; faded = false; walking = true;
        segLen = Vector3.Distance(path[0], path[1]);
        Debug.Log("[FogProbe] run " + run + " start t=" + Time.time.ToString("F2"));
    }

    void Teleport(Vector3 p, Vector3 f)
    {
        f.y = 0f;
        Networking.LocalPlayer.TeleportTo(p, Quaternion.LookRotation(f.normalized), VRC_SceneDescriptor.SpawnOrientation.AlignPlayerWithSpawnPoint, true);
    }

    void Update()
    {
        if (Time.time >= nextLog && run >= 0)
        {
            nextLog = Time.time + 0.1f;
            Vector3 p = Networking.LocalPlayer.GetPosition();
            object b = fog.GetProgramVariable("BottomDensity"), t = fog.GetProgramVariable("TopDensity");
            Debug.Log("[FogProbe] d t=" + Time.time.ToString("F2") + " run=" + run + " x=" + p.x.ToString("F1") + " y=" + p.y.ToString("F1") + " z=" + p.z.ToString("F1")
                + " bot=" + (b != null ? ((float)b).ToString("F5") : "-") + " top=" + (t != null ? ((float)t).ToString("F5") : "-")
                + " unity=" + (RenderSettings.fog ? RenderSettings.fogDensity.ToString("F5") : "off"));
        }
        if (!walking) return;
        along += speed * Time.deltaTime;
        while (along > segLen)
        {
            along -= segLen; seg++;
            if (seg >= path.Length - 1) { walking = false; Debug.Log("[FogProbe] run " + run + " end t=" + Time.time.ToString("F2")); SendCustomEventDelayedSeconds(nameof(_Next), 3f); return; }
            segLen = Vector3.Distance(path[seg], path[seg + 1]);
        }
        Vector3 at = Vector3.Lerp(path[seg], path[seg + 1], along / Mathf.Max(segLen, 0.001f));
        if (!faded && seg >= (path.Length - 1) / 2 && run < 2)
        {
            faded = true;
            lights.SendCustomEvent(run == 0 ? "_Night" : "_Day");
            Debug.Log("[FogProbe] fade " + (run == 0 ? "night" : "day") + " t=" + Time.time.ToString("F2"));
        }
        Teleport(at, look - at);
    }
}
