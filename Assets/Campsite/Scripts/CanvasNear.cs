using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// 12-05 perf (editor profile: ClipperRegistry.Cull ~1.2 ms a frame, the shack board's scroll list of ~500 UI pieces
// clipped every frame wherever you stood): a world-space board's Canvas only runs while the local player is within
// `near` metres of it. Looks once a second (staggered), so it costs nothing per frame. Every client decides for itself.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CanvasNear : UdonSharpBehaviour
{
    public Canvas canvas;
    public float near = 20f;
    // r10b (12-06 editor ablation: ClipperRegistry.Cull still ~1 ms with the canvas off): a disabled Canvas keeps its
    // RectMask2D clipping its children every frame. Far away, the canvas's direct children are switched off too (what
    // was on is remembered and put back), so the scroll lists' masks unregister.
    public GameObject[] parts;
    // 12-06 (Cor: "Can you handle ui clipping?"; the shack board's list, 479 clipped pieces, still cost 0.9 editor ms
    // a frame from the camp 19 m away): the masked insides only run this close, the rest of the board up to `near`
    public float partsNear = 20f;
    // 12-10 (Cor: "the map shows to everyone instead of just camp counselors now"): CampCounselor used to switch the
    // counselor-only boards' Canvas off itself, and this script switched it back on within `near` a second later. Now
    // CampCounselor sets `blocked` on those boards for everyone who is not a counselor, and this script keeps them off.
    public bool blocked;   // set at runtime only
    // 12-10 (Cor: "lots not visible on the boards, stuff disappears when toggles, and anything you scroll to isn't
    // rendered"; local client + BoardProbe log): at world load the VRChat client gives every UI Graphic it has not drawn
    // yet (switched off, or scrolled out of a list's mask) its own Supersampled UI material at queue 3000, while the
    // board's drawn pieces keep `boardMat` at 3120 (R9BoardFog: after the fog). A canvas draws its batches in queue order,
    // so those pieces, once shown, went under the board's own wood background. Once, a few seconds in (after the load
    // swap), every Graphic under the board that should be on `boardMat` (R10CanvasNear sets it) gets it back.
    public Material boardMat;
    bool[] wasOn; bool hidden;

    void Start()
    {
        float stagger = (transform.GetSiblingIndex() % 10) * 0.1f;
        SendCustomEventDelayedSeconds(nameof(_Look), 1f + stagger);
        SendCustomEventDelayedSeconds(nameof(_Mats), 6f + stagger);
    }

    public void _Mats()
    {
        if (boardMat == null) return;
        UnityEngine.UI.Graphic[] graphics = GetComponentsInChildren<UnityEngine.UI.Graphic>(true);
        int n = 0;
        for (int i = 0; i < graphics.Length; i++)
        {
            UnityEngine.UI.Graphic g = graphics[i];
            if (g != null && g.material != boardMat) { g.material = boardMat; n++; }
        }
        if (n > 0) Debug.Log("[CanvasNear] " + name + ": " + n + " of " + graphics.Length + " UI pieces back on the board material");
    }

    public void _Look()
    {
        _Apply();
        SendCustomEventDelayedSeconds(nameof(_Look), 1f);
    }

    // also called by CampCounselor when `blocked` changes, so a board goes on or off at once
    public void _Apply()
    {
        VRCPlayerApi me = Networking.LocalPlayer;
        if (canvas != null && Utilities.IsValid(me))
        {
            float d2 = (me.GetPosition() - transform.position).sqrMagnitude;
            bool on = !blocked && d2 < near * near;
            if (canvas.enabled != on) canvas.enabled = on;
            bool partsOn = on && d2 < partsNear * partsNear;
            if (parts != null)
            {
                if (!partsOn && !hidden)
                {
                    hidden = true;
                    if (wasOn == null || wasOn.Length != parts.Length) wasOn = new bool[parts.Length];
                    for (int i = 0; i < parts.Length; i++) { GameObject g = parts[i]; wasOn[i] = g != null && g.activeSelf; if (wasOn[i]) g.SetActive(false); }
                }
                else if (partsOn && hidden)
                {
                    hidden = false;
                    for (int i = 0; i < parts.Length; i++) if (wasOn[i] && parts[i] != null) parts[i].SetActive(true);
                }
            }
        }
    }
}
