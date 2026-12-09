using UdonSharp;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDKBase;

// Test only (export flag -avatarLoad, scene TestForestLoad.unity, never the upload scene): stands the local player at
// the spawn pad, then at the camp, and at each spot steps through phases of 20 heavy dummy avatars (see
// Assets/LoadTest/Editor/CampsiteAvatarLoad.cs): none, 10, 20, 20 without their shadows, 20 with animators off,
// 20 with PhysBones off, none again. Logs the average and worst frame time of each phase after `settle` seconds.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LoadTour : UdonSharpBehaviour
{
    public Vector3[] spots;            // 0 = spawn pad, 1 = camp
    public Quaternion[] facing;
    public GameObject[] spawnAvatars, campAvatars;     // 20 each, avatar roots (inactive at start)
    public Renderer[] spawnRenderers, campRenderers;   // every renderer of those avatars
    public Animator[] spawnAnimators, campAnimators;
    public GameObject[] spawnPhysBones, campPhysBones; // one holder per avatar: its PhysBone chains + colliders
    public float startDelay = 15f, hold = 14f, settle = 5f;

    string[] phaseNames = { "none", "10", "20", "20_noShadows", "20_noAnimators", "20_noPhysBones", "none_again" };
    int spot = -1, phase = -1;
    float arrived, sum, worst; int frames;

    void Start() { SendCustomEventDelayedSeconds(nameof(Step), startDelay); }

    void Update()
    {
        if (spot < 0 || Time.time - arrived < settle) return;
        float dt = Time.unscaledDeltaTime;
        sum += dt; frames++; if (dt > worst) worst = dt;
    }

    public void Step()
    {
        if (spot >= 0 && frames > 0)
            Debug.Log("[LoadTour] perf spot=" + spot + " phase=" + phaseNames[phase] + " ms=" + (sum / frames * 1000f).ToString("F2")
                      + " worst=" + (worst * 1000f).ToString("F1") + " frames=" + frames + " t=" + Time.time.ToString("F1"));
        var me = Networking.LocalPlayer;
        if (me == null || spots == null) return;
        if (spot < 0 || phase >= phaseNames.Length - 1) { spot++; phase = 0; } else phase++;
        if (spot >= spots.Length) { Apply(spawnAvatars, spawnRenderers, spawnAnimators, spawnPhysBones, 0); Debug.Log("[LoadTour] done"); spot = -1; return; }
        me.TeleportTo(spots[spot], facing[spot]);
        int n = phase == 1 ? 10 : (phase >= 2 && phase <= 5 ? 20 : 0);
        Apply(spot == 0 ? spawnAvatars : campAvatars, spot == 0 ? spawnRenderers : campRenderers,
              spot == 0 ? spawnAnimators : campAnimators, spot == 0 ? spawnPhysBones : campPhysBones, n);
        Apply(spot == 0 ? campAvatars : spawnAvatars, spot == 0 ? campRenderers : spawnRenderers,
              spot == 0 ? campAnimators : spawnAnimators, spot == 0 ? campPhysBones : spawnPhysBones, 0);
        Debug.Log("[LoadTour] spot=" + spot + " phase=" + phaseNames[phase] + " avatars=" + n + " t=" + Time.time.ToString("F1"));
        arrived = Time.time; sum = 0; worst = 0; frames = 0;
        SendCustomEventDelayedSeconds(nameof(Step), hold);
    }

    void Apply(GameObject[] avatars, Renderer[] renderers, Animator[] animators, GameObject[] physBones, int n)
    {
        for (int i = 0; i < avatars.Length; i++) avatars[i].SetActive(i < n);
        var shadows = phase == 3 ? ShadowCastingMode.Off : ShadowCastingMode.On;
        for (int i = 0; i < renderers.Length; i++) renderers[i].shadowCastingMode = shadows;
        for (int i = 0; i < animators.Length; i++) animators[i].enabled = phase != 4;
        for (int i = 0; i < physBones.Length; i++) physBones[i].SetActive(phase != 5);
    }
}
