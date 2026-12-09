using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Rendering;

// Test only (export flag -fogAvatarTest): flips the fog's depth guard (global _UdonFogNoDepthGuard, see
// Tools/redsim_fog_depthguard.py) off and on every `period` seconds so one recording shows avatars and an unlit cube
// (missing from the depth texture) in the RED_SIM fog with and without it. Logs each phase for lining up the video.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class FogDepthTest : UdonSharpBehaviour
{
    public Transform[] spots;   // player 1 stands at spots[0], everyone else at spots[1]
    public float startDelay = 25f, period = 20f;
    bool on;

    void Start() { SendCustomEventDelayedSeconds(nameof(Flip), startDelay); SendCustomEventDelayedSeconds(nameof(Place), 12f); }

    public void Place()
    {
        var me = Networking.LocalPlayer; if (me == null || spots == null || spots.Length < 2) return;
        var s = spots[me.playerId == 1 ? 0 : 1]; me.TeleportTo(s.position, s.rotation);
        Debug.Log("[FogDepthTest] placed player " + me.playerId);
        SendCustomEventDelayedSeconds(nameof(Place), 10f);
    }

    public void Flip()
    {
        on = !on;   // on = guard off
        VRCShader.SetGlobalFloat(VRCShader.PropertyToID("_UdonFogNoDepthGuard"), on ? 1f : 0f);
        Debug.Log("[FogDepthTest] guardOff=" + on + " t=" + Time.time.ToString("F1"));
        SendCustomEventDelayedSeconds(nameof(Flip), period);
    }
}
