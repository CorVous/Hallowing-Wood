using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Test only (never in the upload scene): the sky seam hunt (12-11). Stands the local player at each `spots` entry and
// turns them through 8 headings, `hold` seconds each, logging "[SkyProbe] <spot> <heading> t=..." so a window
// recording can be matched to it. The desktop pitch is set by the test's mouse input, not here.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class SkyProbe : UdonSharpBehaviour
{
    public Vector3[] spots;
    public string[] names;
    public float hold = 1.5f, startDelay = 25f;
    public UdonSharpBehaviour gfx;
    int spot, heading = -1, pass;

    void Start() { SendCustomEventDelayedSeconds(nameof(_Step), startDelay); }

    public void _Step()
    {
        heading++;
        if (heading >= 8) { heading = 0; spot++; }
        if (spot >= spots.Length)
        {
            pass++; spot = 0;
            if (pass == 1 && gfx != null) { gfx.SendCustomEvent("_Performance"); Debug.Log("[SkyProbe] performance"); }
            if (pass >= 2) { Debug.Log("[SkyProbe] done t=" + Time.time.ToString("F2")); return; }
        }
        float a = heading * 45f;
        Networking.LocalPlayer.TeleportTo(spots[spot], Quaternion.Euler(0f, a, 0f), VRC_SceneDescriptor.SpawnOrientation.AlignPlayerWithSpawnPoint, false);
        Debug.Log("[SkyProbe] " + names[spot] + " " + a + " pass " + pass + " t=" + Time.time.ToString("F2"));
        SendCustomEventDelayedSeconds(nameof(_Step), hold);
    }
}
