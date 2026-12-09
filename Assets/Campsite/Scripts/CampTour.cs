using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Local-test tour: walks the local player through fixed viewpoints so a window recording shows the world in the
// real VRChat client, and logs the average frame time at each spot (after 3 s of settling). Test only.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CampTour : UdonSharpBehaviour
{
    public Vector3[] spots;
    public Quaternion[] facing;
    public float startDelay = 12f, hold = 9f, settle = 3f;
    int next = 0, current = -1;
    float arrived, sum; int frames;

    void Start() { SendCustomEventDelayedSeconds(nameof(Step), startDelay); }

    void Update()
    {
        if (current < 0 || Time.time - arrived < settle) return;
        sum += Time.unscaledDeltaTime; frames++;
    }

    public void Step()
    {
        if (current >= 0 && frames > 0)
            Debug.Log("[CampTour] perf " + current + " ms=" + (sum / frames * 1000f).ToString("F2") + " frames=" + frames);
        var me = Networking.LocalPlayer;
        if (me == null || spots == null || next >= spots.Length) { current = -1; return; }
        me.TeleportTo(spots[next], facing[next]);
        Debug.Log("[CampTour] spot " + next);
        current = next; next++;
        arrived = Time.time; sum = 0; frames = 0;
        SendCustomEventDelayedSeconds(nameof(Step), hold);
    }
}
